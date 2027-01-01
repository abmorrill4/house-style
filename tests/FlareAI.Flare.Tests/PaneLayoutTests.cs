using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Flare.UI;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Llm;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Flare.Tests
{
    /// <summary>
    /// The Issues pane at every size (#630). Run this after any change to the pane's layout, before anything slower:
    /// dotnet test tests/FlareAI.Flare.Tests --filter "FullyQualifiedName~PaneLayoutTests"
    /// It checks a grid of sizes in the three views, a run of random resizes with a watchdog, that a pane resized many
    /// times ends up as a new one would, and what a resize costs. HOUSESTYLE_PANE_RESIZES=2000 makes the random run longer.
    /// </summary>
    [Collection("Panes")]   // panes share static state (the tour, notices): never two at once
    public class PaneLayoutTests : IDisposable
    {
        private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hs-layout-" + Guid.NewGuid().ToString("N"));
        private readonly string _prevRoot = FlareAI.Core.Paths.Root;
        private readonly ITestOutputHelper _out;
        private int _projects;
        // What a pane was last asked to do, when, and the thread's cycles then. A test that doesn't finish says so: a pane that
        // hangs has spent a long time on one step, and one that had no processor time has not.
        private static string _at;
        private static Stopwatch _atClock;
        private static double _atCycles;
        private static uint _atThread;
        private static long _slowest;
        private static string _slowestStep;

        public PaneLayoutTests(ITestOutputHelper output)
        {
            _out = output;
            System.IO.Directory.CreateDirectory(_root); FlareAI.Core.Paths.Root = _root;
            FlareAI.Core.Settings.GuidedTour.Stop(); ResetSession();
        }

        public void Dispose() { ResetSession(); FlareAI.Core.Paths.Root = _prevRoot; try { System.IO.Directory.Delete(_root, true); } catch (Exception) { } }

        private static void ResetSession()
        {
            FindingsPanel.ResetDrawerForTests();
            FlareAI.Core.Llm.Usage.Reset();   // the bar shows how many calls the session made, in other tests too
            typeof(Toast).GetProperty("Last").SetValue(null, null);
            typeof(FindingsPanel).GetField("_widthTipShown", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);   // the tip shows in one pane a session, so two panes would differ
        }

        public enum View { ByRule, ByFile, OneByOne }

        // The sizes issue 630 was measured at.
        private static readonly int[] Widths = { 150, 220, 320, 500 };
        private static readonly int[] Heights = { 200, 250, 300, 320, 340, 360, 380, 400, 450, 520, 600, 700 };

        // ---- the size grid ---------------------------------------------------------------------------------------

        [Theory]
        [InlineData(View.ByRule)]
        [InlineData(View.ByFile)]
        [InlineData(View.OneByOne)]
        public void Grid_TheActionButtonsStayInView(View view)
        {
            OnGrid(view, (panel, size) => ButtonProblems(panel, view));
        }

        [Theory]
        [InlineData(View.ByRule)]
        [InlineData(View.ByFile)]
        [InlineData(View.OneByOne)]
        public void Grid_TheListHasRoomForThreeRows(View view)
        {
            OnGrid(view, (panel, size) => RowProblems(panel, size));
        }

        [Theory]
        [InlineData(View.ByRule)]
        [InlineData(View.ByFile)]
        [InlineData(View.OneByOne)]
        public void Grid_NothingIsDrawnHalfCut_AndNothingOverlaps(View view)
        {
            OnGrid(view, (panel, size) => CutProblems(panel).Concat(OverlapProblems(panel)));
        }

        private void OnGrid(View view, Func<FindingsPanel, Size, IEnumerable<string>> check)
        {
            WithPanes(6, open =>
            {
                var problems = new List<string>();
                using (var pane = open(view, new Size(320, 800)))
                {
                    // As for a rule House Style can change by itself.
                    if (view == View.OneByOne) { All(pane.Panel).OfType<WalkStrip>().Single().SetChangeAllCount(6); Settle(); }
                    foreach (var w in Widths)
                        foreach (var h in Heights)
                        {
                            pane.Resize(w, h);
                            problems.AddRange(check(pane.Panel, new Size(w, h)).Select(p => w + "x" + h + ": " + p));
                        }
                }
                Assert.True(problems.Count == 0, view + ", " + problems.Count + " problems\n" + string.Join("\n", problems.Take(60)));
            });
        }

        /// <summary>The buttons that must be in view: whole, on nothing that scrolls but the details, which open on them and end after them.</summary>
        private static IEnumerable<string> ButtonProblems(FindingsPanel panel, View view)
        {
            var names = new List<string> { "Lint Again", "Close", "Export Issues" };
            if (view != View.ByFile) names.Add("Change All");
            if (view == View.ByRule) names.Add("Review One by One");
            foreach (var name in names)
            {
                var shown = All(panel).OfType<Button>().Where(b => b.Visible && b.Text.StartsWith(name, StringComparison.Ordinal)).ToList();
                if (shown.Count != 1) { yield return name + " is shown " + shown.Count + " times"; continue; }
                var full = RectIn(panel, shown[0]);
                var seen = Seen(panel, shown[0]);
                if (seen != full) yield return name + " is " + (seen.IsEmpty ? "out of view" : "cut") + " (" + full + ", seen " + seen + ")";
                for (var p = shown[0].Parent; p != panel; p = p.Parent)
                    if (p is ScrollableControl && !p.Controls.OfType<CardTextBox>().Any() && ((ScrollableControl)p).VerticalScroll.Visible) yield return name + " is in a part that scrolls";
            }
        }

        /// <summary>
        /// Every button, link and drop-down a tall pane shows is in a short one too, in view or where a scroll bar goes, and the
        /// open details show something. Also after the writer has dragged the details to a height.
        /// </summary>
        [Theory]
        [InlineData(View.ByRule)]
        [InlineData(View.ByFile)]
        [InlineData(View.OneByOne)]
        public void Grid_EveryButtonIsThereAndCanBeReached_AlsoAfterADrag(View view)
        {
            WithPanes(6, open =>
            {
                var problems = new List<string>();
                using (var pane = open(view, new Size(900, 900)))
                {
                    var all = Pressable(pane.Panel).Select(Name).OrderBy(n => n).ToList();
                    Assert.True(all.Count > 10, string.Join(", ", all));
                    foreach (var drag in new[] { 0 }.Concat(Drags))
                    {
                        pane.Resize(900, 900);
                        if (drag > 0) { pane.Panel.E2ESetDrawerHeight(drag); Application.DoEvents(); }
                        foreach (var w in drag == 0 ? Widths : new[] { 252, 320, 400, 500, 738, 900 })
                            foreach (var h in drag == 0 ? Heights : new[] { 250, 436, 475, 489, 515, 540, 565, 590, 700 })
                            {
                                pane.Resize(w, h);
                                var where = "drag " + drag + ", " + w + "x" + h + ": ";
                                var now = Pressable(pane.Panel).ToList();
                                foreach (var lost in all.Except(now.Select(Name))) problems.Add(where + lost + " isn't there");
                                problems.AddRange(now.Select(c => Unreachable(pane.Panel, c)).Where(p => p != null).Select(p => where + p));
                                var card = All(pane.Panel).OfType<CardTextBox>().Single().Parent;
                                if (card.Height < 25) problems.Add(where + "the open details are " + card.Height + " px tall");
                            }
                    }
                }
                Assert.True(problems.Count == 0, view + ", " + problems.Count + " problems\n" + string.Join("\n", problems.Take(60)));
            });
        }

        // Heights the writer can drag the details to.
        private static readonly int[] Drags = { 150, 200, 260, 346 };

        private static IEnumerable<Control> Pressable(FindingsPanel panel) { return All(panel).Where(c => c.Visible && (c is ButtonBase || c is ComboBox || c is LinkLabel)); }

        /// <summary>Why a control can't be brought into view whole, or null when it can: each part it is in shows it or has a scroll bar that goes to it.</summary>
        private static string Unreachable(FindingsPanel panel, Control c)
        {
            var at = c.Bounds;
            for (var p = c.Parent; ; p = p.Parent)
            {
                var room = p.ClientSize;
                var scroller = p as ScrollableControl;
                var scrolls = scroller != null && scroller.AutoScroll && scroller.VerticalScroll.Visible;
                var top = scrolls ? at.Top - scroller.AutoScrollPosition.Y : at.Top;
                var end = scrolls ? scroller.DisplayRectangle.Height : room.Height;
                if (at.Left < 0 || at.Right > room.Width || top < 0 || top + at.Height > end || at.Height > room.Height)
                    return Name(c) + " can't be reached: " + at + " in " + Name(p) + " " + room + (scrolls ? " scrolling " + end : "");
                if (p == panel) return null;
                // Scrolled into view, it is somewhere in what shows of the part that scrolls.
                at = scrolls ? new Rectangle(p.Left + at.Left, p.Top, at.Width, at.Height) : new Rectangle(p.Left + at.Left, p.Top + at.Top, at.Width, at.Height);
            }
        }

        [Theory]
        [InlineData(252, 489)]
        [InlineData(400, 540)]
        [InlineData(738, 475)]
        public void AfterADrag_TabInReviewOneByOneStaysInView(int width, int height)
        {
            WithPanes(6, open =>
            {
                foreach (var drag in Drags)
                {
                    ResetSession();
                    using (var pane = open(View.OneByOne, new Size(900, 900)))
                    {
                        pane.Panel.E2ESetDrawerHeight(drag);
                        pane.Resize(width, height);
                        pane.Form.Activate();
                        var went = Walk(pane.Panel, ListOf(pane.Panel), true);
                        foreach (var name in new[] { "Change", "Go To", "Ignore" })
                            Assert.True(went.Any(c => c is Button && c.Text.StartsWith(name, StringComparison.Ordinal)), "drag " + drag + ": Tab doesn't reach " + name);
                    }
                }
            });
        }

        [Theory]
        [InlineData(View.ByRule)]
        [InlineData(View.ByFile)]
        [InlineData(View.OneByOne)]
        public void AfterADrag_NothingIsDrawnHalfCut_At220x700(View view)
        {
            WithPanes(6, open =>
            {
                using (var pane = open(view, new Size(900, 900)))
                    foreach (var drag in Drags.Concat(new[] { 561 }))
                    {
                        pane.Resize(900, 900); pane.Panel.E2ESetDrawerHeight(drag);
                        pane.Resize(220, 700);
                        Assert.True(!CutProblems(pane.Panel).Any(), "drag " + drag + ": " + string.Join("\n", CutProblems(pane.Panel)));
                    }
            });
        }

        private static IEnumerable<string> RowProblems(FindingsPanel panel, Size size)
        {
            var list = ListOf(panel);
            var row = list.Items[0].Bounds.Height;
            list.EnsureVisible(0);
            var header = Math.Max(0, list.Items[0].Bounds.Top);
            var room = list.ClientSize.Height - header;
            if (room < 3 * row) yield return "the list has " + room + " px for rows of " + row;
            var inView = Seen(panel, list).Height - header - (list.Height - list.ClientSize.Height);
            if (size.Height >= 250 && inView < 3 * row) yield return "the pane shows " + inView + " px of rows of " + row;
        }

        private const int EM_GETLINECOUNT = 0xBA;
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

        /// <summary>What shows in part: a control over an edge, a label under its text's height, a line of the details or a row.</summary>
        private static IEnumerable<string> CutProblems(FindingsPanel panel, bool scrolled = false)
        {
            foreach (var c in All(panel).Where(c => c.Visible))
            {
                var seen = Seen(panel, c);
                if (seen.Height <= 0 || seen.Width <= 0) continue;
                var full = RectIn(panel, c);
                var text = c as RichTextBox;
                if (text != null)
                {
                    if (text.TextLength == 0) continue;
                    // Each edge falls between two lines, or outside the text.
                    foreach (var edge in new[] { seen.Top - full.Top, seen.Bottom - full.Top })
                        for (var line = 0; line < (int)SendMessage(text.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero); line++)
                        {
                            var top = text.GetPositionFromCharIndex(text.GetFirstCharIndexFromLine(line)).Y;
                            if (top + 2 < edge && top + 14 > edge) yield return "line " + line + " of '" + c.AccessibleName + "' is cut at " + edge + " (line top " + top + ")";
                        }
                    continue;
                }
                var list = c as ListView;
                if (list != null)
                {
                    var frame = (list.Height - list.ClientSize.Height) / 2;
                    int above = Math.Max(0, seen.Top - full.Top - frame), below = Math.Min(list.ClientSize.Height, seen.Bottom - full.Top - frame);
                    var last = 0;
                    foreach (ListViewItem i in list.Items)
                    {
                        var row = i.Bounds;
                        foreach (var edge in new[] { above, below })
                        {
                            if (row.Top + 1 < edge && row.Bottom - 1 > edge) yield return "row " + i.Index + " is cut at " + edge + " (" + row + ")";
                            // A heading has a few pixels of space around its text.
                            if (list.Groups.Count > 0 && row.Top - last > 8 && last + 5 < edge && row.Top - 5 > edge) yield return "the heading over row " + i.Index + " is cut at " + edge + " (" + last + " to " + row.Top + ")";
                        }
                        last = row.Bottom;
                    }
                    if (!scrolled && seen.Bottom < full.Bottom && panel.Height >= 250) yield return "the list is cut (" + full + ", seen " + seen + ")";
                    continue;
                }
                if (!(c is ButtonBase || c is Label || c is ComboBox)) continue;
                var label = c as Label;
                // A label may lose whole lines, never part of one.
                var whole = label != null && seen.Width == full.Width && BetweenLines(label, seen.Top - full.Top) && (seen.Bottom == full.Bottom || BetweenLines(label, seen.Bottom - full.Top));
                if (seen != full && !whole) yield return Name(c) + " is cut (" + full + ", seen " + seen + ")";
                if (label == null || label.AutoSize || string.IsNullOrEmpty(label.Text)) continue;
                var one = LineOf(label);
                if (label.AutoEllipsis) { if (label.Height < one) yield return Name(c) + " is under a line tall"; continue; }
                var needs = TextRenderer.MeasureText(label.Text, label.Font, new Size(label.ClientSize.Width - label.Padding.Horizontal, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                var has = label.Height - label.Padding.Vertical;
                if (has < needs && has % one > 1) yield return Name(c) + " cuts a line (" + has + " px for lines of " + one + ")";
            }
        }

        /// <summary>A height in a label that is between two of its lines or in the space under the last one.</summary>
        private static bool BetweenLines(Label label, int y)
        {
            var text = label.Height - label.Padding.Vertical;
            return (y - label.Padding.Top) % LineOf(label) <= 1 || y - label.Padding.Top >= text / LineOf(label) * LineOf(label);
        }

        private static int LineOf(Label label) { return TextRenderer.MeasureText("Xg", label.Font).Height; }

        private static IEnumerable<string> OverlapProblems(FindingsPanel panel)
        {
            var parts = All(panel).Where(c => c.Visible && (c is ButtonBase || c is Label || c is ComboBox || c is ListView || c is TextBoxBase))
                                  .Select(c => new { c, r = Seen(panel, c) }).Where(x => x.r.Width > 0 && x.r.Height > 0).ToList();
            for (var i = 0; i < parts.Count; i++)
                for (var j = i + 1; j < parts.Count; j++)
                {
                    var both = Rectangle.Intersect(parts[i].r, parts[j].r);
                    if (both.Width > 0 && both.Height > 0) yield return Name(parts[i].c) + " and " + Name(parts[j].c) + " overlap by " + both.Size;
                }
        }

        // ---- the project report in a short pane, scrolled ---------------------------------------------------------

        /// <summary>
        /// The pane as Flare shows a project report, with the This Topic and Project tabs, scrolled a few pixels at a time from
        /// its top to its end. Whatever the edges of the scrolled part meet is whole or not there.
        /// </summary>
        [Theory]
        [InlineData(View.ByRule)]
        [InlineData(View.ByFile)]
        [InlineData(View.OneByOne)]
        public void Scrolled_NothingIsDrawnHalfCut(View view)
        {
            WithPanes(6, open =>
            {
                var problems = new List<string>();
                var places = 0;
                using (var pane = open(view, new Size(320, 800)))
                {
                    pane.Panel.SetTabs(6, 6); Settle();
                    foreach (var size in new[] { new Size(320, 250), new Size(220, 300), new Size(500, 250) })
                    {
                        pane.Resize(size.Width, size.Height);
                        problems.AddRange(CutProblems(pane.Panel).Select(p => size + " as it opens: " + p));
                        var body = All(pane.Panel).OfType<ScrollableControl>().Single(c => c.Parent == pane.Panel && c.VerticalScroll.Visible);
                        for (var y = 0; y <= body.DisplayRectangle.Height - body.ClientSize.Height; y += 17, places++)
                        {
                            body.AutoScrollPosition = new Point(0, y); Application.DoEvents();
                            Assert.Equal(y, -body.AutoScrollPosition.Y);
                            problems.AddRange(CutProblems(pane.Panel, true).Select(p => size + " scrolled " + y + ": " + p));
                        }
                    }
                }
                Assert.True(places > 60, "only " + places + " places to scroll to");
                Assert.True(problems.Count == 0, view + ", " + problems.Count + " problems in " + places + " places\n" + string.Join("\n", problems.Take(40)));
            });
        }

        [Fact]
        public void TheWheelOverAFilterScrollsAShortPane_AndLeavesTheFilter()
        {
            WithPanes(6, open =>
            {
                using (var pane = open(View.ByRule, new Size(320, 250)))
                {
                    pane.Panel.SetTabs(6, 6); Settle();
                    var body = All(pane.Panel).OfType<ScrollableControl>().Single(c => c.Parent == pane.Panel && c.VerticalScroll.Visible);
                    var level = All(pane.Panel).OfType<ComboBox>().Single(c => c.AccessibleName == "Level");
                    body.AutoScrollPosition = Point.Empty; Settle();
                    SendMessage(level.Handle, 0x020A /* WM_MOUSEWHEEL */, (IntPtr)(-120 << 16), IntPtr.Zero); Settle();
                    Assert.Equal(0, level.SelectedIndex);
                    Assert.True(body.AutoScrollPosition.Y < 0, "the pane didn't scroll");
                }
            });
        }

        /// <summary>Tab goes on from the list to the buttons at the bottom, and Shift+Tab back up through the filters to the tabs, in reading order.</summary>
        [Theory]
        [InlineData(View.ByRule, 250)]
        [InlineData(View.ByFile, 250)]
        [InlineData(View.OneByOne, 250)]
        [InlineData(View.ByRule, 800)]
        public void TabGoesThroughThePaneInReadingOrder(View view, int height)
        {
            WithPanes(6, open =>
            {
                using (var pane = open(view, new Size(320, height)))
                {
                    pane.Panel.SetTabs(6, 6); Settle();
                    pane.Form.Activate();
                    var list = ListOf(pane.Panel);
                    var up = Walk(pane.Panel, list, false);
                    var down = Walk(pane.Panel, list, true);
                    _out.WriteLine("Shift+Tab " + string.Join(" > ", up.Select(Name)) + "\nTab " + string.Join(" > ", down.Select(Name)));
                    Assert.StartsWith("Project", up.Last().Text);
                    if (view != View.OneByOne) Assert.Contains(up, c => c is ComboBox);   // the filters are off during Review One by One
                    Assert.Contains(up, c => c.Text == "By rule" || c.Text == "By file");
                    foreach (var name in new[] { "Lint Again", "Close", "Export Issues" }.Concat(view == View.ByRule ? new[] { "Review One by One" } : new string[0]))   // Change All is off here: no change to make. pane-short tabs to it in Flare.
                        if (height == 250 || name != "Export Issues") Assert.True(down.Any(c => c.Text.StartsWith(name, StringComparison.Ordinal)), "Tab doesn't reach " + name);
                    up.Reverse();
                    foreach (var part in new[] { up, down.Where(c => AtTheBottom(pane.Panel, c)).ToList() })
                        for (var i = 1; i < part.Count; i++)
                        {
                            Rectangle a = RectIn(pane.Panel, part[i - 1]), b = RectIn(pane.Panel, part[i]);
                            // On one line, left to right. Otherwise downwards. Both are read at one scroll position.
                            Assert.True(b.Top >= a.Bottom - 4 || b.Left >= a.Right, Name(part[i]) + " " + b + " comes after " + Name(part[i - 1]) + " " + a);
                        }
                }
            });
        }

        /// <summary>In the bar that stays at the bottom, which comes last in the pane.</summary>
        private static bool AtTheBottom(FindingsPanel panel, Control c) { return All(panel).OfType<Button>().Single(b => b.Visible && b.Text == "Lint Again").Parent.Contains(c); }

        /// <summary>
        /// The controls Tab, or Shift+Tab, goes to from the list, handled as Windows Forms handles the key, until it would leave
        /// the pane: here the pane is alone in its window, so it goes round to the other end. Each is whole while it has the focus.
        /// </summary>
        private static List<Control> Walk(FindingsPanel panel, Control from, bool forward)
        {
            from.Focus(); Settle();
            var press = typeof(Control).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic);
            var went = new List<Control>();
            for (var at = from; went.Count < 60; )
            {
                Assert.True((bool)press.Invoke(at, new object[] { forward ? Keys.Tab : Keys.Tab | Keys.Shift }), "Nothing takes the key at " + Name(at));
                Settle();
                at = All(panel).Single(c => c.Focused);
                if (forward ? went.Count > 0 && AtTheBottom(panel, went.Last()) && !AtTheBottom(panel, at) : AtTheBottom(panel, at)) return went;
                went.Add(at);
                if (at is ButtonBase || at is ComboBox) Assert.True(Seen(panel, at) == RectIn(panel, at), Name(at) + " has the focus and is cut (" + RectIn(panel, at) + ", seen " + Seen(panel, at) + ") after " + string.Join(" > ", went.Select(Name)));
            }
            throw new InvalidOperationException("The keys never leave the pane");
        }

        // ---- one size after another -------------------------------------------------------------------------------

        private const int WS_HSCROLL = 0x100000;
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);

        /// <summary>
        /// What a size before can leave behind: the top of the pane above where it can be scrolled to, the reason under the
        /// details' own scroll bar, or a scroll bar across the bottom of the list.
        /// </summary>
        private static IEnumerable<string> LeftBehind(FindingsPanel panel)
        {
            var body = All(panel).OfType<Panel>().First(p => p.Parent == panel && p.AutoScroll);
            var header = (Control)All(panel).OfType<RadioButton>().First(r => r.Text == "By rule");
            while (header.Parent != body) header = header.Parent;
            if (header.Top != body.AutoScrollPosition.Y) yield return "the top of the pane is at " + header.Top + " with the pane scrolled to " + body.AutoScrollPosition.Y;
            var why = All(panel).OfType<CardTextBox>().Single(); var card = (Panel)why.Parent;
            if (why.Visible && card.Visible && why.Right > card.ClientSize.Width) yield return "the reason is " + (why.Right - card.ClientSize.Width) + " px wider than its box";
            if ((GetWindowLong(ListOf(panel).Handle, -16) & WS_HSCROLL) != 0) yield return "the list scrolls sideways: list " + ListOf(panel).Width + " client " + ListOf(panel).ClientSize.Width + " columns " + ListOf(panel).Columns[0].Width + "+" + ListOf(panel).Columns[1].Width;
        }

        [Theory]
        [InlineData(View.ByRule, 1, true)]
        [InlineData(View.ByRule, 1, false)]
        [InlineData(View.ByFile, 1, true)]
        [InlineData(View.OneByOne, 1, true)]
        [InlineData(View.ByRule, 0, true)]
        public void OneSizeAfterAnother_LeavesNothingBehind(View view, int issuesInAFile, bool details)
        {
            WithPanes(3, open =>
            {
                var problems = new List<string>();
                using (var pane = open(view, new Size(900, 900)))
                {
                    if (!details) ToggleDetails(pane.Panel);
                    foreach (var from in new[] { new Size(316, 162), new Size(320, 200), new Size(220, 450), new Size(668, 363) })
                        foreach (var to in new[] { new Size(690, 443), new Size(657, 349), new Size(829, 297), new Size(from.Width + 2, 213), new Size(from.Width + 2, 300), new Size(from.Width - 30, from.Height + 120), new Size(from.Width, from.Height + 30) })
                        {
                            pane.Resize(900, 900); pane.Resize(from.Width, from.Height); pane.Resize(to.Width, to.Height);
                            problems.AddRange(LeftBehind(pane.Panel).Concat(CutProblems(pane.Panel)).Select(p => from + " then " + to + ": " + p));
                        }
                }
                Assert.True(problems.Count == 0, problems.Count + " problems\n" + string.Join("\n", problems.Take(40)));
            }, topic: issuesInAFile == 0 ? "<html><body><p>Nothing here.</p></body></html>" : null);
        }

        /// <summary>The pane is at its size when the writer changes the view, so nothing else makes the list fit its columns.</summary>
        [Theory]
        [InlineData(320, 800)]
        [InlineData(400, 900)]
        [InlineData(500, 900)]
        [InlineData(900, 900)]
        [InlineData(900, 600)]
        public void ChangingTheView_LeavesNoSidewaysScrollBar(int width, int height)
        {
            WithPanes(6, open =>
            {
                foreach (View view in Enum.GetValues(typeof(View)))
                    using (var pane = open(view, new Size(width, height)))
                    {
                        Assert.Empty(LeftBehind(pane.Panel));
                        pane.Resize(width + 12, height + 12); pane.Resize(width, height);
                        Assert.Empty(LeftBehind(pane.Panel));
                    }
            });
        }

        /// <summary>At ordinary sizes the decision on a place is in view without scrolling the details. In a narrow pane Ignore can be on the next line.</summary>
        [Fact]
        public void InReviewOneByOne_TheDecisionButtonsAreInView()
        {
            WithPanes(6, open =>
            {
                var problems = new List<string>();
                using (var pane = open(View.OneByOne, new Size(900, 900)))
                    foreach (var w in new[] { 250, 320, 400, 500, 600, 900 })
                        foreach (var h in new[] { 600, 650, 700, 750, 800, 900 })
                        {
                            pane.Resize(900, 900); pane.Resize(w, h);
                            foreach (var name in new[] { "Change", "Go To", "Ignore" })
                            {
                                if (h == 600 && w == 250 || name == "Ignore" && w < 400 && h < 750) continue;
                                var b = All(pane.Panel).OfType<Button>().Single(x => x.Visible && x.Text.StartsWith(name, StringComparison.Ordinal) && !x.Text.StartsWith("Change All", StringComparison.Ordinal));
                                if (Seen(pane.Panel, b) != RectIn(pane.Panel, b)) problems.Add(w + "x" + h + ": " + name + " " + RectIn(pane.Panel, b) + " seen " + Seen(pane.Panel, b));
                            }
                        }
                Assert.True(problems.Count == 0, string.Join("\n", problems));
            });
        }

        // ---- a pane with room -----------------------------------------------------------------------------------

        // Where each part of the pane was before short panes got a layout of their own (#630), at the sizes at which all of it
        // was in view then. The drop-downs overlapped the buttons under them by 5 px and don't now, so a pane 5 px taller has
        // the same layout with everything under the drop-downs 5 px lower, for each line of them. "taller" in the file is that 5.
        //
        // To accept a new layout for a pane with room, set HOUSESTYLE_RECORD_PANE=1 and run this class's APaneWithRoom test. It
        // writes PaneLayout.txt from the pane as it is now and fails. Read the difference, then run it again without the variable.
        private const string RoomFile = "PaneLayout.txt";

        private static readonly string[] RoomStates = { "ByRule", "ByRule closed", "ByFile", "ByFile closed", "OneByOne", "OneByOne closed", "OneByOne short rule", "OneByOne short rule closed" };

        /// <summary>A list scrolled to its end that then grows to show every row starts at its first row, with no blank rows above it.</summary>
        [Theory]
        [InlineData(View.ByFile, 602, 206)]
        [InlineData(View.ByFile, 224, 410)]
        [InlineData(View.ByRule, 602, 206)]
        [InlineData(View.OneByOne, 602, 300)]
        public void AScrolledListThatGrows_StartsAtItsFirstRow(View view, int width, int height)
        {
            WithPanes(6, open =>
            {
                using (var pane = open(view, new Size(width, height)))
                using (var fresh = open(view, new Size(width, 1200)))
                {
                    var list = ListOf(pane.Panel);
                    list.Items[list.Items.Count - 1].EnsureVisible();
                    Settle();
                    foreach (var h in new[] { height + 150, height + 300 })
                    {
                        pane.Resize(width, h);
                        var last = list.Items[list.Items.Count - 1].Bounds;
                        var more = last.Bottom - list.Items[0].Bounds.Top > list.ClientSize.Height;
                        Assert.True(!more || last.Bottom + last.Height >= list.ClientSize.Height, h + ": blank rows below the last at " + last + " in " + list.ClientSize);
                    }
                    pane.Resize(width, 1200);
                    Settle();
                    Assert.Equal(ListOf(fresh.Panel).Items[0].Bounds.Top, list.Items[0].Bounds.Top);
                }
            });
        }

        private static bool Recording { get { return Environment.GetEnvironmentVariable("HOUSESTYLE_RECORD_PANE") == "1"; } }

        [Fact]
        public void APaneWithRoom_IsLaidOutAsItWas()
        {
            var file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(ThisFile()), RoomFile);
            if (Recording)
            {
                var lines = new List<string> { "taller 0" };
                foreach (var state in RoomStates)
                    AtSizes(state, new[] { 150, 170, 250, 320, 400, 500, 700, 900 }.SelectMany(w => Enumerable.Range(6, 13).Select(h => new Size(w, h * 50))).ToList(), (size, panel) =>
                    {
                        if (HoldsAll(panel)) lines.Add(state + "|" + size.Width + "x" + size.Height + "|" + string.Join("|", Parts(panel).Select(p => p.Key + ";" + p.Value.X + "," + p.Value.Y + "," + p.Value.Width + "," + p.Value.Height)));
                    });
                System.IO.File.WriteAllLines(file, Shorter(lines), new System.Text.UTF8Encoding(false));
                Assert.True(false, "Recorded " + (lines.Count - 1) + " sizes in " + file);
            }
            var want = Longer(System.IO.File.ReadAllLines(file));
            var taller = int.Parse(want[0].Split(' ')[1]);
            var problems = new List<string>(); var compared = 0;
            foreach (var state in want.Skip(1).GroupBy(l => l.Split('|')[0]))
            {
                var bySize = new Dictionary<Size, Dictionary<string, Rectangle>>();
                foreach (var l in state)
                {
                    var parts = l.Split('|').Skip(2).ToDictionary(p => p.Split(';')[0], p => { var n = p.Split(';')[1].Split(',').Select(int.Parse).ToArray(); return new Rectangle(n[0], n[1], n[2], n[3]); });
                    // In a narrow pane the drop-downs take two lines, and each line overlapped what is under it.
                    var overlaps = parts.Where(p => p.Key.StartsWith("ComboBox", StringComparison.Ordinal)).Select(p => p.Value.Top).Distinct().ToList();
                    var size = l.Split('|')[1].Split('x');
                    bySize.Add(new Size(int.Parse(size[0]), int.Parse(size[1]) + taller * overlaps.Count),
                               parts.ToDictionary(p => p.Key, p => new Rectangle(p.Value.X, p.Value.Y + taller * overlaps.Count(o => o < p.Value.Y), p.Value.Width, p.Value.Height)));
                }
                AtSizes(state.Key, bySize.Keys.ToList(), (size, panel) =>
                {
                    compared++;
                    var was = bySize[size]; var now = Parts(panel);
                    var row = ListOf(panel).Items[0].Bounds.Height;
                    foreach (var name in was.Keys.Union(now.Keys))
                    {
                        Rectangle old, got;
                        if (!was.TryGetValue(name, out old)) { problems.Add(state.Key + " " + size + ": " + name + " wasn't shown"); continue; }
                        if (!now.TryGetValue(name, out got)) { problems.Add(state.Key + " " + size + ": " + name + " isn't shown"); continue; }
                        if (got == old || IsTrimmed(name, old, got, row)) continue;
                        problems.Add(state.Key + " " + size + ": " + name + " was " + old + ", is " + got);
                    }
                });
            }
            _out.WriteLine(compared + " sizes compared");
            Assert.True(problems.Count == 0, problems.Count + " differences\n" + string.Join("\n", problems.Take(40)));
            Assert.Equal(RoomStates.Length, want.Skip(1).Select(l => l.Split('|')[0]).Distinct().Count());
        }

        /// <summary>Three parts stop earlier than they did, so that nothing is half cut: the list before a row that doesn't fit, and what changes and the rule before a line that doesn't.</summary>
        private static bool IsTrimmed(string name, Rectangle old, Rectangle got, int row)
        {
            if (old.Location != got.Location || old.Width != got.Width) return false;
            var less = old.Height - got.Height;
            return less > 0 && less < (name.StartsWith("ListView", StringComparison.Ordinal) ? row + 25 : name.StartsWith("RichTextBox", StringComparison.Ordinal) ? 16
                             : name.StartsWith("Label Don't start a sentence", StringComparison.Ordinal) ? 3 : 0);
        }

        private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = null) { return path; }

        private void AtSizes(string state, IList<Size> sizes, Action<Size, FindingsPanel> look)
        {
            ResetSession();   // the pane before may have hidden the details
            var view = (View)Enum.Parse(typeof(View), state.Split(' ')[0]);
            WithPanes(6, open =>
            {
                // The layout is recorded from a new pane at each size: what it was then could depend on the size before.
                foreach (var some in Recording ? sizes.Select(x => new List<Size> { x }) : new[] { sizes.ToList() }.AsEnumerable())
                    using (var pane = open(view, Recording ? some[0] : new Size(900, 900)))
                    {
                        if (state.EndsWith("closed", StringComparison.Ordinal)) ToggleDetails(pane.Panel);
                        if (view == View.OneByOne) { All(pane.Panel).OfType<WalkStrip>().Single().SetChangeAllCount(6); Settle(); }
                        foreach (var size in some)
                        {
                            pane.Resize(size.Width, size.Height);
                            look(size, pane.Panel);
                        }
                        ResetSession();
                    }
            }, rule: state.Contains("short rule") ? "Say the fact directly." : null);
        }

        private static bool IsInDetails(Control c)
        {
            for (; c != null; c = c.Parent) if (c.Parent is SplitContainer) return c == ((SplitContainer)c.Parent).Panel2;
            return false;
        }

        private static bool IsPart(Control c) { return c.Visible && c.Width > 0 && c.Height > 0 && (c is ButtonBase || c is Label || c is ComboBox || c is ListView || c is TextBoxBase); }

        /// <summary>Every button, text and list of the pane by name, with its place in the pane.</summary>
        private static Dictionary<string, Rectangle> Parts(FindingsPanel panel)
        {
            var parts = new Dictionary<string, Rectangle>();
            foreach (var c in All(panel).Where(IsPart))
            {
                var type = c.GetType().Name; var text = c is ListView ? "" : (string.IsNullOrEmpty(c.Text) ? c.AccessibleName ?? "" : c.Text).Split('\n', '\t')[0].Replace('|', '/').Replace(';', ',').Trim();
                var name = (type == "Title" ? type : type + " " + (text.Length > 30 ? text.Substring(0, 30) : text)) + (c.Parent is WalkStrip ? " (review)" : IsInDetails(c) ? " (details)" : "");
                if (parts.ContainsKey(name)) throw new InvalidOperationException("Two parts are called " + name + ": " + parts[name] + " and " + RectIn(panel, c));
                parts.Add(name, RectIn(panel, c));
            }
            return parts;
        }

        /// <summary>
        /// All of the pane is in view, but for the end of the list and of the reason. The list has three whole rows, and there is no
        /// blank band above or below it.
        /// </summary>
        private static bool HoldsAll(FindingsPanel panel)
        {
            var list = ListOf(panel); var under = RectIn(panel, list).Bottom;
            var title = RectIn(panel, All(panel).OfType<Button>().Single(b => b.AccessibleName == "Hide details" || b.AccessibleName == "Show details"));
            return All(panel).Where(c => IsPart(c) && !(c is CardTextBox)).All(c => Seen(panel, c) == RectIn(panel, c)) && Bottom(panel, "Lint Again") > under && title.Top - under <= 8 &&
                   RectIn(panel, list).Top - All(panel).Where(c => IsPart(c) && RectIn(panel, c).Bottom <= RectIn(panel, list).Top).Max(c => RectIn(panel, c).Bottom) <= 10 &&
                   list.Items.Cast<ListViewItem>().Count(i => i.Bounds.Top >= 0 && i.Bounds.Bottom <= list.ClientSize.Height) >= Math.Min(3, list.Items.Count);
        }

        private static int Bottom(FindingsPanel panel, string button) { return RectIn(panel, All(panel).OfType<Button>().Single(b => b.Visible && b.Text == button)).Bottom; }

        // A line of the file leaves out the parts that are where the line before has them, and names one that is gone with a "-".
        private static List<string> Shorter(List<string> lines)
        {
            var shorter = new List<string> { lines[0] }; var before = new Dictionary<string, string>();
            foreach (var line in lines.Skip(1))
            {
                var parts = line.Split('|'); var now = parts.Skip(2).ToDictionary(p => p.Split(';')[0], p => p);
                shorter.Add(string.Join("|", parts.Take(2).Concat(now.Values.Where(p => !before.ContainsValue(p))).Concat(before.Keys.Where(k => !now.ContainsKey(k)).Select(k => "-" + k))));
                before = now;
            }
            return shorter;
        }

        private static List<string> Longer(string[] lines)
        {
            var longer = new List<string> { lines[0] }; var now = new Dictionary<string, string>();
            foreach (var line in lines.Skip(1).Where(l => l.Length > 0))
            {
                var parts = line.Split('|');
                foreach (var p in parts.Skip(2)) if (p[0] == '-') now.Remove(p.Substring(1)); else now[p.Split(';')[0]] = p;
                longer.Add(string.Join("|", parts.Take(2).Concat(now.Values)));
            }
            return longer;
        }

        // ---- tall panes and what gives way first ------------------------------------------------------------------

        /// <summary>
        /// With room, nothing in the pane but the details scrolls and everything is where it was before short panes had a
        /// layout of their own. The numbers are that pane's, and a few pixels of difference are the drop-downs' gap.
        /// </summary>
        [Theory]
        [InlineData(View.ByRule, 500)]
        [InlineData(View.ByFile, 500)]
        [InlineData(View.OneByOne, 500)]
        [InlineData(View.ByRule, 900)]
        [InlineData(View.ByFile, 900)]
        [InlineData(View.OneByOne, 900)]
        public void ATallPane_HasNoScrollBarOfItsOwn_AndItsUsualLayout(View view, int width)
        {
            WithPanes(6, open =>
            {
                using (var pane = open(view, new Size(width, 900)))
                {
                    pane.Resize(320, 250);
                    pane.Resize(width, 900);
                    foreach (var p in All(pane.Panel).OfType<Panel>().Where(p => !(p is SplitterPanel) && All(p).OfType<ListView>().Any()))
                        Assert.False(p.VerticalScroll.Visible, "the pane has a scroll bar of its own");
                    Func<string, Button> button = t => All(pane.Panel).OfType<Button>().Single(b => b.Visible && b.Text.StartsWith(t, StringComparison.Ordinal));
                    Assert.Equal("Project report", button("Export Issues").Parent.AccessibleName);
                    if (view == View.ByRule)
                        foreach (var name in new[] { "Change All", "Review One by One" }) Assert.Equal("Actions for the selected rule", button(name).Parent.AccessibleName);
                    Action<string, int, int> near = (what, was, now) => Assert.True(Math.Abs(was - now) <= 8, what + " is at " + now + ", and was at " + was);
                    near("Export Issues", 119, RectIn(pane.Panel, button("Export Issues")).Top);
                    near("Lint Again", 846, RectIn(pane.Panel, button("Lint Again")).Top);
                    var split = All(pane.Panel).OfType<SplitContainer>().Single();
                    near("The list's part", 148, RectIn(pane.Panel, split.Panel1).Top);
                    near("The details", 570, RectIn(pane.Panel, split.Panel2).Top);
                    if (view != View.OneByOne) near("The list's lower edge", 564, RectIn(pane.Panel, ListOf(pane.Panel)).Bottom);
                }
            });
        }

        /// <summary>Shorter and shorter: the details are down to the buttons before the rule's text loses a line, or below them already.</summary>
        [Fact]
        public void AShorterPane_TakesLinesFromTheDetails_BeforeTheRulesText()
        {
            WithPanes(6, open =>
            {
                using (var pane = open(View.OneByOne, new Size(500, 900)))
                {
                    var strip = All(pane.Panel).OfType<WalkStrip>().Single();
                    var details = All(pane.Panel).OfType<SplitContainer>().Single().Panel2;
                    var scrolls = All(pane.Panel).OfType<Panel>().Where(p => !(p is SplitterPanel) && All(p).OfType<ListView>().Any()).ToList();
                    var full = strip.Height;
                    var seen = new List<Size>();   // the strip's height and that of the details below their last button
                    for (var h = 900; h >= 300; h -= 5)
                    {
                        pane.Resize(500, h);
                        if (scrolls.Any(p => p.VerticalScroll.Visible)) break;
                        var buttons = All(details).OfType<Button>().Where(b => b.Visible && b.Parent is FlowLayoutPanel).Max(b => RectIn(details, b).Bottom);
                        seen.Add(new Size(strip.Height, details.Height - buttons));
                        var counter = All(strip).OfType<Label>().Single(l => l.Visible && l.Text == "1 of 6");
                        Assert.Equal(RectIn(pane.Panel, counter), Seen(pane.Panel, counter));
                    }
                    Assert.Contains(seen, s => s.Width < full);
                    Assert.Contains(seen, s => s.Width == full && s.Height > 30);
                    Assert.All(seen.Where(s => s.Width < full), s => Assert.True(s.Height <= 4, s.Height + " px of the details under their buttons, with the review strip at " + s.Width));
                }
            });
        }

        /// <summary>In a pane that scrolls, Tab reaches every button, drop-down and text, and brings it into view.</summary>
        [Theory]
        [InlineData(View.ByRule)]
        [InlineData(View.ByFile)]
        [InlineData(View.OneByOne)]
        public void InAShortPane_TabBringsEverythingIntoView(View view)
        {
            WithPanes(6, open =>
            {
                using (var pane = open(view, new Size(320, 250)))
                {
                    pane.Form.Activate();
                    var list = ListOf(pane.Panel);
                    list.Focus(); Settle();
                    var reached = new HashSet<Control>();
                    Control at = list;
                    for (var i = 0; i < 80 && reached.Add(at); i++)
                    {
                        Assert.True(pane.Panel.SelectNextControl(at, true, true, true, true), "Tab stopped at " + Name(at));
                        Settle();
                        at = All(pane.Panel).Single(c => c.Focused);
                        var seen = Seen(pane.Panel, at);
                        Assert.True(seen.Width > 0 && seen.Height >= Math.Min(at.Height, 20), Name(at) + " has the focus out of view (" + RectIn(pane.Panel, at) + ", seen " + seen + ")");
                    }
                    var missed = All(pane.Panel).Where(c => c.Visible && c.Enabled && c.TabStop && (c is Button || c is ComboBox || c is ListView || c is TextBoxBase) && !reached.Contains(c)).Select(Name).ToList();
                    Assert.True(missed.Count == 0, "Tab doesn't reach " + string.Join(", ", missed));
                }
            });
        }

        // ---- many resizes ----------------------------------------------------------------------------------------

        // A busy machine made this fail once with nothing wrong: one resize took 1.7 seconds and did a 30th of a second's work, and
        // 52 seconds ran out for all of them together. So each resize is judged by the work it does, as the budgets below are.
        /// <summary>The seed is fixed, so a failure comes back. A pane that never returns fails when its step runs out of time.</summary>
        [Fact]
        public void RandomResizes_NeverHang()
        {
            int count;
            if (!int.TryParse(Environment.GetEnvironmentVariable("HOUSESTYLE_PANE_RESIZES"), out count)) count = 150;
            var at = "";
            var worst = 0.0; var worstAt = "";
            WithPanes(6, open =>
            {
                var random = new Random(630);
                foreach (var view in new[] { View.ByRule, View.ByFile, View.OneByOne })
                    using (var pane = open(view, new Size(320, 800)))
                        for (var i = 0; i < count / 3 + 1; i++)
                        {
                            int w = random.Next(120, 901), h = random.Next(120, 901);
                            at = view + " " + pane.Panel.Size + " to " + w + "x" + h + " (resize " + i + ")";
                            var work = Cycles();
                            pane.Resize(w, h);
                            work = (Cycles() - work) / 1e6;
                            if (work > worst) { worst = work; worstAt = at; }
                            Assert.True(work < 5000, at + " took " + work.ToString("0") + " million cycles");   // about 2 seconds of nothing else
                            var left = LeftBehind(pane.Panel).ToList();
                            Assert.True(left.Count == 0, at + ": " + string.Join(", ", left));
                        }
            });
            _out.WriteLine((count / 3 + 1) * 3 + " resizes, the most work " + worst.ToString("0") + " million cycles: " + worstAt);
        }

        [Theory]
        [InlineData(View.ByRule)]
        [InlineData(View.ByFile)]
        [InlineData(View.OneByOne)]
        public void ResizedManyTimes_LooksLikeANewPane(View view)
        {
            var sizes = new[] { new Size(320, 250), new Size(150, 520), new Size(500, 400), new Size(220, 340), new Size(320, 700) };
            WithPanes(6, open =>
            {
                var random = new Random(631);
                using (var used = open(view, new Size(900, 900)))
                    foreach (var size in sizes)
                    {
                        for (var i = 0; i < 6; i++)
                        {
                            int w = random.Next(120, 901), h = random.Next(120, 901);
                            used.Resize(w, h);
                        }
                        used.Resize(size.Width, size.Height);
                        using (var fresh = open(view, size))
                        {
                            var want = Describe(fresh.Panel); var got = Describe(used.Panel);
                            var differ = want.Except(got).Select(l => "new: " + l).Concat(got.Except(want).Select(l => "used: " + l)).ToList();
                            Assert.True(differ.Count == 0, view + " at " + size + "\n" + string.Join("\n", differ));
                        }
                    }
            });
        }

        /// <summary>Through sizes too small to show anything, as a pane has while Flare docks or hides it.</summary>
        [Theory]
        [InlineData(View.ByRule, "221x880 359x21 632x235 72x502 482x212")]
        [InlineData(View.ByRule, "40x40 200x0 0x0 831x463")]
        [InlineData(View.ByFile, "69x318 40x40 0x0 460x678")]
        [InlineData(View.OneByOne, "150x200 900x900 150x200 69x318 460x678")]
        [InlineData(View.OneByOne, "150x200 491x375 344x165 708x167 67x39 479x364")]
        public void AfterTinySizes_APaneLooksLikeANewOne(View view, string sizes)
        {
            WithPanes(6, open =>
            {
                var all = sizes.Split(' ').Select(s => s.Split('x').Select(int.Parse).ToArray()).ToList(); var last = all.Last();
                using (var used = open(view, new Size(900, 900)))
                using (var fresh = open(view, new Size(last[0], last[1])))
                {
                    foreach (var s in all) used.Resize(s[0], s[1]);
                    Settle();
                    var want = Describe(fresh.Panel); var got = Describe(used.Panel);
                    var differ = want.Except(got).Select(l => "new: " + l).Concat(got.Except(want).Select(l => "used: " + l)).ToList();
                    Assert.True(differ.Count == 0, string.Join("\n", differ));
                }
            });
        }

        private static List<string> Describe(FindingsPanel panel)
        {
            return All(panel).Where(c => c.Visible && c.Width > 0 && c.Height > 0).Select(c => Name(c) + " " + RectIn(panel, c) + " seen " + Seen(panel, c)).ToList();
        }

        // ---- what a resize costs ---------------------------------------------------------------------------------

        // The processor cycles of the pane's quickest resize over those of painting it once at its quickest. Cycles rather than
        // time, so waiting for a busy machine doesn't count, the quickest, so what else the machine did doesn't either, and over
        // the pane's own painting, so a faster machine changes both. In 4 runs on
        // 2026-12-30 the highest were 46.9, 12.3, 8.0 and 12.6 in the order below, and a pane that lays itself out twice for a resize
        // had 84.7, 21.8, 15.4 and 20.4. Each budget is about a third over the first and fails the second. A layout that is meant to
        // do more needs new numbers, measured the same way.
        [Theory]
        [InlineData(View.OneByOne, 320, 250, 6, 62)]
        [InlineData(View.ByRule, 500, 400, 6, 16)]
        [InlineData(View.ByRule, 320, 700, 30, 10.7)]
        [InlineData(View.ByFile, 150, 520, 6, 16.5)]
        public void AResize_StaysWithinItsBudget(View view, int width, int height, int issues, double budget)
        {
            WithPanes(issues, open =>
            {
                using (var pane = open(view, new Size(width, height)))
                {
                    var ms = new List<double>(); var ofPane = new List<double>(); var ofPainting = new List<double>();
                    for (var i = 0; i < 64; i++)
                    {
                        // Every other size is the one measured, and the one between is a drag of the pane's corner away.
                        int w = width + i % 2 * 12, h = height + i % 2 * 12;
                        var clock = Stopwatch.StartNew();
                        var work = Cycles();
                        pane.Resize(w, h);
                        work = Cycles() - work;
                        if (i >= 4) { ms.Add(clock.Elapsed.TotalMilliseconds); ofPane.Add(work); }
                        work = Cycles();
                        pane.Panel.Invalidate(true); pane.Panel.Update(); Application.DoEvents();
                        if (i >= 4) ofPainting.Add(Cycles() - work);
                    }
                    ms.Sort(); ofPane.Sort(); ofPainting.Sort();
                    var ratio = ofPane[0] / ofPainting[0];
                    var said = view + " " + width + "x" + height + " with " + issues + " issues: median " + ms[ms.Count / 2].ToString("0.0") + " ms, worst " + ms.Last().ToString("0.0") +
                               " ms over " + ms.Count + " resizes, " + ratio.ToString("0.0") + " times the work of painting it (median " + (ofPane[ofPane.Count / 2] / ofPainting[ofPainting.Count / 2]).ToString("0.0") + "; " + (ofPane[0] / 1e6).ToString("0.0") + " and " + (ofPainting[0] / 1e6).ToString("0.0") + " million cycles)";
                    _out.WriteLine(said);
                    Assert.True(ratio < budget, said + ", over the budget of " + budget);
                }
            });
        }

        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);

        /// <summary>The processor cycles this thread has used. Waiting for a busy machine isn't in it.</summary>
        private static double Cycles() { ulong n; QueryThreadCycleTime(GetCurrentThread(), out n); return n; }

        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] private static extern IntPtr OpenThread(uint access, bool inherit, uint id);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        private static void At(string step)
        {
            if (_atClock != null && _atClock.ElapsedMilliseconds > _slowest) { _slowest = _atClock.ElapsedMilliseconds; _slowestStep = Step(Cycles()); }
            _at = step; _atThread = GetCurrentThreadId(); _atCycles = Cycles(); _atClock = Stopwatch.StartNew();
        }

        private static string Step(double cycles) { return _at + ", " + _atClock.ElapsedMilliseconds + " ms and " + ((cycles - _atCycles) / 1e6).ToString("0") + " million cycles"; }

        private const int HangMs = 20000;   // a step, such as one resize, takes well under a second
        private static string _hung;

        private static bool Hangs() { var clock = _atClock; return clock != null && clock.ElapsedMilliseconds > HangMs; }

        private static string Stuck()
        {
            ulong now;
            var thread = OpenThread(0x0800 /* THREAD_QUERY_LIMITED_INFORMATION */, false, _atThread);
            QueryThreadCycleTime(thread, out now);
            CloseHandle(thread);
            _hung = "It was " + Step(now) + ".";
            return _hung;
        }

        // ---- panes -----------------------------------------------------------------------------------------------

        private sealed class Pane : IDisposable
        {
            public Form Form; public FindingsPanel Panel;
            /// <summary>Sizes the pane and lets it finish: the resize, what it posted, and the painting.</summary>
            public void Resize(int w, int h) { At("resizing " + Panel.Size + " to " + w + "x" + h); Panel.Size = new Size(w, h); Application.DoEvents(); }
            public void Dispose() { Form.Dispose(); }
        }

        /// <summary>
        /// Hands <paramref name="body"/> a way to open project reports with <paramref name="issues"/> issues, one a topic. The
        /// pane isn't docked, so a small screen (the hosted runner's) can't limit its size. Each step has a time limit of its own
        /// (<see cref="HangMs"/>) and the whole has none, because how long a test takes says only how busy the machine is.
        /// </summary>
        private void WithPanes(int issues, Action<Func<View, Size, Pane>> body, string topic = null, string rule = null)
        {
            var project = System.IO.Path.Combine(_root, "p" + _projects++);
            var content = System.IO.Path.Combine(project, "Content", "billpay");
            System.IO.Directory.CreateDirectory(content);
            System.IO.File.WriteAllText(System.IO.Path.Combine(project, "Billpay.flprj"), "");
            var files = Enumerable.Range(0, issues).Select(i => System.IO.Path.Combine(content, "t" + i + ".htm")).ToList();
            foreach (var f in files) System.IO.File.WriteAllText(f, topic ?? NarrowPaneTests.Topic);
            // A pane that hangs in one test hangs in the others too. They would only make the report late.
            Assert.True(_hung == null, "Not run: a pane hung in a test before this one. " + _hung);
            _atClock = null; _slowest = 0; _slowestStep = "";
            UiThread.Run(() => body((view, size) => { At("opening " + view + " at " + size); return Open(files, view, size, topic == null, rule); }), int.MaxValue, t => Stuck(), Hangs);
            _out.WriteLine("slowest step: " + _slowestStep);
        }

        private static Pane Open(List<string> files, View view, Size size, bool issues, string rule)
        {
            var runner = new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text("{\"findings\":[]}")(r)), new PromptBuilder(null), 1024, new NarrowPaneTests.LongRuleGuide(rule));
            var panel = FindingsPanel.ForProject(runner, FlareSimDocument.FromXml(NarrowPaneTests.Topic), () => runner, p => null, files, "Billpay");
            var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                  FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(900, 900), Font = SystemFonts.MessageBoxFont };
            panel.Size = size;
            form.Controls.Add(panel);
            form.Show();
            panel.Begin();
            Until(() => All(panel).OfType<Label>().Any(l => (l.Text ?? "").Contains("Linted ")) && All(panel).OfType<ProgressBar>().All(p => !p.Visible));
            if (view == View.ByFile) { All(panel).OfType<RadioButton>().Single(r => r.Text == "By file").PerformClick(); Settle(); }
            else All(panel).OfType<RadioButton>().Single(r => r.Text == "By rule").PerformClick();
            if (!issues) { Settle(); return new Pane { Form = form, Panel = panel }; }
            var list = ListOf(panel);
            Until(() => list.Items.Count > 0);
            list.Items[view == View.ByFile ? 1 : 0].Selected = true;
            Settle();
            if (view == View.OneByOne)
            {
                All(panel).OfType<Button>().Single(b => b.Visible && b.Text == "Review One by One").PerformClick();
                Settle();
                Assert.True(All(panel).OfType<WalkStrip>().Single().Visible, "no review one by one");
            }
            return new Pane { Form = form, Panel = panel };
        }

        private static void ToggleDetails(FindingsPanel panel) { All(panel).OfType<Button>().Single(b => b.AccessibleName == "Hide details" || b.AccessibleName == "Show details").PerformClick(); Settle(); }

        private static void Settle() { for (var i = 0; i < 5; i++) { Application.DoEvents(); Thread.Sleep(2); } }

        private static void Until(Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (!done()) { if (clock.ElapsedMilliseconds > 30000) throw new TimeoutException("The pane didn't finish linting."); Application.DoEvents(); Thread.Sleep(5); }
            Application.DoEvents();
        }

        private static ListView ListOf(FindingsPanel panel) { return All(panel).OfType<ListView>().Single(); }

        private static IEnumerable<Control> All(Control c) { foreach (Control k in c.Controls) { yield return k; foreach (var d in All(k)) yield return d; } }

        private static string Name(Control c) { return c.GetType().Name + " '" + (string.IsNullOrEmpty(c.Text) ? c.AccessibleName : c.Text.Split('\n')[0]) + "'"; }

        private static Rectangle RectIn(Control root, Control c) { return root.RectangleToClient(c.Parent.RectangleToScreen(c.Bounds)); }

        /// <summary>The part of a control that isn't cut off by anything it is in.</summary>
        private static Rectangle Seen(Control root, Control c)
        {
            var r = RectIn(root, c);
            for (var p = c.Parent; p != null; p = p == root ? null : p.Parent) r = Rectangle.Intersect(r, root.RectangleToClient(p.RectangleToScreen(p.ClientRectangle)));
            // What covers it: a part of the pane in front of the one it is in.
            var part = c;
            while (part.Parent != root) part = part.Parent;
            foreach (var over in root.Controls.Cast<Control>().Take(root.Controls.IndexOf(part)).Where(o => o.Visible))
            {
                var both = Rectangle.Intersect(r, over.Bounds);
                if (both.Width <= 0 || both.Height <= 0) continue;
                if (both.Top <= r.Top) r = Rectangle.FromLTRB(r.Left, both.Bottom, r.Right, Math.Max(both.Bottom, r.Bottom));
                else r = Rectangle.FromLTRB(r.Left, r.Top, r.Right, both.Top);
            }
            return r;
        }
    }
}

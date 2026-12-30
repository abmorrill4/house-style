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

        /// <summary>The buttons that must be in view: whole, on nothing that scrolls.</summary>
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
                    if (p is ScrollableControl && ((ScrollableControl)p).VerticalScroll.Visible) yield return name + " is in a part that scrolls";
            }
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
                            body.AutoScrollPosition = new Point(0, y); Settle();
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

        /// <summary>Shorter and shorter: the details are down to their first line before the rule's text loses any.</summary>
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
                    var seen = new List<Size>();   // the strip's and the details' heights
                    for (var h = 900; h >= 300; h -= 5)
                    {
                        pane.Resize(500, h);
                        if (scrolls.Any(p => p.VerticalScroll.Visible)) break;
                        seen.Add(new Size(strip.Height, details.Height));
                        var counter = All(strip).OfType<Label>().Single(l => l.Visible && l.Text == "1 of 6");
                        Assert.Equal(RectIn(pane.Panel, counter), Seen(pane.Panel, counter));
                    }
                    var least = seen.Min(s => s.Height);
                    Assert.Contains(seen, s => s.Width < full);
                    Assert.Contains(seen, s => s.Width == full && s.Height > least);
                    Assert.All(seen.Where(s => s.Width < full), s => Assert.Equal(least, s.Height));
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

        /// <summary>The seed is fixed, so a failure comes back. A pane that never returns fails when the watchdog runs out.</summary>
        [Fact]
        public void RandomResizes_NeverHang()
        {
            int count;
            if (!int.TryParse(Environment.GetEnvironmentVariable("HOUSESTYLE_PANE_RESIZES"), out count)) count = 150;
            var at = "";
            var worst = 0L; var worstAt = "";
            WithPanes(6, open =>
            {
                var random = new Random(630);
                foreach (var view in new[] { View.ByRule, View.ByFile, View.OneByOne })
                    using (var pane = open(view, new Size(320, 800)))
                        for (var i = 0; i < count / 3 + 1; i++)
                        {
                            int w = random.Next(120, 901), h = random.Next(120, 901);
                            at = view + " " + pane.Panel.Size + " to " + w + "x" + h + " (resize " + i + ")";
                            var clock = Stopwatch.StartNew();
                            pane.Resize(w, h);
                            if (clock.ElapsedMilliseconds > worst) { worst = clock.ElapsedMilliseconds; worstAt = at; }
                            Assert.True(clock.ElapsedMilliseconds < 2000, at + " took " + clock.ElapsedMilliseconds + " ms");
                        }
            }, 30000 + count * 150);
            _out.WriteLine((count / 3 + 1) * 3 + " resizes, slowest " + worst + " ms: " + worstAt);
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

        private static List<string> Describe(FindingsPanel panel)
        {
            return All(panel).Where(c => c.Visible && c.Width > 0 && c.Height > 0).Select(c => Name(c) + " " + RectIn(panel, c) + " seen " + Seen(panel, c)).ToList();
        }

        // ---- what a resize costs ---------------------------------------------------------------------------------

        // The processor cycles of the pane's median resize over those of painting it once. Cycles rather than time, so waiting
        // for a busy machine doesn't count, and over the pane's own painting, so a faster machine changes both. In 6 runs on
        // 2026-12-30, on a PC from 38% to fully busy, the highest were 10, 46.9, 10.6 and 14.3 in the order below, and GitHub's
        // machine was lower. The budget is one and a half times the highest. A pane that lays itself out four times for a
        // resize (23, 113, 32 and 27) is over it. A layout that is meant to do more needs new numbers, measured the same way.
        [Theory]
        [InlineData(View.ByRule, 320, 700, 30, 15)]
        [InlineData(View.OneByOne, 320, 250, 6, 70)]
        [InlineData(View.ByRule, 500, 400, 6, 16)]
        [InlineData(View.ByFile, 150, 520, 6, 21.5)]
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
                    var ratio = ofPane[ofPane.Count / 2] / ofPainting[ofPainting.Count / 2];
                    var said = view + " " + width + "x" + height + " with " + issues + " issues: median " + ms[ms.Count / 2].ToString("0.0") + " ms, worst " + ms.Last().ToString("0.0") +
                               " ms over " + ms.Count + " resizes, " + ratio.ToString("0.0") + " times the work of painting it";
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

        private static string Stuck()
        {
            ulong now;
            var thread = OpenThread(0x0800 /* THREAD_QUERY_LIMITED_INFORMATION */, false, _atThread);
            QueryThreadCycleTime(thread, out now);
            CloseHandle(thread);
            return "It was " + Step(now) + ".";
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
        /// pane isn't docked, so a small screen (the hosted runner's) can't limit its size.
        /// </summary>
        private void WithPanes(int issues, Action<Func<View, Size, Pane>> body, int timeoutMs = 60000)
        {
            var project = System.IO.Path.Combine(_root, "p" + _projects++);
            var content = System.IO.Path.Combine(project, "Content", "billpay");
            System.IO.Directory.CreateDirectory(content);
            System.IO.File.WriteAllText(System.IO.Path.Combine(project, "Billpay.flprj"), "");
            var files = Enumerable.Range(0, issues).Select(i => System.IO.Path.Combine(content, "t" + i + ".htm")).ToList();
            foreach (var f in files) System.IO.File.WriteAllText(f, NarrowPaneTests.Topic);
            _atClock = null; _slowest = 0; _slowestStep = "";
            UiThread.Run(() => body((view, size) => { At("opening " + view + " at " + size); return Open(files, view, size); }), timeoutMs, t => Stuck());
            _out.WriteLine("slowest step: " + _slowestStep);
        }

        private static Pane Open(List<string> files, View view, Size size)
        {
            var runner = new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text("{\"findings\":[]}")(r)), new PromptBuilder(null), 1024, new NarrowPaneTests.LongRuleGuide());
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

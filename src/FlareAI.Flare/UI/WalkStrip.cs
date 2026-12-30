using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// The strip above the list while one rule is walked place by place: the rule's title and severity, where you are
    /// ("12 of 48", announced), why and an example (3 lines, More opens the rest in place), and the rule-wide actions.
    /// It is as tall as its parts need. In a pane too short for that the example and then the reason lose whole lines, and More
    /// goes beside the counter. It never has a scroll box.
    /// </summary>
    internal sealed class WalkStrip : Panel
    {
        public const string KeyboardTip = "Press Enter to change, I to ignore, or N for the next one.";
        private const int ClampLines = 3;
        // The most lines the reason and the example show, as the strip gets shorter. The first keeps More under each text.
        private static readonly int[][] Levels = { new[] { 3, 3 }, new[] { 3, 3 }, new[] { 3, 2 }, new[] { 3, 1 }, new[] { 3, 0 }, new[] { 2, 0 }, new[] { 1, 0 }, new[] { 0, 0 },
                                                 new[] { 0, 0, 1 }, new[] { 0, 0, 2 }, new[] { 0, 0, 3 } };
        private const int RepeatedLevels = 3;   // the last ones, without the keys, the level and the rule's name

        private readonly Label _title, _severity, _reason, _example, _tip, _finished;
        private readonly LiveLabel _counter;
        private readonly LinkLabel _reasonMore, _exampleMore;
        private readonly Button _changeAll, _allRules, _nextRule;
        private readonly ToolTip _tips = new ToolTip();
        private bool _reasonOpen, _exampleOpen, _isFinished, _laying, _changeAllPinned, _nextRuleWanted;
        private string _reasonText = "", _exampleText = "";
        private int _level;
        private LinkLabel _bothMore;   // the More beside the counter, which opens both texts
        private readonly List<int> _tops = new List<int>();
        private readonly Dictionary<Label, KeyValuePair<string, int>> _heights = new Dictionary<Label, KeyValuePair<string, int>>();
        private int _heightsWidth;

        /// <summary>The pane sizes the strip (Fit, then PlaceAt). By itself the strip sets its own height.</summary>
        public bool PlacedByPane { get; set; }
        /// <summary>What the strip shows changed, so its height may have.</summary>
        public event EventHandler Changed;
        public Button ChangeAllButton { get { return _changeAll; } }
        public bool ChangeAllWanted { get; private set; }
        public string ChangeAllTip { get { return _tips.GetToolTip(_changeAll); } }

        public event EventHandler ChangeAllClicked;
        public event EventHandler AllRulesClicked;
        public event EventHandler NextRuleClicked;

        public WalkStrip()
        {
            Name = "Rule";
            AccessibleRole = AccessibleRole.Grouping;
            A11y.Name(this, "Rule");
            Font = SystemFonts.MessageBoxFont;
            Padding = new Padding(6, 4, 6, 4);
            Dock = DockStyle.Top;
            AutoScroll = false;

            _title = new Label { AutoSize = false, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold), UseMnemonic = false, TabStop = false };
            _severity = new Label { AutoSize = false, UseMnemonic = false, TabStop = false };
            _counter = new LiveLabel { AutoSize = false, UseMnemonic = false, TabStop = false };
            _reason = new Label { AutoSize = false, UseMnemonic = false, TabStop = false };
            _example = new Label { AutoSize = false, UseMnemonic = false, TabStop = false };
            _tip = new Label { AutoSize = false, UseMnemonic = false, TabStop = false, ForeColor = SystemColors.GrayText, Text = KeyboardTip };
            _finished = new Label { AutoSize = false, UseMnemonic = false, TabStop = false, Visible = false };
            _reasonMore = MoreLink("reason", () => { if (_bothMore == _reasonMore) _reasonOpen = _exampleOpen = true; else _reasonOpen = !_reasonOpen; Relayout(); });
            _exampleMore = MoreLink("example", () => { if (_bothMore == _exampleMore) _reasonOpen = _exampleOpen = true; else _exampleOpen = !_exampleOpen; Relayout(); });
            _changeAll = Btn("Change All…", "Replace every instance of this issue in every file. Opens a preview.", () => Raise(ChangeAllClicked));
            _allRules = Btn("All Rules", null, () => Raise(AllRulesClicked));
            _nextRule = Btn("Next Rule", "Review the next most frequent rule one by one.", () => Raise(NextRuleClicked));
            _nextRule.Visible = false;
            _changeAll.Visible = false;

            // Tab order inside the strip: the buttons, then the More/Less links.
            var order = new Control[] { _changeAll, _allRules, _nextRule, _reasonMore, _exampleMore };
            for (var i = 0; i < order.Length; i++) order[i].TabIndex = i;
            Controls.AddRange(new Control[] { _title, _severity, _counter, _reason, _reasonMore, _example, _exampleMore, _changeAll, _allRules, _nextRule, _tip, _finished });
            Resize += (s, e) => { if (!PlacedByPane) Relayout(); };
            FontChanged += (s, e) => { _heights.Clear(); Relayout(); };
            Disposed += (s, e) => _tips.Dispose();
            Relayout();
        }

        /// <summary>Shows a rule being walked.</summary>
        public void ShowWalk(string title, string severity, string reason, string example, int position, int total, int changeAllCount, string changeAllTooltip)
        {
            _isFinished = false;
            _reasonOpen = _exampleOpen = false;
            _title.Text = title ?? "";
            _severity.Text = A11y.SeverityLabel(severity);
            _reasonText = reason ?? "";
            _exampleText = FormatExample(example);
            SetCounter(position, total);
            _changeAll.Tag = changeAllTooltip;
            SetChangeAllCount(changeAllCount);
            if (!string.IsNullOrEmpty(changeAllTooltip)) _tips.SetToolTip(_changeAll, changeAllTooltip);
            else _tips.SetToolTip(_changeAll, "Replace every instance of this issue in every file. Opens a preview.");
            _nextRule.Visible = _nextRuleWanted = false;
            Relayout();
        }

        /// <summary>Shows that the rule is done, with Next Rule when another rule is waiting.</summary>
        public void ShowFinished(string message, bool nextRuleAvailable)
        {
            _isFinished = true;
            _finished.Text = message ?? "";
            _nextRule.Visible = _nextRuleWanted = nextRuleAvailable;
            ChangeAllWanted = false;
            Relayout();
        }

        /// <summary>Change All (n)… — hidden when nothing is left to change everywhere.</summary>
        public void SetChangeAllCount(int n)
        {
            ChangeAllWanted = n > 0 && !_isFinished;
            _changeAll.Text = "Change All (" + n + ")…";
            A11y.Name(_changeAll, "Change All (" + n + ")", "Opens a dialog.");
            Relayout();
        }

        /// <summary>Writes "12 of 48" into the announced counter.</summary>
        public void SetCounter(int position, int total) { _counter.Text = position + " of " + total; }

        private static string FormatExample(string example)
        {
            if (string.IsNullOrEmpty(example)) return "";
            var lines = example.Replace("\r", "").Split('\n');
            var o = new List<string>();
            for (var i = 0; i < lines.Length; i++)
            {
                var l = lines[i].Trim();
                if (l.Length == 0) continue;
                if (l[0] == '✗' || l[0] == '✓') o.Add(l);
                else o.Add((i == 0 ? "✗ " : "✓ ") + l);
            }
            return string.Join("\n", o.ToArray());
        }

        private static void Raise(EventHandler e) { if (e != null) e(null, EventArgs.Empty); }

        private LinkLabel MoreLink(string what, Action click)
        {
            var l = new LinkLabel { Text = "More", AutoSize = true, TabStop = true, Visible = false };
            l.LinkClicked += (s, e) => Safe.Run("More", click);
            A11y.Name(l, "Show more of the " + what);
            return l;
        }

        private Button Btn(string text, string tip, Action click)
        {
            var b = new Button { Text = text, AutoSize = false, TabStop = true };
            b.Click += (s, e) => Safe.Run(text, click);
            if (tip != null) _tips.SetToolTip(b, tip);
            return b;
        }

        private int S(int px) { return PaneRows.S(px, DeviceDpi / 96f); }

        private const TextFormatFlags Wrap = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

        /// <summary>
        /// The height at <paramref name="width"/> with as much of the reason and the example as <paramref name="max"/> leaves
        /// room for. With <paramref name="repeated"/>, the details are
        /// open and name the rule and its level too, so those lines and the keys can go after that. Only a strip without them is taller than <paramref name="max"/>. PlaceAt then shows it that way.
        /// </summary>
        public int Fit(int width, int max, bool changeAllPinned, bool repeated = false)
        {
            var levels = Levels.Length - (repeated ? 0 : RepeatedLevels);
            _changeAllPinned = changeAllPinned;
            var height = 0;
            for (_level = 0; _level < levels; _level++)
            {
                height = Arrange(width, false);
                if (height <= max || _isFinished) return height;
            }
            _level--;
            return height;
        }

        public void PlaceAt(Rectangle bounds)
        {
            _laying = true;
            SuspendLayout();
            try { if (Bounds != bounds) Bounds = bounds; Arrange(bounds.Width, true); }
            finally { ResumeLayout(false); _laying = false; }
        }

        /// <summary>The top of each part of the strip as last fitted.</summary>
        public IList<int> LineTops() { return _tops; }

        private void Relayout()
        {
            if (_laying || _title == null) return;
            if (PlacedByPane) { var changed = Changed; if (changed != null) changed(this, EventArgs.Empty); return; }
            if (Width <= Padding.Horizontal) return;
            PlaceAt(new Rectangle(Left, Top, Width, Fit(Width, int.MaxValue, false)));
        }

        private int TextHeight(Label l, string text, int width)
        {
            if (_heightsWidth != width) { _heights.Clear(); _heightsWidth = width; }
            KeyValuePair<string, int> known;
            if (_heights.TryGetValue(l, out known) && known.Key == text) return known.Value;
            var h = TextRenderer.MeasureText(text, l.Font, new Size(width, 0), Wrap).Height;
            _heights[l] = new KeyValuePair<string, int>(text, h);
            return h;
        }

        /// <summary>The parts top to bottom at this width and level: their height, and with <paramref name="place"/> puts them there.</summary>
        private int Arrange(int outerWidth, bool place)
        {
            var width = Math.Max(20, outerWidth - Padding.Horizontal);
            var top = Padding.Top;
            _tops.Clear();
            var dropped = _isFinished || Levels[_level].Length < 3 ? 0 : Levels[_level][2];
            if (place)
            {
                _title.Visible = dropped < 3; _severity.Visible = !_isFinished && dropped < 2; _tip.Visible = !_isFinished && dropped < 1;
                _counter.Visible = !_isFinished; _finished.Visible = _isFinished;
            }
            if (dropped < 3) top = PlaceLine(_title, top, width, place);
            if (_isFinished)
            {
                if (place) { _reason.Visible = _example.Visible = _reasonMore.Visible = _exampleMore.Visible = false; _bothMore = null; }
                top = PlaceLine(_finished, top, width, place) + S(2);
                return PlaceButtons(top, width, place) + Padding.Bottom;
            }
            if (dropped < 2) top = PlaceLine(_severity, top, width, place);
            var line = TextRenderer.MeasureText("Xg", _reason.Font).Height;
            int reasonAll = _reasonText.Length == 0 ? 0 : TextHeight(_reason, _reasonText, width), exampleAll = _exampleText.Length == 0 ? 0 : TextHeight(_example, _exampleText, width);
            // A line's tails reach a pixel into the next one.
            int reasonMax = Levels[_level][0] * line + Math.Min(1, Levels[_level][0]), exampleMax = Levels[_level][1] * line + Math.Min(1, Levels[_level][1]);
            bool reasonCut = !_reasonOpen && reasonAll > reasonMax, exampleCut = !_exampleOpen && exampleAll > exampleMax;
            // One More for both, beside the counter, where it takes no line of its own.
            var both = _level == 0 || !(reasonCut || exampleCut) ? null : !_reasonOpen ? _reasonMore : _exampleMore;
            var counterHeight = Math.Max(_counter.Font.Height, line);
            _tops.Add(top);
            if (place)
            {
                _bothMore = both;
                var counterWidth = width;
                if (both != null)
                {
                    both.Text = "More";
                    counterWidth = Math.Min(width - both.Width, TextRenderer.MeasureText(_counter.Text, _counter.Font).Width + S(8));
                    both.Location = new Point(Padding.Left + counterWidth, top);
                }
                _counter.SetBounds(Padding.Left, top, counterWidth, counterHeight);
            }
            top += both == null ? counterHeight + S(4) : Math.Max(counterHeight + S(4), both.Height);
            top = PlaceText(_reason, _reasonMore, _reasonText, _reasonOpen, reasonAll, reasonCut ? reasonMax : reasonAll, reasonCut, both, line, top, width, place);
            top = PlaceText(_example, _exampleMore, _exampleText, _exampleOpen, exampleAll, exampleCut ? exampleMax : exampleAll, exampleCut, both, line, top, width, place);
            top = PlaceButtons(top, width, place);
            return (dropped < 1 ? PlaceLine(_tip, top, width, place) : top) + Padding.Bottom;
        }

        /// <summary>A wrapped text, <paramref name="shown"/> px of it, with its own More or Less under it unless <paramref name="both"/> serves it.</summary>
        private int PlaceText(Label l, LinkLabel more, string text, bool open, int all, int shown, bool cut, LinkLabel both, int line, int top, int width, bool place)
        {
            var own = more != both && (cut && both == null || open && all > ClampLines * line);
            if (place)
            {
                l.Visible = shown > 0;
                if (l.Text != text) l.Text = text;
                more.Visible = own || more == both;
                if (own) more.Text = open ? "Less" : "More";
            }
            if (shown == 0) return top;
            _tops.Add(top);
            if (place) l.SetBounds(Padding.Left, top, width, shown);
            // With room, what comes next stays where a line cut in half would have ended.
            top += cut && _level == 0 ? Math.Max(shown, ClampLines * l.Font.Height) : shown;
            if (own)
            {
                _tops.Add(top);
                if (place) more.Location = new Point(Padding.Left, top);
                top += more.Height;
            }
            return top + S(4);
        }

        private int PlaceLine(Label l, int top, int width, bool place)
        {
            _tops.Add(top);
            var h = Math.Max(l.Font.Height, TextHeight(l, l.Text, width));
            if (place) l.SetBounds(Padding.Left, top, width, h);
            return top + h + S(2);
        }

        /// <summary>Buttons flow left to right and wrap below when the strip is narrow.</summary>
        private int PlaceButtons(int top, int width, bool place)
        {
            var changeAll = ChangeAllWanted && !_changeAllPinned;
            if (place) _changeAll.Visible = changeAll;
            var x = 0; var rowH = 0; var any = false;
            foreach (var b in new[] { _changeAll, _allRules, _nextRule })
            {
                if (b == _changeAll && !changeAll || b == _nextRule && !_nextRuleWanted) continue;
                var one = TextRenderer.MeasureText(b.Text, b.Font, Size.Empty, TextFormatFlags.NoPrefix);
                var w = Math.Min(width, one.Width + S(24));
                var h = Math.Max(one.Height + S(10), S(23));
                if (w >= width && one.Width + S(24) > width)
                    h = TextRenderer.MeasureText(b.Text, b.Font, new Size(width - S(16), 0), Wrap).Height + S(10);
                if (x > 0 && x + w > width) { top += rowH + S(4); x = 0; rowH = 0; }
                if (x == 0) _tops.Add(top);
                if (place) b.SetBounds(Padding.Left + x, top, w, h);
                x += w + S(4);
                rowH = Math.Max(rowH, h);
                any = true;
            }
            return any ? top + rowH + S(6) : top;
        }
    }
}

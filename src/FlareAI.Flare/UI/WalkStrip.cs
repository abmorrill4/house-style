using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// The strip above the list while one rule is walked place by place: the rule's title and severity, where you are
    /// ("12 of 48", announced), why and an example (3 lines, More opens the rest in place), and the rule-wide actions.
    /// It lays itself out to its width and is as tall as its parts need. Where that is more than <see cref="MaxHeight"/>
    /// it goes compact: the counter, severity and title share a line, the reason takes one, and the example and keyboard
    /// tip are left out, so the counter, the reason and the buttons stay in view in a short pane.
    /// </summary>
    internal sealed class WalkStrip : Panel
    {
        public const string KeyboardTip = "Press Enter to change, I to ignore, or N for the next one.";
        private const int ClampLines = 3;
        private bool _again;

        private readonly Label _title, _severity, _reason, _example, _tip, _finished;
        private readonly LiveLabel _counter;
        private readonly LinkLabel _reasonMore, _exampleMore;
        private readonly Button _changeAll, _allRules, _nextRule;
        private readonly ToolTip _tips = new ToolTip();
        private bool _reasonOpen, _exampleOpen, _isFinished, _laying;
        private string _reasonText = "", _exampleText = "";
        private int _maxHeight;

        /// <summary>The height of the compact strip: what it keeps however short the pane is.</summary>
        public int ControlsHeight { get; private set; }

        /// <summary>The tallest the strip gets (0 = no limit). A rule that needs more goes compact, and scrolls if that is not enough.</summary>
        public int MaxHeight
        {
            get { return _maxHeight; }
            set
            {
                if (_maxHeight == value) return;
                _maxHeight = value;
                if (_laying) _again = true;   // the pane answered the strip's own new height: lay out once more
                else Relayout();
            }
        }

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
            _reasonMore = MoreLink("reason", () => { _reasonOpen = !_reasonOpen; Relayout(); });
            _exampleMore = MoreLink("example", () => { _exampleOpen = !_exampleOpen; Relayout(); });
            _changeAll = Btn("Change All…", "Replace every instance of this issue in every file. Opens a preview.", () => Raise(ChangeAllClicked));
            _allRules = Btn("All Rules", null, () => Raise(AllRulesClicked));
            _nextRule = Btn("Next Rule", "Review the next most frequent rule one by one.", () => Raise(NextRuleClicked));
            _nextRule.Visible = false;
            _changeAll.Visible = false;

            // Tab order inside the strip: the buttons, then the More/Less links.
            var order = new Control[] { _changeAll, _allRules, _nextRule, _reasonMore, _exampleMore };
            for (var i = 0; i < order.Length; i++) order[i].TabIndex = i;
            Controls.AddRange(new Control[] { _title, _severity, _counter, _reason, _reasonMore, _example, _exampleMore, _changeAll, _allRules, _nextRule, _tip, _finished });
            Resize += (s, e) => Relayout();
            FontChanged += (s, e) => Relayout();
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
            _nextRule.Visible = false;
            Relayout();
        }

        /// <summary>Shows that the rule is done, with Next Rule when another rule is waiting.</summary>
        public void ShowFinished(string message, bool nextRuleAvailable)
        {
            _isFinished = true;
            _finished.Text = message ?? "";
            _nextRule.Visible = nextRuleAvailable;
            _changeAll.Visible = false;
            Relayout();
        }

        /// <summary>Change All (n)… — hidden when nothing is left to change everywhere.</summary>
        public void SetChangeAllCount(int n)
        {
            _changeAll.Visible = n > 0 && !_isFinished;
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

        /// <summary>Puts a wrapped text at the next row, clamped to 3 lines unless open; returns the next top.</summary>
        private int Place(Label l, LinkLabel more, string text, bool open, int top, int width)
        {
            l.Visible = text.Length > 0;
            if (more != null) more.Visible = false;
            if (text.Length == 0) return top;
            if (l.Text != text) l.Text = text;
            var full = TextRenderer.MeasureText(text, l.Font, new Size(width, 0), Wrap).Height;
            var max = l.Font.Height * ClampLines;
            var clamped = full > max + 1;
            var h = clamped && !open ? max : full;
            l.SetBounds(Padding.Left, top, width, h);
            top += h;
            if (more != null && clamped)
            {
                more.Text = open ? "Less" : "More";
                more.Visible = true;
                more.Location = new Point(Padding.Left, top);
                top += more.Height;
            }
            return top + S(4);
        }

        private int PlaceLine(Label l, int top, int width)
        {
            var h = Math.Max(l.Font.Height, TextRenderer.MeasureText(l.Text, l.Font, new Size(width, 0), Wrap).Height);
            l.Visible = true;
            l.SetBounds(Padding.Left, top, width, h);
            return top + h + S(2);
        }

        private void Relayout(int passes = 0)
        {
            if (_laying || _title == null) return;
            // The whole strip, not ClientSize: that already leaves out a scroll bar that is showing.
            var width = Width - Padding.Horizontal;
            if (width <= 0) return;
            _laying = true;
            _again = false;
            SuspendLayout();
            try
            {
                ControlsHeight = Arrange(width, true, false);
                var height = Arrange(width, false, _reasonOpen);
                var compact = MaxHeight > 0 && height > MaxHeight;
                if (compact) height = Arrange(width, true, _reasonOpen);
                var scrolls = MaxHeight > 0 && height > MaxHeight;
                // Beside a scroll bar there is less room, so it is placed again.
                if (scrolls) height = Arrange(Math.Max(20, width - SystemInformation.VerticalScrollBarWidth), compact, _reasonOpen);
                AutoScroll = scrolls;
                AutoScrollMinSize = scrolls ? new Size(0, height) : Size.Empty;
                var shown = scrolls ? MaxHeight : height;
                if (Height != shown) Height = shown;
            }
            finally { ResumeLayout(false); _laying = false; }
            if (_again && passes < 2) Relayout(passes + 1);
        }

        /// <summary>Places the parts top to bottom at <paramref name="width"/> and returns the height they take.</summary>
        private int Arrange(int width, bool compact, bool reasonOpen)
        {
            _title.AutoEllipsis = compact;
            _reason.AutoEllipsis = true;   // a clamped reason ends in an ellipsis, not mid word
            if (compact) return ArrangeCompact(width, reasonOpen);
            var top = Padding.Top + (AutoScroll ? AutoScrollPosition.Y : 0);
            var start = top - Padding.Top;
            top = PlaceLine(_title, top, width);
            if (!_isFinished)
            {
                top = PlaceLine(_severity, top, width);
                top = PlaceLine(_counter, top, width) + S(2);
            }
            else _severity.Visible = _counter.Visible = false;
            if (_isFinished)
            {
                _reason.Visible = _example.Visible = _reasonMore.Visible = _exampleMore.Visible = false;
                top = PlaceLine(_finished, top, width) + S(2);
                _tip.Visible = false;
            }
            else
            {
                _finished.Visible = false;
                top = Place(_reason, _reasonMore, _reasonText, reasonOpen, top, width);
                top = Place(_example, _exampleMore, _exampleText, _exampleOpen, top, width);
            }
            top = PlaceButtons(top, width, S(6));
            if (!_isFinished) { top = PlaceLine(_tip, top, width); }
            return top + Padding.Bottom - start;
        }

        /// <summary>The short pane's strip: "1 of 6  ▲ Warning  Title", the reason on one line, then the buttons and More.</summary>
        private int ArrangeCompact(int width, bool reasonOpen)
        {
            var top = S(2) + (AutoScroll ? AutoScrollPosition.Y : 0);
            var start = top - S(2);
            _example.Visible = _exampleMore.Visible = _tip.Visible = _reasonMore.Visible = false;
            _counter.Visible = _severity.Visible = !_isFinished;
            var x = 0;
            var line = _title.Font.Height;
            if (!_isFinished)
            {
                foreach (var l in new Label[] { _counter, _severity })
                {
                    var w = Math.Min(width, TextRenderer.MeasureText(l.Text, l.Font, Size.Empty, TextFormatFlags.NoPrefix).Width);
                    l.SetBounds(Padding.Left + x, top, w, line);
                    x += w + S(6);
                }
                if (width - x < S(80)) { top += line; x = 0; }   // a very narrow pane: the title gets its own line
            }
            _title.Visible = true;
            _title.SetBounds(Padding.Left + x, top, Math.Max(1, width - x), line);
            top += line + S(2);

            _finished.Visible = _isFinished;
            _reason.Visible = !_isFinished && _reasonText.Length > 0;
            var more = false;
            if (_isFinished) top = PlaceLine(_finished, top, width);
            else if (_reason.Visible)
            {
                if (_reason.Text != _reasonText) _reason.Text = _reasonText;
                var one = _reason.Font.Height;
                var full = TextRenderer.MeasureText(_reasonText, _reason.Font, new Size(width, 0), Wrap).Height;
                more = full > one + 1;
                var h = reasonOpen ? full : one;
                _reason.SetBounds(Padding.Left, top, width, h);
                top += h + S(2);
            }
            var buttons = top;
            top = PlaceButtons(top, width, S(2));
            if (more)
            {
                // More sits at the right of the button row, or on its own line when there is no room there.
                _reasonMore.Text = reasonOpen ? "Less" : "More";
                _reasonMore.Visible = true;
                var size = _reasonMore.PreferredSize;
                var right = 0;
                foreach (var b in new[] { _changeAll, _allRules, _nextRule }) if (b.Visible) right = Math.Max(right, b.Right);
                if (right + S(6) + size.Width <= Padding.Left + width && top > buttons)
                    _reasonMore.Location = new Point(Padding.Left + width - size.Width, top - S(2) - (S(23) + size.Height) / 2);
                else { _reasonMore.Location = new Point(Padding.Left, top); top += size.Height; }
            }
            return top + S(2) - start;
        }

        /// <summary>Buttons flow left to right and wrap below when the strip is narrow.</summary>
        private int PlaceButtons(int top, int width, int below)
        {
            var x = 0; var rowH = 0; var any = false;
            foreach (var b in new[] { _changeAll, _allRules, _nextRule })
            {
                if (!b.Visible) continue;
                var one = TextRenderer.MeasureText(b.Text, b.Font, Size.Empty, TextFormatFlags.NoPrefix);
                var w = Math.Min(width, one.Width + S(24));
                var h = Math.Max(one.Height + S(10), S(23));
                if (w >= width && one.Width + S(24) > width)
                    h = TextRenderer.MeasureText(b.Text, b.Font, new Size(width - S(16), 0), Wrap).Height + S(10);
                if (x > 0 && x + w > width) { top += rowH + S(4); x = 0; rowH = 0; }
                b.SetBounds(Padding.Left + x, top, w, h);
                x += w + S(4);
                rowH = Math.Max(rowH, h);
                any = true;
            }
            return any ? top + rowH + below : top;
        }
    }
}

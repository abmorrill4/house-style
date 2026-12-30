using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// Fix Grammar's list: each row shows the change in its sentence, what kind it is, how sure House Style is, and Change
    /// and Ignore. Where the window is narrow the two labels sit under the sentence.
    /// </summary>
    internal sealed class FixListView : Panel
    {
        private sealed class Line : Panel
        {
            public FixRow Fix;
            public CardTextBox Sentence;
            public Label Kind, Confidence;
            public FlowLayoutPanel Buttons;
            public Button Change, Ignore;
        }

        private readonly Label _empty, _changeHead, _kindHead, _confidenceHead;
        private readonly ToolTip _tips = new ToolTip();
        private bool _arranging;

        public event Action<FixRow> ChangeClicked;
        public event Action<FixRow> IgnoreClicked;

        public FixListView()
        {
            AutoScroll = true;
            BackColor = SystemColors.Window;
            _empty = new Label { Text = "Nothing left to change.", AutoSize = true, ForeColor = SystemColors.GrayText, Left = 4, Top = 4, Visible = false };
            _changeHead = Head("Change");
            _kindHead = Head("Kind");
            _confidenceHead = Head("Confidence");
            Controls.AddRange(new Control[] { _empty, _changeHead, _kindHead, _confidenceHead });
        }

        private static Label Head(string text) { return new Label { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, Visible = false }; }

        private IEnumerable<Line> Lines { get { return Controls.OfType<Line>(); } }

        /// <summary>Shows these rows. Rows already there stay, so the place in the list is kept.</summary>
        public void Fill(IList<FixRow> rows)
        {
            SuspendLayout();
            foreach (var line in Lines.Where(l => !rows.Contains(l.Fix)).ToList())
            {
                Controls.Remove(line);
                line.Dispose();
            }
            foreach (var row in rows.Where(r => Lines.All(l => l.Fix != r)).ToList())
                Controls.Add(NewLine(row));
            _empty.Visible = rows.Count == 0;
            var n = 0;
            foreach (var line in Lines)
            {
                ShowSentence(line);   // the sentence may have been corrected since the row was made
                line.Change.AccessibleDescription = line.Ignore.AccessibleDescription = Spoken(line.Fix);
                line.TabIndex = n++;
                var of = ", " + n + " of " + rows.Count;
                line.Change.AccessibleName = "Change" + of;
                line.Ignore.AccessibleName = "Ignore" + of;
            }
            ResumeLayout();
            Arrange();
        }

        /// <summary>What the list says with no rows. Nothing, where the line above already says why.</summary>
        public string Empty { set { _empty.Text = value; } }

        /// <summary>Each row's Change and Ignore, in the order they are read.</summary>
        public IEnumerable<Button> RowButtons { get { return Lines.SelectMany(l => new[] { l.Change, l.Ignore }); } }

        public int IndexOf(FixRow row) { return Lines.ToList().FindIndex(l => l.Fix == row); }

        /// <summary>
        /// Puts the focus on the Change of the row now at <paramref name="index"/>, or of the last row when there is none
        /// there. False when no rows are left.
        /// </summary>
        public bool FocusRow(int index)
        {
            var lines = Lines.ToList();
            if (lines.Count == 0) return false;
            var line = lines[Math.Max(0, Math.Min(index, lines.Count - 1))];
            line.Change.Select();
            ScrollControlIntoView(line);
            return true;
        }

        /// <summary>The height that shows every row at <paramref name="width"/>.</summary>
        public int HeightFor(int width)
        {
            Width = width;
            Arrange();
            var lines = Lines.ToList();
            return lines.Count == 0 ? _empty.Height + 8 : lines.Sum(l => l.Height + Gap) + Gap + (_changeHead.Visible ? _changeHead.Height + Gap : 0);
        }

        private int Gap { get { return Math.Max(4, Font.Height / 2); } }

        private Line NewLine(FixRow row)
        {
            var line = new Line { Fix = row };
            line.Sentence = DiffView.CreateFull();
            line.Sentence.TabStop = false;
            line.Kind = new Label { Text = row.Kind, AutoSize = false, UseMnemonic = false };
            line.Confidence = new Label { Text = row.Level.ToString(), AutoSize = false, ForeColor = SystemColors.GrayText };
            // The size and spacing of Change and Ignore in the House Style Issues pane.
            var size = new Size(Font.Height * 4 + 3, Font.Height + 6);
            line.Change = new Button { Text = "Change", Size = size, Margin = new Padding(0, 0, 6, 0), TabIndex = 0 };
            line.Ignore = new Button { Text = "Ignore", Size = size, Margin = Padding.Empty, TabIndex = 1 };
            line.Change.Click += (o, e) => { var h = ChangeClicked; if (h != null) h(row); };
            line.Ignore.Click += (o, e) => { var h = IgnoreClicked; if (h != null) h(row); };
            _tips.SetToolTip(line.Change, "Make the change in the topic as a tracked change.");
            _tips.SetToolTip(line.Ignore, "Leave the text as it is.");
            line.Buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            line.Buttons.Controls.AddRange(new Control[] { line.Change, line.Ignore });
            line.Controls.AddRange(new Control[] { line.Sentence, line.Kind, line.Confidence, line.Buttons });
            var handle = line.Sentence.Handle;   // the marks and the height need the box's own handle
            return line;
        }

        private static void ShowSentence(Line line)
        {
            line.Sentence.Clear();
            DiffView.Segments(line.Sentence, line.Fix.Change.Context, false);
            line.Sentence.Select(0, 0);
        }

        /// <summary>The change as a screen reader hears it, where the struck and underlined words can't be seen.</summary>
        private static string Spoken(FixRow row)
        {
            var was = new StringBuilder();
            var now = new StringBuilder();
            foreach (var part in row.Change.Context)
            {
                if (part.Kind != DiffKind.Inserted) was.Append(part.Text);
                if (part.Kind != DiffKind.Deleted) now.Append(part.Text);
            }
            return "Changes \"" + was + "\" to \"" + now + "\". " + row.Kind + ". " + row.Level + " confidence.";
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            Arrange();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            BeginInvoke((Action)Arrange);
        }

        private void Arrange()
        {
            if (_arranging || _empty == null) return;
            _arranging = true;
            try
            {
                // Measured from the panel's own width, and with scrolling off while the rows move, so that rows left wide
                // from before can't bring up a sideways scroll bar.
                var scrolled = -AutoScrollPosition.Y;
                AutoScroll = false;
                var gap = Gap;
                var width = Math.Max(1, Width - SystemInformation.VerticalScrollBarWidth - gap * 2);
                var lines = Lines.ToList();
                var kind = lines.Select(l => TextRenderer.MeasureText(l.Kind.Text, Font).Width + gap).Concat(new[] { TextRenderer.MeasureText("Extra word", Font).Width + gap }).Max();
                var level = TextRenderer.MeasureText("Confidence", Font).Width + gap;
                var buttons = lines.Count == 0 ? 0 : lines[0].Buttons.PreferredSize.Width;
                var columns = width - buttons - gap - kind - level - gap * 2;
                var wide = columns >= Font.Height * 14;
                var column = Math.Max(1, wide ? columns : width - buttons - gap);
                _changeHead.Visible = _kindHead.Visible = _confidenceHead.Visible = wide && lines.Count > 0;
                var top = gap;
                if (wide && lines.Count > 0)
                {
                    _changeHead.Location = new Point(gap, top);
                    _kindHead.Location = new Point(gap + column + gap, top);
                    _confidenceHead.Location = new Point(gap + column + gap + kind + gap, top);
                    top += _changeHead.Height + gap;
                }
                foreach (var line in lines)
                {
                    var size = line.Buttons.PreferredSize;
                    line.Sentence.SetBounds(0, 0, column, Font.Height + 4);
                    line.Sentence.RightMargin = Math.Max(1, column - 4);   // a box made narrower doesn't wrap again by itself
                    var text = Math.Max(Font.Height + 4, line.Sentence.ContentHeight());
                    line.Sentence.Height = text;
                    var row = Font.Height + 2;
                    if (wide)
                    {
                        line.Kind.SetBounds(column + gap, 2, kind, row);
                        line.Confidence.SetBounds(column + gap + kind + gap, 2, level, row);
                    }
                    else
                    {
                        line.Kind.SetBounds(0, text, kind, row);
                        line.Confidence.SetBounds(kind + gap, text, level, row);
                    }
                    var height = Math.Max(wide ? text : text + row, size.Height);
                    line.Buttons.Location = new Point(width - size.Width, (height - size.Height) / 2);
                    line.SetBounds(gap, top, width, height);
                    top += height + gap;
                }
                AutoScroll = true;
                AutoScrollPosition = new Point(0, scrolled);
            }
            finally { _arranging = false; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tips.Dispose();
            base.Dispose(disposing);
        }
    }
}

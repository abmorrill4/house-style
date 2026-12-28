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
    /// Fix Grammar's suggestions in the result window: each row shows the change in its sentence, why it is left to the
    /// writer, and Change and Ignore.
    /// </summary>
    internal sealed class SuggestionList : Panel
    {
        private sealed class Row : Panel
        {
            public Suggestion Suggestion;
            public CardTextBox Text;
            public Label Reason;
            public FlowLayoutPanel Buttons;
            public Button Change, Ignore;
        }

        private readonly Label _empty;
        private readonly ToolTip _tips = new ToolTip();
        private bool _arranging;

        public event Action<Suggestion> ChangeClicked;
        public event Action<Suggestion> IgnoreClicked;

        public SuggestionList()
        {
            AutoScroll = true;
            BackColor = SystemColors.Window;
            _empty = new Label { Text = "No suggestions left.", AutoSize = true, ForeColor = SystemColors.GrayText, Left = 4, Top = 4, Visible = false };
            Controls.Add(_empty);
        }

        private IEnumerable<Row> Rows { get { return Controls.OfType<Row>(); } }

        /// <summary>Shows these suggestions. Rows already there stay, so the place in the list is kept.</summary>
        public void Fill(IList<Suggestion> suggestions)
        {
            SuspendLayout();
            foreach (var row in Rows.Where(r => !suggestions.Contains(r.Suggestion)).ToList())
            {
                Controls.Remove(row);
                row.Dispose();
            }
            foreach (var s in suggestions.Where(s => Rows.All(r => r.Suggestion != s)).ToList())
                Controls.Add(NewRow(s));
            _empty.Visible = suggestions.Count == 0;
            var n = 0;
            foreach (var row in Rows)
            {
                Paint(row);   // the sentence may have been corrected since the row was made
                row.Change.AccessibleDescription = row.Ignore.AccessibleDescription = Spoken(row.Suggestion);
                row.TabIndex = n++;
                var of = ", suggestion " + n + " of " + suggestions.Count;
                row.Change.AccessibleName = "Change" + of;
                row.Ignore.AccessibleName = "Ignore" + of;
            }
            ResumeLayout();
            Arrange();
        }

        /// <summary>Each row's Change and Ignore, in the order they are read.</summary>
        public IEnumerable<Button> RowButtons { get { return Rows.SelectMany(r => new[] { r.Change, r.Ignore }); } }

        public int IndexOf(Suggestion s) { return Rows.ToList().FindIndex(r => r.Suggestion == s); }

        /// <summary>
        /// Puts the focus on the Change of the row now at <paramref name="index"/>, or of the last row when there is none
        /// there. False when no rows are left.
        /// </summary>
        public bool FocusRow(int index)
        {
            var rows = Rows.ToList();
            if (rows.Count == 0) return false;
            var row = rows[Math.Max(0, Math.Min(index, rows.Count - 1))];
            row.Change.Select();
            ScrollControlIntoView(row);
            return true;
        }

        /// <summary>The height that shows every row at <paramref name="width"/>.</summary>
        public int HeightFor(int width)
        {
            Width = width;
            Arrange();
            var gap = RowGap;
            var rows = Rows.ToList();
            return rows.Count == 0 ? _empty.Height + 8 : rows.Sum(r => r.Height + gap) + gap;
        }

        private int RowGap { get { return Math.Max(4, Font.Height / 2); } }

        private Row NewRow(Suggestion s)
        {
            var row = new Row { Suggestion = s };
            row.Text = DiffView.CreateFull();
            row.Text.TabStop = false;
            row.Reason = new Label { Text = s.Reason, ForeColor = SystemColors.GrayText, AutoSize = false, UseMnemonic = false };
            // The size and spacing of Change and Ignore in the House Style Issues pane.
            var size = new Size(Font.Height * 4 + 3, Font.Height + 6);
            row.Change = new Button { Text = "Change", Size = size, Margin = new Padding(0, 0, 6, 0), TabIndex = 0 };
            row.Ignore = new Button { Text = "Ignore", Size = size, Margin = Padding.Empty, TabIndex = 1 };
            row.Change.Click += (o, e) => { var h = ChangeClicked; if (h != null) h(s); };
            row.Ignore.Click += (o, e) => { var h = IgnoreClicked; if (h != null) h(s); };
            _tips.SetToolTip(row.Change, "Make the change in the topic as a tracked change.");
            _tips.SetToolTip(row.Ignore, "Leave the text as it is.");
            row.Buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            row.Buttons.Controls.AddRange(new Control[] { row.Change, row.Ignore });
            row.Controls.AddRange(new Control[] { row.Text, row.Reason, row.Buttons });
            var handle = row.Text.Handle;   // the marks and the height need the box's own handle
            return row;
        }

        private static void Paint(Row row)
        {
            row.Text.Clear();
            DiffView.Segments(row.Text, row.Suggestion.Context, false);
            row.Text.Select(0, 0);
        }

        /// <summary>The change as a screen reader hears it, where the struck and underlined words can't be seen.</summary>
        private static string Spoken(Suggestion s)
        {
            var was = new StringBuilder();
            var now = new StringBuilder();
            foreach (var part in s.Context)
            {
                if (part.Kind != DiffKind.Inserted) was.Append(part.Text);
                if (part.Kind != DiffKind.Deleted) now.Append(part.Text);
            }
            return "Changes \"" + was + "\" to \"" + now + "\". " + s.Reason;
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
                var gap = RowGap;
                var width = Math.Max(1, Width - SystemInformation.VerticalScrollBarWidth - gap * 2);
                var top = gap;
                foreach (var row in Rows)
                {
                    // The sentence over its reason, with Change and Ignore to their right.
                    var buttons = row.Buttons.PreferredSize;
                    var column = Math.Max(1, width - buttons.Width - gap);
                    row.Text.SetBounds(0, 0, column, Font.Height + 4);
                    row.Text.RightMargin = Math.Max(1, column - 4);   // a box made narrower doesn't wrap again by itself
                    var text = Math.Max(Font.Height + 4, row.Text.ContentHeight());
                    row.Text.Height = text;
                    var reason = TextRenderer.MeasureText(row.Reason.Text, row.Reason.Font, new Size(column, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 2;
                    row.Reason.SetBounds(0, text, column, reason);
                    var height = Math.Max(text + reason, buttons.Height);
                    row.Buttons.Location = new Point(width - buttons.Width, (height - buttons.Height) / 2);
                    row.SetBounds(gap, top, width, height);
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

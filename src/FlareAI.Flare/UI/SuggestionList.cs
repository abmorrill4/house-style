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
            var focused = Rows.ToList().FindIndex(r => r.ContainsFocus);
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
            var next = Rows.ElementAtOrDefault(Math.Min(Math.Max(focused, 0), suggestions.Count - 1));
            if (focused >= 0 && next != null) next.Change.Focus();
        }

        private Row NewRow(Suggestion s)
        {
            var row = new Row { Suggestion = s };
            row.Text = DiffView.CreateFull();
            row.Text.TabStop = false;
            row.Reason = new Label { Text = s.Reason, ForeColor = SystemColors.GrayText, AutoSize = false, UseMnemonic = false };
            row.Change = new Button { Text = "Change", AutoSize = true, TabIndex = 0 };
            row.Ignore = new Button { Text = "Ignore", AutoSize = true, TabIndex = 1 };
            row.Change.Click += (o, e) => { var h = ChangeClicked; if (h != null) h(s); };
            row.Ignore.Click += (o, e) => { var h = IgnoreClicked; if (h != null) h(s); };
            _tips.SetToolTip(row.Change, "Make the change in the topic as a tracked change.");
            _tips.SetToolTip(row.Ignore, "Leave the text as it is.");
            row.Buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty };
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
                var gap = Font.Height / 2;
                var width = Math.Max(1, ClientSize.Width - SystemInformation.VerticalScrollBarWidth - gap);
                var top = AutoScrollPosition.Y + gap / 2;
                foreach (var row in Rows)
                {
                    row.Text.SetBounds(0, 0, width, Font.Height + 4);
                    var text = Math.Max(Font.Height + 4, row.Text.ContentHeight());
                    row.Text.Height = text;
                    var reason = TextRenderer.MeasureText(row.Reason.Text, row.Reason.Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 2;
                    row.Reason.SetBounds(0, text, width, reason);
                    row.Buttons.MaximumSize = new Size(width, 0);
                    row.Buttons.Location = new Point(0, text + reason);
                    var height = text + reason + row.Buttons.PreferredSize.Height;
                    row.SetBounds(gap / 2, top, width, height);
                    top += height + gap;
                }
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

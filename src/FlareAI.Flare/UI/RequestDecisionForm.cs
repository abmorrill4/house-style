using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using FlareAI.Core.Actions;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// An owner decides one request (from Tune style guide): what was asked, why, and the evidence; the owner may adjust
    /// the proposal (level, wording, the rule to add) before approving, or decline with a note for the writer.
    /// </summary>
    internal sealed class RequestDecisionForm : Form
    {
        private readonly GuideRequest _r;
        private readonly ComboBox _setting;
        private readonly TextBox _wording, _note;

        /// <summary><see cref="RequestStatus.Approved"/> or <see cref="RequestStatus.Declined"/>.</summary>
        public string Decision { get; private set; }
        public string Note { get { return _note.Text.Trim(); } }

        /// <summary>The proposal as the owner approves it.</summary>
        public RequestDecision Edits
        {
            get
            {
                return new RequestDecision
                {
                    Note = Note,
                    Setting = _setting == null ? null : FlareAI.Core.Severity.Normalize((string)_setting.SelectedItem),
                    Wording = _wording == null ? null : _wording.Text.Trim(),
                    Candidate = _r.Candidate
                };
            }
        }

        /// <summary>How many lines the text takes at this width, counting wrapped ones.</summary>
        private static int Lines(string text, Font font, int width)
        {
            var size = TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            return Math.Max(1, (size.Height + font.Height - 1) / font.Height);
        }

        /// <param name="details">What the request says, with its evidence, one line each.</param>
        public RequestDecisionForm(GuideRequest r, Func<IList<string>> details)
        {
            _r = r;
            Text = "House Style — Decide a request";
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            const int W = 556;
            var y = 12;
            var bold = new Font(Font, FontStyle.Bold);
            var titleHeight = Math.Min(2, Lines(r.Title, bold, W)) * bold.Height + 2;
            var title = new Label { Text = r.Title, Left = 12, Top = y, Width = W, Height = titleHeight, AutoEllipsis = true, Font = bold };
            Controls.Add(title); y += titleHeight + 6;
            var info = new TextBox { Left = 12, Top = y, Width = W, Multiline = true, ReadOnly = true };
            var restore = GuideRequests.HoldRule(r);
            FormClosed += (s, e) => { if (Decision != RequestStatus.Approved || DialogResult != DialogResult.OK) restore(); };
            Action show = () => info.Text = string.Join(Environment.NewLine, new List<string>(details()).ToArray());
            show();
            // As tall as what it says, with a scroll bar only past what fits a small screen.
            var needed = (info.GetLineFromCharIndex(info.TextLength) + 1) * Font.Height + 6;   // counts wrapped lines, as the box draws them
            info.Height = Math.Max(60, Math.Min(needed, 260));
            if (needed > info.Height) info.ScrollBars = ScrollBars.Vertical;
            Controls.Add(info); y += info.Height + 8;
            if (r.Kind == RequestKinds.TurnOff || r.Kind == RequestKinds.Severity || r.Kind == RequestKinds.ProjectException)
            {
                Controls.Add(new Label { Text = "Set the rule to:", Left = 12, Top = y + 4, Width = 110 });
                _setting = new ComboBox { Left = 124, Top = y, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
                _setting.Items.AddRange(new object[] { "Disabled", "Suggestion", "Warning", "Error" });
                _setting.SelectedItem = FlareAI.Core.Severity.Label(r.Setting ?? "off");
                if (_setting.SelectedIndex < 0) _setting.SelectedIndex = 0;
                Controls.Add(_setting); y += 34;
                A11y.Name(_setting, "Set the rule to", "Change the level before approving, if you like.");
            }
            if (r.Kind == RequestKinds.Wording)
            {
                Controls.Add(new Label { Text = "New wording (edit before approving, if you like):", Left = 12, Top = y, Width = W });
                _wording = new TextBox { Left = 12, Top = y + 20, Width = W, Height = 48, Multiline = true, Text = r.Wording ?? "" };
                Controls.Add(_wording); y += 74;
                A11y.Name(_wording, "New wording");
            }
            if (r.Kind == RequestKinds.AddRule && r.Candidate != null)
            {
                var edit = new Button { Text = "Edit the rule…", Left = 12, Top = y, AutoSize = true };
                edit.Click += (s, e) => { AddRuleFlow.Review(this, r.Candidate); title.Text = r.Title; show(); };
                Controls.Add(edit); y += 34;
                A11y.Name(edit, "Edit the rule", "Change the rule's text, Avoid, Use, level or reason before approving.");
            }
            Controls.Add(new Label { Text = "Note to the writer (optional, but it helps them most when you decline):", Left = 12, Top = y, Width = W });
            _note = new TextBox { Left = 12, Top = y + 20, Width = W, Height = 48, Multiline = true };
            Controls.Add(_note); y += 76;
            var approve = new Button { Text = "Approve", Left = 12 + W - 75 * 3 - 12, Top = y, Width = 75 };
            var decline = new Button { Text = "Decline", Left = 12 + W - 75 * 2 - 6, Top = y, Width = 75 };
            var cancel = new Button { Text = "Cancel", Left = 12 + W - 75, Top = y, Width = 75, DialogResult = DialogResult.Cancel };
            approve.Click += (s, e) => { Decision = RequestStatus.Approved; DialogResult = DialogResult.OK; };
            decline.Click += (s, e) => { Decision = RequestStatus.Declined; DialogResult = DialogResult.OK; };
            Controls.Add(approve); Controls.Add(decline); Controls.Add(cancel);
            ClientSize = new Size(W + 24, y + 40);
            CancelButton = cancel;
            // Opens with nothing selected, ready for the note.
            Shown += (s, e) => { info.Select(0, 0); _note.Focus(); };
            A11y.Name(info, "The request", "What was asked, why, and the evidence.");
            A11y.Name(_note, "Note to the writer", "Optional. The writer sees it with your answer the next time they lint.");
            A11y.Name(approve, "Approve", r.Kind == RequestKinds.ProjectException
                ? "Approves the exception. It's written into the writer's project the next time they lint."
                : "Makes the change in the style guide now.");
            A11y.Name(decline, "Decline", "Nothing changes. The writer sees your note.");
            A11y.Apply(this);
        }
    }
}

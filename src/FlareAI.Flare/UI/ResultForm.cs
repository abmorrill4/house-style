using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// Runs the action on a BackgroundWorker (net40-friendly), shows progress, then either the findings list
    /// (Check style) or the proposed XHTML with Apply/Cancel (Rewrite/Ask). Apply is only enabled when the
    /// validator passed; the DOM write happens on the UI thread after the dialog closes.
    /// </summary>
    public sealed class ResultForm : Form
    {
        private readonly ActionRunner _runner;
        private readonly IDocumentAdapter _doc;
        private readonly ActionKind _kind;
        private readonly string _instruction;
        private readonly string _title;

        private readonly Label _status;
        private readonly ProgressBar _progress;
        private readonly TextBox _output;
        private readonly RichTextBox _diff;
        private readonly CheckBox _showXml;
        private readonly Button _apply, _close;
        private readonly ToolTip _tips = new ToolTip();
        private readonly BackgroundWorker _worker;
        private RewriteProposal _proposal;
        private readonly IList<XmlNode> _blocks;

        /// <summary>False when rewriting a style-guide topic (see <see cref="ActionRunner.Rewrite(IDocumentAdapter, IList{XmlNode}, string, bool)"/>).</summary>
        public bool Lint { get; set; } = true;

        /// <summary>The route for wording edits: "rewrite", or "draft" for owner edits to the style guide.</summary>
        public string Task { get; set; } = "rewrite";

        /// <summary>The instruction only corrects errors (<see cref="RewritePreset.CorrectsOnly"/>).</summary>
        public bool CorrectsOnly { get; set; }

        // Fix Grammar's groups: the corrections, the suggestions and what was left out.
        private Label _correctionsHeading, _suggestionsHeading, _leftOutHeading;
        private SuggestionList _suggestions;
        private Panel _leftOut;
        private Control _bar;
        private bool _corrections, _arranging;

        private bool _restructuring;
        private readonly Button _restructure;

        /// <summary>After OK: what was applied, for the caller's status line.</summary>
        public string AppliedSummary { get; private set; }
        /// <summary>After OK: what to tell the writer when only some of the changes were made, else null.</summary>
        public string Shortfall { get { return _proposal == null ? null : _proposal.Shortfall; } }

        public ResultForm(string title, ActionRunner runner, IDocumentAdapter doc, ActionKind kind, string instruction)
            : this(title, runner, doc, kind, instruction, null) { }

        /// <param name="blocks">Rewrite these blocks instead of the editor selection (used by the findings list).</param>
        public ResultForm(string title, ActionRunner runner, IDocumentAdapter doc, ActionKind kind, string instruction, IList<XmlNode> blocks)
        {
            _runner = runner; _doc = doc; _kind = kind; _instruction = instruction; _title = title; _blocks = blocks;

            Text = "House Style — " + title;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(760, 520);
            MinimumSize = new Size(500, 220);
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;

            _status = new LiveLabel { Left = 12, Top = 10, Width = 736, Height = 48, Text = "Contacting model…", Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _progress = new ProgressBar { Left = 12, Top = 60, Width = 736, Height = 14, Style = ProgressBarStyle.Marquee, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _output = new TextBox { Left = 12, Top = 78, Width = 736, Height = 392, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = new Font(FontFamily.GenericMonospace, 9f), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            _diff = DiffView.Create();
            _diff.SetBounds(12, 78, 736, 392);
            _diff.Anchor = _output.Anchor;
            _diff.Visible = false;
            _showXml = new CheckBox { Text = "Show the markup", AutoSize = true, Visible = false, Anchor = AnchorStyles.Left, TabIndex = 0 };
            _showXml.CheckedChanged += (s, e) => { _output.Visible = _showXml.Checked; _diff.Visible = !_showXml.Checked; FitToContent(); };
            _restructure = new Button { Text = "Restructure Instead…", AutoSize = true, Visible = false, TabIndex = 0 };
            _apply = new Button { Text = "Change", AutoSize = true, Enabled = false, TabIndex = 1 };
            _tips.SetToolTip(_apply, "Make the change in the topic as a tracked change.");
            _close = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel, TabIndex = 2 };
            // The buttons size to their text and keep their margins at any scaling, so one can't cover another.
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = Padding.Empty, TabIndex = 1 };
            buttons.Controls.AddRange(new Control[] { _close, _apply, _restructure });
            var bar = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Padding = new Padding(9, 4, 9, 6) };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.Controls.Add(_showXml, 0, 0);
            bar.Controls.Add(buttons, 1, 0);
            _restructure.Click += (s, e) =>
            {
                // The wording-only path said the task needs structural edits: ask for XHTML (validated) instead.
                _restructuring = true;
                _restructure.Visible = false; _apply.Enabled = false; _progress.Visible = true;
                _status.Text = "Asking for a structural edit…";
                _worker.RunWorkerAsync();
            };
            _apply.Click += (s, e) => OnApply();
            Controls.AddRange(new Control[] { _status, _progress, _diff, _output, bar });
            CancelButton = _close;
            _bar = bar;
            ClientSizeChanged += (s, e) => LayoutGroups();
            A11y.Name(_output, "Suggested markup", "Read-only view of the suggested markup.");
            A11y.Name(_diff, "Suggested change", "Read-only view of the text with removed words struck through and added words underlined.");
            A11y.Name(_progress, "Progress");
            A11y.Apply(this);

            if (kind == ActionKind.Question)
            {
                // An answer is text to read. Nothing here can change the topic: no Change button, no markup view.
                Text = "House Style — Answer";
                _apply.Visible = false; _apply.Enabled = false;
                _restructure.Visible = false;
                _showXml.Visible = false;
                _output.Font = SystemFonts.MessageBoxFont;
                _close.Text = "Close";
            }

            _worker = new BackgroundWorker { WorkerSupportsCancellation = true };
            _worker.DoWork += Work;
            _worker.RunWorkerCompleted += (s, e) => { Done(s, e); if (!IsDisposed && !_worker.CancellationPending) FitToContent(); };
            Shown += (s, e) => _worker.RunWorkerAsync();
            FormClosing += (s, e) =>
            {
                if (_worker.IsBusy) _worker.CancelAsync();
                // A window closed after some changes were made reports them, however it is closed.
                if (AppliedSummary != null) DialogResult = DialogResult.OK;
            };
        }

        /// <summary>Sizes the window to the message and the text under it, within the screen.</summary>
        private void FitToContent()
        {
            if (WindowState != FormWindowState.Normal || _leftOut != null) return;
            var gap = Font.Height / 2;
            var status = TextRenderer.MeasureText(_status.Text, _status.Font, new Size(_status.Width, int.MaxValue), TextFormatFlags.WordBreak).Height + gap;
            var view = _output.Visible ? (TextBoxBase)_output : _diff;
            var text = TextRenderer.MeasureText(view.Text + "\n ", view.Font, new Size(Math.Max(1, view.Width - SystemInformation.VerticalScrollBarWidth - gap), int.MaxValue),
                                                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height + gap;
            var bar = ClientSize.Height - view.Bottom;
            var chrome = Height - ClientSize.Height;
            var most = Screen.FromControl(this).WorkingArea.Height * 4 / 5 - chrome;
            var top = _status.Top + status + gap;
            var height = Math.Min(most, Math.Max(MinimumSize.Height - chrome, top + text + bar));
            var centre = Top + Height / 2;
            ClientSize = new Size(ClientSize.Width, height);
            var space = height - bar - top;
            _status.Height = status;
            _output.SetBounds(_output.Left, top, _output.Width, space);
            _diff.SetBounds(_diff.Left, top, _diff.Width, space);
            Top = Math.Max(Screen.FromControl(this).WorkingArea.Top, centre - Height / 2);
        }

        private void Work(object sender, DoWorkEventArgs e)
        {
            var blocks = _blocks ?? (_kind == ActionKind.Question ? _runner.PickQuestionBlocks(_doc) : _runner.PickBlocks(_doc));
            if (_kind == ActionKind.Question) { e.Result = _runner.Answer(_doc, blocks, _instruction); return; }
            e.Result = _restructuring ? _runner.Restructure(_doc, blocks, _instruction) : _runner.Rewrite(_doc, blocks, _instruction, Lint, Task, CorrectsOnly);
        }

        private void Done(object sender, RunWorkerCompletedEventArgs e)
        {
            _progress.Visible = false;
            if (IsDisposed || _worker.CancellationPending) return; // user closed the dialog — never write afterwards

            if (e.Error != null)
            {
                Diagnostics.Log(_title, e.Error); ErrorReporter.Background(this, "House Style couldn't finish \"" + _title + "\".", e.Error);
                _status.Text = "Failed.";
                _output.Text = e.Error is LlmException || e.Error is InvalidOperationException ? e.Error.Message : e.Error.ToString();
                _close.Text = "Close";
                return;
            }

            if (_kind == ActionKind.Question)
            {
                _status.Text = "Answer";
                _output.Text = (string)e.Result;
                _output.Visible = true; _diff.Visible = false;
                _close.Text = "Close";
                return;
            }

            _proposal = (RewriteProposal)e.Result;
            if (_proposal.Validation.IsValid)
            {
                var notes = new List<string>(_proposal.Validation.Warnings);
                notes.AddRange(_proposal.Notes);
                _status.Text = (_proposal.RemainingLint.Count == 0 ? "No issues found in the suggested change." : "The suggested change still has " + Plural.Of(_proposal.RemainingLint.Count, "issue") + " (listed below).")
                               + (notes.Count > 0 ? "  " + string.Join("  ", notes.ToArray()) : "")
                               + (_proposal.WordPlan != null ? "  It's made as " + Plural.Of(_proposal.WordPlan.Count, "word-level tracked change") + "." : "  It's made as one tracked change to the paragraph, because the structure changes.");
                // A paragraph-level change Flare can't take safely (a variable inside, a different element) is refused below (ApplyBlocked).
                var sb = new StringBuilder(_proposal.ProposedXml);
                if (_proposal.RemainingLint.Count > 0)
                    sb.AppendLine().AppendLine().AppendLine("--- issues the rules still find ---").Append(ActionRunner.Summarize(_proposal.RemainingLint));
                _output.Text = sb.ToString();
                // What the author reads: the text with word changes marked; the XHTML is one click away.
                var diff = ReadableDiff.Of(_proposal.View ?? _proposal.OriginalBlocks, _proposal.ProposedBlocks);
                DiffView.Render(_diff, diff, true);
                if (_proposal.RemainingLint.Count > 0)
                    _diff.AppendText("\n\nIssues the rules still find:\n" + ActionRunner.Summarize(_proposal.RemainingLint));
                _output.Visible = false; _diff.Visible = true; _showXml.Visible = true;
                _apply.Enabled = true;
                if (CorrectsOnly)
                {
                    _apply.Text = "Change All";
                    _tips.SetToolTip(_apply, "Make all the corrections in the topic as tracked changes.");
                }
                if (_proposal.NeedsRestructure)
                {
                    _restructure.Visible = true;
                    _status.Text += "  The AI says this also needs a structural change" + (string.IsNullOrEmpty(_proposal.RestructureNote) ? "." : " (" + _proposal.RestructureNote.TrimEnd('.') + ").") + " Change the wording now, or click Restructure Instead.";
                }
                else if (!string.IsNullOrEmpty(_proposal.RestructureNote))
                    _status.Text += "  The AI left a note for you. " + _proposal.RestructureNote;   // e.g. a fact only the author can supply
                if (_proposal.ApplyBlocked != null)
                {
                    _apply.Enabled = false;   // the wording pass deleted what the task means to move
                    _status.Text = _proposal.ApplyBlocked;
                }
                var leftOut = _proposal.Held.Concat(_proposal.LeftOut.Values).Distinct().ToList();
                if (CorrectsOnly && (_proposal.Suggestions.Count > 0 || leftOut.Count > 0)) ShowGroups(notes.Except(leftOut).ToList(), leftOut);
                else if (_proposal.WordPlan != null && _proposal.WordPlan.Count == 0)
                {
                    _status.Text = _proposal.NothingToApply(CorrectsOnly);
                    _apply.Enabled = false;
                    _apply.Visible = !CorrectsOnly;
                    if (CorrectsOnly) _showXml.Visible = false;
                    _close.Text = "Close";
                }
            }
            else
            {
                _status.Text = _proposal.Validation.Refusal ?? "The AI's answer would damage the topic's structure, so nothing was changed.";
                _output.Text = _proposal.Validation + Environment.NewLine + Environment.NewLine + "--- raw response ---" + Environment.NewLine + (_proposal.Raw == null ? "" : _proposal.Raw.Text);
                _close.Text = "Close";
            }
        }

        /// <summary>Shows the corrections, the suggestions and what was left out, each under its heading.</summary>
        private void ShowGroups(List<string> notes, List<string> leftOut)
        {
            _corrections = _proposal.WordPlan != null && _proposal.WordPlan.Count > 0;
            var found = _corrections || _proposal.Suggestions.Count > 0;
            var lines = new List<string> { found ? _proposal.Summary : "No wording changes." };
            lines.AddRange(notes);
            if (_proposal.RemainingLint.Count > 0 && _corrections)
                lines.Add("The corrected text still has " + Plural.Of(_proposal.RemainingLint.Count, "issue") + ".");
            if (!string.IsNullOrEmpty(_proposal.RestructureNote)) lines.Add("The AI left a note for you. " + _proposal.RestructureNote);
            _status.Text = string.Join(Environment.NewLine, lines.ToArray());

            var bold = new Font(Font, FontStyle.Bold);
            _correctionsHeading = new Label { Text = "Corrections", Font = bold, AutoSize = true, Visible = _corrections };
            _suggestionsHeading = new Label { Text = "Suggestions", Font = bold, AutoSize = true, Visible = _proposal.Suggestions.Count > 0 };
            _leftOutHeading = new Label { Text = "Left out", Font = bold, AutoSize = true, Visible = leftOut.Count > 0 };
            _suggestions = new SuggestionList { Visible = _proposal.Suggestions.Count > 0 };
            _suggestions.ChangeClicked += OnChange;
            _suggestions.IgnoreClicked += OnIgnore;
            _leftOut = new Panel { AutoScroll = true, BackColor = SystemColors.Window, Visible = leftOut.Count > 0 };
            foreach (var line in leftOut) _leftOut.Controls.Add(new Label { Text = line, UseMnemonic = false, BackColor = SystemColors.Window });
            Controls.AddRange(new Control[] { _correctionsHeading, _suggestionsHeading, _suggestions, _leftOutHeading, _leftOut });
            _diff.Visible = _corrections && !_showXml.Checked;
            _showXml.Visible = _corrections;
            _apply.Visible = _apply.Enabled = _corrections;
            if (!_corrections) _close.Text = "Close";
            _diff.Anchor = _output.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _status.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _suggestions.Fill(_proposal.Suggestions);
            MinimumSize = new Size(Math.Max(MinimumSize.Width, Font.Height * 32), _proposal.Suggestions.Count > 0 ? Font.Height * 28 : MinimumSize.Height);

            // Tall enough for everything, within the screen.
            var work = Screen.FromControl(this).WorkingArea;
            var chrome = Height - ClientSize.Height;
            var height = Math.Max(MinimumSize.Height, Math.Min(work.Height * 4 / 5, chrome + LayoutGroups()));
            Height = height;
            Top = Math.Max(work.Top, work.Top + (work.Height - height) / 2);
            LayoutGroups();
        }

        /// <summary>
        /// Places Fix Grammar's groups for the window's width and height; every text wraps to the width. Returns the client
        /// height that would show all of them.
        /// </summary>
        private int LayoutGroups()
        {
            if (_leftOut == null || _arranging || WindowState == FormWindowState.Minimized) return 0;
            _arranging = true;
            try
            {
                var gap = Font.Height / 2;
                var left = _output.Left;
                var width = Math.Max(1, ClientSize.Width - left * 2);
                var scroll = SystemInformation.VerticalScrollBarWidth;
                _status.Width = width;
                _status.Height = TextRenderer.MeasureText(_status.Text, _status.Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak).Height + 4;
                var top = _status.Top + _status.Height + gap;
                var bottom = ClientSize.Height - _bar.Height;
                var heading = _leftOutHeading.PreferredHeight + 2;

                var correctionsWant = 0;
                if (_corrections)
                {
                    _diff.Width = _output.Width = width;
                    _diff.RightMargin = Math.Max(1, width - scroll - 4);   // made narrower, the box doesn't wrap again by itself
                    correctionsWant = _diff.IsHandleCreated && _diff.TextLength > 0
                        ? _diff.GetPositionFromCharIndex(_diff.TextLength - 1).Y - _diff.GetPositionFromCharIndex(0).Y + _diff.Font.Height + gap
                        : _diff.Font.Height * 3;
                }

                var leftOutWant = 0;
                var lineWidth = Math.Max(1, width - scroll - 4);
                var at = 2 + _leftOut.AutoScrollPosition.Y;
                foreach (Control line in _leftOut.Controls)
                {
                    var h = TextRenderer.MeasureText(line.Text, line.Font, new Size(lineWidth, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 4;
                    line.SetBounds(2, at, lineWidth, h);
                    at += h;
                    leftOutWant += h;
                }
                if (leftOutWant > 0) leftOutWant += 4;

                var rows = _suggestions.Visible ? _suggestions.HeightFor(width) : 0;
                var all = top + (_corrections ? heading + correctionsWant + gap : 0) + (rows > 0 ? heading + rows + gap : 0) +
                          (leftOutWant > 0 ? heading + leftOutWant + gap : 0) + _bar.Height;

                var room = Math.Max(0, bottom - top);
                if (_corrections)
                {
                    _correctionsHeading.Location = new Point(left, top);
                    top += heading;
                    var h = Math.Min(correctionsWant, Math.Max(Font.Height * 3, room / 4));
                    _diff.SetBounds(left, top, width, h);
                    _output.SetBounds(left, top, width, h);
                    top += h + gap;
                }
                var forLeftOut = leftOutWant == 0 ? 0 : Math.Min(leftOutWant, rows > 0 ? Math.Max(Font.Height * 3, room / 4) : Math.Max(0, bottom - top - heading - gap));
                if (rows > 0)
                {
                    _suggestionsHeading.Location = new Point(left, top);
                    top += heading;
                    var under = forLeftOut == 0 ? 0 : heading + forLeftOut + gap;
                    var h = Math.Max(Font.Height * 4, Math.Min(rows, bottom - top - under));
                    _suggestions.SetBounds(left, top, width, forLeftOut == 0 ? Math.Max(Font.Height * 4, bottom - top) : h);
                    top += _suggestions.Height + gap;
                }
                if (forLeftOut > 0)
                {
                    _leftOutHeading.Location = new Point(left, top);
                    top += heading;
                    _leftOut.SetBounds(left, top, width, forLeftOut);
                }
                return all;
            }
            finally { _arranging = false; }
        }

        /// <summary>Tab goes through Fix Grammar's groups in the order they are read, then the bar under them.</summary>
        protected override bool ProcessTabKey(bool forward)
        {
            if (_leftOut == null) return base.ProcessTabKey(forward);
            var order = new List<Control> { _showXml.Checked ? (Control)_output : _diff, _apply };
            order.AddRange(_suggestions.RowButtons);
            order.Add(_showXml);
            order.Add(_close);
            var usable = order.Where(c => c.Visible && c.Enabled).ToList();
            if (usable.Count == 0) return true;
            var at = usable.IndexOf(ActiveControl);
            var next = at < 0 ? 0 : (at + (forward ? 1 : usable.Count - 1)) % usable.Count;
            usable[next].Select();
            return true;
        }

        private void OnChange(Suggestion suggestion)
        {
            var at = _suggestions.IndexOf(suggestion);
            var made = false;
            Write(() =>
            {
                _runner.Apply(_doc, _proposal, suggestion, "House Style: " + _title);
                made = true;
            });
            // A change that couldn't be made leaves its row where it was, after the message saying why.
            if (made || !_proposal.Suggestions.Contains(suggestion))
            {
                AppliedSummary = "Applied.";
                _close.Text = "Close";
            }
            if (_corrections && !_proposal.CorrectionsLeft)
            {
                _apply.Visible = _apply.Enabled = false;
                _correctionsHeading.Text = "Corrections made";
            }
            Refill(made, at);
        }

        private void OnIgnore(Suggestion suggestion)
        {
            var at = _suggestions.IndexOf(suggestion);
            _proposal.Suggestions.Remove(suggestion);
            Refill(false, at);
        }

        /// <summary>What was left out is still there to read, so the window stays for the writer to close.</summary>
        private bool HasLeftOut { get { return _leftOut != null && _leftOut.Controls.Count > 0; } }

        /// <summary>
        /// Redraws the list after a suggestion was made or ignored, moves to the next one, and closes once nothing is left
        /// to do or to read.
        /// </summary>
        private void Refill(bool made, int at)
        {
            _suggestions.Fill(_proposal.Suggestions);
            var done = _proposal.Suggestions.Count == 0 && !_apply.Enabled;
            if (done && made && _proposal.Shortfall == null && !HasLeftOut) { Close(); return; }
            LayoutGroups();
            if (!_suggestions.FocusRow(at)) _close.Select();
        }

        private void OnApply()
        {
            Write(() =>
            {
                AppliedSummary = _runner.Apply(_doc, _proposal, "House Style: " + _title);
                if (_suggestions == null || (_proposal.Suggestions.Count == 0 && !HasLeftOut))
                {
                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }
                _apply.Visible = _apply.Enabled = false;
                _close.Text = "Close";
                _correctionsHeading.Text = "Corrections made";
                if (_proposal.Shortfall != null) _status.Text = _proposal.Shortfall;
                _suggestions.Fill(_proposal.Suggestions);
                LayoutGroups();
                if (!_suggestions.FocusRow(0)) _close.Select();
            });
        }

        private void Write(Action write)
        {
            try
            {
                write();
            }
            catch (ChangeNotMadeException ex)
            {
                // Our own sentence saying why. Any other error gets the standard message, with the detail in the log.
                Diagnostics.Log("Apply", ex);
                Notify.PlainError(this, "House Style couldn't make the change.", ex.Message, ex, _title);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Apply", ex);
                Notify.Failed(this, "make the change", ex);
            }
        }
    }
}

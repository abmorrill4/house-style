using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// The one window for adding and editing a rule of any kind: what the rule does, its words or wording, level, reason,
    /// examples and where it applies, with what it would find in the open project. The caller saves (<see cref="_save"/>).
    /// </summary>
    internal sealed class AddRuleForm : Form
    {
        private readonly Func<RuleDraft, bool> _save;
        private readonly Func<RuleDraft, Func<bool>, RulePreviewResult> _preview;
        private readonly bool _complete;
        private readonly string[] _forms;
        private readonly ComboBox _kind, _level;
        private readonly TableLayoutPanel _grid, _seen;
        private readonly Panel _fields;
        private readonly FlowLayoutPanel _bar;
        private readonly TextBox _words, _term, _others, _pattern, _use, _patternUse, _text, _why, _bad, _good, _found;
        private readonly List<Control[]> _wordRows = new List<Control[]>(), _termRows = new List<Control[]>(), _patternRows = new List<Control[]>(), _textRows = new List<Control[]>();
        private readonly RadioButton _everywhere, _tagged;
        private readonly CheckedListBox _tags;
        private readonly Button _stop, _ok;
        private readonly System.Windows.Forms.Timer _typing = new System.Windows.Forms.Timer { Interval = 600 };
        private int _run;
        private readonly RuleDraft _original;

        /// <param name="original">The rule being edited as the guide has it; what it already says isn't checked again.</param>
        /// <param name="forms">The kinds offered (editing keeps a rule's kind).</param>
        /// <param name="complete">A new rule needs a reason and both examples.</param>
        /// <param name="save">Saves the rule; false keeps the window open.</param>
        /// <param name="preview">What the rule would find, run off the UI thread; null hides the preview.</param>
        public AddRuleForm(string title, string ok, string notice, RuleDraft draft, string[] forms, bool complete,
                           IList<string> conditionTags, Func<RuleDraft, Func<bool>, RulePreviewResult> preview, Func<RuleDraft, bool> save,
                           RuleDraft original = null)
        {
            _save = save; _preview = preview; _complete = complete; _forms = forms; _original = original;
            Text = Notify.Caption(title);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            var scale = DeviceDpi / 96f;
            var area = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min((int)(540 * scale), area.Width - 40), Math.Min((int)(608 * scale), area.Height - 60));
            MinimumSize = new Size((int)(440 * scale), (int)(420 * scale));

            // As tall as its fields. It scrolls only when the window is too short for them.
            _grid = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 6, 10, 0) };
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            if (notice != null) Add(new Label { Text = notice, AutoSize = true, Margin = new Padding(3, 0, 3, 8) });

            _kind = Combo(forms.Select(RuleForms.Label).ToArray());
            _kind.SelectedIndex = Math.Max(0, Array.IndexOf(forms, draft.Form));
            _kind.Enabled = forms.Length > 1;
            Labelled("What the rule does", _kind, null);

            _words = Box(draft.Words, false); _wordRows.Add(Labelled("Words or phrases to avoid", _words, "Separate them with commas."));
            _use = Box(draft.Use, false); _wordRows.Add(Labelled("Use instead", _use, "Leave it empty to flag the words without a fix."));
            _term = Box(draft.Form == RuleForms.Term ? draft.Use : "", false); _termRows.Add(Labelled("Write it like this", _term, "Title case, all capitals and lower case are usually flagged too."));
            _others = Box(draft.Form == RuleForms.Term ? draft.Words : "", false); _termRows.Add(Labelled("Other spellings to flag", _others, "Separate them with commas."));
            _pattern = Box(draft.Pattern, false); _patternRows.Add(Labelled("Pattern", _pattern, "A regular expression."));
            _patternUse = Box(draft.Form == RuleForms.Pattern ? draft.Use : "", false); _patternRows.Add(Labelled("Use instead", _patternUse, "Leave it empty to flag the text without a fix."));
            _text = Box(draft.Text, true); _textRows.Add(Labelled("Rule", _text, "This rule is checked only when AI review is on."));

            _level = Combo("Error", "Warning", "Suggestion");
            _level.SelectedItem = FlareAI.Core.Severity.Label(draft.Level);
            if (_level.SelectedIndex < 0) _level.SelectedIndex = 1;
            Labelled("Level", _level, null);
            _why = Box(draft.Why, true); Labelled("Reason", _why, null);
            _bad = Box(draft.Bad, true); _good = Box(draft.Good, true);
            SideBySide("Bad example", _bad, "Good example", _good);

            var all = conditionTags.Concat(draft.Topics).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var where = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0) };
            _everywhere = new RadioButton { Text = "All topics", AutoSize = true };
            _tagged = new RadioButton { Text = "Topics with these condition tags", AutoSize = true, Enabled = all.Count > 0 };
            where.Controls.Add(_everywhere); where.Controls.Add(_tagged);
            Labelled("Where it applies", where, all.Count > 0 ? null : "Open a topic in a project with condition tags to limit a rule to them.");
            _tags = new CheckedListBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, CheckOnClick = true, IntegralHeight = false, Visible = false };
            _tags.Height = Math.Min(Math.Max(all.Count, 2), 4) * (_tags.Font.Height + (int)(3 * scale)) + (int)(8 * scale);   // whole rows, so no scroll bar for two tags
            foreach (var t in all) _tags.Items.Add(t, draft.Topics.Contains(t, StringComparer.OrdinalIgnoreCase));
            A11y.Name(_tags, "Condition tags");
            Add(_tags);
            _tagged.Checked = draft.Topics.Count > 0;
            _everywhere.Checked = !_tagged.Checked;
            _tags.Visible = _tagged.Checked;

            _found = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, BackColor = SystemColors.Window };
            A11y.Name(_found, "Preview");
            _stop = new Button { Text = "Stop", AutoSize = true, Visible = false };
            // The preview takes the height the fields leave.
            _seen = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10, 0, 10, 0) };
            _seen.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _seen.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _seen.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _seen.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _seen.Controls.Add(new Label { Text = "Preview", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
            _seen.Controls.Add(_found);
            _seen.Controls.Add(_stop);
            _fields = new Panel { Dock = DockStyle.Top };
            _fields.Controls.Add(_grid);

            var bar = _bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(7, 4, 7, 6) };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            _ok = new Button { Text = ok, AutoSize = true };
            _ok.Click += (s, e) => Save();
            bar.Controls.AddRange(new Control[] { cancel, _ok });
            _ok.TabIndex = 0; cancel.TabIndex = 1;
            Controls.Add(_seen); Controls.Add(_fields); Controls.Add(bar);
            _fields.TabIndex = 0; _seen.TabIndex = 1; bar.TabIndex = 2;
            AcceptButton = _ok; CancelButton = cancel;
            A11y.Name(bar, "Dialog buttons");
            A11y.Apply(this);

            _kind.SelectedIndexChanged += (s, e) => { Carry(); ShowKind(); Changed(); };
            foreach (var box in new[] { _words, _use, _term, _others, _pattern, _patternUse, _text, _bad, _good }) box.TextChanged += (s, e) => Changed();
            _tagged.CheckedChanged += (s, e) => { _tags.Visible = _tagged.Checked; Changed(); };
            _grid.SizeChanged += (s, e) => Fit();
            ClientSizeChanged += (s, e) => Fit();
            _found.TextChanged += (s, e) => ScrollPreview();
            _found.SizeChanged += (s, e) => ScrollPreview();
            _tags.ItemCheck += (s, e) => { if (IsHandleCreated) BeginInvoke((Action)Changed); };
            _typing.Tick += (s, e) => { _typing.Stop(); Look(); };
            _stop.Click += (s, e) => { _typing.Stop(); _run++; _stop.Visible = false; _found.Text = "Stopped."; };
            // Adding starts at what the rule does; editing starts at the rule's own words.
            Shown += (s, e) =>
            {
                foreach (var box in new[] { _text, _why, _bad, _good }) Grow(box);
                Fit();
                Look();
                if (_complete && _kind.Enabled) _kind.Focus();
                else (Form_ == RuleForms.Term ? _term : Form_ == RuleForms.Pattern ? _pattern : Form_ == RuleForms.Guideline ? _text : _words).Focus();
            };
            FormClosed += (s, e) => { _run++; _typing.Dispose(); };
            ShowKind();
        }

        /// <summary>Gives the fields their own height, up to what leaves the preview a few lines.</summary>
        private void Fit()
        {
            if (_fields == null || _grid == null) return;
            var room = ClientSize.Height - _bar.Height - (int)(80 * DeviceDpi / 96f);
            var scrolls = _grid.Height > room;
            _fields.AutoScroll = scrolls;
            _fields.Height = scrolls ? Math.Max(0, room) : _grid.Height;
        }

        /// <summary>A scroll bar only when the preview has more than it shows.</summary>
        private void ScrollPreview()
        {
            if (!_found.IsHandleCreated) return;
            var lines = _found.GetLineFromCharIndex(_found.TextLength) + 1;
            var bars = lines * _found.Font.Height > _found.ClientSize.Height ? ScrollBars.Vertical : ScrollBars.None;
            if (_found.ScrollBars != bars) _found.ScrollBars = bars;
        }

        /// <summary>One line, taller only as the text wraps, up to four; a scroll bar past that.</summary>
        private static void Grow(TextBox box)
        {
            var lines = box.IsHandleCreated ? box.GetLineFromCharIndex(box.TextLength) + 1 : 1;
            var bars = lines > 4 ? ScrollBars.Vertical : ScrollBars.None;
            if (box.ScrollBars != bars) box.ScrollBars = bars;
            var height = box.PreferredHeight + (Math.Min(lines, 4) - 1) * box.Font.Height;
            if (box.Height != height) box.Height = height;
        }

        private string Form_ { get { return _forms[Math.Max(0, _kind.SelectedIndex)]; } }

        /// <summary>The rule as the window has it now.</summary>
        private RuleDraft Draft()
        {
            var form = Form_;
            return new RuleDraft
            {
                Form = form,
                Words = form == RuleForms.Term ? _others.Text : _words.Text,
                Use = form == RuleForms.Term ? _term.Text : form == RuleForms.Pattern ? _patternUse.Text : _use.Text,
                Pattern = _pattern.Text,
                Text = _text.Text,
                Level = _level.SelectedIndex == 0 ? FlareAI.Core.Severity.Error : _level.SelectedIndex == 2 ? FlareAI.Core.Severity.Tip : FlareAI.Core.Severity.Warning,
                Why = _why.Text, Bad = _bad.Text, Good = _good.Text,
                Topics = _tagged.Checked ? _tags.CheckedItems.Cast<string>().ToList() : new List<string>()
            };
        }

        /// <summary>Changing between a word and a term keeps what was typed: empty boxes take the other kind's.</summary>
        private void Carry()
        {
            Action<TextBox, TextBox> fill = (to, from) => { if (to.Text.Length == 0) to.Text = from.Text; };
            if (Form_ == RuleForms.Term) { fill(_term, _use); fill(_others, _words); }
            else if (Form_ == RuleForms.Word) { fill(_use, _term); fill(_words, _others); }
        }

        private void ShowKind()
        {
            var form = Form_;
            _grid.SuspendLayout();
            foreach (var set in new[] { new { Rows = _wordRows, On = form == RuleForms.Word }, new { Rows = _termRows, On = form == RuleForms.Term },
                                        new { Rows = _patternRows, On = form == RuleForms.Pattern }, new { Rows = _textRows, On = form == RuleForms.Guideline } })
                foreach (var row in set.Rows)
                    foreach (var c in row) c.Visible = set.On;
            _grid.ResumeLayout();
        }

        private void Changed()
        {
            _run++;   // an earlier look is out of date
            _typing.Stop();
            _typing.Start();
        }

        /// <summary>Looks for what the rule would find, off the UI thread.</summary>
        private void Look()
        {
            if (_preview == null || IsDisposed) return;
            var draft = Draft();
            var run = ++_run;
            _found.Text = "Looking for issues…";
            _stop.Visible = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string text = null;
                try
                {
                    text = draft.Problem(false, _original);   // a pattern check can take a second
                    if (text == null)
                    {
                        var r = _preview(draft, () => run != _run);
                        if (r != null) text = r.Text;
                    }
                }
                catch (Exception ex) { Diagnostics.Log("rule preview", ex); text = "House Style couldn't preview this rule. " + ex.Message; }
                if (text == null) return;
                Back(() => { if (run != _run) return; _found.Text = text; _stop.Visible = false; });
            });
        }

        /// <summary>Back on the UI thread, unless the window closed meanwhile.</summary>
        private void Back(Action then)
        {
            try { BeginInvoke(then); }
            catch (InvalidOperationException) { }
        }

        private void Save()
        {
            var draft = Draft();
            if (_tagged.Checked && draft.Topics.Count == 0) { Notify.Info(this, "Check at least one condition tag, or choose All topics.", Text); return; }
            _ok.Enabled = false;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string problem;
                try
                {
                    problem = draft.Problem(_complete, _original);
                    // A changed pattern is also tried on the project's own text before it is saved.
                    if (problem == null && draft.Form == RuleForms.Pattern && _preview != null && (_original == null || _original.Pattern != draft.Pattern))
                    {
                        var r = _preview(draft, () => IsDisposed);
                        if (r != null && r.TooSlow) problem = RuleDraft.SlowPattern;
                    }
                }
                catch (Exception ex) { Diagnostics.Log("rule check", ex); problem = "House Style couldn't check this rule. " + ex.Message; }
                Back(() =>
                {
                    if (IsDisposed || DialogResult != DialogResult.None) return;   // cancelled while it was checking
                    try
                    {
                        if (problem != null) Notify.Info(this, problem, Text);
                        else if (_save(draft.Normalize())) DialogResult = DialogResult.OK;
                    }
                    finally { if (!IsDisposed) _ok.Enabled = true; }
                });
            });
        }

        private void Add(Control c)
        {
            _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _grid.Controls.Add(c);
        }

        /// <summary>A label above its control, with an optional hint under it. Returns what it added.</summary>
        private Control[] Labelled(string label, Control box, string hint)
        {
            var added = new List<Control> { Caption(label) };
            added.Add(box);
            if (hint != null) added.Add(new Label { Text = hint, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 0) });
            A11y.Name(box, label, hint);
            foreach (var c in added) Add(c);
            return added.ToArray();
        }

        private static Label Caption(string text) { return new Label { Text = text, AutoSize = true, Margin = new Padding(3, 7, 3, 0) }; }

        /// <summary>Two fields in one row, each under its label.</summary>
        private void SideBySide(string left, Control leftBox, string right, Control rightBox)
        {
            var pair = new TableLayoutPanel { Anchor = AnchorStyles.Left | AnchorStyles.Right, ColumnCount = 2, RowCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pair.Controls.Add(Caption(left), 0, 0); pair.Controls.Add(Caption(right), 1, 0);
            leftBox.Anchor = rightBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            pair.Controls.Add(leftBox, 0, 1); pair.Controls.Add(rightBox, 1, 1);
            A11y.Name(leftBox, left); A11y.Name(rightBox, right);
            Add(pair);
        }

        /// <param name="wraps">A sentence: the box starts at one line and grows as it wraps. Enter still saves.</param>
        private TextBox Box(string value, bool wraps)
        {
            var box = new TextBox { Text = value ?? "", Anchor = AnchorStyles.Left | AnchorStyles.Right, Multiline = wraps };
            if (wraps)
            {
                box.Height = box.PreferredHeight;
                box.TextChanged += (s, e) => Grow(box);
                box.SizeChanged += (s, e) => Grow(box);
            }
            return box;
        }

        private static ComboBox Combo(params string[] items)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            box.Items.AddRange(items);
            return box;
        }
    }
}

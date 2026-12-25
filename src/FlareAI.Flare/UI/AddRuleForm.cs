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
        private readonly TableLayoutPanel _grid;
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
            ClientSize = new Size(Math.Min((int)(520 * scale), area.Width - 40), Math.Min((int)(820 * scale), area.Height - 60));
            MinimumSize = new Size((int)(400 * scale), (int)(360 * scale));

            _grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10, 8, 10, 0), AutoScroll = true };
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
            _bad = Box(draft.Bad, true); Labelled("Bad example", _bad, null);
            _good = Box(draft.Good, true); Labelled("Good example", _good, null);

            var all = conditionTags.Concat(draft.Topics).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var where = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0) };
            _everywhere = new RadioButton { Text = "All topics", AutoSize = true };
            _tagged = new RadioButton { Text = "Topics with these condition tags", AutoSize = true, Enabled = all.Count > 0 };
            where.Controls.Add(_everywhere); where.Controls.Add(_tagged);
            Labelled("Where it applies", where, all.Count > 0 ? null : "Open a topic in a project with condition tags to limit a rule to them.");
            _tags = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, Height = (int)(80 * scale), Visible = false };
            foreach (var t in all) _tags.Items.Add(t, draft.Topics.Contains(t, StringComparer.OrdinalIgnoreCase));
            A11y.Name(_tags, "Condition tags");
            Add(_tags);
            _tagged.Checked = draft.Topics.Count > 0;
            _everywhere.Checked = !_tagged.Checked;
            _tags.Visible = _tagged.Checked;

            Add(new Panel { Size = Size.Empty, Margin = new Padding(0) });   // the last row takes the spare height, so no field stretches
            _found = Box("", true);
            _found.ReadOnly = true; _found.BackColor = SystemColors.Window; _found.Height = (int)(96 * scale); _found.WordWrap = true;
            A11y.Name(_found, "Preview");
            _stop = new Button { Text = "Stop", AutoSize = true, Visible = false };
            // The preview stays in view below the fields, which scroll when the window is too short for them.
            var seen = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 0, 10, 0) };
            seen.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            seen.Controls.Add(new Label { Text = "Preview", AutoSize = true, Margin = new Padding(3, 4, 3, 0) });
            seen.Controls.Add(_found);
            seen.Controls.Add(_stop);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            _ok = new Button { Text = ok, AutoSize = true };
            _ok.Click += (s, e) => Save();
            bar.Controls.AddRange(new Control[] { cancel, _ok });
            _ok.TabIndex = 0; cancel.TabIndex = 1;
            Controls.Add(_grid); Controls.Add(seen); Controls.Add(bar);
            _grid.TabIndex = 0; seen.TabIndex = 1; bar.TabIndex = 2;
            _grid.BringToFront();
            AcceptButton = _ok; CancelButton = cancel;
            A11y.Name(bar, "Dialog buttons");
            A11y.Apply(this);

            _kind.SelectedIndexChanged += (s, e) => { Carry(); ShowKind(); Changed(); };
            foreach (var box in new[] { _words, _use, _term, _others, _pattern, _patternUse, _text, _bad, _good }) box.TextChanged += (s, e) => Changed();
            _tagged.CheckedChanged += (s, e) => { _tags.Visible = _tagged.Checked; Changed(); };
            _tags.ItemCheck += (s, e) => { if (IsHandleCreated) BeginInvoke((Action)Changed); };
            _typing.Tick += (s, e) => { _typing.Stop(); Look(); };
            _stop.Click += (s, e) => { _typing.Stop(); _run++; _stop.Visible = false; _found.Text = "Stopped."; };
            // Adding starts at what the rule does; editing starts at the rule's own words.
            Shown += (s, e) =>
            {
                Look();
                if (_complete && _kind.Enabled) _kind.Focus();
                else (Form_ == RuleForms.Term ? _term : Form_ == RuleForms.Pattern ? _pattern : Form_ == RuleForms.Guideline ? _text : _words).Focus();
            };
            FormClosed += (s, e) => { _run++; _typing.Dispose(); };
            ShowKind();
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
            var added = new List<Control> { new Label { Text = label, AutoSize = true, Margin = new Padding(3, 4, 3, 0) } };
            added.Add(box);
            if (hint != null) added.Add(new Label { Text = hint, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 2) });
            A11y.Name(box, label, hint);
            foreach (var c in added) Add(c);
            return added.ToArray();
        }

        private TextBox Box(string value, bool multiline)
        {
            // Enter saves (AcceptsReturn stays off), so a multiline box is for wrapping only.
            return new TextBox { Text = value ?? "", Dock = DockStyle.Fill, Multiline = multiline, Height = multiline ? (int)(46 * DeviceDpi / 96f) : 23, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None };
        }

        private static ComboBox Combo(params string[] items)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            box.Items.AddRange(items);
            return box;
        }
    }
}

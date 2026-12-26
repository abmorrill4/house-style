using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using FlareAI.Core;
using FlareAI.Core.Style;

namespace FlareAI.Flare.UI
{
    /// <summary>Import Rules' rules files: loaded into the list without AI, plus the blank template and the prompt that fills one.</summary>
    public sealed partial class BuildGuideForm
    {
        private const string SaveTemplateLabel = "Save a Template…";
        private const string CopyPromptLabel = "Copy the Prompt";

        private static string Templates
        {
            get { return Path.Combine(Path.GetDirectoryName(typeof(BuildGuideForm).Assembly.Location), RulesTemplate.Folder); }
        }

        private Control[] RulesFileButtons()
        {
            var template = new Button { Text = SaveTemplateLabel, AutoSize = true };
            var prompt = new Button { Text = CopyPromptLabel, AutoSize = true };
            template.Click += (s, e) => SaveTemplate();
            prompt.Click += (s, e) => CopyPrompt();
            A11y.Name(template, "Save a Template", "Save a blank Excel workbook to fill in with your rules.");
            A11y.Name(prompt, "Copy the Prompt", "Copy a prompt that asks your AI to turn your style guide into rules.");
            return new Control[] { template, prompt };
        }

        /// <summary>
        /// Puts the rules of any rules files (and a pasted table) straight into the list, with no AI, then hands the other
        /// sources to <paramref name="rest"/> for Extract rules.
        /// </summary>
        private void LoadRulesFiles(List<NoteSource> sources, Action<List<NoteSource>> rest)
        {
            var listed = _list.Items.Cast<ListViewItem>().Select(i => (RuleCandidate)i.Tag).ToList();
            Busy(true, "Reading your files…");
            var worker = new BackgroundWorker();
            worker.DoWork += (s, e) => e.Result = RulesFileLoad.Run(sources, listed, _style, _project);
            worker.RunWorkerCompleted += (s, e) =>
            {
                if (IsDisposed) return;
                Busy(false, null);
                if (e.Error != null) { Diagnostics.Log("Import rules: rules file", e.Error); ErrorReporter.Background(this, "House Style couldn't read the rules file.", e.Error); _head.Text = "Couldn't read the rules file: " + e.Error.Message; return; }
                var load = (RulesFileLoad)e.Result;
                if (load.Files > 0)
                {
                    foreach (ListViewItem item in _list.Items)
                        if (load.Disputed.Contains((RuleCandidate)item.Tag)) { item.Checked = false; item.SubItems[2].Text = Evidence((RuleCandidate)item.Tag); }
                    Add(load.Rules, "file");
                    _head.Text = Plural.Of(load.Rules.Count, "rule") + " loaded from your file. Select the ones to keep." +
                                 (load.NotImported == 0 ? "" : " " + Plural.Of(load.NotImported, "row") + (load.NotImported == 1 ? " wasn't" : " weren't") + " imported.");
                    if (load.Notes.Count > 0) ShowRowNotes(load.Notes);
                }
                if (load.Rest.Count > 0) rest(load.Rest);
            };
            worker.RunWorkerAsync();
        }

        private void ShowRowNotes(List<string> notes)
        {
            using (var form = new Form { Text = Notify.Caption("Rows to Check"), StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(620, 340), MinimumSize = new Size(420, 240), Font = SystemFonts.MessageBoxFont, AutoScaleMode = AutoScaleMode.Font, ShowInTaskbar = false, MinimizeBox = false })
            {
                var label = new Label { Dock = DockStyle.Top, Height = 34, Padding = new Padding(8, 10, 8, 0), Text = "Check these rows in your file." };
                var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window, Text = string.Join(Environment.NewLine, notes.ToArray()) };
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
                var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
                bar.Controls.Add(close);
                form.Controls.Add(box); form.Controls.Add(bar); form.Controls.Add(label);
                form.CancelButton = close; form.ActiveControl = close;
                A11y.Name(box, "Rows to check");
                A11y.Name(bar, "Dialog buttons");
                A11y.Apply(form);
                form.ShowDialog(this);
            }
        }

        private void SaveTemplate()
        {
            using (var dlg = new SaveFileDialog { Title = "Save a Template", Filter = "Excel workbook|*.xlsx", FileName = "House Style rules.xlsx", DefaultExt = "xlsx", AddExtension = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    RulesTemplate.Save(Templates, dlg.FileName);
                    _head.Text = "Saved " + dlg.FileName + ". Fill it in, then add it with Add notes or an old guide.";
                }
                catch (Exception ex)
                {
                    Diagnostics.Log("Import rules: save template", ex);
                    Notify.Error(this, "House Style couldn't save the template.", ex.Message, ex, Commands.ImportRules.Label);
                }
            }
        }

        private void CopyPrompt()
        {
            try
            {
                Clipboard.SetText(RulesTemplate.Prompt(Templates));
                _head.Text = "Copied. Paste it into your AI and attach your style guide. Then paste the table it gives you into Add notes or an old guide.";
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Import rules: copy prompt", ex);
                Notify.Error(this, "House Style couldn't copy the prompt.", ex.Message, ex, Commands.ImportRules.Label);
            }
        }
    }
}

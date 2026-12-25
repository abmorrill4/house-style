using System;
using System.Collections.Generic;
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
        /// Puts the rules of any rules files (and a pasted table) straight into the list, with no AI, and returns the other
        /// sources for Extract rules.
        /// </summary>
        private List<NoteSource> LoadRulesFiles(List<NoteSource> sources)
        {
            var rest = new List<NoteSource>();
            var notes = new List<string>();
            int loaded = 0, files = 0;
            Cursor = Cursors.WaitCursor;
            try
            {
                foreach (var source in sources)
                {
                    var file = source.Rules ?? (source.Pdf == null ? RulesFile.TryReadText(source.Text) : null);
                    if (file == null) { rest.Add(source); continue; }
                    files++;
                    try { RulesFile.LeaveOutKnown(file, _style, _project); }
                    catch (Exception ex)
                    {
                        // The rules still load. The writer is told they weren't compared with the guide.
                        Diagnostics.Log("Import rules: compare rules file with the guide", ex);
                        file.Notes.Add("House Style couldn't compare these rules with your guide. " + ex.Message);
                    }
                    var have = _list.Items.Cast<ListViewItem>().Select(i => (RuleCandidate)i.Tag).ToList();
                    var fresh = new List<RuleCandidate>();
                    foreach (var c in file.Rules)
                    {
                        c.Source = source.Name;
                        if (have.Any(h => RuleCandidate.SameRule(h, c))) file.Notes.Add(file.Where(c) + " was skipped. It's already in the list.");
                        else
                        {
                            // Another file, or your notes, can say the opposite. Neither stays checked.
                            foreach (ListViewItem item in _list.Items)
                            {
                                var other = (RuleCandidate)item.Tag;
                                if (!RuleCandidate.Contradicts(other, c)) continue;
                                RulesFile.Doubts(other, "A rule from " + source.Name + " disagrees with this one. Select only one.");
                                RulesFile.Doubts(c, "A rule already in the list disagrees with this one. Select only one.");
                                item.Checked = false;
                                item.SubItems[2].Text = Evidence(other);
                                file.Notes.Add(file.Where(c) + " disagrees with a rule already in the list. Both are there, so select the one you want.");
                            }
                            fresh.Add(c);
                            have.Add(c);
                        }
                    }
                    Add(fresh, "file");
                    loaded += fresh.Count;
                    notes.AddRange(file.Notes.Select(n => source.Name + ". " + n));
                }
            }
            finally { Cursor = Cursors.Default; }
            if (files == 0) return rest;
            _head.Text = Plural.Of(loaded, "rule") + " loaded from your file. Select the ones to keep.";
            if (notes.Count > 0) ShowRowNotes(notes);
            return rest;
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

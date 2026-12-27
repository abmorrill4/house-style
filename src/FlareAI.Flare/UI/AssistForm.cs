using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// "Topic assists": the metadata and companion content authors write by hand — a meta description, index keywords,
    /// search synonyms, micro content (question/answer pairs for search and chatbots) and glossary candidates — drafted
    /// from the topic in one call. Each section has its own Copy button for pasting into Flare's editors.
    /// </summary>
    public sealed class AssistForm : Form
    {
        private readonly Label _status;
        private readonly FlowLayoutPanel _sections;

        public AssistForm(ActionRunner runner, IDocumentAdapter doc)
        {
            Text = Notify.Caption(Commands.TopicMetadata.Label) + " · " + System.IO.Path.GetFileName(doc.SourcePath ?? "");
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(760, 620);
            MinimumSize = new Size(520, 360);
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            _status = new LiveLabel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8, 8, 8, 0), Text = "Reading the topic…" };
            _sections = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8) };
            _sections.Resize += (s, e) => { foreach (Control c in _sections.Controls) c.Width = _sections.ClientSize.Width - 24; };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
            bar.Controls.Add(close);
            Controls.Add(_sections); Controls.Add(bar); Controls.Add(_status);
            CancelButton = close;
            A11y.Name(_sections, "Drafted topic details");
            A11y.Name(bar, "Dialog buttons");
            A11y.Apply(this);

            var blocks = runner.PickAllBlocks(doc); // DOM read on the UI thread
            var worker = new BackgroundWorker();
            var path = doc.SourcePath;
            worker.DoWork += (s, e) => e.Result = runner.Assist(blocks, path);
            worker.RunWorkerCompleted += (s, e) =>
            {
                if (IsDisposed) return;
                if (e.Error != null) { Diagnostics.Log("Topic assists", e.Error); ErrorReporter.Background(this, "House Style couldn't suggest topic metadata.", e.Error); _status.Text = "Failed: " + e.Error.Message; return; }
                var a = (TopicAssist)e.Result;
                var canWrite = TopicDescription.CanWrite(doc);
                _status.Text = canWrite ? "Suggested from this topic. Review each one, then add the description to the topic or copy it into Flare."
                                        : "Suggested from this topic only. Review each one, then copy it into Flare.";
                if (canWrite && (!string.IsNullOrEmpty(a.Description) || TopicDescription.Current(doc.Document) != null)) DescriptionSection(doc, a.Description ?? "");
                else Section("Meta description", a.Description ?? "", a.Description ?? "");
                Section("Index keywords  (Insert ▸ Index Keyword; one term per line)", string.Join("\n", a.Keywords.ToArray()), string.Join(";", a.Keywords.ToArray()));
                Section("Search synonyms  (Synonyms file ▸ Groups)", string.Join("\n", a.Synonyms.Select(g => string.Join(", ", g.ToArray())).ToArray()), null);
                Section("Micro content  (question/answer pairs for search results and chatbots)", string.Join("\n\n", a.MicroContent.Select(m => "Q: " + m.Key + "\nA: " + m.Value).ToArray()), null);
                Section("Glossary candidates  (terms used but not defined)", string.Join("\n", a.Glossary.Select(g => g.Key + " — " + g.Value).ToArray()), null);
            };
            Shown += (s, e) => worker.RunWorkerAsync();
        }

        /// <summary>
        /// The description: what the topic has now, the draft to review, and the button that writes it. The topic is left
        /// unsaved, because saving it would also save whatever else the writer has changed.
        /// </summary>
        private void DescriptionSection(IDocumentAdapter doc, string draft)
        {
            var operation = "House Style: " + Commands.TopicMetadata.Label;
            string before = null;   // what the topic had before the first write from this window

            var panel = new Panel { Width = _sections.ClientSize.Width - 24, Height = 210, Margin = new Padding(0, 0, 0, 10) };
            var head = new Label { Text = "Meta description", Dock = DockStyle.Top, Height = 22, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) };
            var currentCaption = new Label { Text = "Current description", Dock = DockStyle.Top, Height = 18, ForeColor = SystemColors.GrayText };
            var current = new LiveLabel { Dock = DockStyle.Top, Height = 48, AutoEllipsis = true, UseMnemonic = false };
            var box = new TextBox { Text = draft, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
            var count = new LiveLabel { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            var write = new Button { AutoSize = true };
            var putBack = new Button { Text = "Put Back", AutoSize = true, Enabled = false };
            var copy = new Button { Text = "Copy", AutoSize = true };
            var written = new LiveLabel { Dock = DockStyle.Bottom, Height = 20 };
            var tips = new ToolTip();
            tips.SetToolTip(putBack, "Return the topic to the description it had before.");
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            buttons.Controls.AddRange(new Control[] { write, putBack, copy });
            var row = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 32, ColumnCount = 2, RowCount = 1 };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.Controls.Add(count, 0, 0);
            row.Controls.Add(buttons, 1, 0);

            Action check = () =>
            {
                var problem = TopicDescription.Problem(box.Text, doc.VariableValue);
                count.Text = TopicDescription.Length(box.Text, doc.VariableValue) + " of " + TopicDescription.Limit + " characters" + (problem == null ? "" : ". " + problem);
                write.Enabled = problem == null;
            };
            Action show = () =>
            {
                var now = TopicDescription.Current(doc.Document);
                current.Text = string.IsNullOrEmpty(now) ? "This topic has no description." : now;
                write.Text = now == null ? "Add to Topic" : "Change";
                tips.SetToolTip(write, now == null ? "Write this description into the topic." : "Replace the current description with this one.");
            };
            box.TextChanged += (s, e) => { written.Text = ""; check(); };
            write.Click += (s, e) => WriteToTopic(() =>
            {
                var had = TopicDescription.Current(doc.Document);
                TopicDescription.Write(doc, box.Text, operation);
                if (!putBack.Enabled) before = had;
                putBack.Enabled = true;
                show();
                written.Text = "The description is in the topic. Save the topic to see it in Properties.";
            });
            putBack.Click += (s, e) => WriteToTopic(() =>
            {
                TopicDescription.PutBack(doc, before, operation);
                putBack.Enabled = false;
                show();
                written.Text = before == null ? "The description is removed. Save the topic to keep the change."
                                              : "The old description is back. Save the topic to keep the change.";
            });
            copy.Click += (s, e) => { try { Clipboard.SetText(box.Text); copy.Text = "Copied"; } catch (Exception ex) { Diagnostics.Log("copy", ex); } };

            // Docked from the last added to the first, so the box takes what is left.
            panel.Controls.AddRange(new Control[] { box, row, written, current, currentCaption, head });
            A11y.Name(panel, "Meta description");
            A11y.Name(box, "New description", "The suggested description. You can edit it before you add it to the topic.");
            A11y.Name(current, "Current description");
            A11y.Apply(panel);
            show();
            check();
            _sections.Controls.Add(panel);
        }

        private void WriteToTopic(Action write)
        {
            try { write(); }
            catch (ChangeNotMadeException ex)
            {
                Diagnostics.Log("description", ex);
                Notify.PlainError(this, "House Style couldn't make the change.", ex.Message, ex, Commands.TopicMetadata.Label);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("description", ex);
                Notify.Failed(this, "make the change", ex, Commands.TopicMetadata.Label);
            }
        }

        private void Section(string title, string text, string copyText)
        {
            if (string.IsNullOrEmpty(text)) return;
            var panel = new Panel { Width = _sections.ClientSize.Width - 24, Height = 40 + Math.Min(160, 18 * (text.Split('\n').Length + 1)), Margin = new Padding(0, 0, 0, 10) };
            var head = new Label { Text = title, Dock = DockStyle.Top, Height = 22, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) };
            var box = new TextBox { Text = text.Replace("\n", "\r\n"), Multiline = true, ReadOnly = false, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
            var copy = new Button { Text = "Copy", Dock = DockStyle.Right, Width = 70 };
            copy.Click += (s, e) => { try { Clipboard.SetText(copyText ?? box.Text); copy.Text = "Copied"; } catch (Exception ex) { Diagnostics.Log("copy", ex); } };
            panel.Controls.Add(box); panel.Controls.Add(copy); panel.Controls.Add(head);
            A11y.Name(panel, title); A11y.Name(box, title, "Editable draft. Select the text or use the Copy button.");
            A11y.Name(copy, "Copy " + title, "Copies this draft to the clipboard.");
            _sections.Controls.Add(panel);
        }
    }
}

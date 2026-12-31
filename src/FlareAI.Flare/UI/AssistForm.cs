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
        private readonly FlowLayoutPanel _sections, _bar;
        private readonly Panel _waiting;
        /// <summary>The drafted sections whose boxes give up height when the screen is short, with the lines each would take.</summary>
        private readonly List<KeyValuePair<Panel, int>> _drafts = new List<KeyValuePair<Panel, int>>();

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
            _bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
            _bar.Controls.Add(close);
            _waiting = new Panel { Dock = DockStyle.Top, Height = 16, Padding = new Padding(8, 0, 8, 2) };
            var progress = new ProgressBar { Dock = DockStyle.Fill, Style = ProgressBarStyle.Marquee };
            _waiting.Controls.Add(progress);
            Controls.Add(_sections); Controls.Add(_bar); Controls.Add(_waiting); Controls.Add(_status);
            CancelButton = close;
            A11y.Name(_sections, "Drafted topic details");
            A11y.Name(progress, "Progress");
            A11y.Name(_bar, "Dialog buttons");
            A11y.Apply(this);

            var blocks = runner.PickAllBlocks(doc); // DOM read on the UI thread
            var worker = new BackgroundWorker();
            var source = runner.ReadForAssist(blocks, doc.SourcePath); // and the variable lookups
            worker.DoWork += (s, e) => e.Result = runner.Assist(source);
            worker.RunWorkerCompleted += (s, e) =>
            {
                if (IsDisposed) return;
                _waiting.Visible = false;
                if (e.Error != null) { Diagnostics.Log("Topic assists", e.Error); ErrorReporter.Background(this, "House Style couldn't suggest topic metadata.", e.Error); _status.Text = "Failed: " + e.Error.Message; return; }
                var a = (TopicAssist)e.Result;
                var canWrite = TopicDescription.CanWrite(doc);
                var snippet = string.Equals(System.IO.Path.GetExtension(doc.SourcePath ?? ""), ".flsnp", StringComparison.OrdinalIgnoreCase);
                _status.Text = canWrite ? "Suggested from this topic. Review each one, then add the description to the topic or copy it into Flare."
                                        : "Suggested from this " + (snippet ? "snippet" : "topic") + ". Review each one, then copy it into Flare.";
                Func<string, string> shown = text => TopicDescription.Shown(text, doc.VariableValue);
                if (canWrite && (!string.IsNullOrEmpty(a.Description) || TopicDescription.Current(doc.Document) != null)) DescriptionSection(doc, shown(a.Description ?? ""));
                else Section("Meta description", shown(a.Description ?? ""), a.Description ?? "");
                Section("Index keywords  (Insert ▸ Index Keyword; one term per line)", string.Join("\n", a.Keywords.ToArray()), string.Join(";", a.Keywords.ToArray()));
                Section("Search synonyms  (Synonyms file ▸ Groups)", string.Join("\n", a.Synonyms.Select(g => string.Join(", ", g.ToArray())).ToArray()), null);
                Section("Micro content  (question/answer pairs for search results and chatbots)", shown(string.Join("\n\n", a.MicroContent.Select(m => "Q: " + m.Key + "\nA: " + m.Value).ToArray())), null);
                Section("Glossary candidates  (terms used but not defined)", shown(string.Join("\n", a.Glossary.Select(g => g.Key + " — " + g.Value).ToArray())), null);
                Fit();
            };
            // Both lines of text and the button take their height from the font, which is larger at higher scaling.
            _status.TextChanged += (s, e) => SizeStatus();
            _status.Resize += (s, e) => SizeStatus();
            Shown += (s, e) => worker.RunWorkerAsync();
        }

        /// <summary>
        /// The description: what the topic has now, the draft to review, and the button that writes it. The topic is left
        /// unsaved, because saving it would also save whatever else the writer has changed.
        /// </summary>
        private void DescriptionSection(IDocumentAdapter doc, string draft)
        {
            var model = new DescriptionEditor(doc, "House Style: " + Commands.TopicMetadata.Label);

            var panel = new Panel { Width = _sections.ClientSize.Width - 24, Margin = new Padding(0, 0, 0, Px(10)) };
            var head = new Label { Text = "Meta description", Dock = DockStyle.Top, Height = Line + Px(6), Font = new Font(Font, FontStyle.Bold) };
            var currentCaption = new Label { Text = "Current description", Dock = DockStyle.Top, Height = Line + Px(2), ForeColor = SystemColors.GrayText };
            var current = new LiveLabel { Dock = DockStyle.Top, AutoEllipsis = true, UseMnemonic = false };
            var box = new TextBox { Text = draft, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
            var count = new LiveLabel { Dock = DockStyle.Bottom, Height = Line + Px(6), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            var write = new Button { AutoSize = true };
            var putBack = new Button { Text = "Put Back", AutoSize = true };
            var copy = new Button { Text = "Copy", AutoSize = true };
            var written = new LiveLabel { Dock = DockStyle.Bottom, Height = Line + Px(4) };
            var tips = new ToolTip();
            tips.SetToolTip(putBack, "Return the topic to the description it had before.");
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            row.Controls.AddRange(new Control[] { copy, putBack, write });

            Action check = () =>
            {
                count.Text = model.Count(box.Text);
                write.Enabled = model.CanWrite(box.Text);
            };
            Action show = () =>
            {
                current.Text = model.Current;
                write.Text = model.WriteLabel;
                tips.SetToolTip(write, model.WriteTip);
                putBack.Enabled = model.CanPutBack;
                // As tall as the description takes, up to three lines.
                var height = TextRenderer.MeasureText(current.Text, Font, new Size(panel.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                current.Height = Math.Min(3 * Line, Math.Max(Line, height)) + Px(4);
                // What was done can take more than one line.
                var said = TextRenderer.MeasureText(written.Text, Font, new Size(panel.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                written.Height = Math.Max(Line, said) + Px(4);
                panel.Height = head.Height + currentCaption.Height + current.Height + 4 * Line + Px(8) + count.Height + row.PreferredSize.Height + written.Height;
            };
            box.TextChanged += (s, e) => { written.Text = ""; check(); };
            write.Click += (s, e) => WriteToTopic(() => { written.Text = model.Write(box.Text); show(); });
            putBack.Click += (s, e) => WriteToTopic(() => { written.Text = model.PutBack(); show(); });
            copy.Click += (s, e) => { try { Clipboard.SetText(model.Stored(box.Text)); copy.Text = "Copied"; } catch (Exception ex) { Diagnostics.Log("copy", ex); } };

            // Docked from the last added to the first, so the box takes what is left.
            panel.Controls.AddRange(new Control[] { box, count, row, written, current, currentCaption, head });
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
            var panel = new Panel { Width = _sections.ClientSize.Width - 24, Margin = new Padding(0, 0, 0, Px(10)) };
            var head = new Label { Text = title, Dock = DockStyle.Top, Height = Line + Px(6), Font = new Font(Font, FontStyle.Bold) };
            var box = new TextBox { Text = text.Replace("\n", "\r\n"), Multiline = true, ReadOnly = false, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
            // A button of the usual size at the top right of its box, wide enough for "Copied" too.
            var copy = new Button { Text = "Copied", AutoSize = true, Dock = DockStyle.Top };
            var side = new Panel { Dock = DockStyle.Right, Width = copy.PreferredSize.Width + Px(6), Padding = new Padding(Px(6), 0, 0, 0) };
            copy.Text = "Copy";
            side.Controls.Add(copy);
            copy.Click += (s, e) => { try { Clipboard.SetText(copyText ?? box.Text); copy.Text = "Copied"; } catch (Exception ex) { Diagnostics.Log("copy", ex); } };
            panel.Controls.Add(box); panel.Controls.Add(side); panel.Controls.Add(head);
            var lines = TextRenderer.MeasureText(box.Text, Font, new Size(panel.Width - side.Width - SystemInformation.VerticalScrollBarWidth - Px(8), int.MaxValue),
                                                 TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height / Line + 1;
            _drafts.Add(new KeyValuePair<Panel, int>(panel, lines));
            A11y.Name(panel, title); A11y.Name(box, title, "Editable draft. Select the text or use the Copy button.");
            A11y.Name(copy, "Copy " + title, "Copies this draft to the clipboard.");
            _sections.Controls.Add(panel);
        }

        private void SizeStatus()
        {
            var width = Math.Max(1, _status.ClientSize.Width - _status.Padding.Horizontal);
            var text = TextRenderer.MeasureText(_status.Text, Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            var height = Math.Max(Px(40), text.Height + _status.Padding.Vertical + Px(8));
            if (_status.Height != height) _status.Height = height;
        }

        private int Line { get { return Font.Height; } }

        /// <summary>A size given at 100% scaling, at this window's scaling. Controls added after the window opens aren't scaled for it.</summary>
        private int Px(int at100) { return (int)Math.Round(at100 * Math.Max(1f, Font.Height / 16f)); }

        /// <summary>Makes the window tall enough for every section, with shorter boxes on a screen that can't take them all.</summary>
        private void Fit()
        {
            var screen = Screen.FromControl(this).WorkingArea;
            var most = screen.Height - (Height - ClientSize.Height);
            var wanted = 0;
            foreach (var cap in new[] { 8, 5, 3, 2 })
            {
                foreach (var draft in _drafts)
                    draft.Key.Height = Line + Px(6) + Math.Max(2, Math.Min(cap, draft.Value)) * Line + Px(8);
                wanted = _status.Height + _bar.Height + _sections.Padding.Vertical + _sections.Controls.Cast<Control>().Sum(c => c.Height + c.Margin.Vertical) + Px(4);
                if (wanted <= most) break;
            }
            if (WindowState != FormWindowState.Normal) return;
            var centre = Top + Height / 2;
            ClientSize = new Size(ClientSize.Width, Math.Max(MinimumSize.Height - (Height - ClientSize.Height), Math.Min(wanted, most)));
            Top = Math.Max(screen.Top, Math.Min(centre - Height / 2, screen.Bottom - Height));
        }
    }
}

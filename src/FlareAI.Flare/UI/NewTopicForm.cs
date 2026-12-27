using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// New Topic: one window in two steps. The writer gives notes or files and picks what to write, then reads the draft
    /// with Things to check beside it, names it and creates it. The draft runs on a BackgroundWorker; the file is written
    /// only when the writer selects Create Topic.
    /// </summary>
    public sealed class NewTopicForm : Form
    {
        private const string Blank = "Blank topic";

        private readonly ActionRunner _runner;
        private readonly string _content, _provider;
        private readonly Func<string, string> _variableValue;

        private readonly TableLayoutPanel _ask, _review;
        private readonly TextBox _source, _more, _title, _fileName, _change;
        private readonly ListBox _files;
        private readonly TableLayoutPanel _filesRow;
        private readonly Button _addFiles, _removeFile, _draftButton, _again, _back, _create, _cancel;
        private readonly ComboBox _type, _template, _folder;
        private readonly RichTextBox _preview;
        private readonly FlowLayoutPanel _checks;
        private readonly LiveLabel _status;
        private readonly ProgressBar _progress;
        private readonly Timer _estimate = new Timer { Interval = 600 };
        private readonly List<NoteSource> _added = new List<NoteSource>();
        private readonly List<string> _changes = new List<string>();

        private TopicDraft _draft;
        private bool _busy, _reading, _fileNameTyped, _settingFileName;

        /// <summary>After OK: the file that was created, so the caller can open it and offer Undo.</summary>
        public NewFile CreatedFile { get; private set; }

        public NewTopicForm(ActionRunner runner, string content, string folder, string provider, Func<string, string> variableValue)
        {
            _runner = runner; _content = content; _provider = provider; _variableValue = variableValue;

            Text = Notify.Caption("New Topic");
            StartPosition = FormStartPosition.CenterParent;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(620, 520);
            MinimumSize = new Size(480, 440);
            MinimizeBox = false; ShowInTaskbar = false;

            // ---- step 1 ----
            _source = new TextBox { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, MaxLength = 0 };
            _files = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Height = 52 };
            _addFiles = Push("Add Files…");
            _removeFile = Push("Remove");
            _removeFile.Enabled = false;
            _filesRow = Grid(2, 0);
            _filesRow.Dock = DockStyle.Fill; _filesRow.AutoSize = true; _filesRow.Visible = false; _filesRow.Margin = Padding.Empty;
            _filesRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _filesRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _filesRow.Controls.Add(_files, 0, 0);
            _filesRow.Controls.Add(_removeFile, 1, 0);
            _type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Anchor = AnchorStyles.Left };
            foreach (var t in TopicType.All) _type.Items.Add(t);
            _template = new ComboBox { Dock = DockStyle.Fill, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
            _template.Items.Add(Blank);
            foreach (var t in TopicFile.Topics(content)) _template.Items.Add(t);
            _more = new TextBox { Dock = DockStyle.Fill };

            var choices = Grid(2, 0);
            choices.Dock = DockStyle.Fill; choices.AutoSize = true; choices.Margin = Padding.Empty;
            choices.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            choices.Controls.Add(Caption("Write"), 0, 0); choices.Controls.Add(_type, 1, 0);
            choices.Controls.Add(Caption("Based on"), 0, 1); choices.Controls.Add(_template, 1, 1);
            choices.Controls.Add(Caption("Anything else (optional)"), 0, 2); choices.Controls.Add(_more, 1, 2);

            _ask = Grid(1, 0);
            _ask.Dock = DockStyle.Fill; _ask.Padding = new Padding(9, 9, 9, 0);
            _ask.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Row(_ask, Caption("Paste your notes or a transcript"), null);
            Row(_ask, _source, new RowStyle(SizeType.Percent, 100));
            Row(_ask, _filesRow, null);
            Row(_ask, _addFiles, null);
            Row(_ask, choices, null);

            // ---- step 2 ----
            _preview = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = SystemColors.Window, HideSelection = false, DetectUrls = false, ScrollBars = RichTextBoxScrollBars.Vertical };
            _checks = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BorderStyle = BorderStyle.FixedSingle, BackColor = SystemColors.Window };
            _checks.SizeChanged += (s, e) => WrapChecks();
            _title = new TextBox { Dock = DockStyle.Fill };
            _fileName = new TextBox { Dock = DockStyle.Fill };
            _folder = new ComboBox { Dock = DockStyle.Fill };
            foreach (var f in TopicFile.Folders(content)) _folder.Items.Add(Shown_(f));
            _folder.Text = Shown_(folder);
            _change = new TextBox { Dock = DockStyle.Fill };
            _again = Push("Draft Again");
            _again.Enabled = false;

            var read = Grid(2, 2);
            read.Dock = DockStyle.Fill; read.Margin = Padding.Empty;
            read.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
            read.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            read.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            read.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            read.Controls.Add(Caption("Draft"), 0, 0); read.Controls.Add(Caption("Things to check"), 1, 0);
            read.Controls.Add(_preview, 0, 1); read.Controls.Add(_checks, 1, 1);

            var name = Grid(2, 0);
            name.Dock = DockStyle.Fill; name.AutoSize = true; name.Margin = Padding.Empty;
            name.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            name.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            name.Controls.Add(Caption("Title"), 0, 0); name.Controls.Add(_title, 1, 0);
            name.Controls.Add(Caption("File name"), 0, 1); name.Controls.Add(_fileName, 1, 1);
            name.Controls.Add(Caption("Folder"), 0, 2); name.Controls.Add(_folder, 1, 2);

            var change = Grid(3, 0);
            change.Dock = DockStyle.Fill; change.AutoSize = true; change.Margin = Padding.Empty;
            change.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            change.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            change.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            change.Controls.Add(Caption("Change the draft"), 0, 0); change.Controls.Add(_change, 1, 0); change.Controls.Add(_again, 2, 0);

            _review = Grid(1, 0);
            _review.Dock = DockStyle.Fill; _review.Padding = new Padding(9, 9, 9, 0); _review.Visible = false;
            _review.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Row(_review, read, new RowStyle(SizeType.Percent, 100));
            Row(_review, change, null);
            Row(_review, name, null);

            // ---- the bottom of both steps ----
            _status = new LiveLabel { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
            _progress = new ProgressBar { Style = ProgressBarStyle.Marquee, Width = 120, Height = 14, Anchor = AnchorStyles.Right, Visible = false };
            _draftButton = Push("Draft"); _draftButton.Enabled = false;
            _back = Push("Back"); _back.Visible = false;
            _create = Push("Create Topic"); _create.Visible = false;
            _cancel = Push("Cancel"); _cancel.DialogResult = DialogResult.Cancel;
            var bar = Grid(6, 1);
            bar.Dock = DockStyle.Bottom; bar.AutoSize = true; bar.Padding = new Padding(9, 6, 9, 9);
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (var i = 0; i < 5; i++) bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.Controls.Add(_status, 0, 0); bar.Controls.Add(_progress, 1, 0); bar.Controls.Add(_back, 2, 0);
            bar.Controls.Add(_draftButton, 3, 0); bar.Controls.Add(_create, 4, 0); bar.Controls.Add(_cancel, 5, 0);

            Controls.Add(_ask);
            Controls.Add(_review);
            Controls.Add(bar);
            CancelButton = _cancel;
            AcceptButton = _draftButton;

            A11y.Name(_source, "Paste your notes or a transcript", "Control+Enter drafts the topic.");
            A11y.Name(_files, "Files added", "Select one and press Delete to remove it.");
            A11y.Name(_removeFile, "Remove file", "Take the selected file out.");
            A11y.Name(_type, "Write");
            A11y.Name(_template, "Based on");
            A11y.Name(_more, "Anything else (optional)");
            A11y.Name(_preview, "Draft", "Read-only view of the draft.");
            A11y.Name(_checks, "Things to check");
            A11y.Name(_change, "Change the draft");
            A11y.Name(_title, "Title");
            A11y.Name(_fileName, "File name");
            A11y.Name(_folder, "Folder");
            A11y.Name(_progress, "Progress");
            A11y.Apply(this);

            _type.SelectedIndexChanged += (s, e) => { SelectRemembered(); Changed_(); };
            _type.SelectedIndex = 0;
            _template.TextChanged += (s, e) => Changed_();
            _source.TextChanged += (s, e) => Changed_();
            _more.TextChanged += (s, e) => Changed_();
            _source.KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.Return) { e.Handled = e.SuppressKeyPress = true; if (_draftButton.Enabled) _draftButton.PerformClick(); } };
            _files.SelectedIndexChanged += (s, e) => _removeFile.Enabled = !_busy && _files.SelectedIndex >= 0;
            _files.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) { e.Handled = e.SuppressKeyPress = true; RemoveFile(); } };
            _removeFile.Click += (s, e) => RemoveFile();
            _addFiles.Click += (s, e) => PickFiles();
            _draftButton.Click += (s, e) => StartDraft(null);
            _again.Click += (s, e) => StartDraft(_change.Text.Trim());
            _change.TextChanged += (s, e) => _again.Enabled = !_busy && _change.Text.Trim().Length > 0;
            // Enter in the change box drafts again, rather than creating the topic.
            _change.Enter += (s, e) => AcceptButton = _again;
            _change.Leave += (s, e) => { if (_review.Visible) AcceptButton = _create; };
            _back.Click += (s, e) => Step(false);
            _create.Click += (s, e) => CreateTopic();
            _title.TextChanged += (s, e) => { if (!_fileNameTyped) SetFileName(TopicFile.FileNameFor(_title.Text)); };
            _fileName.TextChanged += (s, e) => { if (!_settingFileName) _fileNameTyped = _fileName.Text.Length > 0; };
            _estimate.Tick += (s, e) => { _estimate.Stop(); ShowEstimate(); };
            Shown += (s, e) => _source.Focus();
            FormClosing += OnClosing;
            Disposed += (s, e) => _estimate.Dispose();
        }

        // ---- layout ------------------------------------------------------------------------------

        private static TableLayoutPanel Grid(int columns, int rows)
        {
            return new TableLayoutPanel { ColumnCount = columns, RowCount = Math.Max(1, rows), GrowStyle = TableLayoutPanelGrowStyle.AddRows };
        }

        private static void Row(TableLayoutPanel table, Control control, RowStyle style)
        {
            table.RowStyles.Add(style ?? new RowStyle(SizeType.AutoSize));
            table.Controls.Add(control, 0, table.Controls.Count);
            table.RowCount = table.Controls.Count;
        }

        private static Label Caption(string text) { return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 6, 3) }; }

        private static Button Push(string text) { return new Button { Text = text, AutoSize = true, Anchor = AnchorStyles.Right, MinimumSize = new Size(75, 0) }; }

        private static string Shown_(string folder) { return string.IsNullOrEmpty(folder) ? "Content" : @"Content\" + folder; }

        private string PickedFolder()
        {
            var text = _folder.Text.Trim().Replace('/', '\\').TrimEnd('\\');
            if (text.Equals("Content", StringComparison.OrdinalIgnoreCase)) return "";
            return text.StartsWith(@"Content\", StringComparison.OrdinalIgnoreCase) ? text.Substring(8) : text;
        }

        private void Step(bool review)
        {
            SuspendLayout();
            var area = Screen.FromControl(this).WorkingArea;
            var scale = DeviceDpi / 96f;
            MinimumSize = Size.Empty;
            var size = review ? new Size((int)(860 * scale), (int)(620 * scale)) : new Size((int)(620 * scale), (int)(520 * scale));
            var center = new Point(Left + Width / 2, Top + Height / 2);
            ClientSize = new Size(Math.Min(size.Width, area.Width - 20), Math.Min(size.Height, area.Height - 60));
            Location = new Point(Math.Max(area.Left, Math.Min(center.X - Width / 2, area.Right - Width)), Math.Max(area.Top, Math.Min(center.Y - Height / 2, area.Bottom - Height)));
            _review.Visible = review;
            _ask.Visible = !review;
            _draftButton.Visible = !review;
            _back.Visible = _create.Visible = review;
            AcceptButton = review ? _create : _draftButton;
            ResumeLayout();
            _folder.Select(0, 0);
            if (review) { _status.Text = CostLine(_draft); _title.Focus(); }
            else { ShowEstimate(); _source.Focus(); }
        }

        // ---- step 1 ------------------------------------------------------------------------------

        private void SelectRemembered()
        {
            var type = (TopicType)_type.SelectedItem;
            var remembered = TopicChoices.Template(_content, type.Name);
            var at = remembered.Length == 0 ? 0 : _template.Items.IndexOf(remembered);
            _template.SelectedIndex = Math.Max(0, at);
        }

        private bool HasSource { get { return _source.Text.Trim().Length > 0 || _added.Count > 0; } }

        private void Changed_()
        {
            _draftButton.Enabled = !_busy && !_reading && HasSource;
            _estimate.Stop();
            _estimate.Start();
        }

        private void ShowEstimate()
        {
            if (_busy || _review.Visible) return;
            if (!HasSource) { _status.Text = ""; return; }
            try
            {
                var request = BuildRequest(null);
                if (request == null) { _status.Text = ""; return; }
                var e = _runner.EstimateTopic(request, _provider);
                _status.Text = !e.Priced ? "Drafting uses about " + e.Tokens.ToString("N0") + " tokens."
                    : e.Usd < 0.01 ? "Drafting costs under $0.01." : "Drafting costs about " + Money(e.Usd) + ".";
            }
            catch (Exception ex) { Diagnostics.Log("new topic estimate", ex); _status.Text = ""; }
        }

        private static string Money(double usd) { return "$" + usd.ToString("0.00", CultureInfo.InvariantCulture); }

        private static string CostLine(TopicDraft d)
        {
            if (!d.Priced) return "This draft used " + d.Tokens.ToString("N0") + " tokens.";
            return d.Usd < 0.01 ? "This draft cost under $0.01." : "This draft cost about " + Money(d.Usd) + ".";
        }

        /// <summary>The request as the window stands; null when Based on doesn't name a topic.</summary>
        private TopicRequest BuildRequest(string change)
        {
            var picked = _template.Text.Trim();
            string path = null;
            if (picked.Length > 0 && !picked.Equals(Blank, StringComparison.OrdinalIgnoreCase))
            {
                var at = _template.FindStringExact(picked);
                if (at < 0) return null;
                path = Path.Combine(_content, (string)_template.Items[at]);
            }
            var asked = new[] { _more.Text.Trim() }.Concat(_changes).Concat(new[] { change }).Where(t => !string.IsNullOrEmpty(t));
            return new TopicRequest
            {
                Source = TopicSource.From(_source.Text, _added),
                Type = (TopicType)_type.SelectedItem,
                Template = TopicFile.LoadTemplate(path),
                Request = string.Join("\n", asked.ToArray())
            };
        }

        private void RemoveFile()
        {
            var i = _files.SelectedIndex;
            if (_busy || i < 0) return;
            _added.RemoveAt(i);
            ShowFiles();
            if (_added.Count > 0) _files.SelectedIndex = Math.Min(i, _added.Count - 1);
            Changed_();
        }

        private void ShowFiles()
        {
            _files.Items.Clear();
            foreach (var f in _added) _files.Items.Add(f.Name);
            _filesRow.Visible = _added.Count > 0;
            _removeFile.Enabled = _files.SelectedIndex >= 0;
        }

        // A large file takes a while to read, so the window stays usable meanwhile.
        private void PickFiles()
        {
            string[] names;
            using (var dlg = new OpenFileDialog { Multiselect = true, Filter = SourceFiles.Filter })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                names = dlg.FileNames;
            }
            AddFiles(names);
        }

        private void AddFiles(string[] names)
        {
            var read = new List<NoteSource>();
            var problems = new List<string>();
            var worker = new BackgroundWorker();
            _reading = true; _addFiles.Enabled = false; Changed_();
            worker.DoWork += (s, e) =>
            {
                foreach (var file in names)
                {
                    string problem;
                    var source = SourceFiles.Read(file, "New topic: add file", out problem);
                    if (source != null) read.Add(source);
                    else problems.Add(problem);
                }
            };
            worker.RunWorkerCompleted += (s, e) =>
            {
                if (IsDisposed) return;
                _reading = false; _addFiles.Enabled = !_busy;
                _added.AddRange(read);
                ShowFiles();
                Changed_();
                if (e.Error != null) { Diagnostics.Log("New topic: add file", e.Error); problems.Add(SourceFiles.Problem(e.Error)); }
                if (problems.Count > 0) Notify.Warn(this, string.Join(Environment.NewLine + Environment.NewLine, problems.ToArray()), "New Topic");
            };
            worker.RunWorkerAsync();
        }

        // ---- drafting ----------------------------------------------------------------------------

        private void Busy(bool on)
        {
            _busy = on;
            _estimate.Stop();
            _progress.Visible = on;
            _ask.Enabled = _review.Enabled = !on;
            _draftButton.Enabled = !on && HasSource;
            _back.Enabled = _create.Enabled = !on;
            _again.Enabled = !on && _change.Text.Trim().Length > 0;
            if (on) _status.Text = "Writing the draft…";
        }

        private void StartDraft(string change)
        {
            if (_busy) return;
            TopicRequest request;
            try { request = BuildRequest(change); }
            catch (Exception ex)
            {
                Diagnostics.Log("new topic: template", ex);
                Notify.Warn(this, "House Style couldn't read the template. Choose another topic in Based on.", "New Topic");
                return;
            }
            if (request == null)
            {
                Notify.Info(this, "Choose a topic in the list, or Blank topic.", "New Topic");
                _template.Focus();
                return;
            }
            TopicChoices.Remember(_content, request.Type.Name, request.Template.Path == null ? "" : (string)_template.Items[_template.FindStringExact(_template.Text.Trim())]);

            var worker = new BackgroundWorker();
            worker.DoWork += (s, e) => e.Result = _runner.DraftTopic(request);
            worker.RunWorkerCompleted += (s, e) => Drafted(e, change);
            Busy(true);
            worker.RunWorkerAsync();
        }

        private void Drafted(RunWorkerCompletedEventArgs e, string change)
        {
            if (IsDisposed) return;   // closed meanwhile: nothing is shown or written
            Busy(false);
            if (e.Error != null)
            {
                Diagnostics.Log("New topic", e.Error);
                _status.Text = "";
                var llm = e.Error as LlmException;
                var web = llm == null ? null : llm.InnerException as WebException;
                if (llm != null && llm.Failure == LlmFailure.TooLong)
                    Notify.Warn(this, "This source is too long for the AI model. Remove some files or paste less text.", "New Topic");
                else if (web != null && web.Status == WebExceptionStatus.Timeout)
                    Notify.Warn(this, "The draft took too long. Nothing was created.", "New Topic");
                else if (llm != null || e.Error is InvalidOperationException)
                    Notify.Warn(this, e.Error.Message, "New Topic");
                else ErrorReporter.Background(this, "House Style couldn't finish \"New Topic\".", e.Error);
                ShowCost();
                return;
            }
            var draft = (TopicDraft)e.Result;
            if (!draft.Usable)
            {
                Diagnostics.Log("New topic: draft refused, " + draft.Errors.Count + " problem(s)");
                _status.Text = "";
                Notify.Warn(this, "The AI's draft couldn't be used. Nothing was created." + Environment.NewLine + Environment.NewLine + draft.Errors[0], "New Topic");
                ShowCost();
                return;
            }
            _draft = draft;
            if (change != null) { _changes.Add(change); _change.Clear(); }
            else _changes.Clear();
            Render(draft);
            ShowChecks(draft);
            _title.Text = draft.Title;
            if (!_fileNameTyped) SetFileName(TopicFile.FileNameFor(draft.Title));
            if (_review.Visible) { _status.Text = CostLine(draft); _title.Focus(); }
            else Step(true);
        }

        private void ShowCost()
        {
            if (_review.Visible) _status.Text = CostLine(_draft);
            else ShowEstimate();
        }

        private void SetFileName(string name)
        {
            _settingFileName = true;
            _fileName.Text = name;
            _settingFileName = false;
        }

        // ---- the draft ---------------------------------------------------------------------------

        private void Render(TopicDraft draft)
        {
            _preview.Clear();
            var plain = _preview.Font;
            var bold = new Font(plain, FontStyle.Bold);
            var italic = new Font(plain, FontStyle.Italic);
            var code = new Font("Consolas", plain.SizeInPoints);
            var heading = new[] { new Font(plain.FontFamily, plain.SizeInPoints * 1.5f, FontStyle.Bold), new Font(plain.FontFamily, plain.SizeInPoints * 1.25f, FontStyle.Bold), bold, bold };
            Action<string, Font> add = (text, font) =>
            {
                _preview.SelectionStart = _preview.TextLength;
                _preview.SelectionFont = font;
                _preview.SelectedText = text;
            };
            Action<XmlNode, Font> inline = null;
            inline = (node, font) =>
            {
                var element = node as XmlElement;
                if (element == null) { add(node.Value ?? "", font); return; }
                if (element.LocalName == "variable")
                {
                    var name = element.GetAttribute("name");
                    add(_variableValue(name) ?? name, font);
                    return;
                }
                var next = element.Name == "strong" ? bold : element.Name == "em" ? italic : element.Name == "code" ? code : font;
                foreach (XmlNode child in element.ChildNodes) if (child.Name != "ul") inline(child, next);
            };
            Action<XmlElement, int> list = null;
            list = (element, depth) =>
            {
                var number = 0;
                foreach (var li in element.ChildNodes.OfType<XmlElement>())
                {
                    add(new string(' ', 4 * depth + 2) + (element.Name == "ol" ? (++number) + ".  " : "•  "), plain);
                    inline(li, plain);
                    add("\n", plain);
                    foreach (var nested in li.ChildNodes.OfType<XmlElement>().Where(c => c.Name == "ul")) list(nested, depth + 1);
                }
            };
            foreach (var block in draft.Blocks)
            {
                if (block.Name == "ul" || block.Name == "ol") list(block, 0);
                else if (block.Name == "table")
                {
                    foreach (XmlElement row in block.GetElementsByTagName("tr"))
                    {
                        var first = true;
                        foreach (var cell in row.ChildNodes.OfType<XmlElement>())
                        {
                            if (!first) add("  |  ", plain);
                            first = false;
                            inline(cell, cell.Name == "th" ? bold : plain);
                        }
                        add("\n", plain);
                    }
                }
                else
                {
                    inline(block, block.Name[0] == 'h' ? heading[block.Name[1] - '1'] : block.Name == "pre" ? code : plain);
                    add("\n", plain);
                }
                add("\n", plain);
            }
            _preview.Select(0, 0);
            _preview.ScrollToCaret();
        }

        private void ShowChecks(TopicDraft draft)
        {
            _checks.SuspendLayout();
            foreach (var old in _checks.Controls.Cast<Control>().ToList()) old.Dispose();
            foreach (var item in draft.Checks)
            {
                var it = item;
                if (it.Find == null && it.Details == null)
                {
                    _checks.Controls.Add(new Label { Text = it.Text, AutoSize = true, UseMnemonic = false, Margin = new Padding(6, 6, 6, 0) });
                    continue;
                }
                var link = new LinkLabel { Text = it.Text, AutoSize = true, UseMnemonic = false, Margin = new Padding(6, 6, 6, 0), LinkBehavior = LinkBehavior.HoverUnderline, AccessibleName = it.Text };
                link.LinkClicked += (s, e) => Open(it);
                _checks.Controls.Add(link);
            }
            if (draft.Checks.Count == 0) _checks.Controls.Add(new Label { Text = "Nothing to check.", AutoSize = true, Margin = new Padding(6, 6, 6, 0) });
            _checks.ResumeLayout();
            WrapChecks();
        }

        private void WrapChecks()
        {
            var width = Math.Max(80, _checks.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 12);
            foreach (Control c in _checks.Controls) c.MaximumSize = new Size(width, 0);
        }

        // Words show where they are in the draft; a list of paragraphs or issues opens to be read.
        private void Open(CheckItem item)
        {
            var at = item.Find == null ? -1 : _preview.Text.IndexOf(item.Find, StringComparison.OrdinalIgnoreCase);
            if (at >= 0 && (item.Details == null || item.Details.Count < 2))
            {
                _preview.Select(at, item.Find.Length);
                _preview.ScrollToCaret();
                _preview.Focus();
            }
            else if (item.Details != null) Notify.Report(this, "Things to check", string.Join(Environment.NewLine + Environment.NewLine, item.Details.ToArray()));
        }

        // ---- creating ----------------------------------------------------------------------------

        private void CreateTopic()
        {
            if (_busy || _draft == null) return;
            try
            {
                CreatedFile = _runner.CreateTopic(_draft, _title.Text, _content, PickedFolder(), _fileName.Text);
                DialogResult = DialogResult.OK;
            }
            catch (InvalidOperationException ex) { Notify.Warn(this, ex.Message, "New Topic"); }
            catch (Exception ex)
            {
                Diagnostics.Log("New topic: create", ex);
                Notify.Failed(this, "create the topic", ex, "New Topic");
            }
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (DialogResult == DialogResult.OK || _draft == null || e.CloseReason != CloseReason.UserClosing) return;
            if (Notify.Confirm(this, "Close without creating the topic? The draft will be lost.", "New Topic")) return;
            e.Cancel = true;
            DialogResult = DialogResult.None;
        }
    }
}

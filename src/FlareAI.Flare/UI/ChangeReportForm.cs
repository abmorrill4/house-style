using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using FlareAI.Core;
using FlareAI.Core.Editing;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// What a change across the project did: the files it changed, each opened with a double-click or Enter, and Undo.
    /// The caller opens files and does the undo, because it also closes and reopens the topics that are open in Flare.
    /// </summary>
    internal sealed class ChangeReportForm : Form
    {
        private readonly LiveLabel _head;
        private readonly ListView _list;
        private readonly Button _open, _undo;
        private readonly Action<string> _openFile;
        private readonly Action _undoChange;
        private readonly string _title;
        private readonly ProjectFolder _project;
        private readonly Button _keep;

        public ChangeReportForm(ProjectChange change, ProjectFolder project, string summary, Action<string> openFile, Action undoChange)
        {
            _title = change.Title;
            _project = project;
            _openFile = openFile;
            _undoChange = undoChange;
            Text = Notify.Caption(change.Title);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(560, 360);
            MinimumSize = new Size(360, 240);
            MinimizeBox = false; ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;

            _head = new LiveLabel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(8, 8, 8, 0), Text = summary };
            _list = new ListView { Dock = DockStyle.Fill, View = View.Details, MultiSelect = false, FullRowSelect = true, HideSelection = false };
            _list.Columns.Add("File", 420);
            _list.Columns.Add("Change", 100);
            foreach (var f in change.Files)
            {
                var item = new ListViewItem(project.Relative(f.Path)) { Tag = f };
                item.SubItems.Add(f.Kind == FileChangeKind.Created ? "New" : f.Kind == FileChangeKind.Deleted ? "Deleted" : "Changed");
                _list.Items.Add(item);
            }
            _list.SizeChanged += (s, e) => _list.Columns[0].Width = Math.Max(120, _list.ClientSize.Width - _list.Columns[1].Width);
            _list.SelectedIndexChanged += (s, e) => _open.Enabled = CanOpen();
            _list.DoubleClick += (s, e) => Open();
            _list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Return) { e.Handled = e.SuppressKeyPress = true; Open(); } };

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
            _undo = new Button { Text = "Undo", AutoSize = true };
            _open = new Button { Text = "Open", AutoSize = true, Enabled = false };
            _open.Click += (s, e) => Open();
            _undo.Click += (s, e) => Undo();
            bar.Controls.AddRange(new Control[] { close, _undo, _open });
            if (change.Interrupted)
            {
                // The way on when Undo refuses because a file was edited since.
                var keep = _keep = new Button { Text = "Keep Files", AutoSize = true };
                keep.Click += (s, e) => Safe.Run("Keep the files of a change", () =>
                {
                    try
                    {
                        change.KeepFiles();
                        keep.Enabled = _undo.Enabled = false;
                        _head.Text = "The files stay as they are now.";
                    }
                    catch (ProjectChangeException ex) { Warn(ex); }
                });
                bar.Controls.Add(keep);
            }
            Controls.Add(_list);
            Controls.Add(bar);
            Controls.Add(_head);
            CancelButton = close;
            A11y.Name(_list, "Changed files", "Press Enter to open the selected file.");
            A11y.Name(bar, "Dialog buttons");
            A11y.Apply(this);
            if (_list.Items.Count > 0) _list.Items[0].Selected = true;
            Shown += (s, e) => _list.Focus();
        }

        private ProjectFileChange Selected()
        {
            return _list.SelectedItems.Cast<ListViewItem>().Select(i => (ProjectFileChange)i.Tag).FirstOrDefault();
        }

        private bool CanOpen()
        {
            var file = Selected();
            return file != null && File.Exists(file.Path);
        }

        private void Open()
        {
            if (CanOpen()) Safe.Run("Open a changed file", () => _openFile(Selected().Path));
        }

        // The messages say "these files", so they follow.
        internal static string Message(ProjectChangeException ex, ProjectFolder project)
        {
            return ex.Files.Count == 0 ? ex.Message : ex.Message + "\n\n" + string.Join("\n", ex.Files.Select(project.Relative).ToArray());
        }

        private void Warn(ProjectChangeException ex) { Notify.Warn(this, Message(ex, _project), _title); }

        private void Undo()
        {
            try
            {
                _undoChange();
                _undo.Enabled = false;
                if (_keep != null) _keep.Enabled = false;
                _head.Text = "Undone. The files are as they were.";
                _open.Enabled = CanOpen();
            }
            catch (ProjectChangeException ex) { Warn(ex); }
            catch (Exception ex)
            {
                Diagnostics.Log("change report: undo", ex);
                Notify.Failed(this, "undo the change", ex, _title);
            }
        }
    }
}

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
    /// The list a writer chooses topics from: by folder or by TOC, with check boxes and a filter. The project is read on a
    /// BackgroundWorker. <see cref="TopicPickerModel"/> holds what is shown and chosen; this draws it.
    /// </summary>
    internal sealed class TopicPicker : UserControl
    {
        private const string Loading = "Loading topics…";

        private readonly ProjectFolder _project;
        private readonly List<string> _preselected;
        private readonly RadioButton _folders, _tocs;
        private readonly ComboBox _toc;
        private readonly TextBox _filter;
        private readonly CheckTree _tree;
        private readonly Button _all, _none;
        private readonly LiveLabel _status;
        private readonly Timer _typing = new Timer { Interval = 250 };
        // The views built so far, by TOC path; "" is the folder view.
        private readonly Dictionary<string, PickerNode> _views = new Dictionary<string, PickerNode>(StringComparer.OrdinalIgnoreCase);
        private TopicPickerModel _model;
        private PickerNode _shown;
        private bool _busy;
        private string _failed;   // the view that couldn't be read, until another is asked for
        private volatile bool _closed;

        /// <summary>Raised when what is chosen changes, and when the list comes or goes.</summary>
        public event EventHandler SelectionChanged;

        public TopicPicker(ProjectFolder project, IEnumerable<string> preselected = null)
        {
            _project = project;
            _preselected = (preselected ?? new string[0]).ToList();

            _folders = new RadioButton { Text = "Folders", AutoSize = true, Checked = true, Anchor = AnchorStyles.Left };
            _tocs = new RadioButton { Text = "TOC", AutoSize = true, Anchor = AnchorStyles.Left, Enabled = false };
            _toc = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Visible = false };
            _filter = new TextBox { Dock = DockStyle.Fill };
            _tree = new CheckTree { Dock = DockStyle.Fill, CheckBoxes = true, HideSelection = false, ShowNodeToolTips = false };
            _all = new Button { Text = "Select All", AutoSize = true, Enabled = false };
            _none = new Button { Text = "Clear All", AutoSize = true, Enabled = false };
            _status = new LiveLabel { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Text = Loading };

            var view = Row(3, 2);
            view.Controls.Add(_folders, 0, 0);
            view.Controls.Add(_tocs, 1, 0);
            view.Controls.Add(_toc, 2, 0);
            var find = Row(2, 1);
            find.Controls.Add(new Label { Text = "Filter", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            find.Controls.Add(_filter, 1, 0);
            var bar = Row(3, 2);
            bar.Dock = DockStyle.Bottom;
            bar.Controls.Add(_all, 0, 0);
            bar.Controls.Add(_none, 1, 0);
            bar.Controls.Add(_status, 2, 0);

            // Docked controls lay out from the last added, and Tab follows TabIndex.
            Controls.Add(_tree);
            Controls.Add(bar);
            Controls.Add(find);
            Controls.Add(view);
            view.TabIndex = 0; find.TabIndex = 1; _tree.TabIndex = 2; bar.TabIndex = 3;

            A11y.Name(_folders, "Folders");
            A11y.Name(_tocs, "TOC");
            A11y.Name(_toc, "TOC to show");
            A11y.Name(_filter, "Filter");
            A11y.Name(_tree, "Topics", "Press Space to select a topic or everything in a folder.");
            A11y.Apply(this);

            _folders.CheckedChanged += (s, e) => { _toc.Visible = !_folders.Checked; ShowView(); };
            _toc.SelectedIndexChanged += (s, e) => ShowView();
            _filter.TextChanged += (s, e) => { _typing.Stop(); _typing.Start(); };
            _typing.Tick += (s, e) => ApplyFilter();
            // Enter in the filter applies it. It is not the window's OK.
            _filter.PreviewKeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) e.IsInputKey = true; };
            _filter.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                ApplyFilter();
            };
            _tree.BeforeExpand += (s, e) => Fill(e.Node);
            _tree.AfterCheck += OnCheck;
            _all.Click += (s, e) => { _model.SelectAll(_shown); Sync(); };
            _none.Click += (s, e) => { _model.ClearAll(_shown); Sync(); };
        }

        private static TableLayoutPanel Row(int columns, int stretched)
        {
            var row = new TableLayoutPanel { ColumnCount = columns, RowCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            for (var i = 0; i < columns; i++)
                row.ColumnStyles.Add(i == stretched || columns == 2 && i == 1 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
            return row;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _closed = true;   // a read under way stops
                _typing.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ShowView();
        }

        /// <summary>The chosen topic and snippet files.</summary>
        public List<string> Selected { get { return _model == null ? new List<string>() : _model.Selected; } }

        /// <summary>True when the list is on screen and something in it is chosen.</summary>
        public bool CanConfirm { get { return Ready && _model.Count > 0; } }

        /// <summary>True once the reading thread has ended.</summary>
        internal Action ReadEnded;

        /// <summary>Applies the filter now. Typing applies it after a pause.</summary>
        internal void ApplyFilter()
        {
            _typing.Stop();
            Populate();
        }

        /// <summary>True once the view that was asked for is on screen.</summary>
        internal bool Ready { get { return !_busy && _shown != null; } }

        private string Wanted()
        {
            return _folders.Checked || _model == null || _toc.SelectedIndex < 0 ? "" : _model.Tocs[_toc.SelectedIndex];
        }

        // Shows the view that is asked for, reading it first when needed. One read runs at a time.
        private void ShowView()
        {
            if (_busy) return;
            var wanted = Wanted();
            if (_failed != null && _failed == wanted) return;
            _failed = null;
            if (_model != null && _views.ContainsKey(wanted)) { Populate(); return; }
            _busy = true;
            Clear(Loading);
            var model = _model;
            var ended = ReadEnded;
            var worker = new BackgroundWorker();
            worker.DoWork += (s, e) =>
            {
                try
                {
                    var m = model ?? TopicPickerModel.Load(_project, () => _closed);
                    e.Result = new KeyValuePair<TopicPickerModel, PickerNode>(m, wanted.Length == 0 ? m.ByFolder() : m.ByToc(wanted, () => _closed));
                }
                catch (OperationCanceledException) { e.Cancel = true; }
                // A TOC that fails leaves the folders to choose from.
                catch (Exception ex) when (wanted.Length > 0 && model != null)
                {
                    Diagnostics.Log("topic list TOC", ex);
                    e.Result = null;
                }
                finally { if (ended != null) ended(); }
            };
            worker.RunWorkerCompleted += (s, e) =>
            {
                worker.Dispose();
                if (IsDisposed || _closed) return;
                _busy = false;
                if (e.Error != null || e.Result == null)
                {
                    if (e.Error != null) Diagnostics.Log("topic list", e.Error);
                    _failed = wanted;
                    Clear(wanted.Length == 0 ? "House Style couldn't read the topics in this project." : "House Style couldn't read this TOC.");
                    // The writer may have asked for another view while this one was read.
                    ShowView();
                    return;
                }
                var read = (KeyValuePair<TopicPickerModel, PickerNode>)e.Result;
                if (_model == null) Adopt(read.Key);
                _views[wanted] = read.Value;
                ShowView();
            };
            worker.RunWorkerAsync();
        }

        private void Clear(string status)
        {
            _shown = null;
            _tree.Nodes.Clear();
            _status.Text = status;
            _all.Enabled = _none.Enabled = false;
            Changed();
        }

        private void Adopt(TopicPickerModel model)
        {
            _model = model;
            _model.Select(_preselected);
            foreach (var toc in model.Tocs) _toc.Items.Add(model.TocName(toc));
            if (model.Tocs.Count > 0) _toc.SelectedIndex = 0;
            _tocs.Enabled = model.Tocs.Count > 0;
        }

        private void Populate()
        {
            PickerNode view;
            if (_busy || _model == null || !_views.TryGetValue(Wanted(), out view)) return;
            var filtered = _filter.Text.Trim().Length > 0;
            _shown = _model.Filter(view, _filter.Text);
            _tree.BeginUpdate();
            try
            {
                _tree.Nodes.Clear();
                _tree.Nodes.AddRange(_shown.Children.Select(Node).ToArray());
                if (filtered) ExpandToFill();
                if (_tree.Nodes.Count > 0) _tree.SelectedNode = _tree.Nodes[0];
            }
            finally { _tree.EndUpdate(); }
            _all.Enabled = _none.Enabled = _tree.Nodes.Count > 0;
            _status.Text = _model.Status(_shown, filtered);
            Changed();
        }

        // A row's own rows are made when it is first opened: a tree of thousands of rows is slow to fill, change and clear.
        private TreeNode Node(PickerNode item)
        {
            var node = new TreeNode(Text(item)) { Tag = item, Checked = _model.IsChecked(item) };
            if (item.Children.Count > 0) node.Nodes.Add(new TreeNode());   // stands in, so the row can be opened
            return node;
        }

        private void Fill(TreeNode node)
        {
            if (node.Nodes.Count != 1 || node.Nodes[0].Tag != null) return;
            var rows = ((PickerNode)node.Tag).Children.Select(Node).ToArray();
            node.Nodes.Clear();
            node.Nodes.AddRange(rows);
        }

        // Opens the matches from the top until they fill the list. The rest open as the writer goes.
        private void ExpandToFill()
        {
            var rows = _tree.Nodes.Count;
            var next = new Stack<TreeNode>(_tree.Nodes.Cast<TreeNode>().Reverse());
            while (next.Count > 0 && rows <= _tree.VisibleCount)
            {
                var node = next.Pop();
                if (node.Nodes.Count == 0) continue;
                Fill(node);
                node.Expand();
                rows += node.Nodes.Count;
                foreach (var child in node.Nodes.Cast<TreeNode>().Reverse()) next.Push(child);
            }
        }

        // A folder's box can't show "some", so its label counts them.
        private string Text(PickerNode item)
        {
            if (item.Path != null || item.Children.Count == 0) return item.Label;
            var covers = _model.Covers(item);
            var chosen = covers.Count(_model.IsSelected);
            return chosen == 0 || chosen == covers.Count ? item.Label : item.Label + " (" + chosen + " of " + covers.Count + " selected)";
        }

        private void OnCheck(object sender, TreeViewEventArgs e)
        {
            if (e.Action == TreeViewAction.Unknown || e.Node.Tag == null) return;   // set by Sync
            _model.Check((PickerNode)e.Node.Tag, e.Node.Checked);
            // Changing other boxes from inside the tree's own notification doesn't hold.
            if (IsHandleCreated) BeginInvoke((Action)Sync);
        }

        // The same topic can be in two places, and a folder's box follows what is in it.
        private void Sync()
        {
            if (IsDisposed || _shown == null) return;
            _tree.BeginUpdate();
            try
            {
                var rows = new Stack<TreeNode>(_tree.Nodes.Cast<TreeNode>());
                while (rows.Count > 0)
                {
                    var node = rows.Pop();
                    var item = (PickerNode)node.Tag;
                    if (item == null) continue;
                    var on = _model.IsChecked(item);
                    if (node.Checked != on) node.Checked = on;
                    var text = Text(item);
                    if (node.Text != text) node.Text = text;
                    foreach (TreeNode child in node.Nodes) rows.Push(child);
                }
            }
            finally { _tree.EndUpdate(); }
            _status.Text = _model.Status(_shown, _filter.Text.Trim().Length > 0);
            Changed();
        }

        private void Changed()
        {
            var handler = SelectionChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        /// <summary>
        /// A tree with check boxes that stay right: Windows draws a second click of a double-click on a box without
        /// telling WinForms, so it is passed on as a single click.
        /// </summary>
        private sealed class CheckTree : TreeView
        {
            protected override void WndProc(ref Message m)
            {
                const int doubleClick = 0x203, buttonDown = 0x201;
                if (m.Msg == doubleClick)
                {
                    var at = unchecked((int)m.LParam.ToInt64());
                    if (HitTest((short)(at & 0xFFFF), (short)(at >> 16)).Location == TreeViewHitTestLocations.StateImage) m.Msg = buttonDown;
                }
                base.WndProc(ref m);
            }
        }
    }

    /// <summary>The topic list in a window of its own, for an action that needs topics chosen first.</summary>
    internal sealed class TopicPickerForm : Form
    {
        private readonly TopicPicker _picker;
        private readonly Button _ok;

        /// <summary>After OK: the chosen topic and snippet files.</summary>
        public List<string> Selected { get; private set; }

        public TopicPickerForm(ProjectFolder project, string title, string action, IEnumerable<string> preselected = null)
        {
            Selected = new List<string>();
            Text = Notify.Caption(title);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(520, 560);
            MinimumSize = new Size(360, 360);
            MinimizeBox = false; ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;

            _picker = new TopicPicker(project, preselected) { Dock = DockStyle.Fill, Padding = new Padding(8, 8, 8, 0) };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            _ok = new Button { Text = action, AutoSize = true, Enabled = false };
            _ok.Click += (s, e) => { Selected = _picker.Selected; DialogResult = DialogResult.OK; };
            bar.Controls.AddRange(new Control[] { cancel, _ok });
            _picker.SelectionChanged += (s, e) => _ok.Enabled = _picker.CanConfirm;

            Controls.Add(_picker);
            Controls.Add(bar);
            _picker.TabIndex = 0; bar.TabIndex = 1;
            AcceptButton = _ok;
            CancelButton = cancel;
            A11y.Name(bar, "Dialog buttons");
            A11y.Apply(this);
        }
    }
}

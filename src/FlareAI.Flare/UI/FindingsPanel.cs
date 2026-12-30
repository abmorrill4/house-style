using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.Core.Settings;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// The House Style Issues pane. The list shows every issue in reading order, grouped by section; the card below
    /// shows the selected one (what changes as a word diff, why with the cited rule, its text and example) with Change,
    /// Change All, Ignore, Edit, Rewrite and Lint Paragraph. Change writes a tracked change and moves to the next issue;
    /// the editor never switches away from the topic on its own. Rule issues show at once; the AI review arrives
    /// section by section. While getting started, a hint strip at the top carries the guided first lint and the empty
    /// list shows the getting-started checklist.
    /// </summary>
    public sealed class FindingsPanel : UserControl, IReviewHost, IRequiredTextHost
    {
        private readonly ActionRunner _runner;
        private readonly IDocumentAdapter _doc;
        private readonly Func<ActionRunner> _newRunner;
        private readonly Label _status;
        private readonly ProgressBar _progress;
        private readonly ListView _list;
        private readonly Button _acceptAll, _bulk, _recheck, _ignore, _stop;
        private readonly Label _cost;
        private readonly NoticeLink _notice;   // the last toast, kept here so a keyboard user can still reach its action
        private readonly TextBox _result;
        private int _unitCount, _doneUnits;
        private bool _stopped;
        // card
        private readonly Label _cardHead;
        private readonly RichTextBox _cardDiff;
        private readonly CardTextBox _cardWhy;   // shown in full: the card grows or scrolls, the box never does
        private Button _reopen;   // Reopen Issue on a row marked as fixed, Remove Exemption on an exempt row
        private readonly Button _accept, _changeAll, _goTo, _openFile, _reject, _edit, _refine, _reanalyze, _rule, _legend;
        // getting started: the guided first lint's hint strip, the checklist in the empty state, and the focused first Lint Project
        private readonly LinkLabel _checklist;
        // The tour's hint strip: the step's sentence, then real buttons (a link label's links can't be trusted to hit-test
        // right once its text wraps in a narrow pane).
        private readonly Panel _tourStrip;
        private readonly Label _tourText;
        private readonly FlowLayoutPanel _tourBar;
        private readonly Button _tourNext, _tourSkip, _tourDone;
        private readonly Button _showAllRules;
        private bool _focusTop;
        private string _focusLine;
        private readonly ContextMenuStrip _rejectMenu;
        private readonly ToolTip _ignoreTip;
        // project check: by rule / by file, the rule card's actions, and batches with progress
        private readonly FlowLayoutPanel _viewBar, _actions, _ruleActions;
        private readonly Label _viewLabel;
        private readonly ComboBox _levelBox, _sourceBox;
        private readonly Button _clearFilters;
        private readonly ToolTip _filterTip;
        private ReviewSource _savedSource;   // the Source the writer chose; a project report shows both sources but keeps this
        private ReviewFilter _guidedSaved;   // the filter the guided first check set aside (it lints with every issue shown)
        private bool _syncingFilter;
        private readonly RadioButton _byRule, _byFile;
        // tab bar: This Topic and Project tabs
        private readonly FlowLayoutPanel _tabs;
        private readonly TabRadio _tabTopic, _tabProject;
        private readonly Button _excluded, _ignoredBtn, _exemptions, _export;
        private string _projectName;
        private readonly Button _backToRules, _showSkipped, _fixRule, _reviewRule, _turnOffRule, _skipRule, _batchStop;
        private BatchRun _batch;
        private string _lastRule;   // the rule row to come back to after Review one by one
        private string _lastReason;   // the reason of the last Ignore: I in a walk uses it (the reasons menu asks the first time only)

        internal static Dismissals SharedDismissals { get { return Dismissed; } }
        private static Dismissals _dismissed;
        private static string _dismissedPath;
        /// <summary>The writer's ignore list, read once for the data folder in use and shared by every pane.</summary>
        private static Dismissals Dismissed
        {
            get
            {
                var path = FlareAI.Core.Paths.Dismissed;
                if (_dismissed == null || path != _dismissedPath) { _dismissed = Dismissals.Load(path); _dismissedPath = path; }
                return _dismissed;
            }
        }
        private readonly ReviewSession _session;   // the decisions; this pane renders them and forwards clicks
        private BackgroundWorker _worker;
        private bool _reviewing, _started;
        private string _lintNote;
        private volatile bool _aiOff;     // the writer chose no AI: no AI review, and cached AI suggestions stay hidden
        private volatile bool _aiSwitchedOff;   // the writer turned AI off while this review ran
        private volatile bool _aiHidden;  // a cached AI review was hidden this check
        private readonly LinkLabel _aiOffNote;
        private readonly Label _guideLine;    // which team style guide is in use, and its rule count
        // Narrow pane (Flare docks it at ~150 logical px and ignores the width we ask for): rows wrap, buttons wrap,
        // labels grow to their text; sizing rules in PaneRows.
        private readonly LinkLabel _widthTip;
        private static bool _widthTipShown;   // once per Flare session, in the first pane that is narrow
        private bool _widthTipHere;
        private readonly SplitContainer _split;
        // Short pane (#523): the lines and buttons above the list and below it are two strips. When both at full height would
        // leave the list under three rows, the bottom strip's buttons join the top one and that strip scrolls.
        private readonly Panel _header, _footer;
        // A short pane: this one row takes the place of the buttons and filters, which More Options shows over the list.
        private readonly FlowLayoutPanel _shortBar;
        private readonly Button _moreOptions;
        private readonly LiveLabel _shortStatus;
        private Control _focusBeforeShort;
        private bool _optionsOpen;
        private readonly FlowLayoutPanel _paneBar;
        private bool _fittingHeight, _relayoutPosted;
        private int _resultHeight;   // the batch result box's height when there is room for it
        private const int ShortRows = 3, CardMinHeight = 56, HeaderMinHeight = 32, ShortStatusBelow = 400;
        private readonly WalkStrip _walkStrip;   // the rule walked place by place, over the list (hidden otherwise)
        private readonly Panel _card;
        private readonly List<Button> _buttons = new List<Button>();
        private bool? _wide;                   // two one-line columns (true) or one compact column (false); null = not fitted yet
        private readonly Panel _drawerBar;     // the details drawer's bar: the selected issue's title and the hide/show button
        private readonly Label _drawerTitle;
        private readonly DrawerToggleButton _drawerToggle;
        private readonly ToolTip _tips = new ToolTip();

        /// <summary>Opens House Style Settings (the AI-off note's link).</summary>
        public Action OpenSettings { get; set; }

        private bool _rulesOnly;

        /// <summary>Lint Topic's Rules Only: no AI review, no cached AI issues, and no AI from the pane's buttons.
        /// Separate from No AI in Settings (_aiOff). Set when the pane is made; Lint Again keeps it.</summary>
        public bool RulesOnly
        {
            get { return _rulesOnly; }
            set
            {
                _rulesOnly = value;
                _ignoreTip.SetToolTip(_reanalyze, value ? LintChecksChoice.LintParagraphTip : "Lint this paragraph again.");
                _ignoreTip.SetToolTip(_refine, value ? LintChecksChoice.RewriteTip : "Ask the AI for a different suggestion.");
            }
        }

        /// <summary>Set the tab counts and show or hide the bar. -1 for an absent slot. Bar visible only when both are >= 0.</summary>
        public void SetTabs(int topicCount, int projectCount)
        {
            _tabTopic.Text = "This Topic (" + topicCount + ")";
            _tabProject.Text = "Project (" + projectCount + ")";

            var topicName = topicCount >= 0 ? "This Topic, " + Plural.Of(topicCount, "issue") : "This Topic";
            var projName = projectCount >= 0 ? "Project, " + Plural.Of(projectCount, "issue") : "Project";
            _tabTopic.AccessibleName = topicName;
            _tabProject.AccessibleName = projName;

            _tabTopic.Checked = (Slot == PaneSlot.Topic);
            _tabProject.Checked = (Slot == PaneSlot.Project);

            _tabs.Visible = topicCount >= 0 && projectCount >= 0;
        }

        /// <summary>Focus the list with the first row selected, or focus the checked tab radio if the list is empty.</summary>
        public void FocusAfterSwitch()
        {
            if (_list.Items.Count > 0)
            {
                _list.Focus();
                if (_list.SelectedItems.Count == 0) FirstSelectable().Selected = true;
            }
            else
            {
                var checked_ = Slot == PaneSlot.Topic ? _tabTopic : _tabProject;
                checked_.Focus();
            }
        }

        private volatile string _requestNote;
        private List<StyleFinding> _lint;

        /// <summary>Raised when the author clicks Close; the host hides its pane or window.</summary>
        public event EventHandler CloseRequested;

        /// <summary>Raised when the author clicks a different tab; the host shows that slot.</summary>
        public event Action<PaneSlot> TabRequested;

        /// <summary>"House Style — topic.htm" — for the host's title.</summary>
        public string Title { get; private set; }

        private readonly bool _wholeTopic;
        private IList<string> _files; // project mode: lint these files (no AI), group by file

        /// <summary>A project-wide check: every topic and snippet, style rules only, grouped by file.</summary>
        public static FindingsPanel ForProject(ActionRunner runner, IDocumentAdapter activeDoc, Func<ActionRunner> newRunner,
                                               Func<string, IDocumentAdapter> open, IList<string> files, string projectName)
        {
            var panel = new FindingsPanel(runner, activeDoc, newRunner, open, null, false, files);
            panel._projectName = projectName;
            panel.Title = PaneTitle + " · " + projectName + " (" + Plural.Of(files.Count, "file") + ")";
            return panel;
        }

        /// <summary>The pane's name in Flare.</summary>
        public const string PaneTitle = "House Style Issues";

        public bool IsProjectReport { get { return _files != null; } }

        /// <summary>The pane slot shown: Topic or Project.</summary>
        public PaneSlot Slot { get { return IsProjectReport ? PaneSlot.Project : PaneSlot.Topic; } }

        /// <summary>True once this pane has started a check, so its results (and marks) can be shown again as they are.</summary>
        public bool HasResults { get { return _started; } }

        /// <summary>True while the pane is checking.</summary>
        public bool IsBusy { get { return _reviewing; } }

        /// <summary>The findings the writer marked fixed by hand, which a fresh check does not list again.</summary>
        public List<StyleFinding> MarkedFixed() { return _session.Findings.Where(f => f.MarkedFixed).ToList(); }

        /// <summary>
        /// The issues the pane lists once its filters are cleared, by the definition a notice counts with: open, not exempt,
        /// not ignored, not fixed by hand. Holds whether or not the session keeps exempt rows in its list.
        /// </summary>
        public List<StyleFinding> ListedIssues()
        {
            return ReportCount.Listed(OpenIssues().Where(f => !f.MarkedFixed), _doc.SourcePath, Dismissed);
        }

        /// <summary>The open issues the pane lists once its filters are cleared (the tab count's issues): what a notice counts.</summary>
        public List<StyleFinding> OpenIssues()
        {
            return IsProjectReport ? _session.Open().FindAll(f => !_session.IsSkipped(f)) : _session.Open();
        }

        /// <summary>Count of open issues for the bar: for a topic, all open; for a project, open and not skipped.</summary>
        public int OpenCount()
        {
            return OpenIssues().Count;   // exempt rows stay listed but are not open
        }

        /// <summary>
        /// Finds a file open in the editor without opening it (the host's): lets the pane notice a fix undone in another
        /// file (Ctrl+Z there), on row selection and when that document changes.
        /// </summary>
        public Func<string, IDocumentAdapter> FindOpen { set { _session.OpenedDocument = value; } }

        /// <summary>A document changed in the editor: applied fixes that were undone there are live again.</summary>
        public void RecheckApplied()
        {
            if (_reviewing) return;
            _session.RecheckApplied();
        }

        /// <summary>Path of the topic this panel checks.</summary>
        public string TopicPath { get { return _doc.SourcePath; } }

        private readonly Func<string, IDocumentAdapter> _open;
        private readonly ReviewCache _cache;
        private bool _aiOnStart;
        /// <summary>Review Again with AI: the first lint doesn't use saved reviews. Lint Again does, as always.</summary>
        public bool FreshReview { get; set; }
        private int _savedUnits, _earlierUnits;

        /// <param name="open">Opens another file (a snippet) in Flare and returns its adapter, or null.</param>
        /// <param name="cache">Shared AI review cache (same content = same review, across topics, renames and sessions).</param>
        /// <param name="aiOnStart">False when the panel opens because the author switched topics: only a cached AI
        /// review is shown automatically; a new one runs on Check again (no surprise cost).</param>
        public FindingsPanel(ActionRunner runner, IDocumentAdapter doc, Func<ActionRunner> newRunner, Func<string, IDocumentAdapter> open,
                             ReviewCache cache, bool aiOnStart)
            : this(runner, doc, newRunner, open, cache, aiOnStart, null) { }

        private FindingsPanel(ActionRunner runner, IDocumentAdapter doc, Func<ActionRunner> newRunner, Func<string, IDocumentAdapter> open,
                              ReviewCache cache, bool aiOnStart, IList<string> files)
        {
            _runner = runner; _doc = doc; _newRunner = newRunner; _open = open; _cache = cache; _aiOnStart = aiOnStart; _files = files;
            _session = new ReviewSession(runner, doc, this, Dismissed, files != null);
            // The remembered level and source, applied before the first Rebuild (no handler yet). A project report has no AI
            // issues, so it always shows both sources and keeps the saved Source as it was.
            ReviewLevel savedLevel; ReviewSource savedSource;
            ReviewViewPrefs.Load(out savedLevel, out savedSource);
            _savedSource = savedSource;
            // A project report always starts on All Levels; the remembered Level applies to topic reports.
            _session.Filter = new ReviewFilter(files != null ? ReviewLevel.All : savedLevel, files != null ? ReviewSource.RulesAndAi : savedSource);
            _session.ListChanged += Rebuild;
            _session.ListChanged += UpdateExemptions;   // an exemption added or removed in the other tab
            _session.SelectRequested += Select;
            _session.StatusChanged += text => _status.Text = text;
            _session.IgnoredChanged += OnIgnoredChanged;
            _session.BatchReported += ShowResult;
            _session.Happened += OnHappened;
            _session.IsShown = () => PanelHost.IsShown(this);
            Disposed += (s, e) => _session.WatchWrites(false);
            // Keep the first check's scope: Go to selects text in the editor, which must not shrink a Check again.
            // A selection House Style made itself (Go to, selecting an issue's row) does not shrink a new Lint Topic either.
            _wholeTopic = string.IsNullOrEmpty(doc.SelectionText) || PluginSelection.Is(doc.SourcePath, doc.SelectionText);
            Title = PaneTitle + " · " + System.IO.Path.GetFileName(doc.SourcePath ?? "");
            Font = SystemFonts.MessageBoxFont;
            Padding = new Padding(6);   // no minimum width: Flare docks the pane narrow, and a minimum only cuts the right side off

            _status = new LiveLabel { Dock = DockStyle.Top, AutoSize = false, AutoEllipsis = true, Height = 36, Text = "Linting…" };
            _progress = new ProgressBar { Dock = DockStyle.Top, Height = 5, Style = ProgressBarStyle.Marquee };
            var triage = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
            _acceptAll = Btn(triage, "Fix All", (s, e) => { if (_files != null) _session.FixAllAutomatic(); else _session.FixAll(); });
            _bulk = Btn(triage, "Change All Issues", (s, e) => _session.WriteAll());
            _stop = Btn(triage, "Stop AI Review", (s, e) => StopReview());
            _stop.Visible = false;
            _batchStop = Btn(triage, "Stop after this file", (s, e) =>
            {
                if (_batch == null) return;
                _batch.Cancel();
                _batchStop.Enabled = false;
                _status.Text = "Stopping after this file. Files already changed keep their tracked changes.";
            });
            _batchStop.Visible = false;
            _legend = Btn(triage, "?", (s, e) => { using (var f = new LegendForm()) f.ShowDialog(FindForm()); });
            _session.RunBatch = RunBatchInPane;

            // Lint Project: one row per rule (most frequent first) or the issues file by file. Remembered.
            _viewBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Visible = true };
            _viewLabel = new Label { Text = "View:", AutoSize = true, Margin = new Padding(0, 6, 4, 0), Visible = files != null };
            _viewBar.Controls.Add(_viewLabel);
            var byFile = files != null && FlareAI.Core.Settings.PluginSettings.Load().ProjectViewByFile;
            _byRule = new RadioButton { Text = "By rule", AutoSize = true, Checked = !byFile, Margin = new Padding(0, 3, 8, 0) };
            _byFile = new RadioButton { Text = "By file", AutoSize = true, Checked = byFile, Margin = new Padding(0, 3, 12, 0) };
            _viewBar.Controls.Add(_byRule);
            _viewBar.Controls.Add(_byFile);
            _byRule.Visible = _byFile.Visible = files != null;
            _viewBar.SetFlowBreak(_byFile, true);

            // Level and Source: which issues the list shows. Remembered; locked during Review One by One.
            _filterTip = new ToolTip();
            // No labels: the choices say what they filter, and a narrow pane has no height to spare for a label row.
            _levelBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Level", Margin = new Padding(0, 0, 3, 3) };
            _levelBox.Items.AddRange(new object[] { "All Levels", "Errors", "Warnings", "Suggestions" });
            _sourceBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Source", Margin = new Padding(0, 0, 3, 3) };   // the row under them clears the boxes
            _sourceBox.Items.AddRange(new object[] { "Rules and AI", "Rules Only", "AI Only" });
            _levelBox.SelectedIndex = (int)_session.Filter.Level;
            _sourceBox.SelectedIndex = (int)_session.Filter.Source;
            _filterTip.SetToolTip(_levelBox, "Show only issues of one level.");
            _filterTip.SetToolTip(_sourceBox, "Show only issues from the rules, or only those from the AI.");
            _viewBar.Controls.Add(_levelBox);
            _viewBar.Controls.Add(_sourceBox);
            Fit.Track(_levelBox); Fit.Track(_sourceBox);   // as wide as the longest choice at this scaling
            _viewBar.SetFlowBreak(_sourceBox, true);
            _levelBox.SelectedIndexChanged += (s, e) => Safe.Run("Filter level", ApplyFilterChoice);
            _sourceBox.SelectedIndexChanged += (s, e) => Safe.Run("Filter source", ApplyFilterChoice);
            _clearFilters = Btn(_viewBar, "Clear Filters", (s, e) => ClearFilters());
            _filterTip.SetToolTip(_clearFilters, "Show every issue again.");
            _clearFilters.Visible = !_session.Filter.IsAll;
            _byRule.CheckedChanged += (s, e) => Safe.Run("View by rule", () => { if (_byRule.Checked) SwitchView(false); });
            _byFile.CheckedChanged += (s, e) => Safe.Run("View by file", () => { if (_byFile.Checked) SwitchView(true); });
            _backToRules = Btn(_viewBar, "All Rules", (s, e) => _session.EndRuleReview());
            _showSkipped = Btn(_viewBar, "Show Skipped Rules", (s, e) => _session.ShowSkippedRules());
            _showAllRules = Btn(_viewBar, "Show All Rules", (s, e) => ShowAllRules());
            _excluded = Btn(_viewBar, "Excluded Files", (s, e) => ShowExcluded());
            _export = Btn(_viewBar, "Export Issues…", (s, e) => ExportIssues());
            _backToRules.Visible = _showSkipped.Visible = _showAllRules.Visible = _excluded.Visible = false;
            _export.Visible = files != null;   // the bar is always shown now (the filter lives on it); the project report buttons only in Lint Project

            // Owner-drawn so a narrow list shows one line per row (a file heading keeps the end of its path).
            // Items, groups, selection, keys, menu and tooltips are the ListView's own; only the painting is ours.
            _list = new WholeRowList { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, ShowItemToolTips = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, OwnerDraw = true };
            _list.Columns.Add("Issue");
            _list.Columns.Add("Source");
            _list.Resize += (s, e) => FitColumns();
            _list.ClientSizeChanged += (s, e) => FitColumns();   // a scroll bar that comes or goes
            ((WholeRowList)_list).TooWide += () => { if (IsHandleCreated) BeginInvoke((Action)FitColumns); };
            _list.DrawColumnHeader += (s, e) => e.DrawDefault = true;
            _list.DrawItem += (s, e) => Safe.Run("Draw row", () => DrawRow(e));
            _list.DrawSubItem += (s, e) => { };   // the whole row is painted in DrawItem (hover repaints raise only DrawItem)
            _list.ColumnWidthChanging += (s, e) => { if (_wide == false && e.ColumnIndex == 1) { e.Cancel = true; e.NewWidth = 0; } };
            _list.FontChanged += (s, e) => { _wide = null; FitColumns(); };
            _list.GotFocus += (s, e) => _list.Invalidate();   // the selected row: highlighted when the list has focus, grey when not
            _list.LostFocus += (s, e) => _list.Invalidate();
            _list.SelectedIndexChanged += (s, e) => QueueSelectionChanged();
            _list.DoubleClick += (s, e) => Safe.Run("Change", Accept);
            _list.KeyDown += (s, e) => Safe.Run("List key", () => OnListKey(s, e));
            _list.MouseDown += (s, e) => Safe.Run("File heading", () => OnListMouseDown(e));
            _list.ContextMenuStrip = BuildRowMenu();

            // The card: what, why, impact, and the decision.
            // Laid out by LayoutCard (not docking): heading, what changes, why, then the buttons, each measured at the card's
            // width; when the pane is too short for all of it the card scrolls instead of stacking controls on each other.
            var card = _card = new CardPanel { Dock = DockStyle.Fill };
            // Vertical scrolling only: the parts are laid out to the card's width, so a horizontal bar is never needed (and
            // left to AutoScroll the two bars can keep each other on screen).
            card.HorizontalScroll.Maximum = 0;
            card.HorizontalScroll.Enabled = false;
            card.HorizontalScroll.Visible = false;
            card.AutoScroll = true;
            _cardHead = new Label { AutoSize = false, Height = 34, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) };
            _cardDiff = DiffView.Create();
            _cardDiff.Height = 64; _cardDiff.BackColor = SystemColors.Window;
            _cardWhy = DiffView.CreateFull();
            _cardWhy.BackColor = SystemColors.Control;
            ((CardPanel)card).KeepPlace = _cardWhy;   // clicking or tabbing into the why text doesn't move the card
            _cardWhy.SelectionChanged += (s, e) => KeepCaretInView();
            var actions = _actions = new FlowLayoutPanel { AutoSize = false, WrapContents = true, Padding = new Padding(0, 4, 0, 0) };
            // A rule row's card: change it everywhere, step through it, disable it, or put it aside for now.
            _ruleActions = new FlowLayoutPanel { AutoSize = false, WrapContents = true, Padding = new Padding(0, 4, 0, 0), Visible = false };
            _fixRule = Btn(_ruleActions, "Change All…", (s, e) => _session.FixRule(CurrentRule()));
            _reviewRule = Btn(_ruleActions, "Review One by One", (s, e) => ReviewRule());
            _turnOffRule = Btn(_ruleActions, "Disable Rule…", (s, e) => _session.TurnOffRule(CurrentRule()));
            _skipRule = Btn(_ruleActions, "Skip", (s, e) => _session.SkipRule(CurrentRule()));
            _accept = Btn(actions, "Change", (s, e) => Accept());
            _changeAll = Btn(actions, "Change All", (s, e) => _session.ChangeAll());
            _goTo = Btn(actions, "Go To", (s, e) => _session.GoToCurrent());
            _openFile = Btn(actions, "Open File", (s, e) => _session.OpenFileOfCurrent());
            _reject = Btn(actions, "Ignore ▾", (s, e) => _rejectMenu.Show(_reject, new Point(0, _reject.Height)));
            _reopen = Btn(actions, "Reopen Issue", (s, e) => ReopenCurrent()); _reopen.Visible = false;
            _edit = Btn(actions, "Edit…", (s, e) => _session.Edit());
            _refine = Btn(actions, "Rewrite…", (s, e) => Refine());
            _reanalyze = Btn(actions, "Lint Paragraph", (s, e) => Reanalyze());
            _rule = Btn(actions, "Open Guide", (s, e) => { var f = Current(); if (f != null && !string.IsNullOrEmpty(f.Link)) OpenLink(f.Link); });
            // Ignore asks why (recorded for Rule Decisions): the stored reasons stay "wrong", "fine here", "rule doesn't apply".
            _rejectMenu = new ContextMenuStrip();
            var reasons = new[]
            {
                _rejectMenu.Items.Add("The suggestion is wrong", null, (s, e) => Safe.Run("Ignore", () => RejectWith("wrong"))),
                _rejectMenu.Items.Add("It's correct in this context", null, (s, e) => Safe.Run("Ignore", () => RejectWith("fine here"))),
                _rejectMenu.Items.Add("The rule doesn't apply here", null, (s, e) => Safe.Run("Ignore", () => RejectWith("rule doesn't apply")))
            };
            foreach (var reason in reasons) reason.ToolTipText = IgnoreTip;
            var exempt = _rejectMenu.Items.Add(ExemptLabel, null, (s, e) => Safe.Run("Exempt", ExemptSelectedHere));
            exempt.ToolTipText = exempt.AccessibleDescription = ExemptTip;
            _rejectMenu.Items.Add(new ToolStripSeparator());
            _rejectMenu.Items.Add("Skip for Now", null, (s, e) => Safe.Run("Skip", _session.Skip));
            _rejectMenu.Items.Add(new ToolStripSeparator());
            var markFixed = _rejectMenu.Items.Add("Mark as Fixed", null, (s, e) => Safe.Run("Mark as Fixed", _session.MarkFixed));
            markFixed.AccessibleName = "Mark as Fixed";
            _rejectMenu.Items.Add(new ToolStripSeparator());
            _rejectMenu.Opening += (s, e) =>
            {
                var f = Current();
                markFixed.Enabled = f != null && !f.IsFixed;
                exempt.Visible = _session.CanExempt(f);
            };
            _rejectMenu.Items.Add(ReportFalsePositiveLabel, null, (s, e) => Safe.Run("Report False Positive", ReportFalsePositive));
            card.Controls.Add(actions);   // in tab order: the decision first, then the text
            card.Controls.Add(_ruleActions);
            card.Controls.Add(_cardHead);
            card.Controls.Add(_cardDiff);
            card.Controls.Add(_cardWhy);

            var split = _split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6, FixedPanel = FixedPanel.Panel2 };
            split.Panel1.Controls.Add(_list);
            // What the last batch did (changed, skipped with the reason, failed) stays here until the next check.
            _result = new TextBox { Dock = DockStyle.Bottom, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 90, Visible = false, BackColor = SystemColors.Window };
            split.Panel1.Controls.Add(_result);
            // Getting started, in the empty state: what to try next, ticked as it happens. Hide puts it away for good.
            _checklist = new LinkLabel { Dock = DockStyle.Top, AutoSize = false, Height = 20, Visible = false, Padding = new Padding(4, 4, 4, 4), AccessibleRole = AccessibleRole.Grouping, AccessibleName = "Getting started" };
            _checklist.LinkClicked += (s, e) => Safe.Run("Checklist", () => OnChecklistLink(e.Link.LinkData as string));
            split.Panel1.Controls.Add(_checklist);
            // The walk strip: the rule walked place by place. Added last, so it docks above the list and the list keeps its rows.
            _walkStrip = new WalkStrip { Visible = false };
            _walkStrip.ChangeAllClicked += (s, e) => Safe.Run("Change All", () => _session.FixRule(_session.FindBacklogRule(_session.FocusRule)));
            _walkStrip.AllRulesClicked += (s, e) => Safe.Run("All Rules", _session.EndRuleReview);
            _walkStrip.NextRuleClicked += (s, e) => Safe.Run("Next Rule", NextRuleInWalk);
            split.Panel1.Controls.Add(_walkStrip);
            split.Panel2.Controls.Add(card);
            // The drawer's bar: the selected issue's title and the button that hides or shows the details. Added after the
            // card, so it docks above it.
            _drawerBar = new Panel { Dock = DockStyle.Top, Height = Math.Max(S(26), Font.Height + S(8)) };
            _drawerTitle = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(4), 0, 0, 0), AccessibleName = "Selected issue" };
            _drawerToggle = new DrawerToggleButton { Dock = DockStyle.Right, Width = S(36), TabStop = true, UseVisualStyleBackColor = true, Padding = Padding.Empty, TriangleWidth = S(13) };
            _drawerToggle.Click += (s, e) => Safe.Run("Details", ToggleDrawer);
            _drawerBar.Controls.Add(_drawerTitle);
            _drawerBar.Controls.Add(_drawerToggle);
            split.Panel2.Controls.Add(_drawerBar);
            // The pane is laid out small first and grows: the drawer gets the writer's height (or its default share) and the
            // list what's left; the card is laid out again whenever its size or content changes.
            split.SizeChanged += (s, e) => SizeCard();
            split.SplitterMoving += (s, e) => _draggingSplitter = true;
            split.SplitterMoved += (s, e) => { if (_draggingSplitter && !_settingSplitter && _drawerOpen) _drawerWriterLogical = PaneRows.Logical(split.Panel2.Height, Dpi); _draggingSplitter = false; };
            foreach (var box in new RichTextBox[] { _cardDiff, _cardWhy })
            {
                var changed = box;
                box.SizeChanged += (s, e) => { if (changed.Tag as int? != changed.Width) changed.Tag = null; };
                box.TextChanged += (s, e) => changed.Tag = null;
            }
            card.ClientSizeChanged += (s, e) => LayoutCard();
            card.VisibleChanged += (s, e) => LayoutCard();

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 4, 0, 0) };
            _recheck = Btn(bar, "Lint Again", (s, e) => { _aiOnStart = true; Start(); });
            _exemptions = Btn(bar, "Exemptions", (s, e) => ShowExemptions()); _exemptions.Visible = false;   // on the main bar, so a topic lint shows it too; shown once the project has any
            _ignoredBtn = Btn(_files != null ? _viewBar : bar, "Ignored Issues", (s, e) => ShowIgnored()); _ignoredBtn.Visible = false;   // the view bar in Lint Project, else the main bar
            _ignore = Btn(bar, "Disable Rule…", (s, e) => { var r = CurrentRule(); if (r != null) _session.TurnOffRule(r); else _session.TurnOffRule(); });
            Btn(bar, "Close", (s, e) => { var h = CloseRequested; if (h != null) h(this, EventArgs.Empty); });

            var tips = new ToolTip();
            ApplyDrawer();
            tips.SetToolTip(_accept, "Replace the text with the suggestion.");
            tips.SetToolTip(_changeAll, "Replace every instance of this issue in the topic.");
            tips.SetToolTip(_reject, "Ignore this issue.");
            tips.SetToolTip(_goTo, "Select this text in the topic.");
            tips.SetToolTip(_openFile, "Open the file that contains this issue.");
            tips.SetToolTip(_edit, "Change the suggested text before you apply it.");
            tips.SetToolTip(_refine, "Ask the AI for a different suggestion.");
            tips.SetToolTip(_reanalyze, "Lint this paragraph again.");
            tips.SetToolTip(_rule, "Open this rule's page in the style guide.");
            tips.SetToolTip(_bulk, "Make every change in this topic, including AI rewording.");
            tips.SetToolTip(_acceptAll, "Make every automatic change in this topic.");
            tips.SetToolTip(_stop, "Stop the AI review. The issues found so far stay.");
            if (files != null) tips.SetToolTip(_acceptAll, "Make every automatic change in this project.");
            tips.SetToolTip(_batchStop, "Stop before the next file.");
            tips.SetToolTip(_byRule, "List one row per rule, most frequent first.");
            tips.SetToolTip(_byFile, "List every issue, file by file.");
            tips.SetToolTip(_fixRule, "Replace every instance of this issue in every file.");
            tips.SetToolTip(_reviewRule, "Go through this rule's issues one at a time. (Enter)");
            tips.SetToolTip(_turnOffRule, "Stop linting for this rule.");
            tips.SetToolTip(_skipRule, "Hide this rule until you lint again.");
            tips.SetToolTip(_showAllRules, "List every rule.");
            tips.SetToolTip(_export, "Save the issues to a file you can open in Excel.");
            tips.SetToolTip(_recheck, "Lint this topic again.");
            tips.SetToolTip(_legend, "Show what the symbols and buttons mean.");
            tips.SetToolTip(_ignoredBtn, "Show the issues you ignored. They stay hidden each time you lint.");
            _ignoreTip = tips;

            // The last notice (a toast vanishes by itself) stays reachable here, with its action as a focusable link.
            _notice = new NoticeLink { Dock = DockStyle.Top, AutoSize = false, Height = 20, Visible = false, AccessibleRole = AccessibleRole.Link };
            _notice.TextChanged += (s, e) => FitLabel(_notice, 0);
            _notice.VisibleChanged += (s, e) => FitLabel(_notice, 0);
            _notice.LinkClicked += (s, e) => { var n = Toast.Last; if (n != null && n.Action != null) n.Action(); };
            // Static events: subscribed while the pane has a window. Flare can destroy and recreate the handle when it
            // moves or re-docks the pane, so a subscription made once in the constructor would be lost.
            HandleCreated += (s, e) => { Toast.LastChanged -= OnNoticeChanged; Toast.LastChanged += OnNoticeChanged; OnNoticeChanged(); };
            HandleDestroyed += (s, e) => Toast.LastChanged -= OnNoticeChanged;
            OnNoticeChanged();

            _header = new Panel { Dock = DockStyle.Top, Height = 0 };
            _footer = new Panel { Dock = DockStyle.Bottom, Height = 0 };
            _paneBar = bar;
            foreach (var strip in new[] { _header, _footer })
            {
                // Vertical scrolling only, as in the card: everything is laid out to the strip's width.
                strip.HorizontalScroll.Maximum = 0; strip.HorizontalScroll.Enabled = false; strip.HorizontalScroll.Visible = false;
            }
            _header.AutoScroll = true;
            Controls.Add(split);      // Fill must be added first so docked bars take their space
            _footer.Controls.Add(bar);
            _cost = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 18, AutoEllipsis = true, ForeColor = SystemColors.GrayText, Text = AiCost.Session() };
            _footer.Controls.Add(_cost);
            _header.Controls.Add(_viewBar);
            _header.Controls.Add(triage);
            _header.Controls.Add(_progress);
            _header.Controls.Add(_notice);
            _aiOffNote = new LinkLabel { Dock = DockStyle.Top, AutoSize = false, Height = 20, Visible = false, Text = ReviewCache.AiOffNote + "  Settings", AccessibleRole = AccessibleRole.Link };
            _aiOffNote.LinkArea = new LinkArea(ReviewCache.AiOffNote.Length + 2, "Settings".Length);
            _aiOffNote.LinkClicked += (s, e) => Safe.Run("Settings", () => { var settings = OpenSettings; if (settings != null) settings(); });
            _header.Controls.Add(_aiOffNote);
            _header.Controls.Add(_status);
            _guideLine = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 20, Visible = false, ForeColor = SystemColors.GrayText, UseMnemonic = false };
            A11y.Name(_guideLine, "Team style guide");
            _header.Controls.Add(_guideLine);
            _widthTip = new LinkLabel { Dock = DockStyle.Top, AutoSize = false, Height = 20, Visible = false, Text = WidthTipText + "  Got it", AccessibleRole = AccessibleRole.Link,
                                        AccessibleName = WidthTipText, AccessibleDescription = "Got it hides this tip for good.", Padding = new Padding(0, 0, 0, 4) };
            _widthTip.LinkArea = new LinkArea(WidthTipText.Length + 2, "Got it".Length);
            _widthTip.LinkClicked += (s, e) => Safe.Run("Hide tip", HideWidthTip);
            _header.Controls.Add(_widthTip);
            // The guided first lint: one step at a time, at the very top.
            _tourStrip = new Panel { Dock = DockStyle.Top, Height = 20, Visible = false, BackColor = SystemColors.Info, ForeColor = SystemColors.InfoText,
                                     Padding = new Padding(0, 4, 0, 2), AccessibleRole = AccessibleRole.Grouping, AccessibleName = "Practice" };
            _tourBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = false, WrapContents = true, Padding = new Padding(4, 2, 4, 0), BackColor = SystemColors.Info };
            _tourText = new Label { Dock = DockStyle.Top, AutoSize = false, UseMnemonic = false, Padding = new Padding(4, 0, 4, 0), BackColor = SystemColors.Info, ForeColor = SystemColors.InfoText };
            _tourStrip.Controls.Add(_tourBar);    // docked under the text (the last added docks topmost)
            _tourStrip.Controls.Add(_tourText);
            // Run after the click returns: the strip's own buttons change under it.
            _tourNext = Btn(_tourBar, "Next", (s, e) => BeginInvoke((Action)(() => Safe.Run("Tour next", () => OnTourButton("next")))));
            _tourSkip = Btn(_tourBar, "Skip Tour", (s, e) => BeginInvoke((Action)(() => Safe.Run("Tour skip", () => OnTourButton("skip")))));
            _tourDone = Btn(_tourBar, "Done", (s, e) => BeginInvoke((Action)(() => Safe.Run("Tour done", () => OnTourButton("done")))));
            foreach (var b in new[] { _tourNext, _tourSkip, _tourDone }) b.BackColor = SystemColors.Control;
            // Tab bar: This Topic and Project tabs
            _tabs = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Visible = false };
            _tabTopic = new TabRadio { Text = "This Topic", Appearance = Appearance.Button, AutoSize = true, Margin = new Padding(0, 3, 4, 0) };
            _tabProject = new TabRadio { Text = "Project", Appearance = Appearance.Button, AutoSize = true, Margin = new Padding(0, 3, 0, 0) };
            _tabs.Controls.Add(_tabTopic);
            _tabs.Controls.Add(_tabProject);
            _tabTopic.Click += (s, e) => { if (Slot != PaneSlot.Topic) { var h = TabRequested; if (h != null) h(PaneSlot.Topic); } };
            _tabProject.Click += (s, e) => { if (Slot != PaneSlot.Project) { var h = TabRequested; if (h != null) h(PaneSlot.Project); } };
            tips.SetToolTip(_tabTopic, "Show the issues in the open topic.");
            tips.SetToolTip(_tabProject, "Show the issues from Lint Project.");
            _header.Controls.Add(_tourStrip);   // added last: the topmost line
            _header.Controls.Add(_tabs);        // very last: docks at the very top
            Controls.Add(_footer);
            Controls.Add(_header);
            _shortBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Visible = false };
            _moreOptions = Btn(_shortBar, "More Options", (s, e) => ShowOptions(!_optionsOpen));
            _shortStatus = new LiveLabel { AutoSize = false, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Text = _status.Text };
            _shortBar.Controls.Add(_shortStatus);
            Controls.Add(_shortBar);   // added after the top strip: docks above it
            _status.TextChanged += (s, e) => { _shortStatus.Text = _status.Text; _ignoreTip.SetToolTip(_shortStatus, _status.Text); };
            _stop.VisibleChanged += (s, e) => FitShortStatus();
            _batchStop.VisibleChanged += (s, e) => FitShortStatus();
            CloseOptionsAfterUse(_header);
            CloseOptionsAfterUse(bar);
            _header.Layout += (s, e) => FitPaneHeight();
            _footer.Layout += (s, e) => FitPaneHeight();
            _header.ClientSizeChanged += (s, e) => FitHeaderButtons();
            split.Panel1.SizeChanged += (s, e) => FitListExtras();
            _walkStrip.SizeChanged += (s, e) => { FitPaneHeight(); SizeCard(); };
            _walkStrip.VisibleChanged += (s, e) => { FitPaneHeight(); SizeCard(); FitListExtras(); };
            _result.VisibleChanged += (s, e) => { FitPaneHeight(); SizeCard(); FitListExtras(); };
            VisibleChanged += (s, e) => FitPaneHeight();
            HandleCreated += (s, e) =>
            {
                GuidedTour.Changed -= OnGettingStartedChanged; GettingStarted.Changed -= OnGettingStartedChanged;
                GuidedTour.Changed += OnGettingStartedChanged; GettingStarted.Changed += OnGettingStartedChanged;
                OnGettingStartedChanged();
            };
            HandleDestroyed += (s, e) => { GuidedTour.Changed -= OnGettingStartedChanged; GettingStarted.Changed -= OnGettingStartedChanged; };
            _status.TextChanged += (s, e) => { FitLabel(_status, 2); _ignoreTip.SetToolTip(_status, _status.Text); };
            _aiOffNote.VisibleChanged += (s, e) => FitLabel(_aiOffNote, 0);
            _guideLine.TextChanged += (s, e) => FitLabel(_guideLine, 0);
            _guideLine.VisibleChanged += (s, e) => FitLabel(_guideLine, 0);
            // A label that was never shown still has its default width when the handlers above measure it, which made it
            // several lines too tall. Fit again once it has its real width.
            foreach (var label in new Control[] { _guideLine, _notice, _aiOffNote })
            {
                var fit = label;
                fit.SizeChanged += (s, e) => FitLabel(fit, 0);
            }
            _tourStrip.VisibleChanged += (s, e) => LayoutTourStrip();
            _checklist.VisibleChanged += (s, e) => FitLabel(_checklist, 0);
            _cost.TextChanged += (s, e) => FitLabel(_cost, 0);
            SizeChanged += (s, e) => { if (Visible && IsHandleCreated && ClientSize.Height > 0) Settle(); else FitToWidth(); };
            HandleCreated += (s, e) => FitToWidth();
            NameControls();
            HandleDestroyed += (s, e) => { if (_worker != null && _worker.IsBusy) _worker.CancelAsync(); };
            ShowCard();
            UpdateTourStrip();
        }

        // ---- getting started -----------------------------------------------------------------------------------

        private void OnGettingStartedChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)OnGettingStartedChanged); return; }
            UpdateTourStrip();
            UpdateChecklist();
            var n = Toast.Last;
            var tour = GuidedTour.Current;
            _notice.Visible = n != null && !(tour != null && n.Text == tour.Hint);
        }

        /// <summary>What the writer did in the session: the tour and the checklist follow; the first Change gets its note.</summary>
        private void OnHappened(ReviewEvent e)
        {
            switch (e)
            {
                case ReviewEvent.Changed:
                    GettingStarted.Did(TourEvent.Changed);
                    var form = FindForm();
                    if (form != null) GettingStarted.Note(form, FirstTimeNote.FirstChange);
                    break;
                case ReviewEvent.Undone: GettingStarted.Did(TourEvent.Undone); break;
                case ReviewEvent.RuleDisabled: GettingStarted.Did(TourEvent.RuleDisabled); break;
            }
        }

        /// <summary>
        /// The hint strip: "Step 2 of 5. Select an issue and click Change." with Next (only on the step House Style can't
        /// see) and Skip Tour; after the last step, "You're ready. Lint Project lints every topic." with Done, until Done.
        /// </summary>
        private void UpdateTourStrip()
        {
            var tour = GuidedTour.Current;
            var show = tour != null;
            if (show)
            {
                var finished = tour.Step == TourStep.Finished;
                var text = finished ? tour.Hint : tour.Progress + ". " + tour.Hint;
                if (_tourText.Text != text) _tourText.Text = text;
                _tourNext.Visible = !finished && tour.NeedsNext;
                _tourSkip.Visible = !finished;
                _tourDone.Visible = finished;
                _tourStrip.AccessibleDescription = text;
            }
            if (_tourStrip.Visible != show) _tourStrip.Visible = show;
            LayoutTourStrip();
        }

        /// <summary>The strip as tall as its wrapped sentence plus its buttons, at the pane's width.</summary>
        private void LayoutTourStrip()
        {
            if (_tourStrip == null || !OwnVisible(_tourStrip)) return;
            var w = Math.Max(20, StripWidth() - _tourText.Padding.Horizontal);
            foreach (var b in new[] { _tourNext, _tourSkip, _tourDone }) FitButton(b);
            var text = TextRenderer.MeasureText(string.IsNullOrEmpty(_tourText.Text) ? " " : _tourText.Text, _tourText.Font, new Size(w, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(2);
            text += _tourText.Padding.Vertical;
            if (_tourText.Height != text) _tourText.Height = text;
            var bar = _tourBar.GetPreferredSize(new Size(w, 0)).Height;
            if (_tourBar.Height != bar) _tourBar.Height = bar;
            var h = text + bar + _tourStrip.Padding.Vertical;
            if (_tourStrip.Height != h) { _tourStrip.Height = h; FitPaneHeight(); }
        }

        private void OnTourButton(string what)
        {
            var tour = GuidedTour.Current;
            Diagnostics.Log("Tour: " + what + " clicked at " + (tour == null ? "no tour" : tour.Step.ToString()));
            if (what == "next") GettingStarted.Did(TourEvent.Next);
            else if (what == "skip" || what == "done") GettingStarted.EndTour();
        }

        /// <summary>
        /// The getting-started checklist, in the empty state (no issues listed) during the writer's first week, until every
        /// item is done or they hide it. The Review tab step can't be seen from House Style, so it has its own Done link.
        /// </summary>
        private void UpdateChecklist()
        {
            if (_checklist == null) return;
            var show = false;
            try
            {
                // A list the filter emptied shows the empty line and Clear Filters, never the checklist.
                if (!_reviewing && _list.Items.Count == 0 && (_session.Open().Count == 0 || _session.Filter.IsAll))
                {
                    var o = GettingStarted.Load();
                    var aiOn = !FlareAI.Core.Settings.PluginSettings.Load().AiOff;
                    show = o.ChecklistVisible(DateTime.UtcNow, aiOn);
                    if (show)
                    {
                        var sb = new System.Text.StringBuilder("Getting started");
                        var links = new List<int[]>(); var data = new List<string>();
                        foreach (var item in Onboarding.Items(aiOn))
                        {
                            sb.Append("\n").Append(o.IsDone(item) ? "✓ " : "○ ").Append(Onboarding.Label(item));
                            if (item == ChecklistItem.AcceptOnReviewTab && !o.IsDone(item))
                            {
                                sb.Append("  "); links.Add(new[] { sb.Length, "Done".Length }); data.Add("review"); sb.Append("Done");
                            }
                        }
                        sb.Append("\n"); links.Add(new[] { sb.Length, "Hide".Length }); data.Add("hide"); sb.Append("Hide");
                        _checklist.Links.Clear();
                        _checklist.Text = sb.ToString();
                        _checklist.Links.Clear();
                        for (var i = 0; i < links.Count; i++) _checklist.Links.Add(links[i][0], links[i][1], data[i]);
                        _checklist.AccessibleDescription = _checklist.Text.Replace("\n", ". ");
                    }
                }
            }
            catch (Exception ex) { Diagnostics.Log("checklist", ex); show = false; }
            if (_checklist.Visible != show) _checklist.Visible = show;
            if (show) FitLabel(_checklist, 0);
        }

        private void OnChecklistLink(string what)
        {
            if (what == "review") GettingStarted.Mark(ChecklistItem.AcceptOnReviewTab);
            else if (what == "hide") GettingStarted.HideChecklist();
        }

        /// <summary>Show All Rules: the first Lint Project's focus on the top rules ends.</summary>
        private void ShowAllRules()
        {
            _focusTop = false; _focusLine = null;
            _showAllRules.Visible = false;
            Rebuild();
            _status.Text = Summary();
            _list.Focus();
        }

        private void OnNoticeChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)OnNoticeChanged); return; }
            var n = Toast.Last;
            // A tour notice the hint strip already shows isn't repeated here.
            var tour = GuidedTour.Current;
            _notice.Visible = n != null && !(tour != null && n.Text == tour.Hint);
            if (n == null) return;
            _notice.Links.Clear();
            _notice.Text = n.Action == null ? n.Text : n.Text + "  " + n.ActionLabel;
            if (n.Action != null) _notice.Links.Add(n.Text.Length + 2, n.ActionLabel.Length);
            _notice.AccessibleName = "Last notice: " + n.Text + (n.Action != null ? ". " + n.ActionLabel : "");
            _notice.Announce();
        }

        /// <summary>Accessible names, descriptions and a reading-order tab sequence (status, triage, list, card, bar).</summary>
        private const string IssuesHelp = "Issues in reading order. Each row starts with its severity. A filled circle is an error, a triangle is a warning and an open circle is a suggestion. Enter changes the issue. Delete ignores it.";
        private const string HeadingHelp = "File headings collapse with Left and Right.";

        /// <summary>Shows which team style guide is in use and its rule count, from the guides the lint loaded. Never checks the folder.</summary>
        private void ShowGuideLine()
        {
            var text = _runner.GuideStatus;
            var status = Team.Current == null ? null : Team.Current.Status;
            if (status != null && status.Note != null) text = text == null ? status.Note : text + " " + status.Note;
            _guideLine.Text = text ?? "";
            _guideLine.Visible = text != null;
        }

        private void NameControls()
        {
            A11y.Name(this, PaneTitle, "Issues in the open topic, with a card for the selected one.");
            A11y.Name(_progress, "Progress");
            A11y.Name(_list, "Issues", IssuesHelp);
            A11y.Name(_result, "Result of the last batch");
            A11y.Name(_cardDiff, "What changes", "The text around the change, with removed words struck through and added words underlined.");
            A11y.Name(_cardWhy, "Why", "The reason, the guide rule and its example.");
            A11y.Name(_accept, "Change", "Replace the text with the suggestion.");
            A11y.Name(_changeAll, "Change All", "Replace every instance of this issue in the topic.");
            A11y.Name(_reject, "Ignore", "Ignore this issue. Opens a menu of reasons.");
            A11y.Name(_goTo, "Go To", "Select this text in the topic.");
            A11y.Name(_openFile, "Open File", "Open the file that contains this issue.");
            A11y.Name(_edit, "Edit", "Change the suggested text before you apply it. Opens a dialog.");
            A11y.Name(_refine, "Rewrite", "Ask the AI for a different suggestion. Opens a dialog.");
            A11y.Name(_rule, "Open Guide", "Open this rule's page in the style guide.");
            A11y.Name(_recheck, "Lint Again");
            A11y.Name(_moreOptions, "More Options", "Show the buttons and filters that don't fit in a short pane.");
            A11y.Name(_legend, "What the symbols mean", "Show what the symbols and buttons mean. Opens a dialog.");
            A11y.Name(_ignore, "Disable Rule", "Stop linting for this rule. Opens a dialog.");
            // Tab order: tour, notice, triage buttons, list, decision buttons, card text, bottom bar.
            // The bottom strip's two keep their places when a short pane moves them up into the top strip.
            var top = new Control[] { _tabs, _tourStrip, _widthTip, _status, _notice, _acceptAll.Parent, _viewBar, _progress, _cost, _recheck.Parent };
            for (var i = 0; i < top.Length; i++) top[i].TabIndex = i;
            _shortBar.TabIndex = 0; _header.TabIndex = 1; _split.TabIndex = 2; _footer.TabIndex = 3;
            A11y.Name(_acceptAll.Parent, "Actions for all issues"); A11y.Name(_recheck.Parent, "Pane actions"); A11y.Name(_accept.Parent, "Decision for the selected issue");
            A11y.Name(_viewBar, "Project report", "List the project's issues by rule or by file, or save them to a file.");
            A11y.Name(_exemptions, "Exemptions", "The text exempted from lint for this project. Opens a dialog.");
            A11y.Name(_ignoredBtn, "Ignored Issues", "Show the issues you ignored. They stay hidden each time you lint.");
            A11y.Name(_export, "Export Issues", "Save the issues to a file you can open in Excel. Opens a dialog.");
            A11y.Name(_ruleActions, "Actions for the selected rule");
            A11y.Name(_fixRule, "Change All", "Replace every instance of this issue in every file. Opens a preview.");
            A11y.Name(_reviewRule, "Review One by One", "Go through this rule's issues one at a time.");
            A11y.Name(_skipRule, "Skip", "Hide this rule until you lint again.");
            A11y.Name(_backToRules, "All Rules", "List every rule again (Escape).");
            A11y.Name(_showAllRules, "Show All Rules");
            A11y.Name(_batchStop, "Stop after this file");
            A11y.Name(_tourNext, "Next", "Go to the last step.");
            A11y.Name(_tourSkip, "Skip Tour", "End the practice.");
            A11y.Name(_tourDone, "Done", "End the practice.");
            A11y.Name(_tabs, "Issues for");
            var order = new Control[] { _tourStrip, _widthTip, _notice, _acceptAll, _bulk, _stop, _batchStop, _legend, _byRule, _byFile, _backToRules, _showSkipped, _showAllRules, _checklist, _list, _result,
                                        _accept, _changeAll, _reject, _edit, _refine, _reanalyze, _rule, _fixRule, _reviewRule, _turnOffRule, _skipRule, _cardDiff, _cardWhy, _recheck, _ignore };
            for (var i = 0; i < order.Length; i++) order[i].TabIndex = i;
            A11y.Apply(this);
        }

        /// <summary>Starts the first check. Hosts call this once the panel is placed (it needs a window handle).</summary>
        public void Begin()
        {
            if (_started) return;
            _started = true;
            if (IsHandleCreated) BeginInvoke((Action)Start);
            else HandleCreated += (s, e) => BeginInvoke((Action)Start);
        }

        /// <summary>A button sized to its text, or to the pane's width with its text wrapped when the pane is narrower (<see cref="FitButton"/>).</summary>
        private Button Btn(FlowLayoutPanel bar, string text, EventHandler click)
        {
            var b = new Button { Text = text, AutoSize = false, Margin = new Padding(0, 0, 4, 4) };
            b.Click += (s, e) => Safe.Run(text, () => click(s, e));
            b.TextChanged += (s, e) => FitButton(b);
            b.FontChanged += (s, e) => FitButton(b);
            bar.Controls.Add(b);
            _buttons.Add(b);
            FitButton(b);
            return b;
        }

        // ---- narrow pane -------------------------------------------------------------------------

        private const string WidthTipText = "Drag this pane's edge to make it wider.";

        /// <summary>This pane's DPI scale (1 at 100%, 1.25 at 125%).</summary>
        private float Dpi { get { return DeviceDpi / 96f; } }

        private int S(int px) { return PaneRows.S(px, Dpi); }

        /// <summary>The pane changed width: buttons, labels and the card head follow, and the tip shows or hides.</summary>
        private void FitToWidth()
        {
            if (Width <= 0) return;
            foreach (var b in _buttons) FitButton(b);
            FitLabel(_status, 2); FitLabel(_notice, 0); FitLabel(_aiOffNote, 0); FitLabel(_guideLine, 0); FitLabel(_cost, 0); LayoutTourStrip(); FitLabel(_checklist, 0);
            UpdateWidthTip();
            LayoutCard();
            FitShortStatus();
            FitPaneHeight();
        }

        // ---- short pane -------------------------------------------------------------------------

        /// <summary>The width inside the top strip: the pane's, less the strip's scroll bar when it shows one.</summary>
        private int StripWidth()
        {
            return _header != null && _header.VerticalScroll.Visible && _header.ClientSize.Width > 0 ? _header.ClientSize.Width : ClientSize.Width - Padding.Horizontal;
        }

        private void FitHeaderButtons()
        {
            if (Width <= 0) return;
            foreach (var b in _buttons) if (b.Parent != null && b.Parent.Parent == _header) FitButton(b);
            LayoutTourStrip();
        }

        private static int Stacked(Control strip)
        {
            var h = 0;
            foreach (Control c in strip.Controls) if (OwnVisible(c)) h += c.Height;
            return h;
        }

        private static readonly System.Reflection.MethodInfo ControlState = typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        /// <summary>The control's own Visible setting. <see cref="Control.Visible"/> is also false while a parent is hidden.</summary>
        private static bool OwnVisible(Control c) { return (bool)ControlState.Invoke(c, new object[] { 2 }); }

        private int RowsHeight(int rows) { return rows * RowHeightPx() + HeaderPx() + ListChrome(); }

        /// <summary>What the list, the divider and the drawer need to stay usable: three rows and, when the details show, part of the card.</summary>
        private int SplitNeed()
        {
            var need = RowsHeight(ShortRows) + _split.SplitterWidth + _drawerBar.Height + (_drawerOpen ? S(CardMinHeight) : 0);
            return need + ExtrasMin();
        }

        /// <summary>The least the walk strip and the batch result take from over and under the list while they show.</summary>
        private int ExtrasMin()
        {
            return (OwnVisible(_walkStrip) ? _walkStrip.ControlsHeight : 0) +
                   (_result != null && OwnVisible(_result) ? Math.Min(_result.Height, S(36)) : 0);
        }

        /// <summary>
        /// Gives the two strips their heights. With room, each is as tall as what it holds. In a short pane both give way to
        /// one row with More Options, which shows their buttons and filters where the list was. Nothing above the list
        /// scrolls, so no row of buttons is ever half shown (#523).
        /// </summary>
        private void FitPaneHeight()
        {
            if (_fittingHeight || _header == null || _footer == null || _shortBar == null || _drawerBar == null || _walkStrip == null || !Visible || !IsHandleCreated || ClientSize.Height <= 0) return;
            _fittingHeight = true;
            try
            {
                MeasureHiddenStrips();
                var total = Stacked(_header) + Stacked(_footer);
                foreach (var strip in new Control[] { _tabs, _tourStrip })
                    if (strip.Parent == _shortBar && OwnVisible(strip)) total += strip.Height;
                var room = ClientSize.Height - Padding.Vertical - SplitNeed();
                var isShort = total > room;
                var was = OwnVisible(_shortBar);
                if (!isShort && _optionsOpen) SetOptionsOpen(false);
                // Hiding and reparenting drop keyboard focus: note where it was.
                var focused = FocusedIn(this);
                var split = _split.Visible;
                var heights = _header.Height + _footer.Height;
                var moved = MoveBottomStrip(isShort);
                if (isShort) { FitShortStatus(); PlaceStripsInShortPane(); }
                else PlaceStrips(false, false);
                _shortBar.Visible = isShort;
                _header.Visible = !isShort || _optionsOpen;
                _footer.Visible = !isShort;
                _split.Visible = !_optionsOpen;
                var footer = isShort ? 0 : Stacked(_footer);
                var header = !isShort ? total - footer : _optionsOpen ? Math.Max(0, ClientSize.Height - Padding.Vertical - _shortBar.Height) : 0;
                _header.AutoScroll = _optionsOpen;
                if (_header.Height != header) _header.Height = header;
                if (_footer.Height != footer) _footer.Height = footer;
                if (moved && !isShort)
                {
                    // Labels hidden in the short pane were not measured.
                    _fittingHeight = false;
                    FitToWidth();
                    foreach (Control row in _header.Controls) if (row is FlowLayoutPanel) row.PerformLayout();
                    _fittingHeight = true;
                }
                if (focused != null && !_settling) KeepFocus(focused, was, isShort);
                // This can run inside the pane's own layout, which then leaves a strip docked where its old height put it.
                var changed = isShort != was || split != _split.Visible || heights != _header.Height + _footer.Height;
                if (IsHandleCreated && !_relayoutPosted && (changed || (!isShort && _footer.Bottom != ClientSize.Height - Padding.Bottom)))
                {
                    _relayoutPosted = true;
                    BeginInvoke((Action)(() => { _relayoutPosted = false; if (!IsDisposed) PerformLayout(); }));
                }
            }
            finally { _fittingHeight = false; }
        }

        /// <summary>
        /// The layout for this size, worked out from the size and what the pane holds. It starts from the full-height pane
        /// every time, so nothing an earlier size left behind (where strips stood, a scroll or splitter position, a
        /// measurement made at another width) can change the result.
        /// </summary>
        private void Settle()
        {
            if (_settling || _split == null || _card == null || !Visible || !IsHandleCreated || ClientSize.Height <= 0) return;
            var focused = FocusedIn(this);
            var wasShort = OwnVisible(_shortBar);
            _settling = true;
            try
            {
                _fittingHeight = true;   // the strips are moved and shown first, then measured
                MoveBottomStrip(false);
                PlaceStrips(false, false);
                _shortBar.Visible = false;
                _header.AutoScroll = false;
                _header.Visible = _footer.Visible = _split.Visible = true;
                _card.AutoScrollPosition = Point.Empty;
                _walkStrip.AutoScrollPosition = Point.Empty;
                _walkStrip.MaxHeight = 0;
                _split.Panel1MinSize = 0;   // a shorter pane must not be held to what a taller one asked for
                _split.Panel2MinSize = 0;
                _fittingHeight = false;
                FitToWidth();
                for (var pass = 0; pass < 2; pass++)   // the first pass decides which bars show, the second measures them in place
                {
                    PerformLayout();
                    foreach (Control row in _header.Controls) if (row is FlowLayoutPanel) row.PerformLayout();
                    FitPaneHeight();
                    FitColumns();
                    SizeCard();
                }
                LayoutCard(false);
                ((WholeRowList)_list).ScrollHome();
                FitColumns();
                if (_list.Items.Count > 0 && _list.ClientSize.Height > 0)
                    (_list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : _list.Items[0]).EnsureVisible();
            }
            finally { _settling = false; }
            if (focused != null) KeepFocus(focused, wasShort, OwnVisible(_shortBar));
        }

        /// <summary>
        /// Docking leaves a hidden strip at the width it last had: give it the pane's, and measure what it holds again,
        /// so the height it would need is the true one.
        /// </summary>
        private void MeasureHiddenStrips()
        {
            var width = ClientSize.Width - Padding.Horizontal;
            var changed = false;
            foreach (var strip in new[] { _header, _footer })
                if (!OwnVisible(strip) && strip.Width != width) { strip.Width = width; changed = true; }
            if (!changed) return;
            foreach (var b in _buttons) FitButton(b);
            FitLabel(_status, 2); FitLabel(_notice, 0); FitLabel(_aiOffNote, 0); FitLabel(_guideLine, 0); FitLabel(_cost, 0); LayoutTourStrip();
        }

        /// <summary>
        /// Keyboard focus stays on its control while that shows. From a control the short pane hides it goes to More Options,
        /// and back when the pane grows.
        /// </summary>
        private void KeepFocus(Control had, bool wasShort, bool isShort)
        {
            if (had.CanFocus) { if (!had.Focused) had.Focus(); return; }
            if (isShort) { if (!wasShort) _focusBeforeShort = had; _moreOptions.Focus(); }
            else if (_focusBeforeShort != null && _focusBeforeShort.CanFocus) _focusBeforeShort.Focus();
            else _list.Focus();
        }

        private static Control FocusedIn(Control c)
        {
            if (c.Focused) return c;
            foreach (Control k in c.Controls) { var f = FocusedIn(k); if (f != null) return f; }
            return null;
        }

        /// <summary>
        /// The tabs and the practice steps stay in the short pane's own row while that leaves the issues their rows.
        /// Otherwise they are under More Options with everything else, the practice steps first to go. So More Options and
        /// the status are never pushed out of the pane.
        /// </summary>
        private void PlaceStripsInShortPane()
        {
            var width = ClientSize.Width - Padding.Horizontal;
            var row = _shortBar.GetPreferredSize(new Size(width, 0)).Height;
            foreach (var strip in new Control[] { _tabs, _tourStrip })
                if (strip.Parent == _shortBar && OwnVisible(strip)) row -= strip.Height;
            var room = ClientSize.Height - Padding.Vertical - row - SplitNeed();
            var tabs = !OwnVisible(_tabs) ? 0 : _tabs.GetPreferredSize(new Size(width, 0)).Height;
            var tour = !OwnVisible(_tourStrip) ? 0 : _tourStrip.Height;
            var tabsStay = tabs <= room;
            PlaceStrips(tabsStay, tabsStay && tabs + tour <= room);
            FitShortStatus();
        }

        private void PlaceStrips(bool tabsInShortBar, bool tourInShortBar)
        {
            if ((_tabs.Parent == _shortBar) == tabsInShortBar && (_tourStrip.Parent == _shortBar) == tourInShortBar) return;
            var at = 0;
            foreach (var strip in new Control[] { _tabs, _tourStrip })
            {
                if (strip == _tabs ? tabsInShortBar : tourInShortBar)
                {
                    // Dock stays as it was: a flow panel ignores it, and changing it during a layout throws.
                    strip.Margin = Padding.Empty;
                    _shortBar.Controls.Add(strip);
                    _shortBar.Controls.SetChildIndex(strip, at++);
                    _shortBar.SetFlowBreak(strip, true);
                }
                else _header.Controls.Add(strip);   // added last: the tabs end up at the very top, the practice steps under them
            }
            // The docking order runs from the last child to the first.
            if (_tourStrip.Parent == _header) _header.Controls.SetChildIndex(_tourStrip, _header.Controls.Count - 1);
            if (_tabs.Parent == _header) _header.Controls.SetChildIndex(_tabs, _header.Controls.Count - 1);
        }

        /// <summary>
        /// In a short pane the bottom strip goes to the end of the top strip, so More Options shows both, and the Stop
        /// buttons come to the row that stays. Returns whether anything moved.
        /// </summary>
        private bool MoveBottomStrip(bool isShort)
        {
            var to = isShort ? _header : _footer;
            if (_paneBar.Parent == to) return false;
            var dock = isShort ? DockStyle.Top : DockStyle.Bottom;
            to.SuspendLayout();
            foreach (var c in new Control[] { _cost, _paneBar }) { c.Dock = dock; to.Controls.Add(c); }
            // The docking order runs from the last child to the first: these two come after everything else at the top.
            if (isShort) { to.Controls.SetChildIndex(_cost, 0); to.Controls.SetChildIndex(_paneBar, 1); }
            else { to.Controls.SetChildIndex(_paneBar, 0); to.Controls.SetChildIndex(_cost, 1); }
            to.ResumeLayout(true);
            var stops = isShort ? (Control)_shortBar : _acceptAll.Parent;
            var at = isShort ? 1 : 2;   // after More Options, or after Change All Issues
            foreach (var b in new[] { _stop, _batchStop }) { stops.Controls.Add(b); stops.Controls.SetChildIndex(b, at++); }
            foreach (Control c in _paneBar.Controls) { var b = c as Button; if (b != null) FitButton(b); }
            return true;
        }

        /// <summary>The status takes what's left of the one row, or a row of its own when little is left.</summary>
        private void FitShortStatus()
        {
            if (_shortStatus == null) return;
            FitButton(_moreOptions);
            var width = ClientSize.Width - Padding.Horizontal;
            var left = width - _shortStatus.Margin.Horizontal;
            _shortStatus.Visible = !_optionsOpen;   // More Options shows the status in full
            if (_tourStrip.Parent == _shortBar) _tourStrip.Width = width;
            if (_tabs.Parent == _shortBar) _tabs.MaximumSize = new Size(width, 0);
            else _tabs.MaximumSize = Size.Empty;
            foreach (Control c in _shortBar.Controls) if (c != _shortStatus && c != _tourStrip && c != _tabs && OwnVisible(c)) left -= c.PreferredSize.Width + c.Margin.Horizontal;
            if (left < S(100)) left = width - _shortStatus.Margin.Horizontal;
            var size = new Size(Math.Max(10, left), Math.Max(_moreOptions.PreferredSize.Height, _shortStatus.Font.Height));
            if (_shortStatus.Size != size) _shortStatus.Size = size;
        }

        /// <summary>Whether More Options is showing. Only this changes it, so the button always says what it does.</summary>
        private void SetOptionsOpen(bool open)
        {
            _optionsOpen = open;
            _moreOptions.Text = open ? "Back to Issues" : "More Options";
            _moreOptions.AccessibleName = _moreOptions.Text;
        }

        private void ShowOptions(bool open)
        {
            SetOptionsOpen(open);
            FitShortStatus();
            FitPaneHeight();
            if (open) { FitToWidth(); _header.SelectNextControl(null, true, true, true, false); }
            else { SizeCard(); _list.Focus(); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetKeyState(int key);

        private static bool ArrowKeyDown()
        {
            for (var key = (int)Keys.Left; key <= (int)Keys.Down; key++) if (GetKeyState(key) < 0) return true;
            return false;
        }

        /// <summary>Using anything under More Options goes back to the issues, as a menu does.</summary>
        private void CloseOptionsAfterUse(Control root)
        {
            Action close = () =>
            {
                if (_optionsOpen && IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed && _optionsOpen) ShowOptions(false); }));
            };
            foreach (Control c in root.Controls)
            {
                if (c is Button) c.Click += (s, e) => close();
                var radio = c as RadioButton;
                if (radio != null) radio.Click += (s, e) => { if (!ArrowKeyDown()) close(); };   // arrow keys only move between the choices
                var box = c as ComboBox;
                if (box != null)
                {
                    // Picked from the open list. Arrow keys on the closed box change the filter and stay.
                    var before = 0;
                    box.DropDown += (s, e) => before = box.SelectedIndex;
                    box.DropDownClosed += (s, e) => { if (box.SelectedIndex != before) close(); };
                }
                CloseOptionsAfterUse(c);
            }
        }

        /// <summary>
        /// The walk strip and the batch result over and under the list give way before the list loses its rows, down to the
        /// strip's counter, reason and buttons. The list's group headings give way first.
        /// </summary>
        private void FitListExtras()
        {
            if (_split == null || _walkStrip == null || _result == null || _split.Panel1.Height <= 0) return;
            var room = _split.Panel1.Height - RowsHeight(ShortRows);
            _walkStrip.MaxHeight = Math.Max(_walkStrip.ControlsHeight, room);
            if (OwnVisible(_result)) _result.Height = Math.Min(_resultHeight, Math.Max(S(36), room - (OwnVisible(_walkStrip) ? _walkStrip.Height : 0)));
            FitGroupHeadings();
        }

        /// <summary>
        /// Windows draws a heading over each group of rows (with visual styles, as in Flare), and each takes about a row.
        /// The headings show only where the list has room for three issues that each have their own.
        /// </summary>
        private void FitGroupHeadings()
        {
            var heading = _list.Font.Height + S(8);
            var show = _list.Height >= ShortRows * (RowHeightPx() + heading) + HeaderPx() + ListChrome();
            if (_list.ShowGroups == show) return;
            _list.ShowGroups = show;
            if (!show) return;
            // A row added while the headings were off was never given its group in the Windows list, and a row with no
            // group isn't drawn once they are on: give every row its group again.
            foreach (ListViewItem item in _list.Items)
            {
                var group = item.Group;
                if (group == null) continue;
                item.Group = null;
                item.Group = group;
            }
        }

        /// <summary>One line when it fits, else the full width with the text wrapped: a button never runs past the pane's edge.</summary>
        private void FitButton(Button b)
        {
            var bar = b.Parent;
            var outer = _card != null && bar != null && bar.Parent == _card && _cardWidth > 0 ? _cardWidth
                : bar != null && bar.Parent != null && (bar.Parent == _header || bar.Parent.Parent == _header) ? StripWidth()
                : ClientSize.Width - Padding.Horizontal;
            var width = outer - (bar != null ? bar.Padding.Horizontal : 0);
            var available = width - b.Margin.Horizontal;
            const TextFormatFlags Flags = TextFormatFlags.NoPrefix;
            var text = (b.Text ?? "").Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");
            var one = TextRenderer.MeasureText(text, b.Font, Size.Empty, Flags);
            var wrapped = TextRenderer.MeasureText(text, b.Font, new Size(PaneRows.ButtonTextWidth(available, Dpi), 0), Flags | TextFormatFlags.WordBreak).Height;
            var size = PaneRows.ButtonSize(one, wrapped, available, Dpi);
            if (b.Size != size) b.Size = size;
        }

        /// <summary>A label as tall as its wrapped text (the status line: at least <paramref name="minLines"/> lines, at most 40% of the pane).</summary>
        /// <summary>Why the AI review failed, short enough for the status line.</summary>
        private string FailureText(Exception error)
        {
            var e = error as FlareAI.Core.Llm.LlmException;
            return e != null && e.Failure == FlareAI.Core.Llm.LlmFailure.ModelDenied && e.Model != null
                ? FlareAI.Core.Llm.LlmErrors.RefusedModel(e.Model, _runner.Routing.TeamSets(e.Model))
                : error.Message;
        }

        private void FitLabel(Control label, int minLines)
        {
            if (label == null || (!OwnVisible(label) && label != _status)) return;
            var w = label.Width - label.Padding.Horizontal - S(4);
            if (w <= 0) return;
            var text = string.IsNullOrEmpty(label.Text) ? " " : label.Text;
            var measured = TextRenderer.MeasureText(text, label.Font, new Size(w, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            // A very long status ends with … (full text in its tooltip and for screen readers) so the list keeps its room.
            var max = label == _status && Height > 0 ? Math.Min(Height / 5, label.Font.Height * (Height < S(ShortStatusBelow) ? 2 : 4)) : 0;
            var h = PaneRows.LabelHeight(measured, label.Font.Height, minLines, max, Dpi) + label.Padding.Vertical;
            if (label.Height != h) label.Height = h;
        }

        /// <summary>Shows the "make it wider" tip the first time a narrow pane appears in this Flare session, until Got it.</summary>
        private void UpdateWidthTip()
        {
            if (_widthTip == null) return;
            var narrow = PaneRows.ShowWidthTip(Width, Dpi);
            if (!_widthTipHere && narrow && !_widthTipShown && IsHandleCreated && Parent != null)
            {
                bool dismissed;
                try { dismissed = FlareAI.Core.Settings.PluginSettings.Load().PaneWidthTipDismissed; }
                catch (Exception ex) { Diagnostics.Log("width tip", ex); dismissed = true; }
                _widthTipShown = true;
                _widthTipHere = !dismissed;
            }
            var show = _widthTipHere && narrow;
            if (_widthTip.Visible != show) _widthTip.Visible = show;
            if (show) FitLabel(_widthTip, 0);
        }

        private void HideWidthTip()
        {
            _widthTipHere = false;
            _widthTip.Visible = false;
            try
            {
                var settings = FlareAI.Core.Settings.PluginSettings.Load();
                if (!settings.PaneWidthTipDismissed) { settings.PaneWidthTipDismissed = true; settings.Save(); }
            }
            catch (Exception ex) { Diagnostics.Log("width tip: save", ex); }
            _list.Focus();
        }

        private bool _layingOutCard, _settingSplitter, _draggingSplitter;
        // The drawer's state lives for the Flare session: it survives closing and Reopen Issues (new lints make new panels).
        private static bool _drawerOpen = true;
        private static int _drawerWriterLogical;   // the drawer height the writer chose by dragging, in logical px (0 = default)

        internal static void ResetDrawerForTests() { _drawerOpen = true; _drawerWriterLogical = 0; }

        private void ApplyDrawer()
        {
            _card.Visible = _drawerOpen;
            _split.IsSplitterFixed = !_drawerOpen;
            var text = _drawerOpen ? "Hide details" : "Show details";
            _drawerToggle.Text = _drawerOpen ? "▾" : "▴";
            _drawerToggle.PointsUp = !_drawerOpen;
            _drawerToggle.Invalidate();
            _drawerToggle.AccessibleName = text;
            _tips.SetToolTip(_drawerToggle, text);
            FitPaneHeight();
            SizeCard();
        }

        private void ToggleDrawer()
        {
            _drawerOpen = !_drawerOpen;
            ApplyDrawer();
            SizeCard();
        }

        /// <summary>The bar's one plain line: the selected issue's title. Selecting never opens a hidden drawer.</summary>
        private void UpdateDrawerBar()
        {
            if (_drawerTitle == null) return;
            string text = null;
            var f = Current();
            var r = CurrentRule();
            var h = CurrentHeading();
            if (f != null) text = ProposalText(f);
            else if (r != null) text = r.Title;
            else if (h != null) text = _list.SelectedItems[0].Text;   // the heading's own text
            else if (_cardHead != null && !string.IsNullOrEmpty(_cardHead.Text))
            {
                var t = _cardHead.Text;
                var nl = t.IndexOfAny(new[] { '\r', '\n' });
                text = nl >= 0 ? t.Substring(0, nl) : t;
            }
            if (string.IsNullOrWhiteSpace(text)) text = "No issue selected";
            text = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
            _drawerTitle.Text = text;
            _tips.SetToolTip(_drawerTitle, text);
        }

        private const int DiffHeight = 64;   // logical px: the "what changes" box at full size

        /// <summary>The buttons the card shows now: a suggestion's decision, a rule row's actions, or none.</summary>
        private FlowLayoutPanel CardButtons()
        {
            if (!RuleRows) return _actions;
            return CurrentRule() != null ? _ruleActions : null;
        }

        /// <summary>
        /// Places the card's parts top to bottom at the card's width: the heading (wrapped), what changes (at least two
        /// lines), the buttons (wrapped) and why (all of its text, at least three lines, so it never has a scroll bar of its
        /// own). Nothing overlaps; a card too short for all of it scrolls as a whole. Then asks the splitter for the height
        /// the card needs.
        /// </summary>
        private void LayoutCard() { LayoutCard(true); }

        private void LayoutCard(bool thenSize)
        {
            if (_card == null || _actions == null || _ruleActions == null || _cardWhy == null || _layingOutCard) return;
            if (_settling && thenSize) return;   // Settle lays the card out itself, once its height is decided
            // Sized from the card's outer width, not its client width: whether the scroll bar shows depends on the height, and
            // the height the card asks for must not depend on the scroll bar (or the two would chase each other).
            var full = _card.Width;
            if (full <= 0) return;
            // A card not yet shown has no text boxes to measure with: make them, so it measures the same as one that has.
            var made = new[] { _cardDiff.Handle, _cardWhy.Handle };
            var total = 0;
            _layingOutCard = true;
            try
            {
                var flow = CardButtons();
                var diffMin = 2 * _cardDiff.Font.Height + S(8);
                var diffFull = Math.Max(diffMin, S(DiffHeight));
                var whyMin = 3 * _cardWhy.Font.Height + S(6);
                var ceiling = Math.Min(PaneRows.WhyCeilingMax, S(PaneRows.WhyCeiling));
                var top = S(6); var gap = S(4);
                int head, buttons;
                MeasureCard(flow, full, out head, out buttons);
                var whyText = MeasureWhy(full);
                var w = full;
                var parts = PaneRows.CardLayout(_card.Height, top, head, buttons, diffMin, diffFull, whyMin, whyText, ceiling, gap);
                if (parts[2] > _card.Height)   // it will scroll: lay out beside the scroll bar, measuring the text again at that width
                {
                    // Decided once per pass: narrower text is never shorter, so the second layout scrolls too and can't flip back.
                    w = Math.Max(20, full - SystemInformation.VerticalScrollBarWidth);
                    MeasureCard(flow, w, out head, out buttons);
                    whyText = MeasureWhy(w);
                    parts = PaneRows.CardLayout(_card.Height, top, head, buttons, diffMin, diffFull, whyMin, whyText, ceiling, gap);
                }
                var diffLines = LineTops(_cardDiff, w, diffFull);
                var lineHeight = _cardDiff.Font.Height;
                int why = parts[1], diff = WholeLines(diffLines, lineHeight, parts[0]);
                var y = top + _card.AutoScrollPosition.Y;   // ≤ 0 when the card is scrolled
                // The decision comes right after what changes: in a short pane the card scrolls to the why text, the buttons stay put.
                _cardHead.SetBounds(0, y, w, head); y += head + gap;
                _cardDiff.SetBounds(0, y, w, diff); y += diff + gap;
                if (flow != null) { flow.SetBounds(0, y, w, buttons); y += buttons + gap; }
                _cardWhy.SetBounds(0, y, w, why);
                total = parts[2] - (parts[0] - diff);

                // Where the card can end without cutting a line or a button, for SizeCard.
                if (flow != null) flow.PerformLayout();   // its rows as they stand at this width
                var rows = new List<int>();
                if (flow != null) foreach (Control c in flow.Controls) if (OwnVisible(c)) rows.Add(c.Bottom);
                var lines = new List<int>();
                for (var i = 1; i < 200; i++)
                {
                    var first = _cardWhy.GetFirstCharIndexFromLine(i);
                    if (first < 0) break;
                    lines.Add(_cardWhy.GetPositionFromCharIndex(first).Y - _cardWhy.GetPositionFromCharIndex(0).Y);
                }
                _cardCuts = h =>
                {
                    var at = PaneRows.CardLayout(h, top, head, buttons, diffMin, diffFull, whyMin, whyText, ceiling, gap);
                    if (at[2] <= h) return h;
                    var y0 = top + head;
                    var cuts = new List<int> { y0 };
                    y0 += gap + WholeLines(diffLines, lineHeight, at[0]);
                    cuts.Add(y0);
                    if (flow != null) { foreach (var bottom in rows) cuts.Add(y0 + gap + bottom); y0 += gap + buttons; }
                    foreach (var line in lines) cuts.Add(y0 + gap + line);
                    return cuts.Where(c => c <= h).DefaultIfEmpty(0).Max();
                };
            }
            finally { _layingOutCard = false; }
            // Tell the card how tall its content is: it shows the scroll bar exactly when that is more than it has.
            if (total > 0 && _card.AutoScrollMinSize.Height != total) _card.AutoScrollMinSize = new Size(0, total);
            if (total > 0 && (total > _card.Height) != _card.VerticalScroll.Visible) _card.PerformLayout();
            // Not now: this often runs inside the card's own resize, where a new splitter position doesn't resize the card.
            if (thenSize && !_sizingCard && !_sizeCardPosted && IsHandleCreated && !IsDisposed)
            {
                _sizeCardPosted = true;
                BeginInvoke((Action)(() => { _sizeCardPosted = false; if (!IsDisposed) SizeCard(); }));
            }
        }

        /// <summary>
        /// Where each line of <paramref name="box"/> starts at width <paramref name="width"/>, from the second line on. Measured
        /// in a box tall enough to need no scroll bar of its own, which would narrow the lines.
        /// </summary>
        private static List<int> LineTops(RichTextBox box, int width, int height)
        {
            var tops = new List<int>();
            if (box.TextLength == 0) return tops;
            box.Size = new Size(width, height);
            Rewrap(box);
            var zero = box.GetPositionFromCharIndex(0).Y;
            for (var i = 1; i < 200; i++)
            {
                var first = box.GetFirstCharIndexFromLine(i);
                if (first < 0) break;
                tops.Add(box.GetPositionFromCharIndex(first).Y - zero);
            }
            return tops;
        }

        /// <summary><paramref name="height"/>, or less where that would cut a line in half.</summary>
        private static int WholeLines(List<int> tops, int lineHeight, int height)
        {
            var whole = 0;
            foreach (var top in tops)
            {
                if (top > height) return whole > 0 ? whole : height;
                whole = top;
            }
            return whole + lineHeight > height ? whole : height;   // the last line
        }

        /// <summary>A rich text box can keep the line breaks of an earlier width until it is next painted: break the lines again.</summary>
        private static void Rewrap(RichTextBox box)
        {
            if (box.Tag as int? == box.Width) return;   // already broken for this width
            box.WordWrap = false;
            box.WordWrap = true;
            box.Tag = box.Width;
        }

        /// <summary>
        /// The why text's full height at width <paramref name="w"/>, read from the box itself (RichEdit's own line metrics, so
        /// italic and bold lines and symbol fallback count). Before the box has a handle, a GDI estimate stands in.
        /// </summary>
        private int MeasureWhy(int w)
        {
            if (_cardWhy.TextLength == 0) return 0;
            if (_cardWhy.Width != w) _cardWhy.Width = w;
            Rewrap(_cardWhy);
            var h = _cardWhy.ContentHeight();
            if (h > 0) return h;
            return TextRenderer.MeasureText(_cardWhy.Text, _cardWhy.Font, new Size(Math.Max(20, w - S(10)), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(8);
        }

        /// <summary>Arrow keys and Page Down in the why text: the card scrolls so the caret's line stays in view.</summary>
        private void KeepCaretInView()
        {
            if (_card == null || !_cardWhy.Focused || !_card.VerticalScroll.Visible) return;
            var p = _cardWhy.GetPositionFromCharIndex(_cardWhy.SelectionStart);
            var lineTop = _cardWhy.Top + p.Y;   // in the card's client area (Top already includes the scroll offset)
            var lineBottom = lineTop + _cardWhy.Font.Height + S(4);
            var scroll = -_card.AutoScrollPosition.Y;
            if (lineTop < 0) scroll += lineTop;
            else if (lineBottom > _card.ClientSize.Height) scroll += lineBottom - _card.ClientSize.Height;
            else return;
            _card.AutoScrollPosition = new Point(0, Math.Max(0, scroll));
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            FitPaneHeight();   // the hidden strips of a short pane raise no layout of their own
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape && _optionsOpen) { ShowOptions(false); return true; }
            return base.ProcessDialogKey(keyData);
        }

        /// <summary>
        /// The issues list, showing whole rows only: what its bottom edge would cut, a row or a group heading, is painted
        /// over. Windows scrolls a grouped list by pixels and moves what it has drawn, so the list is drawn again after a scroll.
        /// </summary>
        private sealed class WholeRowList : ListView
        {
            /// <summary>The columns are wider than the list: Windows adds its up-and-down scroll bar after they are sized.</summary>
            public event Action TooWide;

            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);

            /// <summary>Has Windows work out the frame again, which drops a sideways bar it has left behind.</summary>
            public void DropSidewaysBar()
            {
                const int StyleIndex = -16, HorizontalBar = 0x00100000, FrameOnly = 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020;
                if (IsHandleCreated && (GetWindowLong(Handle, StyleIndex) & HorizontalBar) != 0) SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, FrameOnly);
            }

            /// <summary>
            /// Scrolled back to the first row. Regrouped or scrolled while too short to show a row, Windows keeps an empty band
            /// over the first row that no scroll removes; switching the view does.
            /// </summary>
            public void ScrollHome()
            {
                if (!IsHandleCreated) return;
                View = View.List;
                View = View.Details;
            }

            private void CheckWidth()
            {
                var width = 0;
                foreach (ColumnHeader column in Columns) width += column.Width;
                if (width > ClientSize.Width && TooWide != null) TooWide();
            }

            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);

            protected override void WndProc(ref Message m)
            {
                // The columns are always fitted to the list, so it never scrolls sideways. Windows can keep the sideways
                // bar it showed while the up-and-down one was arriving, over the last row.
                const int CalcSize = 0x83, StyleIndex = -16, HorizontalBar = 0x00100000;
                if (m.Msg == CalcSize)
                {
                    var style = GetWindowLong(m.HWnd, StyleIndex);
                    if ((style & HorizontalBar) != 0) SetWindowLong(m.HWnd, StyleIndex, style & ~HorizontalBar);
                }
                base.WndProc(ref m);
                if (m.Msg == CalcSize) CheckWidth();
                const int Paint = 0x0F, PrintClient = 0x318, KeyDown = 0x100, VScroll = 0x115, MouseWheel = 0x20A, EnsureVisibleRow = 0x1013, ScrollBy = 0x1014;
                if (m.Msg == KeyDown || m.Msg == VScroll || m.Msg == MouseWheel || m.Msg == EnsureVisibleRow || m.Msg == ScrollBy) Invalidate();
                else if (m.Msg == Paint) using (var g = Graphics.FromHwnd(Handle)) BlankCutRow(g);
                else if (m.Msg == PrintClient) using (var g = Graphics.FromHdc(m.WParam)) BlankCutRow(g);
            }

            private void BlankCutRow(Graphics g)
            {
                var from = CutFrom();
                if (from >= ClientSize.Height) return;
                using (var brush = new SolidBrush(BackColor)) g.FillRectangle(brush, 0, from, ClientSize.Width, ClientSize.Height - from);
            }

            /// <summary>Where the last whole row ends, when rows go on past the bottom edge; else the list's height.</summary>
            internal int CutFrom()
            {
                var height = ClientSize.Height;
                if (Items.Count == 0) return height;
                var last = Items[Items.Count - 1];
                // A row in a collapsed group has no place, and Bounds throws for it.
                try { if (!ShowGroups && last.Bounds.Bottom <= height) return height; } catch (ArgumentException) { }
                return PaneRows.CutFrom(height, y =>
                {
                    var item = GetItemAt(Font.Height, y);
                    if (item == null) return null;
                    var bounds = item.Bounds;
                    return new PaneRows.Row(bounds.Top, bounds.Bottom, item.Index == Items.Count - 1);
                });
            }
        }

        /// <summary>The card: a tall control taking focus (the why text) doesn't scroll the card to its top.</summary>
        private sealed class CardPanel : Panel
        {
            public Control KeepPlace;
            protected override Point ScrollToControl(Control activeControl)
            {
                if (activeControl == null || activeControl != KeepPlace) return base.ScrollToControl(activeControl);
                // Part of it on screen: stay put. All of it below or above the fold: bring its top into view.
                if (activeControl.Bottom > 0 && activeControl.Top < ClientSize.Height) return DisplayRectangle.Location;
                return new Point(DisplayRectangle.X, DisplayRectangle.Y - activeControl.Top);
            }
        }

        private bool _sizeCardPosted, _sizingCard, _settling;
        private Func<int, int> _cardCuts;   // the tallest card no taller than this that ends between parts or lines

        /// <summary>The card's height within <paramref name="room"/> that cuts nothing in half at its bottom edge.</summary>
        private int WholeCardHeight(int room)
        {
            if (_cardCuts == null) return room;
            return Math.Max(0, _cardCuts(room));
        }
        private int _cardWidth;   // the width the card's buttons were last fitted to

        /// <summary>Fits the card's buttons to <paramref name="w"/> and measures the heading and the button rows at that width.</summary>
        private void MeasureCard(FlowLayoutPanel flow, int w, out int head, out int buttons)
        {
            _cardWidth = w;
            if (flow != null) foreach (Control c in flow.Controls) { var b = c as Button; if (b != null) FitButton(b); }
            var headText = string.IsNullOrEmpty(_cardHead.Text) ? " " : _cardHead.Text;
            head = TextRenderer.MeasureText(headText, _cardHead.Font, new Size(Math.Max(20, w - S(4)), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(6);
            buttons = flow == null ? 0 : flow.GetPreferredSize(new Size(w, 0)).Height;
        }

        /// <summary>
        /// The drawer gets the writer's height, or 40% of the shared area; hidden, just its bar. The list gets what's left,
        /// at least a row.
        /// </summary>
        private void SizeCard()
        {
            if (_sizingCard) return;   // setting the card's width or the splitter comes back here
            _sizingCard = true;
            try { SizeCardOnce(); } finally { _sizingCard = false; }
        }

        private void SizeCardOnce()
        {
            if (_split == null || _drawerBar == null || _split.Height <= 0 || _settingSplitter) return;
            var bar = _drawerBar.Height;
            var listMin = ListMin();
            // Details that can't show two lines are left out, and the issues keep the room.
            var width = _split.Width - _split.Panel2.Padding.Horizontal;
            if (width > 0 && _card.Width != width) _card.Width = width;
            LayoutCard(false);   // where the card can end, at this width
            var spare = _split.Height - RowsHeight(ShortRows) - ExtrasMin() - _split.SplitterWidth - bar;
            var twoLines = 2 * _card.Font.Height;
            var none = spare < twoLines || WholeCardHeight(spare) < twoLines;
            if (_split.Panel2Collapsed != none) _split.Panel2Collapsed = none;
            if (none) { FitListExtras(); FitColumns(); return; }
            if (_split.Height < listMin + bar + _split.SplitterWidth) { _split.Panel2Collapsed = true; FitListExtras(); FitColumns(); return; }
            var target = PaneRows.DrawerHeight(_drawerOpen, S(_drawerWriterLogical), _split.Height, _split.SplitterWidth, bar, listMin,
                                                 ExtrasMin() > 0 ? RowsHeight(ShortRows) + ExtrasMin() : RowsHeight(5), _drawerBar.Height + S(CardMinHeight), RowsHeight(ShortRows) + ExtrasMin());
            if (target > bar)
            {
                var body = WholeCardHeight(Math.Min(target - bar, spare));
                // The share can be under the card's first part: the card gets that part, which the list has room to give.
                for (var h = twoLines; body < twoLines && h <= spare; h += S(4)) body = WholeCardHeight(h);
                target = bar + body;
            }
            var distance = _split.Height - target - _split.SplitterWidth;
            _settingSplitter = true;
            try
            {
                // The old limits must not stop the new position.
                _split.Panel1MinSize = 0;
                _split.Panel2MinSize = 0;
                if (_split.SplitterDistance != distance) _split.SplitterDistance = distance;
                _split.Panel2MinSize = bar;
                _split.Panel1MinSize = listMin;
                _split.Panel2.PerformLayout();
                FitListExtras();   // what stands over and under the list fits the height it has now
                FitColumns();   // a scroll bar that came or went changes the width the columns have
                // A squeezed list still shows the selected row (or the first) whole.
                if (_list.Items.Count > 0)
                {
                    var sel = _list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : _list.Items[0];
                    sel.EnsureVisible();
                }
            }
            catch (Exception) { return; }
            finally { _settingSplitter = false; }
        }

        /// <summary>The least the list gets: its header (wide only), one whole row and the list's own border.</summary>
        private int ListMin()
        {
            return RowHeightPx() + HeaderPx() + ListChrome();
        }

        /// <summary>The list's border plus a little slack, so rows count as whole inside the client area.</summary>
        private int ListChrome()
        {
            var border = Math.Max(0, _list.Height - _list.ClientSize.Height);
            return Math.Max(border, S(4)) + S(4);
        }

        /// <summary>The row height the list really draws (the larger of the image list's and the first row's).</summary>
        private int RowHeightPx()
        {
            var h = _list.SmallImageList != null ? _list.SmallImageList.ImageSize.Height : _list.Font.Height + S(6);
            if (_list.Items.Count > 0) h = Math.Max(h, _list.Items[0].Bounds.Height);
            return h;
        }

        private int HeaderPx()
        {
            return _wide == false ? S(0) : _list.Font.Height + S(10);
        }

        /// <summary>
        /// One column of wrapped rows when the list is narrow, two one-line columns when it is wide; the row height follows
        /// (a ListView's rows take their height from its small image list).
        /// </summary>
        private bool _fitting;   // setting a column width can resize the list again

        private void FitColumns()
        {
            if (_fitting) return;
            _fitting = true;
            var was = _wide;
            try { FitColumnsCore(); } finally { _fitting = false; }
            if (was != _wide) SizeCard();   // the row height changed, so the list's minimum and its five rows did too
        }

        private void FitColumnsCore()
        {
            var wide = PaneRows.TwoColumns(_list.Width, Dpi);
            if (wide != _wide)
            {
                _wide = wide;
                var h = PaneRows.RowHeight(wide, _list.Font.Height, Dpi);
                var old = _list.SmallImageList;
                _list.SmallImageList = new ImageList { ImageSize = new Size(1, Math.Min(256, h)) };
                if (old != null) old.Dispose();
                _list.HeaderStyle = wide ? ColumnHeaderStyle.Nonclickable : ColumnHeaderStyle.None;
            }
            var w = Math.Max(S(40), _list.ClientSize.Width - 4);
            if (wide)
            {
                _list.Columns[0].Width = w * 62 / 100;
                _list.Columns[1].Width = w - _list.Columns[0].Width;
            }
            else
            {
                _list.Columns[0].Width = w;
                _list.Columns[1].Width = 0;
            }
            ((WholeRowList)_list).DropSidewaysBar();
            _list.Invalidate();
        }

        private const TextFormatFlags OneLine = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

        /// <summary>
        /// Paints a row: the severity glyph and suggestion (wrapped, or one line when wide), then the source or counts in small
        /// grey type. Colour and strike-through come from the item (Restyle), so an applied fix still reads as struck through.
        /// </summary>
        private void DrawRow(DrawListViewItemEventArgs e)
        {
            var item = e.Item;
            var g = e.Graphics;
            var b = e.Bounds;
            var focused = _list.Focused;
            var selected = item.Selected;
            var back = !selected ? _list.BackColor : focused ? SystemColors.Highlight : SystemColors.ButtonFace;
            var fore = !_list.Enabled ? SystemColors.GrayText : selected && focused ? SystemColors.HighlightText : item.ForeColor;
            var grey = selected && focused ? SystemColors.HighlightText : SystemColors.GrayText;
            using (var brush = new SolidBrush(back)) g.FillRectangle(brush, b);
            if (item.Tag is FileHeading)
            {
                var headFore = !_list.Enabled ? SystemColors.GrayText : selected && focused ? SystemColors.HighlightText : SystemColors.WindowText;
                using (var bold = new Font(_list.Font, FontStyle.Bold))
                {
                    var whole = new Rectangle(b.X + S(4), b.Y, Math.Max(1, b.Width - 2 * S(4)), b.Height);
                    if (_wide == false)
                    {
                        // Compact: cut the middle, so the end of the path (the file name) stays.
                        var shown = PaneRows.EllipsizeMiddle(item.Text, s => TextRenderer.MeasureText(g, s, bold, Size.Empty, OneLine).Width, whole.Width, 2);
                        TextRenderer.DrawText(g, shown, bold, whole, headFore, OneLine | TextFormatFlags.VerticalCenter);
                    }
                    else
                        TextRenderer.DrawText(g, item.Text, bold, whole, headFore, OneLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                }
                if ((e.State & ListViewItemStates.Focused) != 0 && focused) ControlPaint.DrawFocusRectangle(g, b, headFore, back);
                return;
            }
            var font = item.Font ?? _list.Font;
            var pad = S(4);
            if (_wide == false)
            {
                var one = new Rectangle(b.X + pad, b.Y, Math.Max(1, b.Width - 2 * pad), b.Height);
                TextRenderer.DrawText(g, item.Text, font, one, fore, OneLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            else
            {
                var meta = item.SubItems.Count > 1 ? item.SubItems[1].Text : "";
                var c0 = _list.Columns[0].Width;
                var first = new Rectangle(b.X + pad, b.Y, Math.Max(1, c0 - 2 * pad), b.Height);
                var second = new Rectangle(b.X + c0 + pad, b.Y, Math.Max(1, b.Width - c0 - 2 * pad), b.Height);
                TextRenderer.DrawText(g, item.Text, font, first, fore, OneLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, meta, _list.Font, second, grey, OneLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            if ((e.State & ListViewItemStates.Focused) != 0 && focused) ControlPaint.DrawFocusRectangle(g, b, fore, back);
        }

        /// <summary>Right-click on a row: Go to, Open file (the whole topic or snippet, nothing selected), Copy file path.</summary>
        private ContextMenuStrip BuildRowMenu()
        {
            var menu = new ContextMenuStrip();
            var goTo = menu.Items.Add("Go To", null, (s, e) => Safe.Run("Go To", () => _session.GoToCurrent()));
            var markFixed = menu.Items.Add("Mark as Fixed", null, (s, e) => Safe.Run("Mark as Fixed", _session.MarkFixed));
            markFixed.AccessibleName = "Mark as Fixed";
            var open = menu.Items.Add("Open File", null, (s, e) => Safe.Run("Open File", () => _session.OpenFileOfCurrent()));
            menu.Items.Add("Copy File Path", null, (s, e) => Safe.Run("Copy File Path", () =>
            {
                var path = _session.FilePathOf(Current());
                if (path == null) return;
                try { Clipboard.SetText(path); _status.Text = "Copied " + path; }
                catch (Exception ex) { Diagnostics.Log("copy path", ex); _status.Text = "Could not copy the path: " + ex.Message; }
            }));
            var exSep = new ToolStripSeparator();
            menu.Items.Add(exSep);
            var exFile = menu.Items.Add("Exclude File from Lint Project", null, (s, e) => Safe.Run("Exclude file", () => Exclude(false)));
            var exFolder = menu.Items.Add("Exclude Folder from Lint Project", null, (s, e) => Safe.Run("Exclude folder", () => Exclude(true)));
            menu.Items.Add(new ToolStripSeparator());
            var addRule = menu.Items.Add("Add to Style Guide", null, (s, e) => Safe.Run("Add to Style Guide", () =>
            {
                var f = Current();
                if (f != null) AddRuleFlow.Add(FindForm(), RuleDraft.FromIssue(f));
            }));
            addRule.AccessibleName = "Add to Style Guide";
            var report = menu.Items.Add(ReportFalsePositiveLabel, null, (s, e) => Safe.Run("Report False Positive", ReportFalsePositive));
            var exempt = menu.Items.Add(ExemptLabel, null, (s, e) => Safe.Run("Exempt", ExemptSelectedHere));
            exempt.ToolTipText = exempt.AccessibleDescription = ExemptTip;
            var reopen = menu.Items.Add("Reopen Issue", null, (s, e) => Safe.Run("Reopen Issue", ReopenCurrent));
            reopen.AccessibleName = "Reopen Issue";
            var unexempt = menu.Items.Add("Remove Exemption", null, (s, e) => Safe.Run("Remove Exemption", ReopenCurrent));
            unexempt.AccessibleName = "Remove Exemption";
            menu.Opening += (s, e) =>
            {
                var p = _e2eMenuPoint ?? _list.PointToClient(Cursor.Position);
                var hit = _list.GetItemAt(p.X, p.Y);
                if (hit != null && !hit.Selected) hit.Selected = true;
                var f = Current();
                _session.Current = f;   // the menu's commands act on the session's current row; the selection handler runs later
                if (f == null) { e.Cancel = true; return; }
                goTo.Enabled = !f.IsFixed;
                markFixed.Enabled = !f.IsFixed;
                open.Enabled = _session.FilePathOf(f) != null;
                report.Enabled = !string.IsNullOrEmpty(f.Excerpt);
                addRule.Enabled = !string.IsNullOrEmpty(f.Excerpt);
                exempt.Visible = !f.IsExempt && _session.CanExempt(f);
                reopen.Visible = _session.CanReopen(f);
                unexempt.Visible = _session.CanRemoveExemption(f);
                var folder = _files != null && f.DocumentPath != null ? LintExclusions.EntryFor(f.DocumentPath, true) : null;
                exSep.Visible = exFile.Visible = _files != null && f.DocumentPath != null;
                exFolder.Visible = folder != null;
                if (folder != null) exFolder.Text = "Exclude Folder " + folder.TrimEnd('\\') + " from Lint Project";
            };
            return menu;
        }

        /// <summary>Lint Project leaves the selected issue's file (or its folder) out from now on, for everyone on the project.</summary>
        private void Exclude(bool folder)
        {
            var path = Current() == null ? null : Current().DocumentPath;
            var entry = path == null ? null : LintExclusions.EntryFor(path, folder);
            if (entry == null) return;
            try { LintExclusions.Add(path, entry); }
            catch (Exception ex) { Diagnostics.Log("exclude from lint project", ex); Notify.Failed(FindForm(), "exclude " + entry, ex, "Lint Project"); return; }
            var entries = LintExclusions.Load(path);
            _files = _files.Where(f => !LintExclusions.IsExcluded(f, entries)).ToList();
            _session.RemoveFiles(f => LintExclusions.IsExcluded(f, entries));
            _status.Text = "Excluded " + entry + " from Lint Project.";
            UpdateExcluded();
        }

        /// <summary>The project's excluded files and folders, to lint again.</summary>
        private void ShowExcluded()
        {
            var anyPath = _files.Count > 0 ? _files[0] : _doc.SourcePath;
            using (var f = new ExcludedFilesForm(anyPath)) f.ShowDialog(FindForm());
            UpdateExcluded();
        }

        private void UpdateExcluded()
        {
            var n = _files == null ? 0 : LintExclusions.Load(_files.Count > 0 ? _files[0] : _doc.SourcePath).Count;
            _excluded.Visible = n > 0;
            _excluded.Text = "Excluded Files (" + n + ")";
        }

        /// <summary>The issues the writer ignored, to restore. The count and the status line follow the restore.</summary>
        private void ShowIgnored()
        {
            using (var f = new IgnoredIssuesForm(_session)) f.ShowDialog(FindForm());
            UpdateIgnored();
        }

        private void OnIgnoredChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)OnIgnoredChanged); return; }
            UpdateIgnored();
        }

        private void UpdateIgnored()
        {
            var n = _session.Ignored.Count;
            _ignoredBtn.Visible = n > 0;
            _ignoredBtn.Text = "Ignored Issues (" + n + ")";
        }

        /// <summary>The project's exempted text, to review or remove.</summary>
        private void ShowExemptions()
        {
            using (var f = new ExemptionsForm(_doc.SourcePath, RuleTitle)) f.ShowDialog(FindForm());
            UpdateExemptions();
            _session.SyncExemptions();
        }

        private void UpdateExemptions()
        {
            if (_exemptions == null) return;
            var n = _session.ExemptionEntries;
            _exemptions.Visible = n > 0;
            _exemptions.Text = "Exemptions (" + n + ")";
        }

        /// <summary>Exempts the selected issue, then refreshes the Exemptions button.</summary>
        private void ExemptSelectedHere()
        {
            _session.ExemptSelected();
            UpdateExemptions();
        }

        /// <summary>Reopen Issue on a row marked as fixed, Remove Exemption on an exempt row.</summary>
        private void ReopenCurrent()
        {
            var f = Current();
            if (f != null && f.IsExempt) { _session.RemoveExemptionCurrent(); UpdateExemptions(); }
            else _session.ReopenCurrent();
        }

        /// <summary>The other tab's panel (This Topic when this is Project, and the other way round), so a row has one state in both.</summary>
        internal void SetPeer(FindingsPanel other) { _session.Peer = other == null ? null : other._session; }

        /// <summary>The rule's display title for the Exemptions list; null when the rule isn't known.</summary>
        private string RuleTitle(string ruleId)
        {
            var rule = _runner.RuleFor(ruleId);
            return rule != null && !string.IsNullOrEmpty(rule.Display) ? rule.Display : null;
        }

        /// <summary>The status line's exempt piece: "  2 issues are exempt.", or nothing when there are none.</summary>
        private string ExemptNote()
        {
            var tail = _session.ExemptTail;
            return string.IsNullOrEmpty(tail) ? "" : "  " + tail;
        }

        // ---- end-to-end runner (E2EHook) ---------------------------------------------------------------

        /// <summary>The status line and the rows as the writer sees them.</summary>
        internal object E2EState()
        {
            var rows = new List<object>();
            foreach (ListViewItem i in _list.Items)
            {
                var f = i.Tag as StyleFinding;
                var head = i.Tag as FileHeading;
                rows.Add(new { text = i.Text, source = i.SubItems.Count > 1 ? i.SubItems[1].Text : "", file = f == null ? null : f.DocumentPath, rule = f == null ? null : f.Rule, excerpt = f == null ? null : f.Excerpt, layer = f == null ? null : f.Layer, heading = head != null, collapsed = head != null && head.Collapsed });
            }
            // Tab bar captions without the & mnemonics
            var tabCaptions = new List<string>();
            if (_tabs.Visible)
            {
                tabCaptions.Add(_tabTopic.Text.Replace("&", ""));
                tabCaptions.Add(_tabProject.Text.Replace("&", ""));
            }
            var tab = Slot == PaneSlot.Topic ? "topic" : "project";
            // id: every lint makes a new panel, so the same id means the same results, not a new lint.
            return new { id = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), title = Title, topic = TopicPath, status = _status.Text, guideLine = OwnVisible(_guideLine) ? _guideLine.Text : null, reviewing = _reviewing, rulesOnly = _rulesOnly, rows, card = E2ECard(), tab, tabs = tabCaptions, walk = E2EWalk(), filter = new { level = _levelBox.Text, source = _sourceBox.Text } };
        }

        /// <summary>
        /// The walk as the test reads it: the rule's key (never its title or text), the place, whether the walk went past its
        /// last place, and whether the list has the focus. Null when no rule is walked.
        /// </summary>
        private object E2EWalk()
        {
            if (!_session.IsWalking) return null;
            return new { rule = _session.FocusRule, position = _session.WalkPosition, total = _session.WalkTotal, finished = _session.WalkFinished, listFocused = ListHasFocus };
        }

        /// <summary>The issues list has the keyboard focus (or one of its children does).</summary>
        private bool ListHasFocus { get { return _list.Focused || _list.ContainsFocus; } }

        /// <summary>
        /// The card as laid out: the why text's full height comes from the box itself, so whyClipped is true when the box is
        /// shorter than its text (the bug in #247).
        /// </summary>
        private object E2ECard()
        {
            var f = Current();
            var rule = f == null ? null : _runner.RuleFor(f.RuleId);
            var r = CurrentRule();
            var content = _cardWhy.ContentHeight();
            return new
            {
                row = _list.SelectedIndices.Count == 1 ? _list.SelectedIndices[0] : -1,
                head = _cardHead.Text,
                why = _cardWhy.Text,
                ruleLine = r != null ? r.Reason : rule != null ? rule.Display : null,
                whyContentHeight = content,
                whyHeight = _cardWhy.ClientSize.Height,
                whyClipped = content > _cardWhy.ClientSize.Height,
                whyScrollBar = _cardWhy.ScrollBars.ToString(),
                cardScrolls = _card.VerticalScroll.Visible,
                cardHeight = _card.ClientSize.Height,
                paneWidth = Width,
                paneHeight = Height,
                drawerOpen = _drawerOpen,
                drawerTitle = _drawerTitle.Text,
                compact = _wide == false,
                rowsVisible = VisibleRows(),
            };
        }

        /// <summary>How many list rows lie inside the list's client area.</summary>
        private int VisibleRows()
        {
            var n = 0;
            var area = _list.ClientRectangle;
            foreach (ListViewItem i in _list.Items) if (area.Contains(i.Bounds)) n++;
            return n;
        }

        /// <summary>For tests and the real-Flare check: sets the drawer's height as if the writer dragged the divider.</summary>
        internal void E2ESetDrawerHeight(int px) { _drawerWriterLogical = PaneRows.Logical(px, Dpi); SizeCard(); }

        /// <summary>For the demo runner: the screen rectangle of the first issue row whose text contains <paramref name="text"/>, scrolled into view. Changes nothing else.</summary>
        internal Rectangle E2ERowRect(string text)
        {
            ListViewItem hit = null;
            var texts = new List<string>();
            foreach (ListViewItem i in _list.Items)
            {
                if (i.Tag is FileHeading) continue;
                texts.Add(i.Text);
                if (hit == null && i.Text.IndexOf(text ?? "", StringComparison.OrdinalIgnoreCase) >= 0) hit = i;
            }
            if (hit == null) throw new InvalidOperationException("No row " + text + E2EHook.Valid(texts));
            hit.EnsureVisible();
            return _list.RectangleToScreen(hit.Bounds);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref Rect lParam);

        private const int LVM_GETGROUPRECT = 0x1000 + 98, LVGGR_HEADER = 1;

        /// <summary>
        /// For the demo runner: the screen rectangle of the first section heading whose text contains <paramref name="text"/>,
        /// scrolled into view. By file, a heading is a row of the list; otherwise it is a list view group's header, measured
        /// with LVM_GETGROUPRECT. Changes nothing else.
        /// </summary>
        internal Rectangle E2EGroupRect(string text)
        {
            var texts = new List<string>();
            foreach (ListViewItem i in _list.Items)
            {
                if (!(i.Tag is FileHeading)) continue;
                texts.Add(i.Text);
                if (i.Text.IndexOf(text ?? "", StringComparison.OrdinalIgnoreCase) >= 0) { i.EnsureVisible(); return _list.RectangleToScreen(i.Bounds); }
            }
            if (_list.ShowGroups)
            {
                foreach (ListViewGroup g in _list.Groups)
                {
                    if (g.Items.Count == 0) continue;   // an empty group draws no header
                    texts.Add(g.Header);
                    if (g.Header.IndexOf(text ?? "", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    g.Items[0].EnsureVisible();
                    var id = typeof(ListViewGroup).GetProperty("ID", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    var r = new Rect { Top = LVGGR_HEADER };
                    if (id == null || SendMessage(_list.Handle, LVM_GETGROUPRECT, (IntPtr)(int)id.GetValue(g, null), ref r) == IntPtr.Zero)
                        throw new InvalidOperationException("The list didn't report where the heading " + g.Header + " is" +
                                                            (Application.RenderWithVisualStyles ? "" : " (without visual styles the list draws no headings)"));
                    return _list.RectangleToScreen(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
                }
            }
            throw new InvalidOperationException("No heading " + text + E2EHook.Valid(texts));
        }

        /// <summary>For the demo runner: the count line's and the card heading's screen rectangles. Changes nothing.</summary>
        internal Rectangle E2ESummaryRect() { return _status.RectangleToScreen(_status.ClientRectangle); }
        internal Rectangle E2ECardHeadRect() { return _cardHead.RectangleToScreen(_cardHead.ClientRectangle); }

        /// <summary>The pane's open drop-down menu (Ignore's reasons, or the row menu), or null.</summary>
        private ContextMenuStrip OpenMenu()
        {
            return _rejectMenu.Visible ? _rejectMenu : _list.ContextMenuStrip != null && _list.ContextMenuStrip.Visible ? _list.ContextMenuStrip : null;
        }

        private static string MenuLabel(ToolStripItem m) { return m.Text.Replace("&", "").TrimEnd('…'); }

        private static IEnumerable<ToolStripItem> MenuItems(ToolStrip menu)
        {
            return menu.Items.Cast<ToolStripItem>().Where(m => !(m is ToolStripSeparator) && m.Available);
        }

        /// <summary>
        /// For the demo runner: the screen rectangle of the first available item of the pane's open drop-down menu whose
        /// text, without "&amp;" or "…", starts with <paramref name="prefix"/>. Changes nothing.
        /// </summary>
        internal Rectangle E2EMenuItemRect(string prefix)
        {
            var menu = OpenMenu();
            if (menu == null) throw new InvalidOperationException("No open menu");
            var hit = MenuItems(menu).FirstOrDefault(m => MenuLabel(m).StartsWith(prefix ?? "", StringComparison.Ordinal));
            if (hit == null) throw new InvalidOperationException("No menu item " + prefix + E2EHook.Valid(MenuItems(menu).Select(MenuLabel)));
            return menu.RectangleToScreen(hit.Bounds);
        }

        /// <summary>For tests and the real-Flare check: the drawer's toggle button.</summary>
        internal void E2EToggleDrawer() { ToggleDrawer(); }

        private Point? _e2eMenuPoint;   // where the row menu's Opening looks for the row, set by E2ERowMenu (null = the mouse)

        /// <summary>
        /// Right-clicks row <paramref name="index"/> (the real menu, so its Opening handler runs) and clicks the first item
        /// whose text starts with <paramref name="prefix"/>; returns the items the menu showed.
        /// </summary>
        internal List<string> E2ERowMenu(int index, string prefix)
        {
            var item = _list.Items[index];
            _list.SelectedItems.Clear();
            item.Selected = true;
            var at = new Point(item.Bounds.Left + 8, item.Bounds.Top + item.Bounds.Height / 2);
            // Opening hit-tests this point, not the mouse: in an unattended VM the mouse can't be moved, so it stayed over
            // the row picked last and re-selected it.
            _e2eMenuPoint = at;
            var menu = _list.ContextMenuStrip;
            try { menu.Show(_list, at); }
            finally { _e2eMenuPoint = null; }
            var shown = new List<string>();
            ToolStripItem hit = null;
            foreach (ToolStripItem m in menu.Items)
            {
                if (m is ToolStripSeparator || !m.Available) continue;
                shown.Add(m.Text);
                if (hit == null && prefix != null && m.Text.StartsWith(prefix, StringComparison.Ordinal)) hit = m;
            }
            menu.Close();
            if (hit != null) hit.PerformClick();
            return shown;
        }

        /// <summary>
        /// Selects the first file heading, or else the first issue row, whose text contains <paramref name="text"/>; returns the
        /// row's text. A heading is also clicked (collapses or expands the file). An issue row is only selected.
        /// </summary>
        internal string E2EClickHeading(string text)
        {
            ListViewItem hit = null;
            var texts = new List<string>();
            foreach (ListViewItem i in _list.Items)
            {
                if (!(i.Tag is FileHeading)) continue;
                texts.Add(i.Text);
                if (hit == null && i.Text.IndexOf(text ?? "", StringComparison.Ordinal) >= 0) hit = i;
            }
            if (hit == null)
            {
                foreach (ListViewItem i in _list.Items)
                {
                    if (i.Tag is FileHeading) continue;
                    texts.Add(i.Text);
                    if (hit == null && i.Text.IndexOf(text ?? "", StringComparison.Ordinal) >= 0) hit = i;
                }
            }
            if (hit == null) throw new InvalidOperationException("No row " + text + E2EHook.Valid(texts));
            if (!(hit.Tag is FileHeading))
            {
                var rowText = hit.Text;
                _list.SelectedItems.Clear();
                hit.Selected = true; hit.Focused = true;
                _list.Focus();
                return rowText;
            }
            var key = ((FileHeading)hit.Tag).Key;
            var shownText = hit.Text;
            _list.SelectedItems.Clear();
            hit.Selected = true; hit.Focused = true;
            _list.Focus();
            ToggleFile(key, null);
            return shownText;
        }

        /// <summary>
        /// Brings the pane's window forward and puts the keyboard focus in the issues list, selecting the first row when
        /// none is. False when the focus didn't arrive (a modal dialog is open, say).
        /// </summary>
        /// <summary>Puts the focus on the checked tab (This Topic or Project), as clicking it with the mouse does.</summary>
        internal bool E2EFocusTab()
        {
            var form = FindForm();
            if (form != null && form.CanFocus) form.Activate();
            var tab = Slot == PaneSlot.Topic ? _tabTopic : _tabProject;
            tab.Focus();
            return tab.Focused;
        }

        internal bool E2EFocusList()
        {
            var form = FindForm();
            if (form != null && form.CanFocus) form.Activate();
            if (_list.SelectedItems.Count == 0 && _list.Items.Count > 0) { var first = FirstSelectable(); first.Selected = true; first.Focused = true; }
            _list.Focus();
            return ListHasFocus;
        }

        /// <summary>
        /// Clicks the first available, enabled item of the pane's open drop-down menu (Ignore's reasons, or the row menu)
        /// whose text, without "&amp;" or "…", starts with <paramref name="prefix"/>.
        /// </summary>
        internal void E2EMenuPick(string prefix)
        {
            var menu = OpenMenu();
            if (menu == null) throw new InvalidOperationException("No open menu");
            var hit = MenuItems(menu).FirstOrDefault(m => m.Enabled && MenuLabel(m).StartsWith(prefix ?? "", StringComparison.Ordinal));
            if (hit == null) throw new InvalidOperationException("No menu item " + prefix + E2EHook.Valid(MenuItems(menu).Select(MenuLabel)));
            menu.Close();
            hit.PerformClick();
        }

        public const string ReportFalsePositiveLabel = "Report False Positive…";
        private const string ExemptLabel = "Exempt This Text…";
        private const string ExemptTip = "Hides this issue for everyone on this project.";
        private const string IgnoreTip = "Hides this issue for you only.";

        /// <summary>
        /// Report False Positive (issue #124): the rule, the flagged words and the writer's reason go to the House Style
        /// team, and the sentence around them only if the writer ticks it. The issue stays in the list.
        /// </summary>
        private void ReportFalsePositive()
        {
            var f = Current();
            if (f == null) return;
            var rule = _runner.RuleFor(f.RuleId);
            var name = rule != null && !string.IsNullOrEmpty(rule.Display) ? rule.Display : f.Rule;
            var flagged = new FlareAI.Core.Feedback.FlaggedIn { Words = f.Excerpt };
            try { flagged = FlareAI.Core.Feedback.ReportBuilder.Flagged(f, _runner.VariableValue); }
            catch (Exception ex) { Diagnostics.Log("false positive sentence", ex); }
            using (var form = new FalsePositiveForm(f.RuleId, name, flagged.Words, flagged.Sentence, FeedbackService.Context()))
                if (form.ShowDialog(this) == DialogResult.OK) _status.Text = FalsePositiveForm.Sent;
        }

        /// <summary>
        /// By file keys. On a heading: Left collapses, Right expands, Enter toggles (never changes an issue). On an issue row:
        /// Left collapses its file, and Rebuild selects the heading. True when the key was used.
        /// </summary>
        /// <summary>A click on a file heading collapses or expands that file.</summary>
        private void OnListMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || e.Clicks != 1) return;
            var item = _list.GetItemAt(e.X, e.Y);
            var heading = item == null ? null : item.Tag as FileHeading;
            if (heading == null) return;
            item.Selected = true; item.Focused = true;
            var key = heading.Key;
            // The ListView raises its own selection events during MouseDown, so the rebuild waits until it is done.
            if (IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed) Safe.Run("File heading", () => ToggleFile(key, null)); }));
            else ToggleFile(key, null);
        }

        private bool FileKey(KeyEventArgs e)
        {
            var plain = !e.Shift && !e.Control && !e.Alt;
            var h = CurrentHeading();
            if (h != null)
            {
                if (e.KeyCode == Keys.Enter) { if (plain) ToggleFile(h.Key, null); return true; }
                if (e.KeyCode == Keys.Delete) return true;
                if (plain && e.KeyCode == Keys.Left) { ToggleFile(h.Key, true); return true; }
                if (plain && e.KeyCode == Keys.Right) { ToggleFile(h.Key, false); return true; }
                return false;
            }
            var f = Current();
            if (f != null && plain && e.KeyCode == Keys.Left) { ToggleFile(ReviewSession.FileKey(f), true); return true; }
            return false;
        }

        private void OnListKey(object sender, KeyEventArgs e)
        {
            if (RuleRows)
            {
                if (e.KeyCode == Keys.Enter && CurrentRule() != null) { ReviewRule(); e.Handled = true; e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Delete && CurrentRule() != null) { _session.SkipRule(CurrentRule()); e.Handled = true; }
                return;
            }
            if ((e.KeyCode == Keys.Escape || e.KeyCode == Keys.Back) && _session.FocusRule != null) { _session.EndRuleReview(); e.Handled = true; e.SuppressKeyPress = true; return; }
            if (ByFileRows && FileKey(e)) { e.Handled = true; e.SuppressKeyPress = true; return; }
            if (WalkKey(e)) { e.Handled = true; e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.Enter && e.Shift) { _session.OpenFileOfCurrent(); FocusWalkList(); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter && e.Control) { _session.GoToCurrent(); FocusWalkList(); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter) { Accept(); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete) { _rejectMenu.Show(_reject, new Point(0, _reject.Height)); e.Handled = true; }
        }

        // ---- check -------------------------------------------------------------------------------

        private void Start()
        {
            if (_worker != null && _worker.IsBusy) return;
            // The guided first check shows every issue, whatever filter the writer saved: the saved one comes back when it ends.
            if (_files == null && GuidedTour.Current != null && GuidedTour.Current.Step == TourStep.LintTopic && !_session.Filter.IsAll)
            {
                _guidedSaved = _session.Filter;
                _session.Filter = ReviewFilter.All;   // in memory only: ReviewViewPrefs is not saved
            }
            _session.Clear(); UpdateIgnored(); _list.Items.Clear(); _list.Groups.Clear(); _lintNote = null;
            _aiOff = FlareAI.Core.Settings.PluginSettings.Load().AiOff; _aiSwitchedOff = false; _aiHidden = false; _aiOffNote.Visible = false;
            _reviewing = true; _progress.Visible = true; _progress.Style = ProgressBarStyle.Marquee; _status.Text = "Linting…";
            _result.Visible = false; _stop.Visible = false; _stop.Enabled = true; _stopped = false; _unitCount = 0; _doneUnits = 0; _savedUnits = 0; _earlierUnits = 0;
            ShowCard();
            UpdateChecklist();

            _worker = new BackgroundWorker { WorkerReportsProgress = true, WorkerSupportsCancellation = true };
            if (_files != null) { StartProject(); return; }
            var cachedAny = false;
            var fresh = FreshReview; FreshReview = false;
            var rulesOnly = _rulesOnly;
            var empty = false;   // nothing in the topic: the pane says there are no issues, with no note about AI
            _worker.DoWork += (s, e) =>
            {
                _requestNote = _session.CheckRequests();   // outcomes of the writer's requests to the owners
                GuideUpdates.Refresh(Team.Current);
                var blocks = _wholeTopic ? _runner.PickAllBlocks(_doc) : _runner.PickCheckBlocks(_doc);
                empty = blocks.Count == 0;
                List<StyleFinding> lint;
                try { lint = _runner.Lint(blocks); }
                catch (Exception ex) { Diagnostics.Log("docstyle", ex); lint = new List<StyleFinding>(); _lintNote = "The rules couldn't be loaded, so only the AI review is shown. For details, see Diagnostics in Settings."; }
                try { lint.AddRange(_runner.StructureFindings(blocks)); }
                catch (Exception ex) { Diagnostics.Log("structure", ex); }
                try { lint.AddRange(_runner.LintSnippets(blocks, _doc.SourcePath)); }
                catch (Exception ex) { Diagnostics.Log("snippets", ex); }
                _session.PrimeSnippetUses(lint);
                // The AI review is split into small units (one block each, by default) reviewed several at a time, so the
                // first cards arrive in seconds and each model call has one focused job. Prompts read the DOM: build them here.
                var units = rulesOnly ? new List<ReviewUnit>() : _runner.PrepareReview(blocks, lint);
                _lint = lint;
                _worker.ReportProgress(0, new object[] { lint, null, 0, units.Count });  // from here the author may edit while we wait
                var done = 0;
                if (_aiOff) { if (_cache != null && units.Exists(u => _cache.Get(u) != null)) _aiHidden = true; }   // saved AI issues aren't shown with AI off
                else _runner.ReviewUnits(_cache, units, fresh, _aiOnStart, () => _worker.CancellationPending || _aiOff, (unit, raw, outcome) =>
                {
                    if (outcome == ReviewOutcome.Earlier)
                    {
                        if (_aiOff) { _aiHidden = true; return; }
                        System.Threading.Interlocked.Increment(ref _earlierUnits);
                        _worker.ReportProgress(0, new object[] { raw, unit, done, units.Count });
                        return;
                    }
                    if (outcome == ReviewOutcome.Saved) { cachedAny = true; System.Threading.Interlocked.Increment(ref _savedUnits); }
                    var n = System.Threading.Interlocked.Increment(ref done);
                    _worker.ReportProgress(0, new object[] { raw, unit, n, units.Count });
                });
                if (units.Count > 0 && !_aiOff)
                    Diagnostics.Log("Review: " + _savedUnits + " of " + units.Count + " units from saved reviews, " + (_aiOnStart ? done - _savedUnits : 0) + " sent");
                if (_worker.CancellationPending) e.Cancel = true;
            };
            _worker.ProgressChanged += (s, e) =>
            {
                if (IsDisposed) return;
                var p = (object[])e.UserState;
                var found = (List<StyleFinding>)p[0];
                var unit = p[1] as ReviewUnit;
                int doneUnits = (int)p[2], total = (int)p[3];
                _session.Add(unit == null ? found : _runner.AnchorReview(found, unit, _lint)); // DOM work on the UI thread
                _unitCount = total; _doneUnits = doneUnits;
                if (_aiOnStart && !_aiOff && doneUnits < total && !_stopped)
                {
                    // Rule issues are already in the list, and they cost nothing; only this phase spends.
                    _status.Text = Summary() + "  Reviewing wording with AI, " + doneUnits + " of " + Plural.Of(total, "section") + ". You can work on these issues now.";
                    _stop.Visible = true;
                }
                else _status.Text = Summary();
                _cost.Text = AiCost.Session();
            };
            _worker.RunWorkerCompleted += (s, e) =>
            {
                if (IsDisposed) return;
                RestoreGuidedFilter();
                _reviewing = false; _progress.Visible = false; _stop.Visible = false;
                _cost.Text = AiCost.Session();
                if (e.Cancelled)
                {
                    _status.Text = Summary() + "  " + ReviewCache.StoppedNote(_doneUnits, _unitCount, _earlierUnits);
                    UpdateButtons();
                    UpdateChecklist();
                    return;
                }
                if (e.Error != null)
                {
                    Diagnostics.Log("Lint topic", e.Error); ErrorReporter.Background(this, "House Style couldn't lint the topic.", e.Error);
                    _status.Text = Summary() + "  " + (e.Error.Message == FlareAI.Core.Llm.LlmClientFactory.AiOffMessage
                        ? "AI review is off. To turn it on, select " + FlareAI.Core.Settings.AiSwitch.OffLabel + " on the House Style tab."   // the writer chose No AI: not a failure
                        : "AI review failed. " + FailureText(e.Error));
                }
                else if (_aiSwitchedOff)
                    _status.Text = Summary() + "  You switched AI off after " + _doneUnits + " of " + Plural.Of(_unitCount, "section") + ". The issues so far are kept.";
                else if (_rulesOnly)
                    _status.Text = Open().Count == 0 ? Summary() : Summary() + "  " + LintChecksChoice.StatusEnding;
                else if (_aiOff)
                    _status.Text = Open().Count == 0 ? Summary() : Summary() + "  These issues come from the rules only. No AI was used.";
                else if (!_aiOnStart && !cachedAny && !empty)
                    _status.Text = Summary() + "  These issues come from the rules only. Lint Again" + (_unitCount > 0 ? " reviews " + Plural.Of(_unitCount, "section") + " with AI." : " adds the AI wording review.");
                else _status.Text = Summary();
                if (e.Error == null) _status.Text += ReviewCache.SavedNote(_savedUnits, _unitCount);
                _status.Text += ExemptNote();
                if (_lintNote != null) _status.Text += "  " + _lintNote;
                _aiOffNote.Visible = _aiOff && _aiHidden && !_rulesOnly;
                var guide = _runner.GuideNotice;
                if (guide != null) _status.Text += "  " + guide;
                ShowGuideLine();
                ShowRequestNote();
                if (_list.SelectedItems.Count == 0) _session.Next();
                UpdateExemptions();
                UpdateIgnored();
                UpdateButtons();
                UpdateChecklist();
                GettingStarted.Did(TourEvent.TopicLinted);
            };
            _worker.RunWorkerAsync();
        }

        /// <summary>Outcomes of the writer's requests (approved, declined), once each: in the status line and as a notice.</summary>
        private void ShowRequestNote()
        {
            var note = _requestNote;
            _requestNote = null;
            if (string.IsNullOrEmpty(note)) return;
            _status.Text += "  " + note;
            try { Toast.Show(FindForm(), note); } catch (Exception ex) { Diagnostics.Log("request notice", ex); }
        }

        private void StopReview()
        {
            if (_worker == null || !_worker.IsBusy) return;
            _stopped = true;
            _stop.Enabled = false;
            _status.Text = "Stopping after the sections already being reviewed…";
            _worker.CancelAsync();
        }

        private void StartProject()
        {
            _status.Text = "Linting " + Plural.Of(_files.Count, "file") + "…";
            _worker.DoWork += (s, e) => { _requestNote = _session.CheckRequests(); GuideUpdates.Refresh(Team.Current); e.Result = _runner.LintFiles(_files, (done, total) => _worker.ReportProgress(done * 100 / Math.Max(1, total), done + " of " + total)); };
            _worker.ProgressChanged += (s, e) => { if (!IsDisposed) _status.Text = "Linting " + e.UserState + " files…"; };
            _worker.RunWorkerCompleted += (s, e) =>
            {
                if (IsDisposed || e.Cancelled) return;
                _reviewing = false; _progress.Visible = false;
                if (e.Error != null) { Diagnostics.Log("Lint project", e.Error); ErrorReporter.Background(this, "House Style couldn't lint the project.", e.Error); _status.Text = "Lint Project failed. " + e.Error.Message; }
                else
                {
                    var found = (List<StyleFinding>)e.Result;
                    FirstProjectLint();
                    _session.Add(found);
                    var lint = Summary() + "  Linted " + Plural.Of(_files.Count, "file") + ". No AI was used." + ExemptNote() + (_focusLine != null ? "  " + _focusLine : "");
                    _status.Text = _session.RememberedRule != null ? _session.Status + "  " + lint : lint;   // the rule walked last is named, not started
                    var guide = _runner.GuideNotice;
                    if (guide != null) _status.Text += "  " + guide;
                    ShowGuideLine();
                    ShowRequestNote();
                    if (RuleRows && _list.Items.Count > 0)
                    {
                        // The rule walked last is the row selected (not walked); else the most frequent rule.
                        var row = _list.Items[0];
                        if (_session.RememberedRule != null)
                        {
                            foreach (ListViewItem item in _list.Items) if (((BacklogRule)item.Tag).Key == _session.RememberedRule.Key) row = item;
                        }
                        row.Selected = true; row.Focused = true;
                    }
                    GettingStarted.Mark(ChecklistItem.LintProject);
                    UpdateExcluded();
                    UpdateExemptions();
                    UpdateIgnored();
                }
                UpdateButtons();
                UpdateChecklist();
            };
            _worker.RunWorkerAsync();
        }

        /// <summary>The writer's first Lint Project starts with the top rules (Show All Rules lists the rest); later ones list every rule.</summary>
        private void FirstProjectLint()
        {
            try
            {
                var o = GettingStarted.Load();
                if (o.ProjectLinted) return;
                o.ProjectLinted = true;
                o.Save();
                _focusTop = true;
            }
            catch (Exception ex) { Diagnostics.Log("first project lint", ex); }
        }

        /// <summary>Redraws the list in the session's order (it changed), keeping the selection.</summary>
        private void Rebuild()
        {
            RefreshFilterBar();
            if (_files != null)
            {
                var reviewing = _session.FocusRule != null;
                _backToRules.Visible = reviewing && !ShowsWalk;   // during a walk the strip's All Rules is the one
                _showSkipped.Visible = _session.SkippedRuleCount > 0 && !reviewing;
                _showSkipped.Text = "Show Skipped Rules (" + _session.SkippedRuleCount + ")";
                _list.Columns[0].Text = RuleRows ? "Rule" : "Issue";
                _list.Columns[1].Text = RuleRows ? "How many" : "Source";
                _showAllRules.Visible = RuleRows && _focusTop;
                if (RuleRows) { RebuildRules(); return; }
            }
            _actions.Visible = true; _ruleActions.Visible = false;
            var keep = Current();
            var keepHeading = CurrentHeading();
            var focus = _session.FocusRule;
            var byFileRows = ByFileRows;
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear(); _list.Groups.Clear();
                if (byFileRows) BuildFileRows(keep, keepHeading, focus);
                else foreach (var f in new List<StyleFinding>(_session.Findings))   // a snapshot: the session's list is never read while it changes
                {
                    if (focus != null && RuleBacklog.KeyOf(f) != focus) continue;
                    if (!_session.Filter.IsAll && !_session.Filter.Shows(f)) continue;
                    var item = new ListViewItem(new[] { A11y.SeverityGlyph(f.Severity) + " " + ProposalText(f), LayerLabel(f) }) { Tag = f, Group = GroupFor(f) };
                    item.ToolTipText = A11y.SeverityLabel(f.Severity) + ". " + A11y.SeverityHelp(f.Severity) + "\n" + LayerLabel(f) + " · " + ReadableRule(f) + "\n" + f.Suggestion;
                    Restyle(item);
                    _list.Items.Add(item);
                    if (f == keep) item.Selected = true;
                }
            }
            finally { _list.EndUpdate(); }   // never leave the list frozen (it would look empty)
            _session.Current = Current();
            ShowCard();   // the selection handler is deferred (QueueSelectionChanged): show the kept row's card now
            UpdateChecklist();
            var changed = Changed;
            if (changed != null) try { changed(this); } catch (Exception ex) { Diagnostics.Log("markers", ex); }
        }

        // ---- project check: by rule ----------------------------------------------------------------

        /// <summary>The list shows one row per rule (a project check, By rule, not reviewing one rule).</summary>
        private bool RuleRows { get { return _files != null && _byRule.Checked && _session.FocusRule == null; } }

        /// <summary>The list shows file headings and each file's issues (a project check, By file, not reviewing one rule).</summary>
        private bool ByFileRows { get { return _files != null && _byFile.Checked && _session.FocusRule == null; } }

        /// <summary>A file heading row in the By file view. The row is ordinary list text; the file's issue rows are left out while it is collapsed.</summary>
        private sealed class FileHeading { public string Key; public int Count; public bool Collapsed; }

        /// <summary>The selected file heading, or null.</summary>
        private FileHeading CurrentHeading()
        {
            return _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as FileHeading : null;
        }

        /// <summary>The first issue row, else the first row, else null.</summary>
        private ListViewItem FirstSelectable()
        {
            foreach (ListViewItem i in _list.Items) if (i.Tag is StyleFinding) return i;
            return _list.Items.Count > 0 ? _list.Items[0] : null;
        }

        private void ToggleFile(string key, bool? collapse)
        {
            _session.SetCollapsed(key, collapse ?? !_session.IsCollapsed(key));
        }

        /// <summary>The heading's text: state, file and how many issues the file has (the same collapsed or expanded).</summary>
        private string HeadingText(string key, int count, bool collapsed)
        {
            var name = key.Length == 0 ? System.IO.Path.GetFileName(_doc.SourcePath ?? "") : RelativeToContent(key);
            return (collapsed ? "▸" : "▾") + " " + name + " · " + Plural.Of(count, "issue");
        }

        /// <summary>By file: a heading row before each file's issues; a collapsed file keeps its heading and loses its issue rows.</summary>
        private void BuildFileRows(StyleFinding keep, FileHeading keepHeading, string focus)
        {
            var keys = new List<string>();
            var byKey = new Dictionary<string, List<StyleFinding>>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in new List<StyleFinding>(_session.Findings))   // a snapshot: the session's list is never read while it changes
            {
                if (focus != null && RuleBacklog.KeyOf(f) != focus) continue;
                if (!_session.Filter.IsAll && !_session.Filter.Shows(f)) continue;
                var key = ReviewSession.FileKey(f);
                List<StyleFinding> rows;
                if (!byKey.TryGetValue(key, out rows)) { byKey[key] = rows = new List<StyleFinding>(); keys.Add(key); }
                rows.Add(f);
            }
            ListViewItem pick = null, headingPick = null, keepHeadingRow = null;
            var keepKey = keep == null ? null : ReviewSession.FileKey(keep);
            foreach (var key in keys)
            {
                var rows = byKey[key];
                var collapsed = _session.IsCollapsed(key);
                var heading = new FileHeading { Key = key, Count = rows.Count, Collapsed = collapsed };
                var headText = HeadingText(key, rows.Count, collapsed);
                var head = new ListViewItem(new[] { headText, "" }) { Tag = heading, ToolTipText = headText };
                _list.Items.Add(head);
                if (keepKey != null && string.Equals(key, keepKey, StringComparison.OrdinalIgnoreCase)) headingPick = head;
                if (keepHeading != null && string.Equals(key, keepHeading.Key, StringComparison.OrdinalIgnoreCase)) keepHeadingRow = head;
                if (collapsed) continue;
                foreach (var f in rows)
                {
                    var item = new ListViewItem(new[] { A11y.SeverityGlyph(f.Severity) + " " + ProposalText(f), LayerLabel(f) }) { Tag = f };
                    item.ToolTipText = A11y.SeverityLabel(f.Severity) + ". " + A11y.SeverityHelp(f.Severity) + "\n" + LayerLabel(f) + " · " + ReadableRule(f) + "\n" + f.Suggestion;
                    Restyle(item);
                    _list.Items.Add(item);
                    if (f == keep) pick = item;
                }
            }
            if (pick == null && keep != null && headingPick != null && _session.IsCollapsed(keepKey)) pick = headingPick;
            if (pick == null) pick = keepHeadingRow;
            if (pick == null) pick = FirstSelectable();
            if (pick != null) { pick.Selected = true; pick.Focused = true; }
        }

        /// <summary>The selected rule row, or null.</summary>
        private BacklogRule CurrentRule()
        {
            return _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as BacklogRule : null;
        }

        /// <summary>One row per rule, most frequent first, keeping the selected rule (or the one just reviewed) selected.</summary>
        private void RebuildRules()
        {
            var cur = CurrentRule();
            var keep = cur != null ? cur.Key : _lastRule;
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear(); _list.Groups.Clear();
                ListViewItem selected = null;
                var backlog = _session.Backlog();
                var focus = RuleFocus.Of(backlog);
                if (_focusTop && !focus.Focused) _focusTop = false;   // few rules: nothing to focus on
                _focusLine = _focusTop ? focus.Line : null;
                _showAllRules.Visible = _focusTop;
                foreach (var r in _focusTop ? focus.Shown : backlog)
                {
                    var counts = r.Counts() + (r.Snippets.Count > 0 ? " · in " + Plural.Of(r.Snippets.Count, "snippet") : "");
                    var item = new ListViewItem(new[] { A11y.SeverityGlyph(r.Severity) + " " + Shorten(r.Reason, 160), counts }) { Tag = r };
                    item.ToolTipText = A11y.SeverityLabel(r.Severity) + ". " + A11y.SeverityHelp(r.Severity) + "\n" + r.Title + "\n" + r.Reason + "\n" + counts;
                    item.ForeColor = r.Severity == "error" ? Color.Firebrick : SystemColors.WindowText;
                    _list.Items.Add(item);
                    if (r.Key == keep) selected = item;
                }
                if (selected == null && _list.Items.Count > 0 && keep != null) selected = _list.Items[0];   // the rule is done: on to the next biggest
                if (selected != null) { selected.Selected = true; selected.Focused = true; selected.EnsureVisible(); }
            }
            finally { _list.EndUpdate(); }
            _lastRule = null;
            _list.AccessibleDescription = "Rules, most frequent first, with how many issues and files each has. Enter reviews the selected rule one issue at a time. Delete skips it.";
            _session.Current = null;
            ShowCard();
            var changed = Changed;
            if (changed != null) try { changed(this); } catch (Exception ex) { Diagnostics.Log("markers", ex); }
        }

        /// <summary>Puts back the filter the guided first check set aside (when that check ends).</summary>
        private void RestoreGuidedFilter()
        {
            var saved = _guidedSaved;
            if (saved == null) return;
            _guidedSaved = null;
            _session.Filter = saved;
        }

        /// <summary>A combo changed: the session shows the new choice, and the choice is remembered.</summary>
        private void ApplyFilterChoice()
        {
            if (_syncingFilter) return;
            _guidedSaved = null;   // the writer picked a filter: it stays, and nothing is put back over it
            var level = (ReviewLevel)Math.Max(0, _levelBox.SelectedIndex);
            if (_files == null) _savedSource = (ReviewSource)Math.Max(0, _sourceBox.SelectedIndex);
            _session.Filter = new ReviewFilter(level, _files != null ? ReviewSource.RulesAndAi : _savedSource);
            if (_files == null) ReviewViewPrefs.Save(level, _savedSource);   // a project report's Level is not remembered
            Diagnostics.Log("filter: " + _levelBox.Text + ", " + _sourceBox.Text);
        }

        private void ClearFilters()
        {
            ShowEveryIssue(true);
            _levelBox.Focus();
        }

        /// <summary>
        /// Clears the Level and Source filters without moving focus (a toast's Show Issues, so its count matches the rows).
        /// Only Clear Filters changes the remembered choice: a toast leaves the writer's saved Level alone.
        /// </summary>
        public void ShowEveryIssue(bool remember = false)
        {
            if (_session.WalkActive) return;   // Review One by One locks the filters: a notice does not change them under the walk
            _guidedSaved = null;
            _syncingFilter = true;
            try
            {
                _levelBox.SelectedIndex = 0;
                _sourceBox.SelectedIndex = 0;
            }
            finally { _syncingFilter = false; }
            if (remember && _files == null) _savedSource = ReviewSource.RulesAndAi;
            _session.Filter = ReviewFilter.All;
            if (remember && _files == null) ReviewViewPrefs.Save(ReviewLevel.All, _savedSource);
        }

        /// <summary>The combos and Clear Filters show the session's filter; the combos are locked during a walk (and Source in a project).</summary>
        private void RefreshFilterBar()
        {
            _syncingFilter = true;
            try
            {
                var filter = _session.Filter;
                if ((int)filter.Level != _levelBox.SelectedIndex) _levelBox.SelectedIndex = (int)filter.Level;
                if ((int)filter.Source != _sourceBox.SelectedIndex) _sourceBox.SelectedIndex = (int)filter.Source;
                _clearFilters.Visible = !filter.IsAll;
            }
            finally { _syncingFilter = false; }
            var walking = _session.WalkActive;
            _levelBox.Enabled = !walking;
            _sourceBox.Enabled = !walking && _files == null;
            var tip = walking ? "Finish Review One by One to change the filters." : "";
            _filterTip.SetToolTip(_levelBox, tip);
            _filterTip.SetToolTip(_sourceBox, tip);
        }

        private void SwitchView(bool byFile)
        {
            try
            {
                var settings = FlareAI.Core.Settings.PluginSettings.Load();
                if (settings.ProjectViewByFile != byFile) { settings.ProjectViewByFile = byFile; settings.Save(); }
            }
            catch (Exception ex) { Diagnostics.Log("save view", ex); }
            // A walk is kept across the switch: the strip hides (or shows again at the same place) and All Rules ends it.
            // The selected row follows the writer across the switch: its rule in By rule, an issue of the rule in By file.
            var onIssue = Current();
            var onRule = CurrentRule();
            if (!byFile && onIssue != null) { _lastRule = RuleBacklog.KeyOf(onIssue); _viewIssue = onIssue; }   // remembered: By rule has no issue rows
            if (_session.FocusRule != null && !_session.IsWalking) _session.EndRuleReview();
            else Rebuild();
            if (byFile && onRule != null) SelectIssueOfRule(onRule.Key);
            // Focus stays on the View choice that was changed, so the arrow keys can switch back.
        }

        private StyleFinding _viewIssue;   // the issue that was selected in By file, put back when the view returns to it

        /// <summary>Selects the issue that was selected before By rule, if it is still of this rule and listed; else the rule's first issue.</summary>
        private void SelectIssueOfRule(string key)
        {
            var wanted = _viewIssue;
            _viewIssue = null;
            if (wanted != null && RuleBacklog.KeyOf(wanted) == key)
                foreach (ListViewItem item in _list.Items)
                    if (ReferenceEquals(item.Tag, wanted)) { item.Selected = true; item.Focused = true; item.EnsureVisible(); return; }
            foreach (ListViewItem item in _list.Items)
            {
                var f = item.Tag as StyleFinding;
                if (f == null || RuleBacklog.KeyOf(f) != key) continue;
                item.Selected = true; item.Focused = true; item.EnsureVisible();
                return;
            }
        }

        private void ReviewRule()
        {
            var r = CurrentRule();
            if (r == null) return;
            _lastRule = r.Key;
            _session.ReviewRule(r);
            _list.Focus();
        }

        /// <summary>Next Rule on the strip: walks the next rule not yet walked, as Review one by one does (or says every rule is done).</summary>
        private void NextRuleInWalk()
        {
            _session.NextRule();
            _lastRule = _session.FocusRule;
            _list.Focus();
        }

        /// <summary>
        /// The keys of a walk, place by place: Enter changes the place and moves on, I ignores it (with the reason last given),
        /// N goes to the next place. On the finished strip Enter is Next Rule, or All Rules when none is left. The list takes
        /// the focus back after each, so the next key never goes to the editor. False for any other key (and outside a walk).
        /// </summary>
        private bool WalkKey(KeyEventArgs e)
        {
            if (!ShowsWalk || e.Control || e.Alt) return false;
            if (_session.WalkFinished)
            {
                if (e.KeyCode != Keys.Enter || e.Shift) return false;
                if (_session.HasNextRule) NextRuleInWalk(); else _session.EndRuleReview();
                _list.Focus();
                return true;
            }
            if (e.KeyCode == Keys.Enter && !e.Shift) Accept();
            else if (e.KeyCode == Keys.N) _session.Next();
            else if (e.KeyCode == Keys.I)
            {
                // The first ignore asks why, in the reasons menu (it takes the focus, and RejectWith gives it back); then the last reason is used.
                if (_lastReason == null) { _rejectMenu.Show(_reject, new Point(0, _reject.Height)); return true; }
                _session.Reject(_lastReason);
            }
            else return false;
            FocusWalkList();
            return true;
        }

        /// <summary>Ignore with a reason: the reason is kept for I in a walk, and the walk goes on from the list.</summary>
        private void RejectWith(string reason)
        {
            _lastReason = reason;
            _session.Reject(reason);
            FocusWalkList();
        }

        /// <summary>In a walk the list takes the focus back after an action: an open or a move to another place may have put it in the editor.</summary>
        private void FocusWalkList() { if (ShowsWalk) _list.Focus(); }

        /// <summary>True while the strip shows the walk: a walk in By Rule (or a topic), not after the view moved to By File.</summary>
        private bool ShowsWalk { get { return _session.IsWalking && (_files == null || _byRule.Checked); } }

        /// <summary>The walked rule's title, reason and severity, from its suggestions (fixed ones too), or null.</summary>
        private BacklogRule WalkedRule()
        {
            var key = _session.FocusRule;
            if (key == null) return null;
            var mine = _session.Findings.Where(f => RuleBacklog.KeyOf(f) == key).ToList();
            return mine.Count == 0 ? null : RuleBacklog.Group(mine, _runner.RuleFor, _doc.SourcePath, _runner.SourceName)[0];
        }

        /// <summary>Shows the walk in the strip above the list, with the counter, the change and the finished state; hides it otherwise.</summary>
        private void UpdateWalkStrip()
        {
            if (_walkStrip == null) return;
            var rule = ShowsWalk ? WalkedRule() : null;
            _walkStrip.Visible = rule != null;
            // During a walk the strip's All Rules is the one.
            if (_files != null) _backToRules.Visible = _session.FocusRule != null && rule == null;
            if (rule == null) return;
            if (_session.WalkFinished)
            {
                var more = _session.HasNextRule;
                _walkStrip.ShowFinished(_session.WalkFinishedText + (more ? "" : "  You've been through every rule."), more);
                return;
            }
            var current = Current();
            var example = current == null || string.IsNullOrEmpty(current.Excerpt) ? "" : current.Excerpt + "\n" + (current.Replacement ?? "");
            _walkStrip.ShowWalk(rule.Title, rule.Severity, rule.Reason, example, _session.WalkPosition, _session.WalkTotal, _session.WalkChangeAllCount, null);
        }

        /// <summary>The card for a rule row: why the rule exists, where it fires, real examples, and what Fix all would do.</summary>
        private void ShowRuleCard(BacklogRule r)
        {
            _cardHead.Text = A11y.SeverityLabel(r.Severity) + "  ·  " + r.Title + "\n" + r.Counts();
            var shown = 0;
            foreach (var f in r.Findings)
            {
                if (shown == 3) break;
                if (shown++ > 0) _cardDiff.AppendText("\n");
                DiffView.Segments(_cardDiff, new List<DiffSegment> { new DiffSegment { Kind = DiffKind.Same, Text = BatchPlan.ProjectPath(f.DocumentPath ?? "") + ":  …" + Tail(f.Before, 30) } }, true);
                if (f.Replacement != null) DiffView.Segments(_cardDiff, ChangeText.Diff(f.Excerpt, f.Replacement), false);
                else DiffView.Segments(_cardDiff, new List<DiffSegment> { new DiffSegment { Kind = DiffKind.Same, Text = f.Excerpt } }, false);
            }
            Line(_cardWhy, r.Reason, FontStyle.Regular);
            var auto = r.Automatic.Count;
            Line(_cardWhy, auto == r.Occurrences ? "Every issue can be changed automatically. Change All shows the files first."
                         : auto > 0 ? auto + " of " + r.Occurrences + " can be changed automatically. Review the rest one by one."
                         : "None can be changed automatically. Review One by One takes you to each issue.", FontStyle.Italic);
            if (r.Snippets.Count > 0)
            {
                var uses = new List<string>();
                foreach (var p in r.Snippets) { int n; uses.Add(System.IO.Path.GetFileName(p) + (_session.KnownSnippetUses(p, out n) ? " (used in " + UsesLabel(n) + ")" : "")); }
                Line(_cardWhy, "Also in snippets " + string.Join(", ", uses.ToArray()) + ". A change in a snippet changes every topic that uses it.", FontStyle.Bold);
            }
            const int ShowFiles = 6;
            var files = new List<string>();
            for (var i = 0; i < r.Files.Count && i < ShowFiles; i++) files.Add(BatchPlan.ProjectPath(r.Files[i]));
            Line(_cardWhy, "Files: " + string.Join(", ", files.ToArray()) + (r.Files.Count > ShowFiles ? " and " + (r.Files.Count - ShowFiles) + " more." : "."), FontStyle.Regular);
            _cardDiff.Select(0, 0); _cardWhy.Select(0, 0);
            _list.AccessibleDescription = (r.Title + ". " + r.Counts() + ". " + r.Reason).Replace("\n", " ");
        }

        private static string Tail(string s, int n) { s = s ?? ""; return s.Length <= n ? s : s.Substring(s.Length - n); }

        /// <summary>
        /// Runs a batch from the pane: a few files at once; more file by file between messages, with progress and
        /// Stop after this file. The list and actions wait until it finishes.
        /// </summary>
        private void RunBatchInPane(BatchRun run)
        {
            if (run.FileCount <= 3) { run.RunToEnd(); return; }
            _batch = run;
            _progress.Style = ProgressBarStyle.Continuous; _progress.Minimum = 0; _progress.Maximum = run.FileCount; _progress.Value = 0; _progress.Visible = true;
            _batchStop.Visible = true; _batchStop.Enabled = true;
            _list.Enabled = false;
            UpdateButtons();
            _status.Text = "Changing " + Plural.Of(run.FileCount, "file") + "…";
            run.Finished += r => EndBatch(run);
            var timer = new Timer { Interval = 1 };   // WM_TIMER is low priority: clicks and painting get in between files
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                var more = false;
                try
                {
                    if (IsDisposed) run.Cancel();
                    more = run.Step();
                    if (more && !IsDisposed)
                    {
                        _progress.Value = Math.Min(run.FileCount, run.FilesDone);
                        if (!run.IsCancelled) _status.Text = "Changing files. " + run.FilesDone + " of " + run.FileCount + " done. Next is " + BatchPlan.ProjectPath(run.NextFile ?? "") + ".";
                    }
                }
                catch (Exception ex)
                {
                    Diagnostics.Log("Change files", ex);
                    run.Cancel();
                    try { more = run.Step(); } catch (Exception ex2) { Diagnostics.Log("Change files: finish", ex2); more = false; }
                    EndBatch(run);
                }
                if (more) timer.Start(); else timer.Dispose();
            };
            timer.Start();
        }

        /// <summary>The batch is over (finished, stopped or failed): the list and actions are back.</summary>
        private void EndBatch(BatchRun run)
        {
            if (_batch != run) return;
            _batch = null;
            if (IsDisposed) return;
            _progress.Visible = false; _progress.Style = ProgressBarStyle.Marquee;
            _batchStop.Visible = false;
            _list.Enabled = true;
            UpdateButtons();
            _list.Focus();
        }

        /// <summary>Raised whenever the list changes (new findings, apply, reject, check again): the editor markers follow it.</summary>
        public static event Action<FindingsPanel> Changed;

        /// <summary>The topic this panel shows.</summary>
        public IDocumentAdapter Doc { get { return _doc; } }

        /// <summary>Open proposals in the topic itself (not in snippets), for the editor markers.</summary>
        public List<StyleFinding> OpenTopicFindings() { return _session.OpenTopicFindings(); }

        /// <summary>
        /// Live check: replaces the topic's style-rule and structure findings with fresh ones (the author typed); AI findings
        /// stay, and any whose text changed show as stale. Skipped while a review is running.
        /// </summary>
        public void RefreshLint(List<StyleFinding> lint)
        {
            if (_reviewing) return;
            _session.RefreshLint(lint);   // not in a project report
        }

        /// <summary>A moment after typing stops: undone changes come back, issues the writer fixed by hand show as fixed, then Live check's lint (or null).</summary>
        /// <summary>
        /// The writer turned AI off. A review that is running makes no more AI calls from the next section on and keeps the
        /// issues it already has. Does nothing when no review is running, or the review doesn't use AI.
        /// </summary>
        internal void AiSwitched(bool off)
        {
            if (!off || !_reviewing || !_aiOnStart || _rulesOnly || _aiOff) return;
            _aiOff = true;
            _aiSwitchedOff = true;
        }

        public void AfterEdit(List<StyleFinding> lint) { if (_reviewing) return; _session.AfterEdit(lint); }
        /// <summary>A file in this report was saved: issues the writer fixed in it show as fixed.</summary>
        public void RecheckSaved(string path, System.Xml.XmlDocument dom) { if (_reviewing) return; _session.RecheckSaved(path, dom); }
        /// <summary>True when the report has issues in this file.</summary>
        public bool Covers(string path) { return _session.Covers(path); }
        /// <summary>Starts or stops telling House Style's own writes from the writer's (while the pane is shown).</summary>
        internal void WatchWrites(bool on) { _session.WatchWrites(on); }

        private ListViewGroup GroupFor(StyleFinding f)
        {
            string key, label;
            if (_files != null) { key = f.DocumentPath ?? ""; label = RelativeToContent(key); }
            else { key = f.Section ?? ""; label = key.Length == 0 ? "(top of topic)" : key; }
            if (f.DocumentPath != null && _files == null)
            {
                int uses;
                label += _session.KnownSnippetUses(f.DocumentPath, out uses) && uses > 1 ? " · used in " + uses + " files" : "";
            }
            return _list.Groups[key] ?? _list.Groups.Add(key, label);
        }

        private static string ProposalText(StyleFinding f)
        {
            var mark = f.IsExempt ? "⊘ Exempt  " : f.IsFixed ? "✓ " : f.IsStale ? "⚠ " : "";
            return mark + ProposalBody(f);
        }

        private static string ProposalBody(StyleFinding f)
        {
            switch (f.Kind)
            {
                case "variable": return "Use variable " + f.Variable + " for \"" + f.Excerpt + "\"";
                case "restructure": return "Rewrite \"" + Shorten(f.Excerpt, 48) + "\"";
                case "manual": return f.Title ?? FlareAI.Core.Style.RuleWording.FromName(f.Rule) + " in \"" + Shorten(f.Excerpt, 36) + "\"";
                default: return ChangeText.Row(f.Excerpt, f.Replacement);
            }
        }

        /// <summary>An AI issue (no guide rule behind it, or one the model judged); those stay out of the export (#238).</summary>
        private static bool IsAi(StyleFinding f) { return f.RuleLayer != null || string.IsNullOrEmpty(f.Layer) || f.Layer == "ai"; }

        private static string Shorten(string s, int n) { return ReviewSession.Shorten(s, n); }

        private string RelativeToContent(string path)
        {
            var dir = System.IO.Path.GetDirectoryName(path);
            while (dir != null && !System.IO.Path.GetFileName(dir).Equals("Content", StringComparison.OrdinalIgnoreCase)) dir = System.IO.Path.GetDirectoryName(dir);
            return dir == null ? System.IO.Path.GetFileName(path) : path.Substring(dir.Length + 1);
        }

        /// <summary>The rule by what it says (tooltips), not by its internal name.</summary>
        private string ReadableRule(StyleFinding f)
        {
            var rule = f.RuleId == null ? null : _runner.RuleFor(f.RuleId);
            return rule != null ? ReviewSession.Shorten(rule.Display, 80) : FlareAI.Core.Style.RuleWording.FromName(f.Rule);
        }

        private string LayerLabel(StyleFinding f)
        {
            return (f.RequestSent ? "Request sent · " : "") + RuleSource(f);
        }

        private string RuleSource(StyleFinding f)
        {
            if (f.RuleLayer != null) return "AI · " + _runner.SourceName(f) + ": " + f.RuleSection;
            if (string.IsNullOrEmpty(f.Layer) || f.Layer == "ai") return "AI";
            if (!string.IsNullOrEmpty(f.RuleSection)) return _runner.SourceName(f) + " · " + f.RuleSection;
            return _runner.SourceName(f) + (string.IsNullOrEmpty(f.Rule) ? "" : " · " + f.Rule.Substring(f.Rule.IndexOf('.') + 1));
        }

        private List<StyleFinding> Open() { return _session.Open(); }

        private string Summary() { return _session.Summary(); }

        /// <summary>The non-AI findings as export rows, in input order (#238). The ✓ and ⚠ marks stay in the pane only.</summary>
        internal List<FlareAI.Core.Output.IssueExport.Row> RowsFrom(IEnumerable<StyleFinding> findings)
        {
            var rows = new List<FlareAI.Core.Output.IssueExport.Row>();
            foreach (var f in findings)
            {
                if (IsAi(f)) continue;
                rows.Add(new FlareAI.Core.Output.IssueExport.Row
                {
                    Topic = f.DocumentPath == null ? "" : RelativeToContent(f.DocumentPath),
                    Level = A11y.SeverityWord(f.Severity),
                    Issue = ProposalBody(f),
                    Rule = ReadableRule(f),
                    Source = LayerLabel(f),
                    Text = f.Excerpt,
                    SuggestedText = f.Replacement,
                    Status = FlareAI.Core.Output.IssueExport.StatusOf(f.IsFixed, f.IsStale, _session.IsSkipped(f), f.IsExempt),
                    Path = f.DocumentPath
                });
            }
            return rows;
        }

        /// <summary>Export Issues…: every non-AI issue in this report to a CSV file (#238). A test's saveAs path skips the dialog.</summary>
        private void ExportIssues()
        {
            var rows = RowsFrom(new List<StyleFinding>(_session.Findings));   // a snapshot before any dialog
            if (rows.Count == 0) { _status.Text = FlareAI.Core.Output.IssueExport.NothingToExport; return; }
            var path = E2EHook.TakeSavePath() ?? AskExportPath();
            if (path == null) return;
            Exception error;
            if (!ExportTo(path, rows, out error)) Notify.Failed(FindForm(), "export the issues to " + System.IO.Path.GetFileName(path), error, "Export Issues");
        }

        private string AskExportPath()
        {
            using (var d = new SaveFileDialog { Title = "Export Issues", Filter = "CSV files (*.csv)|*.csv", DefaultExt = "csv", AddExtension = true,
                                                OverwritePrompt = true, RestoreDirectory = true,
                                                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                                                FileName = FlareAI.Core.Output.IssueExport.SuggestedName(_projectName, DateTime.Today) })
                return d.ShowDialog(FindForm()) == DialogResult.OK ? d.FileName : null;
        }

        internal bool ExportTo(string path, IList<FlareAI.Core.Output.IssueExport.Row> rows, out Exception error)
        {
            error = null;
            var temp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                System.IO.File.WriteAllText(temp, FlareAI.Core.Output.IssueExport.ToCsv(rows), new System.Text.UTF8Encoding(true));
                if (System.IO.File.Exists(path)) System.IO.File.Replace(temp, path, null); else System.IO.File.Move(temp, path);
                _status.Text = FlareAI.Core.Output.IssueExport.Saved(rows.Count, path);
                return true;
            }
            catch (Exception ex)
            {
                error = ex;
                try { if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp); } catch (Exception) { }
                Diagnostics.Log("Export issues", ex);
                _status.Text = "House Style couldn't export the issues to " + System.IO.Path.GetFileName(path) + ".";
                return false;
            }
        }

        // ---- the card ----------------------------------------------------------------------------

        private StyleFinding Current()
        {
            return _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as StyleFinding : null;
        }

        private void ShowCard()
        {
            UpdateWalkStrip();   // the strip's counter and finished state follow the selection
            var f = Current();
            _cardDiff.Clear(); _cardWhy.Clear(); _cardWhy.Tag = null;
            var ruleRow = CurrentRule();
            var rows = RuleRows;
            _actions.Visible = !rows;
            _ruleActions.Visible = rows && ruleRow != null;
            if (ruleRow != null) { ShowRuleCard(ruleRow); UpdateButtons(); return; }
            if (f == null)
            {
                _cardHead.Text = _session.Findings.Count == 0 ? ""
                               : rows ? (_list.Items.Count == 0 ? "" : "Select a rule to see why it matters and where it appears.")
                               : "Select an issue to see what changes and why.";
                if (!rows && ByFileRows) _list.AccessibleDescription = IssuesHelp + " " + HeadingHelp;
                UpdateButtons();
                return;
            }
            var where = f.DocumentPath == null ? ""
                : f.DocumentPath.EndsWith(".flsnp", StringComparison.OrdinalIgnoreCase)
                    ? "In snippet " + System.IO.Path.GetFileName(f.DocumentPath) + ", used in " + UsesLabel(_session.SnippetUses(f.DocumentPath)) + ". A change here changes all of them."
                    : "In " + System.IO.Path.GetFileName(f.DocumentPath);
            _cardHead.Text = A11y.SeverityLabel(f.Severity) + "  ·  " + LayerLabel(f) + "  ·  " + KindLabel(f) + (f.IsExempt ? "  ·  exempt" : f.IsFixed ? (f.FixedByEdit || f.MarkedFixed ? "  ·  fixed" : "  ·  changed") : f.IsStale ? "  ·  text changed" : "")
                             + (where.Length > 0 ? "\n" + where : "");

            _list.AccessibleDescription = (_cardHead.Text + ". " + f.Suggestion).Replace("\n", " ") + (ByFileRows ? " " + HeadingHelp : "");   // what a screen reader says for the selected row

            // What: the words around it, and the change marked.
            if (!string.IsNullOrEmpty(f.Before)) DiffView.Segments(_cardDiff, new List<DiffSegment> { new DiffSegment { Kind = DiffKind.Same, Text = "…" + f.Before } }, true);
            if (f.Replacement != null) DiffView.Segments(_cardDiff, ChangeText.Diff(f.Excerpt, f.Replacement), false);
            else if (f.ImageSrc != null)
            {
                // An image: its file name, then its title or caption, in place of the text next to it.
                _cardDiff.SelectionStart = _cardDiff.TextLength;
                _cardDiff.SelectionBackColor = Color.FromArgb(255, 242, 204);
                _cardDiff.SelectionFont = new Font(_cardDiff.Font, FontStyle.Bold);
                _cardDiff.AppendText(FlareAI.Core.Style.StructureCheck.FileName(f.ImageSrc) ?? "Image");
                if (!string.IsNullOrEmpty(f.ImageDetail))
                {
                    _cardDiff.SelectionBackColor = _cardDiff.BackColor;
                    _cardDiff.SelectionFont = _cardDiff.Font;
                    _cardDiff.AppendText("\n" + f.ImageDetail);
                }
            }
            else
            {
                _cardDiff.SelectionStart = _cardDiff.TextLength;
                _cardDiff.SelectionBackColor = Color.FromArgb(255, 242, 204);
                _cardDiff.SelectionFont = new Font(_cardDiff.Font, FontStyle.Bold);
                _cardDiff.AppendText(f.Excerpt);
            }

            // Why: the reason, the rule as written in the guide, and its example.
            Line(_cardWhy, f.Suggestion, FontStyle.Regular);
            var rule = _runner.RuleFor(f.RuleId);
            // The rule by what it says and where it lives; the id is only a reference for owners (Validate, Tune).
            if (rule != null) Line(_cardWhy, _runner.SourceName(rule.Layer, rule.Id) + " · " + rule.Section + ": " + rule.Display, FontStyle.Italic);
            var ex = _runner.ExampleFor(f.RuleId);
            if (ex != null)
            {
                if (!string.IsNullOrEmpty(ex.Bad)) Line(_cardWhy, "✗ " + ex.Bad, FontStyle.Regular);
                if (!string.IsNullOrEmpty(ex.Good)) Line(_cardWhy, "✓ " + ex.Good, FontStyle.Regular);
            }
            if (rule == null && f.Source == "ai") Line(_cardWhy, "General editing judgment (not tied to a guide rule).", FontStyle.Italic);
            _cardDiff.Select(0, 0); _cardWhy.Select(0, 0);
            UpdateButtons();
        }

        private static string UsesLabel(int n) { return n + (n == 1 ? " topic" : " topics"); }

        /// <summary>The most text the why box shows: past it, the text ends with "and more" (a team-guide row can be huge).</summary>
        private const int WhyMaxChars = 4000;
        private const string MoreTag = "and more";

        private static void Line(RichTextBox box, string text, FontStyle style)
        {
            if (string.IsNullOrEmpty(text) || box.Tag as string == MoreTag) return;
            var room = WhyMaxChars - box.TextLength - (box.TextLength > 0 ? 1 : 0);   // the line break counts too
            if (text.Length > room)
            {
                var cut = Math.Max(0, room);
                var space = cut > 0 ? text.LastIndexOf(' ', cut - 1) : -1;
                var kept = (space > 0 ? text.Substring(0, space) : text.Substring(0, cut)).TrimEnd();
                text = kept.Length > 0 ? kept + " and more" : "and more";
                box.Tag = MoreTag;
            }
            box.SelectionStart = box.TextLength;
            box.SelectionFont = new Font(box.Font, style);
            box.SelectionColor = SystemColors.ControlText;
            box.AppendText((box.TextLength > 0 ? "\n" : "") + text);
        }


        private static string KindLabel(StyleFinding f)
        {
            switch (f.Kind)
            {
                case "mechanical": return "Auto-fix";
                case "wording": return "Needs you";
                case "variable": return "Needs you";
                case "manual": return "Needs you";
                default: return "Needs you";
            }
        }

        // ---- decisions ---------------------------------------------------------------------------

        private void Accept()
        {
            var f = Current();
            var outcome = _session.Accept();
            if ((outcome == AcceptOutcome.Rewrite || outcome == AcceptOutcome.AltText) && _rulesOnly)
            {
                _status.Text = LintChecksChoice.ChangeNeedsAi;   // nothing goes to the model
                return;
            }
            switch (outcome)
            {
                case AcceptOutcome.Rewrite: RewriteParagraph(f); break;
                case AcceptOutcome.AltText: SuggestAltText(f); break;
            }
        }

        /// <summary>The AI looks at the image and drafts alt text; the author edits it; it is applied as a tracked change.</summary>
        private void SuggestAltText(StyleFinding f)
        {
            var block = _runner.LocateBlock(_doc, f) ?? f.Block;
            XmlElement img;
            if (!FlareAI.Core.Style.FindingLocator.TryLocateImage(_doc.Document, f, out img)) img = AltText.MissingIn(block);
            if (img == null || img.GetAttribute("alt").Trim().Length > 0) { _status.Text = "That image already has alt text, or it's gone. Lint the paragraph again."; return; }
            var inside = false;
            for (XmlNode n = img; n != null && !inside; n = n.ParentNode) inside = n == block;
            if (!inside) block = img.ParentNode; // the finding sits on the text next to an image-only paragraph
            LlmImageFile image;
            try { image = AltText.Load(_doc.SourcePath, img.GetAttribute("src")); }
            catch (Exception ex) { _status.Text = ex.Message + " Write the alt text in the image's properties."; return; }
            var src = img.GetAttribute("src");
            var context = AltText.Context(block);
            var runner = _newRunner() ?? _runner;
            Busy(true, "Looking at " + System.IO.Path.GetFileName(image.Path) + "…");
            var worker = new BackgroundWorker();
            worker.DoWork += (s, e) => e.Result = runner.SuggestAlt(image, context);
            worker.RunWorkerCompleted += (s, e) =>
            {
                if (IsDisposed) return;
                Busy(false, null);
                if (e.Error != null) { Diagnostics.Log("Alt text", e.Error); ErrorReporter.Background(this, "House Style couldn't suggest alt text.", e.Error); _status.Text = "Alt text failed. " + e.Error.Message; return; }
                var suggestion = (string)e.Result;
                var alt = TextPrompt.Ask(this, "Alt text", suggestion == null
                    ? "The AI thinks " + System.IO.Path.GetFileName(image.Path) + " is decorative. If it isn't, type alt text for screen readers."
                    : "Alt text for " + System.IO.Path.GetFileName(image.Path) + ". Edit it before you add it.", suggestion ?? "", false);
                if (string.IsNullOrEmpty(alt)) return;
                try
                {
                    AltText.Apply(_doc, block, src, alt.Trim(), img);
                    _session.AltTextApplied(f, suggestion, alt.Trim());
                }
                catch (Exception ex) { Diagnostics.Log("Alt text apply", ex); _status.Text = "Couldn't add the alt text. " + ex.Message; }
            };
            worker.RunWorkerAsync();
        }

        /// <summary>Keeps the per-file outcome in the pane when it has more to say than the status line.</summary>
        private void ShowResult(BatchResult result)
        {
            var many = result.Changed.Count + result.Skipped.Count + result.Failed.Count > 1;
            if (!many && result.Skipped.Count == 0 && result.Failed.Count == 0) return;
            var text = result.Report().Replace("\r\n", "\n").Replace("\n", "\r\n");
            _result.Text = text;
            _result.Height = _resultHeight = Math.Min(140, 18 * (text.Split('\n').Length + 1));
            _result.Visible = true;
            FitListExtras();
        }

        private void Refine()
        {
            if (_rulesOnly) return;
            var f = Current();
            if (f == null || f.IsFixed || f.IsStale) return;
            var instruction = TextPrompt.Ask(this, "Rewrite", "What should the AI change in this suggestion? For example, keep the term SSO, or make it shorter.", "", true);
            if (string.IsNullOrEmpty(instruction)) return;
            var block = f.DocumentPath == null ? _runner.LocateBlock(_doc, f) : null;
            var context = block != null && !FlareAI.Core.Editing.BlockSelector.InLooseText(block) ? FlareAI.Core.Style.TextLines.InnerTextOf(block) : (f.Before ?? "") + f.Excerpt;
            var runner = _newRunner() ?? _runner;
            Busy(true, "Rewriting…");
            var worker = new BackgroundWorker();
            worker.DoWork += (s, e) => e.Result = runner.Refine(f, context, instruction);
            worker.RunWorkerCompleted += (s, e) =>
            {
                if (IsDisposed) return;
                Busy(false, null);
                if (e.Error != null) { Diagnostics.Log("Refine", e.Error); ErrorReporter.Background(this, "House Style couldn't rewrite the text.", e.Error); _status.Text = "Rewrite failed. " + e.Error.Message; return; }
                _session.Refined(f, (StyleFinding)e.Result, instruction);
                AiRewriteDone();
            };
            worker.RunWorkerAsync();
        }

        /// <summary>Checklist and first-time note after an AI rewrite in the pane.</summary>
        private void AiRewriteDone()
        {
            GettingStarted.Mark(ChecklistItem.AiRewrite);
            var form = FindForm();
            if (form != null) GettingStarted.Note(form, FirstTimeNote.FirstAiRewrite);
            _cost.Text = AiCost.Session();
        }

        /// <summary>Lints the selected issue's paragraph again (rules and AI) and replaces its issues.</summary>
        private void Reanalyze()
        {
            if (_rulesOnly) return;
            var f = Current();
            var block = _session.ReanalyzeTarget(f);
            if (block == null) return;
            var blocks = new List<XmlNode> { block };
            Busy(true, "Linting the paragraph again…");
            var worker = new BackgroundWorker();
            worker.DoWork += (s, e) =>
            {
                var lint = _runner.Lint(blocks);
                var units = _runner.PrepareReview(blocks, lint, 1);
                var reused = false;
                // With AI off the call says so, as before: a saved review isn't shown.
                var raw = units.Count == 0 ? new List<StyleFinding>()
                        : _runner.ReviewWith(FlareAI.Core.Settings.PluginSettings.Load().AiOff ? null : _cache, units[0], false, out reused);
                e.Result = new object[] { lint, raw, units.Count == 0 ? null : units[0], reused };
            };
            worker.RunWorkerCompleted += (s, e) =>
            {
                if (IsDisposed) return;
                Busy(false, null);
                if (e.Error != null) { Diagnostics.Log("Re-analyze", e.Error); ErrorReporter.Background(this, "House Style couldn't lint the paragraph again.", e.Error); _status.Text = "Couldn't lint the paragraph again. " + e.Error.Message; return; }
                var parts = (object[])e.Result;
                var lint = (List<StyleFinding>)parts[0];
                var fresh = new List<StyleFinding>(lint);
                if (parts[2] != null) fresh.AddRange(_runner.AnchorReview((List<StyleFinding>)parts[1], (ReviewUnit)parts[2], lint));
                _session.Reanalyzed(f, block, fresh);
                if ((bool)parts[3]) _status.Text += ReviewCache.SavedNote(1, 1);
                _cost.Text = AiCost.Session();
            };
            worker.RunWorkerAsync();
        }

        private void RewriteParagraph(StyleFinding f)
        {
            List<StyleFinding> related;
            var block = _session.RewriteTarget(f, out related);
            if (block == null) return;
            var instruction = "Resolve these review issues and change nothing else:\n" + ActionRunner.Summarize(related);
            string applied;
            using (var form = new ResultForm("Rewrite Paragraph", _newRunner(), _doc, ActionKind.Ask, instruction, new List<XmlNode> { block }))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                applied = form.AppliedSummary;
            }
            _session.Rewritten(related, applied);
            AiRewriteDone();
        }

        // ---- navigation --------------------------------------------------------------------------

        /// <summary>The session moved the selection: select that row (null clears the card).</summary>
        private void Select(StyleFinding f)
        {
            if (RuleRows) return;   // rule rows: the rule stays selected (Rebuild picks the next rule when one is done)
            var items = new ListViewItem[_list.Items.Count];
            _list.Items.CopyTo(items, 0);
            foreach (var item in items)
            {
                if (item.ListView == null) continue;   // the list was rebuilt meanwhile
                var on = item.Tag == f;
                if (item.Selected != on) item.Selected = on;
                if (on) { item.Focused = true; item.EnsureVisible(); }
            }
            ShowCard();   // now; the deferred selection handler only tells the session (and moves the editor) if the row changed
        }

        // ---- selection ---------------------------------------------------------------------------

        private bool _selectionQueued;
        private object _lastSelected;   // the finding or rule the session was last told about

        /// <summary>
        /// The ListView raises SelectedIndexChanged from inside ListViewItem.Selected. Telling the session there can rebuild
        /// the list (an undone fix revived, the editor's document event after Go to) while the ListView is still selecting
        /// a row, which ends in a NullReferenceException in ListViewItem.set_Selected and a list frozen in BeginUpdate.
        /// So the reaction runs once, after the selection has settled.
        /// </summary>
        private void QueueSelectionChanged()
        {
            if (_selectionQueued || IsDisposed) return;
            if (!IsHandleCreated) { Safe.Run("Select issue", OnSelectionChanged); return; }
            _selectionQueued = true;
            BeginInvoke((Action)(() => { _selectionQueued = false; if (!IsDisposed) Safe.Run("Select issue", OnSelectionChanged); }));
        }

        private void OnSelectionChanged()
        {
            var f = Current();
            _session.Current = f;
            ShowCard();
            var selected = (object)f ?? CurrentRule();
            if (ReferenceEquals(selected, _lastSelected)) return;   // the same row again (a rebuild kept it): nothing new to say
            _lastSelected = selected;
            _session.OnSelected(f);
        }

        /// <summary>For live tests: the busy state of a single AI call, without making one.</summary>
        internal void E2ESetBusy(bool on) { Busy(on, "Busy…"); }

        private void Busy(bool on, string text)
        {
            _reviewing = on; _progress.Visible = on;
            if (on) { _progress.Style = ProgressBarStyle.Marquee; _status.Text = text; }
            _cost.Text = AiCost.Session();
            UpdateButtons();
        }

        private void OpenLink(string url)
        {
            // Rules written in a Flare style-guide topic link to that topic: open it in Flare, next to the work.
            if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var path = new Uri(url).LocalPath;
                    if (_open != null && (path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) && _open(path) != null) return;
                }
                catch (Exception ex) { Diagnostics.Log("guide link", ex); }
                _status.Text = "Could not open " + url;
                return;
            }
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return; // otherwise only web guide pages
            try { System.Diagnostics.Process.Start(url); } catch (Exception ex) { _status.Text = "Could not open " + url + ": " + ex.Message; }
        }

        private static void Restyle(ListViewItem item)
        {
            var f = (StyleFinding)item.Tag;
            var done = f.IsFixed || f.IsStale;
            item.ForeColor = done ? SystemColors.GrayText : (f.Severity == "error" ? Color.Firebrick : SystemColors.WindowText);
            item.Font = f.IsFixed ? new Font(SystemFonts.MessageBoxFont, FontStyle.Strikeout) : f.IsStale ? new Font(SystemFonts.MessageBoxFont, FontStyle.Italic) : SystemFonts.MessageBoxFont;
        }

        private void UpdateButtons()
        {
            var f = Current();
            var open = f != null && !f.IsFixed && !f.IsStale;
            _accept.Enabled = open;
            _goTo.Enabled = f != null && !f.IsFixed;
            _openFile.Enabled = _session.FilePathOf(f) != null;
            var altText = f != null && f.Rule == "Structure.AltText" && f.DocumentPath == null;
            _accept.Text = altText ? "Add Alt Text…" : f != null && f.Kind == "restructure" ? "Change…" : "Change";
            _accept.AccessibleName = _accept.Text.TrimEnd('…');
            _accept.Visible = f == null || altText || f.Kind != "manual";   // nothing to change for them: Go To is the one button
            var sameRule = open && _files == null ? _session.ChangeAllCandidates(f).Count : 0;
            _changeAll.Visible = sameRule > 1;   // only when there is more than one of this issue (a narrow pane has no room for a dead button)
            _changeAll.Text = sameRule > 1 ? "Change All (" + sameRule + ")" : "Change All";
            _reject.Enabled = f != null && !f.IsFixed;
            _reopen.Visible = _session.CanReopen(f) || _session.CanRemoveExemption(f);
            _reopen.Text = f != null && f.IsExempt ? "Remove Exemption" : "Reopen Issue";
            _edit.Enabled = open && f.Kind != "variable" && f.Kind != "manual";
            _refine.Enabled = open && !_reviewing && !_rulesOnly;
            _reanalyze.Enabled = f != null && f.DocumentPath == null && !_reviewing && _files == null && !_rulesOnly;
            _rule.Enabled = f != null && !string.IsNullOrEmpty(f.Link);
            var busy = _batch != null;
            if (_files != null)
            {
                var auto = _session.AutomaticCandidates().Count;
                _acceptAll.Text = "Fix All (" + auto + ")…";
                _acceptAll.Enabled = auto > 0 && !busy;
                _bulk.Visible = false;
            }
            else
            {
                var mech = _session.FixAllCandidates().Count;
                _acceptAll.Text = "Fix All (" + mech + ")";
                _acceptAll.Enabled = mech > 0;
            }
            var exact = _session.WriteAllCandidates().Count;
            _bulk.Text = "Change All Issues (" + exact + ")";
            _bulk.Enabled = exact > 0 && _files == null;
            _recheck.Enabled = !_reviewing && !busy;
            var r = CurrentRule();
            _ignore.Enabled = (f != null || r != null) && !busy;
            _viewBar.Enabled = !busy;
            RefreshFilterBar();
            _tabs.Enabled = !busy;
            _actions.Enabled = !busy;
            _ruleActions.Enabled = !busy;
            if (r != null)
            {
                var n = r.Automatic.Count;
                _fixRule.Text = n == 0 ? "Change All…" : "Change All (" + n + ")…";
                _fixRule.Enabled = n > 0;
                _fixRule.AccessibleName = n == 0 ? "Change All" : "Change All " + n;
            }
            var request = Team.Current != null && Team.Current.ChangesNeedRequest;
            _turnOffRule.Text = request ? "Request Rule Change…" : "Disable Rule…";
            _turnOffRule.AccessibleName = _turnOffRule.Text.TrimEnd('…');
            _ignore.Text = _session.RuleChangeLabel();
            _ignore.AccessibleName = _ignore.Text.TrimEnd('…');
            var ruleTip = request ? "Ask the style guide owners to change this rule." : "Stop linting for this rule.";
            _ignoreTip.SetToolTip(_ignore, ruleTip);
            _ignoreTip.SetToolTip(_turnOffRule, ruleTip);
            LayoutCard();   // the selection, the card's text or a button's label changed
            UpdateDrawerBar();
        }

        // ---- IReviewHost: dialogs and documents for the session ---------------------------------

        bool IReviewHost.Confirm(string message, string action) { return Notify.Confirm(this, message, action); }

        RuleSettingChoice IReviewHost.ChooseRuleSetting(string ruleText, bool canChangeTeamGuide, bool personalGuide, IList<FlareAI.Core.Style.RuleRef> otherRules)
        {
            using (var form = new RuleSettingForm(ruleText, canChangeTeamGuide, personalGuide, otherRules))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return null;
                return new RuleSettingChoice { ForTeam = form.ForTeam, Setting = form.Setting, Reason = form.Reason, AlsoOthers = form.AlsoOthers, AlsoCheckers = form.AlsoCheckers };
            }
        }

        RuleSettingChoice IReviewHost.ChooseRequest(RequestQuestion question) { return RequestForm.Ask(this, question); }

        string IReviewHost.AskText(string title, string label, string initial, bool multiline) { return TextPrompt.Ask(this, title, label, initial, multiline); }

        string IRequiredTextHost.AskRequiredText(string title, string label, string initial, bool multiline) { return TextPrompt.Ask(this, title, label, initial, multiline, required: true); }

        IDocumentAdapter IReviewHost.OpenDocument(string path) { return _open == null ? null : _open(path); }

        bool IReviewHost.PreviewBatch(BatchPlan plan)
        {
            using (var form = new BatchPreviewForm(plan))
                return form.ShowDialog(this) == DialogResult.OK;
        }

        bool IReviewHost.SaveAndClose(IDocumentAdapter doc)
        {
            var fa = doc as FlareAI.Flare.FlareDocumentAdapter;
            if (fa == null || !fa.OpenedByPlugin) return false;
            fa.SaveAndClose();
            return true;
        }

        void IReviewHost.ShowError(string whatHappened, string whatToDo, Exception details, string action) { Notify.Error(this, whatHappened, whatToDo, details, action); }

        // The text glyph is too small to see at any size that fits the bar, so the triangle is drawn here.
        internal sealed class DrawerToggleButton : Button
        {
            internal bool PointsUp;
            internal int TriangleWidth = 13;

            public DrawerToggleButton()
            {
                SetStyle(ControlStyles.Selectable, true);
            }

            internal Rectangle TriangleBounds()
            {
                var w = TriangleWidth;
                var h = w / 2 + 1;
                return new Rectangle((ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var state = !Enabled
                    ? System.Windows.Forms.VisualStyles.PushButtonState.Disabled
                    : (ClientRectangle.Contains(PointToClient(Cursor.Position)) && (MouseButtons & MouseButtons.Left) != 0)
                        ? System.Windows.Forms.VisualStyles.PushButtonState.Pressed
                        : System.Windows.Forms.VisualStyles.PushButtonState.Normal;
                ButtonRenderer.DrawButton(e.Graphics, ClientRectangle, Focused && ShowFocusCues, state);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var r = TriangleBounds();
                var pts = PointsUp
                    ? new[] { new Point(r.Left, r.Bottom), new Point(r.Right, r.Bottom), new Point(r.Left + r.Width / 2, r.Top) }
                    : new[] { new Point(r.Left, r.Top), new Point(r.Right, r.Top), new Point(r.Left + r.Width / 2, r.Bottom) };
                using (var brush = new SolidBrush(Enabled ? ForeColor : SystemColors.GrayText))
                    e.Graphics.FillPolygon(brush, pts);
            }

            protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
            protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Invalidate(); }
        }
    }

    /// <summary>A tab button. A plain radio button clicks itself when it gets the focus, which switched tabs whenever a panel was shown. Here only the arrow keys do that, so they still switch tabs.</summary>
    internal sealed class TabRadio : RadioButton
    {
        private static bool IsArrow(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down; }

        /// <summary>Moves to the other tab and clicks it. False when there is no other tab to move to.</summary>
        private bool SwitchToOther()
        {
            if (Parent == null) return false;
            foreach (Control c in Parent.Controls)
            {
                var other = c as TabRadio;
                if (other != null && other != this && other.Enabled && other.Visible)
                {
                    other.Focus();
                    other.PerformClick();
                    return true;
                }
            }
            return false;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (IsArrow(keyData) && SwitchToOther()) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (IsArrow(keyData) && SwitchToOther()) return true;
            return base.ProcessDialogKey(keyData);
        }

        protected override void OnEnter(EventArgs e) { }
    }

    /// <summary>A one-field text prompt (Edit / Refine, Exempt). Required: OK stays off until the box has text.</summary>
    internal static class TextPrompt
    {
        public static string Ask(IWin32Window owner, string title, string label, string initial, bool multiline, bool required = false)
        {
            using (var form = Build(title, label, initial, multiline, required))
                return form.ShowDialog(owner) == DialogResult.OK ? form.Controls.OfType<TextBox>().Single().Text : null;
        }

        /// <summary>A plain Form would be invisible to the end-to-end hook, which lists only this plugin's own forms.</summary>
        private sealed class PromptForm : Form { }

        /// <summary>The prompt, not shown. The one text box is the only TextBox on it.</summary>
        internal static Form Build(string title, string label, string initial, bool multiline, bool required)
        {
            var form = new PromptForm { Text = Notify.Caption(title), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(520, multiline ? 190 : 150), Font = SystemFonts.MessageBoxFont, AutoScaleMode = AutoScaleMode.Font };
            var text = new Label { Text = label, Left = 12, Top = 12, Width = 496, Height = 34 };
            var box = new TextBox { Left = 12, Top = 50, Width = 496, Height = multiline ? 84 : 24, Multiline = multiline, AcceptsReturn = false, Text = initial ?? "", ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None };
            var ok = new Button { Text = "OK", Left = 352, Top = form.ClientSize.Height - 36, Width = 75, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", Left = 433, Top = form.ClientSize.Height - 36, Width = 75, DialogResult = DialogResult.Cancel };
            if (required)
            {
                ok.Enabled = !string.IsNullOrWhiteSpace(box.Text);
                box.TextChanged += (s, e) => ok.Enabled = !string.IsNullOrWhiteSpace(box.Text);
            }
            form.Controls.AddRange(new Control[] { text, box, ok, cancel });
            A11y.Name(box, label);
            A11y.Apply(form);
            form.AcceptButton = ok; form.CancelButton = cancel;
            return form;
        }
    }
}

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
        // The pane is two parts: the body (the lines and buttons above the list, the list and the details) and the buttons
        // under it, which are always in view. LayoutPane places everything, in one pass from the pane's size (#630).
        private readonly CardPanel _body;
        private readonly EdgeCover _topEdge, _bottomEdge;
        private readonly Panel _header, _footer;
        private readonly Control[] _headerParts;   // top to bottom
        private readonly FlowLayoutPanel _paneBar;
        // The end of the body in a short pane: the bottom buttons that aren't in the pinned bar then, and the AI cost.
        private readonly Panel _tail;
        private readonly FlowLayoutPanel _tailBar;
        private readonly Label _tailCost;
        private readonly Dictionary<Control, Pin> _pins = new Dictionary<Control, Pin>();
        private bool _tight, _laying, _layoutPosted;
        private int _resultHeight;   // the batch result box's height when there is room for it
        private const int ShortRows = 3, CardMinHeight = 56, ResultMinHeight = 36, ShortStatusBelow = 400;
        private readonly WalkStrip _walkStrip;   // the rule walked place by place, over the list (hidden otherwise)
        private readonly CardPanel _card;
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
        private bool _showFailed;   // the issues of this lint couldn't be shown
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

            _status = new LiveLabel { AutoSize = false, AutoEllipsis = true, Height = 36, Text = "Linting…" };
            _progress = new ProgressBar { Height = 5, Style = ProgressBarStyle.Marquee };
            var triage = new FlowLayoutPanel { WrapContents = true };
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
            _viewBar = new FlowLayoutPanel { WrapContents = true };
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
            _sourceBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Source", Margin = new Padding(0, 0, 3, 3) };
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
            _list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, ShowItemToolTips = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, OwnerDraw = true };
            _list.Columns.Add("Issue");
            _list.Columns.Add("Source");
            _list.Resize += (s, e) => FitColumns(_list.ClientSize.Width);
            _list.ClientSizeChanged += (s, e) => FitColumns(_list.ClientSize.Width);   // its scroll bar came or went
            _list.DrawColumnHeader += (s, e) => e.DrawDefault = true;
            _list.DrawItem += (s, e) => Safe.Run("Draw row", () => DrawRow(e));
            _list.DrawSubItem += (s, e) => { };   // the whole row is painted in DrawItem (hover repaints raise only DrawItem)
            _list.ColumnWidthChanging += (s, e) => { if (_wide == false && e.ColumnIndex == 1) { e.Cancel = true; e.NewWidth = 0; } };
            _list.FontChanged += (s, e) => { _wide = null; RequestLayout(); };
            _list.GotFocus += (s, e) => _list.Invalidate();   // the selected row: highlighted when the list has focus, grey when not
            _list.LostFocus += (s, e) => _list.Invalidate();
            _list.SelectedIndexChanged += (s, e) => QueueSelectionChanged();
            _list.DoubleClick += (s, e) => Safe.Run("Change", Accept);
            _list.KeyDown += (s, e) => Safe.Run("List key", () => OnListKey(s, e));
            _list.MouseDown += (s, e) => Safe.Run("File heading", () => OnListMouseDown(e));
            _list.ContextMenuStrip = BuildRowMenu();

            // The card: what, why, impact, and the decision.
            // Laid out by PlaceCard (not docking): heading, what changes, why, then the buttons, each measured at the card's
            // width; when the pane is too short for all of it the card scrolls instead of stacking controls on each other.
            var card = _card = new CardPanel();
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
            card.KeepPlace = _cardWhy;   // clicking or tabbing into the why text doesn't move the card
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

            var split = _split = new SplitContainer { Orientation = Orientation.Horizontal, SplitterWidth = 6, FixedPanel = FixedPanel.Panel2 };
            split.Panel1.Controls.Add(_list);
            // What the last batch did (changed, skipped with the reason, failed) stays here until the next check.
            _result = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 90, Visible = false, BackColor = SystemColors.Window };
            split.Panel1.Controls.Add(_result);
            // Getting started, in the empty state: what to try next, ticked as it happens. Hide puts it away for good.
            _checklist = new LinkLabel { AutoSize = false, Height = 20, Visible = false, Padding = new Padding(4, 4, 4, 4), AccessibleRole = AccessibleRole.Grouping, AccessibleName = "Getting started" };
            _checklist.LinkClicked += (s, e) => Safe.Run("Checklist", () => OnChecklistLink(e.Link.LinkData as string));
            split.Panel1.Controls.Add(_checklist);
            // The walk strip: the rule walked place by place, above the list.
            _walkStrip = new WalkStrip { Visible = false, Dock = DockStyle.None, PlacedByPane = true };
            _walkStrip.ChangeAllClicked += (s, e) => Safe.Run("Change All", () => _session.FixRule(_session.FindBacklogRule(_session.FocusRule)));
            _walkStrip.AllRulesClicked += (s, e) => Safe.Run("All Rules", _session.EndRuleReview);
            _walkStrip.NextRuleClicked += (s, e) => Safe.Run("Next Rule", NextRuleInWalk);
            split.Panel1.Controls.Add(_walkStrip);
            split.Panel2.Controls.Add(card);
            // The drawer's bar, above the card: the selected issue's title and the button that hides or shows the details.
            _drawerBar = new Panel { Height = Math.Max(S(26), Font.Height + S(8)) };
            _drawerTitle = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(4), 0, 0, 0), AccessibleName = "Selected issue" };
            _drawerToggle = new DrawerToggleButton { Dock = DockStyle.Right, Width = S(36), TabStop = true, UseVisualStyleBackColor = true, Padding = Padding.Empty, TriangleWidth = S(13) };
            _drawerToggle.Click += (s, e) => Safe.Run("Details", ToggleDrawer);
            _drawerBar.Controls.Add(_drawerTitle);
            _drawerBar.Controls.Add(_drawerToggle);
            split.Panel2.Controls.Add(_drawerBar);
            split.SplitterMoving += (s, e) => _draggingSplitter = true;
            split.SplitterMoved += (s, e) => { if (_draggingSplitter && !_laying && _drawerOpen) { _drawerWriterLogical = PaneRows.Logical(split.Panel2.Height, Dpi); RequestLayout(); } _draggingSplitter = false; };

            var bar = _paneBar = new FlowLayoutPanel { WrapContents = true, Padding = new Padding(0, 4, 0, 0) };
            _recheck = Btn(bar, "Lint Again", (s, e) => { if (!_showFailed) _aiOnStart = true; Start(); });   // after a failure, AI only if the lint that failed had it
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
            _notice = new NoticeLink { AutoSize = false, Height = 20, Visible = false, AccessibleRole = AccessibleRole.Link };
            _notice.LinkClicked += (s, e) => { var n = Toast.Last; if (n != null && n.Action != null) n.Action(); };
            // Static events: subscribed while the pane has a window. Flare can destroy and recreate the handle when it
            // moves or re-docks the pane, so a subscription made once in the constructor would be lost.
            HandleCreated += (s, e) => { Toast.LastChanged -= OnNoticeChanged; Toast.LastChanged += OnNoticeChanged; OnNoticeChanged(); };
            HandleDestroyed += (s, e) => Toast.LastChanged -= OnNoticeChanged;
            OnNoticeChanged();

            _header = new Panel();
            _footer = new Panel();
            _tail = new Panel { Visible = false };
            _body = new CardPanel { KeepPlace = _cardWhy };
            // Vertical scrolling only, as in the card: everything is laid out to the body's width.
            _body.HorizontalScroll.Maximum = 0; _body.HorizontalScroll.Enabled = false; _body.HorizontalScroll.Visible = false;
            _body.AutoScroll = true;
            _footer.Controls.Add(bar);
            _cost = new Label { AutoSize = false, Height = 18, AutoEllipsis = true, ForeColor = SystemColors.GrayText, Text = AiCost.Session() };
            _footer.Controls.Add(_cost);
            _header.Controls.Add(_viewBar);
            _header.Controls.Add(triage);
            _header.Controls.Add(_progress);
            _header.Controls.Add(_notice);
            _aiOffNote = new LinkLabel { AutoSize = false, Height = 20, Visible = false, Text = ReviewCache.AiOffNote + "  Settings", AccessibleRole = AccessibleRole.Link };
            _aiOffNote.LinkArea = new LinkArea(ReviewCache.AiOffNote.Length + 2, "Settings".Length);
            _aiOffNote.LinkClicked += (s, e) => Safe.Run("Settings", () => { var settings = OpenSettings; if (settings != null) settings(); });
            _header.Controls.Add(_aiOffNote);
            _header.Controls.Add(_status);
            _guideLine = new Label { AutoSize = false, Height = 20, Visible = false, ForeColor = SystemColors.GrayText, UseMnemonic = false };
            A11y.Name(_guideLine, "Team style guide");
            _header.Controls.Add(_guideLine);
            _widthTip = new LinkLabel { AutoSize = false, Height = 20, Visible = false, Text = WidthTipText + "  Got it", AccessibleRole = AccessibleRole.Link,
                                        AccessibleName = WidthTipText, AccessibleDescription = "Got it hides this tip for good.", Padding = new Padding(0, 0, 0, 4) };
            _widthTip.LinkArea = new LinkArea(WidthTipText.Length + 2, "Got it".Length);
            _widthTip.LinkClicked += (s, e) => Safe.Run("Hide tip", HideWidthTip);
            _header.Controls.Add(_widthTip);
            // The guided first lint: one step at a time, at the very top.
            _tourStrip = new Panel { Height = 20, Visible = false, BackColor = SystemColors.Info, ForeColor = SystemColors.InfoText,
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
            _tabs = new FlowLayoutPanel { WrapContents = true, Visible = false };
            _tabTopic = new TabRadio { Text = "This Topic", Appearance = Appearance.Button, AutoSize = true, Margin = new Padding(0, 3, 4, 0) };
            _tabProject = new TabRadio { Text = "Project", Appearance = Appearance.Button, AutoSize = true, Margin = new Padding(0, 3, 0, 0) };
            _tabs.Controls.Add(_tabTopic);
            _tabs.Controls.Add(_tabProject);
            _tabTopic.Click += (s, e) => { if (Slot != PaneSlot.Topic) { var h = TabRequested; if (h != null) h(PaneSlot.Topic); } };
            _tabProject.Click += (s, e) => { if (Slot != PaneSlot.Project) { var h = TabRequested; if (h != null) h(PaneSlot.Project); } };
            tips.SetToolTip(_tabTopic, "Show the issues in the open topic.");
            tips.SetToolTip(_tabProject, "Show the issues from Lint Project.");
            _header.Controls.Add(_tourStrip);
            _header.Controls.Add(_tabs);
            _headerParts = new Control[] { _tabs, _tourStrip, _widthTip, _guideLine, _status, _aiOffNote, _notice, _progress, triage, _viewBar };
            // In a short pane these are in the bar under the body, which never scrolls. They come before Lint Again there.
            PinTo(bar, _fixRule, () => CardButtons() == _ruleActions);
            PinTo(bar, _reviewRule, () => CardButtons() == _ruleActions);
            PinTo(bar, _changeAll, () => CardButtons() == _actions);
            PinTo(bar, _walkStrip.ChangeAllButton, () => _walkStrip.Visible && _walkStrip.ChangeAllWanted);
            if (files != null) PinTo(bar, _export, null);
            for (var i = 0; i < _pins.Count / 2; i++) bar.Controls.SetChildIndex(bar.Controls[bar.Controls.Count - 1], 0);
            // These leave that bar in a short pane, for the end of the body.
            _tailBar = new FlowLayoutPanel { WrapContents = true, Padding = new Padding(0, 4, 0, 0) };
            _tailCost = new Label { AutoSize = false, AutoEllipsis = true, ForeColor = SystemColors.GrayText };
            _tail.Controls.Add(_tailBar);
            _tail.Controls.Add(_tailCost);
            PinTo(_tailBar, _exemptions, null, false);
            if (files == null) PinTo(_tailBar, _ignoredBtn, null, false);
            PinTo(_tailBar, _ignore, null);
            _body.Controls.Add(_header);
            _body.Controls.Add(split);
            _body.Controls.Add(_tail);
            Controls.Add(_body);
            _topEdge = new EdgeCover(_body); _bottomEdge = new EdgeCover(_body);
            Controls.Add(_topEdge); Controls.Add(_bottomEdge);
            _topEdge.BringToFront(); _bottomEdge.BringToFront();
            // The last part of the body to move when it scrolls, by the wheel, the scroll bar or the keyboard focus.
            _tail.LocationChanged += (s, e) => { if (!_laying) CoverCutLines(); };
            foreach (var box in new[] { _levelBox, _sourceBox }) box.MouseWheel += WheelOverFilter;
            Controls.Add(_footer);
            foreach (var flow in new[] { _tabs, triage, _viewBar, _actions, _ruleActions, bar }) flow.Layout += (s, e) => RequestLayout();   // a button came, went or changed
            _walkStrip.Changed += (s, e) => RequestLayout();
            foreach (var c in new Control[] { _walkStrip, _result, _notice, _aiOffNote, _guideLine, _tourStrip, _checklist, _progress }) c.VisibleChanged += (s, e) => RequestLayout();
            foreach (var c in new Control[] { _status, _notice, _guideLine, _cost, _checklist, _tourText, _cardHead }) c.TextChanged += (s, e) => RequestLayout();
            _cardWhy.TextChanged += (s, e) => _whyHeights.Clear();
            _cardWhy.FontChanged += (s, e) => _whyHeights.Clear();
            _cardDiff.TextChanged += (s, e) => _diffLines.Clear();
            _cardDiff.FontChanged += (s, e) => _diffLines.Clear();
            VisibleChanged += (s, e) => LayoutPane();
            HandleCreated += (s, e) =>
            {
                GuidedTour.Changed -= OnGettingStartedChanged; GettingStarted.Changed -= OnGettingStartedChanged;
                GuidedTour.Changed += OnGettingStartedChanged; GettingStarted.Changed += OnGettingStartedChanged;
                OnGettingStartedChanged();
            };
            HandleDestroyed += (s, e) => { GuidedTour.Changed -= OnGettingStartedChanged; GettingStarted.Changed -= OnGettingStartedChanged; };
            _status.TextChanged += (s, e) => _ignoreTip.SetToolTip(_status, _status.Text);
            SizeChanged += (s, e) => { _sizeChanged = true; LayoutPane(); };
            HandleCreated += (s, e) => LayoutPane();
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
            RequestLayout();
        }

        /// <summary>The strip as tall as its wrapped sentence plus its buttons, at <paramref name="width"/>.</summary>
        private int TourStripHeight(int width)
        {
            var w = Math.Max(20, width - _tourText.Padding.Horizontal);
            var text = TextRenderer.MeasureText(string.IsNullOrEmpty(_tourText.Text) ? " " : _tourText.Text, _tourText.Font, new Size(w, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(2);
            text += _tourText.Padding.Vertical;
            if (_tourText.Height != text) _tourText.Height = text;
            var bar = FlowHeight(_tourBar, width, false, null);
            if (_tourBar.Height != bar) _tourBar.Height = bar;
            return text + bar + _tourStrip.Padding.Vertical;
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
            A11y.Name(_legend, "What the symbols mean", "Show what the symbols and buttons mean. Opens a dialog.");
            A11y.Name(_ignore, "Disable Rule", "Stop linting for this rule. Opens a dialog.");
            A11y.Name(_tailBar, "Pane actions");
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
            // Before the tab order: it numbers the parts of a panel by where they are, and nothing has a place yet.
            A11y.Apply(this);
            var order = new Control[] { _tourStrip, _widthTip, _notice, _acceptAll, _bulk, _stop, _batchStop, _legend, _byRule, _byFile, _backToRules, _showSkipped, _showAllRules, _checklist, _list, _result,
                                        _accept, _changeAll, _reject, _edit, _refine, _reanalyze, _rule, _fixRule, _reviewRule, _turnOffRule, _skipRule, _cardDiff, _cardWhy, _recheck, _ignore };
            for (var i = 0; i < order.Length; i++) order[i].TabIndex = i;
            // Tab order: tabs, tour, notice, triage buttons, list, decision buttons, card text, bottom bar.
            var top = new Control[] { _tabs, _tourStrip, _widthTip, _status, _notice, _acceptAll.Parent, _viewBar, _progress, _cost, _recheck.Parent };
            // The buttons of a bar are in the order they are drawn in.
            foreach (var bar in new[] { _tabs, _acceptAll.Parent, _viewBar, _paneBar, _tailBar, _ruleActions })
                for (var i = 0; i < bar.Controls.Count; i++) bar.Controls[i].TabIndex = i;
            for (var i = 0; i < top.Length; i++) top[i].TabIndex = i;
            _header.TabIndex = 0; _split.TabIndex = 1; _tail.TabIndex = 2;
            _body.TabIndex = 0; _footer.TabIndex = 1;
        }

        /// <summary>Starts the first check. Hosts call this once the panel is placed (it needs a window handle).</summary>
        public void Begin()
        {
            if (_started) return;
            _started = true;
            if (IsHandleCreated) BeginInvoke((Action)Start);
            else HandleCreated += (s, e) => BeginInvoke((Action)Start);
        }

        /// <summary>A button sized to its text, or to the pane's width with its text wrapped when the pane is narrower (<see cref="ButtonSize"/>).</summary>
        private Button Btn(FlowLayoutPanel bar, string text, EventHandler click)
        {
            var b = new Button { Text = text, AutoSize = false, Margin = new Padding(0, 0, 4, 4) };
            b.Click += (s, e) => Safe.Run(text, () => click(s, e));
            b.TextChanged += (s, e) => { b.Size = ButtonSize(b, 0); RequestLayout(); };
            b.FontChanged += (s, e) => { b.Size = ButtonSize(b, 0); RequestLayout(); };
            b.Size = ButtonSize(b, 0);
            bar.Controls.Add(b);
            return b;
        }

        // ---- narrow pane -------------------------------------------------------------------------

        private const string WidthTipText = "Drag this pane's edge to make it wider.";

        /// <summary>This pane's DPI scale (1 at 100%, 1.25 at 125%).</summary>
        private float Dpi { get { return DeviceDpi / 96f; } }

        private int S(int px) { return PaneRows.S(px, Dpi); }

        // ---- layout -----------------------------------------------------------------------------

        /// <summary>
        /// A button with a place of its own in a tall pane and a second one in a short pane. Both exist from the start and one
        /// shows, so laying the pane out never moves a control to another parent.
        /// </summary>
        private sealed class Pin
        {
            public Button Here, There;
            public bool Wanted = true;
            public Func<bool> InUse;   // the part Here is in is the one showing
        }

        private Pin PinTo(FlowLayoutPanel shortBar, Button here, Func<bool> inUse, bool wanted = true)
        {
            var there = Btn(shortBar, "", (s, e) => InvokeOnClick(here, EventArgs.Empty));
            there.Visible = false;
            var pin = new Pin { Here = here, There = there, InUse = inUse, Wanted = wanted };
            here.EnabledChanged += (s, e) => there.Enabled = here.Enabled;
            _pins[here] = pin; _pins[there] = pin;
            return pin;
        }

        /// <summary>Shows or hides a button that may have two places.</summary>
        private void SetShown(Button button, bool shown)
        {
            Pin pin;
            if (!_pins.TryGetValue(button, out pin)) { button.Visible = shown; return; }
            pin.Wanted = shown;
            if (!_tight) button.Visible = shown;
            RequestLayout();
        }

        private bool IsShown(Control c, bool tight)
        {
            Pin pin;
            if (!_pins.TryGetValue(c, out pin)) return c.Visible;
            return pin.Wanted && (c == pin.There) == tight && (pin.InUse == null || pin.InUse());
        }

        /// <summary>Shows each button in its place for a tall or a short pane. The one that has the keyboard focus keeps it.</summary>
        private void ShowPins(bool tight)
        {
            _tight = tight;
            _tail.Visible = tight;
            _cost.Visible = !tight;
            foreach (var entry in _pins)
            {
                var pin = entry.Value;
                if (entry.Key != pin.Here) continue;
                var there = IsShown(pin.There, tight);
                pin.There.Text = there ? pin.Here.Text : "";
                if (there)
                {
                    pin.There.Enabled = pin.Here.Enabled;
                    pin.There.AccessibleName = pin.Here.AccessibleName;
                    pin.There.AccessibleDescription = pin.Here.AccessibleDescription;
                    var tip = pin.Here == _walkStrip.ChangeAllButton ? _walkStrip.ChangeAllTip : _ignoreTip.GetToolTip(pin.Here);
                    if (_tips.GetToolTip(pin.There) != tip) _tips.SetToolTip(pin.There, tip);
                }
                // The new one shows and takes the focus before the old one goes.
                var show = there ? pin.There : pin.Here;
                var hide = there ? pin.Here : pin.There;
                if (there || IsShown(pin.Here, tight)) { show.Visible = true; if (hide.Focused) show.Focus(); }
                else show.Visible = false;
                hide.Visible = false;
            }
        }

        /// <summary>Lays the pane out soon: once, however many things changed, and before it is painted.</summary>
        private void RequestLayout()
        {
            if (_laying || _layoutPosted || IsDisposed || !IsHandleCreated) return;
            _layoutPosted = true;
            BeginInvoke((Action)(() => { _layoutPosted = false; if (!IsDisposed) LayoutPane(); }));
        }

        /// <summary>Where everything goes: heights in pixels, worked out before anything moves.</summary>
        private sealed class Plan
        {
            public bool Tight, Scrolls;
            public int Width, Body, Footer, Head, Strip, Checklist, Result, List, Drawer, Tail, Offset;
        }

        /// <summary>
        /// Places everything in the pane, in one pass from its size and what it holds. With room, everything has its place and
        /// its whole height. Without, the buttons that must stay in view are in the bar at the bottom, the details give up
        /// lines first and then the rule's text in Review One by One. When that isn't enough either, all but the bar scrolls.
        /// </summary>
        private void LayoutPane()
        {
            if (_laying || _tail == null || !Visible || !IsHandleCreated) return;
            int width = ClientSize.Width - Padding.Horizontal, height = ClientSize.Height - Padding.Vertical;
            if (width <= 0 || height <= 0) return;
            _laying = _body.Hold = _card.Hold = true;
            try
            {
                UpdateWidthTip();
                PrepareList(width);
                foreach (var box in new[] { _levelBox, _sourceBox })
                {
                    // A flow panel places a drop-down by the height it was last given, and Windows makes it taller than that.
                    int given;
                    if (_boxHeights.TryGetValue(box, out given) && given == box.Height) continue;
                    var size = box.Size;
                    box.Size = new Size(size.Width + 1, size.Height);
                    box.Size = size;
                    _boxHeights[box] = box.Height;
                }
                Place(RoomyPlan(width, height) ?? ShortPlan(width, height));
            }
            finally { _laying = _body.Hold = _card.Hold = false; }
        }

        private readonly Dictionary<Control, int> _boxHeights = new Dictionary<Control, int>();

        private static int StripHeight(Control c, Func<int> height) { return c.Visible ? height() : 0; }

        /// <summary>
        /// Everything in its usual place, or null when it doesn't fit there. A pane this holds for is laid out as it was before
        /// short panes had a layout of their own (PaneLayout.txt in the tests holds that), so change it only on purpose.
        /// </summary>
        private Plan RoomyPlan(int width, int height)
        {
            var plan = new Plan { Width = width, Head = HeaderHeight(width, false, null), Footer = FlowHeight(_paneBar, width, false, null) + LabelHeight(_cost, width, 0) };
            plan.Body = height - plan.Footer;
            plan.Strip = StripHeight(_walkStrip, () => _walkStrip.Fit(width, int.MaxValue, false));
            plan.Checklist = StripHeight(_checklist, () => LabelHeight(_checklist, width, 0));
            plan.Result = StripHeight(_result, () => _resultHeight);
            int split = plan.Body - plan.Head, rows = RowsHeight(ShortRows), bar = _drawerBar.Height, divider = _split.SplitterWidth;
            var extras = Math.Min(plan.Strip, S(CardMinHeight)) + Math.Min(plan.Result, S(ResultMinHeight));
            if (split < rows + extras + divider + bar + (_drawerOpen ? S(CardMinHeight) : 0)) return null;
            plan.Drawer = PaneRows.DrawerHeight(_drawerOpen, S(_drawerWriterLogical), split, divider, bar, ListMin(), RowsHeight(5), bar + S(CardMinHeight), rows + extras);
            plan.List = split - divider - plan.Drawer - plan.Strip - plan.Checklist - plan.Result;
            // The batch result, the details down to their buttons and then the rule's text give up what the list's three rows are short of.
            var least = plan.Result == 0 ? 0 : Math.Min(plan.Result, S(ResultMinHeight));
            var give = Math.Min(Math.Max(0, RowsNeed() - plan.List), plan.Result - least);
            plan.Result -= give; plan.List += give;
            // All the buttons when that is possible, else the first line of them, which has Change. The details grow for that one,
            // in a review or while the list keeps its five rows.
            var needs = DecisionNeeds(width, false);
            foreach (var decision in needs)
            {
                var grow = decision == needs.Last() ? Math.Max(0, bar + decision - plan.Drawer) : 0;
                if (!_walkStrip.Visible && plan.List - grow < RowsNeed() + FiveRows()) grow = 0;
                plan.Drawer += grow; plan.List -= grow;
                give = Math.Min(Math.Max(0, RowsNeed() - plan.List), Math.Max(0, plan.Drawer - bar - decision));
                plan.Drawer -= give; plan.List += give;
                if (plan.List < RowsNeed() && plan.Strip > 0)
                {
                    var strip = _walkStrip.Fit(width, Math.Max(0, plan.Strip + plan.List - RowsNeed()), false, _drawerOpen);
                    plan.List += plan.Strip - strip; plan.Strip = strip;
                }
                if (plan.List >= RowsNeed() && plan.Drawer >= bar + decision) return plan;
            }
            return null;
        }

        /// <summary>
        /// What the open details take, under their bar, to show the heading, two lines of what changes and all their buttons, and
        /// then with only the first line of a place's buttons. A rule's buttons stay in view together or go to the bottom of the pane.
        /// It is never more than the height the writer dragged the details to.
        /// </summary>
        private int[] DecisionNeeds(int width, bool tight)
        {
            if (!_drawerOpen) return new[] { 0 };
            if (CardButtons() == null) return new[] { S(CardMinHeight) };
            var card = CardAt(width, Math.Max(20, width - SystemInformation.VerticalScrollBarWidth), 0, tight);
            var needs = card.Flow == _ruleActions ? new[] { card.ButtonsBottom } : new[] { card.ButtonsBottom, card.ButtonsTop + card.FirstButtons };
            if (_drawerWriterLogical <= 0) return needs;
            var dragged = Math.Max(0, S(_drawerWriterLogical) - _drawerBar.Height);
            return needs.Select(n => Math.Min(n, dragged)).ToArray();
        }

        private Plan ShortPlan(int width, int height)
        {
            var plan = new Plan { Tight = true, Width = width, Footer = FlowHeight(_paneBar, width, true, null) };
            plan.Body = Math.Max(1, height - plan.Footer);
            var spare = Spare(plan);
            if (spare < 0)
            {
                // Decided once: the text is never shorter beside the scroll bar, so what didn't fit still doesn't.
                plan.Scrolls = true;
                plan.Width = Math.Max(20, width - SystemInformation.VerticalScrollBarWidth);
                Spare(plan);
            }
            int rows = RowsNeed(), bar = _drawerBar.Height;
            if (!plan.Scrolls)
            {
                // What is left after everything's least goes to the buttons in the details when that shows them all, then to the
                // rule's text, the batch result, and the details and the list. Outside a review the list gets its five rows first.
                var room = _walkStrip.Visible ? spare : spare - FiveRows();
                var buttons = DecisionNeeds(plan.Width, true).Select(n => bar + n - plan.Drawer).FirstOrDefault(n => n <= room);
                if (buttons > 0) { plan.Drawer += buttons; spare -= buttons; }
                var strip = plan.Strip;
                plan.Strip = StripHeight(_walkStrip, () => _walkStrip.Fit(plan.Width, strip + spare, true));
                spare -= plan.Strip - strip;
                var result = plan.Result;
                plan.Result = Math.Min(StripHeight(_result, () => _resultHeight), result + spare);
                var split = plan.Body - plan.Head - plan.Tail;
                var extras = plan.Strip + plan.Checklist + plan.Result;
                if (_drawerOpen)
                    plan.Drawer = Math.Max(plan.Drawer, PaneRows.DrawerHeight(true, S(_drawerWriterLogical), split, _split.SplitterWidth, bar, rows + extras, RowsHeight(5) + extras, 0, rows + extras));
                plan.List = split - _split.SplitterWidth - plan.Drawer - extras;
                return plan;
            }
            // Scrolling: the details at their full height, and as much of the rule's text as leaves the list in view.
            plan.Strip = StripHeight(_walkStrip, () => _walkStrip.Fit(plan.Width, Math.Max(plan.Strip, plan.Body - rows - plan.Result), true));
            plan.Result = StripHeight(_result, () => _resultHeight);
            if (_drawerOpen) plan.Drawer = bar + PlanCard(plan.Width, -1, true).Total;
            // It opens on the list, with as many of the whole lines above it as fit.
            var tops = new List<int>();
            HeaderHeight(plan.Width, true, tops);
            if (_walkStrip.Visible) tops.AddRange(_walkStrip.LineTops().Select(t => plan.Head + t));
            if (_checklist.Visible) tops.Add(plan.Head + plan.Strip);
            var list = plan.Head + plan.Strip + plan.Checklist;
            plan.Offset = tops.Where(t => list + rows + plan.Result - t <= plan.Body).DefaultIfEmpty(list).Min();
            plan.List = Math.Max(rows, plan.Offset + plan.Body - list - plan.Result);
            return plan;
        }

        /// <summary>Sets a short pane's parts to the least each can be and returns the height left over, below 0 when they don't fit.</summary>
        private int Spare(Plan plan)
        {
            var width = plan.Width;
            plan.Head = HeaderHeight(width, true, null);
            plan.Tail = FlowHeight(_tailBar, width, true, null) + LabelHeight(_cost, width, 0);
            plan.Strip = StripHeight(_walkStrip, () => _walkStrip.Fit(width, 0, true));
            plan.Checklist = StripHeight(_checklist, () => LabelHeight(_checklist, width, 0));
            plan.Result = Math.Min(StripHeight(_result, () => _resultHeight), S(ResultMinHeight));
            // The details keep their heading and the first line of what changes.
            plan.Drawer = _drawerBar.Height + (_drawerOpen ? S(6) + CardHeadHeight(width) + S(4) + LineHeight(_cardDiff.Font) + S(2) : 0);
            return plan.Body - plan.Head - plan.Strip - plan.Checklist - plan.Result - RowsNeed() - _split.SplitterWidth - plan.Drawer - plan.Tail;
        }

        private bool _sizeChanged;          // the pane's size changed since it was last laid out
        private int _placedOffset = -1;     // where the last layout scrolled the body to, -1 when it didn't scroll
        private string _placedView;

        private void Place(Plan plan)
        {
            ShowPins(plan.Tight);
            var width = plan.Width;
            var view = RuleRows + "|" + _walkStrip.Visible + "|" + (_list.Items.Count > 0);
            var at = -_body.AutoScrollPosition.Y;
            // A writer who has scrolled stays there while the pane's content changes, but not when its size or its view does.
            var stay = plan.Scrolls && !_sizeChanged && _placedOffset >= 0 && at != _placedOffset && view == _placedView;
            var extras = plan.Strip + plan.Checklist + plan.Result;
            var split = extras + plan.List + _split.SplitterWidth + plan.Drawer;
            // The last of it can still be scrolled to the top line the pane opens on.
            var content = plan.Scrolls ? Math.Max(plan.Head + split + plan.Tail, plan.Offset + plan.Body) : plan.Body;
            // Scrolled back before anything changes size. A body that grows past its content drops its scroll position by itself
            // and leaves the parts where they were, above the top.
            var from = stay ? Math.Min(at, content - plan.Body) : 0;
            if (at != from) { _body.AutoScrollPosition = new Point(0, from); at = -_body.AutoScrollPosition.Y; }
            _body.SuspendLayout();
            try
            {
                _body.SetBounds(Padding.Left, Padding.Top, plan.Width + (plan.Scrolls ? SystemInformation.VerticalScrollBarWidth : 0), plan.Body);
                var y = -at;
                PlaceHeader(width, plan);
                _header.SetBounds(0, y, width, plan.Head); y += plan.Head;
                PlaceSplit(new Rectangle(0, y, width, split), extras + plan.List, !_drawerOpen || plan.Scrolls);
                y += split;
                var top = 0;
                if (plan.Strip > 0) { _walkStrip.PlaceAt(new Rectangle(0, top, width, plan.Strip)); top += plan.Strip; }
                if (plan.Checklist > 0) { _checklist.SetBounds(0, top, width, plan.Checklist); top += plan.Checklist; }
                var list = WholeRows(plan.List);
                if (width < _list.Width || list < _list.Height) MakeRoomForScrollBar(width);
                if (list > _list.Height) ScrollBackFor(list);
                _list.SetBounds(0, top, width, list); top += list;
                if (plan.Result > 0) _result.SetBounds(0, top, width, plan.Result);
                _drawerBar.SetBounds(0, 0, width, _drawerBar.Height);
                if (_drawerOpen) PlaceCard(PlanCard(width, plan.Scrolls ? -1 : plan.Drawer - _drawerBar.Height, plan.Tight));
                if (plan.Tight)
                {
                    var bar = PlaceFlow(_tailBar, 0, width, true);
                    _tailCost.Text = _cost.Text;
                    _tailCost.SetBounds(0, bar, width, plan.Tail - bar);
                    _tail.SetBounds(0, y, width, plan.Tail);
                    y += plan.Tail;
                }
                _body.AutoScrollMinSize = plan.Scrolls ? new Size(0, content) : Size.Empty;
            }
            finally { _body.ResumeLayout(true); }
            if (plan.Scrolls && !stay && -_body.AutoScrollPosition.Y != plan.Offset) _body.AutoScrollPosition = new Point(0, plan.Offset);
            _placedOffset = !plan.Scrolls ? -1 : stay ? plan.Offset : -_body.AutoScrollPosition.Y;
            _placedView = view;
            _sizeChanged = false;
            _scrolls = plan.Scrolls;

            _footer.SetBounds(Padding.Left, Padding.Top + plan.Body, plan.Width + (plan.Scrolls ? SystemInformation.VerticalScrollBarWidth : 0), plan.Footer);
            var buttons = PlaceFlow(_paneBar, 0, _footer.Width, plan.Tight);
            if (!plan.Tight) _cost.SetBounds(0, buttons, width, plan.Footer - buttons);

            FitColumns(_list.ClientSize.Width);
            // A squeezed list still shows the selected row (or the first) whole.
            if (_list.Items.Count > 0) (_list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : _list.Items[0]).EnsureVisible();
            CoverCutLines();
        }

        /// <summary>
        /// Scrolls the list back to its first row before it gets a <paramref name="height"/> that shows them all. A list that grows
        /// that far loses its scroll bar and keeps its rows where they were, with blank space above the first.
        /// </summary>
        private void ScrollBackFor(int height)
        {
            if (_list.Items.Count == 0 || GetScrollPos(_list.Handle, 1 /* SB_VERT */) <= 0) return;
            var rows = _list.Items[_list.Items.Count - 1].Bounds.Bottom - _list.Items[0].Bounds.Top;
            if (ColumnHeaderHeight() + HeadingHeight() + rows <= height) _list.Items[0].EnsureVisible();
        }

        private bool _scrolls;   // the last layout made the body scroll

        /// <summary>
        /// Covers what the edges of the scrolled part would show in part: a line of text, a row of the list or a line of buttons.
        /// It shows whole when the pane is scrolled on, as in a list that moves by whole rows.
        /// </summary>
        private void CoverCutLines()
        {
            int top = 0, height = _body.ClientSize.Height, bottom = height;
            if (_scrolls)
            {
                Span cut;
                while ((cut = CutAt(_body, top)) != null) top = cut.Bottom;
                while (bottom > top && (cut = CutAt(_body, bottom)) != null) bottom = cut.Top;
            }
            var width = _body.ClientSize.Width;
            _topEdge.Cover(new Rectangle(_body.Left, _body.Top, width, top));
            _bottomEdge.Cover(new Rectangle(_body.Left, _body.Top + Math.Max(top, bottom), width, height - Math.Max(top, bottom)));
        }

        private sealed class Span { public int Top, Bottom; }

        /// <summary>The line, row or button of <paramref name="parent"/> that the height <paramref name="y"/> goes through, or null. Several side by side count as one.</summary>
        private Span CutAt(Control parent, int y)
        {
            Span all = null;
            foreach (Control c in parent.Controls)
            {
                if (!c.Visible || c.Width <= 0 || c.Top >= y || c.Bottom <= y) continue;
                var at = y - c.Top;
                var list = c as ListView;
                var text = c as RichTextBox;
                var label = c as Label;
                var cut = list != null ? RowAt(at) : text != null ? TextLineAt(text, at) : label != null ? LabelLineAt(label, at)
                        : c == _drawerBar || !c.HasChildren ? new Span { Top = 0, Bottom = c.Height } : CutAt(c, at);
                if (cut == null) continue;
                cut.Top += c.Top; cut.Bottom += c.Top;
                if (all == null) all = cut;
                else { all.Top = Math.Min(all.Top, cut.Top); all.Bottom = Math.Max(all.Bottom, cut.Bottom); }
            }
            return all;
        }

        /// <summary>The row or heading of the list at a height in it, or null.</summary>
        private Span RowAt(int y)
        {
            var border = SystemInformation.Border3DSize.Height;
            y -= border;
            var row = _list.GetItemAt(S(10), y);
            if (row != null)
            {
                var bounds = row.Bounds;
                return bounds.Top < y && y < bounds.Bottom ? new Span { Top = bounds.Top + border, Bottom = bounds.Bottom + border } : null;
            }
            // Between two rows is a heading. After the last row there is nothing to cut.
            int step = Math.Max(1, RowHeightPx() / 2), far = 3 * RowHeightPx();
            ListViewItem next = null, last = null;
            for (var d = step; d <= far && next == null; d += step) next = _list.GetItemAt(S(10), y + d);
            if (next == null) return null;
            for (var d = step; d <= far && last == null; d += step) last = _list.GetItemAt(S(10), y - d);
            int top = last == null ? 0 : last.Bounds.Bottom, bottom = next.Bounds.Top;
            return top < y && y < bottom ? new Span { Top = top + border, Bottom = bottom + border } : null;
        }

        private static Span TextLineAt(RichTextBox box, int y)
        {
            if (!box.IsHandleCreated || box.TextLength == 0) return null;
            var line = box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, y)));
            var top = box.GetPositionFromCharIndex(box.GetFirstCharIndexFromLine(line)).Y;
            var next = box.GetFirstCharIndexFromLine(line + 1);
            var bottom = next > 0 ? box.GetPositionFromCharIndex(next).Y : top + LineHeight(box.Font) + 1;
            return top < y && y < bottom ? new Span { Top = top, Bottom = bottom } : null;
        }

        private static Span LabelLineAt(Label label, int y)
        {
            int line = LineHeight(label.Font), lines = Math.Max(1, (label.Height - label.Padding.Vertical) / line);
            if (lines == 1) return new Span { Top = 0, Bottom = label.Height };
            var at = y - label.Padding.Top;
            if (at <= 0 || at >= lines * line || at % line == 0) return null;
            return new Span { Top = label.Padding.Top + at / line * line, Bottom = label.Padding.Top + (at / line + 1) * line };
        }

        /// <summary>The mouse wheel over a closed filter scrolls a short pane. Windows would change the filter.</summary>
        private void WheelOverFilter(object sender, MouseEventArgs e)
        {
            var handled = e as HandledMouseEventArgs;
            if (!_scrolls || handled == null || ((ComboBox)sender).DroppedDown) return;
            handled.Handled = true;
            var at = ((Control)sender).PointToScreen(e.Location);
            SendMessage(_body.Handle, 0x020A /* WM_MOUSEWHEEL */, (IntPtr)(e.Delta << 16), (IntPtr)((at.Y << 16) | (at.X & 0xFFFF)));
        }

        /// <summary>A blank strip over an edge of the scrolled part. The mouse wheel over it scrolls what is under it.</summary>
        private sealed class EdgeCover : Panel
        {
            private readonly Control _under;
            public EdgeCover(Control under) { _under = under; Visible = false; TabStop = false; }

            public void Cover(Rectangle bounds)
            {
                if (bounds.Height > 0 && bounds.Width > 0) { Bounds = bounds; Visible = true; }
                else Visible = false;
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x020A /* WM_MOUSEWHEEL */ && _under.IsHandleCreated) { m.Result = SendMessage(_under.Handle, m.Msg, m.WParam, m.LParam); return; }
                base.WndProc(ref m);
            }
        }

        private void PlaceSplit(Rectangle bounds, int distance, bool fixedDivider)
        {
            _split.IsSplitterFixed = fixedDivider;
            if (_split.Bounds != bounds) _split.Bounds = bounds;
            if (_split.SplitterDistance != distance) _split.SplitterDistance = distance;
        }

        /// <summary>The height of the lines and buttons above the list. <paramref name="tops"/> gets the top of each line.</summary>
        private int HeaderHeight(int width, bool tight, List<int> tops)
        {
            var y = 0;
            foreach (var c in _headerParts)
            {
                if (!c.Visible) continue;
                var flow = c as FlowLayoutPanel;
                var lines = tops == null || flow == null ? null : new List<int>();
                var h = HeaderPartHeight(c, width, tight, lines);
                if (tops != null) { if (lines != null) foreach (var line in lines) tops.Add(y + line); else tops.Add(y); }
                y += h;
            }
            return y;
        }

        private int HeaderPartHeight(Control c, int width, bool tight, List<int> lines)
        {
            var flow = c as FlowLayoutPanel;
            return flow != null ? FlowHeight(flow, width, tight, lines) : c == _tourStrip ? TourStripHeight(width) : c == _progress ? c.Height : LabelHeight(c, width, c == _status ? 2 : 0);
        }

        private void PlaceHeader(int width, Plan plan)
        {
            var y = 0;
            foreach (var c in _headerParts)
            {
                if (!c.Visible) continue;
                var flow = c as FlowLayoutPanel;
                if (flow != null) { y += PlaceFlow(flow, y, width, plan.Tight); continue; }
                var h = HeaderPartHeight(c, width, plan.Tight, null);
                c.SetBounds(0, y, width, h);
                if (c == _tourStrip) foreach (var b in new[] { _tourNext, _tourSkip, _tourDone }) b.Size = ButtonSize(b, width - _tourBar.Padding.Horizontal - b.Margin.Horizontal);
                y += h;
            }
        }

        /// <summary>The least the list gets: three rows, under the first of its headings when it has them.</summary>
        private int RowsNeed() { return RowsHeight(ShortRows) + HeadingHeight(); }

        /// <summary>What the list takes for the five rows it has by default, over the three it always keeps.</summary>
        private int FiveRows() { return RowsHeight(5) - RowsHeight(ShortRows); }

        private int RowsHeight(int rows) { return rows * RowHeightPx() + HeaderPx() + ListChrome(); }

        /// <summary>
        /// The height a flow panel's buttons take at <paramref name="width"/>, wrapped as the panel wraps them, with the ones a
        /// tall or a short pane shows there. <paramref name="lines"/> gets the top of each line of buttons.
        /// </summary>
        private int FlowHeight(FlowLayoutPanel flow, int width, bool tight, List<int> lines)
        {
            int room = width - flow.Padding.Horizontal, x = 0, y = flow.Padding.Top, line = 0;
            foreach (Control c in flow.Controls)
            {
                if (!IsShown(c, tight)) continue;
                var size = FlowSize(c, room);
                int w = size.Width + c.Margin.Horizontal, h = size.Height + c.Margin.Vertical;
                if (x > 0 && x + w > room) { y += line; x = 0; line = 0; }
                if (x == 0 && lines != null) lines.Add(y);
                x += w; line = Math.Max(line, h);
                if (flow.GetFlowBreak(c)) { y += line; x = 0; line = 0; }
            }
            return y + line + flow.Padding.Bottom;
        }

        private Size FlowSize(Control c, int room)
        {
            Pin pin;
            var button = _pins.TryGetValue(c, out pin) ? pin.Here : c as Button;
            return button != null ? ButtonSize(button, room - c.Margin.Horizontal) : c.AutoSize ? c.GetPreferredSize(Size.Empty) : c.Size;
        }

        /// <summary>Sizes a flow panel and the buttons in it, and returns its height.</summary>
        private int PlaceFlow(FlowLayoutPanel flow, int top, int width, bool tight)
        {
            var height = FlowHeight(flow, width, tight, null);
            var room = width - flow.Padding.Horizontal;
            flow.SuspendLayout();
            foreach (Control c in flow.Controls)
                if (c is Button && IsShown(c, tight)) { var size = FlowSize(c, room); if (c.Size != size) c.Size = size; }
            flow.SetBounds(0, top, width, height);
            flow.ResumeLayout(true);
            return height;
        }

        private sealed class TextSize { public string Text; public Font Font; public Size OneLine; }
        private readonly Dictionary<Button, TextSize> _buttonText = new Dictionary<Button, TextSize>();

        /// <summary>One line when it fits, else the full width with the text wrapped: a button never runs past the pane's edge.</summary>
        private Size ButtonSize(Button b, int available)
        {
            const TextFormatFlags Flags = TextFormatFlags.NoPrefix;
            TextSize known;
            if (!_buttonText.TryGetValue(b, out known) || known.Text != b.Text || !ReferenceEquals(known.Font, b.Font))
            {
                var plain = PlainText(b);
                _buttonText[b] = known = new TextSize { Text = b.Text, Font = b.Font, OneLine = TextRenderer.MeasureText(plain, b.Font, Size.Empty, Flags) };
            }
            var size = PaneRows.ButtonSize(known.OneLine, 0, 0, Dpi);
            if (available <= 0 || size.Width <= available) return size;
            var wrapped = TextRenderer.MeasureText(PlainText(b), b.Font, new Size(PaneRows.ButtonTextWidth(available, Dpi), 0), Flags | TextFormatFlags.WordBreak).Height;
            return PaneRows.ButtonSize(known.OneLine, wrapped, available, Dpi);
        }

        private static string PlainText(Button b) { return (b.Text ?? "").Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&"); }

        private static int LineHeight(Font font) { return TextRenderer.MeasureText("Xg", font).Height; }

        /// <summary>Why the AI review failed, short enough for the status line.</summary>
        private string FailureText(Exception error)
        {
            var e = error as FlareAI.Core.Llm.LlmException;
            return e != null && e.Failure == FlareAI.Core.Llm.LlmFailure.ModelDenied && e.Model != null
                ? FlareAI.Core.Llm.LlmErrors.RefusedModel(e.Model, _runner.Routing.TeamSets(e.Model))
                : error.Message;
        }

        /// <summary>The height of a label's wrapped text at <paramref name="width"/> (the status line: at least <paramref name="minLines"/> lines, at most a fifth of the pane).</summary>
        private int LabelHeight(Control label, int width, int minLines)
        {
            var w = width - label.Padding.Horizontal - S(4);
            if (w <= 0) return label.Height;
            var text = string.IsNullOrEmpty(label.Text) ? " " : label.Text;
            var measured = TextRenderer.MeasureText(text, label.Font, new Size(w, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            // A very long status ends with … (full text in its tooltip and for screen readers) so the list keeps its room.
            var max = label == _status && Height > 0 ? Math.Min(Height / 5, label.Font.Height * (Height < S(ShortStatusBelow) ? 2 : 4)) : 0;
            return PaneRows.LabelHeight(measured, label.Font.Height, minLines, max, Dpi) + label.Padding.Vertical;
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
        }

        private void HideWidthTip()
        {
            _widthTipHere = false;
            _widthTip.Visible = false;
            RequestLayout();
            try
            {
                var settings = FlareAI.Core.Settings.PluginSettings.Load();
                if (!settings.PaneWidthTipDismissed) { settings.PaneWidthTipDismissed = true; settings.Save(); }
            }
            catch (Exception ex) { Diagnostics.Log("width tip: save", ex); }
            _list.Focus();
        }

        private bool _draggingSplitter;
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
            LayoutPane();
        }

        private void ToggleDrawer()
        {
            _drawerOpen = !_drawerOpen;
            ApplyDrawer();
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

        /// <summary>The card's parts at one width, top to bottom: heading, what changes, the buttons, why.</summary>
        private sealed class CardPlan
        {
            public FlowLayoutPanel Flow;
            public bool Tight, Whole;
            public int Outer, Width, Height, Head, Diff, Buttons, FirstButtons, Why, Total, DiffTop, ButtonsTop, WhyTop;
            public int ButtonsBottom { get { return ButtonsTop + Buttons; } }
        }

        /// <summary>
        /// The heading (wrapped), what changes (at least two lines), the buttons (wrapped) and why (all of its text, at least
        /// three lines, so it never has a scroll bar of its own). Nothing overlaps, and a card too short for all of it scrolls
        /// as a whole. A <paramref name="height"/> below 0 asks for the card at its full height, which the pane scrolls.
        /// </summary>
        private CardPlan PlanCard(int width, int height, bool tight)
        {
            var plan = CardAt(width, width, height, tight);
            // It will scroll: lay it out beside the scroll bar. Narrower text is never shorter, so it still scrolls then.
            return height < 0 || plan.Total <= height ? plan : CardAt(width, Math.Max(20, width - SystemInformation.VerticalScrollBarWidth), height, tight);
        }

        private CardPlan CardAt(int outer, int width, int height, bool tight)
        {
            var plan = new CardPlan { Flow = CardButtons(), Tight = tight, Whole = height < 0, Outer = outer, Width = width, Head = CardHeadHeight(width) };
            int top = S(6), gap = S(4), diffMin = 2 * _cardDiff.Font.Height + S(8), diffFull = Math.Max(diffMin, S(DiffHeight)), whyMin = 3 * _cardWhy.Font.Height + S(6);
            var ceiling = Math.Min(PaneRows.WhyCeilingMax, S(PaneRows.WhyCeiling));
            var lines = new List<int>();
            plan.Buttons = plan.Flow == null ? 0 : FlowHeight(plan.Flow, width, tight, lines);
            plan.FirstButtons = lines.Count > 1 ? lines[1] : plan.Buttons;
            var whyText = MeasureWhy(width);
            if (height < 0)
            {
                // Nothing in it scrolls by itself, up to a limit that keeps the pane inside what Windows can place.
                diffFull = Math.Max(diffMin, Math.Min(S(2000), DiffLines(width).Last() + S(4)));
                height = top + plan.Head + diffFull + plan.Buttons + whyMin + 3 * gap;
                ceiling = Math.Max(whyMin, ceiling - height - S(2000));
            }
            var parts = PaneRows.CardLayout(height, top, plan.Head, plan.Buttons, diffMin, diffFull, whyMin, whyText, ceiling, gap);
            plan.Diff = parts[0]; plan.Why = parts[1]; plan.Total = parts[2]; plan.Height = Math.Max(height, 0);
            // When it scrolls by itself, its lower edge falls between two lines.
            plan.Diff = WholeDiff(width, plan.Diff);
            // With room, the buttons stay where a line cut in half would have ended.
            if (tight) plan.Total -= parts[0] - plan.Diff;
            plan.DiffTop = top + plan.Head + gap;
            plan.ButtonsTop = plan.DiffTop + (tight ? plan.Diff : parts[0]) + gap;
            plan.WhyTop = plan.Flow == null ? plan.ButtonsTop : plan.ButtonsBottom + gap;
            return plan;
        }

        private void PlaceCard(CardPlan plan)
        {
            _cardWhy.Size = new Size(plan.Width, plan.Why);   // its lines are read below
            var height = plan.Whole ? plan.Total : WholeLines(plan);
            // Its scroll bar comes and goes before its parts are placed, or it would stay beside parts as wide as the card.
            var scrolls = plan.Total > height;
            if (!scrolls && _card.AutoScroll) { _card.AutoScrollPosition = Point.Empty; _card.AutoScrollMinSize = Size.Empty; }
            if (_card.AutoScroll != scrolls) _card.AutoScroll = scrolls;
            var y = _card.AutoScrollPosition.Y;   // 0 or less, when the card is scrolled
            _cardHead.SetBounds(0, y + S(6), plan.Width, plan.Head);
            _cardDiff.SetBounds(0, y + plan.DiffTop, plan.Width, plan.Diff);
            if (plan.Flow != null) PlaceFlow(plan.Flow, y + plan.ButtonsTop, plan.Width, plan.Tight);
            _cardWhy.SetBounds(0, y + plan.WhyTop, plan.Width, plan.Why);
            _card.SetBounds(0, _drawerBar.Height, plan.Outer, height);
            if (!scrolls) return;
            if (_card.AutoScrollMinSize.Height != plan.Total) _card.AutoScrollMinSize = new Size(0, plan.Total);
            if (!_card.VerticalScroll.Visible) _card.PerformLayout();
        }

        /// <summary>The card's height less the line or button its lower edge would cut, when it scrolls.</summary>
        private int WholeLines(CardPlan plan)
        {
            var edge = plan.Height;
            if (plan.Total <= edge) return edge;
            if (edge < S(6) + plan.Head)
            {
                var line = LineHeight(_cardHead.Font);
                return Math.Min(edge, S(6) + Math.Max(0, edge - S(6)) / line * line + 1);   // a line's tails reach a pixel into the next one
            }
            if (edge < plan.DiffTop + plan.Diff) return edge <= plan.DiffTop ? edge : plan.DiffTop + WholeDiff(plan.Width, edge - plan.DiffTop);
            if (plan.Flow != null && edge < plan.ButtonsBottom)
            {
                var lines = new List<int>();
                FlowHeight(plan.Flow, plan.Width, plan.Tight, lines);
                lines.Add(plan.Buttons);
                return Math.Min(edge, plan.ButtonsTop + lines.Where(t => plan.ButtonsTop + t <= edge).DefaultIfEmpty(0).Max());
            }
            return edge <= plan.WhyTop ? edge : plan.WhyTop + WholeText(_cardWhy, edge - plan.WhyTop);
        }

        /// <summary>The height of the lines of what changes that fit whole in <paramref name="height"/>.</summary>
        private int WholeDiff(int width, int height)
        {
            var lines = DiffLines(width);
            return lines.Last() <= height ? height : lines.Where(t => t <= height).DefaultIfEmpty(height).Max();
        }

        /// <summary>The height of the lines of <paramref name="box"/> that fit whole in <paramref name="height"/>.</summary>
        private static int WholeText(RichTextBox box, int height)
        {
            if (!box.IsHandleCreated || box.TextLength == 0) return height;
            var line = box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, height)));
            var top = box.GetPositionFromCharIndex(box.GetFirstCharIndexFromLine(line)).Y;
            // The line after it starts at the edge or above it, or this is the last line and it ends above the edge.
            var next = box.GetFirstCharIndexFromLine(line + 1);
            var bottom = next >= 0 ? box.GetPositionFromCharIndex(next).Y : top + LineHeight(box.Font) + 1;
            return bottom <= height ? height : Math.Max(0, Math.Min(height, top));
        }

        private readonly Dictionary<int, int> _whyHeights = new Dictionary<int, int>();   // by width, until the text changes

        /// <summary>
        /// The why text's full height at width <paramref name="w"/>, read from the box itself (RichEdit's own line metrics, so
        /// italic and bold lines and symbol fallback count). Before the box has a handle, a GDI estimate stands in.
        /// </summary>
        private int MeasureWhy(int w)
        {
            if (_cardWhy.TextLength == 0) return 0;
            int h;
            if (_whyHeights.TryGetValue(w, out h)) return h;
            if (_cardWhy.Width != w) _cardWhy.Width = w;
            h = _cardWhy.ContentHeight();
            if (h > 0)
            {
                if (_whyHeights.Count > 50) _whyHeights.Clear();
                _whyHeights[w] = h;
                return h;
            }
            return TextRenderer.MeasureText(_cardWhy.Text, _cardWhy.Font, new Size(Math.Max(20, w - S(10)), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(8);
        }

        private readonly Dictionary<int, List<int>> _diffLines = new Dictionary<int, List<int>>();   // by width, until the text changes

        /// <summary>The top of each line of what changes at one width, and then the bottom of the last one.</summary>
        private List<int> DiffLines(int width)
        {
            List<int> tops;
            if (_diffLines.TryGetValue(width, out tops)) return tops;
            tops = new List<int>();
            if (!_cardDiff.IsHandleCreated || _cardDiff.TextLength == 0) { tops.Add(0); return tops; }
            // Tall enough to have no scroll bar, and then wrapped again without the room the bar took.
            _cardDiff.Size = new Size(width + 1, S(4000));
            _cardDiff.Size = new Size(width, S(4000));
            var zero = _cardDiff.GetPositionFromCharIndex(0).Y;
            var last = _cardDiff.GetLineFromCharIndex(_cardDiff.TextLength);
            for (var line = 0; line <= last; line++) tops.Add(_cardDiff.GetPositionFromCharIndex(_cardDiff.GetFirstCharIndexFromLine(line)).Y - zero + 1);
            tops.Add(tops[last] + LineHeight(_cardDiff.Font) + 1);
            if (_diffLines.Count > 50) _diffLines.Clear();
            return _diffLines[width] = tops;
        }

        private int CardHeadHeight(int width)
        {
            var text = string.IsNullOrEmpty(_cardHead.Text) ? " " : _cardHead.Text;
            return TextRenderer.MeasureText(text, _cardHead.Font, new Size(Math.Max(20, width - S(4)), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(6);
        }

        /// <summary>Arrow keys and Page Down in the why text: the card scrolls so the caret's line stays in view.</summary>
        private void KeepCaretInView()
        {
            if (_card == null || !_cardWhy.Focused) return;
            var scroller = _card.VerticalScroll.Visible ? (ScrollableControl)_card : _body;
            if (scroller == null || !scroller.VerticalScroll.Visible) return;
            var caret = scroller.PointToClient(_cardWhy.PointToScreen(_cardWhy.GetPositionFromCharIndex(_cardWhy.SelectionStart)));
            var lineBottom = caret.Y + _cardWhy.Font.Height + S(4);
            var scroll = -scroller.AutoScrollPosition.Y;
            if (caret.Y < 0) scroll += caret.Y;
            else if (lineBottom > scroller.ClientSize.Height) scroll += lineBottom - scroller.ClientSize.Height;
            else return;
            scroller.AutoScrollPosition = new Point(0, Math.Max(0, scroll));
        }

        /// <summary>A panel that scrolls: a tall control taking focus (the why text) doesn't scroll it to that control's top.</summary>
        private sealed class CardPanel : Panel
        {
            public Control KeepPlace;
            /// <summary>The pane is being laid out, which decides itself where this is scrolled to.</summary>
            public bool Hold;
            private Control _last;
            protected override Point ScrollToControl(Control activeControl)
            {
                // Windows Forms asks at every layout, not only when a control takes the focus, and for the split container around
                // the one that took it. Only the control with the focus scrolls.
                if (activeControl != null && !activeControl.Focused) return DisplayRectangle.Location;
                var same = activeControl == _last;
                _last = activeControl;
                if (Hold || same) return DisplayRectangle.Location;
                if (activeControl == null) return base.ScrollToControl(activeControl);
                if (activeControl != KeepPlace) return LineOf(activeControl, base.ScrollToControl(activeControl));
                // Part of it on screen: stay put. All of it below or above the fold: bring its top into view.
                var top = PointToClient(activeControl.PointToScreen(Point.Empty)).Y;
                if (top + activeControl.Height > 0 && top < ClientSize.Height) return DisplayRectangle.Location;
                return new Point(DisplayRectangle.X, DisplayRectangle.Y - top);
            }

            /// <summary>Scrolls on until the whole line of buttons the control is in shows, not only the control.</summary>
            private Point LineOf(Control c, Point scrolled)
            {
                if (!(c.Parent is FlowLayoutPanel)) return scrolled;
                int top = c.Top, bottom = c.Bottom;
                foreach (Control other in c.Parent.Controls)
                    if (other.Visible && other.Top < c.Bottom && other.Bottom > c.Top) { top = Math.Min(top, other.Top); bottom = Math.Max(bottom, other.Bottom); }
                var from = PointToClient(c.Parent.PointToScreen(new Point(0, top))).Y + scrolled.Y - DisplayRectangle.Y;
                var to = from + bottom - top;
                if (to > ClientSize.Height) scrolled.Y -= to - ClientSize.Height;
                else if (from < 0) scrolled.Y -= from;
                return scrolled;
            }
        }

        /// <summary>The least a dragged divider leaves the list: its header (wide only), one whole row and the list's own border.</summary>
        private int ListMin() { return RowsHeight(1); }

        /// <summary>The list's border plus a little slack, so rows count as whole inside the client area.</summary>
        private int ListChrome()
        {
            // Not read from the list, which can have a sideways scroll bar left from a pane too narrow for its columns.
            return Math.Max(2 * SystemInformation.Border3DSize.Height, S(4)) + S(4);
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

        private bool _fitting;   // setting a column width can resize the list again

        /// <summary>
        /// One column when the list is narrow, two one-line columns when it is wide. The row height follows (a ListView's
        /// rows take their height from its small image list).
        /// </summary>
        private void PrepareList(int width)
        {
            var wide = PaneRows.TwoColumns(width, Dpi);
            if (wide == _wide) return;
            _wide = wide;
            var old = _list.SmallImageList;
            _list.SmallImageList = new ImageList { ImageSize = new Size(1, Math.Min(256, PaneRows.RowHeight(wide, _list.Font.Height, Dpi))) };
            if (old != null) old.Dispose();
            _list.HeaderStyle = wide ? ColumnHeaderStyle.Nonclickable : ColumnHeaderStyle.None;
            if (_list.Groups.Count == 0 || !_list.IsHandleCreated) return;
            // Windows leaves a gap as tall as the column header above the first heading until it lays the view out from the start.
            const int SetView = 0x108E /* LVM_SETVIEW */;
            SendMessage(_list.Handle, SetView, (IntPtr)3 /* LV_VIEW_LIST */, IntPtr.Zero);
            SendMessage(_list.Handle, SetView, (IntPtr)1 /* LV_VIEW_DETAILS */, IntPtr.Zero);
        }

        /// <summary>
        /// Makes the columns narrow enough for the list's scroll bar before it comes. Columns too wide when it does bring a sideways
        /// scroll bar, which Windows keeps after they fit again.
        /// </summary>
        private void MakeRoomForScrollBar(int width)
        {
            FitColumns(width - 2 * SystemInformation.Border3DSize.Width - SystemInformation.VerticalScrollBarWidth);
        }

        private void FitColumns(int client)
        {
            if (_fitting || _wide == null) return;
            _fitting = true;
            try
            {
                var w = Math.Max(S(40), client - 4);
                var first = _wide == true ? w * 62 / 100 : w;
                if (_list.Columns[0].Width != first) _list.Columns[0].Width = first;
                if (_list.Columns[1].Width != w - first) _list.Columns[1].Width = w - first;
                _list.Invalidate();
            }
            finally { _fitting = false; }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Rect r);

        private int ColumnHeaderHeight()
        {
            if (_wide != true) return 0;
            Rect r;
            var header = SendMessage(_list.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero);
            return header != IntPtr.Zero && GetWindowRect(header, out r) ? r.Bottom - r.Top : HeaderPx();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetScrollPos(IntPtr window, int bar);

        /// <summary>How far down the list's first row starts when the list is at its top, under the column header.</summary>
        private int HeadingHeight()
        {
            if (_list.Groups.Count == 0 || _list.Items.Count == 0) return 0;
            return Math.Max(0, _list.Items[0].Bounds.Top + GetScrollPos(_list.Handle, 1 /* SB_VERT */) - ColumnHeaderHeight());
        }

        /// <summary>The list's height less the row or heading its lower edge would cut, when it has more than fits.</summary>
        private int WholeRows(int height)
        {
            var count = _list.Items.Count;
            if (count == 0) return height;
            int row = RowHeightPx(), frame = ColumnHeaderHeight() + 2 * SystemInformation.Border3DSize.Height;
            if (_list.Groups.Count == 0)
                return frame + count * row <= height || height < frame + row ? height : frame + (height - frame) / row * row;
            // Under headings the rows aren't evenly spaced. The heading of the first row that doesn't fit shows when it fits.
            int scrolled = GetScrollPos(_list.Handle, 1), border = 2 * SystemInformation.Border3DSize.Height, whole = 0;
            for (var i = 0; i < count; i++)
            {
                var bounds = _list.Items[i].Bounds;
                int top = bounds.Top + scrolled + border, bottom = bounds.Bottom + scrolled + border;
                if (bottom > height) return whole == 0 ? height : top <= height ? top : Math.Min(height, whole + S(4));
                whole = bottom;
            }
            return height;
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
            SetShown(_ignoredBtn, n > 0);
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
            SetShown(_exemptions, n > 0);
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
            return new { id = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), title = Title, topic = TopicPath, status = _status.Text, guideLine = _guideLine.Visible ? _guideLine.Text : null, reviewing = _reviewing, rulesOnly = _rulesOnly, rows, card = E2ECard(), tab, tabs = tabCaptions, walk = E2EWalk(), filter = new { level = _levelBox.Text, source = _sourceBox.Text } };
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
        internal void E2ESetDrawerHeight(int px) { _drawerWriterLogical = PaneRows.Logical(px, Dpi); LayoutPane(); }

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
            _showFailed = false;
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
            _worker.ProgressChanged += (s, e) => ShowFound("Lint topic", () =>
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
            });
            _worker.RunWorkerCompleted += (s, e) => ShowLinted("Lint topic", e.Error, () =>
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
            });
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

        /// <summary>The status line when a lint's results couldn't be shown.</summary>
        internal const string NotShown = "House Style couldn't finish showing the issues. Click Lint Again.";

        private void StartProject()
        {
            _status.Text = "Linting " + Plural.Of(_files.Count, "file") + "…";
            _worker.DoWork += (s, e) => { _requestNote = _session.CheckRequests(); GuideUpdates.Refresh(Team.Current); e.Result = _runner.LintFiles(_files, (done, total) => _worker.ReportProgress(done * 100 / Math.Max(1, total), done + " of " + total)); };
            _worker.ProgressChanged += (s, e) => { if (!IsDisposed) _status.Text = "Linting " + e.UserState + " files…"; };
            _worker.RunWorkerCompleted += (s, e) => ShowLinted("Lint project", e.Error, () =>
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
            });
            _worker.RunWorkerAsync();
        }

        /// <summary>
        /// Shows issues a lint found. Windows Forms calls this from Flare's message loop, where an error that gets out is shown
        /// by Flare as its own. After an error the list can't be trusted, so the lint is stopped and the rest isn't shown.
        /// </summary>
        private void ShowFound(string what, Action show)
        {
            if (_showFailed) return;
            try { show(); }
            catch (Exception ex)
            {
                _showFailed = true;
                Diagnostics.Log(what + ": showing the issues", ex);
                if (_worker.IsBusy) _worker.CancelAsync();
                if (!IsDisposed) ErrorReporter.Background(this, "House Style couldn't show the issues it found.", ex);
            }
        }

        /// <summary>The end of a lint: what it found, or that it couldn't be shown (the pane never stays at "Linting…").</summary>
        private void ShowLinted(string what, Exception error, Action show)
        {
            if (_showFailed && error != null) Diagnostics.Log(what, error);   // show would have logged it
            ShowFound(what, show);
            if (!_showFailed || IsDisposed) return;
            _reviewing = false; _progress.Visible = false; _stop.Visible = false;
            try { UpdateButtons(); } catch (Exception ex) { Diagnostics.Log(what + ": buttons", ex); }
            _recheck.Enabled = true;
            _status.Text = NotShown;
            _cost.Text = AiCost.Session();   // calls under way when it failed
            try { ShowRequestNote(); } catch (Exception ex) { Diagnostics.Log(what + ": request notice", ex); }   // told once, so not lost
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
            MakeRoomForScrollBar(_list.Width);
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
            finally { _list.EndUpdate(); FitColumns(_list.ClientSize.Width); }   // never leave the list frozen (it would look empty)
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
            MakeRoomForScrollBar(_list.Width);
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
            finally { _list.EndUpdate(); FitColumns(_list.ClientSize.Width); }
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
            if (!many && result.Skipped.Count == 0 && result.Failed.Count == 0 && result.UnsavedFiles == 0) return;
            var text = result.Report().Replace("\r\n", "\n").Replace("\n", "\r\n");
            _result.Text = text;
            _resultHeight = Math.Min(140, 18 * (text.Split('\n').Length + 1));
            _result.Visible = true;
            RequestLayout();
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
            if (form != null) GettingStarted.Note(form, FirstTimeNote.FirstAiRewrite, true);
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
            SetShown(_changeAll, sameRule > 1);   // only when there is more than one of this issue (a narrow pane has no room for a dead button)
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
                _acceptAll.Enabled = auto > 0 && !busy && !_showFailed;   // never issues the writer may not have seen
                _bulk.Visible = false;
            }
            else
            {
                var mech = _session.FixAllCandidates().Count;
                _acceptAll.Text = "Fix All (" + mech + ")";
                _acceptAll.Enabled = mech > 0 && !_showFailed;
            }
            var exact = _session.WriteAllCandidates().Count;
            _bulk.Text = "Change All Issues (" + exact + ")";
            _bulk.Enabled = exact > 0 && _files == null && !_showFailed;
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
            RequestLayout();   // the selection, the card's text or a button's label changed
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

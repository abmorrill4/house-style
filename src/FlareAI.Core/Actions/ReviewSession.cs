using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Xml;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;

namespace FlareAI.Core.Actions
{
    /// <summary>What the writer did in the pane, for the guided first lint and the checklist.</summary>
    public enum ReviewEvent
    {
        /// <summary>An issue was changed in a document (one or many, by any Change command).</summary>
        Changed,
        /// <summary>A change was undone in the editor and its issue is live again.</summary>
        Undone,
        /// <summary>A rule was disabled, or a request to change it went to the owners.</summary>
        RuleDisabled
    }

    /// <summary>What <see cref="ReviewSession.Accept"/> did, so the view can run the flows that need its own dialogs.</summary>
    public enum AcceptOutcome
    {
        /// <summary>Nothing selected, or it is already applied.</summary>
        None,
        /// <summary>The text changed since the check; the status says to check the paragraph again.</summary>
        Stale,
        /// <summary>A variable or manual fix: the text is selected in the editor and the status says what to do.</summary>
        WentTo,
        /// <summary>Needs a rewrite of the paragraph: the view runs the rewrite (see <see cref="ReviewSession.RewriteTarget"/>).</summary>
        Rewrite,
        /// <summary>An image without alt text: the view runs the alt-text flow (see <see cref="ReviewSession.AltTextApplied"/>).</summary>
        AltText,
        /// <summary>The author said no to changing a shared snippet.</summary>
        Declined,
        /// <summary>Written as a tracked change; the next suggestion is selected.</summary>
        Applied,
        /// <summary>Tried, but nothing was written (the status says why).</summary>
        NotApplied
    }

    /// <summary>
    /// The review pane's decisions, without the pane: the list of suggestions in reading order, which one is selected, and
    /// what Apply, Apply all fixes, Write all as tracked changes, Reject, Skip, Edit, Turn off this rule and Go to do to the
    /// topic, its snippets, the feedback log and the style guide. The Flare pane renders it and forwards clicks; tests drive
    /// it directly. No WinForms or Flare types.
    /// </summary>
    public sealed class ReviewSession
    {
        private readonly ActionRunner _runner;
        private readonly IDocumentAdapter _doc;
        private readonly IReviewHost _host;
        private readonly Dismissals _dismissed;
        private readonly bool _project;
        private readonly List<StyleFinding> _findings = new List<StyleFinding>();
        /// <summary>Rejected suggestions, kept aside (one per <see cref="Dismissals"/> key) so the writer can see and restore them.</summary>
        private readonly List<StyleFinding> _ignored = new List<StyleFinding>();
        private readonly Dictionary<string, int> _usage = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Other files this session wrote fixes in that stayed open in the editor (their undo history is there).</summary>
        private readonly Dictionary<string, IDocumentAdapter> _writtenIn = new Dictionary<string, IDocumentAdapter>(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _ignoredAi;
        private List<KeyValuePair<string, string>> _ignoredAiTexts;
        private ExemptionList _exemptions;
        private sealed class HiddenText { public string[] Parts; public int Count; }
        /// <summary>The exempt findings a lint hid, by identity (topic, rule, text, context): where each came from and how many.</summary>
        private readonly Dictionary<string, HiddenText> _exemptIdentities = new Dictionary<string, HiddenText>(StringComparer.Ordinal);
        private long _exemptStamp = -1;
        private bool _hadAdds, _relint;
        private HashSet<string> _requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _skippedRules = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _walkedRules = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _collapsedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The project or topic the current lint covers, while its remembered rule is still to be looked for; null once found.</summary>
        private string _rememberScope;
        /// <summary>A walk wrote the remembered rule during the lint that is running, so the next lint must not drop it.</summary>
        private bool _walkWritten;
        private string _status;
        private List<StyleFinding> _walk;
        private bool _watching, _offThreadLogged;
        private int _uiThread, _pendingMarked, _pendingReopened;

        /// <param name="topic">The checked topic (in a project report: the topic that was active).</param>
        /// <param name="dismissed">Where rejected suggestions are remembered.</param>
        /// <param name="projectReport">True for a project-wide check: findings are grouped by file, and files opened for a batch are saved and closed.</param>
        public ReviewSession(ActionRunner runner, IDocumentAdapter topic, IReviewHost host, Dismissals dismissed, bool projectReport)
        {
            _runner = runner; _doc = topic; _host = host; _dismissed = dismissed; _project = projectReport;
        }

        // ---- seams (defaults are the real stores; tests replace them) ---------------------------

        /// <summary>The team context in effect.</summary>
        public Func<Team> CurrentTeam { get; set; } = () => Team.Current;
        /// <summary>Records a decision (finding, topic path, decision, reason); returns the file it couldn't write, or null.</summary>
        public Func<StyleFinding, string, string, string, string> RecordFeedback { get; set; } = FeedbackLog.Record;
        /// <summary>Sets a rule in the team's (or the writer's own) guide; returns the file written.</summary>
        public Func<Team, string, string, string, string> SetGuideRule { get; set; } = GuideOverrides.Set;
        /// <summary>Sets a rule for the project of a path (path, finding, setting, reason, by).</summary>
        public Action<string, StyleFinding, string, string, string> SetProjectRule { get; set; } = ProjectRules.Ignore;
        /// <summary>The project overrides file for a path, or null.</summary>
        public Func<string, string> ProjectOverridesPath { get; set; } = ProjectRules.OverridesPath;
        /// <summary>The AI rule names a project ignores.</summary>
        public Func<string, HashSet<string>> IgnoredAiRules { get; set; } = ProjectRules.IgnoredAiRules;
        public Func<string, List<KeyValuePair<string, string>>> IgnoredAiTexts { get; set; } = ProjectRules.IgnoredAiTexts;
        /// <summary>Why a file can't be written, or null.</summary>
        public Func<string, string> WhyNotWritable { get; set; } = BatchPlan.WhyNotWritable;
        /// <summary>How many topics use a snippet.</summary>
        public Func<string, int> SnippetUsage { get; set; } = ActionRunner.SnippetUsage;
        /// <summary>
        /// The document at a path when it is open in the editor, with its current DOM, without opening or activating it;
        /// null when it isn't open. Used to notice that a fix written in another file was undone there (Ctrl+Z). Null: the
        /// documents this session wrote in are asked directly.
        /// </summary>
        public Func<string, IDocumentAdapter> OpenedDocument { get; set; }
        /// <summary>Sends a request to the owners; returns why it only reached the outbox, or null when it was delivered.</summary>
        public Func<Team, GuideRequest, string> SendRequest { get; set; } = (team, r) => { string problem; GuideRequests.Send(team, r, out problem); return problem; };
        /// <summary>The writer's request check (outcomes, approved project exceptions, rules still waiting).</summary>
        public Func<Team, RequestCheck> SyncRequests { get; set; } = GuideRequests.Check;
        /// <summary>
        /// Runs a batch that is ready to write. The default writes every file at once; the pane steps it file by file
        /// between messages, with progress and Stop.
        /// </summary>
        public Action<BatchRun> RunBatch { get; set; } = run => run.RunToEnd();
        /// <summary>True while the pane showing this session is the one on screen. Null means always (tests).</summary>
        public Func<bool> IsShown { get; set; }
        /// <summary>The review view prefs file (where the rule walked last is remembered). Tests point it at a temp folder.</summary>
        public string PrefsPath { get; set; } = ReviewWalkPrefs.DefaultPath;

        // ---- state the view reads ---------------------------------------------------------------

        /// <summary>The suggestions, in reading order (by file in a project report).</summary>
        public ReadOnlyCollection<StyleFinding> Findings { get { return _findings.AsReadOnly(); } }

        /// <summary>The suggestions the writer ignored (rejected or dismissed earlier), kept out of <see cref="Findings"/>.</summary>
        public ReadOnlyCollection<StyleFinding> Ignored { get { return _ignored.AsReadOnly(); } }

        public IDocumentAdapter Topic { get { return _doc; } }
        public bool IsProjectReport { get { return _project; } }

        /// <summary>The selected suggestion, or null. The view keeps it in step with its list.</summary>
        public StyleFinding Current { get; set; }

        /// <summary>The last status line the session wrote.</summary>
        public string Status
        {
            get { return _status; }
            private set { _status = value; var h = StatusChanged; if (h != null) h(value); }
        }

        /// <summary>The list changed (added, applied, removed, re-sorted): redraw it, keeping <see cref="Current"/> selected.</summary>
        public event Action ListChanged;
        /// <summary>The ignored list changed (a suggestion was ignored, or dropped with its topic or file): redraw it.</summary>
        public event Action IgnoredChanged;
        /// <summary>The session moved the selection (null clears it).</summary>
        public event Action<StyleFinding> SelectRequested;
        public event Action<string> StatusChanged;
        /// <summary>A batch finished: the per-file outcome, for the pane to show when it has more to say than the status line.</summary>
        public event Action<BatchResult> BatchReported;
        /// <summary>Something the writer did that the guided first lint and the getting-started checklist follow.</summary>
        public event Action<ReviewEvent> Happened;

        /// <summary>The topic's empty state.</summary>
        public const string NoIssuesInTopic = "No issues found in this topic.";
        /// <summary>Status after one ignored issue came back.</summary>
        public const string RestoredOneText = "Restored. The issue is back in the list.";
        /// <summary>Status after several ignored issues came back.</summary>
        public static string RestoredManyText(int n) { return "Restored " + n + " issues. They are back in the list."; }
        /// <summary>Status when the restore could not be saved: the issue is back for now only.</summary>
        public const string SaveFailedText = "Restored for now. House Style couldn't save this, so it may be hidden again next time.";
        private const string TextChanged = "The text changed. Lint the paragraph again.";

        private static string SkipReason(TextView view) { return view == TextView.TextEditor ? "open in the Text Editor" : "open in the Internal Text Editor"; }

        /// <summary>How an issue's file is open, without opening it: not as text when it isn't open.</summary>
        private TextView ViewOf(StyleFinding f)
        {
            var doc = f.DocumentPath == null ? _doc : OpenedDocument == null ? null : OpenedDocument(f.DocumentPath);
            return doc == null ? TextView.None : doc.TextView;
        }
        private const string UndoneBack = "The change was undone. The issue is back.";

        private void Raise(ReviewEvent e)
        {
            var h = Happened;
            if (h == null) return;
            try { h(e); } catch (Exception ex) { Diagnostics.Log("review event " + e, ex); }
        }

        /// <summary>Parks a rejected suggestion in <see cref="Ignored"/>, once per dismissal key.</summary>
        private void Park(StyleFinding f, string topicPath)
        {
            var key = Dismissals.Key(f, topicPath);
            if (_ignored.Exists(m => Dismissals.Key(m, topicPath) == key)) return;
            _ignored.Add(f);
            RaiseIgnored();
        }

        /// <summary>Drops the ignored suggestions that match, and tells the view when any went.</summary>
        private void DropIgnored(Predicate<StyleFinding> gone)
        {
            if (_ignored.RemoveAll(gone) > 0) RaiseIgnored();
        }

        private void RaiseIgnored()
        {
            var h = IgnoredChanged;
            if (h != null) h();
        }

        // ---- the list ---------------------------------------------------------------------------

        /// <summary>Forgets every suggestion (a new check starts).</summary>
        public void Clear()
        {
            // The last lint ended without the rule walked there: its memory is out of date, so it goes.
            var protect = _walkWritten;
            _walkWritten = false;
            if (!protect && _rememberScope != null && RememberedRule == null) ForgetWalkIn(_rememberScope);
            _rememberScope = RememberScope();
            RememberedRule = null;
            _relint = _hadAdds;   // a second check in this session (Lint Again): see AdoptFromPeer
            _findings.Clear();
            DropIgnored(f => true);
            _skippedRules.Clear();
            _walkedRules.Clear();
            _collapsedFiles.Clear();
            FocusRule = null;
            _walk = null;
            WalkFinished = false;
            Current = null;
            _exemptIdentities.Clear();
            RefreshExemptions();
        }

        /// <summary>Adds suggestions, leaving out rejected ones, exempt text and AI rules the project ignores, and labels them by guide section.</summary>
        public void Add(IEnumerable<StyleFinding> found)
        {
            var ignoredAi = IgnoredAi();
            if (_exemptions == null) RefreshExemptions();
            var added = new List<StyleFinding>();
            foreach (var f in _runner.Settle(new List<StyleFinding>(found)))
            {
                if (_dismissed != null && _dismissed.IsDismissed(f, _doc.SourcePath)) { Park(f, _doc.SourcePath); continue; }
                var key = ExemptRuleKey(f);
                var topic = key == null ? null : Exemptions.TopicPathFor(f.DocumentPath ?? _doc.SourcePath);
                if (topic != null && Exemptions.Covers(_exemptions, topic, key, f.Excerpt, f.Before ?? ""))
                {
                    HiddenText hidden; var hid = ExemptIdentity(topic, key, f);
                    if (!_exemptIdentities.TryGetValue(hid, out hidden)) _exemptIdentities[hid] = hidden = new HiddenText { Parts = new[] { topic, key, f.Excerpt, f.Before ?? "" } };
                    hidden.Count++;
                    continue;
                }
                if (f.Layer == "ai" && ignoredAi.Contains(f.Rule ?? "")) continue;
                if (ProjectRules.IsIgnoredAiTopic(IgnoredAiText(), f)) continue;
                if (f.Layer != "ai" && f.RuleSection == null)
                {
                    var rule = _runner.RuleFor(f.RuleId);   // company/project table rules: label by guide section
                    if (rule != null) f.RuleSection = rule.Section;
                }
                if (f.RuleText == null && f.RuleId != null)
                {
                    var cited = _runner.RuleFor(f.RuleId);   // its wording now: feedback records a fingerprint of it
                    if (cited != null) f.RuleText = cited.Text;
                }
                if (_requested.Contains(StructureCheck.IdOf(f.RuleId ?? f.Rule ?? ""))) f.RequestSent = true;   // still visible while the owners decide
                if (!string.IsNullOrEmpty(f.Excerpt) && _findings.Exists(m => m.MarkedFixed && !string.IsNullOrEmpty(m.Excerpt) &&
                        m.RuleId == f.RuleId && m.DocumentPath == f.DocumentPath && HandFixes.ContextKey(m) == HandFixes.ContextKey(f))) continue;
                _findings.Add(f);
                added.Add(f);
            }
            var addDoms = new Dictionary<string, XmlDocument>(StringComparer.OrdinalIgnoreCase);
            var addTexts = new ScopeTexts();
            foreach (var f in added)
            {
                if (f.SeenInBody != -1) continue;
                try { Record(f, DomOf(f, addDoms), addTexts); }
                catch (Exception ex) { Diagnostics.Log("record baseline: " + (f.DocumentPath ?? "") + " " + ex.GetType().Name); }
            }
            AdoptFromPeer(added);
            if (added.Count > 0) _hadAdds = true;
            Sort();
            if (_rememberScope != null && RememberedRule == null) RememberFromLint();
        }

        /// <summary>
        /// The project a project check covers, or else the topic: the scope the walk memory is kept for. Null when there is no
        /// path (or it can't be resolved), so nothing is remembered.
        /// </summary>
        private string RememberScope()
        {
            var path = _doc == null ? null : _doc.SourcePath;
            if (string.IsNullOrEmpty(path)) return null;
            try { return ReviewWalkPrefs.ScopeOf(_project ? StyleEngine.FlareProjectRoot(path) ?? path : path); }
            catch (Exception ex) { Diagnostics.Log("review scope", ex); return null; }
        }

        /// <summary>After a new lint, while the rule walked last is still open here: names it in the status. Nothing is started.</summary>
        private void RememberFromLint()
        {
            var rule = ReviewWalkPrefs.Load(PrefsPath).RuleIn(_rememberScope, Backlog());
            if (rule == null) return;
            RememberedRule = rule;
            Status = "Last time you were on " + rule.Title + ". Press Enter to review it again.";
        }

        /// <summary>Drops the remembered walk when it is in <paramref name="scope"/>; other scopes are left alone.</summary>
        private void ForgetWalkIn(string scope)
        {
            var prefs = ReviewWalkPrefs.Load(PrefsPath);
            if (prefs.Walk == null || !string.Equals(prefs.Walk.Scope, scope, StringComparison.Ordinal)) return;
            prefs.Walk = null;
            prefs.TrySave(PrefsPath);
        }

        /// <summary>Writes the rule walked last for this project or topic. A key the prefs can't hold is not written.</summary>
        private void RememberWalk(string key)
        {
            var scope = RememberScope();
            if (scope == null || !ReviewWalkPrefs.IsValidKey(key)) return;
            var prefs = ReviewWalkPrefs.Load(PrefsPath);
            prefs.Walk = new ReviewWalkPrefs.RememberedWalk { Scope = scope, RuleKey = key };
            prefs.TrySave(PrefsPath);
            _walkWritten = true;
        }

        /// <summary>
        /// Live check: replaces the topic's style-rule and structure findings with fresh ones (the author typed); AI findings
        /// stay, and any whose text changed show as stale. Not in a project report.
        /// </summary>
        public void RefreshLint(List<StyleFinding> lint)
        {
            if (_project) return;
            RecheckApplied();   // an undone fix is live again, so the fresh lint below replaces it instead of duplicating it
            _findings.RemoveAll(f => f.Source != "ai" && f.DocumentPath == null && !f.IsFixed);
            DropIgnored(f => f.Source != "ai" && f.DocumentPath == null && !f.IsFixed);   // the fresh lint parks them again, once
            var own = Exemptions.TopicPathFor(_doc.SourcePath);
            if (own != null) foreach (var id in _exemptIdentities.Keys.Where(k => k.StartsWith(own.ToLowerInvariant() + "|", StringComparison.Ordinal)).ToList()) _exemptIdentities.Remove(id);
            RefreshExemptions();
            Add(lint);
        }

        /// <summary>Lint Project: drops the suggestions in files the project now leaves out (<see cref="LintExclusions"/>).</summary>
        public void RemoveFiles(Func<string, bool> excluded)
        {
            _findings.RemoveAll(f => f.DocumentPath != null && excluded(f.DocumentPath));
            DropIgnored(f => f.DocumentPath != null && excluded(f.DocumentPath));
            if (Current != null && !_findings.Contains(Current)) Current = null;
            Sort();
        }

        /// <summary>Re-sorts into reading order (which also marks suggestions whose text is gone as stale) and tells the view.</summary>
        public void Sort()
        {
            if (!_project) ReviewOrder.Annotate(_doc.Document, _findings);
            _findings.Sort((a, b) => _project
                ? string.Compare(a.DocumentPath, b.DocumentPath, StringComparison.OrdinalIgnoreCase)
                : a.Order.CompareTo(b.Order));
            var h = ListChanged;
            if (h != null) h();
            SyncPeer();
        }

        // ---- one state per issue across the This Topic and Project tabs ---------------------------

        /// <summary>The other tab's session (This Topic when this is Project, and the other way round), or null.</summary>
        public ReviewSession Peer { get; set; }
        private bool _syncing;

        private static int StateOf(StyleFinding f)
        {
            return (f.IsFixed ? 1 : 0) | (f.FixedByEdit ? 2 : 0) | (f.MarkedFixed ? 4 : 0) | (f.IsExempt ? 8 : 0);
        }

        private static void CopyState(StyleFinding from, StyleFinding to)
        {
            to.IsFixed = from.IsFixed; to.FixedByEdit = from.FixedByEdit; to.MarkedFixed = from.MarkedFixed; to.IsExempt = from.IsExempt;
            if (from.IsFixed) { to.IsStale = false; to.ContextChanged = false; }
            // A fix the other tab wrote is checked here too, so undoing it in the editor reopens this row as well.
            to.Written = from.IsFixed && !from.FixedByEdit && !from.MarkedFixed && !from.IsExempt && from.Written;
            to.SyncedState = from.SyncedState = StateOf(from);
        }

        /// <summary>The same issue in a session's list: same file, rule and flagged text with its surroundings.</summary>
        private bool Matches(StyleFinding mine, ReviewSession other, StyleFinding theirs)
        {
            if (string.IsNullOrEmpty(mine.Excerpt) || mine.Source == "ai" || theirs.Source == "ai") return false;
            return (mine.RuleId ?? mine.Rule) == (theirs.RuleId ?? theirs.Rule) && HandFixes.ContextKey(mine) == HandFixes.ContextKey(theirs)
                   && HandFixes.SamePath(FilePathOf(mine), other.FilePathOf(theirs));
        }

        /// <summary>Carries rows whose state changed here to the matching rows of the other tab, one row for each.</summary>
        private void SyncPeer()
        {
            var other = Peer;
            if (other == null || _syncing || other == this) return;
            _syncing = true;
            try
            {
                var changed = false;
                foreach (var f in _findings.ToArray())
                {
                    var state = StateOf(f);
                    if (f.SyncedState == state) continue;
                    f.SyncedState = state;
                    var m = other._findings.Find(x => StateOf(x) != state && other.Matches(x, this, f));
                    if (m == null) continue;
                    CopyState(f, m);
                    changed = true;
                }
                if (changed) other.PeerChanged();
            }
            catch (Exception ex) { Diagnostics.Log("sync tabs", ex); }
            finally { _syncing = false; }
        }

        private void PeerChanged()
        {
            Sort();
            if (_findings.Count > 0) Status = Summary();
        }

        /// <summary>
        /// The first check in this session takes the Marked as Fixed state of the same issue in the other tab, so a row has one
        /// state in both. A Change or typed fix is not carried to a row a fresh lint just found, because that row's text is still in
        /// the topic. Lint Again is the writer starting over: the new rows are open and the other tab's marks on the same issues
        /// are cleared with them, so a cleared mark is not brought back.
        /// </summary>
        private void AdoptFromPeer(List<StyleFinding> added)
        {
            var other = Peer;
            if (other == null) return;
            var claimed = new HashSet<StyleFinding>();
            foreach (var f in added)
            {
                var m = other._findings.Find(x => x.IsFixed && x.MarkedFixed && !x.IsExempt && !claimed.Contains(x) && other.Matches(x, this, f));
                if (m == null) { f.SyncedState = StateOf(f); continue; }
                claimed.Add(m);
                if (_relint) { f.SyncedState = StateOf(m); continue; }   // this row is open and the other is marked: the next sync opens it there
                f.IsFixed = m.IsFixed; f.FixedByEdit = m.FixedByEdit; f.MarkedFixed = m.MarkedFixed; f.IsExempt = m.IsExempt;
                f.SyncedState = StateOf(f);
            }
        }

        /// <summary>Suggestions not yet applied whose text is still there.</summary>
        public List<StyleFinding> Open() { return _findings.FindAll(f => !f.IsFixed && !f.IsStale); }

        private ReviewFilter _filter = ReviewFilter.All;

        /// <summary>Which open issues the list shows (level and source). Counts on the tabs and the editor markers ignore it.</summary>
        public ReviewFilter Filter
        {
            get { return _filter; }
            set
            {
                _filter = value ?? ReviewFilter.All;
                if (Current != null && !_filter.Shows(Current)) Current = null;
                var h = ListChanged;
                if (h != null) h();
                if (_findings.Count > 0) Status = Summary();   // "Showing n of m issues" follows the filter; before a lint there is nothing to count
            }
        }

        /// <summary>Open issues the <see cref="Filter"/> shows.</summary>
        public List<StyleFinding> Visible() { return _findings.FindAll(f => !f.IsFixed && !f.IsStale && Filter.Shows(f)); }

        /// <summary>The key a file's issues are collapsed under (the list's file headings use the same one).</summary>
        public static string FileKey(StyleFinding f) { return f.DocumentPath ?? ""; }

        /// <summary>True when the By file view hides this file's issue rows.</summary>
        public bool IsCollapsed(string key) { return _collapsedFiles.Contains(key ?? ""); }

        /// <summary>Collapses or expands a file in the By file view. Only hides rows: no issue, count or selection rule changes.</summary>
        public void SetCollapsed(string key, bool collapsed)
        {
            key = key ?? "";
            var changed = collapsed ? _collapsedFiles.Add(key) : _collapsedFiles.Remove(key);
            if (!changed) return;
            var h = ListChanged;
            if (h != null) h();
        }

        /// <summary>Open proposals in the topic itself (not in snippets), for the editor markers.</summary>
        public List<StyleFinding> OpenTopicFindings() { return _findings.FindAll(f => !f.IsFixed && !f.IsStale && f.DocumentPath == null); }

        /// <summary>What "Apply all fixes" would apply: exact rule fixes in the topic (in a project report: everywhere).</summary>
        public List<StyleFinding> FixAllCandidates()
        {
            return _findings.FindAll(f => Filter.Shows(f) && f.CanFix && f.Kind == "mechanical" && (f.DocumentPath == null || _project));
        }

        /// <summary>What "Write all as tracked changes" would write: every exact suggestion in the topic.</summary>
        public List<StyleFinding> WriteAllCandidates()
        {
            return _findings.FindAll(f => Filter.Shows(f) && f.CanFix && (f.Kind == "mechanical" || f.Kind == "wording") && f.DocumentPath == null);
        }

        /// <summary>
        /// "5 issues in 2 sections. 2 Auto-fix, 3 Needs you." for a topic (the card's issue types); for a project check, the backlog
        /// line ("117 suggestions in 42 files. 63 can be fixed automatically across 9 rules.").
        /// </summary>
        public string Summary()
        {
            var all = Open();
            // A change took their words, or the text around them changed: what is left of them shows only in a new lint.
            var changed = all.Count > 0 ? 0 : _findings.Count(f => f.IsStale && !f.IsFixed);
            if (changed > 0) return (changed == 1 ? "1 issue" : changed + " issues") + " may be left. Click Lint Again to check.";
            if (_project) return BacklogSummary();
            if (all.Count == 0) return NoIssuesInTopic;
            var open = Visible();
            if (open.Count == 0) return "No issues match these filters.";
            int fixes = 0, needsYou = 0;
            var sections = new HashSet<string>();
            foreach (var f in open)
            {
                sections.Add(f.Section ?? "");
                if (f.Kind == "mechanical") fixes++; else needsYou++;
            }
            var parts = new List<string>();
            if (fixes > 0) parts.Add(fixes + " Auto-fix");
            if (needsYou > 0) parts.Add(needsYou + " Needs you");
            var count = Filter.IsAll ? Plural.Of(open.Count, "issue") : "Showing " + open.Count + " of " + all.Count + " issues";
            return count + (sections.Count > 1 ? " in " + sections.Count + " sections" : "") + ". "
                   + Cap(string.Join(", ", parts.ToArray())) + ".";
        }

        /// <summary>How many topics use a snippet (asked once per path).</summary>
        public int SnippetUses(string path)
        {
            int uses;
            if (!_usage.TryGetValue(path, out uses)) _usage[path] = uses = SnippetUsage(path);
            return uses;
        }

        /// <summary>The use count if it is already known (the list's group headings don't scan the project).</summary>
        public bool KnownSnippetUses(string path, out int uses) { return _usage.TryGetValue(path, out uses); }

        /// <summary>Counts snippet uses ahead of time, off the UI thread, for the findings that live in snippets.</summary>
        public void PrimeSnippetUses(IEnumerable<StyleFinding> found)
        {
            foreach (var f in found)
                if (f.DocumentPath != null && !_usage.ContainsKey(f.DocumentPath)) _usage[f.DocumentPath] = SnippetUsage(f.DocumentPath);
        }

        // ---- selection --------------------------------------------------------------------------

        /// <summary>The author selected a row: a suggestion in the topic is selected in the editor too (quietly).</summary>
        public void OnSelected(StyleFinding f)
        {
            if (f != null && f.IsFixed) RecheckApplied();
            Current = f != null && Filter.Shows(f) ? f : null;   // a hidden issue is never the current one
            if (Current != null && Current.DocumentPath == null) GoTo(Current, false);
        }

        /// <summary>
        /// Selects a suggestion (null clears the selection). A suggestion the filter hides selects nothing. In a project walk
        /// the suggestion's file is opened with its words selected; a file that can't be opened is reported and the walk
        /// stays where it is, so N moves on.
        /// </summary>
        public void Select(StyleFinding f)
        {
            var shown = f != null && _findings.Contains(f) && Filter.Shows(f) ? f : null;
            Current = shown;
            // A jump to an issue in a collapsed file opens that file so the issue's row exists.
            if (shown != null && _project && FocusRule == null && IsCollapsed(FileKey(shown))) SetCollapsed(FileKey(shown), false);
            if (Current != null && InWalk && _project) GoTo(Current, true);
            var h = SelectRequested;
            if (h != null) h(shown);
        }

        /// <summary>
        /// Selects the next open proposal after the current one (wrapping), or clears the selection. Also "Skip for now".
        /// While one rule is reviewed one by one, only that rule's suggestions; after its last one, back to all rules.
        /// </summary>
        public void Next()
        {
            if (InWalk)
            {
                if (WalkFinished) return;
                var after = WalkNextAfter(Current);
                if (after == null) FinishWalk(); else Select(after);
                return;
            }
            var next = NextAfter(Current);
            if (next == null && FocusRule != null)
            {
                var cur = Current;
                if (cur != null && !cur.IsFixed && !cur.IsStale && RuleBacklog.KeyOf(cur) == FocusRule)
                {
                    Select(cur);   // Skip for now on the rule's last one: it stays, nothing else to go to
                    Status = "This is the last issue for " + FocusTitle + ".";
                    return;
                }
                var done = FocusTitle;
                EndRuleReview();
                Status = Summary() + "  Done with " + done + ".";
                return;
            }
            Select(next);
        }

        /// <summary>
        /// The next open issue after <paramref name="cur"/> (wrapping). In a project check with no rule focus, issues in
        /// collapsed files are skipped; when nothing else is open, the first issue in a collapsed file is returned.
        /// </summary>
        public StyleFinding NextAfter(StyleFinding cur)
        {
            var open = Visible();
            if (open.Count == 0) return null;
            var useCollapsed = _project && FocusRule == null;
            var start = cur == null ? -1 : _findings.IndexOf(cur);
            for (var i = 1; i <= _findings.Count; i++)
            {
                var f = _findings[(start + i + _findings.Count) % _findings.Count];
                if (f != cur && !f.IsFixed && !f.IsStale && Filter.Shows(f) && (FocusRule == null || RuleBacklog.KeyOf(f) == FocusRule)
                    && !(useCollapsed && IsCollapsed(FileKey(f)))) return f;
            }
            if (!useCollapsed) return null;
            foreach (var f in _findings)
                if (f != cur && !f.IsFixed && !f.IsStale && Filter.Shows(f) && IsCollapsed(FileKey(f))) return f;
            return null;
        }

        /// <summary>
        /// Applied fixes the editor took back (Ctrl+Z, or Reject change in the Review tab): when the original text is
        /// back where it was, the suggestion is live again; when it is back but its surroundings changed too, it shows
        /// "Text changed: check this paragraph again". A fix whose text just isn't found stays applied (accepted, or
        /// edited away on purpose), and so does one the writer left alone while editing elsewhere. One locate per applied
        /// suggestion; called when the document changes, a row is selected or Apply is pressed. Returns how many changed.
        /// </summary>
        public int RecheckApplied()
        {
            var revived = 0; var stale = 0;
            var doms = new Dictionary<string, XmlDocument>(StringComparer.OrdinalIgnoreCase);
            var texts = new ScopeTexts();
            foreach (var f in _findings)
            {
                if (!f.IsFixed || !f.Written || f.Replacement == null || string.IsNullOrEmpty(f.Excerpt)) continue;
                var dom = DomOf(f, doms);   // the topic, or another file (a project check, a snippet) while it is open
                if (dom == null) continue;
                XmlText run; int start; bool exact;
                if (!FindingLocator.TryLocate(dom, f, out run, out start, out exact)) continue;
                var unlisted = Unlisted(FilePathOf(f), dom, texts);
                if (unlisted != null && TrackedChanges.IsGone(run, unlisted)) continue;   // the words our own change deleted
                if (!exact && AppliedTextPresent(f, dom)) continue;   // the same words elsewhere; our fix is still in place
                f.IsFixed = false; f.Written = false;
                f.IsStale = f.ContextChanged = !exact;
                if (exact) revived++; else stale++;
                Record(f, dom, texts);   // the count now is the new baseline for the check of hand fixes
            }
            if (revived + stale == 0) return 0;
            Sort();
            Status = stale > 0 ? TextChanged : UndoneBack;
            if (revived > 0) Raise(ReviewEvent.Undone);
            return revived + stale;
        }

        /// <summary>
        /// The current DOM of the file an applied fix lives in: the checked topic, or another file that is still open in the
        /// editor (asked through <see cref="OpenedDocument"/>, else the document the fix was written in). Null when that file
        /// isn't open any more: its undo history is gone, so the fix stays applied.
        /// </summary>
        private XmlDocument DomOf(StyleFinding f, Dictionary<string, XmlDocument> seen)
        {
            var path = f.DocumentPath;
            if (path == null) return _doc.Document;
            var checkedTopic = string.Equals(path, _doc.SourcePath, StringComparison.OrdinalIgnoreCase);
            XmlDocument dom;
            if (seen.TryGetValue(path, out dom)) return dom;
            try
            {
                IDocumentAdapter d = null;
                if (OpenedDocument != null) d = OpenedDocument(path);
                else if (!_writtenIn.TryGetValue(path, out d) && checkedTopic) d = _doc;
                // Open as text: the XML lags what the writer typed, so there is nothing to compare. The undo history stays.
                if (d != null && d.TextView != TextView.None) { seen[path] = null; return null; }
                dom = d == null ? (checkedTopic ? _doc.Document : null) : d.Document;
            }
            catch (Exception ex) { Diagnostics.Log("recheck: " + Diagnostics.Path(path) + " " + ex.GetType().Name); dom = null; }
            if (dom == null) _writtenIn.Remove(path);
            seen[path] = dom;
            return dom;
        }

        // ---- issues the writer fixed by hand ----------------------------------------------------

        /// <summary>What one pass over the rows has read so far: nothing in it is worked out twice, and nothing is kept after the pass.</summary>
        private sealed class ScopeTexts
        {
            public readonly Dictionary<XmlNode, string> Whole = new Dictionary<XmlNode, string>(), WithoutUnlisted = new Dictionary<XmlNode, string>();
            public readonly Dictionary<string, HashSet<string>> Unlisted = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        }

        private static string TextOf(XmlNode scope, ScopeTexts texts)
        {
            string t;
            if (!texts.Whole.TryGetValue(scope, out t)) texts.Whole[scope] = t = HandFixes.ScopeText(scope);
            return t;
        }

        /// <summary>Remembers how often the issue's text is in its paragraph and in the file's body right now.</summary>
        private void Record(StyleFinding f, XmlDocument dom, ScopeTexts texts)
        {
            if (string.IsNullOrEmpty(f.Excerpt) || dom == null) return;
            var body = BlockSelector.FindBody(dom);
            if (body == null) return;
            var unlisted = Unlisted(FilePathOf(f), dom, texts);
            f.SeenInBody = CountIn(body, f.Excerpt, texts, unlisted);
            f.Seen = HandFixes.IsAttached(f) ? CountIn(f.Block, f.Excerpt, texts, unlisted) : f.SeenInBody;
        }

        /// <summary>How often the text is there, or -1 when that depends on House Style's own changes that Flare hasn't listed yet.</summary>
        private static int CountIn(XmlNode scope, string excerpt, ScopeTexts texts, HashSet<string> unlisted)
        {
            var n = HandFixes.Count(TextOf(scope, texts), excerpt);
            if (unlisted == null) return n;
            string t;
            if (!texts.WithoutUnlisted.TryGetValue(scope, out t)) texts.WithoutUnlisted[scope] = t = HandFixes.ScopeText(scope, unlisted);
            return HandFixes.Count(t, excerpt) == n ? n : -1;
        }

        /// <summary>
        /// House Style's own changes in a file that the topic's head doesn't list yet (null: none). Flare lists them some time
        /// after the write, so until then the words a change deleted still read as part of the paragraph.
        /// </summary>
        private readonly Dictionary<string, HashSet<string>> _unlisted = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>While House Style writes: the ids that weren't listed before, which aren't ours and stay that way.</summary>
        private readonly Dictionary<string, HashSet<string>> _unlistedBefore = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        private HashSet<string> Unlisted(string path, XmlDocument dom, ScopeTexts texts)
        {
            HashSet<string> ids;
            path = path ?? "";
            if (_unlisted.Count == 0) return null;
            if (texts.Unlisted.TryGetValue(path, out ids)) return ids;
            if (_unlisted.TryGetValue(path, out ids))
            {
                ids.IntersectWith(TrackedChanges.UnlistedIds(dom));
                if (ids.Count == 0) { _unlisted.Remove(path); ids = null; }
            }
            return texts.Unlisted[path] = ids;
        }

        private sealed class EditGroup
        {
            public XmlNode Scope;
            public string Excerpt;
            public bool Body;
            public XmlDocument Dom;
            public string File;
            public readonly List<StyleFinding> Members = new List<StyleFinding>();
        }

        /// <summary>
        /// Compares how often each issue's text is in its paragraph (or file) with the last check. Fewer: the issues whose
        /// own surroundings are gone are fixed by the writer's edit. More: issues marked that way come back (Ctrl+Z).
        /// </summary>
        private void CheckEdits(string path, XmlDocument given, List<StyleFinding> marked, out int reopened)
        {
            reopened = 0;
            var doms = new Dictionary<string, XmlDocument>(StringComparer.OrdinalIgnoreCase);
            var texts = new ScopeTexts();
            var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var groups = new List<EditGroup>();
            foreach (var f in _findings)
            {
                if (string.IsNullOrEmpty(f.Excerpt) || f.MarkedFixed || (f.IsFixed && !f.FixedByEdit)) continue;
                if (path != null && !HandFixes.SamePath(FilePathOf(f), path)) continue;
                var file = FilePathOf(f) ?? "";
                if (failed.Contains(file)) continue;
                try
                {
                    var dom = given != null ? given : DomOf(f, doms);
                    if (dom == null) continue;
                    var inBlock = f.DocumentPath == null && HandFixes.IsAttached(f);
                    XmlNode scope = inBlock ? f.Block : BlockSelector.FindBody(dom);
                    if (scope == null) continue;
                    var g = groups.Find(x => x.Scope == scope && x.Excerpt == f.Excerpt);
                    if (g == null)
                    {
                        g = new EditGroup { Scope = scope, Excerpt = f.Excerpt, Body = !inBlock, Dom = dom, File = file };
                        groups.Add(g);
                    }
                    g.Members.Add(f);
                }
                catch (Exception ex)
                {
                    if (failed.Add(file)) Diagnostics.Log("recheck edits: " + Diagnostics.Path(file) + " " + ex.GetType().Name);
                }
            }
            foreach (var g in groups)
            {
                if (failed.Contains(g.File)) continue;
                try
                {
                    var text = TextOf(g.Scope, texts);
                    var c = CountIn(g.Scope, g.Excerpt, texts, Unlisted(g.File, g.Dom, texts));
                    var p = -1;
                    foreach (var m in g.Members)
                    {
                        var b = g.Body ? m.SeenInBody : m.Seen;
                        if (b > p) p = b;
                    }
                    if (p >= 0 && c >= 0)
                    {
                        if (c < p)
                        {
                            var candidates = g.Members.FindAll(m => !m.IsFixed && text.IndexOf(HandFixes.ContextKey(m), StringComparison.Ordinal) < 0);
                            if (candidates.Count > 0 && candidates.Count <= p - c)
                                foreach (var m in candidates)
                                {
                                    m.IsFixed = true; m.FixedByEdit = true; m.IsStale = false; m.ContextChanged = false;
                                    marked.Add(m);
                                }
                        }
                        else if (c > p)
                        {
                            var room = c - p;
                            foreach (var m in g.Members)
                            {
                                if (room <= 0) break;
                                if (!m.FixedByEdit || text.IndexOf(HandFixes.ContextKey(m), StringComparison.Ordinal) < 0) continue;
                                m.IsFixed = false; m.FixedByEdit = false;
                                reopened++; room--;
                            }
                        }
                    }
                    foreach (var m in g.Members) Record(m, g.Dom, texts);
                    // Rebind: an issue whose paragraph was replaced finds its text again, so the next check compares that paragraph.
                    foreach (var m in g.Members)
                    {
                        if (m.DocumentPath != null || m.IsFixed || m.Block == null || HandFixes.IsAttached(m)) continue;
                        XmlText run; int start;
                        m.Block = FindingLocator.TryLocate(g.Dom, m, out run, out start) ? TextRuns.BlockOf(run) : null;
                        Record(m, g.Dom, texts);
                    }
                }
                catch (Exception ex)
                {
                    if (failed.Add(g.File)) Diagnostics.Log("recheck edits: " + g.File + " " + ex.GetType().Name);
                }
            }
        }

        /// <summary>Issues the writer fixed by typing show as fixed. Returns how many. Optionally only for one file.</summary>
        public int RecheckEdited(string path = null)
        {
            var marked = new List<StyleFinding>(); int reopened;
            CheckEdits(path, null, marked, out reopened);
            if (marked.Count + reopened == 0) return 0;
            Sort();
            Status = marked.Count > 0 ? Summary() + "  You fixed " + Plural.Of(marked.Count, "issue") + "." : UndoneBack;
            return marked.Count;
        }

        /// <summary>Mark as Fixed: the selected issue shows as fixed. Nothing is recorded or hidden, and only Lint Again brings it back.</summary>
        public void MarkFixed()
        {
            var f = Current;
            if (f == null || f.IsFixed) return;
            f.IsFixed = true; f.MarkedFixed = true; f.FixedByEdit = false; f.IsStale = false; f.ContextChanged = false;
            Sort();
            Next();
            Status = Summary() + "  Marked as fixed.";
        }

        /// <summary>True for a row the writer marked as fixed by hand (and not exempted).</summary>
        public bool CanReopen(StyleFinding f) { return f != null && f.IsFixed && f.MarkedFixed && !f.IsExempt; }

        /// <summary>Reopen Issue: a row marked as fixed by hand is open again, in the same place. Does nothing on any other row.</summary>
        public void ReopenCurrent()
        {
            var f = Current;
            if (!CanReopen(f)) return;
            f.IsFixed = false; f.MarkedFixed = false; f.FixedByEdit = false;
            RecheckAfterReopen();
            Sort();
            Status = Summary() + "  Reopened.";
        }

        /// <summary>Text changed while the row was marked: the check finds it fixed by typing now.</summary>
        private void RecheckAfterReopen()
        {
            try { var marked = new List<StyleFinding>(); int reopened; CheckEdits(null, null, marked, out reopened); }
            catch (Exception ex) { Diagnostics.Log("recheck after reopen", ex); }
        }

        /// <summary>Starts or stops telling House Style's own writes from the writer's edits.</summary>
        public void WatchWrites(bool on)
        {
            ActionRunner.Writing -= OnWriting;
            ActionRunner.Wrote -= OnWrote;
            if (on)
            {
                ActionRunner.Writing += OnWriting;
                ActionRunner.Wrote += OnWrote;
                _watching = true;
                _uiThread = Thread.CurrentThread.ManagedThreadId;
            }
            else _watching = false;
        }

        private bool WriteGuard()
        {
            if (!_watching) return false;
            if (IsShown != null && !IsShown()) return false;
            if (Thread.CurrentThread.ManagedThreadId != _uiThread)
            {
                if (!_offThreadLogged) { _offThreadLogged = true; Diagnostics.Log("write event off the UI thread"); }
                return false;
            }
            return true;
        }

        private void OnWriting(string path)
        {
            if (!WriteGuard()) return;
            try
            {
                var marked = new List<StyleFinding>(); int reopened;
                CheckEdits(path, null, marked, out reopened);
                _pendingMarked += marked.Count; _pendingReopened += reopened;
                EachFile(path, (file, dom) =>
                {
                    var before = TrackedChanges.UnlistedIds(dom);
                    var ours = Unlisted(file, dom, new ScopeTexts());
                    if (ours != null) before.ExceptWith(ours);
                    _unlistedBefore[file] = before;
                });
            }
            catch (Exception ex) { Diagnostics.Log("recheck before write: " + Diagnostics.Path(path) + " " + ex.GetType().Name); }
        }

        private void OnWrote(string path)
        {
            if (!WriteGuard()) return;
            try
            {
                EachFile(path, (file, dom) =>
                {
                    var ours = TrackedChanges.UnlistedIds(dom);
                    HashSet<string> before;
                    if (_unlistedBefore.TryGetValue(file, out before)) ours.ExceptWith(before);
                    if (ours.Count > 0) _unlisted[file] = ours; else _unlisted.Remove(file);
                });
                var doms = new Dictionary<string, XmlDocument>(StringComparer.OrdinalIgnoreCase);
                var texts = new ScopeTexts();
                foreach (var f in _findings)
                {
                    if (string.IsNullOrEmpty(f.Excerpt)) continue;
                    if (path != null && !HandFixes.SamePath(FilePathOf(f), path)) continue;
                    var dom = DomOf(f, doms);
                    if (dom == null) continue;
                    if (f.DocumentPath == null && !f.IsFixed && f.Block != null && !HandFixes.IsAttached(f))
                    {
                        XmlText run; int start;
                        f.Block = FindingLocator.TryLocate(dom, f, out run, out start) ? TextRuns.BlockOf(run) : null;
                    }
                    Record(f, dom, texts);
                }
                if (_pendingMarked + _pendingReopened > 0) Sort();
            }
            catch (Exception ex) { Diagnostics.Log("record after write: " + path + " " + ex.GetType().Name); }
            finally { _pendingMarked = 0; _pendingReopened = 0; _unlistedBefore.Clear(); }
        }

        /// <summary>Runs once for each open file with a row in the pane that is the one at <paramref name="path"/> (null: every one).</summary>
        private void EachFile(string path, Action<string, XmlDocument> act)
        {
            var doms = new Dictionary<string, XmlDocument>(StringComparer.OrdinalIgnoreCase);
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in _findings)
            {
                var file = FilePathOf(f) ?? "";
                if (path != null && !HandFixes.SamePath(file, path) || !done.Add(file)) continue;
                var dom = DomOf(f, doms);
                if (dom != null) act(file, dom);
            }
        }

        /// <summary>True when the report has issues in this file.</summary>
        public bool Covers(string path)
        {
            return path != null && _findings.Exists(f => f.DocumentPath != null && HandFixes.SamePath(f.DocumentPath, path));
        }

        /// <summary>A file in a project report was saved: issues the writer fixed in it show as fixed. Returns how many.</summary>
        public int RecheckSaved(string path, XmlDocument dom)
        {
            if (!_project || dom == null || SelfSaves.IsOwn(path) || !Covers(path)) return 0;
            var marked = new List<StyleFinding>(); int reopened;
            CheckEdits(path, dom, marked, out reopened);
            if (marked.Count + reopened == 0) return 0;
            Sort();
            Status = marked.Count > 0 ? Summary() + "  You fixed " + Plural.Of(marked.Count, "issue") + "." : UndoneBack;
            return marked.Count;
        }

        /// <summary>A moment after typing stops: undone changes come back, hand fixes show as fixed, then Live check's lint (or null).</summary>
        public void AfterEdit(List<StyleFinding> lint)
        {
            RecheckApplied();
            var marked = new List<StyleFinding>(); int reopened;
            CheckEdits(null, null, marked, out reopened);
            if (marked.Count + reopened > 0) Sort();
            if (lint != null && !_project) RefreshLint(lint);
            // A rule issue the writer only partly changed, which this pause's fresh lint lists again in the same paragraph, isn't counted.
            var n = marked.FindAll(m => !(lint != null && m.RuleId != null && m.Block != null &&
                                          _findings.Exists(x => !x.IsFixed && x.RuleId == m.RuleId && x.Block == m.Block))).Count;
            if (n > 0) Status = Summary() + "  You fixed " + Plural.Of(n, "issue") + ".";
            else if (marked.Count > 0) Status = Summary();
            else if (reopened > 0) Status = UndoneBack;
        }

        /// <summary>The fix's new text, preceded by a few characters of its old context, is in the finding's paragraph.</summary>
        private bool AppliedTextPresent(StyleFinding f, XmlDocument dom)
        {
            var scope = new List<XmlNode>();
            if (f.Block != null && TextRuns.BlockOf(f.Block) == f.Block) scope.Add(f.Block);
            else { var body = BlockSelector.FindBody(dom); if (body != null) scope.Add(body); }
            var sb = new System.Text.StringBuilder();
            foreach (var r in TextRuns.Of(scope)) sb.Append(r.Value);
            var before = f.Before ?? "";
            var context = before.Length <= 12 ? before : before.Substring(before.Length - 12);
            return sb.ToString().IndexOf(context + f.Replacement, StringComparison.Ordinal) >= 0;
        }

        // ---- files ------------------------------------------------------------------------------

        /// <summary>The file a suggestion lives in: its snippet or topic, or the checked topic.</summary>
        public string FilePathOf(StyleFinding f) { return f == null ? null : f.DocumentPath ?? _doc.SourcePath; }

        /// <summary>Open file button and Shift+Enter: opens the selected suggestion's file in Flare without selecting text.</summary>
        public IDocumentAdapter OpenFileOfCurrent() { return OpenFile(Current); }

        /// <summary>Opens (or brings to the front) the file a suggestion lives in, without selecting text.</summary>
        public IDocumentAdapter OpenFile(StyleFinding f)
        {
            var path = FilePathOf(f);
            if (path == null) return null;
            IDocumentAdapter doc = null;
            if (!_project || IsOpenablePath(path))
                try { doc = _host.OpenDocument(path); } catch (Exception ex) { Diagnostics.Log("OpenFile", ex); }
            Status = doc == null ? "Could not open " + System.IO.Path.GetFileName(path) : "Opened " + System.IO.Path.GetFileName(path) + ".";
            return doc;
        }

        /// <summary>
        /// A file a project report may open: under the project folder of the checked topic, and not on a network share (UNC).
        /// Only the project's own files are opened; a path outside it, or one that can't be resolved, is refused.
        /// </summary>
        private bool IsOpenablePath(string path)
        {
            if (string.IsNullOrEmpty(path) || IsUncPath(path)) return false;
            var root = StyleEngine.FlareProjectRoot(_doc.SourcePath);
            if (root == null) return false;
            try
            {
                var full = System.IO.Path.GetFullPath(path);
                if (IsUncPath(full)) return false;
                var folder = System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar) +
                             System.IO.Path.DirectorySeparatorChar;
                return full.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        private static bool IsUncPath(string path) { return path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal); }

        /// <summary>Go to button and Ctrl+Enter: open the topic or snippet and select the flagged text.</summary>
        public void GoToCurrent()
        {
            var f = Current;
            if (f != null) GoTo(f, true);
        }

        /// <summary>Selects the finding's text in its document; <paramref name="report"/> opens a snippet and says when the text is gone.</summary>
        public void GoTo(StyleFinding f, bool report)
        {
            if (f.IsFixed) return;
            bool selected;
            SelectIssue(f, report, out selected);
        }

        /// <summary>The finding's document, or null when it can't be opened; <paramref name="selected"/>: its text is now selected there.</summary>
        private IDocumentAdapter SelectIssue(StyleFinding f, bool report, out bool selected)
        {
            selected = false;
            var doc = DocOf(f, report);
            if (doc == null) { if (report) Status = "Could not open " + System.IO.Path.GetFileName(f.DocumentPath); return null; }
            if (doc.TextView != TextView.None) { if (report) Status = TextViews.Refusal(doc.TextView, true); return null; }
            try { selected = _runner.GoTo(doc, f); } catch (Exception ex) { Diagnostics.Log("GoTo", ex); }
            if (!selected && report) Status = "That text is no longer in the topic. Lint the paragraph again.";
            return doc;
        }

        // ---- decisions --------------------------------------------------------------------------

        /// <summary>Apply (Enter, double-click): writes the selected suggestion, or says what the author must do instead.</summary>
        public AcceptOutcome Accept()
        {
            var f = Current;
            if (f != null && f.IsFixed) RecheckApplied();   // Ctrl+Z since: it may be live again
            if (f == null || f.IsFixed) return AcceptOutcome.None;
            if (f.IsStale) { Status = TextChanged; return AcceptOutcome.Stale; }
            var view = ViewOf(f);
            if (view != TextView.None) { Status = TextViews.Refusal(view); return AcceptOutcome.NotApplied; }
            if (f.Kind == "variable")
            {
                var known = !string.IsNullOrEmpty(f.Variable);
                if (known && !ConfirmSnippet(f)) return AcceptOutcome.Declined;
                // The variable goes into the issue's own document (its topic or snippet), and only over its selected text.
                bool selected;
                var target = SelectIssue(f, true, out selected);
                if (target == null) return AcceptOutcome.NotApplied;
                if (!selected) { f.IsStale = true; Status = TextChanged; return AcceptOutcome.Stale; }
                if (known && target.InsertVariable(f.Variable))
                {
                    f.IsFixed = true; f.Written = true;
                    RecordFeedback(f, _doc.SourcePath, "accepted", null);
                    // As after any other Change: the row is redrawn as changed and the count drops.
                    Sort();
                    Status = Summary();
                    Raise(ReviewEvent.Changed);
                    Next();
                    return AcceptOutcome.Applied;
                }
                Status = "The text is selected. On the Insert tab, click Variable and choose " + f.Variable + ".";
                return AcceptOutcome.WentTo;
            }
            if (f.Kind == "restructure") return AcceptOutcome.Rewrite;
            if (f.Rule == "Structure.AltText" && f.DocumentPath == null) return AcceptOutcome.AltText;
            if (f.Kind == "manual")
            {
                GoTo(f, true);
                Status = "Change it in the topic, then lint the paragraph again.";
                return AcceptOutcome.WentTo;
            }
            if (!ConfirmSnippet(f)) return AcceptOutcome.Declined;
            var written = ApplyBatch(new List<StyleFinding> { f }, "House Style: " + f.Rule, null);
            if (written.FixesApplied > 0)
            {
                RecordFeedback(f, _doc.SourcePath, "accepted", null);
                Next();
                return AcceptOutcome.Applied;
            }
            if (f.FixedByEdit)
            {
                Status = Summary() + "  You fixed 1 issue.";
                Next();
                return AcceptOutcome.None;
            }
            // A topic's issue that is still there but wasn't written: Flare's search didn't reach it. After an error, and for a
            // snippet, the batch's status already gives the reason.
            if (!f.IsStale && f.DocumentPath == null && written.Failed.Count == 0)Status = "Flare couldn't select that text, so nothing was changed. Make this change in the topic yourself.";
            return AcceptOutcome.NotApplied;
        }

        /// <summary>One question before a snippet changes: it is shared, so every topic that includes it changes too.</summary>
        public bool ConfirmSnippet(StyleFinding f)
        {
            if (f.DocumentPath == null || !f.DocumentPath.EndsWith(".flsnp", StringComparison.OrdinalIgnoreCase)) return true;
            return _host.Confirm(BatchPlan.SnippetQuestion(f.DocumentPath, SnippetUses(f.DocumentPath)) + "\n\nThe change is tracked.", null);
        }

        /// <summary>Fix All: exact rule fixes as tracked changes; a batch that reaches another file is previewed first.</summary>
        public void FixAll()
        {
            FixBatch(FixAllCandidates(), false);
        }

        /// <summary>What Change All writes for <paramref name="f"/>: every automatic change of the same rule (in this topic, or everywhere in a project report).</summary>
        public List<StyleFinding> ChangeAllCandidates(StyleFinding f)
        {
            if (f == null || !RuleBacklog.IsAutomatic(f)) return new List<StyleFinding>();
            var key = RuleBacklog.KeyOf(f);
            return FixAllCandidates().FindAll(x => Filter.Shows(x) && RuleBacklog.KeyOf(x) == key);
        }

        /// <summary>Change All: every instance of the selected issue's rule, as tracked changes in one undo step.</summary>
        public void ChangeAll()
        {
            FixBatch(ChangeAllCandidates(Current), false);
        }

        /// <summary>
        /// Previews and writes a batch of exact fixes. One policy for every batch: anything that reaches a file other than
        /// the open topic is previewed first (<paramref name="alwaysPreview"/>: always); a batch only in the open topic
        /// writes directly (one Ctrl+Z). Nothing is written when the preview is cancelled.
        /// </summary>
        private void FixBatch(List<StyleFinding> todo, bool alwaysPreview)
        {
            if (todo.Count == 0) return;
            var plan = BatchPlan.Build(todo, _doc.SourcePath, WhyNotWritable, SnippetUses);
            if ((alwaysPreview || plan.NeedsPreview || plan.Skipped.Count > 0) && plan.Groups.Count > 0)
            {
                if (!_host.PreviewBatch(plan)) { Status = Summary() + "  Nothing was changed."; return; }
            }
            var chosen = plan.SelectedFindings;
            if (chosen.Count == 0 && plan.Skipped.Count == 0) return;
            var walking = InWalk && !WalkFinished;
            var before = Current;   // the place the walk is on: the batch moves on from it
            var run = BeginBatch(chosen, chosen.Count == 1 ? "House Style: " + chosen[0].Rule : "House Style: " + chosen.Count + " changes", plan);
            run.Finished += result =>
            {
                foreach (var f in chosen) if (f.IsFixed && !f.FixedByEdit) RecordFeedback(f, _doc.SourcePath, "accepted", null);
                var inSnippets = _findings.FindAll(f => Filter.Shows(f) && f.CanFix && f.DocumentPath != null && !_project).Count;
                if (inSnippets > 0) Status = Status + "  " + inSnippets + " more are in snippets. Select one to change it there.";
                if (walking) { WalkAfter(before); return; }
                if (FocusRule != null && !_findings.Exists(f => !f.IsFixed && !f.IsStale && RuleBacklog.KeyOf(f) == FocusRule)) EndRuleReview();
                else Next();
            };
            RunBatch(run);
        }

        /// <summary>After a batch in a walk: the first open place after <paramref name="from"/>, or the finished state. The rule stays focused.</summary>
        private void WalkAfter(StyleFinding from)
        {
            var after = WalkNextAfter(from);
            if (after != null) { Select(after); return; }
            WalkFinished = true;
            Current = null;
            Select(null);
            Status = Status + "  " + WalkFinishedText;
        }

        // ---- the backlog: a project check, one rule at a time -----------------------------------

        /// <summary>The rule being reviewed one by one, or null. Next, Skip and Apply stay within it.</summary>
        public string FocusRule { get; private set; }

        /// <summary>
        /// The rule walked last in this project or topic, if this lint still has it open; null otherwise. The view selects its row
        /// (the status says so) and Enter starts the walk. Set by a new lint only.
        /// </summary>
        public BacklogRule RememberedRule { get; private set; }

        /// <summary>True while one rule is reviewed one by one.</summary>
        public bool WalkActive { get { return FocusRule != null; } }

        /// <summary>The focused rule's heading, or null.</summary>
        public string FocusTitle
        {
            get
            {
                if (FocusRule == null) return null;
                var f = _findings.Find(x => RuleBacklog.KeyOf(x) == FocusRule);
                return f == null ? "this rule" : RuleBacklog.Group(new[] { f }, _runner.RuleFor, _doc.SourcePath, _runner.SourceName)[0].Title;
            }
        }

        /// <summary>Open suggestions grouped under their rule, most frequent first, without the rules skipped for now.</summary>
        public List<BacklogRule> Backlog()
        {
            return RuleBacklog.Group(Visible().FindAll(f => !_skippedRules.Contains(RuleBacklog.KeyOf(f))), _runner.RuleFor, _doc.SourcePath, _runner.SourceName);
        }

        /// <summary>The rule a key names in the backlog now, or null (fixed, turned off or skipped since).</summary>
        public BacklogRule FindBacklogRule(string key) { return Backlog().Find(r => r.Key == key); }

        /// <summary>"117 suggestions in 42 files. 63 can be fixed automatically across 9 rules."</summary>
        public string BacklogSummary()
        {
            return RuleBacklog.Summary(Visible().FindAll(f => !_skippedRules.Contains(RuleBacklog.KeyOf(f))), _doc.SourcePath, _skippedRules.Count,
                Filter.IsAll ? -1 : Open().FindAll(f => !_skippedRules.Contains(RuleBacklog.KeyOf(f))).Count);
        }

        /// <summary>What "Fix all automatic suggestions" writes: every exact rule fix, except rules skipped for now.</summary>
        public List<StyleFinding> AutomaticCandidates()
        {
            return FixAllCandidates().FindAll(f => Filter.Shows(f) && !_skippedRules.Contains(RuleBacklog.KeyOf(f)));
        }

        /// <summary>Fix all automatic suggestions…: every exact rule fix in every file, after the preview.</summary>
        public void FixAllAutomatic()
        {
            var todo = AutomaticCandidates();
            if (todo.Count == 0) { Status = Summary() + "  Nothing can be changed automatically."; return; }
            FixBatch(todo, true);
        }

        /// <summary>Fix all for one rule: its exact fixes in every file, as tracked changes, after the preview.</summary>
        public void FixRule(BacklogRule rule)
        {
            if (rule == null) return;
            var todo = rule.Automatic;
            if (todo.Count == 0) { Status = Summary() + "  This rule has no automatic changes. Click Review One by One."; return; }
            FixBatch(todo, true);
        }

        /// <summary>Review one by one: steps through this rule's suggestions only, starting with the first.</summary>
        public void ReviewRule(BacklogRule rule)
        {
            if (rule == null || rule.Findings.Count == 0) return;
            FocusRule = rule.Key;
            _walkedRules.Add(rule.Key);
            RememberWalk(rule.Key);
            var h = ListChanged;
            if (h != null) h();
            _walk = rule.Findings.FindAll(f => !f.IsFixed && !f.IsStale && _findings.Contains(f));
            if (_walk.Count == 0) _walk = new List<StyleFinding>(rule.Findings);
            WalkFinished = false;
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in _walk) paths.Add(f.DocumentPath ?? "");
            Status = rule.Title + ", " + Plural.Of(_walk.Count, "place") + " in " + Plural.Of(_project ? paths.Count : 1, "file") + ".";
            Select(_walk[0]);   // after the status: a first place that can't be opened says so
        }

        /// <summary>The status when every rule has been walked since the last lint.</summary>
        private const string AllRulesWalked = "You've been through every rule.";

        /// <summary>
        /// Next rule: walks the first rule (most frequent first) not yet walked since the last lint, from its first place, even
        /// when earlier rules still have open issues. When none is left, back to all rules, and returns false.
        /// </summary>
        public bool NextRule()
        {
            var next = RuleBacklog.NextAfter(Backlog(), _walkedRules);
            if (next != null) { ReviewRule(next); return true; }
            EndRuleReview();
            Status = AllRulesWalked;
            return false;
        }

        /// <summary>True while a rule is left that <see cref="NextRule"/> would walk.</summary>
        public bool HasNextRule { get { return RuleBacklog.NextAfter(Backlog(), _walkedRules) != null; } }

        /// <summary>True while a rule is walked place by place (also after the last place, until All Rules).</summary>
        public bool InWalk { get { return _walk != null; } }
        /// <summary>A rule is walked place by place and has places in the walk. The view asks this before it ends the walk.</summary>
        public bool IsWalking { get { return FocusRule != null && _walk != null && _walk.Count > 0; } }
        /// <summary>The walk went past its last place.</summary>
        public bool WalkFinished { get; private set; }
        /// <summary>Places in the walk, as counted when it started. Ignored and changed places keep their slot.</summary>
        public int WalkTotal { get { return _walk == null ? 0 : _walk.Count; } }
        /// <summary>1-based place of the selected issue in the walk; 0 when not walking.</summary>
        public int WalkPosition { get { return _walk == null || Current == null ? 0 : _walk.IndexOf(Current) + 1; } }
        /// <summary>The "Change All (n)" count: the automatic issues of the focused rule that are still open.</summary>
        public int WalkChangeAllCount { get { return FocusRule == null ? 0 : FixAllCandidates().FindAll(f => RuleBacklog.KeyOf(f) == FocusRule).Count; } }

        /// <summary>What to say when the walk is through: nothing left open, or how many places are.</summary>
        public string WalkFinishedText
        {
            get
            {
                var open = _walk == null ? 0 : _walk.FindAll(f => !f.IsFixed && !f.IsStale && _findings.Contains(f)).Count;
                if (open == 0) return "You've reviewed every place this rule applies.";
                return "You've been through this rule. " + (open == 1 ? "1 place is" : open + " places are") + " still open.";
            }
        }

        private StyleFinding WalkNextAfter(StyleFinding cur)
        {
            for (var i = (cur == null ? -1 : _walk.IndexOf(cur)) + 1; i < _walk.Count; i++)
            {
                var g = _walk[i];
                if (!g.IsFixed && !g.IsStale && _findings.Contains(g)) return g;   // a stale place keeps its slot; Next moves past it
            }
            return null;
        }

        private void FinishWalk()
        {
            WalkFinished = true;
            Current = null;
            Select(null);
            Status = WalkFinishedText;
        }

        /// <summary>Back to all rules (Review one by one ends).</summary>
        public void EndRuleReview()
        {
            if (FocusRule == null) return;
            FocusRule = null;
            _walk = null;
            WalkFinished = false;
            Current = null;
            var h = ListChanged;
            if (h != null) h();
            Select(null);
        }

        /// <summary>Skip: the rule's group is hidden for this session (Check again shows it again). Nothing is recorded.</summary>
        public void SkipRule(BacklogRule rule)
        {
            if (rule == null) return;
            _skippedRules.Add(rule.Key);
            if (FocusRule == rule.Key) { FocusRule = null; _walk = null; WalkFinished = false; }
            if (Current != null && RuleBacklog.KeyOf(Current) == rule.Key) Current = null;
            var h = ListChanged;
            if (h != null) h();
            Status = Summary() + "  Skipped " + rule.Title + " for now.";
        }

        /// <summary>Shows the skipped rules again.</summary>
        public void ShowSkippedRules()
        {
            if (_skippedRules.Count == 0) return;
            _skippedRules.Clear();
            var h = ListChanged;
            if (h != null) h();
            Status = Summary();
        }

        /// <summary>How many rules are skipped for now.</summary>
        public int SkippedRuleCount { get { return _skippedRules.Count; } }

        /// <summary>True when the finding's rule is skipped for now (Skip in a project report).</summary>
        public bool IsSkipped(StyleFinding f) { return f != null && _skippedRules.Contains(RuleBacklog.KeyOf(f)); }

        /// <summary>Turn off rule… for a whole group: the same path as for one suggestion (owners, requests, other rules on the same words).</summary>
        public void TurnOffRule(BacklogRule rule)
        {
            if (rule == null || rule.Findings.Count == 0) return;
            Current = rule.Findings[0];
            TurnOffRule();
            if (FocusRule != null && !_findings.Exists(f => RuleBacklog.KeyOf(f) == FocusRule)) EndRuleReview();
        }

        /// <summary>Bulk mode: every exact suggestion in the topic becomes a tracked change, for review in Flare's own tools.</summary>
        public void WriteAll()
        {
            var todo = WriteAllCandidates();
            if (todo.Count == 0) return;
            if (_doc.TextView != TextView.None) { Status = TextViews.Refusal(_doc.TextView); return; }
            if (!_host.Confirm((Filter.IsAll ? "Make " + Plural.Of(todo.Count, "change") + " in the topic as tracked changes?" : "Make " + Plural.Of(todo.Count, "change") + " to the issues shown as tracked changes?") + "\n\n" +
                    "You can accept them on the Review tab. One Ctrl+Z undoes them all.", "Change All Issues")) return;
            var n = Apply(todo, "House Style: " + Plural.Of(todo.Count, "change"));
            foreach (var f in todo) if (f.IsFixed && !f.FixedByEdit) RecordFeedback(f, _doc.SourcePath, "proposed", "bulk");
            Status = Summary() + "  Made " + Plural.Of(n, "tracked change") + ". Accept them on the Review tab. Issues that need you are still listed.";
            Next();
        }

        /// <summary>Applies exact replacements as tracked changes; returns how many were applied.</summary>
        public int Apply(List<StyleFinding> todo, string operation)
        {
            return ApplyBatch(todo, operation, null).FixesApplied;
        }

        /// <summary>
        /// Applies exact replacements as tracked changes, one undo step per document, and reports what happened to each
        /// file. Files that can't be written (read-only, missing) are skipped, not attempted. Snippet fixes open the
        /// snippet (that is where they must be tracked), then the topic is brought back to the front. In a project report,
        /// a file the plugin opened just for this is saved and closed.
        /// </summary>
        public BatchResult ApplyBatch(List<StyleFinding> todo, string operation, BatchPlan plan)
        {
            return BeginBatch(todo, operation, plan).RunToEnd();
        }

        /// <summary>A batch ready to write file by file (see <see cref="BatchRun"/>); nothing is written until it is stepped.</summary>
        public BatchRun BeginBatch(List<StyleFinding> todo, string operation, BatchPlan plan)
        {
            return new BatchRun(this, GroupByDocument(todo), operation, plan, todo.Exists(f => f.DocumentPath != null));
        }

        /// <summary>One file of a batch: one undo step, tracked changes only; skipped when it can't be written.</summary>
        internal void ApplyFile(List<StyleFinding> group, string operation, BatchResult result)
        {
            var path = group[0].DocumentPath ?? _doc.SourcePath;
            var elsewhere = group[0].DocumentPath != null && !string.Equals(path, _doc.SourcePath, StringComparison.OrdinalIgnoreCase);
            try
            {
                if (elsewhere)
                {
                    var why = WhyNotWritable(path);
                    if (why != null) { result.AddSkipped(path, group.Count, why); return; }
                }
                var doc = DocOf(group[0], true);
                if (doc == null) { Diagnostics.Log("Apply: could not open " + path); result.AddFailed(path, group.Count, "could not open it in Flare"); return; }
                var view = doc.TextView;
                int shared;
                var n = _runner.ApplyFixes(doc, group, operation, out shared);
                bool saved = false, failed = false;
                // Project-wide: a file opened just for this is saved and closed (one tab per file crashes Flare at ~100).
                if (_project && doc != _doc)
                {
                    try { saved = _host.SaveAndClose(doc); }
                    catch (Exception ex) { Diagnostics.Log("Apply: save/close " + doc.SourcePath, ex); failed = true; }
                }
                // A file left open keeps its undo history: remember it, so a Ctrl+Z there brings the suggestion back.
                if (doc != _doc) { if (saved) _writtenIn.Remove(path); else if (n > 0) _writtenIn[path] = doc; }
                if (n > 0) { if (failed) result.AddUnsaved(path, n); else result.AddChanged(path, n, saved); Raise(ReviewEvent.Changed); }
                var handFixed = group.FindAll(x => x.FixedByEdit).Count;
                if (shared > 0) result.AddSkipped(path, shared, BatchResult.SharesWords);
                if (n + handFixed + shared < group.Count) result.AddSkipped(path, group.Count - n - handFixed - shared, view == TextView.None ? "text changed" : SkipReason(view));
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Apply " + path, ex);
                result.AddFailed(path, group.Count, ex.Message);
            }
        }

        /// <summary>After the last file of a batch: back to the topic, the list redrawn, and one honest status line.</summary>
        internal void FinishBatch(BatchResult result, bool reachedOtherFiles)
        {
            try
            {
                if (!_project && reachedOtherFiles) _host.OpenDocument(_doc.SourcePath); // back to the topic
                Sort();
                Status = BatchStatus(result);
                var h = BatchReported;
                if (h != null) h(result);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Apply", ex);
                Status = "Couldn't make the change. " + ex.Message;
            }
        }

        private string BatchStatus(BatchResult result)
        {
            var status = Summary() + "  " + result.Status();
            if (!_project && result.Changed.Exists(e => !string.Equals(e.Path, _doc.SourcePath, StringComparison.OrdinalIgnoreCase)))
                status += " The snippet stays open in its own tab, unsaved.";
            // Files open as text: say what to do about them, not only that they're in the list.
            foreach (var view in new[] { TextView.TextEditor, TextView.InternalTextEditor })
                if (result.Skipped.Exists(e => e.Reason == SkipReason(view))) status += "  " + TextViews.Refusal(view);
            return status;
        }

        /// <summary>Reject with a reason: hidden for this text from now on, recorded for tuning, and the next one is selected.</summary>
        public void Reject(string reason)
        {
            var f = Current;
            if (f == null) return;
            var walking = InWalk && !WalkFinished;
            var next = walking ? WalkNextAfter(f) : NextAfter(f);
            _findings.Remove(f);   // first, so the row leaves the list even if recording the decision fails
            try
            {
                if (_dismissed != null) _dismissed.Dismiss(f, _doc.SourcePath);
                RecordFeedback(f, _doc.SourcePath, "rejected", reason);
            }
            catch (Exception ex) { Diagnostics.Log("Reject", ex); }
            Park(f, _doc.SourcePath);
            Sort();
            Select(next);
            if (walking && next == null) { FinishWalk(); return; }
            Status = Summary() + "  Ignored. It stays hidden for this text.";
        }

        /// <summary>What <see cref="Restore"/> did: how many issues came back, and whether the restore was saved.</summary>
        public sealed class RestoreResult
        {
            public int Restored { get; private set; }
            public bool Saved { get; private set; }
            public RestoreResult(int restored, bool saved) { Restored = restored; Saved = saved; }
        }

        /// <summary>
        /// Brings ignored issues back: they are shown again now and no longer hidden on later checks. Issues that are
        /// the same text come back together. One that no longer matches its text exactly comes back marked stale.
        /// The first one restored is selected.
        /// </summary>
        public RestoreResult Restore(IList<StyleFinding> items)
        {
            var saved = true;
            var back = new List<StyleFinding>();
            if (items != null)
            {
                foreach (var f in items)
                {
                    if (f == null) continue;
                    if (_dismissed != null && !_dismissed.Restore(f, _doc.SourcePath)) saved = false;
                    RecordFeedback(f, _doc.SourcePath, "restored", null);
                    var key = Dismissals.Key(f, _doc.SourcePath);
                    foreach (var m in _ignored.FindAll(x => Dismissals.Key(x, _doc.SourcePath) == key))
                    {
                        _ignored.Remove(m);
                        _findings.Add(m);
                        back.Add(m);
                    }
                }
            }
            if (back.Count == 0 && (items == null || items.Count == 0)) return new RestoreResult(0, saved);

            var doms = new Dictionary<string, XmlDocument>(StringComparer.OrdinalIgnoreCase);
            var texts = new ScopeTexts();
            foreach (var f in back)
            {
                try
                {
                    var dom = DomOf(f, doms);
                    if (dom == null) continue;
                    if (!string.IsNullOrEmpty(f.Excerpt))
                    {
                        XmlText run; int start; bool exact;
                        var found = FindingLocator.TryLocate(dom, f, out run, out start, out exact);
                        f.IsStale = !(found && exact);
                    }
                    Record(f, dom, texts);
                }
                catch (Exception ex) { Diagnostics.Log("restore: " + (f.DocumentPath ?? "") + " " + ex.GetType().Name); }
            }
            Sort();
            var first = _findings.Find(back.Contains);
            if (first != null) Select(first);
            RaiseIgnored();
            Status = !saved ? SaveFailedText : back.Count == 1 ? RestoredOneText : RestoredManyText(back.Count);
            return new RestoreResult(back.Count, saved);
        }

        /// <summary>
        /// How many issues the project's exemptions cover in this list: each row marked Exempt, plus the findings a lint hid that
        /// have no row (Lint Again drops the rows). Derived, never counted up.
        /// </summary>
        public int ExemptHidden
        {
            get
            {
                RefreshExemptions();
                foreach (var gone in _exemptIdentities.Where(kv => !Exemptions.Covers(_exemptions, kv.Value.Parts[0], kv.Value.Parts[1], kv.Value.Parts[2], kv.Value.Parts[3])).Select(kv => kv.Key).ToList()) _exemptIdentities.Remove(gone);
                var rows = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var r in _findings)
                {
                    if (!r.IsExempt) continue;
                    var id = IdentityOf(r) ?? "";
                    int n; rows.TryGetValue(id, out n); rows[id] = n + 1;
                }
                var total = 0;
                foreach (var kv in rows) { HiddenText h; total += _exemptIdentities.TryGetValue(kv.Key, out h) ? Math.Max(kv.Value, h.Count) : kv.Value; }
                foreach (var kv in _exemptIdentities) if (!rows.ContainsKey(kv.Key)) total += kv.Value.Count;
                return total;
            }
        }

        /// <summary>The status line's tail: "1 issue is exempt." or "2 issues are exempt."; empty when none are.</summary>
        public string ExemptTail
        {
            get
            {
                var n = ExemptHidden;
                return n > 0 ? Plural.Of(n, "issue") + (n == 1 ? " is" : " are") + " exempt." : "";
            }
        }

        /// <summary>How many exemptions the project's list holds (the Exemptions button's count).</summary>
        public int ExemptionEntries
        {
            get { RefreshExemptions(); return _exemptions == null ? 0 : _exemptions.Entries.Count; }
        }

        /// <summary>True when the finding has text to exempt, in a topic inside a Flare project's Content, under a rule that can be named.</summary>
        public bool CanExempt(StyleFinding f)
        {
            if (f == null || string.IsNullOrEmpty(f.Excerpt) || f.Excerpt.Length > 2000) return false;
            if ((f.Before ?? "").Length > 2000) return false;
            if (ExemptRuleKey(f) == null) return false;
            return Exemptions.TopicPathFor(f.DocumentPath ?? _doc.SourcePath) != null;
        }

        /// <summary>Exempt…: asks why, then hides this exact text for this rule in this topic, for everyone on the project.</summary>
        public void ExemptSelected()
        {
            var f = Current;
            if (!CanExempt(f)) return;
            var label = "Why is this text exempt?";
            var required = _host as IRequiredTextHost;
            var reason = required != null ? required.AskRequiredText("Exempt This Text", label, "", true) : _host.AskText("Exempt This Text", label, "", true);
            if (string.IsNullOrWhiteSpace(reason)) return;
            Exempt(f, reason.Trim());
        }

        /// <summary>Exempt with a reason: writes the project's list, hides the text, and the next one is selected.</summary>
        public void Exempt(StyleFinding f, string reason)
        {
            if (f == null || !CanExempt(f)) return;
            var key = ExemptRuleKey(f);
            var topic = Exemptions.TopicPathFor(f.DocumentPath ?? _doc.SourcePath);
            try
            {
                // Team.FeedbackWriter honors the attribution setting; without a team the anonymous id is used.
                var team = CurrentTeam();
                var who = team != null ? team.FeedbackWriter : Team.AnonymousId();
                Exemptions.Add(_doc.SourcePath, topic, key, f.Excerpt, f.Before ?? "", reason, who, DateTime.UtcNow.Date);
            }
            catch (GuideWriteException ex)
            {
                Diagnostics.Log("Exempt", ex);
                _host.ShowError("House Style couldn't exempt this text in " + ex.Target + ".",
                                ex.Message + Environment.NewLine + Environment.NewLine + "Nothing was changed. The issue still shows.", ex, "Exempt");
                Status = Summary() + "  The text was not exempted.";
                return;
            }
            RefreshExemptions();
            var id = ExemptIdentity(topic, key, f);
            foreach (var r in _findings)
                if (!r.IsFixed && r.Source != "ai" && IdentityOf(r) == id)
                {
                    r.IsFixed = true; r.IsExempt = true; r.MarkedFixed = false; r.FixedByEdit = false; r.IsStale = false; r.ContextChanged = false;
                }
            Sort();
            Select(NextAfter(f));
            Status = Summary() + "  Exempted. " + ExemptTail;
        }

        private string IdentityOf(StyleFinding f)
        {
            var key = ExemptRuleKey(f);
            var topic = key == null ? null : Exemptions.TopicPathFor(FilePathOf(f));
            return topic == null ? null : ExemptIdentity(topic, key, f);
        }

        /// <summary>True for an exempt row.</summary>
        public bool CanRemoveExemption(StyleFinding f) { return f != null && f.IsExempt; }

        /// <summary>Remove Exemption: takes the text off the project's list and reopens every row that shows it as exempt.</summary>
        public void RemoveExemptionCurrent()
        {
            var f = Current;
            if (!CanRemoveExemption(f)) return;
            var id = IdentityOf(f);
            var key = ExemptRuleKey(f);
            var topic = Exemptions.TopicPathFor(FilePathOf(f));
            try
            {
                RefreshExemptions();
                var entry = _exemptions == null ? null : _exemptions.Entries.FirstOrDefault(e =>
                    string.Equals(e.Topic, Exemptions.Clean(topic), StringComparison.OrdinalIgnoreCase) && e.Rule == Exemptions.Clean(key)
                    && e.Text == Exemptions.Clean(f.Excerpt) && e.Before == Exemptions.Clean(f.Before ?? ""));
                if (entry != null) Exemptions.Remove(_doc.SourcePath, entry);
            }
            catch (GuideWriteException ex)
            {
                Diagnostics.Log("Remove exemption", ex);
                _host.ShowError("House Style couldn't remove this exemption in " + ex.Target + ".",
                                ex.Message + Environment.NewLine + Environment.NewLine + "Nothing was changed. The issue is still exempt.", ex, "Remove Exemption");
                Status = Summary() + "  The exemption was not removed.";
                return;
            }
            RefreshExemptions(true);
            ReopenExempt(id);
            if (Peer != null && Peer != this) Peer.SyncExemptionsHere();   // its hidden text, button and status
            Status = Summary() + "  The exemption is removed. The issue is open again.";
        }

        /// <summary>Exemptions was edited elsewhere (the dialog): rows and hidden text no longer exempt are open again, here and in the other tab.</summary>
        public void SyncExemptions()
        {
            SyncExemptionsHere();
            var other = Peer;
            if (other != null && other != this) other.SyncExemptionsHere();
        }

        private void SyncExemptionsHere()
        {
            RefreshExemptions(true);
            var gone = new HashSet<string>();
            foreach (var r in _findings)
            {
                if (!r.IsExempt) continue;
                var key = ExemptRuleKey(r);
                var topic = key == null ? null : Exemptions.TopicPathFor(FilePathOf(r));
                if (topic == null || !Exemptions.Covers(_exemptions, topic, key, r.Excerpt, r.Before ?? "")) gone.Add(IdentityOf(r) ?? "");
            }
            foreach (var id in gone) ReopenExempt(id);
            Sort();   // the button and the counts follow, even when only hidden text went
            var tail = ExemptTail;
            Status = Summary() + (tail.Length > 0 ? "  " + tail : "");
        }

        private void ReopenExempt(string id)
        {
            foreach (var r in _findings)
                if (r.IsExempt && (IdentityOf(r) ?? "") == id) { r.IsFixed = false; r.IsExempt = false; }
            _exemptIdentities.Remove(id);
            RecheckAfterReopen();
            Sort();
        }

        internal static string ExemptRuleKey(StyleFinding f)
        {
            if (!string.IsNullOrEmpty(f.RuleId)) return f.RuleId;
            return f.Rule != null && f.Rule.StartsWith("Structure.", StringComparison.Ordinal) ? f.Rule : null;
        }

        private static string ExemptIdentity(string topic, string key, StyleFinding f)
        {
            return topic.ToLowerInvariant() + "|" + key + "|" + Exemptions.Clean(f.Excerpt) + "|" + Exemptions.Clean(f.Before ?? "");
        }

        /// <summary>Loads the project's list when none is cached or the file changed (time or size) since it was read; otherwise only looks at the file.</summary>
        private void RefreshExemptions(bool force = false)
        {
            var root = StyleEngine.FlareProjectRoot(_doc.SourcePath);
            long stamp = 0;
            if (root != null)
            {
                var file = Exemptions.FileFor(root);
                if (System.IO.File.Exists(file)) { var info = new System.IO.FileInfo(file); stamp = info.LastWriteTimeUtc.Ticks * 31 + info.Length; }
            }
            if (force || _exemptions == null || _exemptStamp != stamp) { _exemptions = Exemptions.Load(_doc.SourcePath); _exemptStamp = stamp; }
        }

        /// <summary>Skip for now: the next suggestion, nothing recorded.</summary>
        public void Skip() { Next(); }

        /// <summary>Edit…: the author changes the suggested text, then it is applied as a tracked change.</summary>
        public void Edit()
        {
            var f = Current;
            if (f == null || f.IsFixed || f.IsStale) return;
            var text = _host.AskText("Edit", "Change \"" + Shorten(f.Excerpt, 80) + "\" to:", f.Replacement ?? f.Excerpt, false);
            if (text == null || text == f.Excerpt) return;
            var edited = Clone(f);
            edited.Replacement = text;
            if (!ConfirmSnippet(f)) return;
            var written = ApplyBatch(new List<StyleFinding> { edited }, "House Style: " + f.Rule + " (edited)", null);
            if (written.FixesApplied > 0)
            {
                f.IsFixed = true;
                RecordFeedback(edited, _doc.SourcePath, "edited", f.Replacement);
                Sort();
                Status = BatchStatus(written);
                Next();
            }
        }

        /// <summary>Refine… came back: "keep it" rejects the suggestion as fine here; anything else replaces it.</summary>
        public void Refined(StyleFinding f, StyleFinding refined, string instruction)
        {
            RecordFeedback(f, _doc.SourcePath, "refined", instruction);
            if (refined.Replacement != null && refined.Replacement == f.Excerpt)
            {
                // The author's instruction amounts to "keep it": nothing to apply.
                Select(f);
                Reject("fine here (refined: " + refined.Suggestion + ")");
                return;
            }
            _findings[_findings.IndexOf(f)] = refined;
            Sort();
            Select(refined);
            Status = Summary() + "  The AI rewrote the suggestion. Change it, edit it, or rewrite it again.";
        }

        /// <summary>The paragraph "Check this paragraph again" would check, or null (the status says why).</summary>
        public XmlNode ReanalyzeTarget(StyleFinding f)
        {
            if (f == null || f.DocumentPath != null) { Status = "Lint Paragraph works on the topic's paragraphs."; return null; }
            var block = _runner.LocateBlock(_doc, f) ?? f.Block;
            if (block == null || block.ParentNode == null) { Status = "That paragraph is gone. Click Lint Again to lint the topic."; return null; }
            if (BlockSelector.InLooseText(block)) { Status = ActionRunner.LooseText; return null; }
            return block;
        }

        /// <summary>The paragraph was checked again: its open suggestions (and stale ones from it) give way to the fresh ones.</summary>
        public void Reanalyzed(StyleFinding f, XmlNode block, List<StyleFinding> fresh)
        {
            _findings.RemoveAll(x => !x.IsFixed && x.DocumentPath == null && (x.Block == block || (x.IsStale && x.Block == f.Block)));
            Add(fresh);
            Select(fresh.Count > 0 ? fresh[0] : null);
            Status = Summary() + "  Paragraph linted again. " + Plural.Of(fresh.Count, "issue") + ".";
        }

        /// <summary>The paragraph a Rewrite… of <paramref name="f"/> changes, and every open suggestion in it; null when it can't (the status says why).</summary>
        public XmlNode RewriteTarget(StyleFinding f, out List<StyleFinding> related)
        {
            related = null;
            if (f.DocumentPath != null) { Status = "Open the snippet and use Rewrite there."; return null; }
            if (_doc.TextView != TextView.None) { Status = TextViews.Refusal(_doc.TextView); return null; }
            var block = _runner.LocateElement(_doc, f);
            if (block == null) { Status = "That text is no longer in the topic. Click Lint Again."; return null; }
            var top = TextRuns.BlockOf(block);   // never a rewrite of the whole topic, or of one piece of a sentence in the body
            if (block.LocalName == "body" || (top != null && BlockSelector.InLooseText(top))) { Status = ActionRunner.LooseText; return null; }
            related = _findings.FindAll(x => !x.IsFixed && x.DocumentPath == null && Within(_runner.LocateElement(_doc, x), block));
            return block;
        }

        private static bool Within(XmlNode node, XmlNode block)
        {
            for (; node != null; node = node.ParentNode)
                if (node == block) return true;
            return false;
        }

        /// <summary>The rewrite was applied: the suggestions it resolved are done.</summary>
        public void Rewritten(List<StyleFinding> related, string appliedSummary)
        {
            foreach (var x in related) { x.IsFixed = true; RecordFeedback(x, _doc.SourcePath, "accepted", "rewrite"); }
            Sort();
            Status = Summary() + "  " + appliedSummary;
            Next();
        }

        /// <summary>The author's alt text was written: the suggestion is done (edited when it differs from the AI's).</summary>
        public void AltTextApplied(StyleFinding f, string suggestion, string alt)
        {
            f.IsFixed = true;
            RecordFeedback(f, _doc.SourcePath, suggestion != null && alt == suggestion ? "accepted" : "edited", alt);
            Sort();
            Status = Summary() + "  Alt text added as a tracked change.";
            Next();
        }

        /// <summary>
        /// At the start of a check (off the UI thread): the writer's requests to the owners. Sends any that were waiting,
        /// writes approved project exceptions into the project, and returns the outcomes not seen yet ("Approved", "Declined:
        /// note") as one notice, or null. Findings whose rule still has an open request are marked "Request sent".
        /// </summary>
        public string CheckRequests()
        {
            var team = CurrentTeam();
            if (team == null || !team.IsStrict) return null;
            try
            {
                var check = SyncRequests(team);
                _requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in check.OpenRules) _requested.Add(StructureCheck.IdOf(r));
                foreach (var f in _findings) f.RequestSent = _requested.Contains(StructureCheck.IdOf(f.RuleId ?? f.Rule ?? ""));
                return check.Notice;
            }
            catch (Exception ex) { Diagnostics.Log("requests check", ex); return null; }
        }

        /// <summary>The label the pane gives "Turn off this rule…": "Request a change…" when changes go to the owners.</summary>
        public string RuleChangeLabel()
        {
            var team = CurrentTeam();
            return team != null && team.ChangesNeedRequest ? "Request Rule Change…" : "Disable Rule…";
        }

        /// <summary>
        /// Turn off this rule…: an owner (or a team without an owners file) turns the rule off or changes its level for the
        /// guide or this project, optionally with the other rules on the same words. When the guide is read-only for this
        /// writer, or they aren't an owner, nothing is written: the change goes to the owners as a request with a reason.
        /// </summary>
        public void TurnOffRule()
        {
            var f = Current;
            if (f == null) { Status = "Select an issue whose rule you want to change."; return; }
            var team = CurrentTeam();
            if (team != null) team.Recheck();   // before any write: permissions or the owners list may have changed
            if (team != null && team.ChangesNeedRequest) { RequestChange(f, team, null); return; }
            // Owners (or a writer with no team): turn the rule off or change its level, for the team or this project.
            var rule = _runner.RuleFor(f.RuleId);
            var guide = team != null ? team.GuideRoot : null;
            var personal = team != null && team.IsPersonal;
            var described = Describe(f, rule);
            List<RuleRef> others = null;   // other rules on the same words: turning off this one would expose them
            if (rule != null)
            {
                // The twins in the guide first, then the rules this issue was merged with that the guide doesn't list as twins.
                others = new List<RuleRef>();
                foreach (var t in _runner.TwinsOf(f.RuleId))
                    if (t.Id != f.RuleId && !others.Exists(x => x.Id == t.Id)) others.Add(t);
                foreach (var o in f.AlsoRules)
                {
                    if (o.Id == f.RuleId || others.Exists(x => x.Id == o.Id)) continue;
                    var r = o.IsChecker ? null : _runner.RuleFor(o.Id);   // the rule's text, not its id
                    others.Add(new RuleRef { Id = o.Id, Layer = o.Layer, IsChecker = o.IsChecker, Name = r != null ? _runner.SourceName(r.Layer, r.Id) + " · " + r.Section + ": " + r.Text : o.Name });
                }
            }
            var choice = _host.ChooseRuleSetting(described, rule != null && guide != null, personal, others);
            if (choice == null) return;
            var path = f.DocumentPath ?? _doc.SourcePath;
            var target = choice.ForTeam ? guide : ProjectOverridesPath(path);
            var changed = new List<string>();
            var all = new List<StyleFinding> { f };
            if (others != null)
                foreach (var o in others)
                    if (o.IsChecker ? choice.AlsoCheckers.Contains(o.Id) : choice.AlsoOthers)
                        all.Add(new StyleFinding { RuleId = o.Id, Rule = o.IsChecker ? o.Id : o.Name, Layer = o.Layer, Source = "lint" });
            foreach (var one in all)
            {
                try
                {
                    // Owners only; records who and when; the writer's own guide is created on first use (never the plugin folder).
                    if (choice.ForTeam) target = SetGuideRule(team, one.RuleId, choice.Setting, choice.Reason);
                    else SetProjectRule(path, one, choice.Setting, choice.Reason, team != null ? team.Writer : null);
                    changed.Add(one.RuleId);
                }
                catch (Exception ex)
                {
                    Diagnostics.Log("Change rule", ex);
                    // A team with owners: a guide that stopped being writable (share offline, permissions changed) can still
                    // take the change as a request, with the reason already typed.
                    if (one == f && choice.ForTeam && team != null && team.IsStrict && !team.IsPersonal && ex is GuideWriteException)
                    {
                        team.ProbeGuide();
                        if (_host.Confirm("House Style couldn't write to " + (target ?? guide) + ". " + ex.Message + "\n\nNothing was changed. Send this change to the style guide owners (" +
                                          team.OwnerNames + ") as a request instead? Your reason is kept.", "Disable Rule"))
                            RequestChange(f, team, choice);
                        else Status = Summary() + "  The rule was not changed.";
                        return;
                    }
                    _host.ShowError("House Style couldn't change " + (one == f ? "the rule" : "\"" + one.Rule + "\"") + (target == null ? "." : " in " + target + "."),
                                    ex.Message + Environment.NewLine + Environment.NewLine + (one == f ? "Nothing was changed. The rule still applies." : "This rule and the ones after it were not changed. They still apply."), ex, "Disable Rule");
                    if (one == f) { Status = Summary() + "  The rule was not changed."; return; }
                    break;
                }
            }
            RecordFeedback(f, _doc.SourcePath, choice.Setting == "off" ? "rule ignored" : "rule changed", choice.Reason);
            if (choice.Setting == "off")
            {
                if (f.Layer == "ai" && f.RuleId == null)
                {
                    IgnoredAi().Add(f.Rule);
                    if (!string.IsNullOrEmpty(f.Excerpt)) IgnoredAiText().Add(new KeyValuePair<string, string>(f.Rule ?? "", f.Excerpt));
                }
                // A checker has no id: its issues are found by its name, so a ticked checker clears every one of them.
                var tickedCheckers = choice.AlsoCheckers;
                _findings.RemoveAll(x => f.RuleId != null ? x.RuleId == f.RuleId || changed.Contains(x.RuleId) || (x.RuleId == null && x.Rule != null && tickedCheckers.Contains(x.Rule)) : x.Rule == f.Rule);
                // A checker merged into the shown issue and left on still flags these words: keep its issue, named for it.
                if (f.RuleId != null)
                    foreach (var o in f.AlsoRules)
                    {
                        if (!o.IsChecker || tickedCheckers.Contains(o.Id) || _findings.Exists(x => x.RuleId == null && x.Rule == o.Id && x.Block == f.Block && x.Excerpt == f.Excerpt)) continue;
                        var kept = Clone(f);
                        kept.Rule = o.Id; kept.RuleId = null; kept.Layer = o.Layer ?? f.Layer; kept.AlsoRules = new List<RuleRef>();
                        _findings.Add(kept);
                    }
                Sort();
            }
            // Where it was written goes to the log, not the status line.
            Diagnostics.Log("Rule " + string.Join(", ", changed.ToArray()) + " set to " + choice.Setting + " in " + target);
            Status = Summary() + "  Rule" + (changed.Count > 1 ? "s" : "") + (choice.Setting == "off" ? " disabled" : " set to " + Severity.Label(choice.Setting)) +
                     (!choice.ForTeam ? " for this project."
                      : personal ? "."
                      : " for the team." + Team.CommitHint(guide)) +
                     (changed.Count < all.Count ? " " + (all.Count - changed.Count) + " could not be changed." : "");
            if (choice.Setting == "off") Raise(ReviewEvent.RuleDisabled);
        }

        /// <summary>
        /// "Request a change": asks scope, level or wording, and a reason, then sends one request to the owners. The finding
        /// stays in the list, marked "Request sent"; the writer can still skip it for now. Nothing is written to the guide or
        /// the project until an owner approves.
        /// </summary>
        public void RequestChange(StyleFinding f, Team team, RuleSettingChoice earlier)
        {
            if (f == null || team == null) return;
            var rule = _runner.RuleFor(f.RuleId);
            var path = f.DocumentPath ?? _doc.SourcePath;
            var overrides = ProjectOverridesPath(path);
            var editable = rule != null && rule.Layer != "google";   // Google rules are generated: owners change them with a level, not words
            var choice = _host.ChooseRequest(new RequestQuestion
            {
                RuleText = Describe(f, rule),
                Notice = "This goes to the style guide owners (" + team.OwnerNames + "). You see their answer the next time you lint." +
                         (team.AccessNotice == null ? "" : Environment.NewLine + team.AccessNotice),
                CanAskTeam = rule != null, CanAskProject = overrides != null,
                Wording = editable ? rule.Text : null,
                Reason = earlier != null ? earlier.Reason : null, Setting = earlier != null ? earlier.Setting : null,
                ForProject = earlier != null ? !earlier.ForTeam : rule == null
            });
            if (choice == null) return;
            var reason = (choice.Reason ?? "").Trim();
            if (reason.Length == 0) { Status = Summary() + "  Not sent. Add a reason for the owners."; return; }
            if (choice.ForTeam && rule == null) choice.ForTeam = false;
            if (!choice.ForTeam && overrides == null) { Status = Summary() + "  Not sent. This topic isn't in a Flare project."; return; }
            var wording = choice.ForTeam && editable && !string.IsNullOrEmpty(choice.Wording) && choice.Wording.Trim() != rule.Text.Trim() ? choice.Wording.Trim() : null;
            choice.Reason = reason;
            var r = RuleChanges.RuleRequest(team, choice, f.RuleId, f.Rule, f.Layer, rule != null ? rule.Text : null, RuleFile(rule), path, wording);
            if (!choice.ForTeam) r.Project = RuleChanges.ProjectName(overrides);
            if (!string.IsNullOrEmpty(f.Excerpt)) r.Evidence.Add("\"" + f.Excerpt + "\" (" + System.IO.Path.GetFileName(path ?? "") + ")");
            string problem;
            try { problem = SendRequest(team, r); }
            catch (Exception ex)
            {
                Diagnostics.Log("Send request", ex);
                _host.ShowError("House Style couldn't send your request.", ex.Message + Environment.NewLine + Environment.NewLine + "Your reason: " + reason, ex, "Request Rule Change");
                return;
            }
            RecordFeedback(f, _doc.SourcePath, "request", reason);
            Raise(ReviewEvent.RuleDisabled);   // the writer's way to disable a rule in a team with owners
            var key = StructureCheck.IdOf(f.RuleId ?? f.Rule ?? "");
            _requested.Add(key);
            foreach (var x in _findings) if (StructureCheck.IdOf(x.RuleId ?? x.Rule ?? "") == key) x.RequestSent = true;
            Sort();
            if (problem != null)
            {
                _host.ShowError("Your request is saved but not sent yet (" + problem + ").",
                                "House Style sends it the next time you lint, once the requests folder is available. Check the team feedback folder in Settings.", null, "Request Rule Change");
                Status = Summary() + "  Request saved. It's sent the next time you lint.";
                return;
            }
            Status = Summary() + "  Request sent to the style guide owners (" + team.OwnerNames + "). The issue stays here until they decide.";
        }

        private string Describe(StyleFinding f, GuideRule rule)
        {
            return rule != null ? _runner.SourceName(rule.Layer, rule.Id) + " · " + rule.Section + ": " + rule.Display : "\"" + f.Rule + "\" (" + (f.Layer == "ai" ? "AI judgment" : _runner.SourceName(f.Layer, f.RuleId)) + ")";
        }

        /// <summary>The guide topic a rule is written in (a local file), or null.</summary>
        public static string RuleFile(GuideRule rule)
        {
            if (rule == null) return null;
            // A rule read from the saved copy of a team guide that can't be reached has no topic to open or to send (#246).
            if (GuideCopy.IsCopy(rule.Source)) return null;
            if (!string.IsNullOrEmpty(rule.Source) && System.IO.File.Exists(rule.Source)) return rule.Source;
            try
            {
                var file = !string.IsNullOrEmpty(rule.Link) && rule.Link.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? new Uri(rule.Link).LocalPath : null;
                return GuideCopy.IsCopy(file) ? null : file;
            }
            catch (UriFormatException) { return null; }
        }

        // ---- helpers ----------------------------------------------------------------------------

        /// <summary>Where a rule comes from when its guide isn't known: Google, Style guide, This project, AI.</summary>
        public static string SourceName(string layer)
        {
            switch ((layer ?? "").ToLowerInvariant())
            {
                case "google": return "Google";
                case "company": return "Style guide";
                case "project": return "This project";
                case "ai": return "AI";
                case "structure": return "Built-in checks";
                default: return Cap(layer ?? "");
            }
        }

        private static string Cap(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        /// <summary>Cuts <paramref name="s"/> to <paramref name="n"/> characters with an ellipsis.</summary>
        public static string Shorten(string s, int n) { s = s ?? ""; return s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        private HashSet<string> IgnoredAi()
        {
            if (_ignoredAi == null) _ignoredAi = IgnoredAiRules(_doc.SourcePath);
            return _ignoredAi;
        }

        private List<KeyValuePair<string, string>> IgnoredAiText()
        {
            if (_ignoredAiTexts == null) _ignoredAiTexts = IgnoredAiTexts(_doc.SourcePath);
            return _ignoredAiTexts;
        }

        /// <summary>The document a finding lives in: the topic, or its snippet (opened in the editor on demand).</summary>
        private IDocumentAdapter DocOf(StyleFinding f, bool open)
        {
            var path = f.DocumentPath ?? _doc.SourcePath;
            if (open && path != null && (!_project || IsOpenablePath(path)))
            {
                // Opening a file that is in the Internal Text Editor puts a second, saved-only copy of it beside the writer's.
                var asText = OpenedDocument == null ? null : OpenedDocument(path);
                if (asText != null && asText.TextView == TextView.InternalTextEditor) return asText;
                var opened = _host.OpenDocument(path);
                if (opened != null && f.DocumentPath == null) return _doc; // keep the adapter whose DOM the findings came from
                if (opened != null) return opened;
            }
            return f.DocumentPath == null ? _doc : null;
        }

        private static List<List<StyleFinding>> GroupByDocument(List<StyleFinding> findings)
        {
            var groups = new List<List<StyleFinding>>();
            foreach (var f in findings)
            {
                var g = groups.Find(x => x[0].DocumentPath == f.DocumentPath);
                if (g == null) groups.Add(g = new List<StyleFinding>());
                g.Add(f);
            }
            groups.Sort((a, b) => (a[0].DocumentPath == null ? 0 : 1).CompareTo(b[0].DocumentPath == null ? 0 : 1));
            return groups;
        }

        private static StyleFinding Clone(StyleFinding f)
        {
            return new StyleFinding
            {
                Source = f.Source, Rule = f.Rule, Severity = f.Severity, Excerpt = f.Excerpt, Suggestion = f.Suggestion, Replacement = f.Replacement,
                Before = f.Before, Block = f.Block, Place = f.Place, Layer = f.Layer, Link = f.Link, RuleId = f.RuleId, RuleLayer = f.RuleLayer, RuleSection = f.RuleSection, RuleText = f.RuleText, AlsoRules = f.AlsoRules,
                DocumentPath = f.DocumentPath, Variable = f.Variable, Section = f.Section, Order = f.Order
            };
        }
    }
}

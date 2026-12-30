using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Llm;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>
    /// Stale state after a second action. One long-lived review pane and editor take a long, seeded mix of everything a writer
    /// does with the pane (Change, Change All, Fix All, Change All Issues, Ignore, Restore, Mark as Fixed, Reopen, Lint Again,
    /// Review Again with AI, Live check, Fix Grammar, Ctrl+Z, Ctrl+Y, save and reopen), and after every step the pane must
    /// agree with the topic and with a brand-new pane on the same text. Offline: the AI's answers are scripted.
    ///
    /// A failure names its case and seed and prints its script. Set <see cref="ReplayCase"/>, <see cref="ReplaySeed"/> and
    /// <see cref="ReplayLiveCheck"/> to run that seed alone, or give the script to a row of
    /// <see cref="AKnownFaultStillHappens"/>.
    ///
    /// The test keeps its own record of Ignore and Restore and holds the pane and a new pane to it.
    ///
    /// Random sequences are kept off the known faults' shapes, so these go untried there. With the seeds below:
    /// Ignore leaves out issues that have an identical one (12 of 39 rows offered in "structures", 10 of 61 in "variables").
    /// Undo is not done while two identical issues are shown as changed (6 of 16 tries in "sync", 3 of 11 in "structures"),
    /// or in the topic when it would take away an open issue's words (1 of 11 in "variables" and in "distinct").
    /// Change leaves out a snippet issue whose change would take away another's words (2 of 21 rows in "snippet").
    /// "distinct" has no identical issues, so Ignore and twin Undo are unrestricted there. A "You fixed" status after Ctrl+Y
    /// is not judged.
    /// </summary>
    public class ReviewFastCheck
    {
        private const string ReplayCase = "distinct";
        private const int ReplaySeed = 3;
        private const bool ReplayLiveCheck = false;

        // With the replay below, one seed for each topic: ones that do every operation often enough to meet the minimums.
        [Theory]
        [InlineData("variables", 2, true)]
        [InlineData("structures", 8, false)]
        [InlineData("snippet", 3, false)]
        [InlineData("payment", 8, false)]
        [InlineData("sync", 2, false)]
        [InlineData("distinct", 2, false)]
        public void ALongMixedSession_AgreesWithTheTopicAndAFreshPane(string topic, int seed, bool liveCheck)
        {
            using (var run = new Session(topic, liveCheck))
            {
                run.Random(seed);
                if (topic == "distinct")
                {
                    Assert.Equal(0, run.SteeredAway["ignore twin"]);
                    Assert.Equal(0, run.SteeredAway["undo twin"]);
                }
            }
        }

        /// <summary>
        /// Faults the check found on main, each as its shortest replay. The check asserts they still happen, so the entry
        /// fails when one is fixed: then delete the entry and its steering (<see cref="Session.SteeredAway"/>).
        /// </summary>
        [Theory]
        // #642 (related to #557). Two identical issues: Ignore keeps one in Ignored Issues for both. Ignoring the second loses
        // it from the pane, and with one ignored the pane still lists the other where a new check does not.
        [InlineData("twins", false, "counts", "had 4 issues and now has 2 listed and 1 ignored", new[] { "Ignore:Please c#0", "Ignore:Please c#0" })]
        // #557. The same words twice in a paragraph: after Ctrl+Z the undone row still shows as changed, because the other
        // place's new text looks like its own.
        [InlineData("same-words", false, "undone", "still shows as changed after its change was undone",
                    new[] { "Change:dialog box#0", "Undo:topic.htm", "Redo:topic.htm", "FixAll", "Undo:topic.htm" })]
        // #643 (the family of #609). A row a lint found in changed text shows as fixed by the writer when that change is
        // undone, and the pane says "You fixed 1 issue." With Live check, and the same after Lint Again.
        [InlineData("twins", true, "typed", "You fixed 1 issue", new[] { "Ignore:click on#1", "ChangeAllIssues", "Undo:topic.htm" })]
        // #643 without Live check: Lint Again finds the row in the changed text.
        [InlineData("twins", false, "typed", "You fixed 1 issue", new[] { "Ignore:click on#1", "ChangeAllIssues", "LintAgain", "Undo:topic.htm" })]
        // #613. An alt text issue found by Lint Again shows as fixed when the words next to the picture change.
        [InlineData("structures", false, "still there", "structure:alt-text",
                    new[] { "Change:e.g.#0", "Undo:topic.htm", "LintAgain", "Redo:topic.htm" })]
        // #644. A change in a snippet takes away the words of another open issue there, which stays open instead of saying
        // that the text changed.
        [InlineData("snippet-overlap", false, "gone", "[click on]\" tip.flsnp is open and its words are not in the file", new[] { "Change:Please c#0" })]
        public void AKnownFaultStillHappens(string topic, bool liveCheck, string invariant, string says, string[] script)
        {
            using (var run = new Session(topic, liveCheck))
            {
                var fault = Assert.Throws<Violation>(() => run.Run(script));
                Assert.Equal(invariant, fault.Invariant);
                Assert.Contains(says, fault.Message);
            }
        }

        /// <summary>Replays one case and seed on its own.</summary>
        [Fact]
        public void ReplayOneSeed()
        {
            using (var run = new Session(ReplayCase, ReplayLiveCheck)) run.Random(ReplaySeed);
        }

        // ---- the topics ----------------------------------------------------------------------------

        private sealed class Topic
        {
            public string Project, Path, Body;
            public string[] Snippet;   // path, body
            public bool Grammar;       // has errors Fix Grammar corrects
            /// <summary>The small topics also run the scripted AI review; on the long corpus topics it is most of the run time.</summary>
            public bool Ai { get { return Project == null; } }
        }

        private const string Product = "General.ProductName";

        private static Topic TopicOf(string name)
        {
            switch (name)
            {
                case "variables":
                    return new Topic
                    {
                        Grammar = true,
                        Body = "<h1>Getting started</h1>" +
                               "<p><MadCap:variable name=\"General.ProductName\" /> will allow you to utilize the menu in order to continue. Please click on the screen.</p>" +
                               "<p>In order to start, open <MadCap:variable name=\"General.ProductName\" /> and choose <b>Settings</b>. Then please click on <a href=\"guide.htm\">the setup guide</a>.</p>" +
                               "<p>You will recieve a email. You can <i>utilize</i> it in order to sign in.</p>" +
                               "<p>Please utilize the menu.</p>" +
                               "<ul><li><p>Click on <b>Save</b> in order to keep your work, e.g. a draft.</p></li><li><p>Please utilize the search box via the toolbar.</p></li></ul>" +
                               "<p>Utilize filters, e.g. dates, in order to narrow the list.</p><p>Please click on a row in order to open it.</p>"
                    };
                case "structures":
                    return new Topic
                    {
                        Grammar = true,
                        Body = "<h1>Share a folder</h1><p>Clicking on the icon, e.g. the star, will share the folder.</p>" +
                               "<p><img src=\"../Resources/Images/share.png\" /></p>" +
                               "<ol><li><p>Please click on <b>Share</b> in order to continue.</p></li><li><p>Please click on <b>Share</b> in order to continue.</p></li>" +
                               "<li><p>You will recieve a link.</p></li></ol>" +
                               "<table><tr><th><p>Field</p></th><th><p>Use</p></th></tr><tr><td><p>Name</p></td><td><p>Utilize a short name, e.g. Sales.</p></td></tr></table>" +
                               "<p>The screen will display the menu via the toolbar.</p>" +
                               "<p>Please utilize the filters in order to find files, e.g. reports.</p>" +
                               "<p>You can utilize the search box, e.g. for names.</p><p>Please click on a tile via the toolbar.</p>"
                    };
                // No two issues are alike (rule, words and words before them), so nothing is steered away from Ignore here.
                case "distinct":
                    return new Topic
                    {
                        Grammar = true,
                        Body = "<h1>Export a report</h1><p>Please utilize the menu in order to open a report.</p>" +
                               "<p>To print, please click on the printer icon, e.g. the small one.</p>" +
                               "<p>Clerks utilize filters via the toolbar.</p>" +
                               "<p>You will recieve a email. Select <b>Done</b> in order to close it.</p>" +
                               "<p>The screen will display the totals.</p>" +
                               "<ul><li><p>Managers can utilize exports, e.g. for audits.</p></li><li><p>Click on <b>Export</b> to finish.</p></li></ul>" +
                               "<p>Open the menu in order to sign out.</p>"
                    };
                case "snippet":
                    return new Topic
                    {
                        Body = "<h1>Reports</h1><p>Please utilize the menu in order to open a report.</p>" +
                               "<MadCap:snippetBlock src=\"Resources/Snippets/tip.flsnp\" />" +
                               "<ul><li><p>The report will display on the screen.</p></li><li><p>Click on <b>Export</b>, e.g. to PDF.</p></li></ul>",
                        Snippet = new[] { "Content/Resources/Snippets/tip.flsnp", "<p>Please click on the icon in order to utilize filters.</p>" }
                    };
                case "payment":
                    return new Topic { Project = "v2/legacy", Path = "Content/Invoices/RecordAPayment.htm" };
                case "sync":
                    return new Topic { Project = "v2/end-user-help", Path = "Content/groupware/sync-windows10.htm" };
                case "twins":
                    return new Topic { Body = "<ol><li><p>Please click on <b>Share</b>.</p></li><li><p>Please click on <b>Share</b>.</p></li></ol>" };
                case "same-words":
                    return new Topic { Body = "<p>Scroll to the bottom of the dialog box. Scroll to the bottom of the dialog box.</p>" };
                case "snippet-overlap":
                    return new Topic { Body = "<p>Reports.</p><MadCap:snippetBlock src=\"Resources/Snippets/tip.flsnp\" />",
                                       Snippet = new[] { "Content/Resources/Snippets/tip.flsnp", "<p>Please click on the icon.</p>" } };
                default: throw new ArgumentException(name);
            }
        }

        // ---- the operations ------------------------------------------------------------------------

        private enum Op { Change, ChangeAll, FixAll, ChangeAllIssues, Ignore, Restore, MarkFixed, Reopen, Undo, Redo, LintAgain, AskAgain, FixGrammar, SaveReopen }

        /// <summary>How often each operation is dealt into a sequence.</summary>
        private static readonly Dictionary<Op, int> Deck = new Dictionary<Op, int>
        {
            { Op.Change, 9 }, { Op.ChangeAll, 4 }, { Op.FixAll, 3 }, { Op.ChangeAllIssues, 2 }, { Op.Ignore, 5 }, { Op.Restore, 4 }, { Op.MarkFixed, 3 },
            { Op.Reopen, 3 }, { Op.Undo, 10 }, { Op.Redo, 5 }, { Op.LintAgain, 4 }, { Op.AskAgain, 1 }, { Op.FixGrammar, 2 }, { Op.SaveReopen, 1 }
        };

        /// <summary>The fewest times a random sequence must really do each operation.</summary>
        private static readonly Dictionary<Op, int> Minimum = new Dictionary<Op, int>
        {
            { Op.Change, 4 }, { Op.ChangeAll, 1 }, { Op.FixAll, 1 }, { Op.ChangeAllIssues, 1 }, { Op.Ignore, 3 }, { Op.Restore, 2 }, { Op.MarkFixed, 1 }, { Op.Reopen, 1 },
            { Op.Undo, 4 }, { Op.Redo, 2 }, { Op.LintAgain, 2 }, { Op.AskAgain, 1 }, { Op.SaveReopen, 1 }
        };

        private sealed class Violation : Exception
        {
            public readonly string Invariant;
            public Violation(string invariant, string detail) : base(invariant + ": " + detail) { Invariant = invariant; }
        }

        /// <summary>One undo step of one file: the file before and after it.</summary>
        private sealed class Step { public string Before, After; }

        private sealed class Session : IDisposable
        {
            private readonly string _name;
            private readonly Topic _topic;
            /// <summary>Settings > Live check: after every change the pane gets a fresh lint of the topic.</summary>
            private readonly bool _live;
            private readonly ReviewFixture _fx;
            private readonly ScriptedLlmClient _llm;
            private ReviewCache _cache = new ReviewCache();
            /// <summary>The new panes' engine: never the long-lived one.</summary>
            private static readonly StyleEngine FreshStyle = new StyleEngine(new[] { Repo.StyleGuide }, Repo.StyleGuide);
            private string _checked;
            private ReviewSession _fresh;
            private readonly Dictionary<string, Stack<Step>> _undo = new Dictionary<string, Stack<Step>>();
            private readonly Dictionary<string, Stack<Step>> _redo = new Dictionary<string, Stack<Step>>();
            private readonly Dictionary<string, string> _epochStart = new Dictionary<string, string>();
            /// <summary>Rows shown as changed by House Style, with the file and undo depth of the change.</summary>
            private readonly Dictionary<StyleFinding, KeyValuePair<string, int>> _appliedAt = new Dictionary<StyleFinding, KeyValuePair<string, int>>();
            private readonly List<string> _script = new List<string>();
            private readonly List<BatchResult> _batches = new List<BatchResult>();
            private readonly List<string> _said = new List<string>();
            private HashSet<string> _baselineErrors;
            private int _total;
            // The writer's decisions as this test made them, whatever the pane or dismissed.json says. The value: an AI row.
            private readonly Dictionary<string, bool> _ignoredByMe = new Dictionary<string, bool>(StringComparer.Ordinal);
            private readonly Dictionary<string, bool> _restoredByMe = new Dictionary<string, bool>(StringComparer.Ordinal);
            /// <summary>Ignored while an identical issue existed (the first known fault): the pane cannot keep those apart.</summary>
            private readonly HashSet<string> _twinsIgnored = new HashSet<string>(StringComparer.Ordinal);
            private string _justIgnored;
            private HashSet<string> _listedIgnored = new HashSet<string>(StringComparer.Ordinal);
            /// <summary>A new pane's check at the last Lint Again, with the AI review on the topics that have it.</summary>
            private ReviewSession _atLint;
            private ReviewSession _freshRaw;

            /// <summary>How often each known fault's shape was kept out of a random sequence.</summary>
            public readonly Dictionary<string, int> SteeredAway = new Dictionary<string, int> { { "ignore twin", 0 }, { "undo twin", 0 }, { "undo after lint", 0 }, { "snippet overlap", 0 } };

            private bool Steer(string fault, bool avoid)
            {
                if (avoid) SteeredAway[fault]++;
                return avoid;
            }

            /// <summary>
            /// Ignore of an issue that has an identical one, listed or ignored (same file, rule, words and words before them).
            /// The pane ignores one; Restore and Check again treat the two as one (the first known fault).
            /// </summary>
            private bool HasTwin(StyleFinding f)
            {
                var key = Dismissals.Key(f, _fx.Doc.SourcePath);
                return _fx.Session.Findings.Concat(_fx.Session.Ignored).Any(x => x != f && !x.IsFixed && Dismissals.Key(x, _fx.Doc.SourcePath) == key);
            }

            /// <summary>
            /// Undo while a row shown as changed has, in the same paragraph, another changed row with the same rule, words and
            /// 12 characters before them (#557).
            /// </summary>
            private bool ChangedTwins()
            {
                return _fx.Session.Findings.Where(f => f.IsFixed && f.Written).GroupBy(f => new { f.DocumentPath, f.RuleId, f.Block, Key = HandFixes.ContextKey(f) })
                                .Any(g => g.Count() > 1);
            }

            /// <summary>Undo that takes away the words of a row not shown as fixed: a lint found them in changed text (#609's family).</summary>
            private bool UndoTakesWordsOfARow()
            {
                var stack = Stack(_undo, _fx.Doc.SourcePath);
                if (stack.Count == 0) return false;
                var before = new XmlDocument { PreserveWhitespace = true };
                before.LoadXml(stack.Peek().Before);
                var then = HandFixes.ScopeText(BlockSelector.FindBody(before));
                var now = HandFixes.ScopeText(BlockSelector.FindBody(_fx.Doc.Document));
                return _fx.Session.Findings.Any(f => !f.IsFixed && f.DocumentPath == null && !string.IsNullOrEmpty(f.Excerpt) &&
                                                     HandFixes.Count(then, f.Excerpt) < HandFixes.Count(now, f.Excerpt));
            }

            /// <summary>Change in a snippet that would take away the words of another open row there.</summary>
            private bool BreaksAnotherSnippetRow(StyleFinding f)
            {
                if (f.DocumentPath == null) return false;
                var text = HandFixes.ScopeText(BlockSelector.FindBody(DocAt(f.DocumentPath).Document));
                var at = text.IndexOf(f.Before + f.Excerpt, StringComparison.Ordinal);
                if (at < 0) return false;
                var after = text.Substring(0, at + f.Before.Length) + f.Replacement + text.Substring(at + f.Before.Length + f.Excerpt.Length);
                return _fx.Session.Open().Any(x => x != f && x.DocumentPath == f.DocumentPath && !after.Contains(x.Excerpt));
            }

            public readonly Dictionary<Op, int> Done = Enum.GetValues(typeof(Op)).Cast<Op>().ToDictionary(o => o, o => 0);

            public Session(string name, bool liveCheck)
            {
                _name = name;
                _live = liveCheck;
                _topic = TopicOf(name);
                _llm = ScriptedReview.Review(
                    new ScriptedReview.Flag { Excerpt = "screen", Replacement = "window" },
                    new ScriptedReview.Flag { Excerpt = "menu", Rule = "Clarity" });
                _llm.WhenTask("rewrite", "{\"changes\":[],\"needs_restructure\":false,\"note\":\"\"}");
                // The workspace holds a lock every other test waits for, so a throw anywhere below has to let go of it.
                var ws = _topic.Project != null ? ReviewFixture.Corpus(_topic.Project) : FakeWorkspace.Empty();
                try
                {
                    if (_topic.Project == null)
                    {
                        ws.WriteFile("Content/topic.htm", string.Format(ReviewFixture.Wrapper, _topic.Body));
                        if (_topic.Snippet != null) ws.WriteFile(_topic.Snippet[0], string.Format(ReviewFixture.Wrapper, _topic.Snippet[1]));
                        ws.Variables[Product] = "Contoso Desk";
                    }
                    _fx = new ReviewFixture(null, _topic.Path ?? "Content/topic.htm", _llm, false, ws);
                    // The writer has the snippet open in its own tab.
                    if (_topic.Snippet != null) _fx.Ws.Open(_topic.Snippet[0]);
                    foreach (var doc in Docs()) _epochStart[doc.SourcePath] = doc.Xml;
                    _baselineErrors = new HashSet<string>(ValidityErrors(_fx.Original), StringComparer.Ordinal);
                    Attach();
                    LintAgain(false);
                    _atLint = Fresh(_topic.Ai);
                    Compare("The first check", _fx.Session, _atLint);
                    Verify(null);
                }
                catch
                {
                    try { if (_fx != null) _fx.Session.WatchWrites(false); }
                    finally { ws.Dispose(); }
                    throw;
                }
            }

            public void Dispose()
            {
                try { _fx.Session.WatchWrites(false); }
                finally { _fx.Dispose(); }
            }

            private IList<FlareSimDocument> Docs() { return _fx.Ws.OpenDocuments; }

            private FlareSimDocument DocAt(string path) { return Docs().Single(d => string.Equals(d.SourcePath, path, StringComparison.OrdinalIgnoreCase)); }

            /// <summary>The wiring the Flare pane adds to a new session.</summary>
            private void Attach()
            {
                _fx.Session.OpenedDocument = p => Docs().FirstOrDefault(d => string.Equals(Path.GetFullPath(d.SourcePath), Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase));
                _fx.Session.BatchReported += _batches.Add;
                _fx.Session.StatusChanged += _said.Add;
                _fx.Session.WatchWrites(true);
            }

            // ---- running ---------------------------------------------------------------------------

            public void Random(int seed)
            {
                var random = new Random(seed * 7919 + _name.Length);
                var deck = Deck.SelectMany(kv => Enumerable.Repeat(kv.Key, kv.Value)).OrderBy(o => random.Next()).ToList();
                var putBack = 0;
                while (deck.Count > 0)
                {
                    var op = deck[0];
                    deck.RemoveAt(0);
                    var target = Pick(op, random);
                    if (target == null)
                    {
                        // Nothing to do it to yet (no ignored issue to restore, say): dealt again later.
                        if (putBack++ < 150 && deck.Count > 0) deck.Insert(random.Next(1, deck.Count + 1), op);
                        continue;
                    }
                    Do(op, target, "seed " + seed);
                }
                var said = "case " + _name + ", seed " + seed + ": " + string.Join(", ", Done.Select(kv => kv.Key + " " + kv.Value).ToArray()) + "\nSteered away: " +
                           string.Join(", ", SteeredAway.Select(kv => kv.Key + " " + kv.Value).ToArray()) + "\n" + Script();
                Assert.True(_script.Count >= 40 && _script.Count <= 80, "Did " + _script.Count + " steps. " + said);
                foreach (var kv in Minimum.Where(m => m.Key != Op.AskAgain || _topic.Ai))
                    Assert.True(Done[kv.Key] >= kv.Value, "Did " + kv.Key + " only " + Done[kv.Key] + " times. " + said);
                if (_topic.Grammar) Assert.True(Done[Op.FixGrammar] >= 1, "Fix Grammar never changed anything. " + said);
                Guard("end", "seed " + seed, () => UndoEverything());
            }

            public void Run(params string[] script)
            {
                foreach (var line in script)
                {
                    var at = line.IndexOf(':');
                    Do((Op)Enum.Parse(typeof(Op), at < 0 ? line : line.Substring(0, at)), at < 0 ? "" : line.Substring(at + 1), "replay");
                }
                Guard("end", "replay", () => UndoEverything());
            }

            private string Script() { return "Script: \"" + string.Join("\", \"", _script.Select(s => s.Replace("\\", "\\\\").Replace("\"", "\\\"")).ToArray()) + "\""; }

            private void Do(Op op, string target, string from)
            {
                _script.Add(target.Length == 0 ? op.ToString() : op + ":" + target);
                Guard(op.ToString(), from, () =>
                {
                    Act(op, target);
                    Done[op]++;
                    Verify(op);
                });
            }

            private void Guard(string what, string from, Action body)
            {
                Func<string> where = () => "case " + _name + ", " + from + ", step " + _script.Count + " (" + what + ")\n" + Script();
                try { body(); }
                catch (Violation v) { throw new Violation(v.Invariant, v.Message.Substring(v.Invariant.Length + 2) + "\n" + where()); }
                catch (Exception ex) { throw new Violation("exception", ex + "\n" + where()); }
            }

            // ---- choosing --------------------------------------------------------------------------

            /// <summary>The rows an operation can be done to, in the list's order.</summary>
            private List<StyleFinding> Candidates(Op op)
            {
                var s = _fx.Session;
                switch (op)
                {
                    // Not variable rows: the fake editor's InsertVariable writes the variable's value as text, where Flare writes a
                    // MadCap:variable, so the same issue would be found again. That is the fake's limit, not the product's.
                    case Op.Change: return s.Visible().FindAll(f => f.CanFix && f.Kind != "variable");
                    case Op.ChangeAll: return s.Visible().FindAll(f => s.ChangeAllCandidates(f).Count > 0);
                    case Op.Ignore:
                    case Op.MarkFixed: return s.Visible();
                    case Op.Restore: return s.Ignored.ToList();
                    case Op.Reopen: return s.Findings.Where(s.CanReopen).ToList();
                    default: throw new ArgumentException(op.ToString());
                }
            }

            /// <summary>Text blocks Fix Grammar corrects something in.</summary>
            private List<XmlNode> GrammarBlocks()
            {
                return BlockSelector.FindBody(_fx.Doc.Document).SelectNodes(".//*[local-name()='p']").Cast<XmlNode>()
                                    .Where(p => AcceptedText(p).Contains("recieve") || AcceptedText(p).Contains("a email")).ToList();
            }

            private static string AcceptedText(XmlNode node) { return string.Concat(AcceptedView.Of(new List<XmlNode> { node }).Select(n => n.InnerText).ToArray()); }

            /// <summary>What to do the operation to, as the script writes it; null when there is nothing.</summary>
            private string Pick(Op op, Random random)
            {
                var s = _fx.Session;
                switch (op)
                {
                    case Op.FixAll: return s.FixAllCandidates().Count > 0 ? "" : null;
                    case Op.ChangeAllIssues: return s.WriteAllCandidates().Count > 0 ? "" : null;
                    case Op.Undo:
                    case Op.Redo:
                        var stacks = (op == Op.Undo ? _undo : _redo).Where(kv => kv.Value.Count > 0).Select(kv => Path.GetFileName(kv.Key)).OrderBy(n => n, StringComparer.Ordinal).ToList();
                        if (op == Op.Undo && stacks.Count > 0 && Steer("undo twin", ChangedTwins())) return null;
                        if (op == Op.Undo && stacks.Contains(Path.GetFileName(_fx.Doc.SourcePath)) && Steer("undo after lint", UndoTakesWordsOfARow()))
                            stacks.Remove(Path.GetFileName(_fx.Doc.SourcePath));
                        return stacks.Count == 0 ? null : stacks[random.Next(stacks.Count)];
                    case Op.FixGrammar:
                        var blocks = GrammarBlocks();
                        return blocks.Count == 0 ? null : random.Next(blocks.Count).ToString();
                    case Op.AskAgain: return _topic.Ai ? "" : null;
                    case Op.LintAgain:
                    case Op.SaveReopen: return "";
                    default:
                        var rows = Candidates(op);
                        var dealt = rows.Where(x => !(op == Op.Ignore && Steer("ignore twin", HasTwin(x))) &&
                                                    !(op == Op.Change && Steer("snippet overlap", BreaksAnotherSnippetRow(x)))).ToList();
                        if (dealt.Count == 0) return null;
                        var f = dealt[random.Next(dealt.Count)];
                        return f.Excerpt + "#" + rows.Where(x => x.Excerpt == f.Excerpt).ToList().IndexOf(f);
                }
            }

            private StyleFinding Row(Op op, string target)
            {
                var at = target.LastIndexOf('#');
                var rows = Candidates(op).Where(f => f.Excerpt == target.Substring(0, at)).ToList();
                var n = int.Parse(target.Substring(at + 1));
                if (n >= rows.Count) throw new Violation("script", "no row for " + op + ":" + target);
                return rows[n];
            }

            // ---- doing -----------------------------------------------------------------------------

            private void LintAgain(bool askAgain)
            {
                int calls;
                if (_topic.Ai) _fx.PaneCheck(_cache, out calls, null, askAgain);
                else _fx.LintOnlyCheck();
            }

            private void Act(Op op, string target)
            {
                var s = _fx.Session;
                var before = Docs().ToDictionary(d => d.SourcePath, d => new Step { Before = d.Xml });
                var depths = Docs().ToDictionary(d => d.SourcePath, d => d.UndoCount);
                var writtenBefore = s.Findings.Count(f => f.IsFixed && f.Written);
                _batches.Clear();
                switch (op)
                {
                    case Op.Change:
                        s.Select(Row(op, target));
                        var outcome = s.Accept();
                        if (outcome != AcceptOutcome.Applied && outcome != AcceptOutcome.Stale && outcome != AcceptOutcome.NotApplied && outcome != AcceptOutcome.WentTo)
                            throw new Violation("change", "Change answered " + outcome);
                        break;
                    case Op.ChangeAll: s.Select(Row(op, target)); s.ChangeAll(); break;
                    case Op.FixAll: s.FixAll(); break;
                    case Op.ChangeAllIssues: s.WriteAll(); break;
                    case Op.Ignore:
                        var ignoring = Row(op, target);
                        var id = Identity(ignoring);
                        var twin = s.Findings.Concat(s.Ignored).Count(x => !x.IsFixed && Identity(x) == id) > 1;
                        s.Select(ignoring);
                        s.Reject("fine here");
                        _restoredByMe.Remove(id);
                        _justIgnored = id;
                        if (twin) { _twinsIgnored.Add(id); _ignoredByMe.Remove(id); }
                        else _ignoredByMe[id] = ignoring.Source == "ai";
                        break;
                    case Op.Restore:
                        var restoring = Row(op, target);
                        var back = Identity(restoring);
                        s.Restore(new[] { restoring });
                        _ignoredByMe.Remove(back);
                        _restoredByMe[back] = restoring.Source == "ai";
                        if (s.Ignored.Any(x => Identity(x) == back) || !s.Findings.Any(x => Identity(x) == back))
                            throw new Violation("ignored", back + " was restored and is not back in the list");
                        break;
                    case Op.MarkFixed: s.Select(Row(op, target)); s.MarkFixed(); break;
                    case Op.Reopen: s.Select(Row(op, target)); s.ReopenCurrent(); break;
                    case Op.Undo:
                    case Op.Redo:
                        UndoOrRedo(op, target);
                        AfterEdit();
                        return;
                    case Op.LintAgain:
                    case Op.AskAgain:
                        LintAgain(op == Op.AskAgain);
                        _atLint = Fresh(_topic.Ai);
                        Compare("Lint Again in the long-lived pane", s, _atLint);
                        return;
                    case Op.FixGrammar: FixGrammar(int.Parse(target)); break;
                    case Op.SaveReopen: SaveReopen(); _atLint = Fresh(_topic.Ai); return;
                }

                // Everything the plugin writes is one Ctrl+Z in each file it writes in, and nothing else changes a file.
                var changed = false;
                foreach (var doc in Docs())
                {
                    var step = before[doc.SourcePath];
                    var steps = doc.UndoCount - depths[doc.SourcePath];
                    if (steps == 0)
                    {
                        if (doc.Xml != step.Before) throw new Violation("undo", Path.GetFileName(doc.SourcePath) + " changed with no undo step");
                        continue;
                    }
                    if (steps != 1) throw new Violation("undo", op + " made " + steps + " undo steps in " + Path.GetFileName(doc.SourcePath));
                    step.After = doc.Xml;
                    Stack(_undo, doc.SourcePath).Push(step);
                    Stack(_redo, doc.SourcePath).Clear();
                    changed = true;
                }
                if (op == Op.FixGrammar && !changed) throw new Violation("script", "Fix Grammar changed nothing");
                var reported = _batches.Sum(b => b.FixesApplied);
                var shown = s.Findings.Count(f => f.IsFixed && f.Written) - writtenBefore;
                if ((op == Op.FixAll || op == Op.ChangeAll) && reported != shown)
                    throw new Violation("fixed count", "the batch made " + reported + " changes and " + shown + " more rows show as changed");
                if (changed) AfterEdit();
            }

            /// <summary>What the pane does a moment after the topic changes.</summary>
            private void AfterEdit()
            {
                List<StyleFinding> lint = null;
                if (_live)
                {
                    // As Live check lints: the whole topic, without its snippets.
                    var blocks = _fx.Runner.PickAllBlocks(_fx.Doc);
                    lint = _fx.Runner.Lint(blocks);
                    lint.AddRange(_fx.Runner.StructureFindings(blocks));
                }
                _fx.Session.AfterEdit(lint);
            }

            private static Stack<Step> Stack(Dictionary<string, Stack<Step>> all, string path)
            {
                Stack<Step> s;
                if (!all.TryGetValue(path, out s)) all[path] = s = new Stack<Step>();
                return s;
            }

            private void UndoOrRedo(Op op, string file)
            {
                var doc = Docs().Single(d => Path.GetFileName(d.SourcePath) == file);
                var from = Stack(op == Op.Undo ? _undo : _redo, doc.SourcePath);
                if (from.Count == 0) throw new Violation("script", "nothing to " + op + " in " + file);
                var step = from.Pop();
                if (op == Op.Undo) doc.Undo(); else doc.Redo();
                Stack(op == Op.Undo ? _redo : _undo, doc.SourcePath).Push(step);
                if (doc.Xml != (op == Op.Undo ? step.Before : step.After))
                    throw new Violation("undo", op + " did not restore " + file);
            }

            /// <summary>Rewrite's Fix Grammar on one paragraph, then every change it lists.</summary>
            private void FixGrammar(int index)
            {
                var block = GrammarBlocks()[index];
                var proposal = _fx.Runner.Rewrite(_fx.Doc, new List<XmlNode> { block }, _fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite",
                                                  RewritePresets.FixGrammar.CorrectsOnly);
                if (proposal.Suggestions.Count > 0) _fx.Runner.ApplyAll(_fx.Doc, proposal, proposal.Suggestions.ToList(), "House Style: Fix Grammar");
                if (proposal.CorrectionsLeft) _fx.Runner.Apply(_fx.Doc, proposal, "House Style: Fix Grammar");
            }

            private void SaveReopen()
            {
                UndoEverything();
                foreach (var doc in Docs()) doc.Save();
                var saved = _fx.Doc.Xml;
                _fx.Session.WatchWrites(false);
                if (_topic.Snippet != null) DocAt(_fx.Ws.PathOf(_topic.Snippet[0])).Close();
                _fx.SaveAndReopen();
                if (_topic.Snippet != null) _fx.Ws.Open(_topic.Snippet[0]);
                if (_fx.Doc.Xml != saved) throw new Violation("undo", "the reopened topic is not the saved one");
                _undo.Clear();
                _redo.Clear();
                _appliedAt.Clear();
                _cache = new ReviewCache();
                foreach (var doc in Docs()) _epochStart[doc.SourcePath] = doc.Xml;
                Attach();
                LintAgain(false);
            }

            /// <summary>Ctrl+Z all the way gives the file as it was opened, byte for byte; Ctrl+Y all the way brings it back.</summary>
            private void UndoEverything()
            {
                foreach (var doc in Docs())
                {
                    var now = doc.Xml;
                    var redo = doc.RedoCount;
                    var steps = doc.UndoCount;
                    // With steps already undone, Ctrl+Y would go further than where we are, so only the same number are redone.
                    while (doc.UndoCount > 0) doc.Undo();
                    if (doc.Xml != _epochStart[doc.SourcePath]) throw new Violation("undo", "undoing every step does not give back " + Path.GetFileName(doc.SourcePath));
                    for (var i = 0; i < steps; i++) doc.Redo();
                    if (doc.Xml != now || doc.RedoCount != redo) throw new Violation("undo", "redoing every step does not give back " + Path.GetFileName(doc.SourcePath));
                }
            }

            // ---- invariants ------------------------------------------------------------------------

            /// <summary>The body as it reads with every tracked change accepted.</summary>
            private static IList<XmlNode> ReadBlocks(string xml)
            {
                var opened = new XmlDocument { PreserveWhitespace = true };
                opened.LoadXml(xml);
                var read = AcceptedView.Of(BlockSelector.BodyBlocks(BlockSelector.FindBody(opened)));
                // Its structure only: a word fix changes text, which this gate (made for rewrites) reads as altering a styled element.
                foreach (var block in read) block.Normalize();   // a change splits text nodes, and XPath's text() sees only the first
                foreach (var block in read)
                    foreach (var t in block.SelectNodes("descendant-or-self::text()").Cast<XmlNode>().ToList()) t.ParentNode.RemoveChild(t);
                return read;
            }

            /// <summary>The product's gate for a rewrite, between the topic as first opened and the topic now.</summary>
            private IList<string> ValidityErrors(string xml) { return XhtmlValidator.Validate(ReadBlocks(_fx.Original), ReadBlocks(xml)).Errors; }

            private static string Line(StyleFinding f)
            {
                return string.Join(" | ", new[]
                {
                    f.Source, f.RuleId ?? f.Rule, f.Severity, f.Excerpt, f.Before, f.Replacement, f.Kind, f.Suggestion, Path.GetFileName(f.DocumentPath ?? ""),
                    f.Order.ToString(), f.IsStale ? "stale" : "", f.IsFixed ? "fixed" : ""
                });
            }

            private static List<string> Lines(ReviewSession s)
            {
                return s.Findings.Select(Line).Concat(s.Ignored.Select(f => "ignored | " + Line(f))).OrderBy(x => x, StringComparer.Ordinal).ToList();
            }

            /// <summary>A brand-new engine, runner, document and pane on the topic's text as it is now.</summary>
            private ReviewSession Fresh(bool withAi, bool keepDismissals = true)
            {
                var doc = FlareSimDocument.FromXml(_fx.Doc.Xml, _fx.Doc.SourcePath);
                foreach (var v in _fx.Doc.Variables) doc.Variables[v.Key] = v.Value;
                var runner = new ActionRunner(_llm, PromptBuilder.For(FreshStyle, doc.SourcePath), 16000, FreshStyle, doc.SourcePath) { VariableValue = doc.VariableValue, Parallelism = 1 };
                var session = new ReviewSession(runner, doc, new TestHost(), keepDismissals ? Dismissals.Load(FlareAI.Core.Paths.Dismissed) : null, false) { CurrentTeam = () => null };
                var blocks = runner.PickCheckBlocks(doc);
                var lint = runner.Lint(blocks);
                lint.AddRange(runner.StructureFindings(blocks));
                lint.AddRange(runner.LintSnippets(blocks, doc.SourcePath));
                var all = new List<StyleFinding>(lint);
                if (withAi)
                    foreach (var unit in runner.PrepareReview(blocks, lint)) all.AddRange(runner.AnchorReview(runner.CallReview(unit), unit, lint));
                session.Add(all);
                doc.Close();
                return session;
            }

            private static void Compare(string what, ReviewSession mine, ReviewSession fresh)
            {
                var expected = Lines(fresh);
                var actual = Lines(mine);
                if (!expected.SequenceEqual(actual))
                    throw new Violation("fresh", what + " differs from a new pane.\nOnly here:\n  " + string.Join("\n  ", Without(actual, expected).ToArray()) +
                                                 "\nOnly in the new pane:\n  " + string.Join("\n  ", Without(expected, actual).ToArray()));
            }

            private static List<string> Without(List<string> all, List<string> some)
            {
                var left = new List<string>(all);
                foreach (var x in some) left.Remove(x);
                return left;
            }

            /// <summary>An issue across checks: the rule, the flagged words and the text before them, or for an image issue the image (its excerpt is nearby text).</summary>
            private static string Key(StyleFinding f)
            {
                return (f.RuleId ?? f.Rule) + " \"" + (f.ImageSrc != null ? f.ImageSrc + " " + f.ImageIndex : f.Before + "[" + f.Excerpt + "]") + "\" " + Path.GetFileName(f.DocumentPath ?? "");
            }

            private void Verify(Op? op)
            {
                var s = _fx.Session;
                var typed = _said.FirstOrDefault(x => x.Contains("You fixed"));
                _said.Clear();
                if (typed != null && op != Op.Redo)
                    throw new Violation("typed", "the status said \"" + typed + "\" and the writer typed nothing");

                // 1. The files are well formed, pass the product's check, and were written only through the editor.
                foreach (var doc in Docs())
                {
                    new XmlDocument().LoadXml(doc.Xml);
                    if (doc.UntrackedWrites.Count > 0) throw new Violation("valid", "written outside the editor: " + doc.UntrackedWrites[0]);
                }
                var errors = ValidityErrors(_fx.Doc.Xml).Where(e => !_baselineErrors.Contains(e)).ToList();
                if (errors.Count > 0) throw new Violation("valid", string.Join("; ", errors.ToArray()));
                if (_fx.Host.Errors.Count > 0) throw new Violation("exception", "the writer saw: " + _fx.Host.Errors[0]);
                if (File.Exists(_fx.Ws.DiagLog))
                {
                    var logged = File.ReadAllLines(_fx.Ws.DiagLog).FirstOrDefault(l => l.Contains("Exception"));
                    if (logged != null) throw new Violation("exception", "logged and swallowed: " + logged);
                }

                // 2. Checking again with the long-lived engine, runner, editor and dismissals gives what a new pane gives: the rules
                // after every step that changed a file or the ignored list, and the AI review too at every Lint Again (in Act).
                // A step that changed neither leaves the last comparison standing.
                foreach (var doc in Docs()) doc.Save();   // snippets are linted from disk; the writer saves as they go
                var state = string.Join("\n", Docs().Select(d => d.Xml).OrderBy(x => x, StringComparer.Ordinal).ToArray()) + "\n" +
                           (File.Exists(FlareAI.Core.Paths.Dismissed) ? File.ReadAllText(FlareAI.Core.Paths.Dismissed) : "");
                if (state != _checked)
                {
                    _checked = state;
                    _fresh = Fresh(false);
                    _freshRaw = Fresh(false, false);
                    var probe = _fx.NewSession();
                    _fx.LintOnlyCheck(probe);
                    Compare("Checking again", probe, _fresh);
                }
                var fresh = _fresh;

                // 3. What the pane says matches the topic. Without Live check no step between two lints adds or loses an issue.
                if (op == null || op == Op.LintAgain || op == Op.AskAgain || op == Op.SaveReopen) _total = s.Findings.Count + s.Ignored.Count;
                else if (_live) _total = s.Findings.Count + s.Ignored.Count;   // Live check's lint replaces the rules' rows
                else if (s.Findings.Count + s.Ignored.Count != _total)
                    throw new Violation("counts", "the pane had " + _total + " issues and now has " + s.Findings.Count + " listed and " + s.Ignored.Count + " ignored");

                foreach (var f in _appliedAt.Keys.ToList())
                    if (!f.IsFixed || !s.Findings.Contains(f)) _appliedAt.Remove(f);
                foreach (var f in s.Findings.Where(x => x.IsFixed && x.Written && !x.FixedByEdit))
                {
                    var doc = DocAt(f.DocumentPath ?? _fx.Doc.SourcePath);
                    KeyValuePair<string, int> at;
                    if (!_appliedAt.TryGetValue(f, out at)) _appliedAt[f] = at = new KeyValuePair<string, int>(doc.SourcePath, doc.UndoCount);
                    if (doc.UndoCount < at.Value) throw new Violation("undone", Key(f) + " still shows as changed after its change was undone");
                    var text = f.Kind == "variable" ? _fx.Doc.VariableValue(f.Variable) : f.Replacement;
                    if (text != null && !HandFixes.ScopeText(BlockSelector.FindBody(doc.Document)).Contains(text))
                        throw new Violation("applied", Key(f) + " shows as changed to \"" + text + "\", which is not in the file");
                }

                // An open row's words are still in its file; one whose words are gone says "Text changed".
                foreach (var f in s.Findings.Where(x => !x.IsFixed && !x.IsStale))
                {
                    var doc = DocAt(f.DocumentPath ?? _fx.Doc.SourcePath);
                    XmlElement image;
                    var there = f.ImageSrc != null ? FindingLocator.TryLocateImage(doc.Document, f, out image)
                                                   : HandFixes.ScopeText(BlockSelector.FindBody(doc.Document)).Contains(f.Excerpt);
                    if (!there) throw new Violation("gone", Key(f) + " is open and its words are not in the file");
                }

                CheckDecisions(op, fresh);

                var truth = fresh.Findings.Concat(fresh.Ignored).GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
                // The AI's rows are compared at Lint Again: here the rules' rows.
                var rows = s.Findings.Concat(s.Ignored).Where(f => f.Source != "ai").GroupBy(Key);
                foreach (var g in rows)
                {
                    int there;
                    truth.TryGetValue(g.Key, out there);
                    var live = g.Count(f => !f.IsFixed || f.MarkedFixed || s.Ignored.Contains(f));
                    if (Math.Min(there, g.Count()) > live)
                        throw new Violation("still there", g.Key + " is in the topic " + there + " time(s) and only " + live + " of its " + g.Count() + " row(s) is not shown as fixed");
                    // Live check has just replaced the rules' rows in the topic, so an open one is one a new check finds.
                    var claimed = g.Count(f => !f.IsFixed && !f.IsStale && f.DocumentPath == null && !s.Ignored.Contains(f));
                    if (_live && claimed > there)
                        throw new Violation("gone", g.Key + " has " + claimed + " open row(s) and a new check finds it " + there + " time(s)");
                }
            }

            /// <summary>An issue as Ignore knows it: the file, the rule, the words and the words before them.</summary>
            private string Identity(StyleFinding f)
            {
                return Path.GetFileName(f.DocumentPath ?? _fx.Doc.SourcePath) + " " + f.Rule + " \"" + f.Before + "[" + f.Excerpt + "]\"";
            }

            private HashSet<string> Identities(IEnumerable<StyleFinding> rows) { return new HashSet<string>(rows.Select(Identity), StringComparer.Ordinal); }

            /// <summary>
            /// The pane and a new pane against the record of Ignore and Restore: an ignored issue stays off the list and under
            /// ignored issues, also after save and reopen, and a restored one is open again. The rules' rows after every step,
            /// the AI's at each lint.
            /// </summary>
            private void CheckDecisions(Op? op, ReviewSession fresh)
            {
                var s = _fx.Session;
                var linted = op == null || op == Op.LintAgain || op == Op.AskAgain || op == Op.SaveReopen;
                // A new check of the same text that knows of no decision: which issues are there to be ignored or restored.
                var raw = _freshRaw;
                var news = new List<ReviewSession> { fresh };
                var present = Identities(raw.Findings);
                if (linted && _atLint != null)
                {
                    news.Add(_atLint);
                    if (_topic.Ai) present.UnionWith(Identities(Fresh(true, false).Findings));
                }

                var paneIgnored = Identities(s.Ignored);
                foreach (var pane in new[] { s }.Concat(news))
                {
                    var which = pane == s ? "the pane" : "a new pane";
                    foreach (var id in Identities(pane.Ignored))
                        if (!_ignoredByMe.ContainsKey(id) && !_twinsIgnored.Contains(id))
                            throw new Violation("ignored", id + " is under ignored issues in " + which + ", and it was not ignored or was restored");
                    foreach (var id in Identities(pane.Findings.Where(f => !f.IsFixed)))
                        if (_ignoredByMe.ContainsKey(id)) throw new Violation("ignored", id + " was ignored and " + which + " lists it as open");
                }
                foreach (var d in _ignoredByMe.Where(kv => present.Contains(kv.Key)))
                {
                    // The AI's rows are in the last new check only when it is a lint step.
                    if ((!d.Value || linted) && !news.Any(n => Identities(n.Ignored).Contains(d.Key)))
                        throw new Violation("ignored", d.Key + " was ignored and a new pane does not list it under ignored issues");
                    if ((linted || _listedIgnored.Contains(d.Key) || (op == Op.Ignore && d.Key == _justIgnored)) && !paneIgnored.Contains(d.Key))
                        throw new Violation("ignored", d.Key + " was ignored and the pane no longer lists it under ignored issues");
                }
                foreach (var d in _restoredByMe.Where(kv => present.Contains(kv.Key)))
                {
                    if ((!d.Value || linted) && !news.Any(n => Identities(n.Findings).Contains(d.Key)))
                        throw new Violation("ignored", d.Key + " was restored and a new pane does not list it as open");
                    if (linted && !s.Findings.Any(f => Identity(f) == d.Key))
                        throw new Violation("ignored", d.Key + " was restored and the pane does not list it after a lint");
                }
                _listedIgnored = paneIgnored;
            }
        }
    }
}

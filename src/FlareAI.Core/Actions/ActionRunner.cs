using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Xml;
using Newtonsoft.Json.Linq;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;

namespace FlareAI.Core.Actions
{
    /// <summary>Outcome of a Rewrite/Ask: the proposed nodes (already imported into the document) plus validation.</summary>
    public sealed class RewriteProposal
    {
        public IList<XmlNode> OriginalBlocks { get; set; }
        public IList<XmlNode> ProposedBlocks { get; set; }
        public string ProposedXml { get; set; }
        public ValidationResult Validation { get; set; }
        public LlmResponse Raw { get; set; }
        /// <summary>Lint findings still present in the proposal after the self-check round.</summary>
        public List<StyleFinding> RemainingLint { get; set; }
        /// <summary>Non-fatal problems worth showing (for example: linter unavailable).</summary>
        public List<string> Notes { get; set; }
        /// <summary>The blocks as the model saw them (pending changes resolved to what the author reads).</summary>
        public IList<XmlNode> View { get; set; }
        /// <summary>
        /// Word-level replacements equivalent to the proposal, when it kept the structure; null means the
        /// proposal restructures and applies as a block replacement.
        /// </summary>
        public List<StyleFinding> WordPlan { get; set; }
        /// <summary>The model could only do part of the task by changing wording; the rest needs a structural edit.</summary>
        public bool NeedsRestructure { get; set; }
        public string RestructureNote { get; set; }
        /// <summary>What to tell the writer when a restructure came back with nothing to change (null otherwise).</summary>
        public string NoChange { get; set; }
        /// <summary>
        /// Why this proposal must not be applied as it stands (null = it may): a wording-only pass that leaves out a whole
        /// sentence while the AI says the task needs restructuring has deleted what it meant to move. Apply refuses it.
        /// </summary>
        public string ApplyBlocked { get; set; }
        /// <summary>Changes the model proposed but that only the author may make (a modal verb, a code term): left out, with the reason.</summary>
        public List<string> Held { get; set; } = new List<string>();
        /// <summary>What to tell the writer about changes that couldn't be used, by run ("block/r3").</summary>
        public Dictionary<string, string> LeftOut { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>The runs ("block/r3") the proposal changes, with each run's text before.</summary>
        public Dictionary<string, string> Changed { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Fix Grammar's changes that the writer decides on, one at a time.</summary>
        public List<Suggestion> Suggestions { get; set; } = new List<Suggestion>();
        /// <summary>The corrections as rows of the Fix Grammar list (<see cref="FixList"/>).</summary>
        internal List<Suggestion> Proven { get; } = new List<Suggestion>();
        internal Dictionary<TextEdit, Actions.Suggestions.Origin> Origins { get; } = new Dictionary<TextEdit, Actions.Suggestions.Origin>();

        /// <summary>Takes a line of Fix Grammar's list away for good, with the corrections only it would have made.</summary>
        public void Ignore(Suggestion line)
        {
            Suggestions.Remove(line);
            Proven.Remove(line);
            var others = new HashSet<TextEdit>(Suggestions.SelectMany(s => s.Edits.Concat(s.Corrections)));
            foreach (var edit in line.Edits.Concat(line.Corrections).Where(e => !others.Contains(e)).ToList()) Corrections.Remove(edit);
        }
        /// <summary>The rows written to the topic, whole or in part.</summary>
        public HashSet<Suggestion> Taken { get; } = new HashSet<Suggestion>();
        /// <summary>The changes in <see cref="WordPlan"/>, placed so they can still be made after a suggestion is applied.</summary>
        internal List<TextEdit> Corrections { get; } = new List<TextEdit>();
        /// <summary>Those already in the topic.</summary>
        internal HashSet<TextEdit> Made { get; } = new HashSet<TextEdit>();
        /// <summary>Fix Grammar has corrections that aren't in the topic yet.</summary>
        public bool CorrectionsLeft { get { return !Corrections.All(Made.Contains); } }
        internal bool SuggestionApplied { get; set; }

        /// <summary>The window's line over the corrections and suggestions.</summary>
        public string Summary
        {
            get
            {
                var found = new List<string>();
                if (WordPlan != null && WordPlan.Count > 0) found.Add(Plural.Of(WordPlan.Count, "correction"));
                if (Suggestions.Count > 0) found.Add(Plural.Of(Suggestions.Count, "suggestion"));
                return "House Style found " + string.Join(" and ", found.ToArray()) + ".";
            }
        }

        /// <summary>Set by Apply when only some of the changes could be made: what to tell the writer.</summary>
        public string Shortfall { get; set; }
        /// <summary>The model proposed at least one change, used or not.</summary>
        public bool Suggested { get; set; }

        /// <summary>
        /// The window's line when there is nothing to apply. It says there was nothing to do only when the model changed
        /// nothing and said nothing.
        /// </summary>
        public string NothingToApply(bool correctsOnly)
        {
            if (NoChange != null) return NoChange;
            var said = new List<string>();
            if (NeedsRestructure)
                said.Add("The AI says this needs a structural change" + (string.IsNullOrEmpty(RestructureNote) ? "." : " (" + RestructureNote.TrimEnd('.') + ")."));
            else if (!string.IsNullOrEmpty(RestructureNote)) said.Add("The AI left a note for you. " + RestructureNote);
            said.AddRange(Held);
            said.AddRange(LeftOut.Values.Distinct());
            if (said.Count == 0 && Suggested) said.Add("The AI suggested changes to spacing only.");
            if (said.Count > 0) return "No wording changes. " + string.Join("  ", said.ToArray());
            return correctsOnly ? "House Style found no grammar, spelling, or punctuation errors." : "This text already follows the style guide.";
        }
    }

    /// <summary>One unit of AI review: its blocks, their numbered runs, and the prompt.</summary>
    public sealed class ReviewUnit
    {
        public List<XmlNode> Blocks { get; set; }
        public RunMap Runs { get; set; }
        public string Prompt { get; set; }
        /// <summary>What the unit contains and the words it uses: selects the rules sent with it.</summary>
        public GuideScope Scope { get; set; }
        /// <summary>The ids of the rules sent with the unit (the only ones it may cite); null = not checked.</summary>
        public HashSet<string> Allowed { get; set; }
        /// <summary>The lint findings in the unit when it was prepared: their fixes, once applied, don't call for a new review (<see cref="ReviewCache"/>).</summary>
        public List<StyleFinding> Lint { get; set; }
        /// <summary>The hash of what determines this unit's review (<see cref="RequestKey"/>): what a saved review answers.</summary>
        public string Identity { get; set; }
        /// <summary>
        /// The same hash without the unit's own text, its lint, and the title and heading lines: the instructions, every rule
        /// that could apply to it and the model. A review carries over applied fixes only when this hasn't changed.
        /// </summary>
        public string Context { get; set; }
        /// <summary>Works out both hashes again, for when the model asked for has changed since the unit was prepared.</summary>
        internal Action Identify { get; set; }
        /// <summary>The model both hashes were made with.</summary>
        internal string Model { get; set; }
        /// <summary>The topic title and section heading named in the prompt that are not part of the unit's own text.</summary>
        public List<UnitHeading> Above { get; set; }
        /// <summary>The title and headings in the unit's text that other units' prompts may name.</summary>
        public List<UnitHeading> Headings { get; set; }
    }

    /// <summary>A title or heading that review prompts name, with the fixes offered on it.</summary>
    public sealed class UnitHeading
    {
        /// <summary>As the prompt names it.</summary>
        public string Text { get; set; }
        /// <summary>The lint findings on it.</summary>
        public List<StyleFinding> Lint { get; set; }
        /// <summary>For a heading outside the unit: the unit whose text holds it, so its review's fixes are known too.</summary>
        public ReviewUnit Holder { get; set; }
        /// <summary>For a heading inside the unit: its runs, so the review's findings on it are known.</summary>
        public List<string> Runs { get; set; }
    }

    /// <summary>Where the findings <see cref="ActionRunner.ReviewUnits"/> hands back came from.</summary>
    public enum ReviewOutcome
    {
        /// <summary>A new model call.</summary>
        Reviewed,
        /// <summary>A saved review (or one already being made): no call.</summary>
        Saved,
        /// <summary>The saved review of a unit that was to be reviewed again and was stopped first.</summary>
        Earlier
    }

    /// <summary>
    /// Orchestrates one action end to end: pick blocks → lint (docstyle) → model → parse → validate.
    /// Applying the result to the document is a separate, explicit step so the UI can show a preview.
    /// All methods are synchronous; the caller runs them off the UI thread.
    /// </summary>
    public sealed partial class ActionRunner
    {
        private readonly ILlmClient _llm;
        private readonly PromptBuilder _prompts;
        private readonly int _maxTokens;
        private readonly IStyleService _style;

        private readonly string _project;

        /// <summary>Raised on the writing thread just before House Style writes to a document (its path, may be null).</summary>
        public static event Action<string> Writing;
        /// <summary>Raised just after that write, even when it failed.</summary>
        public static event Action<string> Wrote;

        /// <summary>Every text write House Style makes goes through here, so the writer's own edits are told apart from ours.</summary>
        public static void WriteTracked(string path, Action write)
        {
            RaiseWrite(Writing, path);
            try { write(); }
            finally { RaiseWrite(Wrote, path); }
        }

        private static void RaiseWrite(Action<string> e, string path)
        {
            if (e == null) return;
            foreach (Action<string> h in e.GetInvocationList())
                try { h(path); } catch (Exception ex) { Diagnostics.Log("write event: " + Diagnostics.Path(path) + " " + ex.GetType().Name); }
        }

        /// <param name="project">Path of the topic (any path inside its Flare project) for the project style layer; null for none.</param>
        /// <param name="routing">Model and effort per task; null = built-in defaults.</param>
        public ActionRunner(ILlmClient llm, PromptBuilder prompts, int maxTokens, IStyleService style = null, string project = null, Routing routing = null)
        {
            _llm = llm ?? new UnavailableClient("No AI is available.");   // lint-only runners
            _prompts = prompts;
            _maxTokens = maxTokens;
            _style = style;
            _project = project;
            Routing = routing ?? new Routing();
        }

        public Routing Routing { get; private set; }

        /// <summary>The dictionary Fix Grammar tells a misspelling from another word with.</summary>
        public ISpelling Spelling { get; set; } = WindowsSpelling.Instance;

        /// <summary>Where Fix Grammar's answers are saved, so the same text gets the same answer and no second call. Null saves none.</summary>
        public ReviewCache Answers { get; set; }

        /// <summary>Told a paragraph's text after each step of Fix Grammar. The grammar bench reads it.</summary>
        internal Action<string, RunMap, IDictionary<string, string>> GrammarTrace;

        /// <summary>How many model calls run at once for per-block work.</summary>
        public int Parallelism { get; set; } = 6;

        /// <summary>The request for a task: its route (model, effort), the system prompt, and the output contract.</summary>
        /// <param name="scope">The text's content and words: the rules to send besides the always-on ones (null = none).</param>
        /// <param name="guide">False for tasks that apply no style rule (alt text, topic assists): a short system prompt, no guide.</param>
        private LlmRequest Request(string task, string user, JObject schema, List<LlmImage> images = null, GuideScope scope = null, bool guide = true, List<LlmTurn> history = null, List<LlmImage> documents = null)
        {
            var route = Routing.For(task);
            // The cached prefix is (model, effort, output schema, system prompt): the schema sits ahead of the system prompt, and
            // caches are per model and, at OpenAI, per effort. So tasks share a cache entry only when all four match: review,
            // rewrite and restructure do (Contracts.EditSchema, the same always-on block); refine and extract (their own schema)
            // and draft (a higher effort) each have their own, so they cache for five minutes, not an hour (Routing.CacheFor).
            scope = scope ?? new GuideScope();
            if (scope.Always.Count == 0) scope.Always = new HashSet<string>(Routing.AlwaysPacks ?? new List<string>());
            var system = guide ? _prompts.BuildSystemParts(scope) : new[] { _prompts.BuildPlainSystem(), null, null };
            return new LlmRequest
            {
                Task = task, System = system[0], SystemPacks = system[1], SystemTerms = system[2], User = user, Schema = schema, Model = route.Model, DefaultModel = route.IsDefault, Effort = route.Effort,
                CacheTtl = Routing.CacheFor(task), TimeoutSeconds = task == NewTopicTask ? NewTopicTimeoutSeconds : 0,
                Images = images, Documents = documents, History = history, MaxTokens = Math.Max(_maxTokens, AnthropicClient.DefaultMaxTokens)
            };
        }

        /// <summary>The key a saved answer to this request is kept under (<see cref="RequestKey"/>).</summary>
        private string Identity(LlmRequest request) { return RequestKey.Of(_llm.Wire(request)); }

        /// <summary>
        /// One model call for a task (<see cref="Request"/>). The token ceiling is a safety net only; a cut-off answer is
        /// retried once with more room.
        /// </summary>
        private LlmResponse Ask(string task, string user, JObject schema, List<LlmImage> images = null, GuideScope scope = null, bool guide = true, List<LlmTurn> history = null, List<LlmImage> documents = null, System.Threading.CancellationToken cancel = default(System.Threading.CancellationToken), string system = null, string effort = null)
        {
            var req = Request(task, user, schema, images, scope, guide && system == null, history, documents);
            // A task with its own whole prompt sends nothing else ahead of its text.
            if (system != null) { req.System = system; req.SystemPacks = null; req.SystemTerms = null; }
            if (effort != null) req.Effort = effort;
            req.Cancel = cancel;
            return Ask(req);
        }

        /// <param name="asked">The model that answered: a gateway's default can change while it is asked.</param>
        private LlmResponse Ask(string task, string user, JObject schema, out string asked, GuideScope scope)
        {
            var req = Request(task, user, schema, null, scope);
            var resp = Ask(req);
            asked = req.Model;
            return resp;
        }

        private LlmResponse Ask(LlmRequest req)
        {
            var task = req.Task;
            var schema = req.Schema;
            var route = Routing.For(task);
            var sw = Stopwatch.StartNew();
            LlmResponse resp;
            try
            {
                try { resp = _llm.Complete(req); }
                catch (LlmException ex) when (ex.Failure == LlmFailure.Truncated)
                {
                    Diagnostics.Log(task + ": cut off at " + req.MaxTokens + " tokens; retrying with more room");
                    req.MaxTokens *= 2;
                    resp = _llm.Complete(req);
                }
            }
            catch (Exception ex)
            {
                try
                {
                    var le = ex as LlmException;
                    if (le != null && le.Model == null) le.Model = _llm is BifrostClient ? BifrostClient.ModelName(req.Model) : req.Model;
                    Logging.Log.Current.Warn("ai_call", "task", task, "model", req.Model, "ms", sw.ElapsedMilliseconds,
                        "result", le != null ? le.Failure.ToString() : "error", "error_type", ex.GetType().Name);
                }
                catch (Exception) { }
                throw;
            }
            Usage.Record(task, req.Model, resp, sw.Elapsed.TotalSeconds);
            try
            {
                Logging.Log.Current.Info("ai_call", "task", task, "model", req.Model, "effort", route.Effort, "input_tokens", resp.InputTokens,
                    "output_tokens", resp.OutputTokens, "cached_tokens", resp.CacheReadTokens, "ms", sw.ElapsedMilliseconds, "result", "ok");
            }
            catch (Exception) { }
            Diagnostics.Log(task + ": " + req.Model + "/" + route.Effort + " in=" + resp.InputTokens + " cached=" + resp.CacheReadTokens +
                            " out=" + resp.OutputTokens + " stop=" + resp.StopReason + " " + sw.ElapsedMilliseconds + "ms");
            if (schema != null && resp.Json == null)
            {
                try { resp.Json = JObject.Parse(resp.Text ?? ""); }
                catch (Newtonsoft.Json.JsonException ex) { throw new LlmException("The AI's answer didn't match the expected format.", 0, ex, LlmFailure.Contract); }
            }
            var wrong = schema == null ? null : Contracts.WrongShape(resp.Json, schema);
            if (wrong != null)
            {
                // The path holds names from the schema only, never the topic's text.
                Diagnostics.Log(task + ": the answer had the wrong shape at " + wrong);
                throw new LlmException("The AI couldn't finish its answer. Try again.", 0, null, LlmFailure.Contract);
            }
            return resp;
        }

        /// <summary>Runs one job per item, a few at a time; the first failure is rethrown as itself.</summary>
        private void Each(int count, Action<int> job)
        {
            WarmThenParallel(count, Parallelism, job);
        }

        /// <summary>
        /// Runs job 0 alone, then the rest in parallel. The first call writes the prompt cache (the guide's always-on
        /// rules); the others then read it at a tenth of the price instead of each writing it at 1.25×.
        /// </summary>
        public static void WarmThenParallel(int count, int parallelism, Action<int> job)
        {
            if (count == 0) return;
            job(0);
            try { Parallel.For(1, count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism) }, job); }
            catch (AggregateException ae) { throw ae.Flatten().InnerExceptions[0]; }
        }

        /// <summary>What a command that needs text says about a topic that has none.</summary>
        public const string EmptyTopic = "This topic is empty. Add some text, then try again.";
        public const string LooseText = "This text isn't in a paragraph. Put it in a paragraph, then try again.";
        public const string NoTextHere = "Click in the topic's text, then try again.";
        /// <summary>What a rewrite says when it passed over text it can't change.</summary>
        public const string LeftAsItIs = "Text that isn't in a paragraph was left as it is.";

        /// <summary>
        /// The blocks a command that needs text works on (rewrite, ask): elements only, since it can't work on text outside
        /// a paragraph. Throws when there are none: ask <see cref="TextRefusal"/> first.
        /// </summary>
        public IList<XmlNode> PickBlocks(IDocumentAdapter doc)
        {
            var blocks = Blocks(doc, doc == null ? null : doc.SelectionNodes).Where(IsChangeable).ToList();
            if (blocks.Count == 0) throw new InvalidOperationException(TextRefusal(doc));
            return blocks;
        }

        /// <summary>A rewrite replaces whole elements, and never one piece of a sentence that sits straight in the body.</summary>
        private static bool IsChangeable(XmlNode b) { return b.NodeType == XmlNodeType.Element && !BlockSelector.InLooseText(b); }

        /// <summary>
        /// Why a command that changes the text at the cursor or selection (rewrite, ask for a change) has nothing to work on,
        /// or null when it has.
        /// </summary>
        public string TextRefusal(IDocumentAdapter doc)
        {
            var selected = Blocks(doc, doc == null ? null : doc.SelectionNodes);
            if (selected.Any(IsChangeable)) return null;
            return selected.Count > 0 ? LooseText : TopicRefusal(doc) ?? NoTextHere;
        }

        /// <summary>A question only reads, so text outside a paragraph will do.</summary>
        public string QuestionRefusal(IDocumentAdapter doc)
        {
            return Blocks(doc, doc == null ? null : doc.SelectionNodes).Count > 0 ? null : TopicRefusal(doc) ?? NoTextHere;
        }

        public IList<XmlNode> PickQuestionBlocks(IDocumentAdapter doc)
        {
            var blocks = Blocks(doc, doc == null ? null : doc.SelectionNodes);
            if (blocks.Count == 0) throw new InvalidOperationException(QuestionRefusal(doc));
            return blocks;
        }

        /// <summary>Why a command that reads the whole topic has nothing to read. The cursor makes no difference.</summary>
        public string TopicRefusal(IDocumentAdapter doc)
        {
            if (PickAllBlocks(doc).Count > 0) return null;
            var body = BlockSelector.FindBody(doc.Document);
            // A CDATA section shows as text but is no block: the topic isn't empty.
            return body != null && body.InnerText.Trim().Length > 0 ? LooseText : EmptyTopic;
        }

        /// <summary><see cref="LeftAsItIs"/> when the selection holds text outside a paragraph beside the blocks being changed.</summary>
        private string LeftOut(IDocumentAdapter doc, IList<XmlNode> blocks)
        {
            var selected = Blocks(doc, doc.SelectionNodes);
            return selected.Any(BlockSelector.InLooseText) && selected.Where(IsChangeable).SequenceEqual(blocks) ? LeftAsItIs : null;
        }

        /// <summary>
        /// What a check looks at. Flare always has a caret; a caret with no selected text means "check the whole topic".
        /// None for an empty topic: a check of nothing finds nothing.
        /// </summary>
        public IList<XmlNode> PickCheckBlocks(IDocumentAdapter doc)
        {
            if (string.IsNullOrEmpty(doc == null ? null : doc.SelectionText)) return PickAllBlocks(doc);
            var selected = Blocks(doc, doc.SelectionNodes);
            return selected.Count > 0 ? selected : PickAllBlocks(doc);   // a selection outside the text checks the topic
        }

        /// <summary>Every block of the topic, regardless of selection. None for an empty topic.</summary>
        public IList<XmlNode> PickAllBlocks(IDocumentAdapter doc)
        {
            return Blocks(doc, new List<XmlNode>());
        }

        private IList<XmlNode> Blocks(IDocumentAdapter doc, IList<XmlNode> selection)
        {
            if (doc == null || !doc.IsEditableTopic)
                throw new InvalidOperationException("Open a topic in the XML Editor first.");
            var xml = doc.Document;
            // In the Text Editor view the document is out of date and so is its selection: read the whole topic as typed.
            // Only reading gets this far with such a copy, because every write is refused for a file open as text.
            var typed = doc.TextView == TextView.None ? null : TypedCopy(doc.SourcePath);
            if (typed != null) { xml = typed; selection = new List<XmlNode>(); }
            return BlockSelector.SelectBlocks(xml, selection);
        }

        /// <summary>An open file as saving it now would write it, or null when the editor can't give it (half-typed XML).</summary>
        private XmlDocument TypedCopy(string path)
        {
            if (OpenTopics == null || path == null) return null;
            string shown;
            if (!OpenTopics.Read(new[] { path }).TryGetValue(path, out shown) || shown == null) return null;
            try { return SafeXml.LoadXml(shown, true); }
            catch (XmlException ex) { Diagnostics.Log("open copy of " + Diagnostics.Path(path), ex); return null; }
        }

        // ---- check style -----------------------------------------------------------------------

        /// <summary>Deterministic findings from docstyle, in document order. Empty when no style service is configured.</summary>
        public List<StyleFinding> Lint(IList<XmlNode> blocks) { return Lint(blocks, null); }

        /// <param name="at">For new text that isn't in the topic yet: where it goes, so it keeps the condition tags there.</param>
        private List<StyleFinding> Lint(IList<XmlNode> blocks, IEnumerable<XmlNode> at)
        {
            var findings = new List<StyleFinding>();
            if (_style == null) return findings;
            var lintWatch = Stopwatch.StartNew();
            _comp = null;   // the labels follow the guide this lint uses
            // Lint whole lines (inline markup flattened, variables resolved), then map each hit back to the run it
            // falls in. Hits inside a variable's value belong to the variable set, not this topic: dropped here.
            // Each line carries where it sits (step, cell, note, …) and its inline spans (UI labels, links), so rules fire
            // only in their Content scope and word rules leave UI labels alone.
            var lines = TextLines.Of(blocks, VariableValue);
            if (at != null)
                foreach (var node in at)
                    foreach (var line in lines) TextLines.AddConditions(node, line.Conditions);
            var inputs = lines.ConvertAll(l => l.ToLint());
            var inVariables = 0;
            foreach (var h in _style.Lint(inputs, _project))
            {
                var f = MapToRun(lines[h.Index], h);
                if (f != null) findings.Add(f); else inVariables++;
            }
            if (inVariables > 0) Diagnostics.Log("Lint: " + Plural.Of(inVariables, "finding") + " with no editable text skipped");
            try
            {
                int errs = 0, warns = 0, sugs = 0;
                foreach (var f in findings)
                {
                    var sev = (f.Severity ?? "").ToLowerInvariant();
                    if (sev == "error") errs++; else if (sev == "warning") warns++; else if (sev == "suggestion") sugs++;
                }
                Logging.Log.Current.Info("lint", "blocks", blocks.Count, "lines", lines.Count, "findings", findings.Count,
                    "errors", errs, "warnings", warns, "suggestions", sugs, "ms", lintWatch.ElapsedMilliseconds, "checks", LogChecks ?? "rules");
            }
            catch (Exception) { }
            return findings;
        }

        /// <summary>Which checks ran, for the log: "rules" or "rules+ai".</summary>
        public string LogChecks { get; set; } = "rules";

        /// <summary>
        /// Lint findings inside the snippets these blocks include (and snippets those include), read from disk.
        /// Each finding carries the snippet's path; fixes are applied in the snippet (the caller opens it).
        /// </summary>
        public List<StyleFinding> LintSnippets(IList<XmlNode> blocks, string topicPath)
        {
            var findings = new List<StyleFinding>();
            if (_style == null || string.IsNullOrEmpty(topicPath)) return findings;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { System.IO.Path.GetFullPath(topicPath) };
            LintSnippetsOf(blocks, topicPath, SafePath.ProjectRoot(topicPath), seen, findings, 0);
            return findings;
        }

        private void LintSnippetsOf(IList<XmlNode> blocks, string hostPath, string root, HashSet<string> seen, List<StyleFinding> findings, int depth)
        {
            if (depth > 4) return;
            foreach (var path in SnippetPaths(blocks, hostPath, root))
            {
                if (!seen.Add(path) || !System.IO.File.Exists(path)) continue;
                XmlDocument snippet;
                try { snippet = FlareAI.Core.Editing.SafeXml.Load(path, true); }
                catch (Exception ex) { Diagnostics.Log("snippet " + Diagnostics.Path(path), ex); continue; }
                var body = BlockSelector.FindBody(snippet);
                if (body == null) continue;
                var inner = BlockSelector.BodyBlocks(body);
                foreach (var f in Lint(inner))
                {
                    f.DocumentPath = path;
                    f.Block = null; // located again in the snippet as Flare opens it
                    if (f.Place != null) f.Place.Detach();
                    findings.Add(f);
                }
                LintSnippetsOf(inner, path, root, seen, findings, depth + 1);
            }
        }

        /// <summary>The snippets these blocks include. Snippets are read only from inside the project (<paramref name="root"/>).</summary>
        private static IEnumerable<string> SnippetPaths(IList<XmlNode> blocks, string hostPath, string root)
        {
            var dir = System.IO.Path.GetDirectoryName(hostPath) ?? "";
            var removed = TrackedChanges.RemoveIds(blocks.Count > 0 ? blocks[0].OwnerDocument : null);
            foreach (var b in blocks)
            {
                var ns = new XmlNamespaceManager(b.OwnerDocument.NameTable);
                ns.AddNamespace("MadCap", BlockSelector.MadCapNs);
                foreach (XmlElement s in b.SelectNodes("descendant-or-self::MadCap:snippetBlock | descendant-or-self::MadCap:snippetText", ns))
                {
                    var src = s.GetAttribute("src");
                    if (src.Length == 0 || TrackedChanges.IsDeleted(s, removed)) continue;
                    var full = SafePath.Resolve(root, dir, src);
                    if (full != null) yield return full;
                }
            }
        }

        /// <summary>Topics and snippets of the Flare project containing <paramref name="anyPath"/> (Content folder), or empty.</summary>
        public static List<string> ProjectFiles(string anyPath, bool includeExcluded = false)
        {
            var files = new List<string>();
            if (string.IsNullOrEmpty(anyPath)) return files;
            var dir = new System.IO.DirectoryInfo(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(anyPath)));
            while (dir != null && dir.GetFiles("*.flprj").Length == 0) dir = dir.Parent;
            if (dir == null) return files;
            var content = System.IO.Path.Combine(dir.FullName, "Content");
            if (!System.IO.Directory.Exists(content)) return files;
            var guide = System.IO.Path.Combine(content, @"Resources\StyleGuide") + System.IO.Path.DirectorySeparatorChar;
            var excluded = includeExcluded ? null : LintExclusions.Load(dir.FullName);
            foreach (var f in TopicFiles.Under(content, true))
                if (!f.StartsWith(guide, StringComparison.OrdinalIgnoreCase) && new System.IO.FileInfo(f).Length < 2000000 && !LintExclusions.IsExcluded(f, excluded)) files.Add(f);
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        /// <summary>
        /// Null normally. What the writer must know about the last check, shown with its result: that the team's style
        /// guide couldn't be read and Google's was used (<see cref="StyleEngine.Notice"/>), or that an open file couldn't
        /// be read and its saved copy was linted.
        /// </summary>
        public string GuideNotice
        {
            get
            {
                string guide = null;
                var engine = _style as StyleEngine;
                if (engine != null)
                    try { guide = engine.Notice(_project); }
                    catch (Exception ex) { Diagnostics.Log("guide notice", ex); }
                if (_unread == null) return guide;
                return guide == null ? _unread : guide + "  " + _unread;
            }
        }

        private string _unread;

        private static string UnreadNotice(IList<string> files)
        {
            if (files.Count == 0) return null;
            var names = files.Count == 1 ? files[0]
                : files.Count == 2 ? files[0] + " and " + files[1]
                : files[0] + ", " + files[1] + " and " + (files.Count - 2) + " more";
            return "House Style couldn't read your unsaved changes in " + names + ", so it linted the saved " + (files.Count == 1 ? "file." : "files.");
        }

        /// <summary>
        /// One line saying which team style guide is in use and its rule count, or why it isn't. Null when the writer has no
        /// team guide. Read from the guides the lint loaded: it never checks the folder.
        /// </summary>
        public string GuideStatus
        {
            get
            {
                var engine = _style as StyleEngine;
                if (engine == null) return null;
                try { return FlareAI.Core.Settings.GuideInUse.Lines(engine.Compose(_project).TeamGuides); }
                catch (Exception ex) { Diagnostics.Log("guide status", ex); return null; }
            }
        }

        private Composition _comp;

        /// <summary>
        /// Where a rule comes from, in the writer's words (Google, the guide's name, Starter rules, This project, AI), for the guide
        /// the last lint used. Composed once per lint, never per row.
        /// </summary>
        public string SourceName(string layer, string ruleId)
        {
            var engine = _style as StyleEngine;
            if (engine == null) return ReviewSession.SourceName(layer);
            try
            {
                var comp = _comp ?? (_comp = engine.Compose(_project));
                return engine.SourceName(comp, layer, ruleId);
            }
            catch (Exception ex) { Diagnostics.Log("rule source", ex); return ReviewSession.SourceName(layer); }
        }

        /// <summary>The source of a finding's rule; for an AI issue that cites a guide rule, the source of that rule.</summary>
        public string SourceName(StyleFinding f)
        {
            if (f == null) return "";
            return f.RuleLayer != null ? SourceName(f.RuleLayer, f.RuleId) : SourceName(f.Layer, f.RuleId);
        }

        /// <summary>The built-in structure checks of these blocks with the rule tables applied (off drops, a level changes).</summary>
        public List<StyleFinding> StructureFindings(IList<XmlNode> blocks)
        {
            return Settle(StructureCheck.Of(blocks));
        }

        /// <summary>Applies the rule tables to built-in structure findings: gives them their rule id, drops the ones turned off, re-levels the rest. Other findings pass through.</summary>
        public List<StyleFinding> Settle(IList<StyleFinding> found)
        {
            var engine = _style as StyleEngine;
            if (engine == null) return new List<StyleFinding>(found);
            try
            {
                var comp = _comp ?? (_comp = engine.Compose(_project));
                return StructureCheck.Settle(found, comp.SettingOf);
            }
            catch (Exception ex) { Diagnostics.Log("settle structure findings", ex); return new List<StyleFinding>(found); }
        }

        /// <summary>The documents open in the editor. A project check reads them instead of their files; null reads every file.</summary>
        public IOpenTopics OpenTopics { get; set; }

        /// <summary>
        /// Lints whole files (no AI): every topic/snippet in one linter call per batch. A file open in the editor is read as
        /// the writer sees it (<see cref="OpenTopics"/>), any other from disk. Findings carry the file path; fixes are
        /// applied after opening the file in the editor.
        /// </summary>
        public List<StyleFinding> LintFiles(IList<string> paths, Action<int, int> progress = null)
        {
            var findings = new List<StyleFinding>();
            if (_style == null) return findings;
            _comp = null;   // the labels follow the guide this lint uses
            var lines = new List<TextLine>();
            var owners = new List<string>();
            var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var open = OpenTopics == null ? new Dictionary<string, string>() : OpenTopics.Read(paths);
            var unread = new List<string>();
            _unread = null;
            var done = 0;
            foreach (var path in paths)
            {
                done++;
                try
                {
                    XmlDocument xml = null;
                    string shown;
                    var isOpen = open.TryGetValue(path, out shown);
                    if (isOpen && shown != null)
                        try { xml = FlareAI.Core.Editing.SafeXml.LoadXml(shown, true); }
                        catch (XmlException ex) { Diagnostics.Log("open copy of " + Diagnostics.Path(path), ex); }   // half-typed XML
                    if (xml == null)
                    {
                        xml = FlareAI.Core.Editing.SafeXml.Load(path, true);
                        if (isOpen) unread.Add(BatchPlan.ProjectPath(path));
                    }
                    var body = BlockSelector.FindBody(xml);
                    if (body == null) continue;
                    texts[path] = HandFixes.ScopeText(body);
                    var blocks = BlockSelector.BodyBlocks(body);
                    foreach (var l in TextLines.Of(blocks, VariableValue)) { lines.Add(l); owners.Add(path); }
                    foreach (var s in StructureCheck.Of(blocks)) { s.DocumentPath = path; s.Block = null; if (s.Place != null) s.Place.Detach(); findings.Add(s); }
                }
                catch (Exception ex) { Diagnostics.Log("project lint: " + Diagnostics.Path(path), ex); }
                if (progress != null && (done % 25 == 0 || done == paths.Count)) progress(done, paths.Count);
            }
            const int Batch = 1500;
            for (var from = 0; from < lines.Count; from += Batch)
            {
                var count = Math.Min(Batch, lines.Count - from);
                var inputs = lines.GetRange(from, count).ConvertAll(l => l.ToLint());
                foreach (var h in _style.Lint(inputs, _project))
                {
                    var f = MapToRun(lines[from + h.Index], h);
                    if (f == null) continue;
                    f.DocumentPath = owners[from + h.Index];
                    f.Block = null;
                    if (f.Place != null) f.Place.Detach();
                    findings.Add(f);
                }
            }
            findings = Settle(findings);
            foreach (var f in findings)
            {
                string t;
                if (string.IsNullOrEmpty(f.Excerpt) || f.DocumentPath == null || !texts.TryGetValue(f.DocumentPath, out t)) continue;
                f.SeenInBody = f.Seen = HandFixes.Count(t, f.Excerpt);   // project issues have no block: both are body counts
            }
            _unread = UnreadNotice(unread);
            Diagnostics.Log("Project lint: " + paths.Count + " files, " + lines.Count + " lines, " + findings.Count + " findings");
            return findings;
        }

        /// <summary>Resolves "Set.Name" to the variable's value for linting; null leaves the variable out.</summary>
        public Func<string, string> VariableValue { get; set; }

        private static StyleFinding MapToRun(TextLine line, LintHit h)
        {
            int start = h.Start, end = h.Start + h.Length;
            var pieces = new List<Segment>();
            foreach (var s in line.Segments)
                if (s.Offset < end && start < s.Offset + s.Text.Length && s.Text.Length > 0) pieces.Add(s);
            var first = pieces.Find(s => s.Run != null && s.Run.Value.Trim().Length > 0);
            if (first == null) return null; // entirely inside variable values, or in whitespace no fix can reach
            var from = Math.Max(start, first.Offset) - first.Offset;
            var to = Math.Min(end, first.Offset + first.Text.Length) - first.Offset;
            // Only a hit wholly inside one run can be fixed mechanically; one that spans markup or a variable
            // is shown on its first run and needs a rewrite.
            return FindingLocator.FromLint(h, first.Run, from, to - from, pieces.Count == 1);
        }

        /// <summary>
        /// Model review for what a linter cannot judge, unit by unit. Only findings that quote a run of their unit
        /// verbatim survive, so every finding can be shown in place; repeats of lint findings are dropped.
        /// </summary>
        public List<StyleFinding> Review(IList<XmlNode> blocks, IList<StyleFinding> lint)
        {
            var units = PrepareReview(blocks, lint);
            var raw = new List<StyleFinding>[units.Count];
            Each(units.Count, i => raw[i] = CallReview(units[i]));
            var kept = new List<StyleFinding>();
            for (var i = 0; i < units.Count; i++) kept.AddRange(AnchorReview(raw[i], units[i], lint));
            return kept;
        }

        /// <summary>
        /// Step 1 (reads the DOM): splits the blocks into review units — one section each ("section", the default), or one block each ("block"), or one
        /// section each — with each unit's prompt: the marked runs, the topic and section it's in, and the lint already
        /// found there. Units with fewer than <paramref name="minWords"/> words (a short heading) are skipped.
        /// </summary>
        public List<ReviewUnit> PrepareReview(IList<XmlNode> blocks, IList<StyleFinding> lint, int minWords = 4)
        {
            var units = new List<ReviewUnit>();
            if (blocks.Count == 0) return units;
            var groups = Routing.ReviewUnit == "section"
                ? ReviewOrder.Sections(blocks)
                : blocks.Select(b => new List<XmlNode> { b }).ToList();
            var title = TopicTitle(blocks[0].OwnerDocument);
            var heading = TitleHeading(blocks[0].OwnerDocument);
            var sections = new List<XmlNode>();   // the heading each unit's "Section:" line names
            var groupOf = new List<List<XmlNode>>();
            foreach (var g in groups)
            {
                var map = RunMap.Of(g);
                if (map.Ids.Count == 0 || WordCount(map) < minWords) continue;
                var unitLint = (lint ?? new List<StyleFinding>()).Where(f => f.DocumentPath == null && g.Exists(b => Contains(b, f))).ToList();
                var sectionHeading = SectionHeading(g[0]);
                var section = sectionHeading == null ? "" : HeadingText(sectionHeading);
                var context = (title.Length > 0 ? "Topic: " + title + "\n" : "") + (section.Length > 0 ? "Section: " + section : "");
                sections.Add(section.Length > 0 ? sectionHeading : null);
                groupOf.Add(g);
                units.Add(new ReviewUnit { Blocks = g, Runs = map, Prompt = _prompts.BuildReview(context, map.Marked, Summarize(unitLint)), Scope = ScopeOf(g), Lint = unitLint,
                                           Above = new List<UnitHeading>(), Headings = new List<UnitHeading>() });
            }
            DescribeHeadings(units, groupOf, heading, title, sections, lint ?? new List<StyleFinding>());
            // Identities come from each unit's own content and words, before the packs are shared: the other sections' packs
            // are sent along for the prompt cache, but they are rules about content this unit doesn't have, so a change to
            // another section must not make this one look new.
            var own = units.Select(u => new HashSet<string>(u.Scope.Content)).ToList();
            ShareScope(units.Select(u => u.Scope).ToList());
            for (var i = 0; i < units.Count; i++)
            {
                var u = units[i];
                var content = own[i];
                u.Identify = () =>
                {
                    var request = Request("review", u.Prompt, Contracts.ReviewSchema, scope: new GuideScope { Content = content, Text = u.Scope.Text, Tags = u.Scope.Tags });
                    u.Identity = Identity(request);
                    u.Model = request.Model;   // a gateway's default is filled in when the request is written
                    u.Context = Identity(Request("review", _prompts.BuildReview("", "", ""), Contracts.ReviewSchema, scope: new GuideScope { Content = content, AllWords = true, Tags = u.Scope.Tags }));
                };
                u.Identify();
            }
            return units;
        }

        /// <summary>
        /// The title and headings each unit's prompt names: the ones outside its own text (<see cref="ReviewUnit.Above"/>),
        /// and the ones inside it that other prompts may name (<see cref="ReviewUnit.Headings"/>).
        /// </summary>
        private static void DescribeHeadings(List<ReviewUnit> units, List<List<XmlNode>> groupOf, XmlNode h1, string title, List<XmlNode> sections, IList<StyleFinding> lint)
        {
            Func<List<XmlNode>, XmlNode, bool> holds = (g, node) => g.Exists(b => b == node || IsInside(node, b));
            Func<XmlNode, List<StyleFinding>> lintOn = node => lint.Where(f => f.DocumentPath == null && Contains(node, f)).ToList();
            var named = sections.Concat(new[] { h1 }).Where(n => n != null).Distinct().ToList();
            for (var i = 0; i < units.Count; i++)
            {
                // The title, then the section. A unit that holds one of them sees its changes in its own text.
                if (h1 == null && title.Length > 0) units[i].Above.Add(new UnitHeading { Text = title, Lint = new List<StyleFinding>() });   // from <title>
                foreach (var node in new[] { h1, sections[i] })
                {
                    if (node == null || holds(groupOf[i], node)) continue;
                    var at = groupOf.FindIndex(g => holds(g, node));
                    units[i].Above.Add(new UnitHeading { Text = HeadingText(node), Lint = lintOn(node), Holder = at < 0 ? null : units[at] });
                }
                foreach (var node in named.Where(n => holds(groupOf[i], n)))
                {
                    var runs = units[i].Runs.Ids.Where(id => IsInside(units[i].Runs.Runs[id], node)).ToList();
                    units[i].Headings.Add(new UnitHeading { Text = HeadingText(node), Lint = lintOn(node), Runs = runs });
                }
            }
        }

        /// <summary>
        /// The units of one check carry the same packs (the union of what they contain) and the team's always-on packs, so
        /// the pack block is written to the cache once and read by the rest. Each unit keeps its own text for word rules.
        /// </summary>
        private void ShareScope(List<GuideScope> scopes)
        {
            var union = new HashSet<string>(scopes.SelectMany(s => s.Content));
            foreach (var s in scopes)
            {
                s.Content = new HashSet<string>(union);
                s.Always = new HashSet<string>(Routing.AlwaysPacks ?? new List<string>());
                s.SharedPacks = scopes.Count > 1;
            }
        }

        /// <summary>Step 2 (no DOM access; runs off the UI thread, several at once): the model's findings for one unit.</summary>
        public List<StyleFinding> CallReview(ReviewUnit unit)
        {
            string asked;
            var resp = Ask("review", unit.Prompt, Contracts.ReviewSchema, out asked, unit.Scope);
            // The gateway refused the default the unit was prepared with: save the review under the model that wrote it.
            if (Routing.For("review").IsDefault && unit.Identify != null && asked != unit.Model) unit.Identify();
            int dropped;
            var raw = Contracts.ReadReview(resp.Json, unit.Runs, out dropped);
            if (dropped > 0) Diagnostics.Log("Review: dropped " + Plural.Of(dropped, "finding") + " that broke the contract");
            // The model may cite only the rules it was given for this unit.
            unit.Allowed = Citable(unit);
            Contracts.KeepCitable(raw, unit.Allowed);
            return raw;
        }

        /// <summary>The ids of the rules sent with the unit; null when there is no guide to say.</summary>
        private HashSet<string> Citable(ReviewUnit unit)
        {
            if (_style == null) return null;
            try { return new HashSet<string>(_style.RuleIdsFor(_project, unit.Scope), StringComparer.OrdinalIgnoreCase); }
            catch (Exception ex) { Diagnostics.Log("rule ids", ex); return null; }
        }

        /// <summary>The unit's saved review without calling the model, or null (no <paramref name="cache"/>, or none saved).</summary>
        public List<StyleFinding> SavedReview(ReviewCache cache, ReviewUnit unit)
        {
            var raw = cache == null ? null : cache.Get(unit);
            if (raw != null) Reused(unit, raw);
            return raw;
        }

        /// <summary>
        /// The unit's review: the saved one, the one already being made for the same request, or a new call that is then saved
        /// (no DOM access; runs off the UI thread).
        /// </summary>
        /// <param name="fresh">The writer asked the AI to look again, so a saved review is not used.</param>
        public List<StyleFinding> ReviewWith(ReviewCache cache, ReviewUnit unit, bool fresh, out bool reused)
        {
            reused = false;
            if (cache == null) return CallReview(unit);
            var raw = cache.GetOrReview(unit, fresh, () => CallReview(unit), out reused);
            if (reused) Reused(unit, raw);
            return raw;
        }

        /// <summary>
        /// Step 2 for a whole check (no DOM access; runs off the UI thread). Every unit with a saved review is answered first,
        /// without a call. The rest then go to the model, the first alone so it writes the provider's prompt cache and the
        /// others read it (<see cref="WarmThenParallel"/>).
        /// </summary>
        /// <param name="fresh">The writer asked the AI to look again: every unit is sent. A unit <paramref name="stopped"/>
        /// keeps from being sent still shows its saved review (<see cref="ReviewOutcome.Earlier"/>).</param>
        /// <param name="call">False to hand back saved reviews only.</param>
        /// <param name="stopped">Asked before each call: true makes no more.</param>
        /// <param name="found">Each unit's findings, possibly several at once. A unit with none to give is not reported.</param>
        public void ReviewUnits(ReviewCache cache, IList<ReviewUnit> units, bool fresh, bool call, Func<bool> stopped,
                                Action<ReviewUnit, List<StyleFinding>, ReviewOutcome> found)
        {
            var send = new List<ReviewUnit>();
            Action<IEnumerable<ReviewUnit>> answer = these =>
            {
                foreach (var unit in these)
                {
                    var saved = fresh ? null : SavedReview(cache, unit);
                    if (saved != null) found(unit, saved, ReviewOutcome.Saved);
                    else send.Add(unit);
                }
            };
            answer(units);
            if (!call) return;
            // Until a gateway has said which models it allows, its default is a guess, and a review is saved under the model
            // that wrote it. So the units left are looked up again once the default is known.
            var gateway = _llm as BifrostClient;
            var byDefault = gateway != null && Routing.For("review").IsDefault;
            if (byDefault && send.Count > 0)
            {
                var model = FindDefault(gateway, stopped);
                var changed = send.Where(u => model != null && u.Model != model).ToList();
                foreach (var unit in changed) unit.Identify();
                if (changed.Count > 0) { var left = send.ToList(); send.Clear(); answer(left); }
            }
            var sent = new bool[send.Count];
            WarmThenParallel(send.Count, Parallelism, i =>
            {
                if (stopped()) return;
                sent[i] = true;
                // The gateway may have refused the default for the first unit: the rest can have a review saved under the next one.
                if (byDefault && gateway.FindDefault(System.Threading.CancellationToken.None) != send[i].Model) send[i].Identify();
                bool reused;
                var raw = ReviewWith(cache, send[i], fresh, out reused);
                found(send[i], raw, reused ? ReviewOutcome.Saved : ReviewOutcome.Reviewed);
            });
            if (!fresh || cache == null) return;
            for (var i = 0; i < send.Count; i++)
            {
                var earlier = sent[i] ? null : cache.Get(send[i]);
                if (earlier == null) continue;
                send[i].Allowed = Citable(send[i]);
                found(send[i], earlier, ReviewOutcome.Earlier);
            }
        }

        /// <summary>The gateway's default model, or null when the writer stopped the check before the gateway answered.</summary>
        private static string FindDefault(BifrostClient gateway, Func<bool> stopped)
        {
            var cancel = new System.Threading.CancellationTokenSource();   // not disposed: the timer can still be calling it
            using (new System.Threading.Timer(_ => { if (stopped()) cancel.Cancel(); }, null, 0, 100))
                try { return gateway.FindDefault(cancel.Token); }
                catch (OperationCanceledException) { return null; }
        }

        private void Reused(ReviewUnit unit, List<StyleFinding> raw)
        {
            unit.Allowed = Citable(unit);   // as the call would have set it, so both give the same findings
            Usage.RecordSaved();
            Diagnostics.Log("Review: used a saved review " + unit.Identity.Substring(0, 8) + ", " + Plural.Of(raw.Count, "finding"));
        }

        /// <summary>
        /// Step 3 (reads the DOM, on the thread that edits): anchor each finding in its live run; drop text edited since
        /// the review and repeats of lint findings. Also drop issues that repeat a built-in check that is turned off.
        /// </summary>
        public List<StyleFinding> AnchorReview(List<StyleFinding> raw, ReviewUnit unit, IList<StyleFinding> lint)
        {
            var kept = new List<StyleFinding>();
            var rules = GuideRules();
            var off = StructureCheck.Rules.Where(r => IsTurnedOff(r.Id)).ToList();
            foreach (var f in raw)
            {
                if (IsTurnedOff(f.RuleId)) continue;   // turned off since the review was cached
                if (off.Any(r => StructureCheck.Names(r, f))) { Diagnostics.Log("AI finding dropped: a built-in check it repeats is turned off"); continue; }
                XmlText run;
                if (f.RunId == null || !unit.Runs.Runs.TryGetValue(f.RunId, out run) || run.ParentNode == null) continue;
                if (TextLines.IsQuoted(run)) continue;   // quoted words are not the writer's to change, as for lint
                var at = run.Value.IndexOf(f.Excerpt, StringComparison.Ordinal);
                if (at < 0) continue;
                Ground(f, rules);
                Reconcile(f, rules, unit.Allowed);
                if (f.Replacement != null)
                {
                    // A replacement that changes a modal verb or drops a code term needs the author: keep the finding, not the fix.
                    var held = MeaningGuard.Check(f.Excerpt, f.Replacement, MeaningGuard.InCode(run));
                    if (held != null) { f.Replacement = null; f.Suggestion = ((f.Suggestion ?? "").Trim() + " " + held).Trim(); }
                    // A replacement under a word rule uses the rule's words or the project's own; otherwise the writer chooses.
                    GuideRule cited;
                    if (f.Replacement != null && f.RuleId != null && rules.TryGetValue(f.RuleId.Trim(), out cited))
                    {
                        var outside = RuleWords.Outside(f.Excerpt, f.Replacement, cited, ProjectTerms(unit));
                        if (outside.Count > 0)
                        {
                            f.Replacement = null;
                            f.Suggestion = ((f.Suggestion ?? "").Trim() + " " + RuleWords.Choose(outside, cited)).Trim();
                            Diagnostics.Log("AI replacement held: a word the rule and project don't contain");
                        }
                    }
                }
                var anchor = FindingLocator.ForSpan(run, at, f.Excerpt.Length, f.Replacement, TextRuns.BlockOf(run));
                f.Before = anchor.Before;
                f.Block = anchor.Block;
                f.Place = anchor.Place;
                PreferOwnLayer(f, unit.Allowed);
                if (!Duplicates(f, lint ?? new List<StyleFinding>())) kept.Add(f);
                else Diagnostics.Log("AI finding dropped: it repeats a lint row");   // no document text: diag.log goes with reports
            }
            return kept;
        }

        /// <summary>
        /// The rules a run-level (wording-only) edit can act on. Word rules come only for words the text uses, as for review;
        /// content packs about formatting (code font, command syntax, placeholders, images, tables, footnotes, emphasis) are
        /// left out, because a run-level edit changes text, never markup. Measured: a one-paragraph rewrite in API docs
        /// carried ~25k characters of rules, 23k of them the Code pack; review and restructure still get every pack.
        /// </summary>
        internal static GuideScope WordingScope(IList<XmlNode> blocks)
        {
            var scope = ScopeOf(blocks);
            scope.Content.ExceptWith(ContentTags.Formatting);
            return scope;
        }

        /// <summary>The unit's content tags and its visible text (reads the DOM: call on the thread that owns it).</summary>
        private static GuideScope ScopeOf(IList<XmlNode> blocks)
        {
            var scope = GuideScope.Of(ContentTags.Of(blocks), string.Join(" ", AcceptedView.Of(blocks).Select(TextLines.InnerTextOf).ToArray()));
            scope.Tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in blocks)
            {
                TextLines.AddConditions(b, scope.Tags);
                foreach (XmlNode inner in b.SelectNodes(".//*")) TextLines.AddConditions(inner, scope.Tags);   // a tagged step or cell
            }
            return scope;
        }

        private static bool Contains(XmlNode block, StyleFinding f)
        {
            return (block == f.Block || TextRuns.BlockOf(block) == f.Block) && block.InnerText.IndexOf(f.Excerpt ?? "", StringComparison.Ordinal) >= 0;
        }

        private static int WordCount(RunMap map)
        {
            var n = 0;
            foreach (var id in map.Ids) n += map.Texts[id].Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
            return n;
        }

        private static XmlNode TitleHeading(XmlDocument doc)
        {
            var body = BlockSelector.FindBody(doc);
            return body == null ? null : body.SelectSingleNode(".//*[local-name()='h1']");
        }

        private static bool IsInside(XmlNode node, XmlNode block)
        {
            for (var n = node.ParentNode; n != null; n = n.ParentNode) if (n == block) return true;
            return false;
        }

        /// <summary>The heading as the author reads it, on one line: pending tracked deletions left out.</summary>
        private static string HeadingText(XmlNode heading)
        {
            var read = string.Join("", AcceptedView.Of(new List<XmlNode> { heading }).Select(TextLines.InnerTextOf).ToArray());
            return System.Text.RegularExpressions.Regex.Replace(read, @"\s+", " ").Trim();
        }

        private static string TopicTitle(XmlDocument doc)
        {
            var h1 = TitleHeading(doc);
            if (h1 != null) return HeadingText(h1);
            var t = doc == null ? null : doc.SelectSingleNode("//*[local-name()='title']");
            return t == null ? "" : t.InnerText.Trim();
        }

        /// <summary>The heading the node falls under (null before the first heading).</summary>
        private static XmlNode SectionHeading(XmlNode node)
        {
            var block = TextRuns.BlockOf(node) ?? node;
            for (var n = block; n != null; n = n.PreviousSibling)
                if (n.NodeType == XmlNodeType.Element && ReviewOrder.IsHeading(n)) return n;
            return null;
        }

        /// <summary>The words the project already uses: the unit's text and the glossary terms.</summary>
        private List<string> ProjectTerms(ReviewUnit unit)
        {
            var terms = new List<string>(unit.Runs.Texts.Values);
            var engine = _style as StyleEngine;
            if (engine != null)
                try { terms.AddRange(engine.GlossaryTerms(_project)); terms.AddRange(engine.RoleNames(_project)); } catch (Exception ex) { Diagnostics.Log("rule words", ex); }
            return terms;
        }

        private Dictionary<string, GuideRule> _rules;
        private Dictionary<string, GuideExample> _examples;

        private List<GuideRule> _ruleList = new List<GuideRule>();

        private Dictionary<string, GuideRule> GuideRules()
        {
            if (_rules != null) return _rules;
            var map = new Dictionary<string, GuideRule>(StringComparer.OrdinalIgnoreCase);
            if (_style == null) return map;
            try { var list = _style.Rules(_project).ToList(); foreach (var r in list) map[r.Id] = r; _ruleList = list; _rules = map; }
            catch (Exception ex) { Diagnostics.Log("guide rules", ex); }
            return map;
        }

        private bool IsTurnedOff(string ruleId)
        {
            if (ruleId == null || _style == null) return false;
            try { return _style.IsOff(_project, ruleId); }
            catch (Exception ex) { Diagnostics.Log("rule off?", ex); return false; }
        }

        /// <summary>The guide rule with this id (for the proposal card), or null.</summary>
        public GuideRule RuleFor(string id)
        {
            GuideRule r;
            return id != null && GuideRules().TryGetValue(id, out r) ? r : null;
        }

        /// <summary>
        /// The rules that flag the same words as this one and are still on, for "turn off this rule" to offer. The generated
        /// glossary checker comes back with <see cref="RuleRef.IsChecker"/> set, named by its checker name. Empty when there
        /// is no layered guide or the rule is unknown.
        /// </summary>
        public List<RuleRef> TwinsOf(string ruleId)
        {
            var found = new List<RuleRef>();
            var engine = _style as StyleEngine;
            if (engine == null || ruleId == null) return found;
            try
            {
                var catalog = RuleCatalog.Build(engine.Compose(_project));
                foreach (var t in RuleChanges.TwinsOf(catalog, ruleId))
                {
                    if (t.Id == null)
                    {
                        if (t.Key == null || !t.Key.EndsWith(".GlossaryTerms", StringComparison.Ordinal)) continue;   // only the glossary checker is offered
                        found.Add(new RuleRef { Id = t.Key, Name = "Glossary terms", Layer = t.Origin, IsChecker = true });
                    }
                    else found.Add(new RuleRef { Id = t.Id, Name = t.Source + " · " + t.Page + ": " + t.Title, Layer = t.Origin });
                }
            }
            catch (Exception ex) { Diagnostics.Log("rule twins", ex); }
            return found;
        }

        /// <summary>The rule's Bad/Good example, or null. Loaded once per runner.</summary>
        public GuideExample ExampleFor(string id)
        {
            if (id == null || _style == null) return null;
            if (_examples == null)
            {
                _examples = new Dictionary<string, GuideExample>(StringComparer.OrdinalIgnoreCase);
                try { foreach (var e in _style.Examples(_project)) _examples[e.Id] = e; }
                catch (Exception ex) { Diagnostics.Log("guide examples", ex); }
            }
            GuideExample g;
            return _examples.TryGetValue(id, out g) ? g : null;
        }

        /// <summary>
        /// Re-asks the model for one proposal with the author's instruction. Returns a new finding (same rule, text
        /// and anchor; new replacement and reason). No DOM access: pass the paragraph text as context.
        /// </summary>
        public StyleFinding Refine(StyleFinding f, string context, string instruction)
        {
            var proposal = (f.Replacement == null ? "(no exact text proposed — needs a rewrite)" : "\"" + f.Replacement + "\"") + " — " + f.Suggestion;
            GuideRule rule = null;
            var known = f.RuleId != null && GuideRules().TryGetValue(f.RuleId, out rule);   // the rule's own pack and words come along
            var json = Ask("refine", _prompts.BuildRefine(context, f.Excerpt, proposal, instruction), Contracts.Refine(), null,
                           GuideScope.Of(known ? rule.Applies : null, context)).Json;
            var r = json["replacement"];
            var replacement = r == null || r.Type == JTokenType.Null ? null : (string)r;
            if (replacement != null) replacement = RunText.Unescape(replacement, f.Excerpt);
            if (replacement != null && (RunText.AddsMarkup(replacement, f.Excerpt) || !XmlChars.Fine(replacement))) replacement = null;
            var why = (string)json["why"];
            // A word the rule and the text don't contain is the writer's to choose, not the model's to invent.
            var outside = known && replacement != null
                ? RuleWords.Outside(f.Excerpt, replacement, rule, context == null ? new string[0] : new[] { context })
                : new List<string>();
            if (outside.Count > 0 && f.Replacement == null) { replacement = null; why = RuleWords.Choose(outside, rule); }
            // The earlier proposal stands when the instruction doesn't apply ("Use select instead of click" on text without
            // "click"), when the answer lost the fix, or when it changes a modal verb or a code term. Measured: 3 of 4
            // non-applying instructions returned the original text or nothing, discarding a better proposal.
            if (f.Replacement != null)
            {
                var held = replacement == null ? null : MeaningGuard.Check(f.Excerpt, replacement, false, "The refined wording");
                string because = (bool?)json["applies"] == false ? "The instruction doesn't apply to this text"
                               : replacement == null || replacement == f.Excerpt && (bool?)json["applies"] != true ? "The refined answer dropped the fix"
                               : held != null ? held.Replace(" Edit it yourself if that is meant.", "")
                               : outside.Count > 0 ? RuleWords.Choose(outside, rule) : null;
                if (because != null)
                {
                    replacement = f.Replacement;
                    why = because.TrimEnd('.') + ", so the earlier suggestion stands. " + f.Suggestion;
                }
            }
            var refinedFinding = new StyleFinding
            {
                Source = "ai", Layer = "ai", Rule = f.Rule, RuleId = f.RuleId, RuleLayer = f.RuleLayer, RuleSection = f.RuleSection, Link = f.Link,
                Severity = f.Severity, Excerpt = f.Excerpt, Before = f.Before, Block = f.Block, Place = f.Place, DocumentPath = f.DocumentPath, RunId = f.RunId,
                Replacement = replacement, Suggestion = string.IsNullOrEmpty(why) ? f.Suggestion : why, Section = f.Section, Order = f.Order
            };
            // The new reason may be about a different rule than the one the card still shows.
            if (refinedFinding.RuleId != null)
                Reconcile(refinedFinding, GuideRules(), new HashSet<string>(new[] { refinedFinding.RuleId }, StringComparer.OrdinalIgnoreCase));
            return refinedFinding;
        }

        /// <summary>Alt text for an image (vision). Null when the model judges it decorative.</summary>
        public string SuggestAlt(LlmImageFile image, string context)
        {
            var images = new List<LlmImage> { new LlmImage { MediaType = image.MediaType, Base64 = image.Base64 } };
            var json = Ask("alt", _prompts.BuildAlt(context), Contracts.Alt(), images, null, false).Json;
            var alt = ((string)json["alt"] ?? "").Trim();
            if ((bool?)json["decorative"] == true || alt.Length == 0) return null;
            if (alt.Length > Contracts.AltMaxLength)
            {
                // Measured: 13 of 20 came back over the limit (average 128). One short retry, then cut at a word boundary.
                Diagnostics.Log("alt: " + alt.Length + " characters; asking for a shorter one");
                var retry = Ask("alt", _prompts.BuildAlt(context) + "\n\nYour first answer was " + alt.Length + " characters: \"" + alt + "\". Say the same in at most " +
                                       Contracts.AltMaxLength + " characters.", Contracts.Alt(), images, null, false).Json;
                var shorter = ((string)retry["alt"] ?? "").Trim();
                if (shorter.Length > 0 && shorter.Length < alt.Length) alt = shorter;
            }
            return Contracts.FitAlt(alt);
        }

        /// <summary>
        /// Meta description, index keywords, search synonyms, micro content and glossary candidates for the blocks: three
        /// small calls, each with its own contract, run at once.
        /// </summary>
        /// <param name="topicPath">The open topic, so the text of the snippets it includes is read too.</param>
        public TopicAssist Assist(IList<XmlNode> blocks, string topicPath = null) { return Assist(ReadForAssist(blocks, topicPath)); }

        /// <summary>
        /// What <see cref="Assist(AssistText)"/> drafts from. It reads the topic and looks up its variables, which Flare
        /// only allows on the UI thread, so it runs there before the calls start.
        /// </summary>
        public AssistText ReadForAssist(IList<XmlNode> blocks, string topicPath)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            return new AssistText { Named = XhtmlFragment.Serialize(AssistSource(blocks, topicPath, values)), Values = values };
        }

        /// <summary>Why there is nothing to draft topic metadata from, or null. Asked before the window opens.</summary>
        public string AssistRefusal(IDocumentAdapter doc)
        {
            var refusal = TopicRefusal(doc);
            if (refusal != null || BlockSelector.FindBody(doc.Document).SelectSingleNode(".//@*[local-name()='conditions'] | .//*[local-name()='snippetBlock' or local-name()='snippetText']") == null) return refusal;
            var leftOut = new List<string>();
            var left = AssistSource(PickAllBlocks(doc), doc.SourcePath, new Dictionary<string, string>(StringComparer.Ordinal), leftOut);
            return leftOut.Count == 0 || left.Any(n => n.InnerText.Trim().Length > 0) ? null : "All of this topic's text has a condition, so House Style didn't draft from it.";
        }

        public TopicAssist Assist(AssistText source)
        {
            var glossary = "";
            if (_style is StyleEngine)
                try { foreach (var g in ((StyleEngine)_style).GlossaryTerms(_project)) glossary += g + "\n"; } catch (Exception ex) { Diagnostics.Log("assist: glossary", ex); }
            // The description keeps variables as Flare stores them in it. Everything else reads their values.
            var values = source.Values;
            var named = source.Named;
            Func<string, string> value = name => { string v; return values.TryGetValue(name, out v) ? v : null; };
            var fragment = TopicDescription.Resolved(named, value);
            var typed = TypedText(named);
            var meta = "Write its meta description and its index keywords (3-8; 'Parent:Child' for a subentry).";
            if (named.Contains("[%="))
                meta += " Text like [%=Set.Name%] is a variable. In the description, write it exactly like that wherever you mean it. In the keywords, use plain words.";
            var parts = new[]
            {
                new KeyValuePair<string, JObject>(meta, Contracts.AssistMeta()),
                new KeyValuePair<string, JObject>("List search synonym groups: up to 5 terms the topic uses, each with the words readers might search for instead.", Contracts.AssistSynonyms()),
                new KeyValuePair<string, JObject>("Write up to 5 micro content entries (a question or phrase readers search for, and a 1-2 sentence answer from the topic) and up to 5 glossary candidates (terms the topic uses but doesn't define).", Contracts.AssistAnswers()),
            };
            var answers = new JObject[parts.Length];
            Each(parts.Length, i => answers[i] = Ask("assist", _prompts.BuildAssist(i == 0 ? named : fragment, glossary.Trim(), parts[i].Key), parts[i].Value, null, null, false).Json);
            var t = new TopicAssist { Description = TopicDescription.UseVariables(TopicDescription.Clean((string)answers[0]["description"]), values, typed) };
            var length = TopicDescription.Length(t.Description, value);
            if (length > TopicDescription.Limit)
            {
                Diagnostics.Log("assist: description is " + length + " characters; asking for a shorter one");
                var ask = meta + " Your first description was " + length + " characters: \"" + t.Description + "\". Say the same in at most " +
                          TopicDescription.Limit + " characters, counting each variable as its value.";
                try
                {
                    var retry = Ask("assist", _prompts.BuildAssist(named, glossary.Trim(), ask), Contracts.AssistDescription(), null, null, false).Json;
                    var shorter = TopicDescription.UseVariables(TopicDescription.Clean((string)retry["description"]), values, typed);
                    if (shorter.Length > 0 && TopicDescription.Length(shorter, value) < length) t.Description = shorter;
                }
                // The long one is kept with the other drafts, and the window says how far over it is.
                catch (LlmException ex) { Diagnostics.Log("assist: no shorter description", ex); }
            }
            foreach (var k in answers[0]["keywords"] ?? new JArray()) t.Keywords.Add(TopicDescription.Resolved((string)k, value));
            foreach (var g in answers[1]["groups"] ?? new JArray())
            {
                var group = new List<string> { (string)g["term"] };
                foreach (var a in g["alternatives"] ?? new JArray()) group.Add((string)a);
                if (group.Count > 1) t.Synonyms.Add(group);
            }
            foreach (var m in answers[2]["micro_content"] ?? new JArray()) t.MicroContent.Add(new KeyValuePair<string, string>((string)m["phrase"], (string)m["response"]));
            foreach (var g in answers[2]["glossary"] ?? new JArray()) t.Glossary.Add(new KeyValuePair<string, string>((string)g["term"], (string)g["definition"]));
            return t;
        }

        /// <summary>The words of a fragment that were typed: its text without markup or variable tokens.</summary>
        private static string TypedText(string fragment)
        {
            var text = System.Text.RegularExpressions.Regex.Replace(fragment, @"\[%=[^%\]]+%\]|<[^>]*>", " ");
            return text.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&amp;", "&");
        }

        /// <summary>
        /// A copy of the blocks as the description is drafted from them: deletions left out, each variable written as
        /// <c>[%=Set.Name%]</c> (its value goes into <paramref name="values"/>), text under a condition left out, and each included snippet's text in its place.
        /// </summary>
        private IList<XmlNode> AssistSource(IList<XmlNode> blocks, string topicPath, IDictionary<string, string> values, List<string> leftOut = null)
        {
            var copy = TrackedChanges.WithoutDeletions(blocks);
            if (copy.Count == 0) return copy;
            var holder = copy[0].OwnerDocument.CreateElement("body");
            foreach (var b in copy) holder.AppendChild(b.CloneNode(true));
            WithoutConditioned(holder, leftOut);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Expand(holder, topicPath, values, seen, 0, leftOut);
            return holder.ChildNodes.Cast<XmlNode>().ToList();
        }

        /// <summary>
        /// Takes out what has a condition: it can be internal, and a description, a keyword or a search answer shows in every
        /// output. The text taken out goes into <paramref name="leftOut"/>.
        /// </summary>
        private static void WithoutConditioned(XmlElement holder, List<string> leftOut)
        {
            foreach (var e in holder.SelectNodes(".//*").Cast<XmlElement>().ToList())
                if (e.GetAttribute("conditions", BlockSelector.MadCapNs).Trim().Length > 0) TakeOut(e, e.InnerText + (e.SelectSingleNode("descendant-or-self::*[local-name()='snippetBlock' or local-name()='snippetText' or local-name()='variable']") == null ? "" : e.Name), leftOut);
        }

        private static void TakeOut(XmlNode n, string text, List<string> leftOut)
        {
            if (leftOut != null && text.Trim().Length > 0) leftOut.Add(text);
            n.ParentNode.RemoveChild(n);
        }

        private void Expand(XmlElement holder, string hostPath, IDictionary<string, string> values, HashSet<string> seen, int depth, List<string> leftOut)
        {
            var doc = holder.OwnerDocument;
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("MadCap", BlockSelector.MadCapNs);
            foreach (var v in holder.SelectNodes(".//MadCap:variable", ns).Cast<XmlElement>().ToList())
            {
                var name = v.GetAttribute("name");
                if (name.Length == 0) continue;
                if (TopicDescription.IsHeading(name)) { v.ParentNode.RemoveChild(v); continue; }   // a description can't hold one
                var value = VariableValue == null ? null : VariableValue(name);
                if (value != null) values[name] = value;
                v.ParentNode.ReplaceChild(doc.CreateTextNode(TopicDescription.Token(name)), v);
            }
            if (depth > 4 || string.IsNullOrEmpty(hostPath)) return;
            foreach (var s in holder.SelectNodes(".//MadCap:snippetBlock | .//MadCap:snippetText", ns).Cast<XmlElement>().ToList())
            {
                // Only the project's own snippets are read, and checked before the file system is touched.
                var path = SafePath.Resolve(SafePath.ProjectRoot(hostPath), System.IO.Path.GetDirectoryName(hostPath) ?? "", s.GetAttribute("src"));
                if (path == null || !System.IO.File.Exists(path) || !seen.Add(path)) continue;
                try
                {
                    var body = BlockSelector.FindBody(FlareAI.Core.Editing.SafeXml.Load(path, true));
                    if (body == null) continue;
                    var all = new List<string>();
                    TextLines.AddConditions(body, all);   // the whole snippet's
                    if (all.Count > 0) { TakeOut(s, body.InnerText, leftOut); continue; }
                    var inner = doc.CreateElement("div");
                    foreach (var c in TrackedChanges.WithoutDeletions(body.ChildNodes.Cast<XmlNode>().ToList())) inner.AppendChild(doc.ImportNode(c, true));
                    WithoutConditioned(inner, leftOut);
                    Expand(inner, path, values, seen, depth + 1, leftOut);
                    while (inner.FirstChild != null) s.ParentNode.InsertBefore(inner.FirstChild, s);
                    s.ParentNode.RemoveChild(s);
                }
                catch (Exception ex) { Diagnostics.Log("snippet " + Diagnostics.Path(path), ex); }
                finally { seen.Remove(path); }   // one snippet can be included twice
            }
        }

        /// <summary>
        /// Candidate style-guide rules from an author's notes, an old guide, or another tool's prompt: the notes are split
        /// into paragraphs-sized chunks, each read on its own (small, focused jobs).
        /// </summary>
        public List<RuleCandidate> ExtractRules(string notes)
        {
            var chunks = GuideBuilder.Chunks(notes);
            var answers = new JArray[chunks.Count];
            Each(chunks.Count, i => answers[i] = (JArray)(Ask("extract", _prompts.BuildExtract(chunks[i]), Contracts.Extract()).Json["rules"] ?? new JArray()));
            var all = new JArray();
            foreach (var a in answers) foreach (var r in a) all.Add(r);
            return GuideBuilder.FromExtracted(all);
        }

        /// <summary>
        /// Candidate rules from each source in turn, each marked with the source it came from. A rule that repeats one
        /// from an earlier source is left out, so it stays listed under the first.
        /// </summary>
        public List<RuleCandidate> ExtractRules(IEnumerable<NoteSource> sources)
        {
            var all = new List<RuleCandidate>();
            foreach (var src in sources)
            {
                var found = src.Pdf != null ? ExtractRulesFromPdf(src.Pdf, src.Name)
                          : string.IsNullOrWhiteSpace(src.Text) ? new List<RuleCandidate>() : ExtractRules(src.Text);
                foreach (var c in found)
                {
                    c.Source = src.Name;
                    if (!all.Any(h => RuleCandidate.SameRule(h, c))) all.Add(c);
                }
            }
            return all;
        }

        /// <summary>Candidate rules from a PDF of notes or an old style guide. The model reads the PDF itself, so scans and layouts work too.</summary>
        public List<RuleCandidate> ExtractRulesFromPdf(byte[] pdf, string fileName)
        {
            var doc = new LlmImage { MediaType = "application/pdf", Base64 = Convert.ToBase64String(pdf) };
            var notes = "The notes are in the attached PDF file (" + fileName + "). Read all of it.";
            var answer = Ask("extract", _prompts.BuildExtract(notes), Contracts.Extract(), documents: new List<LlmImage> { doc });
            return GuideBuilder.FromExtracted((JArray)(answer.Json["rules"] ?? new JArray()));
        }

        private static readonly Dictionary<string, int> SnippetUses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Counts the project's snippets again, after its files were replaced.</summary>
        public static void ForgetSnippetUses() { lock (SnippetUses) SnippetUses.Clear(); }

        /// <summary>How many topics and snippets in the project include this snippet (by file name). Cached per session.</summary>
        public static int SnippetUsage(string snippetPath)
        {
            lock (SnippetUses)
            {
                int n;
                if (SnippetUses.TryGetValue(snippetPath, out n)) return n;
                var name = System.IO.Path.GetFileName(snippetPath);
                foreach (var file in ProjectFiles(snippetPath, true))   // an excluded topic still uses the snippet
                {
                    if (string.Equals(file, snippetPath, StringComparison.OrdinalIgnoreCase)) continue;
                    try { if (System.IO.File.ReadAllText(file).IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) n++; }
                    catch (Exception) { }
                }
                SnippetUses[snippetPath] = n;
                return n;
            }
        }

        private static readonly HashSet<string> Generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "rule", "rules", "guide", "style", "google", "company", "team", "word", "words", "list", "general", "writing", "write", "overrides",
            "changes", "text", "content", "about", "other", "avoid", "using", "instead", "don't", "make", "when", "that", "this", "with", "your",
            "from", "they", "them", "their", "have", "more", "than", "only", "such", "also", "each", "which", "what", "language", "documentation", "docs"
        };

        /// <summary>Content words of a title or rule, crudely stemmed ("claims" → "claim"), generic words left out.</summary>
        private static HashSet<string> Stems(string text)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches((text ?? "").ToLowerInvariant(), @"[a-z][a-z']{3,}"))
            {
                var w = m.Value;
                if (Generic.Contains(w)) continue;
                if (w.EndsWith("ies") && w.Length > 5) w = w.Substring(0, w.Length - 3) + "y";
                else if (w.EndsWith("es") && w.Length > 5 && !w.EndsWith("ses")) w = w.Substring(0, w.Length - 2);
                else if (w.EndsWith("s") && !w.EndsWith("ss")) w = w.Substring(0, w.Length - 1);
                set.Add(w);
            }
            return set;
        }

        private static HashSet<string> ReasonStems(StyleFinding f)
        {
            return Stems(f.Suggestion);
        }

        private static HashSet<string> RuleStems(GuideRule r)
        {
            return Stems(r.Page + " " + r.Section + " " + r.Text + " " + r.Display);   // not the examples: they repeat everyday words ("Our product") that say nothing about the rule
        }

        /// <summary>
        /// True when the reason was written for this rule: at least half of the rule's title words appear in the reason, or
        /// at least half of the reason's words belong to the rule. One or two shared everyday words do not count: a reason
        /// that mentions "financial institution" in passing must not agree with the Audience rule about that phrase.
        /// </summary>
        private static bool Agrees(StyleFinding f, GuideRule r)
        {
            var reason = ReasonStems(f);
            if (reason.Count == 0) return true;
            var title = Stems(r.Page + " " + r.Section);
            int t = 0;
            foreach (var s in title) if (reason.Contains(s)) t++;
            if (t > 0 && t * 2 >= title.Count) return true;
            var body = RuleStems(r);
            int shared = 0;
            foreach (var s in reason) if (body.Contains(s)) shared++;
            return shared > 0 && shared * 2 >= reason.Count;
        }

        /// <summary>
        /// When the reason does not agree with the rule the model cited, the card shows the one other rule the reason
        /// agrees with (not turned off, sent with the unit, no tie), or no rule at all.
        /// </summary>
        private void Reconcile(StyleFinding f, Dictionary<string, GuideRule> rules, ICollection<string> allowed)
        {
            GuideRule cited;
            if (f.RuleId == null || !rules.TryGetValue(f.RuleId.Trim(), out cited)) return;
            var reason = ReasonStems(f);
            if (reason.Count == 0) return;
            if (Agrees(f, cited)) return;
            GuideRule best = null;
            int bestScore = 0;
            bool tied = false;
            foreach (var r in _ruleList)
            {
                if (r.IsLint) continue;
                if (allowed != null && !allowed.Contains(r.Id)) continue;
                if (IsTurnedOff(r.Id)) continue;
                if (!Agrees(f, r)) continue;
                var stems = RuleStems(r);
                int score = 0;
                foreach (var s in reason) if (stems.Contains(s)) score++;
                if (score > bestScore) { best = r; bestScore = score; tied = false; }
                else if (score == bestScore && score > 0) tied = true;
            }
            var from = f.RuleId;
            if (best != null && !tied)
            {
                f.RuleId = best.Id; f.RuleLayer = best.Layer; f.RuleSection = best.Section; f.Link = best.Link;
                Diagnostics.Log("Review: reason disagrees with " + from + ", shows " + best.Id);
            }
            else
            {
                f.RuleId = null; f.RuleLayer = null; f.RuleSection = null; f.Link = null;
                Diagnostics.Log("Review: reason disagrees with " + from + ", no rule shown");
            }
        }

        /// <summary>
        /// A finding that cites a Google rule cites the team's rule instead only when a later layer (company, team, personal,
        /// project) has a rule on the same subject that was sent with the unit and the reason is about that team rule.
        /// Measured: 15 of 15 marketing claims cited Google's excessive-claims rule, not the team's Claims rule.
        /// "Same subject": the two rules' pages or sections share a content word ("Excessive claims" / "Claims").
        /// Otherwise the cited rule stays and nothing is said about an override.
        /// </summary>
        private void PreferOwnLayer(StyleFinding f, ICollection<string> allowed)
        {
            GuideRule cited;
            if (f.RuleId == null || !string.Equals(f.RuleLayer, GoogleLayer, StringComparison.OrdinalIgnoreCase) || !GuideRules().TryGetValue(f.RuleId, out cited)) return;
            var subject = Stems(cited.Page + " " + cited.Section);
            if (subject.Count == 0) return;
            var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in _ruleList) if (r.Layer != null && !rank.ContainsKey(r.Layer)) rank[r.Layer] = rank.Count;
            GuideRule best = null;
            foreach (var r in _ruleList)
            {
                if (r.IsLint || string.Equals(r.Layer, GoogleLayer, StringComparison.OrdinalIgnoreCase)) continue;
                if (allowed != null && !allowed.Contains(r.Id)) continue;
                if (!Stems(r.Page + " " + r.Section).Overlaps(subject)) continue;
                if (!Agrees(f, r)) continue;
                if (IsTurnedOff(r.Id)) continue;
                if (best == null || rank[r.Layer] > rank[best.Layer]) best = r;
            }
            if (best == null) return;
            Diagnostics.Log("Review: cites " + best.Id + " (overrides " + f.RuleId + ")");
            f.RuleId = best.Id; f.RuleLayer = best.Layer; f.RuleSection = best.Section; f.Link = best.Link;
        }

        /// <summary>Keeps a cited rule only if it exists in the guide; attaches its layer, section, and link.</summary>
        private static void Ground(StyleFinding f, Dictionary<string, GuideRule> rules)
        {
            GuideRule rule;
            if (f.RuleId != null && rules.TryGetValue(f.RuleId.Trim(), out rule))
            {
                f.RuleId = rule.Id; f.RuleLayer = rule.Layer; f.RuleSection = rule.Section;
                if (string.IsNullOrEmpty(f.Link)) f.Link = rule.Link;
                if (rule.Level != null) f.Severity = rule.Level;
            }
            else f.RuleId = null; // "general", or a made-up id
        }

        /// <summary>The layer of the generated Google guide: its examples are compiled and validated by the maintainers.</summary>
        public const string GoogleLayer = "google";

        /// <summary>
        /// The examples Validate's AI check runs: the team's own layers (company, team, personal, project) by default.
        /// Google's ~620 examples are validated offline when the guide is compiled; checking them again costs about $15
        /// and half an hour, so they are included only when the owner asks.
        /// </summary>
        public static List<GuideExample> ExamplesToVerify(IEnumerable<GuideExample> examples, bool includeGoogle)
        {
            return (examples ?? new GuideExample[0])
                .Where(e => includeGoogle || !string.Equals(e.Layer, GoogleLayer, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        /// <summary>Model calls <see cref="VerifyExamples"/> makes for these examples (one per Bad, one per Good).</summary>
        public static int VerifyCalls(IEnumerable<GuideExample> examples)
        {
            return (examples ?? new GuideExample[0]).Sum(e => (string.IsNullOrEmpty(e.Bad) ? 0 : 1) + (string.IsNullOrEmpty(e.Good) ? 0 : 1));
        }

        /// <summary>
        /// Checks that the AI applies prose rules: each Bad example must produce a finding citing that rule, each
        /// Good example must not. One model call per example sentence, <see cref="Parallelism"/> at a time (the first
        /// alone, to write the prompt cache the rest read). Results come back in the examples' order.
        /// </summary>
        /// <param name="progress">(calls done, calls in all); called from worker threads.</param>
        public List<ExampleResult> VerifyExamples(IList<GuideExample> examples, Action<int, int> progress = null)
        {
            var rules = GuideRules();
            var results = examples.Select(ex => new ExampleResult { Example = ex }).ToList();
            var jobs = new List<KeyValuePair<int, bool>>();   // (example, bad?)
            for (var i = 0; i < examples.Count; i++)
            {
                if (!string.IsNullOrEmpty(examples[i].Bad)) jobs.Add(new KeyValuePair<int, bool>(i, true));
                if (!string.IsNullOrEmpty(examples[i].Good)) jobs.Add(new KeyValuePair<int, bool>(i, false));
            }
            var done = 0;
            Each(jobs.Count, j =>
            {
                var ex = examples[jobs[j].Key];
                if (jobs[j].Value) results[jobs[j].Key].BadCaught = Cites(ex.Bad, ex.Id, rules);
                else results[jobs[j].Key].GoodClean = !Cites(ex.Good, ex.Id, rules);
                var n = System.Threading.Interlocked.Increment(ref done);
                if (progress != null) progress(n, jobs.Count);
            });
            return results;
        }

        private bool Cites(string text, string id, Dictionary<string, GuideRule> rules)
        {
            var doc = new XmlDocument();
            doc.LoadXml("<html><body><p>" + System.Security.SecurityElement.Escape(text) + "</p></body></html>");
            var units = PrepareReview(new List<XmlNode> { doc.DocumentElement["body"].FirstChild }, null, 1);
            if (units.Count == 0) return false;
            GuideRule rule;
            if (rules.TryGetValue(id, out rule)) units[0].Scope.Content.UnionWith(rule.Applies);   // the rule under test must be in the prompt
            foreach (var f in CallReview(units[0]))
            {
                Ground(f, rules);
                if (string.Equals(f.RuleId, id, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>The block that currently holds the finding's text (blocks are replaced by edits), or null.</summary>
        public XmlNode LocateElement(IDocumentAdapter doc, StyleFinding f)
        {
            // The issue's own list item, paragraph or cell, which a rewrite of that issue changes; null when it is gone.
            XmlText run; int start;
            if (f.ImageSrc == null && FindingLocator.TryLocate(doc.Document, f, out run, out start)) return IssuePlace.ElementOf(run);
            return LocateBlock(doc, f);
        }

        public XmlNode LocateBlock(IDocumentAdapter doc, StyleFinding f)
        {
            return FindingLocator.LocateBlock(doc.Document, f);
        }

        /// <summary>Lint + review in one call (the UI runs the two phases separately to show lint results first).</summary>
        public List<StyleFinding> CheckStyle(IDocumentAdapter doc)
        {
            var blocks = PickCheckBlocks(doc);
            var lint = Lint(blocks);
            lint.AddRange(LintSnippets(blocks, doc.SourcePath));
            var all = new List<StyleFinding>(lint);
            all.AddRange(Review(blocks, lint));
            return all;
        }

        /// <summary>Selects the finding's text in the editor, or its image for an image finding. False when it is no longer in the topic.</summary>
        public bool GoTo(IDocumentAdapter doc, StyleFinding f)
        {
            if (doc.TextView != TextView.None) return false;
            if (f.ImageSrc != null)
            {
                XmlElement img;
                return FindingLocator.TryLocateImage(doc.Document, f, out img) && doc.SelectNode(img);
            }
            XmlText run; int start;
            return FindingLocator.TryLocate(doc.Document, f, out run, out start) && doc.SelectText(run, start, f.Excerpt.Length);
        }

        /// <summary>
        /// Applies the replacements of fixable findings as word-level tracked changes in one undoable operation.
        /// Every finding is placed again right before its edit (each edit changes the text nodes), right-most first. Of two
        /// fixes that share words only the right-most is made. Returns how many were applied.
        /// </summary>
        public int ApplyFixes(IDocumentAdapter doc, IEnumerable<StyleFinding> findings, string operationName)
        {
            int leftOut;
            return ApplyFixes(doc, findings, operationName, out leftOut);
        }

        /// <summary>As the overload without it; <paramref name="leftOut"/> is how many weren't made because they share words with one that was.</summary>
        public int ApplyFixes(IDocumentAdapter doc, IEnumerable<StyleFinding> findings, string operationName, out int leftOut)
        {
            int n = 0, left = 0;
            leftOut = 0;
            if (doc.TextView != TextView.None) return 0;   // its XML may be out of date: nothing is written, nothing goes stale
            WriteTracked(doc.SourcePath,() => n = ApplyFixesNow(doc, findings, operationName, out left));
            leftOut = left;
            return n;
        }

        private int ApplyFixesNow(IDocumentAdapter doc, IEnumerable<StyleFinding> findings, string operationName, out int leftOut)
        {
            leftOut = 0;
            var order = new Dictionary<XmlNode, int>();
            var body = BlockSelector.FindBody(doc.Document);
            if (body == null) return 0;
            var all = TextRuns.Of(new List<XmlNode> { body });
            for (var i = 0; i < all.Count; i++) order[all[i]] = i;

            var places = new List<FixPlace>();
            foreach (var f in findings)
            {
                XmlText run; int start; int pos;
                if (!f.CanFix) continue;
                if (FindingLocator.TryLocate(doc.Document, f, out run, out start) && order.TryGetValue(run, out pos))
                    places.Add(new FixPlace { Finding = f, Run = run, RunOrder = pos, Start = start });
                else f.IsStale = true; // can't be placed safely: surface "Text changed", don't skip silently
            }
            // Right-most first, so the text of the fixes still to come stays where it is.
            var todo = new List<FixPlace>();
            var inTheWay = new List<FixPlace>();   // for each fix left out, the one that takes its words
            foreach (var place in places.OrderByDescending(x => x.RunOrder).ThenByDescending(x => x.Start))
            {
                var next = todo.Count == 0 ? null : todo[todo.Count - 1];
                if (next != null && next.Run == place.Run && next.Start < place.Start + place.Finding.Excerpt.Length) inTheWay.Add(next);
                else todo.Add(place);
            }
            if (todo.Count == 0) return 0;

            var applied = 0;
            var earlier = TrackedChanges.IdsInUse(doc.Document);
            doc.Edit(operationName, () =>
            {
                foreach (var place in todo)
                {
                    var f = place.Finding;
                    XmlText run; int start;
                    if (!StillThere(doc.Document, place, earlier, out run, out start)) { f.IsStale = true; continue; }
                    if (doc.ReplaceSpan(run, start, f.Excerpt.Length, f.Replacement)) { f.IsFixed = true; f.Written = true; applied++; }
                }
            });
            leftOut = inTheWay.Count(x => x.Finding.IsFixed);
            Diagnostics.Log("Applied " + operationName + ": " + applied + "/" + places.Count + " text fix(es), " + leftOut + " left out");
            return applied;
        }

        /// <summary>Where a fix goes, worked out before the first one is written.</summary>
        private sealed class FixPlace
        {
            public StyleFinding Finding;
            public XmlText Run;
            public int RunOrder, Start;
        }

        /// <summary>
        /// The fix's own place while its operation runs. Until the operation ends, nothing in the topic says which words it has
        /// deleted, so a search can find the fix's words in them or in another sentence. A place counts only when it is the
        /// planned one, or has the same text before it and isn't in a change this operation made.
        /// </summary>
        private static bool StillThere(XmlDocument doc, FixPlace place, HashSet<string> earlier, out XmlText run, out int start)
        {
            run = place.Run; start = place.Start;
            var excerpt = place.Finding.Excerpt;
            bool exact;
            var planned = TextRuns.BlockOf(run) != null && start + excerpt.Length <= run.Value.Length && string.CompareOrdinal(run.Value, start, excerpt, 0, excerpt.Length) == 0;
            return (planned || (FindingLocator.TryLocate(doc, place.Finding, out run, out start, out exact) && exact)) && !TrackedChanges.IsInNewChange(run, earlier);
        }

        // ---- rewrite / ask ---------------------------------------------------------------------

        /// <summary>The instruction a one-click rewrite sends. Pass it to Rewrite, so it is validated, linted and applied like any rewrite.</summary>
        public string PresetInstruction(RewritePreset p) { return _prompts.BuildPreset(p); }

        public RewriteProposal Rewrite(IDocumentAdapter doc, string instruction)
        {
            return Rewrite(doc, PickBlocks(doc), instruction);
        }

        public RewriteProposal Rewrite(IDocumentAdapter doc, IList<XmlNode> blocks, string instruction)
        {
            return Rewrite(doc, blocks, instruction, true);
        }

        /// <summary>
        /// Rewrite by wording only: each block is its own job (run at once), the model returns new text for the runs it
        /// changes — never markup — so the structure can't break. Applied as word-level tracked changes. If the task needs
        /// structural edits, the proposal says so (<see cref="RewriteProposal.NeedsRestructure"/>); see <see cref="Restructure"/>.
        /// </summary>
        /// <param name="lint">False for style-guide topics: they quote the very words their rules ban.</param>
        /// <param name="task">Route: "rewrite", or "draft" for owner edits to the style guide.</param>
        /// <param name="correctsOnly">
        /// The instruction only corrects errors (<see cref="RewritePreset.CorrectsOnly"/>): the model isn't told to fix lint findings,
        /// and each paragraph goes through <see cref="GrammarPass"/> in place of the rewrite request.
        /// </param>
        public RewriteProposal Rewrite(IDocumentAdapter doc, IList<XmlNode> blocks, string instruction, bool lint, string task = "rewrite", bool correctsOnly = false)
        {
            TextViews.RequireWritable(doc);   // no AI call for a change that couldn't be made
            foreach (var b in blocks)
                if (BlockSelector.IsOpaque(b))
                    throw new InvalidOperationException("The selection includes a " + b.Name + ", which cannot be rewritten in place. Select text inside a paragraph instead.");
            var notes = new List<string>();
            var found = lint ? SafeLint(blocks, notes) : new List<StyleFinding>();
            var forModel = correctsOnly ? new List<StyleFinding>() : found;
            var proposal = RewriteRuns(blocks, instruction, forModel, task, correctsOnly);
            proposal.Notes = notes;
            var skipped = LeftOut(doc, blocks);
            if (!lint || _style == null || notes.Count > 0) return WithNote(WithHeld(proposal), skipped);

            // Self-check: lint our own result and give the model one chance to fix what it left behind.
            var left = Significant(SafeLint(proposal.ProposedBlocks, notes, blocks));
            var had = correctsOnly ? Significant(found) : new List<StyleFinding>();
            var fix = Beyond(left, had, proposal.ProposedBlocks, blocks);
            // Fix Grammar asks the model nothing about style, so a second try would be the first one again.
            if (fix.Count > 0 && !correctsOnly)
            {
                var ask = "Also fix these, which your first version left in:\n";
                var repaired = RewriteRuns(blocks, (string.IsNullOrEmpty(instruction) ? "" : instruction + "\n") + ask + Summarize(fix), forModel, task, correctsOnly);
                var leftAfter = Significant(SafeLint(repaired.ProposedBlocks, notes, blocks));
                var dropped = proposal.Changed.Where(kv => !repaired.Changed.ContainsKey(kv.Key)).ToList();
                if (Beyond(leftAfter, had, repaired.ProposedBlocks, blocks).Count < fix.Count)
                {
                    foreach (var kv in proposal.LeftOut) if (!repaired.Changed.ContainsKey(kv.Key)) repaired.LeftOut[kv.Key] = kv.Value;
                    // Said when the writer would otherwise read that there was nothing to change.
                    if (repaired.WordPlan.Count == 0) foreach (var kv in dropped) repaired.LeftOut[kv.Key] = NotMade(kv.Value);
                    if (string.IsNullOrEmpty(repaired.RestructureNote)) repaired.RestructureNote = proposal.RestructureNote;
                    repaired.Suggested |= proposal.Suggested;
                    repaired.Notes = notes; proposal = repaired; left = leftAfter;
                }
            }
            proposal.RemainingLint = left;
            return WithNote(WithHeld(proposal), skipped);
        }

        private static RewriteProposal WithNote(RewriteProposal proposal, string note)
        {
            if (note != null) proposal.Notes.Add(note);
            return proposal;
        }

        /// <summary>
        /// The findings in <paramref name="after"/> that weren't there before. A finding was there when the same rule flagged
        /// the same words, or a corrected spelling of them, in the same block; counting per rule would miss one fixed and one added.
        /// </summary>
        private static List<StyleFinding> Beyond(List<StyleFinding> after, List<StyleFinding> before, IList<XmlNode> afterBlocks, IList<XmlNode> beforeBlocks)
        {
            var added = after.ToList();
            var was = before.ToList();
            Func<StyleFinding, IList<XmlNode>, int> place = (f, blocks) => blocks.ToList().FindIndex(b => Contains(b, f));
            foreach (var same in new Func<string, string, bool>[] { (a, b) => a == b, RunText.Similar })
                for (var i = 0; i < added.Count; i++)
                {
                    var f = added[i];
                    var at = was.FindIndex(o => o.Rule == f.Rule && same(o.Excerpt ?? "", f.Excerpt ?? "") && place(o, beforeBlocks) == place(f, afterBlocks));
                    if (at < 0) continue;
                    was.RemoveAt(at);
                    added.RemoveAt(i--);
                }
            return added;
        }

        /// <summary>
        /// Answers a question about the blocks in words. One call; nothing is written to the document and nothing is
        /// proposed, so an answer can never reach <see cref="Apply"/>.
        /// </summary>
        public string Answer(IDocumentAdapter doc, IList<XmlNode> blocks, string question)
        {
            var fragment = XhtmlFragment.Serialize(TrackedChanges.WithoutDeletions(blocks));
            var scope = WordingScope(blocks);
            var json = Ask("answer", _prompts.BuildQuestion(fragment, question), Contracts.Answer(), null, scope).Json;
            return Contracts.ReadAnswer(json, _style == null ? null : _style.RuleIdsFor(_project, scope));
        }

        /// <summary>The proposal's notes plus why any change was held back for the author.</summary>
        private static RewriteProposal WithHeld(RewriteProposal p)
        {
            if (p.Held.Count > 0 || p.LeftOut.Count > 0) p.Notes = (p.Notes ?? new List<string>()).Concat(p.Held).Concat(p.LeftOut.Values.Distinct()).ToList();
            return p;
        }

        /// <summary>How the reason starts when a sentence is left as it was (<see cref="MeaningGuard.Check"/>).</summary>
        internal const string KeptLead = "House Style kept some text as it was because the suggested wording";

        /// <summary>How the reason starts when the rest of a sentence is still corrected.</summary>
        internal const string LeftOutLead = "House Style left out one change because the suggested wording";

        /// <summary>
        /// Takes out of <paramref name="changes"/> what Flare can't write, a change at the start of text that follows inline
        /// markup, so it isn't offered, and says so in <paramref name="held"/>. A rewording loses the run's whole change.
        /// Returns the runs left with no change.
        /// </summary>
        private List<string> LeaveOutUnwritable(RunMap map, Dictionary<string, string> changes, List<string> held, bool correctsOnly, List<string> terms,
                                                CorrectionContext judged = null)
        {
            var dropped = new List<string>();
            foreach (var id in changes.Keys.ToList())
            {
                var before = TextRuns.SplitsBlockAfter(map.Runs[id]);
                if (before == null) continue;
                var old = map.Texts[id];
                string was, now;
                var rest = WordDiff.WithoutStartChange(old, changes[id], out was, out now);
                if (rest == changes[id]) continue;
                // A rewording is written whole or not at all: part of it would be text nobody wrote. Fix Grammar's changes
                // are separate corrections, so the others can go ahead.
                if (!correctsOnly)
                {
                    held.Add(NotAfter(before, old, changes[id]));
                    changes.Remove(id);
                    dropped.Add(id);
                    continue;
                }
                held.Add(NotAfter(before, was, now));
                // What is left must still pass on its own.
                if (rest != old && MeaningGuard.Check(old, rest, false, LeftOutLead, correctsOnly, terms, judged == null ? null : judged.For(InLinkOrBold(map.Runs[id]), EndsBlock(map.Runs[id]))) == null) changes[id] = rest;
                else { changes.Remove(id); dropped.Add(id); }
            }
            return dropped;
        }

        private void SortSuggestions(List<RunMap> maps, Dictionary<string, string>[] asked, Dictionary<string, string>[] changes,
                                     List<string> terms, CorrectionContext judged, GrammarPass.Result[] passed, GrammarPass grammar,
                                     Dictionary<string, string>[] routes, RewriteProposal proposal)
        {
            var runs = new List<Actions.Suggestions.Run>();
            for (var i = 0; i < maps.Count; i++)
                foreach (var kv in asked[i])
                {
                    var node = maps[i].Runs[kv.Key];
                    if (MeaningGuard.InCode(node)) continue;
                    var old = maps[i].Texts[kv.Key];
                    string made;
                    runs.Add(new Actions.Suggestions.Run
                    {
                        Node = node, Id = kv.Key, Unpassed = passed[i] == null ? null : passed[i].Unpassed, Routes = routes[i],Old = old, Asked = kv.Value, Final = changes[i].TryGetValue(kv.Key, out made) ? made : old,
                        Context = judged == null ? null : judged.For(InLinkOrBold(node), EndsBlock(node)),
                        Checks = passed[i] == null ? null : passed[i].Checks.Where(f => f.Item1 == kv.Key).Select(f => f.Item2).ToList()
                    });
                }
            Actions.Suggestions.Sort(runs, terms, grammar?.Spelling, proposal, (node, old, now) =>
            {
                var before = TextRuns.SplitsBlockAfter(node);
                if (before == null) return null;
                string was, wouldBe;
                return WordDiff.WithoutStartChange(old, now, out was, out wouldBe) == now ? null : NotAfter(before, was, wouldBe);
            });
        }

        /// <summary>Fix Grammar's pass, over this runner's guide, glossary, dictionary and model.</summary>
        private GrammarPass Grammar(string task, List<string> terms, CorrectionContext judged, int parallelism)
        {
            var route = Routing.For(task);
            return new GrammarPass
            {
                Model = route.Model, Effort = route.Effort, MaxTokens = Math.Max(_maxTokens, AnthropicClient.DefaultMaxTokens), Parallelism = parallelism,
                Glossary = terms, Names = VariableValues(), Spelling = judged.HasDictionary ? Spelling : null, Language = judged.Language, InProject = judged.InProject, Trace = GrammarTrace,
                Ask = request => Saved(task, request)
            };
        }

        /// <summary>A request's answer as JSON: the saved one, or a call's. Null when the answer isn't in the format asked for.</summary>
        private JObject Saved(string task, LlmRequest request)
        {
            var key = Answers == null ? null : Identity(request);
            var saved = key == null ? null : Answers.GetAnswer(key);
            if (saved != null)
                try { return JObject.Parse(saved); }
                catch (Newtonsoft.Json.JsonException) { }
            LlmResponse response;
            try { request.Task = task; response = Ask(request); }
            catch (LlmException ex) when (ex.Failure == LlmFailure.Contract) { return null; }
            // An answer without what was asked for is not saved, so that running again asks again.
            var whole = response.Json != null && (request.Schema?["required"] ?? new JArray()).All(name => response.Json[(string)name] != null);
            if (key != null && whole) Answers.PutAnswer(key, response.Json.ToString(Newtonsoft.Json.Formatting.None));
            return response.Json;
        }

        /// <summary>The values of the guide's and the project's variables.</summary>
        private List<string> VariableValues()
        {
            var engine = _style as StyleEngine;
            if (engine == null) return new List<string>();
            try { return engine.Compose(_project).Layers.SelectMany(l => l.Variables).Select(v => v.Value).ToList(); }
            catch (Exception ex) { Diagnostics.Log("variables", ex); return new List<string>(); }
        }

        /// <summary>What Fix Grammar's changes are judged against: the guide's words, the glossary and the topic.</summary>
        private CorrectionContext Judge(XmlNode block, List<string> terms)
        {
            var body = block.OwnerDocument == null ? null : BlockSelector.FindBody(block.OwnerDocument);
            var root = block.OwnerDocument == null ? null : block.OwnerDocument.DocumentElement;
            var language = root == null ? "" : root.GetAttribute("xml:lang");
            if (language.Length == 0 && root != null) language = root.GetAttribute("lang");
            // Variables filled in, so that a name they hold counts.
            var topic = TextLines.Of(new List<XmlNode> { body ?? block }, VariableValue).Select(l => l.Text).ToArray();
            var context = new CorrectionContext(terms, string.Join("\u2029", topic), false, Spelling, language);
            foreach (XmlNode bold in (body ?? block).SelectNodes(".//*[local-name()='b' or local-name()='strong']"))
                foreach (Match m in Regex.Matches(bold.InnerText, @"\p{L}+")) context.Bold.Add(m.Value);
            context.InProject = ProjectVocabulary.ElsewhereThan(_project);
            return context;
        }

        /// <summary>No text follows the run in its paragraph.</summary>
        private static bool EndsBlock(XmlNode run)
        {
            var block = TextRuns.BlockOf(run);
            for (var n = run; n != null && n != block; n = n.ParentNode)
                for (var next = n.NextSibling; next != null; next = next.NextSibling)
                    if (next.InnerText.Trim().Length > 0 || next.LocalName == "variable") return false;
            return true;
        }

        private static bool InLinkOrBold(XmlNode run)
        {
            for (var n = run.ParentNode; n != null && n.NodeType == XmlNodeType.Element; n = n.ParentNode)
                if (n.LocalName == "a" || n.LocalName == "xref" || n.LocalName == "b" || n.LocalName == "strong") return true;
            return false;
        }

        /// <summary>
        /// Paired punctuation (the commas around a clause, brackets, quotes) is changed together or not at all. Takes out
        /// of <paramref name="changes"/> the marks whose other half isn't being made, and returns the runs left with no change.
        /// </summary>
        private static List<string> KeepPairsTogether(RunMap map, Dictionary<string, string> asked, Dictionary<string, string> changes, List<string> held)
        {
            var missing = new HashSet<char>();
            foreach (var kv in asked)
            {
                string made;
                var old = map.Texts[kv.Key];
                var wanted = Corrections.MarkChanges(old, kv.Value);
                var got = Corrections.MarkChanges(old, changes.TryGetValue(kv.Key, out made) ? made : old);
                foreach (var mark in wanted.Keys.Where(k => !got.ContainsKey(k) || got[k] != wanted[k]))
                    foreach (var c in Corrections.WithPartner(mark)) missing.Add(c);
            }
            // A bracket or a quote the answer itself leaves open.
            Func<bool, string> all = changed => string.Concat(map.Ids.Select(id => changed && changes.ContainsKey(id) ? changes[id] : map.Texts[id]).ToArray());
            var was = Corrections.Unpaired(all(false));
            foreach (var mark in Corrections.Unpaired(all(true)).Where(c => was.IndexOf(c) < 0)) missing.Add(mark);

            var dropped = new List<string>();
            if (missing.Count == 0) return dropped;
            var said = false;
            foreach (var id in changes.Keys.ToList())
            {
                var old = map.Texts[id];
                if (!Corrections.MarkChanges(old, changes[id]).Keys.Any(missing.Contains)) continue;
                said = true;
                var rest = MeaningGuard.WithoutMarks(old, changes[id], missing);
                if (rest != old) changes[id] = rest;
                else { changes.Remove(id); dropped.Add(id); }
            }
            if (said) held.Add(Actions.Suggestions.PairNotOffered);
            return dropped;
        }

        /// <summary>Tells the writer a paragraph was left alone because only part of its rewording could be made.</summary>
        private static string NotPartly(XmlNode block)
        {
            return "House Style left \"" + Opening(block) + "\" as it was because only part of the suggested change could be made.";
        }

        private static string Opening(XmlNode block)
        {
            var text = block.InnerText.Trim();
            return text.Length > 40 ? text.Substring(0, 37) + "…" : text;
        }

        /// <summary>
        /// Said when text is left alone because its parts have different conditions, or only some have one. A rewording moves words
        /// between the parts, and what is internal would show in every output.
        /// </summary>
        private static string PartHasCondition(XmlNode block)
        {
            return "House Style left \"" + Opening(block) + "\" as it was because not all of it has the same conditions.";
        }

        /// <summary>Why a change right after <paramref name="element"/> is left to the writer.</summary>
        private static string NotAfter(XmlNode element, string was, string now)
        {
            string what;
            switch (element.NodeType == XmlNodeType.Comment ? "comment" : element.LocalName)
            {
                case "a": case "xref": what = "a link"; break;
                case "variable": what = "a variable"; break;
                case "img": what = "an image"; break;
                case "br": what = "a line break"; break;
                case "comment": what = "a comment"; break;
                case "change": what = "a tracked change"; break;
                case "b": case "i": case "u": case "em": case "strong": case "span": case "code": case "sub": case "sup": what = "formatted text"; break;
                default: what = "other markup"; break;
            }
            var word = was.Trim();
            var spaceOnly = now.Length > 0 && char.IsWhiteSpace(now[0]) && now.Trim() == word;
            return "House Style left out a change" + (word.Length == 0 ? "" : " at \"" + (word.Length > 40 ? word.Substring(0, 37) + "…" : word) + "\"") +
                   " because Flare can't make a tracked change directly after " + what + ". " + (spaceOnly ? "Add the space yourself." : "Make that change yourself.");
        }

        /// <summary>The terms the guide's glossaries define, with their abbreviations.</summary>
        private List<string> GlossaryWords()
        {
            var engine = _style as StyleEngine;
            if (engine == null) return new List<string>();
            try { return engine.Glossary(_project).SelectMany(g => new[] { g.Term, g.Abbr }).Where(t => !string.IsNullOrEmpty(t)).ToList(); }
            catch (Exception ex) { Diagnostics.Log("glossary", ex); return new List<string>(); }
        }

        /// <summary>What to tell the writer about a refused change to run <paramref name="id"/>, which the answer may have made up.</summary>
        private static string NotMade(RunMap map, string id)
        {
            string old;
            return map.Texts.TryGetValue(id, out old) ? NotMade(old) : "House Style didn't make one of the suggested changes. Check the text yourself.";
        }

        /// <summary>Tells the writer about one change left out, quoting enough of the run to find it.</summary>
        private static string NotMade(string old)
        {
            old = old.Trim();
            return "House Style didn't make a suggested change to \"" + (old.Length > 60 ? old.Substring(0, 57) + "…" : old) + "\". Check that text yourself.";
        }

        private RewriteProposal RewriteRuns(IList<XmlNode> blocks, string instruction, List<StyleFinding> lint, string task, bool correctsOnly)
        {
            var proposal = new RewriteProposal
            {
                OriginalBlocks = blocks, View = AcceptedView.Of(blocks), Validation = new ValidationResult(), Notes = new List<string>(),
                RemainingLint = new List<StyleFinding>(), WordPlan = new List<StyleFinding>()
            };
            var units = blocks.Select(b => new { Block = b, Map = RunMap.Of(new List<XmlNode> { b }), Scope = WordingScope(new List<XmlNode> { b }) }).ToList();
            ShareScope(units.Select(u => u.Scope).ToList());
            var prompts = units.Select(u => _prompts.BuildRunRewrite(instruction, u.Map.Marked, Summarize(lint.Where(f => f.DocumentPath == null && Contains(u.Block, f)).ToList()),
                                                                     Contracts.DescribeContinuations(u.Map))).ToList();
            var changes = new Dictionary<string, string>[units.Count];
            var restructure = new bool[units.Count];
            var restructureNotes = new string[units.Count];
            var rejected = new HashSet<string>[units.Count];
            var terms = correctsOnly ? GlossaryWords() : null;
            var judged = correctsOnly ? Judge(units[0].Block, terms) : null;
            var grammar = correctsOnly ? Grammar(task, terms, judged, units.Count == 1 ? Parallelism : 1) : null;
            var passed = new GrammarPass.Result[units.Count];
            Each(units.Count, i =>
            {
                rejected[i] = new HashSet<string>(StringComparer.Ordinal);
                if (units[i].Map.Ids.Count == 0) { changes[i] = new Dictionary<string, string>(); return; }
                var errors = new List<string>();
                if (correctsOnly)
                {
                    passed[i] = grammar.Run((XmlElement)units[i].Block);
                    changes[i] = Contracts.ReadRewrite(passed[i].Answer, units[i].Map, errors, out restructure[i], out restructureNotes[i], rejected[i], true);
                    GrammarTrace?.Invoke("spacing", units[i].Map, changes[i]);
                    return;
                }
                if (units[i].Map.PartlyConditioned) { changes[i] = new Dictionary<string, string>(); return; }
                var schema = Contracts.RewriteSchema;
                changes[i] = Contracts.ReadRewrite(Ask(task, prompts[i], schema, null, units[i].Scope).Json, units[i].Map, errors, out restructure[i], out restructureNotes[i], rejected[i], correctsOnly);
                if (errors.Count > 0)
                {
                    // One retry with the contract breaches spelled out; then keep what was valid.
                    Diagnostics.Log(task + ": " + errors.Count + " contract breach(es), retrying");
                    Diagnostics.LogContent(task + ": contract breaches: " + string.Join(" ", errors.ToArray()));   // they quote the text
                    var retryErrors = new List<string>();
                    var firstNote = restructureNotes[i];
                    var retry = Contracts.ReadRewrite(Ask(task, prompts[i] + "\n\nYour previous answer broke the format: " + string.Join(" ", errors.ToArray()) + " Answer again.", schema, null, units[i].Scope).Json,
                                                      units[i].Map, retryErrors, out restructure[i], out restructureNotes[i], rejected[i], correctsOnly);
                    if (string.IsNullOrEmpty(restructureNotes[i])) restructureNotes[i] = firstNote;
                    if (retryErrors.Count <= errors.Count) changes[i] = retry;
                    if (retryErrors.Count > 0) Diagnostics.Log(task + ": still " + retryErrors.Count + " breach(es); kept the valid changes");
                }
            });

            if (!correctsOnly) foreach (var u in units.Where(u => u.Map.PartlyConditioned)) proposal.Held.Add(PartHasCondition(u.Block));

            // A change that couldn't be used, in either answer, and isn't made some other way: the writer is told.
            for (var i = 0; i < units.Count; i++)
            {
                proposal.Suggested |= changes[i].Count > 0 || rejected[i].Count > 0 || passed[i] != null && passed[i].Refused.Count > 0;
                foreach (var id in rejected[i].Where(r => !changes[i].ContainsKey(r)))
                {
                    proposal.LeftOut[i + "/" + id] = NotMade(units[i].Map, id);
                }
            }

            // Changes only the author may make (a modal verb, a code term, text inside code) are held back, with the reason.
            var asked =changes.Select(c => new Dictionary<string, string>(c)).ToArray();
            var refused = new bool[units.Count];
            for (var i = 0; i < units.Count; i++)
                foreach (var id in changes[i].Keys.ToList())
                {
                    var context = judged == null ? null : judged.For(InLinkOrBold(units[i].Map.Runs[id]), EndsBlock(units[i].Map.Runs[id]));
                    var old = units[i].Map.Texts[id];
                    var inCode = MeaningGuard.InCode(units[i].Map.Runs[id]);
                    var held = MeaningGuard.Check(old, changes[i][id], inCode, KeptLead, correctsOnly, terms, context);
                    if (held == null) { proposal.Changed[i + "/" + id] = old; continue; }
                    // Corrections stand on their own, so only the one that needs the author is left out.
                    // Corrections stand on their own, and each change held back is offered or named when they are sorted.
                    if (correctsOnly && !inCode)
                    {
                        List<string> reasons;
                        var rest = MeaningGuard.WithoutHeld(old, changes[i][id], LeftOutLead, terms, out reasons, context);
                        if (rest != old)
                        {
                            changes[i][id] = rest;
                            proposal.Changed[i + "/" + id] = old;
                        }
                        else changes[i].Remove(id);
                        continue;
                    }
                    changes[i].Remove(id);
                    refused[i] = true;
                    proposal.Held.Add(held);
                }

            // A sentence the answer split is one the guard can't judge by rule, so one narrow question does.
            if (correctsOnly)
            {
                var split = PromptBuilder.BuiltIn("action-fix-grammar-split.md");
                for (var i = 0; i < units.Count; i++)
                    foreach (var id in asked[i].Keys.Where(k => !MeaningGuard.InCode(units[i].Map.Runs[k])).ToList())
                    {
                        var old = units[i].Map.Texts[id];
                        string made;
                        if (!changes[i].TryGetValue(id, out made)) made = old;
                        var now = SentenceSplit.Apply(units[i].Map, units[i].Block, id, made, asked[i][id], user =>
                        {
                            var request = Request(task, user, SentenceSplit.Schema, guide: false);
                            request.System = split;
                            request.SystemPacks = request.SystemTerms = null;
                            request.Effort = "low";
                            return Saved(task, request);
                        });
                        if (now == null || now == made) continue;
                        changes[i][id] = now;
                        proposal.Changed[i + "/" + id] = old;
                    }
            }

            // What isn't proven to be a correction goes back to being the writer's call. What the second check refused is said.
            var routes = new Dictionary<string, string>[units.Count];
            if (correctsOnly)
                for (var i = 0; i < units.Count; i++)
                {
                    if (passed[i] == null) continue;
                    var evidence = new GrammarEvidence(grammar, passed[i].Unpassed);
                    foreach (var id in changes[i].Keys.ToList())
                    {
                        var old = units[i].Map.Texts[id];
                        changes[i][id] = evidence.Keep(units[i].Map, units[i].Block, id, old, changes[i][id]);
                        if (changes[i][id] != old) continue;
                        changes[i].Remove(id);
                        proposal.Changed.Remove(i + "/" + id);
                    }
                    routes[i] = evidence.Routes;
                    proposal.Held.AddRange(passed[i].Refused);
                }

            for (var i = 0; i < units.Count; i++)
            {
                var said = proposal.Held.Count;
                foreach (var id in LeaveOutUnwritable(units[i].Map, changes[i], proposal.Held, correctsOnly, terms, judged))
                    proposal.Changed.Remove(i + "/" + id);
                refused[i] |= proposal.Held.Count > said || rejected[i].Any(r => !changes[i].ContainsKey(r));
                if (correctsOnly)
                {
                    foreach (var id in KeepPairsTogether(units[i].Map, asked[i], changes[i], proposal.Held))
                        proposal.Changed.Remove(i + "/" + id);
                }
                else if (refused[i] && changes[i].Count > 0)
                {
                    // A rewording moves words between the runs, so part of it would be text nobody wrote.
                    proposal.Held.Add(NotPartly(units[i].Block));
                    foreach (var id in changes[i].Keys) proposal.Changed.Remove(i + "/" + id);
                    changes[i].Clear();
                }
            }

            if (correctsOnly) SortSuggestions(units.Select(u => u.Map).ToList(), asked, changes, terms, judged, passed, grammar, routes, proposal);

            if (judged != null && !judged.HasDictionary && (proposal.Held.Count > 0 || proposal.Suggestions.Count > 0))
                proposal.Held.Add("Your PC has no spell checker for this topic's language, so House Style left spelling corrections for you to make.");

            var proposed = new List<XmlNode>();
            for (var i = 0; i < units.Count; i++)
            {
                var map = units[i].Map;
                var clone = units[i].Block.CloneNode(true);
                var cloneRuns = TextRuns.Of(new List<XmlNode> { clone }).Where(r => r.Value.Trim().Length > 0).ToList();
                for (var k = 0; k < map.Ids.Count && k < cloneRuns.Count; k++)
                {
                    string text;
                    if (!changes[i].TryGetValue(map.Ids[k], out text)) continue;
                    cloneRuns[k].Value = text;
                    var run = map.Runs[map.Ids[k]];
                    var block = TextRuns.BlockOf(run) ?? units[i].Block;
                    if (!WordDiff.PlanRun(run, text, block, proposal.WordPlan, correctsOnly))
                        proposal.WordPlan.Add(FindingLocator.ForSpan(run, 0, run.Value.Length, text, block));
                }
                proposed.Add(clone);
                // Correcting never changes the structure, but the writer still hears that the model saw a need.
                if (restructure[i] && !correctsOnly) proposal.NeedsRestructure = true;
                else if (restructure[i] && string.IsNullOrEmpty(restructureNotes[i]))
                    proposal.LeftOut[i + "/structure"] = "The AI says this text also needs a change that Fix Grammar doesn't make. Check it yourself.";
                // The note says what restructuring is needed, or what only the author can supply.
                if (!string.IsNullOrEmpty(restructureNotes[i])) proposal.RestructureNote = (proposal.RestructureNote == null ? "" : proposal.RestructureNote + " ") + restructureNotes[i];
            }
            proposal.ProposedBlocks = AcceptedView.Of(proposed);
            proposal.ProposedXml = XhtmlFragment.Serialize(proposal.ProposedBlocks);
            if (proposal.NeedsRestructure)
            {
                var lost = LostSentence(string.Join(" ", proposal.View.Select(b => b.InnerText).ToArray()), string.Join(" ", proposal.ProposedBlocks.Select(b => b.InnerText).ToArray()));
                if (lost != null)
                    proposal.ApplyBlocked = "The wording-only version leaves out \"" + (lost.Length > 60 ? lost.Substring(0, 57) + "…" : lost) +
                                            "\", which the task needs moved, not deleted. Use Restructure instead.";
            }
            return proposal;
        }

        /// <summary>
        /// Structural rewrite (split a step, make a list): the model returns XHTML, which must pass the validator. Applied
        /// word-level when the structure turns out unchanged, otherwise as a block replacement.
        /// </summary>
        public RewriteProposal Restructure(IDocumentAdapter doc, IList<XmlNode> blocks, string instruction)
        {
            TextViews.RequireWritable(doc);
            foreach (var b in blocks)
                if (BlockSelector.IsOpaque(b))
                    throw new InvalidOperationException("The selection includes a " + b.Name + ", which cannot be rewritten in place. Select text inside a paragraph instead.");
            var view = AcceptedView.Of(blocks);
            var notes = new List<string>();
            var lint = SafeLint(blocks, notes);
            var kind = string.IsNullOrEmpty(instruction) ? ActionKind.Rewrite : ActionKind.Ask;
            var user = _prompts.BuildUser(kind, XhtmlFragment.Serialize(view), instruction, Summarize(lint));
            var kept = XhtmlValidator.Protected(view);
            var contract = Contracts.RestructureKeeps + (kept.Count == 0 ? "" : "\nIn this fragment, these are:\n" + XhtmlFragment.Serialize(kept));
            user = contract + "\n\n" + user;
            var proposal = Propose(doc, blocks, view, user, "restructure");
            if (proposal.Validation.Corrections.Count > 0)
            {
                // One more try, told what to put back. It counts only if it passes the same checks and changes something.
                Diagnostics.Log("restructure: protected content changed, asking once more");
                var again = Propose(doc, blocks, view, user + "\n\nYour previous answer was refused. " +
                                    string.Join(" ", proposal.Validation.Corrections.ToArray()) + " Answer again.", "restructure");
                if (again.Validation.IsValid && !Unchanged(again)) proposal = again;
            }
            if (proposal.Validation.IsValid && Unchanged(proposal))
                proposal.NoChange = "House Style couldn't restructure this text. Try describing the new paragraphs or list you want.";
            proposal.Notes = notes;
            proposal.RemainingLint = proposal.Validation.IsValid ? Significant(SafeLint(proposal.ProposedBlocks, notes, blocks)) : new List<StyleFinding>();
            return WithNote(proposal, LeftOut(doc, blocks));
        }

        /// <summary>The suggestion has the original's structure and words, so there is nothing to apply.</summary>
        private static bool Unchanged(RewriteProposal p) { return p.WordPlan != null && p.WordPlan.Count == 0; }

        private RewriteProposal Propose(IDocumentAdapter doc, IList<XmlNode> blocks, IList<XmlNode> view, string user, string task)
        {
            // The edit-family schema, so restructure reads the review/rewrite cache entry instead of writing its own.
            var resp = Ask(task, Contracts.RestructureFields + "\n\n" + user, Contracts.EditSchema, null, ScopeOf(blocks));
            var proposal = new RewriteProposal { OriginalBlocks = blocks, View = view, Raw = resp, Validation = new ValidationResult(), Notes = new List<string>(), RemainingLint = new List<StyleFinding>() };
            try
            {
                proposal.ProposedXml = Contracts.ReadRevised(resp);
                proposal.ProposedBlocks = XhtmlFragment.ParseInto(proposal.ProposedXml, doc.Document);
                proposal.Validation = XhtmlValidator.Validate(view, proposal.ProposedBlocks);
                if (proposal.Validation.IsValid)
                {
                    var held = MeaningGuard.Check(string.Join(" ", view.Select(b => b.InnerText).ToArray()), string.Join(" ", proposal.ProposedBlocks.Select(b => b.InnerText).ToArray()), false, "Check this edit, because it");
                    if (held != null) proposal.Validation.Warnings.Add(held.Replace(" Edit it yourself if that is meant.", ""));
                    proposal.WordPlan = WordDiff.Plan(view, proposal.ProposedBlocks, blocks);
                    if (proposal.WordPlan == null && TrackedChanges.HasPending(blocks))
                        proposal.Validation.Errors.Add("This edit restructures text that has pending tracked changes. Accept or reject those changes (Review tab) first, or ask for a wording-only edit.");
                    else if (proposal.WordPlan == null)
                        proposal.ApplyBlocked = NodeWrites.Refusal(blocks, proposal.ProposedBlocks);   // a node replacement Flare can't take safely
                }
            }
            catch (XmlException xe)
            {
                proposal.Validation.Errors.Add("Response is not well-formed XML: " + xe.Message);
            }
            catch (FormatException fe)
            {
                proposal.Validation.Errors.Add(fe.Message);
            }
            return proposal;
        }

        /// <summary>
        /// Applies a validated proposal as one undoable tracked operation: word-level replacements when the
        /// proposal kept the structure, otherwise a block replacement. Refuses if validation failed — the UI must
        /// not bypass this. Returns a one-line description of what was applied.
        /// </summary>
        public string Apply(IDocumentAdapter doc, RewriteProposal proposal, string operationName)
        {
            if (proposal == null || !proposal.Validation.IsValid)
                throw new ChangeNotMadeException("Cannot apply: the suggestion failed validation.");
            TextViews.RequireWritable(doc);
            if (proposal.ApplyBlocked != null) throw new ChangeNotMadeException(proposal.ApplyBlocked);

            var plan = proposal.WordPlan;
            // A suggestion already made has changed the text around the corrections, so they are placed again.
            if (proposal.SuggestionApplied) return ApplyAfterSuggestion(doc, proposal, operationName);
            if (plan != null)
            {
                if (plan.Count == 0) return "No wording changes to apply.";
                // All-or-nothing: only go word-level when every piece can be found right now.
                var locatable = plan.TrueForAll(f => { XmlText r; int s; return FindingLocator.TryLocate(doc.Document, f, out r, out s); });
                if (locatable)
                {
                    var n = ApplyFixes(doc, plan, operationName);
                    if (n == plan.Count) { Written(proposal, proposal.Corrections); return "Applied as " + Plural.Of(n, "word-level tracked change") + "."; }
                    Diagnostics.Log(operationName + ": only " + n + "/" + plan.Count + " word edits applied");
                    if (n == 0) throw new ChangeNotMadeException("Flare couldn't select the text to change, so nothing was changed. Make this change in the topic yourself.");
                    return proposal.Shortfall = "Made " + n + " of " + plan.Count + " changes. Flare couldn't select the text for the rest. Check the topic, or press Ctrl+Z to undo.";
                }
                Diagnostics.Log(operationName + ": word plan not locatable, falling back to block replacement");
            }
            if (TrackedChanges.HasPending(proposal.OriginalBlocks))
                throw new ChangeNotMadeException("The paragraph has pending tracked changes and this edit cannot be applied word by word. Accept or reject them (Review tab) first.");
            var refusal = NodeWrites.Refusal(proposal.OriginalBlocks, proposal.ProposedBlocks);
            if (refusal != null) throw new ChangeNotMadeException(refusal);   // never the Redo crash path (variables)
            WriteTracked(doc.SourcePath, () => doc.ReplaceBlocks(operationName, proposal.OriginalBlocks, proposal.ProposedBlocks));
            Diagnostics.Log("Applied " + operationName + ": " + proposal.OriginalBlocks.Count + " → " + proposal.ProposedBlocks.Count + " blocks");
            return "Applied as a paragraph-level tracked change (the edit restructures the text).";
        }

        private string ApplyAfterSuggestion(IDocumentAdapter doc, RewriteProposal proposal, string operationName)
        {
            var left = proposal.Corrections.Where(c => !proposal.Made.Contains(c)).ToList();
            var plan = Actions.Suggestions.Plan(doc.Document, left);
            var n = plan == null ? 0 : ApplyFixes(doc, plan, operationName);
            if (n == 0) throw new ChangeNotMadeException("The text has changed since House Style checked it, so nothing was changed. Run Fix Grammar again.");
            if (n < plan.Count) return proposal.Shortfall = "Made " + n + " of " + plan.Count + " changes. Flare couldn't select the text for the rest. Check the topic, or press Ctrl+Z to undo.";
            Written(proposal, left);
            return "Applied as " + Plural.Of(n, "word-level tracked change") + ".";
        }

        /// <summary>
        /// Makes one of Fix Grammar's suggestions, with any correction still to be made in its sentence, as one tracked
        /// change and takes it off the list. Nothing is written when the text it changes is no longer there.
        /// </summary>
        public void Apply(IDocumentAdapter doc, RewriteProposal proposal, Suggestion suggestion, string operationName)
        {
            TextViews.RequireWritable(doc);
            var edits = suggestion.Edits.Concat(suggestion.Corrections.Where(c => !proposal.Made.Contains(c))).ToList();
            var plan = Actions.Suggestions.Plan(doc.Document, edits);
            if (plan == null) throw new ChangeNotMadeException("The text has changed since House Style checked it, so nothing was changed. Run Fix Grammar again.");
            foreach (var f in plan)
            {
                XmlText run; int start;
                if (!FindingLocator.TryLocate(doc.Document, f, out run, out start)) continue;
                var before = TextRuns.SplitsBlockAfter(run);
                if (before != null && start == 0) throw new ChangeNotMadeException(NotAfter(before, f.Excerpt, f.Replacement));
            }
            var n = ApplyFixes(doc, plan, operationName);
            if (n == 0) throw new ChangeNotMadeException("Flare couldn't select the text to change, so nothing was changed. Make this change in the topic yourself.");
            proposal.SuggestionApplied = true;
            proposal.Suggestions.Remove(suggestion);
            proposal.Taken.Add(suggestion);
            if (n < plan.Count) throw new ChangeNotMadeException("Made " + n + " of " + plan.Count + " changes. Flare couldn't select the text for the rest. Check the topic, or press Ctrl+Z to undo.");
            Written(proposal, edits.Where(proposal.Corrections.Contains));
        }

        /// <summary>
        /// Makes every listed fix as one tracked operation, so one Ctrl+Z takes them all back. Nothing is written when
        /// the text they change is no longer there.
        /// </summary>
        public string ApplyAll(IDocumentAdapter doc, RewriteProposal proposal, IList<Suggestion> listed, string operationName)
        {
            TextViews.RequireWritable(doc);
            var edits = listed.SelectMany(s => s.Edits.Concat(s.Corrections)).Distinct().Where(e => !proposal.Made.Contains(e)).ToList();
            var plan = Actions.Suggestions.Plan(doc.Document, edits);
            if (plan == null) throw new ChangeNotMadeException("The text has changed since House Style checked it, so nothing was changed. Run Fix Grammar again.");
            var n = ApplyFixes(doc, plan, operationName);
            if (n == 0) throw new ChangeNotMadeException("Flare couldn't select the text to change, so nothing was changed. Make these changes in the topic yourself.");
            proposal.SuggestionApplied = true;
            foreach (var s in listed.ToList()) proposal.Suggestions.Remove(s);
            if (n < plan.Count) return proposal.Shortfall = "Made " + n + " of " + plan.Count + " changes. Flare couldn't select the text for the rest. Check the topic, or press Ctrl+Z to undo.";
            Written(proposal, edits.Where(proposal.Corrections.Contains));
            return "Applied as " + Plural.Of(n, "word-level tracked change") + ".";
        }

        /// <summary>Records corrections now in the topic and shows the rows that are left as their sentences read.</summary>
        private static void Written(RewriteProposal proposal, IEnumerable<TextEdit> corrections)
        {
            foreach (var c in corrections.ToList()) proposal.Made.Add(c);
            foreach (var s in proposal.Suggestions.Concat(proposal.Proven)) s.Context = Actions.Suggestions.Context(s, proposal.Made);
        }

        // ---- helpers -----------------------------------------------------------------------------

        /// <summary>
        /// The first sentence of <paramref name="before"/> (4+ words) that is gone from <paramref name="after"/>: fewer than
        /// half of its content words are still there. Null when every sentence survives, reworded or not.
        /// </summary>
        public static string LostSentence(string before, string after)
        {
            var words = new HashSet<string>(System.Text.RegularExpressions.Regex.Matches((after ?? "").ToLowerInvariant(), @"[a-z0-9']+").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value));
            foreach (var s in System.Text.RegularExpressions.Regex.Split((before ?? "").Trim(), @"(?<=[.!?])\s+"))
            {
                var content = System.Text.RegularExpressions.Regex.Matches(s.ToLowerInvariant(), @"[a-z0-9']+").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).ToList();
                if (content.Count < 4) continue;
                var key = content.Where(w => w.Length > 3).ToList();
                if (key.Count == 0) continue;
                if (key.Count(words.Contains) * 2 < key.Count) return System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
            }
            return null;
        }

        private List<StyleFinding> SafeLint(IList<XmlNode> blocks, List<string> notes, IEnumerable<XmlNode> at = null)
        {
            try { return Lint(blocks, at); }
            catch (Exception ex)
            {
                Diagnostics.Log("docstyle", ex);
                notes.Add("The rules couldn't be loaded. " + ex.Message);
                return new List<StyleFinding>();
            }
        }

        private static List<StyleFinding> Significant(List<StyleFinding> findings)
        {
            return findings.FindAll(f => f.Severity != "suggestion");
        }

        /// <summary>Compact list the model can act on: one line per finding.</summary>
        public static string Summarize(IList<StyleFinding> findings)
        {
            if (findings == null || findings.Count == 0) return "";
            var sb = new StringBuilder();
            foreach (var f in findings)
            {
                sb.Append("- \"").Append(f.Excerpt).Append('"');
                if (f.Replacement != null) sb.Append(" to \"").Append(f.Replacement).Append('"');
                sb.Append(" (").Append(f.Rule).Append(": ").Append(f.Suggestion).AppendLine(")");
            }
            return sb.ToString().TrimEnd();
        }

        private static bool Duplicates(StyleFinding ai, IList<StyleFinding> lint)
        {
            foreach (var l in lint)
            {
                if (l.Block != ai.Block && l.Before != ai.Before) continue;
                // Same or narrower text than a lint hit = a repeat.
                if (l.Excerpt.IndexOf(ai.Excerpt, StringComparison.Ordinal) >= 0) return true;
                // Wider text whose fix rewrites the lint hit's words = the same problem quoted with its sentence (tester
                // report: one issue listed twice). A broader AI finding that leaves those words alone (a passive sentence) stays.
                if (ai.Replacement != null && l.Excerpt.Length > 0 && ai.Excerpt.IndexOf(l.Excerpt, StringComparison.Ordinal) >= 0
                    && ai.Replacement.IndexOf(l.Excerpt, StringComparison.Ordinal) < 0)
                    return true;
            }
            return false;
        }
    }
}

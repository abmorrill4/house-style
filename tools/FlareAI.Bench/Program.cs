using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using FlareAI.Scoring;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench
{
    /// <summary>
    /// Runs the plugin's review (lint + structure + AI) over a corpus made by scripts/make-corpus.py, scores it against
    /// the seeded ground truth, simulates each author accepting or rejecting what they're shown (per-author feedback
    /// files, then the Tune analysis), and tries run-level rewrites on blocks with known defects.
    ///
    ///   FlareAI.Bench [--corpus corpus] [--model claude-sonnet-5-5] [--effort medium] [--unit block|section]
    ///                 [--sample 40] [--no-ai] [--rewrites 10] [--parallel 3] [--out bench-out\name]
    ///                 [--gateway http://host:port]   (Bifrost; virtual key from BIFROST_VK or HOUSESTYLE_TEST_BIFROST_KEY;
    ///                                                 the model is openai/gpt-6-luna unless --model names one, and without
    ///                                                 ANTHROPIC_API_KEY the address can come from HOUSESTYLE_TEST_BIFROST_URL)
    ///   FlareAI.Bench summarize bench-out
    ///
    /// Every Flare project under --corpus is linted against itself (its variables, glossary and StyleGuide), file by file as Lint Project
    /// does; the v1 ground-truth report is about the shallowest project (corpus/DigitalBanking).
    ///
    /// Label scoring (Bench v2, docs/testing/BENCH.md): when the corpus has labels.jsonl the findings are scored per rule, layer,
    /// context, project and split. Lint-only runs can be gated against the committed baseline:
    ///   FlareAI.Bench --no-ai --check              compare with tests/baselines/bench-lint.json, exit 1 on a regression
    ///   FlareAI.Bench --no-ai --update-baseline    rewrite the baseline from this run
    ///   FlareAI.Bench baseline-diff old.json new.json   rule rows that differ (for the PR-body check)
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            RegexLimit.Apply();
            try
            {
                if (args.Length > 0 && args[0] == "grammar") return Grammar.GrammarBench.Run(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "cases") return Cases.Run(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "attack") return Cases.RunAttack(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "grammar-confidence") return Grammar.ConfidenceTable.Run(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "grammar-blocks") return Grammar.Large.Blocks(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "grammar-propose") return Grammar.Large.Propose(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "confirm") return Cases.RunConfirm(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "grammar-outside") return Grammar.Outside.Run(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "grammar-checks") return Grammar.Checks.Run(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "grammar-types") return Grammar.EditType.Run(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "grammar-compare") return Grammar.Paired.Run(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "grammar-rescore") return Grammar.Rescore.Run(args.Skip(1).ToArray());
                if (args.Length > 0 && args[0] == "summarize"){ Console.Write(Summarize(args.Length > 1 ? args[1] : "bench-out")); return 0; }
                if (args.Length > 0 && args[0] == "baseline-diff")
                {
                    foreach (var r in LabelScoring.ChangedRules(JObject.Parse(File.ReadAllText(args[1])), JObject.Parse(File.ReadAllText(args[2])))) Console.WriteLine(r);
                    return 0;
                }
                return new Bench(Options.Parse(args)).Run();
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        /// <summary>One table row per run under <paramref name="dir"/> (each run's metrics.json).</summary>
        private static string Summarize(string dir)
        {
            var sb = new StringBuilder("| Run | Model | Effort | Unit | Topics | Recall all | Recall AI-only | Unseeded AI | Citation ok | Drops | Errors | $ | $/topic | s/topic |\n|---|---|---|---|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (var f in Directory.GetFiles(dir, "metrics.json", SearchOption.AllDirectories).OrderBy(x => x))
            {
                var m = JObject.Parse(File.ReadAllText(f));
                sb.AppendFormat("| {0} | {1} | {2} | {3} | {4} | {5:P0} | {6:P0} | {7} | {8:P0} | {9} | {10} | {11:0.00} | {12:0.000} | {13:0.0} |\n",
                    Path.GetFileName(Path.GetDirectoryName(f)), m["model"], m["effort"], m["unit"], m["topics"], (double)m["recall"], (double)m["recall_ai_kinds"],
                    m["unseeded_ai"], (double)m["citation_accuracy"], m["contract_drops"], m["errors"], (double)m["usd"], (double)m["usd"] / Math.Max(1, (int)m["topics"]), (double)m["seconds_per_topic"]);
            }
            return sb.ToString();
        }
    }

    internal sealed class Options
    {
        public string Corpus = "corpus", Model, Effort = "medium", Unit = "section", Out, Guide, Gateway;
        public int Sample, Rewrites, Parallel = 3, Examples;
        public string ExamplesFrom;
        public bool NoAi, Check, UpdateBaseline, GatewayFromShell;

        public string Connection
        {
            get
            {
                if (Gateway == null) return "Connection: Anthropic with ANTHROPIC_API_KEY, model " + Model;
                return "Connection: gateway " + Gateway + (GatewayFromShell ? " (from HOUSESTYLE_TEST_BIFROST_URL, any ANTHROPIC_API_KEY in .env is not used)" : " (from --gateway)") + ", model " + Model;
            }
        }
        public string Baseline, GateSplit = "all";
        public readonly List<string> Labels = new List<string>();

        public static Options Parse(string[] a)
        {
            var o = new Options();
            for (var i = 0; i < a.Length; i++)
            {
                Func<string> next = () => a[++i];
                switch (a[i])
                {
                    case "--corpus": o.Corpus = next(); break;
                    case "--model": o.Model = next(); break;
                    case "--effort": o.Effort = next(); break;
                    case "--unit": o.Unit = next(); break;
                    case "--sample": o.Sample = int.Parse(next()); break;
                    case "--rewrites": o.Rewrites = int.Parse(next()); break;
                    case "--parallel": o.Parallel = int.Parse(next()); break;
                    case "--no-ai": o.NoAi = true; break;
                    case "--examples": o.Examples = int.Parse(next()); break;
                    case "--examples-from": o.ExamplesFrom = next(); break;
                    case "--out": o.Out = next(); break;
                    case "--guide": o.Guide = next(); break;
                    case "--gateway": o.Gateway = next(); break;
                    case "--labels": o.Labels.Add(next()); break;
                    case "--check": o.Check = true; break;
                    case "--update-baseline": o.UpdateBaseline = true; break;
                    case "--baseline": o.Baseline = next(); break;
                    case "--gate-split": o.GateSplit = next(); break;
                    default: throw new ArgumentException("Unknown option " + a[i]);
                }
            }
            // With a gateway and no model named, a run is on Luna. The run says which connection it took (Connection).
            if (o.Gateway == null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
            {
                o.Gateway = Environment.GetEnvironmentVariable("HOUSESTYLE_TEST_BIFROST_URL");
                o.GatewayFromShell = o.Gateway != null;
            }
            if (o.Model == null) o.Model = o.Gateway != null ? "openai/gpt-6-luna" : "claude-sonnet-5-5";
            if ((o.Check || o.UpdateBaseline) && (!o.NoAi || o.Sample > 0 || o.Examples > 0 || o.Rewrites > 0))
                throw new ArgumentException("--check / --update-baseline need a full lint-only run (--no-ai, no --sample, --examples or --rewrites): the baseline is deterministic and offline.");
            if (o.Out == null) o.Out = Path.Combine("bench-out", (o.NoAi ? "lint" : o.Model.Replace("claude-", "").Replace('/', '-') + "-" + o.Effort) + "-" + o.Unit + (o.Sample > 0 ? "-s" + o.Sample : ""));
            return o;
        }
    }

    /// <summary>A topic file on disk as the runner sees a document (no selection: the whole topic).</summary>
    internal sealed class FileDoc : IDocumentAdapter
    {
        private readonly Dictionary<string, string> _vars;
        public TextView TextView { get { return TextView.None; } }
        /// <param name="document">The topic already in memory; null reads the file.</param>
        public FileDoc(string path, Dictionary<string, string> vars, XmlDocument document = null)
        {
            SourcePath = path; _vars = vars;
            Document = document ?? new XmlDocument { PreserveWhitespace = true };
            if (document == null) Document.Load(path);
            SelectionNodes = new List<XmlNode>();
            SelectionText = "";
        }
        public string SourcePath { get; private set; }
        public bool IsEditableTopic { get { return BlockSelector.FindBody(Document) != null; } }
        public XmlDocument Document { get; private set; }
        public string SelectionText { get; set; }
        public IList<XmlNode> SelectionNodes { get; set; }
        public void ReplaceBlocks(string op, IList<XmlNode> oldNodes, IList<XmlNode> newNodes)
        {
            var parent = oldNodes[0].ParentNode;
            foreach (var n in newNodes) parent.InsertBefore(n, oldNodes[0]);
            foreach (var o in oldNodes) parent.RemoveChild(o);
        }
        public void InsertBlocks(string op, XmlNode parent, int index, IList<XmlNode> newNodes)
        {
            for (var i = 0; i < newNodes.Count; i++) parent.InsertBefore(newNodes[i], parent.ChildNodes[index + i]);
        }
        public bool SelectText(XmlText run, int start, int length) { return true; }
        public bool SelectNode(XmlNode node) { return true; }
        public bool InsertVariable(string name) { return false; }
        public void ChangeDescription(string op, System.Action<FlareAI.Core.Editing.IHeadNodes> change) { }
        public void Edit(string op, Action body) { body(); }
        public bool ReplaceSpan(XmlText run, int start, int length, string replacement)
        {
            run.Value = run.Value.Substring(0, start) + replacement + run.Value.Substring(start + length);
            return true;
        }
        public string VariableValue(string name) { string v; return _vars.TryGetValue(name, out v) ? v : null; }
    }

    internal sealed class Defect
    {
        public string Id, File, Author, Kind, Source, Rule, Excerpt, Sentence;
        public bool ByLint, ByAi, ByStructure;
        public bool Caught { get { return ByLint || ByAi || ByStructure; } }
    }

    internal sealed class Found
    {
        public string Project, File, Author, Origin, Rule, RuleId, Excerpt, Replacement, Kind, Severity, Why;
        public Position At;   // null = unpositioned
        public Defect Match;
        public string Decision;
    }

    /// <summary>One Flare project of the corpus: its variables and the files Lint Project would check.</summary>
    internal sealed class CorpusProject
    {
        public readonly string Name, Dir;
        public readonly Dictionary<string, string> Variables;
        public readonly List<string> Files;

        public CorpusProject(string flprj)
        {
            Dir = Path.GetDirectoryName(flprj);
            Name = Path.GetFileName(Dir);
            Variables = FlareVariables.Load(Dir);
            Files = ActionRunner.ProjectFiles(flprj).Select(Rel).Distinct().OrderBy(f => f, StringComparer.Ordinal).ToList();
        }

        public string Value(string name) { string v; return Variables.TryGetValue(name ?? "", out v) ? v : null; }
        public string Rel(string path) { return path.Substring(Dir.Length + 1).Replace('\\', '/'); }
        public string PathOf(string rel) { return Path.Combine(Dir, rel.Replace('/', '\\')); }
        public static bool IsSnippet(string rel) { return rel.EndsWith(".flsnp", StringComparison.OrdinalIgnoreCase); }
    }

    /// <summary>The labels' block text across projects: a label or finding file is "project/path" once they are scored together.</summary>
    internal sealed class ProjectsTextSource : IBlockTextSource
    {
        private readonly Dictionary<string, IBlockTextSource> _byName;
        public ProjectsTextSource(IEnumerable<CorpusProject> projects)
        {
            _byName = projects.ToDictionary(p => p.Name, p => (IBlockTextSource)new CorpusBlockTextSource(p.Dir, p.Value));
        }
        public string GetText(string file, string xpath)
        {
            var slash = file.IndexOf('/');
            return _byName[file.Substring(0, slash)].GetText(file.Substring(slash + 1), xpath);
        }
    }

    /// <summary>How a simulated author decides: accept real problems, reject noise, and their own pet disputes.</summary>
    internal sealed class Persona
    {
        public double AcceptTrue, AcceptUnseeded, RejectGeneral;
        public string[] Disputes = new string[0];

        public static readonly Dictionary<string, Persona> All = new Dictionary<string, Persona>
        {
            { "priya",  new Persona { AcceptTrue = 0.95, AcceptUnseeded = 0.15 } },
            { "marcus", new Persona { AcceptTrue = 0.85, AcceptUnseeded = 0.40, Disputes = new[] { "claims", "coming soon", "free of charge", "guaranteed", "best-in-class" } } },
            { "dana",   new Persona { AcceptTrue = 0.75, AcceptUnseeded = 0.30, Disputes = new[] { "bank" } } },
            { "tom",    new Persona { AcceptTrue = 0.98, AcceptUnseeded = 0.70 } },
            { "lee",    new Persona { AcceptTrue = 0.90, AcceptUnseeded = 0.20, RejectGeneral = 0.8 } },
        };
    }

    internal sealed class Bench
    {
        private readonly Options _o;
        private readonly string _root;
        private readonly List<CorpusProject> _projects;
        /// <summary>The shallowest project: the one ground-truth.json, the simulated authors and the rewrites are about.</summary>
        private readonly CorpusProject _main;
        private readonly List<Defect> _defects = new List<Defect>();
        private readonly Dictionary<string, string> _authorOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Found> _found = new List<Found>();
        private readonly List<string> _errors = new List<string>();
        private readonly List<double> _topicSeconds = new List<double>();
        private int _drops, _breaches, _truncations;

        public Bench(Options o)
        {
            _o = o;
            _root = Path.GetFullPath(o.Corpus);
            // Every Flare project under --corpus. Shallowest first (corpus/DigitalBanking before corpus/v2/*), then by path.
            // Without a ground-truth.json every finding is listed as "not seeded" (lint any project).
            _projects = Directory.GetFiles(_root, "*.flprj", SearchOption.AllDirectories)
                .OrderBy(f => f.Count(c => c == Path.DirectorySeparatorChar)).ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Select(f => new CorpusProject(f)).ToList();
            var twice = _projects.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (twice != null) throw new InvalidOperationException("Two projects named " + twice.Key + " under " + _root);
            _main = _projects[0];
            var truthFile = Path.Combine(_root, "ground-truth.json");
            var truth = File.Exists(truthFile) ? JObject.Parse(File.ReadAllText(truthFile))
                : new JObject { ["files"] = new JObject(_main.Files.Where(f => !CorpusProject.IsSnippet(f)).Select(f => new JProperty(f, "writer"))), ["defects"] = new JArray() };
            foreach (var p in ((JObject)truth["files"]).Properties()) _authorOf[p.Name] = (string)p.Value;
            foreach (var d in truth["defects"])
                _defects.Add(new Defect { Id = (string)d["id"], File = (string)d["file"], Author = (string)d["author"], Kind = (string)d["kind"], Source = (string)d["source"], Rule = (string)d["rule"], Excerpt = (string)d["excerpt"], Sentence = (string)d["sentence"] });
        }

        public int Run()
        {
            Directory.CreateDirectory(_o.Out);
            var log = new StreamWriter(Path.Combine(_o.Out, "diag.log"), false, new UTF8Encoding(false)) { AutoFlush = true };
            Diagnostics.Sink = line =>
            {
                lock (log) log.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line);
                if (line.Contains("dropped")) Interlocked.Add(ref _drops, Count(line, "dropped "));
                if (line.Contains("contract breaches")) Interlocked.Increment(ref _breaches);
                if (line.Contains("cut off at")) Interlocked.Increment(ref _truncations);
            };
            Usage.Reset();

            var repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\.."));
            var guide = _o.Guide != null ? Path.GetFullPath(_o.Guide) : Path.Combine(repo, "styleguide");
            var style = new StyleEngine(new[] { guide }, guide);
            ILlmClient llm = null;
            if (!_o.NoAi)
            {
                var key = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") ?? DotEnv(repo, "ANTHROPIC_API_KEY");
                llm = _o.Gateway != null
                    ? (ILlmClient)new BifrostClient(_o.Gateway, Environment.GetEnvironmentVariable("BIFROST_VK") ?? Environment.GetEnvironmentVariable("HOUSESTYLE_TEST_BIFROST_KEY"), _o.Model, 300)
                    : new AnthropicClient(null, key, _o.Model, 300);
                Console.WriteLine(_o.Connection);
            }
            // On a gateway every tier is the model under test; with an Anthropic key the other tiers keep their own.
            var others = _o.Gateway != null ? _o.Model : null;
            var routing = new Routing(others, _o.Model, others) { ReviewUnit = _o.Unit };
            routing.For("review").Effort = _o.Effort;

            if (_o.Examples > 0) return GuideExamples(llm, style, routing);
            var items = _projects.SelectMany(p => (p == _main ? p.Files.Union(_authorOf.Keys, StringComparer.OrdinalIgnoreCase) : p.Files)
                .OrderBy(f => f, StringComparer.Ordinal).Select(f => new KeyValuePair<CorpusProject, string>(p, f))).ToList();
            var topics = items.Where(i => !CorpusProject.IsSnippet(i.Value)).ToList();
            if (_o.Sample > 0)
            {
                // Same sample for every config: every k-th topic of each author of each project.
                var groups = topics.GroupBy(i => i.Key.Name + "|" + AuthorOf(i.Key, i.Value)).ToList();
                topics = groups.SelectMany(g => { var l = g.ToList(); var step = Math.Max(1, l.Count * groups.Count / _o.Sample); return l.Where((x, i) => i % step == 0); }).ToList();
                items = topics.Concat(items.Where(i => CorpusProject.IsSnippet(i.Value))).ToList();
            }
            var inScope = new HashSet<string>(items.Select(i => i.Key.Name + "/" + i.Value), StringComparer.OrdinalIgnoreCase);
            Console.WriteLine("Bench: " + _projects.Count + " project(s), " + topics.Count + " topics, " + (items.Count - topics.Count) + " snippets, " + (_o.NoAi ? "lint only" : _o.Model + "/" + _o.Effort + "/" + _o.Unit) + " -> " + _o.Out);

            var done = 0;
            var all = Stopwatch.StartNew();
            Parallel.ForEach(items, new ParallelOptions { MaxDegreeOfParallelism = _o.Parallel }, item =>
            {
                var sw = Stopwatch.StartNew();
                var project = item.Key;
                var rel = item.Value;
                var path = project.PathOf(rel);
                try
                {
                    var doc = new FileDoc(path, project.Variables);
                    var runner = new ActionRunner(llm, PromptBuilder.For(style, path), 16000, style, path, routing) { Parallelism = 6, VariableValue = doc.VariableValue };
                    var body = BlockSelector.FindBody(doc.Document);
                    var blocks = body == null ? new List<XmlNode>() : body.ChildNodes.Cast<XmlNode>().Where(c => c.NodeType == XmlNodeType.Element).ToList();
                    if (blocks.Count > 0)
                    {
                        var positions = new Positions(doc.VariableValue);
                        var lint = runner.Lint(blocks);
                        var structure = runner.StructureFindings(blocks);   // the rule tables apply, as in the plugin
                        foreach (var f in structure) f.RuleId = null;       // the labels name these checks structure:AltText, not structure:alt-text
                        var ai = llm == null || CorpusProject.IsSnippet(rel) ? new List<StyleFinding>() : runner.Review(blocks, lint);
                        var lintAt = positions.Lint(blocks, style, path, lint);
                        var structureAt = positions.Structure(blocks, structure);
                        lock (_found)
                        {
                            for (var i = 0; i < lint.Count; i++) Add(project, rel, "lint", lint[i], lintAt[i]);
                            for (var i = 0; i < structure.Count; i++) Add(project, rel, "structure", structure[i], structureAt[i]);
                            foreach (var f in ai) Add(project, rel, "ai", f, positions.Anchored(doc.Document, f));
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (_errors) _errors.Add(project.Name + "/" + rel + ": " + ex.GetType().Name + ": " + ex.Message);
                    Diagnostics.Log("bench " + rel + " :: " + ex);
                }
                lock (_topicSeconds) _topicSeconds.Add(sw.Elapsed.TotalSeconds);
                var n = Interlocked.Increment(ref done);
                if (n % 100 == 0 || n == items.Count) Console.WriteLine("  " + n + "/" + items.Count + "  " + all.Elapsed.ToString(@"mm\:ss") + "  $" + Usage.Snapshot().Sum(u => u.Usd).ToString("0.00"));
            });

            // Files run in parallel: put the findings back in file order (the sort is stable within a file), so two runs write the same bytes.
            var order = items.Select((i, n) => new { Key = i.Key.Name + "/" + i.Value, n }).ToDictionary(x => x.Key, x => x.n, StringComparer.OrdinalIgnoreCase);
            var sortedFound = _found.OrderBy(f => order[f.Project + "/" + f.File]).ToList();
            _found.Clear();
            _found.AddRange(sortedFound);

            var scope = _defects.Where(d => inScope.Contains(_main.Name + "/" + d.File)).ToList();
            var mainTopics = topics.Count(i => i.Key == _main);
            Score(scope);
            var tune = Decide();
            var rewrites = _o.Rewrites > 0 && llm != null ? Rewrites(scope, _main.Variables, llm, style, routing) : new List<JObject>();
            Write(scope, mainTopics, all.Elapsed.TotalSeconds, tune, rewrites);
            Diagnostics.Sink = null;
            log.Dispose();
            Console.WriteLine(File.ReadAllText(Path.Combine(_o.Out, "report.md")).Split(new[] { "\n## " }, StringSplitOptions.None)[0]);
            if (_errors.Count > 0) Console.Error.WriteLine(_errors.Count + " file(s) failed; see report.md. First: " + _errors[0]);
            return ScoreLabels(repo, _o.Sample > 0 ? inScope : null, topics.Count);
        }

        private string AuthorOf(CorpusProject p, string rel)
        {
            string a;
            return p == _main && _authorOf.TryGetValue(rel, out a) ? a : "shared";
        }

        /// <summary>The findings the v1 ground-truth report is about.</summary>
        private IEnumerable<Found> MainFound { get { return _found.Where(f => f.Project == _main.Name); } }

        // ---- label scoring, baseline and gate ----------------------------------------------------------------------

        private int ScoreLabels(string repo, ISet<string> onlyFiles, int topics)
        {
            var paths = _o.Labels.Count > 0 ? _o.Labels.Select(Path.GetFullPath).ToList()
                : _projects.Select(p => Path.Combine(p.Dir, "labels.jsonl")).Concat(new[] { Path.Combine(_root, "labels.jsonl") }).Where(File.Exists).Distinct().ToList();
            if (paths.Count == 0)
            {
                if (_o.Check || _o.UpdateBaseline) { Console.Error.WriteLine("No labels.jsonl under " + _root + "; pass --labels."); return 2; }
                return 0;
            }
            var labels = LabelScoring.LoadLabels(paths, null);
            foreach (var l in labels)   // the same path names a different topic in each project
            {
                if (!_projects.Any(p => p.Name == l.Project)) throw new InvalidDataException("Label " + l.Id + " belongs to no project under " + _root);
                l.File = l.Project + "/" + l.File;
            }
            if (onlyFiles != null) labels = labels.Where(l => onlyFiles.Contains(l.File)).ToList();
            var findings = new List<ScoreFinding>();
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal);   // finding id to the suggested replacement, for the judge
            var n = 0;
            foreach (var f in _found)   // same property names as the v1 findings.jsonl; FindingIO maps Structure.X / Project.X to rule ids
            {
                findings.Add(FindingIO.FromJson(new JObject
                {
                    ["file"] = f.Project + "/" + f.File, ["project"] = f.Project, ["origin"] = f.Origin, ["rule"] = f.Rule, ["ruleId"] = f.RuleId, ["excerpt"] = f.Excerpt, ["kind"] = f.Kind,
                    ["block"] = f.At == null ? null : f.At.Block, ["start"] = f.At == null ? (int?)null : f.At.Start, ["end"] = f.At == null ? (int?)null : f.At.End, ["unpositioned"] = f.At == null
                }, ++n));
                replacements[findings[findings.Count - 1].Id] = f.Replacement;
            }
            var reports = LabelScoring.ScoreAll(labels, findings, new ProjectsTextSource(_projects));
            var doc = LabelScoring.BaselineJson(reports, Path.GetFileName(_root), topics);
            File.WriteAllText(Path.Combine(_o.Out, "score.json"), doc.ToString(), new UTF8Encoding(false));
            File.WriteAllLines(Path.Combine(_o.Out, "scored-findings.jsonl"), reports["all"].Findings.Select(r => JsonConvert.SerializeObject(new
            {
                id = r.Finding.Id, project = r.Finding.Project, file = r.Finding.File.Substring(r.Finding.Project.Length + 1), block = r.Finding.Block, start = r.Finding.Start, end = r.Finding.End,
                rule = r.Finding.RuleId, origin = r.Finding.Origin, excerpt = r.Finding.Excerpt, replacement = replacements[r.Finding.Id],
                outcome = r.Outcome.ToString(), label = r.Label == null ? null : r.Label.Id, reason = r.Reason
            })), new UTF8Encoding(false));
            File.AppendAllText(Path.Combine(_o.Out, "report.md"), LabelScoring.ReportSection(reports), new UTF8Encoding(false));
            var t = reports["all"].Overall;
            Console.WriteLine("Labels: " + labels.Count + " (" + paths.Count + " file(s)). Findings TP " + t.Tp + ", FP " + t.Fp + ", wrong rule " + t.WrongRule + ", unscored " + t.Unscored +
                "; violations " + t.Support + ", detected " + t.Detected + "; precision " + t.Precision.ToString("P1") + ", recall " + t.Recall.ToString("P1") + ", coverage " + reports["all"].Coverage.ToString("P1"));
            Console.WriteLine("Unpositioned findings: " + t.Unpositioned);
            foreach (var kv in reports["all"].By[ScoreReport.Project])
                Console.WriteLine("  " + kv.Key.PadRight(18) + " TP " + kv.Value.Tp + ", FP " + kv.Value.Fp + ", wrong rule " + kv.Value.WrongRule + ", unscored " + kv.Value.Unscored + ", detected " + kv.Value.Detected + "/" + kv.Value.Support);
            foreach (var kv in reports["all"].By[ScoreReport.Layer].Where(k => k.Key == "google" || k.Key == "company" || k.Key == "project" || k.Key == "structure"))
                Console.WriteLine("  " + kv.Key.PadRight(10) + " TP " + kv.Value.Tp + "/" + kv.Value.ScoredFindings + " scored (precision " + kv.Value.Precision.ToString("P1") + "), detected " + kv.Value.Detected + "/" + kv.Value.Support);

            var baseline = _o.Baseline ?? Path.Combine(repo, "tests", "baselines", "bench-lint.json");
            // A file that threw contributed no findings at all, so its false positives are missing from the score:
            // such a run is neither a baseline nor a pass.
            if (_errors.Count > 0 && (_o.Check || _o.UpdateBaseline))
            {
                Console.Error.WriteLine(_errors.Count + " file(s) failed, so the run is incomplete: no baseline written and no gate verdict.");
                foreach (var e in _errors.Take(10)) Console.Error.WriteLine("  " + e);
                return 1;
            }
            if (_o.UpdateBaseline)
            {
                var old = File.Exists(baseline) ? JObject.Parse(File.ReadAllText(baseline)) : null;
                Directory.CreateDirectory(Path.GetDirectoryName(baseline));
                File.WriteAllText(baseline, doc.ToString() + "\n", new UTF8Encoding(false));
                Console.WriteLine("Baseline written: " + baseline);
                if (old != null)
                {
                    var changed = LabelScoring.ChangedRules(old, doc);
                    Console.WriteLine(changed.Count == 0 ? "No rule rows changed." : "Rule rows changed (list each in the PR body):\n  " + string.Join("\n  ", changed));
                }
                return 0;
            }
            if (_o.Check)
            {
                if (!File.Exists(baseline)) { Console.Error.WriteLine("No baseline at " + baseline + "; create it with --update-baseline."); return 2; }
                var gate = LabelScoring.Compare(JObject.Parse(File.ReadAllText(baseline)), doc, _o.GateSplit);
                var text = LabelScoring.GateText(gate, baseline.Replace(repo + Path.DirectorySeparatorChar, ""), _o.GateSplit);
                File.WriteAllText(Path.Combine(_o.Out, "delta.md"), "```\n" + text + "```\n", new UTF8Encoding(false));
                Console.WriteLine(text);
                return gate.Passed ? 0 : 1;
            }
            return 0;
        }

        // ---- Google's own examples ----------------------------------------------------------------------------

        /// <summary>
        /// Does the reviewer apply the whole Google guide? Takes N prose rules with a Bad example from the compiled Google
        /// layer (spread across pages), reviews each Bad and Good sentence with the guide under test (--guide), and counts:
        /// Bad flagged (by lint or AI), Bad flagged citing that exact rule, Good left clean.
        /// </summary>
        private int GuideExamples(ILlmClient llm, StyleEngine style, Routing routing)
        {
            var source = new StyleEngine(new[] { Path.GetFullPath(_o.ExamplesFrom ?? Path.Combine(_root, @"..\styleguide")) }, Path.GetFullPath(_o.ExamplesFrom ?? Path.Combine(_root, @"..\styleguide")));
            var all = source.Rules(null).Where(r => r.Layer == "google" && !r.IsLint && r.Bad.Length > 0 && r.Products.Count == 0).ToList();
            var byPage = all.GroupBy(r => r.Id.Split('/')[0]).ToList();
            var picks = new List<GuideRule>();
            for (var round = 0; picks.Count < _o.Examples && round < 50; round++)   // round-robin over pages: every page gets a say
                foreach (var g in byPage) { var l = g.ToList(); if (round < l.Count && picks.Count < _o.Examples) picks.Add(l[(round * 7) % l.Count]); }
            Console.WriteLine("Examples: " + picks.Count + " Google rules from " + picks.Select(p => p.Id.Split('/')[0]).Distinct().Count() + " pages, guide " + (_o.Guide ?? "styleguide"));
            var rows = new List<JObject>();
            Parallel.ForEach(picks, new ParallelOptions { MaxDegreeOfParallelism = _o.Parallel * 2 }, rule =>
            {
                var r = new JObject { ["rule"] = rule.Id, ["text"] = rule.Text, ["bad"] = rule.Bad, ["good"] = rule.Good };
                try
                {
                    var bad = Review(rule, rule.Bad, llm, style, routing);
                    r["bad_flagged"] = bad.Count > 0;
                    r["bad_cited"] = bad.Any(f => string.Equals(f.RuleId, rule.Id, StringComparison.OrdinalIgnoreCase));
                    r["bad_findings"] = new JArray(bad.Select(f => (f.RuleId ?? f.Rule) + ": " + f.Excerpt).ToArray());
                    if (rule.Good.Length > 0)
                    {
                        var good = Review(rule, rule.Good, llm, style, routing);
                        r["good_clean"] = good.Count == 0;
                        r["good_findings"] = new JArray(good.Select(f => (f.RuleId ?? f.Rule) + ": " + f.Excerpt).ToArray());
                    }
                }
                catch (Exception ex) { r["error"] = ex.Message; }
                lock (rows) rows.Add(r);
            });
            Directory.CreateDirectory(_o.Out);
            int n = rows.Count, flagged = rows.Count(x => (bool?)x["bad_flagged"] == true), cited = rows.Count(x => (bool?)x["bad_cited"] == true);
            var withGood = rows.Where(x => x["good_clean"] != null).ToList();
            var clean = withGood.Count(x => (bool)x["good_clean"]);
            var usd = Usage.Snapshot().Sum(u => u.Usd);
            var summary = string.Format("{0} Google rules: Bad example flagged {1:P0}, flagged citing that rule {2:P0}; Good example left clean {3:P0} (of {4}). Errors {5}. ${6:0.00}.",
                n, (double)flagged / n, (double)cited / n, withGood.Count == 0 ? 0 : (double)clean / withGood.Count, withGood.Count, rows.Count(x => x["error"] != null), usd);
            File.WriteAllText(Path.Combine(_o.Out, "examples.json"), new JArray(rows.OrderBy(x => (string)x["rule"])).ToString());
            File.WriteAllText(Path.Combine(_o.Out, "metrics.json"), new JObject { ["examples"] = n, ["bad_flagged"] = Ratio(flagged, n), ["bad_cited"] = Ratio(cited, n), ["good_clean"] = Ratio(clean, withGood.Count), ["usd"] = Math.Round(usd, 4) }.ToString());
            Console.WriteLine(summary);
            return 0;
        }

        /// <summary>Lint + AI review of one sentence, as if it sat in a section with the content the rule is about.</summary>
        private List<StyleFinding> Review(GuideRule rule, string text, ILlmClient llm, StyleEngine style, Routing routing)
        {
            var doc = new XmlDocument();
            doc.LoadXml("<html><body><p>" + System.Security.SecurityElement.Escape(text) + "</p></body></html>");
            var blocks = new List<XmlNode> { doc.DocumentElement["body"].FirstChild };
            var runner = new ActionRunner(llm, PromptBuilder.For(style, null), 16000, style, null, routing) { Parallelism = 1 };
            var lint = runner.Lint(blocks);
            var units = runner.PrepareReview(blocks, lint, 1);
            var found = new List<StyleFinding>(lint);
            if (units.Count > 0)
            {
                units[0].Scope.Content.UnionWith(rule.Applies);
                found.AddRange(runner.AnchorReview(runner.CallReview(units[0]), units[0], lint));
            }
            return found;
        }

        private void Add(CorpusProject project, string rel, string origin, StyleFinding f, Position at)
        {
            _found.Add(new Found
            {
                Project = project.Name, At = at, File = rel, Author = AuthorOf(project, rel), Origin = origin, Rule = f.Rule, RuleId = f.RuleId,
                Excerpt = f.Excerpt, Replacement = f.Replacement, Kind = f.Kind, Severity = f.Severity, Why = f.Suggestion
            });
        }

        // ---- scoring ------------------------------------------------------------------------------------------

        private static string Norm(string s) { return System.Text.RegularExpressions.Regex.Replace((s ?? "").ToLowerInvariant(), @"\s+", " ").Trim(); }

        private static bool Matches(Found f, Defect d)
        {
            if (!string.Equals(f.File, d.File, StringComparison.OrdinalIgnoreCase)) return false;
            if (d.Source == "structure" && f.Origin == "structure") return f.Rule == d.Rule && (d.Excerpt == null || Norm(f.Excerpt).Contains(Norm(d.Excerpt)) || Norm(d.Excerpt).Contains(Norm(f.Excerpt)));
            if (d.Sentence == null) return false;
            string fe = Norm(f.Excerpt), de = Norm(d.Excerpt), se = Norm(d.Sentence);
            if (fe.Length == 0) return false;
            return fe.Contains(de) || (de.Contains(fe) && (fe.Length >= 2 || !char.IsLetterOrDigit(fe[0]))) || (fe.Length >= 6 && se.Contains(fe));
        }

        private void Score(List<Defect> scope)
        {
            foreach (var f in MainFound)
            {
                // Several defects can share a paragraph: credit the one whose own excerpt the finding covers.
                var d = scope.Where(x => Matches(f, x)).OrderByDescending(x => Norm(f.Excerpt).Contains(Norm(x.Excerpt)) ? (x.Excerpt ?? "").Length : -1).FirstOrDefault();
                if (d == null) continue;
                f.Match = d;
                if (f.Origin == "lint") d.ByLint = true; else if (f.Origin == "ai") d.ByAi = true; else d.ByStructure = true;
            }
        }

        // ---- simulated authors ----------------------------------------------------------------------------------

        private List<TuneItem> Decide()
        {
            var rnd = new Random(7);
            var dir = Path.Combine(_o.Out, "feedback");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            var start = new DateTime(2026, 10, 1, 9, 0, 0, DateTimeKind.Utc);
            var i = 0;
            foreach (var f in MainFound.Where(x => x.Origin != "structure" && Persona.All.ContainsKey(x.Author)).OrderBy(x => x.File).ThenBy(x => x.Excerpt))
            {
                var p = Persona.All[f.Author];
                var about = Norm(f.Rule + " " + f.RuleId + " " + f.Excerpt);
                bool accept;
                if (p.Disputes.Any(about.Contains)) accept = false;
                else if (f.Origin == "ai" && f.RuleId == null && rnd.NextDouble() < p.RejectGeneral) accept = false;
                else accept = rnd.NextDouble() < (f.Match != null ? p.AcceptTrue : p.AcceptUnseeded);
                f.Decision = accept ? "accepted" : "rejected";
                var line = JsonConvert.SerializeObject(new
                {
                    at = start.AddMinutes(i++).ToString("o"), writer = f.Author, decision = f.Decision, reason = (string)null, kind = f.Kind, source = f.Origin,
                    layer = f.Origin == "ai" ? "ai" : (f.RuleId ?? "").Split(':')[0], rule = f.Rule, rule_id = f.RuleId, excerpt = f.Excerpt, replacement = f.Replacement, file = f.File
                }, Newtonsoft.Json.Formatting.None);
                File.AppendAllText(Path.Combine(dir, f.Author + ".jsonl"), line + "\n", new UTF8Encoding(false));
            }
            return FeedbackStats.Analyze(FeedbackStats.Load(FeedbackStats.FilesIn(dir)));
        }

        // ---- rewrites -------------------------------------------------------------------------------------------

        private List<JObject> Rewrites(List<Defect> scope, Dictionary<string, string> vars, ILlmClient llm, StyleEngine style, Routing routing)
        {
            var results = new List<JObject>();
            var picks = scope.Where(d => d.Sentence != null && !d.File.Contains("/Snippets/")).GroupBy(d => d.Kind).Select(g => g.First()).Take(_o.Rewrites).ToList();
            Parallel.ForEach(picks, new ParallelOptions { MaxDegreeOfParallelism = _o.Parallel }, d =>
            {
                var r = new JObject { ["defect"] = d.Id, ["kind"] = d.Kind, ["excerpt"] = d.Excerpt };
                try
                {
                    var path = _main.PathOf(d.File);
                    var doc = new FileDoc(path, vars);
                    var runner = new ActionRunner(llm, PromptBuilder.For(style, path), 16000, style, path, routing) { Parallelism = 6, VariableValue = doc.VariableValue };
                    var block = TextRuns.Of(new List<XmlNode> { BlockSelector.FindBody(doc.Document) }).Select(TextRuns.BlockOf)
                        .First(b => b != null && Norm(b.InnerText).Contains(Norm(d.Sentence).Substring(0, Math.Min(20, d.Sentence.Length))));
                    var before = block.InnerText;
                    var p = runner.Rewrite(doc, new List<XmlNode> { block }, null, true);
                    r["valid"] = p.Validation.IsValid;
                    r["needs_restructure"] = p.NeedsRestructure;
                    r["word_edits"] = p.WordPlan == null ? -1 : p.WordPlan.Count;
                    r["remaining_lint"] = p.RemainingLint.Count;
                    r["applied"] = runner.Apply(doc, p, "bench");
                    var after = block.ParentNode != null ? block.InnerText : string.Concat(p.ProposedBlocks.Select(b => b.InnerText));
                    r["before"] = before;
                    r["after"] = after;
                    r["fixed"] = after != null && after.IndexOf(d.Excerpt, StringComparison.Ordinal) < 0;
                    r["well_formed"] = Reparses(doc.Document);
                }
                catch (Exception ex) { r["error"] = ex.GetType().Name + ": " + ex.Message; }
                lock (results) results.Add(r);
            });
            return results;
        }

        private static bool Reparses(XmlDocument doc)
        {
            try { new XmlDocument().LoadXml(doc.OuterXml); return true; } catch (XmlException) { return false; }
        }

        // ---- output -----------------------------------------------------------------------------------------------

        private void Write(List<Defect> scope, int topics, double seconds, List<TuneItem> tune, List<JObject> rewrites)
        {
            var usage = Usage.Snapshot();
            var usd = usage.Sum(u => u.Usd);
            var found = MainFound.ToList();
            var ai = found.Where(f => f.Origin == "ai").ToList();
            var aiMatched = ai.Where(f => f.Match != null).ToList();
            var cited = aiMatched.Where(f => f.Match.Rule.Contains(":") && f.Match.Rule != "general").ToList();
            var citedOk = cited.Count(f => f.RuleId != null && (f.RuleId.StartsWith(f.Match.Rule + "/", StringComparison.OrdinalIgnoreCase) || (f.Match.Rule == "google" && f.RuleId.StartsWith("google:"))));
            var aiKinds = scope.Where(d => d.Source == "ai").ToList();
            var sorted = _topicSeconds.OrderBy(x => x).ToList();

            var metrics = new JObject
            {
                ["model"] = _o.NoAi ? "none" : _o.Model, ["effort"] = _o.NoAi ? "-" : _o.Effort, ["unit"] = _o.Unit, ["topics"] = topics, ["defects"] = scope.Count,
                ["recall"] = Ratio(scope.Count(d => d.Caught), scope.Count),
                ["recall_lint_kinds"] = Ratio(scope.Count(d => d.Source == "lint" && d.Caught), scope.Count(d => d.Source == "lint")),
                ["recall_structure_kinds"] = Ratio(scope.Count(d => d.Source == "structure" && d.Caught), scope.Count(d => d.Source == "structure")),
                ["recall_ai_kinds"] = Ratio(aiKinds.Count(d => d.Caught), aiKinds.Count),
                ["ai_findings"] = ai.Count, ["unseeded_ai"] = ai.Count(f => f.Match == null), ["unseeded_lint"] = found.Count(f => f.Origin == "lint" && f.Match == null),
                ["citation_accuracy"] = Ratio(citedOk, cited.Count), ["contract_drops"] = _drops, ["contract_retries"] = _breaches, ["truncations"] = _truncations,
                ["errors"] = _errors.Count, ["usd"] = Math.Round(usd, 4), ["seconds"] = Math.Round(seconds, 1),
                ["seconds_per_topic"] = sorted.Count == 0 ? 0 : Math.Round(sorted.Average(), 2), ["p95_topic_seconds"] = sorted.Count == 0 ? 0 : Math.Round(sorted[(int)(sorted.Count * 0.95)], 2),
                ["rewrites"] = rewrites.Count, ["rewrites_fixed"] = rewrites.Count(r => (bool?)r["fixed"] == true), ["rewrites_errors"] = rewrites.Count(r => r["error"] != null)
            };
            File.WriteAllText(Path.Combine(_o.Out, "metrics.json"), metrics.ToString());
            File.WriteAllLines(Path.Combine(_o.Out, "findings.jsonl"), _found.Select(f => JsonConvert.SerializeObject(new { f.Project, f.File, Block = f.At == null ? null : f.At.Block, Start = f.At == null ? (int?)null : f.At.Start, End = f.At == null ? (int?)null : f.At.End, f.Author, f.Origin, f.Rule, f.RuleId, f.Excerpt, f.Replacement, f.Severity, f.Why, match = f.Match == null ? null : f.Match.Id, f.Decision })));

            var sb = new StringBuilder();
            sb.AppendLine("# Bench: " + (_o.NoAi ? "lint + structure only" : _o.Model + ", effort " + _o.Effort + ", per " + _o.Unit));
            sb.AppendLine();
            sb.AppendFormat("{0} topics, {1} seeded defects. Caught {2:P0} (lint-type {3:P0}, structure {4:P0}, judgment {5:P0}). {6} AI findings, {7} not seeded. Citation accuracy {8:P0}. " +
                            "{9} errors, {10} contract drops, {11} retries, {12} truncations. ${13:0.00}, {14:0.0} s/topic (p95 {15:0.0} s), {16:0} s total.\n",
                topics, scope.Count, (double)metrics["recall"], (double)metrics["recall_lint_kinds"], (double)metrics["recall_structure_kinds"], (double)metrics["recall_ai_kinds"],
                ai.Count, (int)metrics["unseeded_ai"], (double)metrics["citation_accuracy"], _errors.Count, _drops, _breaches, _truncations, usd, (double)metrics["seconds_per_topic"], (double)metrics["p95_topic_seconds"], seconds);

            sb.AppendLine("\n## Recall by defect kind\n\n| Kind | Expected from | Seeded | Lint | Structure | AI | Missed |\n|---|---|---|---|---|---|---|");
            foreach (var g in scope.GroupBy(d => d.Kind).OrderBy(g => g.First().Source).ThenBy(g => g.Key))
                sb.AppendFormat("| {0} | {1} | {2} | {3} | {4} | {5} | {6} |\n", g.Key, g.First().Source, g.Count(), g.Count(d => d.ByLint), g.Count(d => d.ByStructure), g.Count(d => d.ByAi), g.Count(d => !d.Caught));

            sb.AppendLine("\n## Missed (first 25)\n");
            foreach (var d in scope.Where(d => !d.Caught).Take(25)) sb.AppendLine("- " + d.Kind + " · " + d.File + " · \"" + (d.Excerpt ?? d.Rule) + "\"");

            sb.AppendLine("\n## Not seeded: AI (by rule)\n\nRead these: some are real problems in the template text, some are noise.\n");
            foreach (var g in ai.Where(f => f.Match == null).GroupBy(f => f.RuleId ?? "general: " + f.Rule).OrderByDescending(g => g.Count()).Take(15))
                sb.AppendLine("- " + g.Count() + " × " + g.Key + " — e.g. \"" + g.First().Excerpt + "\" (" + g.First().File + "): " + g.First().Why);
            sb.AppendLine("\n## Not seeded: lint (by rule)\n");
            foreach (var g in found.Where(f => f.Origin == "lint" && f.Match == null).GroupBy(f => f.RuleId ?? f.Rule).OrderByDescending(g => g.Count()).Take(15))
                sb.AppendLine("- " + g.Count() + " × " + g.Key + " — e.g. \"" + g.First().Excerpt + "\" (" + g.First().File + ")");

            sb.AppendLine("\n## Citations (AI findings on seeded defects with a known rule)\n");
            foreach (var f in cited.Where(f => !(f.RuleId != null && (f.RuleId.StartsWith(f.Match.Rule + "/", StringComparison.OrdinalIgnoreCase) || (f.Match.Rule == "google" && f.RuleId.StartsWith("google:"))))).Take(15))
                sb.AppendLine("- " + f.Match.Kind + ": expected " + f.Match.Rule + ", cited " + (f.RuleId ?? "nothing") + " — \"" + f.Excerpt + "\"");

            sb.AppendLine("\n## Simulated authors → Tune report\n\n| Author | Shown | Accepted | Rejected |\n|---|---|---|---|");
            foreach (var g in found.Where(f => f.Decision != null).GroupBy(f => f.Author).OrderBy(g => g.Key))
                sb.AppendFormat("| {0} | {1} | {2} | {3} |\n", g.Key, g.Count(), g.Count(f => f.Decision == "accepted"), g.Count(f => f.Decision == "rejected"));
            sb.AppendLine();
            foreach (var t in tune) sb.AppendLine("- **" + t.Kind + "** " + t.Title + " (" + t.Rule + "): " + t.Accepted + " accepted / " + t.Rejected + " rejected by " + string.Join(", ", t.Writers ?? new List<string>()));
            if (tune.Count == 0) sb.AppendLine("(nothing raised)");

            if (rewrites.Count > 0)
            {
                sb.AppendLine("\n## Rewrites (one block per defect kind)\n\n| Kind | Valid | Restructure? | Word edits | Fixed | Lint left | Result |\n|---|---|---|---|---|---|---|");
                foreach (var r in rewrites.OrderBy(r => (string)r["kind"]))
                    sb.AppendFormat("| {0} | {1} | {2} | {3} | {4} | {5} | {6} |\n", r["kind"], r["valid"], r["needs_restructure"], r["word_edits"], r["fixed"], r["remaining_lint"], ((string)r["error"] ?? (string)r["applied"] ?? "").Replace("|", "/"));
                sb.AppendLine();
                foreach (var r in rewrites.Where(r => r["after"] != null).OrderBy(r => (string)r["kind"]))
                    sb.AppendLine("- " + r["kind"] + ": \"" + r["before"] + "\" → \"" + r["after"] + "\"");
            }

            sb.AppendLine("\n## Cost\n\n| Task | Model | Calls | Input | Cached | Output | $ |\n|---|---|---|---|---|---|---|");
            foreach (var u in usage) sb.AppendFormat("| {0} | {1} | {2} | {3} | {4} | {5} | {6:0.000} |\n", u.Task, u.Model, u.Calls, u.Input, u.CacheRead, u.Output, u.Usd);

            if (_errors.Count > 0) { sb.AppendLine("\n## Errors\n"); foreach (var e in _errors.Take(30)) sb.AppendLine("- " + e); }
            File.WriteAllText(Path.Combine(_o.Out, "report.md"), sb.ToString(), new UTF8Encoding(false));
        }

        private static double Ratio(int a, int b) { return b == 0 ? 0 : Math.Round((double)a / b, 4); }

        private static int Count(string line, string after)
        {
            var i = line.IndexOf(after, StringComparison.Ordinal);
            int n;
            return i >= 0 && int.TryParse(new string(line.Substring(i + after.Length).TakeWhile(char.IsDigit).ToArray()), out n) ? n : 0;
        }

        private static string DotEnv(string repo, string name)
        {
            var path = Path.Combine(repo, ".env");
            if (!File.Exists(path)) return null;
            foreach (var line in File.ReadAllLines(path))
                if (line.StartsWith(name + "=")) return line.Substring(name.Length + 1).Trim().Trim('"');
            return null;
        }
    }
}

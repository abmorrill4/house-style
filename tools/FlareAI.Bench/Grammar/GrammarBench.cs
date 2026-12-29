using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FlareAI.Core.Llm;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// Fix Grammar over the passages of tests/grammar, scored by rule (docs/testing/GRAMMAR.md).
    ///
    ///   FlareAI.Bench grammar [--model openai/gpt-6-luna] [--split all|dev|test|screen|analysis|validation] [--runs 1] [--live]
    ///                         [--check | --update-baseline] [--parallel 24] [--repo .] [--out bench-out\grammar]
    ///                         (also --split natural|obvious|obvious-fresh, each with a recording of its own)
    ///   FlareAI.Bench grammar --checks [--check | --update-baseline] [--judge-file f]   the no-AI checks alone, on every set
    ///
    /// Without --live every answer comes from tests/grammar/replies and no call is made. With --live what isn't recorded
    /// is asked of the gateway and recorded, with the gateway key kept on this PC (--key-config, tests/e2e/README.md
    /// "The AI key").
    /// </summary>
    internal static class GrammarBench
    {
        internal sealed class Options
        {
            public string Repo = ".", Model = "openai/gpt-6-luna", Split = "all", Corpus, Out, KeyConfig = @"G:\HouseStyle\vm\config.json";
            public bool Live, Check, UpdateBaseline, Verify, Checks, Confidence;
            /// <summary>A recording shared by experiments, so a request two of them make is paid for once.</summary>
            public string Shared;
            /// <summary>Where the changes the key does not list are added for the readers; null writes none.</summary>
            public string JudgeFile;
            /// <summary>Calls in flight in each run; the runs of --runs go at once.</summary>
            public int Parallel = 24, Limit, Runs = 1;

            public string Name { get { return Model.Substring(Model.IndexOf('/') + 1); } }
            public string Data { get { return Path.Combine(Repo, "tests", "grammar"); } }
            /// <summary>Whether the split has a passages file of its own, and so a recording of its own.</summary>
            public bool OwnFile { get { return Split == "analysis" || Split == "validation" || Split.StartsWith("obvious") || Split.StartsWith("natural"); } }
            public string Source { get { return Split.Replace("-screen", "").Replace("-third", ""); } }
            public string Replies { get { return Shared ?? Path.Combine(Data, "replies", Name + (OwnFile ? "-" + Source : "") + ".jsonl"); } }
            public string Baseline { get { return Path.Combine(Repo, "tests", "baselines", "grammar-" + Name + ".json"); } }
        }

        /// <summary>The part's passages file.</summary>
        public static string File_(Options o) { return Path.Combine(o.Data, o.OwnFile ? "passages-" + o.Source + ".jsonl" : "passages.jsonl"); }

        /// <summary>What results and baselines name the pipeline measured: the plugin's own.</summary>
        public const string Product = "product";

        public static string Judgments(Options o) { return Path.Combine(o.Data, "judgments.jsonl"); }

        public static int Run(string[] args)
        {
            var o = new Options();
            for (var i = 0; i < args.Length; i++)
                switch (args[i])
                {
                    case "--repo": o.Repo = args[++i]; break;
                    case "--model": o.Model = args[++i]; break;
                    case "--split": o.Split = args[++i]; break;
                    case "--out": o.Out = args[++i]; break;
                    case "--key-config": o.KeyConfig = args[++i]; break;
                    case "--parallel": o.Parallel = int.Parse(args[++i]); break;
                    case "--limit": o.Limit = int.Parse(args[++i]); break;
                    case "--replies": o.Shared = args[++i]; break;
                    case "--runs": o.Runs = int.Parse(args[++i]); break;
                    case "--live": o.Live = true; break;
                    case "--verify": o.Verify = true; break;
                    case "--judge-file": o.JudgeFile = args[++i]; break;
                    case "--check": o.Check = true; break;
                    case "--checks": o.Checks = true; break;
                    case "--confidence": o.Confidence = true; break;
                    case "--update-baseline": o.UpdateBaseline = true; break;
                    default: throw new ArgumentException("Unknown option " + args[i]);
                }
            o.Repo = Path.GetFullPath(o.Repo);
            // By default .NET lets two calls at a time reach one host and grows the thread pool slowly.
            System.Net.ServicePointManager.DefaultConnectionLimit = 128;
            ThreadPool.SetMinThreads(96, 96);
            if (o.Out == null) o.Out = Path.Combine(o.Repo, "bench-out", "grammar", o.Name);
            // The pipeline logs as the plugin does. A measurement writes nothing to the writer's own folders.
            FlareAI.Core.Paths.Root = Path.Combine(o.Out, "data");
            if (o.Checks) return CheckSnapshot.Run(o);

            // The natural part holds real errors nobody planted, at the rate documentation has them. It and the analysis part may
            // be read failure by failure; the validation part is only ever scored. It has been used to
            // choose rules, so it is no exam.
            var passages = Passage.Load(File_(o));
            ChangeScore.Load(Judgments(o));
            // For trying variants at less cost: every natural block with an error, and the same 1,500 of those without.
            if (o.Split == "natural-screen")
            {
                var clean = new HashSet<string>(passages.Where(p => p.Clean).OrderBy(p => Stamp.Hash(p.Id), StringComparer.Ordinal).Take(1500).Select(p => p.Id));
                passages = passages.Where(p => !p.Clean || clean.Contains(p.Id)).ToList();
            }
            // A third of the natural topics, taken in order of their names: a first reading at a third of the cost.
            if (o.Split == "natural-third")
            {
                var third = new HashSet<string>(passages.Select(p => p.Topic).Distinct().OrderBy(t => t, StringComparer.Ordinal).Where((t, i) => i % 3 == 0));
                passages = passages.Where(p => third.Contains(p.Topic)).ToList();
            }
            if (o.Split != "all" && !o.OwnFile) passages = passages.Where(p => p.Part == (o.Split == "test" ? "test" : "dev")).ToList();
            // Three in four of the development passages, spread over every kind, for trying variants at less cost.
            if (o.Split == "screen") passages = passages.Where(p => p.Part == "dev" && int.Parse(p.Id.Substring(1)) % 4 != 3).ToList();
            if (o.Limit > 0) passages = passages.Take(o.Limit).ToList();
            // Every measurement gets a folder of its own, named for when, what code and which part.
            var commit = Stamp.Commit(o.Repo);
            var results = Path.Combine(o.Out, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + commit.Split('+')[0] + "-" + o.Split + "-" + Guid.NewGuid().ToString("N").Substring(0, 4));
            var labels = Stamp.Labels(File_(o), Judgments(o));
            // Each further run asks the model again, into its own recording, so that the spread between runs is seen.
            var spelling = new RecordedSpelling(Path.Combine(o.Data, "spelling.json"), o.Live);
            var measured = new Task<List<Outcome>>[Math.Max(1, o.Runs)];
            var tries = new Recording[measured.Length];
            for (var i = 0; i < measured.Length; i++)
            {
                // The natural part's further runs are committed beside its first, so that its table replays with every run.
                var replies = i == 0 ? o.Replies : o.Shared != null ? o.Shared + ".r" + (i + 1)
                    : o.Source == "natural" ? Path.ChangeExtension(o.Replies, ".r" + (i + 1) + ".jsonl") : Path.Combine(o.Out, "replies.r" + (i + 1) + ".jsonl");
                var run = i;
                measured[i] = Task.Factory.StartNew(() => Answer(o, passages, replies, spelling, r => tries[run] = r), TaskCreationOptions.LongRunning);
            }
            Task.WaitAll(measured);
            if (o.Live) spelling.Save();
            var runs = measured.Select(t => t.Result).ToList();
            var outcomes = runs[0];
            if (Unanswered(runs.SelectMany(r => r), tries)) return 1;
            // The pipeline goes on after a request it gets no answer to, so the recording counts them itself.
            if (tries.Sum(t => t.Missing) > 0)
            {
                Console.WriteLine("NO SUMMARY: " + tries.Sum(t => t.Missing) + " request(s) with no recorded reply. Run the grammar bench with --live.");
                return 1;
            }
            if (spelling.Missing > 0)
            {
                Console.WriteLine("NO SUMMARY: " + spelling.Missing + " spell checker answer(s) not recorded. Run the grammar bench with --live.");
                return 1;
            }
            var summary = Counted(Report.Summarize(outcomes, o.Model, Product), tries[0]);
            Report.Write(Path.Combine(results, Product, "r1"), outcomes, summary,
                         Stamp.Of(commit, Product, o.Model, labels, o.Split, 1, outcomes));
            Console.WriteLine("results " + results);
            if (o.JudgeFile != null) Console.WriteLine(Report.ToJudge(o.JudgeFile, runs.SelectMany(r => r)) + " changes added for the readers");
            Console.Write(Report.Text(summary));
            if (o.Verify) Console.Write(Report.Verdicts(outcomes));
            Console.Write(Report.Spread(runs, o.Model, Product));
            Console.WriteLine(Report.Line(runs, o.Model, Product));
            Console.Write(CheckTable.Text(o.Repo, passages, spelling, new Pipeline(o.Repo, o.Model, null)));
            for (var run = 2; run <= runs.Count; run++)
                Report.Write(Path.Combine(results, Product, "r" + run), runs[run - 1], Counted(Report.Summarize(runs[run - 1], o.Model, Product), tries[run - 1]),
                             Stamp.Of(commit, Product, o.Model, labels, o.Split, run, runs[run - 1]));
            Console.WriteLine("calls tried again " + tries.Sum(t => t.Retries) + ", never answered 0");
            if (o.UpdateBaseline)
            {
                if (o.Split != "all" || o.Limit > 0) { Console.Error.WriteLine("A baseline needs every passage."); return 1; }
                File.WriteAllText(o.Baseline, summary.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n");
            }
            // Everyday errors any grammar checker fixes. It is a gate and nothing is chosen on it beyond pass or fail.
            if (o.Split == "obvious") return Obvious.Gate(outcomes, true) || !o.Check ? 0 : 1;
            // The fresh sentences were written after the fixes and are only counted, so that nothing is tuned on them.
            if (o.Split == "obvious-fresh") Obvious.Gate(outcomes, false);
            if (o.Confidence)
            {
                if (o.Split != "natural" || o.Limit > 0) { Console.Error.WriteLine("The confidence table is made from the natural set."); return 1; }
                // The aimed sentences go through the same pipeline, into a recording of their own that isn't committed.
                var aimed = ConfidenceTable.Aimed(o.Repo);
                Recording more = null;
                var answers = Answer(o, aimed, Path.Combine(o.Repo, "bench-out", "grammar", "aimed.jsonl"), spelling, r => more = r);
                if (o.Live) spelling.Save();
                if (Unanswered(answers, new[] { more }) || more.Missing > 0 || spelling.Missing > 0) return 1;
                ConfidenceTable.Write(o.Repo, runs, answers);
            }
            ConfidenceTable.Levels(outcomes);
            if (o.Check && o.Split == "natural") return Floors(o, runs);
            // The baseline is of the planted passages. The other splits have none.
            if (!o.Check || o.OwnFile) return 0;
            var worse = Report.Worse(JObject.Parse(File.ReadAllText(o.Baseline)), summary);
            foreach (var line in worse) Console.WriteLine("WORSE " + line);
            return worse.Count == 0 ? 0 : 1;
        }

        // Real documentation, the mean of its runs against the least and most it may be (docs/testing/GRAMMAR.md).
        private static int Floors(Options o, List<List<Outcome>> runs)
        {
            var floors = JObject.Parse(File.ReadAllText(Path.Combine(o.Repo, "tests", "baselines", "grammar-natural-floor.json")));
            if (runs.Count != (int)floors["runs"]) { Console.WriteLine("The natural floors are set for --runs " + floors["runs"] + "."); return 1; }
            var summaries = runs.Select(r => Report.Summarize(r, o.Model, Product)).ToList();
            var broken = Report.OutOfBounds(floors, summaries);
            foreach (var line in broken) Console.WriteLine("WORSE " + line);
            return broken.Count == 0 ? 0 : 1;
        }

        // A passage with no answer scores as one the model left alone, so no number is written while there is one.
        private static bool Unanswered(IEnumerable<Outcome> outcomes, IEnumerable<Recording> recordings)
        {
            var failed = outcomes.Where(x => x.Error != null).ToList();
            if (failed.Count == 0) return false;
            Console.WriteLine("NO SUMMARY: " + failed.Count + " passage(s) failed (" + recordings.Sum(r => r.Unresolved) + " calls never answered, " +
                              recordings.Sum(r => r.Retries) + " tried again), the first: " + failed[0].Passage.Id + " " + failed[0].Error);
            return true;
        }

        private static JObject Counted(JObject summary, Recording recording)
        {
            summary["retries"] = recording.Retries;
            summary["unresolvedCalls"] = recording.Unresolved;
            return summary;
        }

        /// <summary>
        /// The passages answered from the recording (or live). Without --live an answer that isn't recorded fails here: the
        /// product goes on without it, so what it scores would not be today's code's.
        /// </summary>
        internal static List<Outcome> Measure(Options o, List<Passage> passages, string replies)
        {
            var spelling = new RecordedSpelling(Path.Combine(o.Data, "spelling.json"), o.Live);
            Recording recording = null;
            var outcomes = Answer(o, passages, replies, spelling, r => recording = r);
            if (!o.Live && (recording.Missing > 0 || spelling.Missing > 0))
                throw new InvalidOperationException(recording.Missing + " request(s) with no recorded reply and " + spelling.Missing +
                                                    " spelling question(s) with no recorded answer. Run the grammar bench with --live.");
            return outcomes;
        }

        /// <summary>The passages answered as <see cref="Measure"/> answers them, with the recording, which counts the calls.</summary>
        internal static Tuple<List<Outcome>, Recording> Answered(Options o, List<Passage> passages, string replies, RecordedSpelling spelling)
        {
            Recording recording = null;
            var outcomes = Answer(o, passages, replies, spelling, r => recording = r);
            return Tuple.Create(outcomes, recording);
        }

        private static List<Outcome> Answer(Options o, List<Passage> passages, string replies, RecordedSpelling spelling, Action<Recording> recorded)
        {
            string url = null, key = null;
            if (o.Live) Key(o.KeyConfig, out url, out key);
            var pipeline = new Pipeline(o.Repo, o.Model, url, o.Corpus);
            var recording = new Recording(replies);
            recorded(recording);
            var live = o.Live ? LlmClientFactory.Build(pipeline.Settings, key, pipeline.Settings.TimeoutSeconds) : null;
            var wire = new BifrostClient("http://127.0.0.1:9", "none", o.Model, 30);
            var outcomes = new Outcome[passages.Count];
            var done = 0;
            Action<int> one = i =>
            {
                // A computer busy with other work can push a match past the product's two seconds. The answers are recorded, so
                // the passage is run again and costs no call.
                for (var attempt = 0; ; attempt++)
                    try { outcomes[i] = pipeline.Run(passages[i], new RecordedClient(recording, live, wire), spelling, o.Verify); break; }
                    catch (System.Text.RegularExpressions.RegexMatchTimeoutException) when (attempt < 20) { Thread.Sleep(1000); }
                if (o.Live && Interlocked.Increment(ref done) % 50 == 0) Console.WriteLine(done + " of " + passages.Count);
            };
            if (passages.Count > 0) one(0);   // the first call writes the provider's cache for the rest
            Parallel.For(1, passages.Count, new ParallelOptions { MaxDegreeOfParallelism = o.Parallel }, one);
            if (o.Live)
            {
                if ((o.Split == "all" || o.OwnFile && o.Split == o.Source) && o.Limit == 0 && o.Shared == null) recording.Prune();
                Console.WriteLine(recording.Added + " live calls, " + outcomes.Sum(x => x.Calls.Count) + " answers used");
            }
            return outcomes.ToList();
        }

        /// <summary>The gateway's address and the key kept on this PC. Neither is ever printed.</summary>
        internal static void Key(string config, out string url, out string key)
        {
            var ai = JObject.Parse(File.ReadAllText(config))["ai"];
            url = (string)ai["url"];
            // Written with ConvertFrom-SecureString: the text protected for this Windows user, as hex.
            var hex = File.ReadAllText((string)ai["keyFile"]).Trim();
            var bytes = Enumerable.Range(0, hex.Length / 2).Select(i => byte.Parse(hex.Substring(2 * i, 2), NumberStyles.HexNumber)).ToArray();
            key = Encoding.Unicode.GetString(ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser));
        }
    }
}

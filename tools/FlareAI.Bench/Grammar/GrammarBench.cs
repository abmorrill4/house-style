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
    ///   FlareAI.Bench grammar [--model openai/gpt-6-luna] [--variant product] [--split all|dev|test|screen|analysis|validation] [--runs 1] [--live]
    ///                         [--check | --update-baseline] [--parallel 24] [--repo .] [--out bench-out\grammar]
    ///
    /// Without --live every answer comes from tests/grammar/replies and no call is made. With --live what isn't recorded
    /// is asked of the gateway and recorded, with the gateway key kept on this PC (--key-config, tests/e2e/README.md
    /// "The AI key").
    /// </summary>
    internal static class GrammarBench
    {
        internal sealed class Options
        {
            public string Repo = ".", Model = "openai/gpt-6-luna", Variant = "product", Split = "all", Out, KeyConfig = @"G:\HouseStyle\vm\config.json";
            public bool Live, Check, UpdateBaseline, Verify;
            /// <summary>A recording shared by experiments, so a request two of them make is paid for once.</summary>
            public string Shared;
            /// <summary>Where the changes the key does not list are added for the readers; null writes none.</summary>
            public string JudgeFile;
            /// <summary>Calls in flight in each run; the runs of --runs go at once.</summary>
            public int Parallel = 24, Limit, Runs = 1;

            public string Name { get { return Model.Substring(Model.IndexOf('/') + 1) + (Variant == "product" ? "" : "." + Variant.Replace('+', '-')); } }
            public string Data { get { return Path.Combine(Repo, "tests", "grammar"); } }
            public string Replies { get { return Shared ?? Path.Combine(Data, "replies", Name + ".jsonl"); } }
            public string Baseline { get { return Path.Combine(Repo, "tests", "baselines", "grammar-" + Name + ".json"); } }
        }

        /// <summary>The part's passages file.</summary>
        public static string File_(Options o) { return Path.Combine(o.Data, o.Split == "analysis" || o.Split == "validation" ? "passages-" + o.Split + ".jsonl" : "passages.jsonl"); }

        // The natural split rests on the list of natural errors and on both large parts.
        private static string Labels(Options o)
        {
            if (o.Split != "natural") return Stamp.Labels(File_(o), Judgments(o));
            return Stamp.Hash(string.Join("\n", new[] { "natural.json", "passages-analysis.jsonl", "passages-validation.jsonl" }
                .Select(f => Stamp.Labels(Path.Combine(o.Data, f), Judgments(o))).ToArray()));
        }

        public static string Judgments(Options o) { return Path.Combine(o.Data, "judgments.jsonl"); }

        public static int Run(string[] args)
        {
            var o = new Options();
            for (var i = 0; i < args.Length; i++)
                switch (args[i])
                {
                    case "--repo": o.Repo = args[++i]; break;
                    case "--model": o.Model = args[++i]; break;
                    case "--variant": o.Variant = args[++i]; break;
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
                    case "--update-baseline": o.UpdateBaseline = true; break;
                    default: throw new ArgumentException("Unknown option " + args[i]);
                }
            o.Repo = Path.GetFullPath(o.Repo);
            // By default .NET lets two calls at a time reach one host and grows the thread pool slowly.
            System.Net.ServicePointManager.DefaultConnectionLimit = 128;
            ThreadPool.SetMinThreads(96, 96);
            if (o.Out == null) o.Out = Path.Combine(o.Repo, "bench-out", "grammar", o.Name);

            // The analysis part may be read failure by failure; the validation part is only ever scored. It has been used to
            // choose rules, so it is no exam. The natural split takes passages of both.
            var large = o.Split == "analysis" || o.Split == "validation" || o.Split == "natural";
            var passages = o.Split == "natural" ? Natural(o.Data) : Passage.Load(File_(o));
            ChangeScore.Load(Judgments(o));
            if (o.Split != "all" && !large) passages = passages.Where(p => p.Part == (o.Split == "test" ? "test" : "dev")).ToList();
            // Three in four of the development passages, spread over every kind, for trying variants at less cost.
            if (o.Split == "screen") passages = passages.Where(p => p.Part == "dev" && int.Parse(p.Id.Substring(1)) % 4 != 3).ToList();
            if (o.Limit > 0) passages = passages.Take(o.Limit).ToList();
            // Every measurement gets a folder of its own, named for when, what code and which part.
            var commit = Stamp.Commit(o.Repo);
            var results = Path.Combine(o.Out, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + commit.Split('+')[0] + "-" + o.Split + "-" + Guid.NewGuid().ToString("N").Substring(0, 4));
            var labels = Labels(o);
            if (o.Variant.IndexOf(',') >= 0) return Compare(o, passages, commit, results, labels);
            // Each further run asks the model again, into its own recording, so that the spread between runs is seen.
            var spelling = new RecordedSpelling(Path.Combine(o.Data, "spelling.json"));
            var measured = new Task<List<Outcome>>[Math.Max(1, o.Runs)];
            var tries = new Recording[measured.Length];
            for (var i = 0; i < measured.Length; i++)
            {
                var replies = i == 0 ? o.Replies : o.Shared == null ? Path.Combine(o.Out, "replies.r" + (i + 1) + ".jsonl") : o.Shared + ".r" + (i + 1);
                var run = i;
                measured[i] = Task.Factory.StartNew(() => Measure(o, passages, replies, spelling, r => tries[run] = r), TaskCreationOptions.LongRunning);
            }
            Task.WaitAll(measured);
            if (o.Live) spelling.Save();
            var runs = measured.Select(t => t.Result).ToList();
            var outcomes = runs[0];
            if (Unanswered(runs.SelectMany(r => r), tries)) return 1;
            var summary = Counted(Report.Summarize(outcomes, o.Model, o.Variant), tries[0]);
            Report.Write(Path.Combine(results, o.Variant.Replace('+', '-'), "r1"), outcomes, summary,
                         Stamp.Of(commit, o.Variant, o.Model, labels, o.Split, 1, outcomes));
            Console.WriteLine("results " + results);
            if (o.JudgeFile != null) Console.WriteLine(Report.ToJudge(o.JudgeFile, runs.SelectMany(r => r)) + " changes added for the readers");
            Console.Write(Report.Text(summary));
            if (o.Verify) Console.Write(Report.Verdicts(outcomes));
            Console.Write(Report.Spread(runs, o.Model, o.Variant));
            Console.WriteLine(Report.Line(runs, o.Model, o.Variant));
            if (o.Variant.Split('+').Contains("det")) Console.Write(CheckTable.Text(o.Repo, passages, spelling, new Pipeline(o.Repo, o.Model, null)));
            for (var run = 2; run <= runs.Count; run++)
                Report.Write(Path.Combine(results, o.Variant.Replace('+', '-'), "r" + run), runs[run - 1], Counted(Report.Summarize(runs[run - 1], o.Model, o.Variant), tries[run - 1]),
                             Stamp.Of(commit, o.Variant, o.Model, labels, o.Split, run, runs[run - 1]));
            Console.WriteLine("calls tried again " + tries.Sum(t => t.Retries) + ", never answered 0");
            if (o.UpdateBaseline)
            {
                if (o.Split != "all" || o.Limit > 0) { Console.Error.WriteLine("A baseline needs every passage."); return 1; }
                File.WriteAllText(o.Baseline, summary.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n");
            }
            if (!o.Check) return 0;
            var worse = Report.Worse(JObject.Parse(File.ReadAllText(o.Baseline)), summary);
            foreach (var line in worse) Console.WriteLine("WORSE " + line);
            return worse.Count == 0 ? 0 : 1;
        }

        // Several variants in one process, so that each project is read once: one line for each. A run's recording is shared
        // by the variants, so two that ask the same get the same answer and only what differs between them shows.
        private static int Compare(Options o, List<Passage> passages, string commit, string results, string labels)
        {
            var names = o.Variant.Split(',');
            string url = null, key = null;
            if (o.Live) Key(o.KeyConfig, out url, out key);
            var pipeline = new Pipeline(o.Repo, o.Model, url);
            var live = o.Live ? LlmClientFactory.Build(pipeline.Settings, key, pipeline.Settings.TimeoutSeconds) : null;
            var wire = new BifrostClient("http://127.0.0.1:9", "none", o.Model, 30);
            var spelling = new RecordedSpelling(Path.Combine(o.Data, "spelling.json"));
            var recordings = Enumerable.Range(1, o.Runs).Select(run => new Recording(
                run == 1 ? o.Replies : o.Shared == null ? Path.Combine(o.Out, "replies.r" + run + ".jsonl") : o.Shared + ".r" + run)).ToArray();
            var variants = names.Select(Variants.Named).ToArray();
            var outcomes = names.Select(n => recordings.Select(r => new Outcome[passages.Count]).ToArray()).ToArray();
            var jobs = (from i in Enumerable.Range(0, passages.Count) from r in Enumerable.Range(0, o.Runs) from v in Enumerable.Range(0, names.Length) select new { i, r, v }).ToList();
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering),
                new ParallelOptions { MaxDegreeOfParallelism = o.Parallel },
                j => outcomes[j.v][j.r][j.i] = pipeline.Run(passages[j.i], new RecordedClient(recordings[j.r], live, wire), variants[j.v], spelling, o.Verify));
            if (o.Live) spelling.Save();
            Console.WriteLine(recordings.Sum(r => r.Added) + " live calls, tried again " + recordings.Sum(r => r.Retries) + ", never answered " + recordings.Sum(r => r.Unresolved));
            if (Unanswered(outcomes.SelectMany(v => v).SelectMany(r => r), recordings)) return 1;
            Console.WriteLine("results " + results);
            if (o.JudgeFile != null) Console.WriteLine(Report.ToJudge(o.JudgeFile, outcomes.SelectMany(v => v).SelectMany(r => r)) + " changes added for the readers");
            var scores = outcomes.Select(v => v.Select(r => r.Select(Score.Of).ToList()).ToList()).ToList();
            for (var v = 1; v < names.Length; v++)
                Console.Write(names[v] + " against " + names[0] + "\r\n" + Paired.Text(scores[0], scores[v]));
            for (var v = 0; v < names.Length; v++)
            {
                var runs = outcomes[v].Select(r => r.ToList()).ToList();
                Console.WriteLine(Report.Line(runs, o.Model, names[v]));
                for (var run = 0; run < runs.Count; run++)
                    Report.Write(Path.Combine(results, names[v].Replace('+', '-'), "r" + (run + 1)), runs[run], Counted(Report.Summarize(runs[run], o.Model, names[v]), recordings[run]),
                                 Stamp.Of(commit, names[v], o.Model, labels, o.Split, run + 1, runs[run]));
            }
            return 0;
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

        // Of the two large parts, the passages with an error nobody planted (tests/grammar/natural.json: which marks of each)
        // and those with no error, where every change shown is one the writer did not want. A planted mark in a passage
        // taken for its natural ones counts neither way, so the scores and grammar-compare speak of natural errors alone.
        private static List<Passage> Natural(string data)
        {
            var ids = JObject.Parse(File.ReadAllText(Path.Combine(data, "natural.json")));
            var passages = new[] { "analysis", "validation" }.SelectMany(part => Passage.Load(Path.Combine(data, "passages-" + part + ".jsonl")))
                .Where(p => ids[p.Id] != null || p.Clean).ToList();
            foreach (var p in passages.Where(x => ids[x.Id] != null))
            {
                var natural = new HashSet<int>(ids[p.Id].Select(i => (int)i));
                for (var i = 0; i < p.Errors.Count; i++)
                    if (!natural.Contains(i)) p.Errors[i].Kind = "optional";
            }
            return passages;
        }

        internal static List<Outcome> Measure(Options o, List<Passage> passages, string replies, RecordedSpelling spelling = null, Action<Recording> recorded = null)
        {
            string url = null, key = null;
            if (o.Live) Key(o.KeyConfig, out url, out key);
            var pipeline = new Pipeline(o.Repo, o.Model, url);
            var recording = new Recording(replies);
            recorded?.Invoke(recording);
            if (spelling == null) spelling = new RecordedSpelling(Path.Combine(o.Data, "spelling.json"));
            var variant = Variants.Named(o.Variant);
            var live = o.Live ? LlmClientFactory.Build(pipeline.Settings, key, pipeline.Settings.TimeoutSeconds) : null;
            var wire = new BifrostClient("http://127.0.0.1:9", "none", o.Model, 30);
            var outcomes = new Outcome[passages.Count];
            var done = 0;
            Action<int> one = i =>
            {
                // A computer busy with other work can push a match past the product's two seconds. The answers are recorded, so
                // the passage is run again and costs no call.
                for (var attempt = 0; ; attempt++)
                    try { outcomes[i] = pipeline.Run(passages[i], new RecordedClient(recording, live, wire), variant, spelling, o.Verify); break; }
                    catch (System.Text.RegularExpressions.RegexMatchTimeoutException) when (attempt < 20) { Thread.Sleep(1000); }
                if (o.Live && Interlocked.Increment(ref done) % 50 == 0) Console.WriteLine(done + " of " + passages.Count);
            };
            if (passages.Count > 0) one(0);   // the first call writes the provider's cache for the rest
            Parallel.For(1, passages.Count, new ParallelOptions { MaxDegreeOfParallelism = o.Parallel }, one);
            if (o.Live)
            {
                if (o.Split == "all" && o.Limit == 0 && o.Shared == null) recording.Prune();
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

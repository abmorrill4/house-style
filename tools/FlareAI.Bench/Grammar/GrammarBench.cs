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
    ///   FlareAI.Bench grammar [--model openai/gpt-6-luna] [--variant product] [--split all|dev|test|screen|analysis|sealed] [--runs 1] [--live]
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
            /// <summary>Calls in flight in each run; the runs of --runs go at once.</summary>
            public int Parallel = 24, Limit, Runs = 1;

            public string Name { get { return Model.Substring(Model.IndexOf('/') + 1) + (Variant == "product" ? "" : "." + Variant.Replace('+', '-')); } }
            public string Data { get { return Path.Combine(Repo, "tests", "grammar"); } }
            public string Replies { get { return Shared ?? Path.Combine(Data, "replies", Name + ".jsonl"); } }
            public string Baseline { get { return Path.Combine(Repo, "tests", "baselines", "grammar-" + Name + ".json"); } }
        }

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
                    case "--check": o.Check = true; break;
                    case "--update-baseline": o.UpdateBaseline = true; break;
                    default: throw new ArgumentException("Unknown option " + args[i]);
                }
            o.Repo = Path.GetFullPath(o.Repo);
            Faster();
            // By default .NET lets two calls at a time reach one host and grows the thread pool slowly.
            System.Net.ServicePointManager.DefaultConnectionLimit = 128;
            ThreadPool.SetMinThreads(96, 96);
            if (o.Out == null) o.Out = Path.Combine(o.Repo, "bench-out", "grammar", o.Name);

            // The analysis part may be read failure by failure; the sealed part is only ever scored.
            var large = o.Split == "analysis" || o.Split == "sealed";
            var passages = Passage.Load(Path.Combine(o.Data, large ? "passages-" + o.Split + ".jsonl" : "passages.jsonl"));
            if (o.Split != "all" && !large) passages = passages.Where(p => p.Part == (o.Split == "test" ? "test" : "dev")).ToList();
            // Three in four of the development passages, spread over every kind, for trying variants at less cost.
            if (o.Split == "screen") passages = passages.Where(p => p.Part == "dev" && int.Parse(p.Id.Substring(1)) % 4 != 3).ToList();
            if (o.Limit > 0) passages = passages.Take(o.Limit).ToList();
            if (o.Variant.IndexOf(',') >= 0) return Compare(o, passages);
            // Each further run asks the model again, into its own recording, so that the spread between runs is seen.
            var spelling = new RecordedSpelling(Path.Combine(o.Data, "spelling.json"));
            var measured = new Task<List<Outcome>>[Math.Max(1, o.Runs)];
            for (var i = 0; i < measured.Length; i++)
            {
                var replies = i == 0 ? o.Replies : o.Shared == null ? Path.Combine(o.Out, "replies.r" + (i + 1) + ".jsonl") : o.Shared + ".r" + (i + 1);
                measured[i] = Task.Factory.StartNew(() => Measure(o, passages, replies, spelling), TaskCreationOptions.LongRunning);
            }
            Task.WaitAll(measured);
            if (o.Live) spelling.Save();
            var runs = measured.Select(t => t.Result).ToList();
            var outcomes = runs[0];
            var summary = Report.Summarize(outcomes, o.Model, o.Variant);
            Report.Write(o.Out, outcomes, summary);
            Console.Write(Report.Text(summary));
            if (o.Verify) Console.Write(Report.Verdicts(outcomes));
            Console.Write(Report.Spread(runs, o.Model, o.Variant));
            Console.WriteLine(Report.Line(runs, o.Model, o.Variant));
            for (var run = 2; run <= runs.Count; run++)
                Report.Write(Path.Combine(o.Out, "r" + run), runs[run - 1], Report.Summarize(runs[run - 1], o.Model, o.Variant));

            var failed = outcomes.Count(x => x.Error != null);
            if (failed > 0) Console.WriteLine(failed + " passage(s) failed, the first: " + outcomes.First(x => x.Error != null).Passage.Id + " " + outcomes.First(x => x.Error != null).Error);
            if (o.UpdateBaseline)
            {
                if (failed > 0 || o.Split != "all" || o.Limit > 0) { Console.Error.WriteLine("A baseline needs every passage answered."); return 1; }
                File.WriteAllText(o.Baseline, summary.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n");
            }
            if (!o.Check) return 0;
            var worse = Report.Worse(JObject.Parse(File.ReadAllText(o.Baseline)), summary);
            if (failed > 0) worse.Add(failed + " passage(s) have no recorded reply. The request changed, so record again with --live and update the baseline.");
            foreach (var line in worse) Console.WriteLine("WORSE " + line);
            return worse.Count == 0 ? 0 : 1;
        }

        // Core looks for an abbreviation before every word by matching an end-anchored pattern from the start of the topic, which
        // takes twenty seconds on a long one and times out when runs share the processor. Matched from the end it answers the
        // same at once. Until Core does so itself.
        private static void Faster()
        {
            var field = typeof(FlareAI.Core.Actions.CorrectionContext).Assembly.GetType("FlareAI.Core.Actions.Corrections")
                .GetField("Abbreviation", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var regex = (System.Text.RegularExpressions.Regex)field.GetValue(null);
            field.SetValue(null, new System.Text.RegularExpressions.Regex(regex.ToString(), regex.Options | System.Text.RegularExpressions.RegexOptions.RightToLeft));
        }

        // Several variants in one process, so that each project is read once: one line for each. A run's recording is shared
        // by the variants, so two that ask the same get the same answer and only what differs between them shows.
        private static int Compare(Options o, List<Passage> passages)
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
            Console.WriteLine(recordings.Sum(r => r.Added) + " live calls");
            for (var v = 0; v < names.Length; v++)
            {
                var runs = outcomes[v].Select(r => r.ToList()).ToList();
                Console.WriteLine(Report.Line(runs, o.Model, names[v]));
                for (var run = 0; run < runs.Count; run++)
                    Report.Write(Path.Combine(o.Out, names[v].Replace('+', '-'), "r" + (run + 1)), runs[run], Report.Summarize(runs[run], o.Model, names[v]));
                var failed = runs.SelectMany(r => r).Where(x => x.Error != null).ToList();
                if (failed.Count > 0) Console.WriteLine(failed.Count + " failed, first: " + failed[0].Passage.Id + " " + failed[0].Error);
            }
            return 0;
        }

        internal static List<Outcome> Measure(Options o, List<Passage> passages, string replies, RecordedSpelling spelling = null)
        {
            string url = null, key = null;
            if (o.Live) Key(o.KeyConfig, out url, out key);
            var pipeline = new Pipeline(o.Repo, o.Model, url);
            var recording = new Recording(replies);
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

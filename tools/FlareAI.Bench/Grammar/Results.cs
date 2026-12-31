using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// What a result came from: the code, the request, the labels, the scorer, the part and the run. Every result file
    /// carries it, and results made with other labels or another scorer are not compared.
    /// </summary>
    internal static class Stamp
    {
        public static string Hash(string s)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Take(8).Select(b => b.ToString("x2")).ToArray());
        }

        /// <summary>The commit, and "+" with a hash of the difference where the code or data has changes not committed.</summary>
        public static string Commit(string repo)
        {
            var head = Git(repo, "rev-parse --short=10 HEAD").Trim();
            if (head.Length == 0) return "unknown";
            var diff = Git(repo, "diff HEAD -- src tools tests/grammar/*passages*.jsonl tests/grammar/judgments.jsonl");
            var added = Git(repo, "ls-files --others --exclude-standard -- src tools").Trim();
            foreach (var file in added.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                diff += file + File.ReadAllText(Path.Combine(repo, file.Trim()));
            return diff.Length == 0 ? head : head + "+" + Hash(diff);
        }

        private static string Git(string repo, string arguments)
        {
            using (var p = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = repo, UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }))
            {
                var text = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return p.ExitCode == 0 ? text : "";
            }
        }

        /// <summary>The labels a score rests on: the passages and the readers' verdicts.</summary>
        public static string Labels(string passages, string judgments)
        {
            Func<string, string> read = f => File.Exists(f) ? File.ReadAllText(f).Replace("\r\n", "\n") : "";
            return Hash(read(passages) + "\n" + read(judgments));
        }

        public static JObject Of(string commit, string variant, string model, string labels, string part, int run, IEnumerable<Outcome> outcomes)
        {
            var prompts = outcomes.SelectMany(o => o.Calls).Select(c => c.Prompt).Where(x => x != null).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            return new JObject
            {
                ["commit"] = commit, ["variant"] = variant, ["config"] = Hash(variant + "\n" + model + "\n" + string.Join("\n", prompts)),
                ["labels"] = labels, ["scorer"] = ChangeScore.Version, ["part"] = part, ["run"] = run,
                ["time"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            };
        }
    }

    /// <summary>One passage's score in one run, in counts only, so that it can be kept for every part.</summary>
    internal sealed class Score
    {
        public string Id, Topic;
        /// <summary>Right and wrong changes by where they stand, type and source.</summary>
        public Dictionary<string, int[]> Types;
        public int Words, Wrong, WrongHarm, WrongTaste, WrongChangeAll, Shown, Worth;
        public int Errors, Fixed, FixedOffered, FixedChangeAll, Unasked, UnaskedChangeAll, Harm, HarmChangeAll, Clean, Untouched;

        public static Score Of(Outcome o)
        {
            return new Score
            {
                Id = o.Passage.Id,
                Topic = o.Passage.Topic,
                Words = o.Passage.Words,
                Wrong = o.Offered.Count(c => c.Class != "fix" && c.Class != "optional"),
                WrongHarm = o.Offered.Count(c => c.Judged && c.Harm),
                WrongTaste = o.Offered.Count(c => c.Judged && c.Class == "unasked"),
                WrongChangeAll = o.Corrections.Count(c => c.Class != "fix" && c.Class != "optional"),
                Shown = o.Corrections.Count + o.Rows,
                Worth = o.Corrections.Count(c => c.Class == "fix") + o.RowsWorth,
                Types = o.Types,
                Errors = o.Passage.Errors.Count(e => !e.Optional),
                Fixed = o.FixedProposed.Count(e => !e.Optional),
                FixedOffered = o.FixedOffered.Count(e => !e.Optional),
                FixedChangeAll = o.FixedCorrections.Count(e => !e.Optional),
                Unasked = o.Offered.Count(c => c.Class == "unasked"),
                UnaskedChangeAll = o.Corrections.Count(c => c.Class == "unasked"),
                Harm = o.Offered.Count(c => c.Harm),
                HarmChangeAll = o.Corrections.Count(c => c.Harm),
                Clean = o.Passage.Clean ? 1 : 0,
                Untouched = o.Passage.Clean && o.Offered.All(c => c.Class == "optional") ? 1 : 0
            };
        }
    }

    /// <summary>
    /// Two variants compared passage by passage, each passage's counts averaged over its runs, with a 95% interval on the
    /// difference from a bootstrap over passages.
    ///
    ///   FlareAI.Bench grammar-compare &lt;variant folder&gt; &lt;variant folder&gt;
    /// </summary>
    internal static class Paired
    {
        private sealed class Metric
        {
            public string Name;
            public Func<Score, int> Top;
            /// <summary>What the count is out of; null counts per 100 passages.</summary>
            public Func<Score, int> Of;
            public double Per = 100;
        }

        private static readonly Metric[] Metrics =
        {
            new Metric { Name = "fixed, proposed %", Top = s => s.Fixed, Of = s => s.Errors },
            new Metric { Name = "fixed, offered %", Top = s => s.FixedOffered, Of = s => s.Errors },
            new Metric { Name = "fixed, Change All %", Top = s => s.FixedChangeAll, Of = s => s.Errors },
            new Metric { Name = "unasked /100", Top = s => s.Unasked },
            new Metric { Name = "harmful /100", Top = s => s.Harm },
            new Metric { Name = "unasked in Change All /100", Top = s => s.UnaskedChangeAll },
            new Metric { Name = "harmful in Change All /100", Top = s => s.HarmChangeAll },
            new Metric { Name = "clean untouched %", Top = s => s.Untouched, Of = s => s.Clean },
            new Metric { Name = "wrong /1000 words", Top = s => s.Wrong, Of = s => s.Words, Per = 1000 },
            new Metric { Name = "wrong in Change All /1000", Top = s => s.WrongChangeAll, Of = s => s.Words, Per = 1000 },
            new Metric { Name = "worth showing %", Top = s => s.Worth, Of = s => s.Shown }
        };

        private const int Draws = 3000;

        public static int Run(string[] args)
        {
            if (args.Length != 2) { Console.Error.WriteLine("grammar-compare <variant folder> <variant folder>"); return 1; }
            var sides = new List<List<List<Score>>>();
            var stamps = new List<JObject>();
            foreach (var dir in args)
            {
                var runs = new List<List<Score>>();
                foreach (var run in Directory.GetDirectories(dir, "r*").OrderBy(d => d, StringComparer.Ordinal))
                {
                    var lines = File.ReadAllLines(Path.Combine(run, "scores.jsonl"), Encoding.UTF8).Where(l => l.Length > 0).Select(l => JObject.Parse(l)).ToList();
                    runs.Add(lines.Select(l => l.ToObject<Score>()).ToList());
                    stamps.Add((JObject)JObject.Parse(File.ReadAllText(Path.Combine(run, "summary.json")))["stamp"]);
                }
                if (runs.Count == 0) { Console.Error.WriteLine("No runs in " + dir); return 1; }
                sides.Add(runs);
            }
            foreach (var key in new[] { "labels", "scorer", "part" })
                if (stamps.Select(s => (string)s[key]).Distinct().Count() > 1)
                {
                    Console.Error.WriteLine("Not compared: the two were made with different " + key + ".");
                    return 1;
                }
            Console.Write(Text(sides[0], sides[1]));
            return 0;
        }

        /// <summary>The second side against the first, one line a metric.</summary>
        public static string Text(List<List<Score>> first, List<List<Score>> second)
        {
            var a = Mean(first);
            var b = Mean(second);
            var ids = a.Keys.Where(b.ContainsKey).OrderBy(id => id, StringComparer.Ordinal).ToList();
            if (ids.Count != a.Count || ids.Count != b.Count) return "Not compared: the two did not score the same passages.\r\n";
            var text = new StringBuilder();
            var random = new Random(1);
            // Blocks of one topic stand or fall together, so whole topics are drawn.
            var topics = first.SelectMany(r => r).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First().Topic ?? g.Key);
            var clusters = Enumerable.Range(0, ids.Count).GroupBy(i => topics[ids[i]]).Select(g => g.ToArray()).ToArray();
            var draws = Enumerable.Range(0, Draws).Select(d => Enumerable.Range(0, clusters.Length).SelectMany(i => clusters[random.Next(clusters.Length)]).ToArray()).ToArray();
            for (var m = 0; m < Metrics.Length; m++)
            {
                var metric = Metrics[m];
                var x = ids.Select(id => a[id][m]).ToArray();
                var y = ids.Select(id => b[id][m]).ToArray();
                var of = ids.Select(id => metric.Of == null ? 1.0 : a[id][Metrics.Length + m]).ToArray();
                var other = ids.Select(id => metric.Of == null ? 1.0 : b[id][Metrics.Length + m]).ToArray();
                Func<double[], double[], IEnumerable<int>, double> ratio = (side, out_, picked) =>
                {
                    double top = 0, bottom = 0;
                    foreach (var i in picked) { top += side[i]; bottom += out_[i]; }
                    return metric.Per * top / Math.Max(1e-9, bottom);
                };
                var all = Enumerable.Range(0, ids.Count).ToArray();
                double was = ratio(x, of, all), now = ratio(y, other, all);
                var differences = draws.Select(d => ratio(y, other, d) - ratio(x, of, d)).OrderBy(v => v).ToArray();
                double low = differences[(int)(0.025 * Draws)], high = differences[(int)(0.975 * Draws) - 1];
                text.AppendLine(string.Format(CultureInfo.InvariantCulture, "  {0,-28}{1,6:0.0} -> {2,6:0.0}  {3,6:+0.0;-0.0;0.0} [{4:+0.0;-0.0;0.0}, {5:+0.0;-0.0;0.0}]{6}",
                    metric.Name, was, now, now - was, low, high, low <= 0 && high >= 0 ? "  no difference" : ""));
            }
            return text.ToString();
        }

        // For each passage, each metric's count and then each metric's denominator, averaged over the runs.
        private static Dictionary<string, double[]> Mean(List<List<Score>> runs)
        {
            return runs.SelectMany(r => r).GroupBy(s => s.Id).ToDictionary(g => g.Key, g =>
                Metrics.Select(m => g.Average(s => (double)m.Top(s))).Concat(Metrics.Select(m => m.Of == null ? 1.0 : g.Average(s => (double)m.Of(s)))).ToArray());
        }
    }
}

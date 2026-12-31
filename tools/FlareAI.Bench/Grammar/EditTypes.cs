using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// What kind of edit a change is, by a closed list read from the words and marks alone, the same for a change of the
    /// no-AI checks and one of the model.
    ///
    ///   article-added article-removed article-replaced subject-added word-added words-added word-removed word-replaced reorder
    ///   verb-form verb-number noun-number confused-word spelling apostrophe punct-&lt;mark&gt; capital spacing
    ///
    ///   FlareAI.Bench grammar-types &lt;variant folder&gt;...
    ///
    /// prints, for each folder, the count and precision of every type and source.
    /// </summary>
    internal static class EditType
    {
        public static string Of(string text, Change c, ISpelling spelling)
        {
            return GrammarEdit.TypeOf(text, new TextChange { Start = c.Start, End = c.End, Text = c.Text }, spelling);
        }

        public static Dictionary<string, int[]> Count(Outcome o, ISpelling spelling)
        {
            var p = o.Passage;
            Func<string, List<Change>> step = name =>
            {
                var s = o.Steps.LastOrDefault(x => x.Key == name);
                var changes = s.Value == null ? new List<Change>() : ChangeScore.Diff(p.Input, s.Value);
                ChangeScore.Score(p, changes);
                return changes;
            };
            var side = o.Steps.Any(s => s.Key == Stages.Alone);
            var checks = step(Stages.Checks);
            var model = step(side ? Stages.Alone : Stages.Model);
            var counts = new Dictionary<string, int[]>(StringComparer.Ordinal);
            Action<string, Change, string> add = (where, c, source) =>
            {
                if (c.Class == "optional") return;
                var key = where + "|" + Of(p.Input, c, spelling) + "|" + source;
                int[] n;
                if (!counts.TryGetValue(key, out n)) counts[key] = n = new int[2];
                n[c.Class == "fix" ? 0 : 1]++;
            };
            Func<Change, List<Change>, bool> has = (c, list) => list.Any(x => x.Key == c.Key);
            Func<Change, List<Change>, bool> touched = (c, list) => list.Any(x => x.Start <= c.End && x.End >= c.Start);
            foreach (var shown in new[] { Tuple.Create("offered", o.Offered), Tuple.Create("changeall", o.Corrections) })
                foreach (var c in shown.Item2)
                    add(shown.Item1, c, side && has(c, checks) && has(c, model) ? "agree" : has(c, checks) ? "check" : "model");
            // Side by side, each is also judged by itself, so a check the model leaves or contradicts is seen.
            if (side)
            {
                foreach (var c in checks) add("checks", c, has(c, model) ? "agree" : touched(c, model) ? "contradicted" : "alone");
                foreach (var c in model) add("model", c, has(c, checks) ? "agree" : "alone");
            }
            return counts;
        }

        public static int Run(string[] args)
        {
            foreach (var dir in args)
            {
                var runs = Directory.GetDirectories(dir, "r*");
                var total = new Dictionary<string, int[]>(StringComparer.Ordinal);
                foreach (var run in runs)
                    foreach (var line in File.ReadAllLines(Path.Combine(run, "scores.jsonl"), Encoding.UTF8).Where(l => l.Length > 0))
                        foreach (var t in ((JObject)JObject.Parse(line)["Types"]).Properties())
                        {
                            int[] n;
                            if (!total.TryGetValue(t.Name, out n)) total[t.Name] = n = new int[2];
                            n[0] += (int)t.Value[0];
                            n[1] += (int)t.Value[1];
                        }
                var stamp = JObject.Parse(File.ReadAllText(Path.Combine(runs[0], "summary.json")))["stamp"];
                Console.WriteLine(stamp["part"] + " " + stamp["variant"] + " (" + runs.Length + " runs, commit " + stamp["commit"] + ")");
                Console.WriteLine("where\ttype\tsource\tper run\tright %\t95% interval");
                foreach (var t in total.OrderBy(t => t.Key, StringComparer.Ordinal))
                {
                    // The runs see the same passages, so the interval rests on one run's count, not on the runs added up.
                    var each = (double)(t.Value[0] + t.Value[1]) / runs.Length;
                    var share = (double)t.Value[0] / (t.Value[0] + t.Value[1]);
                    const double z = 1.96;
                    var mid = (share + z * z / (2 * each)) / (1 + z * z / each);
                    var half = z * Math.Sqrt(share * (1 - share) / each + z * z / (4 * each * each)) / (1 + z * z / each);
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0}\t{1:0.0}\t{2:0.0}\t{3:0} to {4:0}",
                        t.Key.Replace('|', '\t'), each, 100 * share, 100 * Math.Max(0, mid - half), 100 * Math.Min(1, mid + half)));
                }
            }
            return 0;
        }
    }
}

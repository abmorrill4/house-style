using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// Scores the changes kept in earlier runs' passages.jsonl again, against passages whose labels have changed, with no
    /// model and no pipeline. Only totals are printed, so the test part can be scored too.
    ///
    ///   FlareAI.Bench grammar-rescore &lt;labels.jsonl&gt; &lt;labels.jsonl&gt; &lt;run folder&gt;...
    /// </summary>
    internal static class Rescore
    {
        public static int Run(string[] args)
        {
            var labels = args.Where(File.Exists).Select(f => Passage.Load(f).ToDictionary(p => p.Id)).ToList();
            foreach (var dir in args.Where(Directory.Exists))
                foreach (var part in new[] { "dev", "test", "analysis", "validation", "natural" })
                {
                    var line = new StringBuilder();
                    var count = 0;
                    foreach (var set in labels)
                    {
                        var some = File.ReadAllLines(Path.Combine(dir, "passages.jsonl"), Encoding.UTF8).Where(l => l.Length > 0).Select(l => JObject.Parse(l))
                            .Where(o => (string)o["error"] == null && labels.All(x => x.ContainsKey((string)o["id"]) && x[(string)o["id"]].Input == (string)o["input"]) && set[(string)o["id"]].Part == part)
                            .Select(o => Read(o, set[(string)o["id"]])).ToList();
                        count = Math.Max(count, some.Count);
                        if (some.Count == 0) continue;
                        var s = Report.Summarize(some, "", "");
                        line.Append("\t" + string.Join("\t", new[]
                        {
                            "recall", "recallOffered", "proposed.unaskedPer100", "proposed.harmfulPer100", "changeAll.harmfulCount", "cleanUntouched", "cleanPassages", "changeAllAlone", "proposed.optionalPer100"
                        }.Select(n => (string)s.SelectToken(n)).ToArray()));
                    }
                    if (count > 0) Console.WriteLine(dir.Replace('\\', '/') + "\t" + part + "\t" + count + line);
                }
            return 0;
        }

        private static Outcome Read(JObject o, Passage p)
        {
            var r = new Outcome { Passage = p, Rows = (int)o["rows"], RowsWorth = (int?)o["rowsWorth"] ?? 0 };
            r.FixedProposed = ChangeScore.Score(p, r.Proposed = Changes(o["proposed"], p.Input));
            r.FixedOffered = ChangeScore.Score(p, r.Offered = Changes(o["offered"], p.Input));
            r.FixedCorrections = ChangeScore.Score(p, r.Corrections = Changes(o["corrections"], p.Input));
            return r;
        }

        // Runs written before a change's place was kept have the 25 characters before it, and the changes are in order.
        private static List<Change> Changes(JToken list, string input)
        {
            var from = 0;
            return list.Select(c =>
            {
                string was = (string)c["was"], at = (string)c["at"];
                var start = (int?)c["start"] ?? -1;
                if (start < 0)
                {
                    if (at.Length < 25) start = at.Length;
                    else
                    {
                        start = input.IndexOf(at + was, Math.Max(0, from - at.Length), StringComparison.Ordinal);
                        if (start < 0) start = input.IndexOf(at + was, StringComparison.Ordinal);
                        start += at.Length;
                    }
                }
                from = start;
                return new Change { Start = start, End = start + was.Length, Text = (string)c["now"] };
            }).ToList();
        }
    }
}

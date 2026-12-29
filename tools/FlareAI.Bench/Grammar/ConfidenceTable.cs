using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// How often each kind and source of line on Fix Grammar's list was right on the natural set, averaged over the runs,
    /// written where the plugin ships it from.
    /// </summary>
    internal static class ConfidenceTable
    {
        public static void Write(string repo, List<List<Outcome>> runs)
        {
            var rows = runs.SelectMany(r => r).SelectMany(o => o.FixJudged)
                .GroupBy(f => Tuple.Create(f.Item1, f.Item2))
                .Select(g => new { Kind = g.Key.Item1, Source = g.Key.Item2, Right = (int)Math.Round((double)g.Count(f => f.Item3) / runs.Count), Total = (int)Math.Round((double)g.Count() / runs.Count) })
                .Where(r => r.Total > 0)
                .OrderBy(r => r.Source, StringComparer.Ordinal).ThenBy(r => r.Kind, StringComparer.Ordinal).ToList();
            var lines = rows.Select(r => "    {\"kind\": \"" + r.Kind + "\", \"source\": \"" + r.Source + "\", \"right\": " + r.Right + ", \"total\": " + r.Total + "}");
            File.WriteAllText(Path.Combine(repo, "src", "FlareAI.Core", "Actions", "fix-confidence.json"),
                "{\n  \"from\": \"FlareAI.Bench grammar --split natural --runs " + runs.Count + " --confidence\",\n  \"rows\": [\n" + string.Join(",\n", lines.ToArray()) + "\n  ]\n}\n");

            Console.WriteLine("kind            source  right/total  rate   shown as");
            foreach (var r in rows)
            {
                var rate = (double)r.Right / r.Total;
                Console.WriteLine("{0,-15} {1,-7} {2,4}/{3,-4}  {4,5:P0}", r.Kind, r.Source, r.Right, r.Total, rate);
            }
            foreach (var source in rows.GroupBy(r => r.Source))
                Console.WriteLine("all kinds       {0,-7} {1,4}/{2,-4}  {3,5:P0}", source.Key, source.Sum(r => r.Right), source.Sum(r => r.Total), (double)source.Sum(r => r.Right) / source.Sum(r => r.Total));
        }
    }
}

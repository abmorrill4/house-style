using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// Scores each finding of the no-AI checks on its own, and prints totals by check, so that only a check that does no
    /// harm counts as evidence for Change All. No model is called.
    ///
    ///   FlareAI.Bench grammar-checks [repo] [part file]...
    /// </summary>
    internal static class Checks
    {
        public static int Run(string[] args)
        {
            var repo = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
            var pipeline = new Pipeline(repo, "openai/gpt-6-luna");
            var data = Path.Combine(repo, "tests", "grammar");
            var spelling = new RecordedSpelling(Path.Combine(data, "spelling.json"));
            foreach (var file in args.Skip(1))
            {
                var totals = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
                foreach (var p in Passage.Load(Path.Combine(data, file)))
                {
                    XmlElement paragraph;
                    var topic = pipeline.Topic(p, out paragraph);
                    var context = pipeline.Context(p, topic, paragraph, null, spelling);
                    var map = RunMap.Of(new List<XmlNode> { paragraph });
                    foreach (var found in Small.Findings(context, map))
                    {
                        var f = found.Item2;
                        var made = map.Texts[found.Item1].Remove(f.Start, f.Length).Insert(f.Start, f.Replacement);
                        var changes = ChangeScore.Diff(p.Input, Stages.Text(paragraph, map, new Dictionary<string, string> { { found.Item1, made } }));
                        ChangeScore.Score(p, changes);
                        var verdict = changes.Any(c => c.Class != "fix" && c.Class != "optional" && c.Class != "unasked") ? "harmful"
                            : changes.Any(c => c.Class == "unasked") ? "unasked" : changes.Any(c => c.Class == "fix") ? "fix" : "optional";
                        SortedDictionary<string, int> row;
                        if (!totals.TryGetValue(f.RuleId, out row)) totals[f.RuleId] = row = new SortedDictionary<string, int>(StringComparer.Ordinal);
                        int n;
                        row.TryGetValue(verdict, out n);
                        row[verdict] = n + 1;
                    }
                }
                foreach (var rule in totals)
                    Console.WriteLine(file + "\t" + rule.Key + "\t" + string.Join(" ", rule.Value.Select(v => v.Key + "=" + v.Value).ToArray()));
            }
            return 0;
        }
    }
}

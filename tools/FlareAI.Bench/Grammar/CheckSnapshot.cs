using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The no-AI checks as Fix Grammar runs them, over each set, with no model: how many errors they fix, how often they are
    /// wrong, and on the natural and development sets every change they make, one a line. The lines are committed, so a change
    /// to a rule shows each match gained and lost.
    /// </summary>
    internal static class CheckSnapshot
    {
        // The sets whose changes are listed; the obvious set is only counted. The fresh sentences are left out, so that working
        // on a rule never shows how it does on them.
        private static readonly string[] Listed = { "natural", "dev" };
        private static readonly string[] Splits = { "obvious", "natural", "dev" };

        public static int Run(GrammarBench.Options o)
        {
            var spelling = new RecordedSpelling(Path.Combine(o.Data, "spelling.json"), o.UpdateBaseline);
            var pipeline = new Pipeline(o.Repo, o.Model, null);
            ChangeScore.Load(GrammarBench.Judgments(o));
            var lines = new List<string>();
            var unjudged = new List<Outcome>();
            var report = new StringBuilder();
            foreach (var split in Splits)
            {
                var part = new GrammarBench.Options { Repo = o.Repo, Model = o.Model, Split = split };
                var passages = Passage.Load(GrammarBench.File_(part));
                if (split == "dev") passages = passages.Where(p => p.Part == "dev").ToList();
                var outcomes = passages.Select(p => Of(pipeline, spelling, p)).ToList();
                unjudged.AddRange(outcomes);
                report.Append(Totals(split, outcomes));
                if (Listed.Contains(split))
                    foreach (var x in outcomes)
                        foreach (var c in x.Offered)
                            lines.Add(Line(split, x, c));
            }
            Console.Write(report);
            if (o.JudgeFile != null) Console.WriteLine("For the readers: " + Report.ToJudge(o.JudgeFile, unjudged) + " change(s) added to " + o.JudgeFile);
            var file = Path.Combine(o.Data, "checks-snapshot.txt");
            if (o.UpdateBaseline)
            {
                spelling.Save();
                File.WriteAllText(file, string.Join("\n", lines.ToArray()) + "\n", new UTF8Encoding(false));
                Console.WriteLine("Snapshot written: " + lines.Count + " changes.");
                return 0;
            }
            if (spelling.Missing > 0) { Console.WriteLine("NO SUMMARY: " + spelling.Missing + " spelling question(s) with no recorded answer. Run with --checks --update-baseline."); return 1; }
            if (!o.Check) return 0;
            var was = File.Exists(file) ? File.ReadAllLines(file, Encoding.UTF8).Where(l => l.Length > 0).ToList() : new List<string>();
            var gained = Without(lines, was);
            var lost = Without(was, lines);
            foreach (var l in gained) Console.WriteLine("GAINED " + l);
            foreach (var l in lost) Console.WriteLine("LOST   " + l);
            if (gained.Count + lost.Count == 0) return 0;
            Console.WriteLine(gained.Count + " match(es) gained and " + lost.Count + " lost. Read them, then run the grammar bench with --checks --update-baseline.");
            return 1;
        }

        private static List<string> Without(List<string> lines, List<string> other)
        {
            var left = other.GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            return lines.Where(l => { int n; if (!left.TryGetValue(l, out n) || n == 0) return true; left[l] = n - 1; return false; }).ToList();
        }

        internal static Outcome Of(Pipeline pipeline, RecordedSpelling spelling, Passage p)
        {
            XmlElement paragraph;
            var topic = pipeline.Topic(p, out paragraph);
            var pass = pipeline.Pass(p, topic, spelling);
            var map = RunMap.Of(new List<XmlNode> { paragraph });
            var found = pass.Findings(paragraph, map);
            var readable = Readable(paragraph);
            Func<IEnumerable<Tuple<string, Core.Style.GrammarFinding>>, List<Change>> apply = some =>
            {
                var text = p.Input;
                foreach (var f in some.Select(f => new { At = readable[map.Runs[f.Item1]] + f.Item2.Start, F = f.Item2 }).OrderByDescending(f => f.At))
                    text = text.Remove(f.At, f.F.Length).Insert(f.At, f.F.Replacement);
                return ChangeScore.Diff(p.Input, text);
            };
            var o = new Outcome
            {
                Passage = p,
                Offered = apply(found),
                Corrections = apply(found.Where(f => !GrammarEvidence.Offered.Contains(f.Item2.RuleId)))
            };
            o.FixedCorrections = ChangeScore.Score(p, o.Corrections);
            o.FixedOffered = ChangeScore.Score(p, o.Offered);
            // Which rule made each change, for the listed lines.
            foreach (var c in o.Offered)
                c.Stage = found.Where(f => apply(new[] { f }).Any(x => x.Key == c.Key)).Select(f => f.Item2.RuleId).FirstOrDefault() ?? "";
            return o;
        }

        // Where each run of the paragraph starts in its readable text.
        private static Dictionary<XmlNode, int> Readable(XmlElement paragraph)
        {
            var places = new Dictionary<XmlNode, int>();
            var at = 0;
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                    if (c is XmlCharacterData)
                    {
                        if (c.NodeType == XmlNodeType.Comment) continue;
                        places[c] = at;
                        at += c.Value.Length;
                    }
                    else if (c.NodeType == XmlNodeType.Element) walk(c);
            };
            walk(paragraph);
            return places;
        }

        private static string Line(string split, Outcome o, Change c)
        {
            var text = o.Passage.Input;
            var from = Math.Max(0, c.Start - 30);
            var context = text.Substring(from, c.Start - from) + "[" + text.Substring(c.Start, c.End - c.Start) + "|" + c.Text + "]" + text.Substring(c.End, Math.Min(30, text.Length - c.End));
            var verdict = c.Class == "fix" || c.Class == "optional" ? c.Class : c.Class == "unasked" ? "taste" : "wrong";
            return split + " " + o.Passage.Id + " " + c.Stage + " " + verdict + " | " + Regex.Replace(context, @"\s+", " ");
        }

        private static string Totals(string split, List<Outcome> outcomes)
        {
            var words = (double)outcomes.Sum(x => x.Passage.Words);
            var wrong = outcomes.Sum(x => x.Offered.Count(c => c.Class != "fix" && c.Class != "optional" && c.Class != "unasked"));
            var taste = outcomes.Sum(x => x.Offered.Count(c => c.Class == "unasked"));
            var b = new StringBuilder();
            foreach (var spelling in new[] { true, false })
            {
                Func<Planted, bool> counts = e => !e.Optional && (spelling || e.Kind != "misspelling");
                var errors = outcomes.Sum(x => x.Passage.Errors.Count(counts));
                var fixedOffered = outcomes.Sum(x => x.FixedOffered.Count(counts));
                var fixedAll = outcomes.Sum(x => x.FixedCorrections.Count(counts));
                b.AppendLine(string.Format("{0,-14}{1,-24} fixed {2,4} of {3,4} = {4,5:0.0}% | by Change All {5,4} | wrong/1000 {6:0.000} ({7}) | taste {8}",
                    split, spelling ? "" : "without misspellings", fixedOffered, errors, 100.0 * fixedOffered / Math.Max(1, errors), fixedAll, 1000 * wrong / words, wrong, taste));
            }
            b.AppendLine("  " + string.Join(", ", outcomes.SelectMany(x => x.Passage.Errors).Where(e => !e.Optional).GroupBy(e => e.Kind).OrderByDescending(g => g.Count())
                    .Select(g => g.Key + " " + outcomes.Sum(x => x.FixedOffered.Count(e => !e.Optional && e.Kind == g.Key)) + "/" + g.Count()).ToArray()));
            return b.ToString();
        }
    }
}

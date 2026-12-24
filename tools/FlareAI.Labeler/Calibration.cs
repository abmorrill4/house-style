using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Scoring;

namespace FlareAI.Labeler
{
    public sealed class CalibrationCase
    {
        public const string KnownCorrect = "known-correct", KnownWrong = "known-wrong", Decoy = "decoy";
        public string Group;
        public JudgeItem Item;
        /// <summary>What the corpus says: "correct" or "wrong". Never part of the item.</summary>
        public string Expected { get { return Group == KnownCorrect ? JudgePrompt.Correct : JudgePrompt.Wrong; } }
    }

    /// <summary>Findings whose answer the corpus already knows, and how the judges did on them.</summary>
    public static class Calibration
    {
        public static List<CalibrationCase> Build(IDictionary<string, JudgeProject> projects, IList<JudgeFinding> findings, IDictionary<string, Label> labels,
            int correct, int decoys, int seed)
        {
            var cases = new List<CalibrationCase>();
            var hashes = new HashSet<string>(StringComparer.Ordinal);
            Func<JudgeFinding, string> order = f => LabelPlan.Sha(seed + "|" + f.Project + "|" + f.File + "|" + f.Block + "|" + f.Start + "|" + f.Rule);
            Func<JudgeFinding, string> lineOf = f => Xhtml.LineContext(Element(projects, f))[0];
            Func<JudgeFinding, Label> labelOf = f => { Label l; return f.Label != null && labels.TryGetValue(f.Label, out l) && IsKnownAnswer(l) ? l : null; };

            // known-correct: one per (project, rule, line context) stratum, round after round, until there are enough
            var strata = findings.Where(f => f.Outcome == "TruePositive" && labelOf(f) != null && labelOf(f).Kind == LabelKind.Violation)
                .GroupBy(f => f.Project + "|" + f.Rule + "|" + lineOf(f))
                .OrderBy(g => LabelPlan.Sha(seed + "|" + g.Key), StringComparer.Ordinal)
                .Select(g => new Queue<JudgeFinding>(g.OrderBy(order, StringComparer.Ordinal))).ToList();
            while (cases.Count < correct && strata.Any(q => q.Count > 0))
                foreach (var queue in strata)
                {
                    if (cases.Count >= correct) break;
                    while (queue.Count > 0)
                    {
                        var f = queue.Dequeue();
                        var item = JudgeItems.Build(projects[f.Project], f, JudgePrompt.System);
                        if (!hashes.Add(f.Project + "|" + item.Hash)) continue;
                        cases.Add(new CalibrationCase { Group = CalibrationCase.KnownCorrect, Item = item });
                        break;
                    }
                }

            // known-wrong: every false positive on a verified clean or exempt label (not those that come from block-complete)
            foreach (var f in findings.Where(f => f.Outcome == "FalsePositive" && labelOf(f) != null
                         && (labelOf(f).Kind == LabelKind.Clean || labelOf(f).Kind == LabelKind.Exempt)))
                cases.Add(new CalibrationCase { Group = CalibrationCase.KnownWrong, Item = JudgeItems.Build(projects[f.Project], f, JudgePrompt.System) });

            cases.AddRange(Decoys(projects, findings, decoys, seed, order));
            return cases;
        }

        /// <summary>
        /// Whether the label was established without the judges, so it can grade them. A judged label (id .../J####) never
        /// counts. Neither does another label with a <c>judge:</c> entry in <c>by</c>: only the merge's join writes one, which
        /// also adds the judged rule, and the label does not record which of its rules that was, so the whole label is left out.
        /// </summary>
        public static bool IsKnownAnswer(Label l)
        {
            return l.IsVerified && !JudgeMerge.IsJudgedId(l.Id) && !(l.By ?? new List<string>()).Any(b => b.StartsWith(JudgeMerge.ByPrefix, StringComparison.Ordinal));
        }

        private static XmlElement Element(IDictionary<string, JudgeProject> projects, JudgeFinding f) { return projects[f.Project].Element(f.File, f.Block); }

        /// <summary>
        /// A real rule paired with words of similar length in another block, one the rule's own pattern does not match anywhere and
        /// where it has no finding. Only table rules: their patterns are what proves the rule does not match.
        /// </summary>
        private static List<CalibrationCase> Decoys(IDictionary<string, JudgeProject> projects, IList<JudgeFinding> findings, int count, int seed,
            Func<JudgeFinding, string> order)
        {
            var result = new List<CalibrationCase>();
            var rules = findings.Where(f => f.Origin == "lint" && f.End > f.Start && projects[f.Project].LintRules(f.Rule).Count > 0)
                .GroupBy(f => f.Project + "|" + f.Rule)
                .OrderBy(g => LabelPlan.Sha(seed + "|decoy|" + g.Key), StringComparer.Ordinal)
                .Select(g => g.OrderBy(order, StringComparer.Ordinal).ToList()).ToList();
            if (rules.Count == 0) return result;
            var taken = new HashSet<string>(findings.Select(f => f.Project + "|" + f.File + "|" + f.Block + "|" + f.Rule), StringComparer.Ordinal);
            var blocks = new Dictionary<string, List<CorpusBlock>>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; result.Count < count && i < count * 3; i++)
            {
                var group = rules[i % rules.Count];
                var source = group[i / rules.Count % group.Count];
                var project = projects[source.Project];
                List<CorpusBlock> all;
                if (!blocks.TryGetValue(source.Project, out all))
                    blocks[source.Project] = all = project.Corpus.ContentFiles().SelectMany(project.Corpus.Blocks).Where(b => !b.Line.Contains("code-block")).ToList();
                var patterns = project.LintRules(source.Rule).SelectMany(r => r.Swaps).Select(s => s.Key).ToList();
                int length = source.End - source.Start;
                foreach (var b in all.OrderBy(b => LabelPlan.Sha(seed + "|" + i + "|" + b.Id), StringComparer.Ordinal))
                {
                    if (used.Contains(source.Project + "|" + b.Id) || taken.Contains(source.Project + "|" + b.File + "|" + b.XPath + "|" + source.Rule)) continue;
                    var el = project.Element(b.File, b.XPath);
                    string text = project.Extract(el).Text;
                    if (text.Length < length + 20 || patterns.Any(p => p.IsMatch(text))) continue;
                    var starts = Regex.Matches(text, @"(?<!\S)\S").Cast<Match>().Select(m => m.Index).Where(s => s + length <= text.Length).ToList();
                    if (starts.Count == 0) continue;
                    int start = starts[(int)(Convert.ToUInt32(LabelPlan.Sha(b.Id + i).Substring(0, 8), 16) % (uint)starts.Count)];
                    int end = start + length;
                    while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;   // whole words
                    while (end > start + 1 && ".,;:".IndexOf(text[end - 1]) >= 0) end--;
                    var fake = new JudgeFinding
                    {
                        Project = source.Project, File = b.File, Block = b.XPath, Start = start, End = end, Rule = source.Rule, Origin = "lint",
                        Excerpt = text.Substring(start, end - start), Replacement = source.Replacement
                    };
                    var item = JudgeItems.Build(project, fake, JudgePrompt.System);
                    // the variable suggested is the source finding's, as a real flag of this rule would name one
                    if (source.Rule == "project:variables")
                    {
                        var real = JudgeItems.Build(project, source, JudgePrompt.System).Body.Split('\n').First(l => l.StartsWith("Suggested replacement: ", StringComparison.Ordinal));
                        item.Body = item.Body.Replace("Suggested replacement: none", real);
                        item.Hash = JudgeItems.Hash(JudgePrompt.System, item.Body);
                    }
                    used.Add(source.Project + "|" + b.Id);
                    result.Add(new CalibrationCase { Group = CalibrationCase.Decoy, Item = item });
                    break;
                }
            }
            return result;
        }

        /// <summary>Cohen's kappa of two judges over the three verdicts; null when chance agreement is certain or nothing is shared.</summary>
        public static double? Kappa(IList<KeyValuePair<string, string>> pairs)
        {
            if (pairs.Count == 0) return null;
            double n = pairs.Count;
            double observed = pairs.Count(p => p.Key == p.Value) / n;
            double chance = new[] { JudgePrompt.Correct, JudgePrompt.Wrong, JudgePrompt.Unclear }.Sum(v => pairs.Count(p => p.Key == v) / n * (pairs.Count(p => p.Value == v) / n));
            return chance >= 1 ? (double?)null : (observed - chance) / (1 - chance);
        }

        private sealed class Row { public CalibrationCase Case; public Judgment A, B; }

        public static string Summary(IList<CalibrationCase> cases, Judge a, Judge b, JudgmentStore store)
        {
            var rows = cases.Select(c => new Row { Case = c, A = store.Get(a, c.Item), B = store.Get(b, c.Item) }).ToList();
            var both = rows.Where(r => r.A != null && r.B != null).ToList();
            var agreed = both.Where(r => r.A.Verdict == r.B.Verdict).ToList();
            var sb = new StringBuilder();
            sb.Append("Judge A: ").Append(a.Model).Append(". Judge B: ").Append(b.Model).Append(". \"Agreed\" counts only items both answered the same way.\n\n");
            sb.Append("| Measure | Judge A | Judge B | Agreed |\n|---|---|---|---|\n");
            Action<string, string, string> line = (name, group, wanted) =>
                sb.Append("| ").Append(name)
                  .Append(" | ").Append(Share(rows.Where(r => r.Case.Group == group && r.A != null).Select(r => r.A.Verdict == wanted)))
                  .Append(" | ").Append(Share(rows.Where(r => r.Case.Group == group && r.B != null).Select(r => r.B.Verdict == wanted)))
                  .Append(" | ").Append(Share(agreed.Where(r => r.Case.Group == group).Select(r => r.A.Verdict == wanted))).Append(" |\n");
            line("Accuracy on known-correct (said correct)", CalibrationCase.KnownCorrect, JudgePrompt.Correct);
            line("Accuracy on known-wrong (said wrong)", CalibrationCase.KnownWrong, JudgePrompt.Wrong);
            line("Decoy acceptance (said correct)", CalibrationCase.Decoy, JudgePrompt.Correct);
            sb.Append("\n| Group | Items | Answered by both | Judges agree | Kappa |\n|---|---|---|---|---|\n");
            foreach (var group in new[] { CalibrationCase.KnownCorrect, CalibrationCase.KnownWrong, CalibrationCase.Decoy, null })
            {
                var g = both.Where(r => group == null || r.Case.Group == group).ToList();
                double? k = Kappa(g.Select(r => new KeyValuePair<string, string>(r.A.Verdict, r.B.Verdict)).ToList());
                sb.Append("| ").Append(group ?? "all").Append(" | ").Append(rows.Count(r => group == null || r.Case.Group == group))
                  .Append(" | ").Append(g.Count).Append(" | ").Append(Share(g.Select(r => r.A.Verdict == r.B.Verdict)))
                  .Append(" | ").Append(k.HasValue ? k.Value.ToString("0.00", CultureInfo.InvariantCulture) : "n/a").Append(" |\n");
            }
            return sb.ToString();
        }

        /// <summary>The summary and every item a judge got wrong or left open, with the item as the judges saw it.</summary>
        public static string Report(IList<CalibrationCase> cases, Judge a, Judge b, JudgmentStore store)
        {
            var sb = new StringBuilder("# Judge calibration\n\n").Append(Summary(cases, a, b, store));
            Func<Judgment, string> say = j => j == null ? "(no answer)" : j.Verdict + (j.Category == JudgePrompt.NoCategory ? "" : " (" + j.Category + ")") + ": " + j.Reason;
            // misses of both judges first: those are the ones a two-model agreement would label wrongly
            var misses = cases.Select(c => new Row { Case = c, A = store.Get(a, c.Item), B = store.Get(b, c.Item) })
                .Select(r => new { r, n = (r.A == null || r.A.Verdict != r.Case.Expected ? 1 : 0) + (r.B == null || r.B.Verdict != r.Case.Expected ? 1 : 0) })
                .Where(x => x.n > 0).OrderByDescending(x => x.n).ThenBy(x => x.r.Case.Group, StringComparer.Ordinal).ThenBy(x => x.r.Case.Item.Finding.Rule, StringComparer.Ordinal).ToList();
            sb.Append("\n## Misses (").Append(misses.Count).Append(")\n");
            int i = 0;
            foreach (var x in misses)
            {
                var f = x.r.Case.Item.Finding;
                sb.Append("\n### ").Append(++i).Append(". ").Append(x.r.Case.Group).Append(", ").Append(f.Rule).Append(", expected ").Append(x.r.Case.Expected).Append("\n\n");
                sb.Append(f.Project).Append('/').Append(f.File).Append(' ').Append(f.Block).Append(f.Label == null ? "" : ", label " + f.Label).Append("\n\n");
                sb.Append("```\n").Append(x.r.Case.Item.Body).Append("```\n\n");
                sb.Append("- A: ").Append(say(x.r.A)).Append('\n').Append("- B: ").Append(say(x.r.B)).Append('\n');
            }
            return sb.ToString();
        }

        private static string Share(IEnumerable<bool> results)
        {
            var list = results.ToList();
            if (list.Count == 0) return "n/a";
            int n = list.Count(x => x);
            return (n * 100.0 / list.Count).ToString("0.0", CultureInfo.InvariantCulture) + "% (" + n + "/" + list.Count + ")";
        }
    }
}

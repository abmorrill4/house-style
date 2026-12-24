using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FlareAI.Scoring;

namespace FlareAI.Labeler
{
    /// <summary><c>corpus/schema/rule-kinds.yaml</c>: the defect kind a judged violation gets, from the rule that flagged it.</summary>
    public sealed class RuleKinds
    {
        private readonly Dictionary<string, string> _map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public IEnumerable<string> Kinds { get { return _map.Values.Distinct(); } }

        public static RuleKinds Load(string path)
        {
            var k = new RuleKinds();
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int at = line.IndexOf(": ", StringComparison.Ordinal);
                if (at <= 0) throw new InvalidDataException(path + ": '" + line + "' is not `rule-spec: kind`");
                k._map.Add(line.Substring(0, at), line.Substring(at + 2).Trim());
            }
            return k;
        }

        /// <summary>The kind of an exact rule id, else of its <c>layer:page/*</c>, else of its <c>layer:*</c>; null when none covers it.</summary>
        public string For(string ruleId)
        {
            string kind;
            if (_map.TryGetValue(ruleId, out kind)) return kind;
            int slash = ruleId.IndexOf('/');
            if (slash > 0 && _map.TryGetValue(ruleId.Substring(0, slash) + "/*", out kind)) return kind;
            int colon = ruleId.IndexOf(':');
            return colon > 0 && _map.TryGetValue(ruleId.Substring(0, colon) + ":*", out kind) ? kind : null;
        }
    }

    public sealed class JudgeMergeResult
    {
        public List<Label> Added = new List<Label>();
        public int Violations, Exempt, Clean, Ambiguous, Unjudged, Joined, Skipped;
        public List<string> Notes = new List<string>();
    }

    /// <summary>
    /// Turns two judges' stored answers about unscored findings into labels, in code: both correct is a violation; both wrong is
    /// clean, or exempt when a judge's reason is about where the text sits; anything else is ambiguous (excluded from precision).
    /// An existing label's verdict is never changed. When the judges reach the verdict a label already gives the same span for
    /// other rules, the judged rule joins that label's <c>rules</c> and the two judges join its <c>by</c>. No judged label
    /// overlaps one for the same rule.
    /// </summary>
    public static class JudgeMerge
    {
        /// <summary>How <c>by</c> names a judge.</summary>
        public const string ByPrefix = "judge:";

        /// <summary>Whether a label id is one this merge gives: <c>&lt;project&gt;/J####</c>.</summary>
        public static bool IsJudgedId(string id)
        {
            string tail = id == null ? "" : id.Substring(id.IndexOf('/') + 1);
            return tail.Length > 1 && tail[0] == 'J' && tail.Skip(1).All(char.IsDigit);
        }

        public static Label Decide(string rule, string replacement, Judgment a, Judgment b, string modelA, string modelB, RuleKinds kinds)
        {
            var label = new Label
            {
                Rules = new List<string> { rule }, Origin = "natural", Status = "verified",
                By = new List<string> { ByPrefix + modelA, ByPrefix + modelB }
            };
            if (a.Verdict == JudgePrompt.Correct && b.Verdict == JudgePrompt.Correct)
            {
                label.Kind = LabelKind.Violation;
                label.DefectKind = kinds.For(rule);
                label.Fix = replacement;
                label.Reason = "Both judges: the rule applies. " + Sentences(a.Reason, b.Reason);
            }
            else if (a.Verdict == JudgePrompt.Wrong && b.Verdict == JudgePrompt.Wrong)
            {
                label.Kind = JudgePrompt.ContextCategories.Contains(a.Category) || JudgePrompt.ContextCategories.Contains(b.Category) ? LabelKind.Exempt : LabelKind.Clean;
                var categories = new[] { a.Category, b.Category }.Distinct().ToArray();
                label.Reason = "wrong (" + string.Join(", ", categories.Select(Words).ToArray()) + "): " + Sentences(a.Reason, b.Reason);
            }
            else
            {
                label.Kind = LabelKind.Ambiguous;
                label.Reason = "Judges: " + a.Verdict + " and " + b.Verdict + ". " + Sentences(a.Reason, b.Reason);
            }
            return label;
        }

        private static string Words(string category)
        {
            var c = JudgePrompt.Categories.FirstOrDefault(x => x[0] == category);
            return c == null ? category : c[1];
        }

        private static string Sentences(string a, string b) { return (a + " | " + b).Trim(); }

        /// <summary>
        /// Adds to <paramref name="labels"/> (one project's) a label for each judged item. <paramref name="items"/> are the
        /// project's unscored findings; <paramref name="split"/> gives a file's split.
        /// </summary>
        public static JudgeMergeResult Apply(CorpusProject project, IList<Label> labels, IEnumerable<JudgeItem> items, Judge a, Judge b, JudgmentStore store,
            RuleKinds kinds, Func<string, string> split)
        {
            var res = new JudgeMergeResult();
            var existing = labels.ToList();
            int next = 1;
            foreach (var l in labels)
            {
                if (IsJudgedId(l.Id)) next = Math.Max(next, int.Parse(l.Id.Substring(l.Id.IndexOf('/') + 2), CultureInfo.InvariantCulture) + 1);
            }

            foreach (var item in items.OrderBy(i => i.Finding.File, StringComparer.Ordinal).ThenBy(i => i.Finding.Block, StringComparer.Ordinal)
                                      .ThenBy(i => i.Finding.Start).ThenBy(i => i.Finding.Rule, StringComparer.Ordinal))
            {
                var f = item.Finding;
                var ja = store.Get(a, item);
                var jb = store.Get(b, item);
                if (ja == null || jb == null) { res.Unjudged++; continue; }
                Action<string> skip = why => { res.Skipped++; res.Notes.Add("skipped " + f.File + " " + f.Block + " " + f.Rule + ": " + why); };

                var label = Decide(f.Rule, f.Replacement, ja, jb, a.Model, b.Model, kinds);
                if (label.Kind == LabelKind.Violation && label.DefectKind == null) { skip("rule-kinds.yaml gives no kind for the rule"); continue; }
                string vocabulary = RuleVocabulary.Check(f.Rule, null);
                if (vocabulary != null) { skip(vocabulary); continue; }
                label.File = f.File;
                label.Block = f.Block;
                if (!item.WholeElement && !Select(project, item, label)) { skip("no text-quote selector finds this span both with and without variable values"); continue; }
                label.Split = split(f.File);
                label.Context = new LabelContext { Line = item.Line, Span = item.Span };

                var clash = existing.FirstOrDefault(l => Overlaps(l, f, item));
                if (clash != null) { skip("overlaps " + clash.Id + " (" + clash.Kind + ") for the same rule"); continue; }
                // label QA calls two labels on one span with the same label, kind and status duplicates, whatever their rules
                Func<Label, bool> same = l => l.File == label.File && l.Block == label.Block && l.Kind == label.Kind && l.DefectKind == label.DefectKind
                    && l.Quote == label.Quote && (l.Prefix ?? "") == (label.Prefix ?? "") && (l.Suffix ?? "") == (label.Suffix ?? "") && l.Status == label.Status;
                var twin = res.Added.FirstOrDefault(same);
                if (twin != null)
                {
                    if (!twin.Rules.Contains(f.Rule)) { twin.Rules.Add(f.Rule); res.Joined++; }
                    continue;
                }
                var duplicate = existing.FirstOrDefault(same);
                if (duplicate != null)
                {
                    // The judges reached the verdict an existing label already gives this span for other rules: the rule joins it.
                    if (!duplicate.Rules.Contains(f.Rule)) { duplicate.Rules.Add(f.Rule); res.Joined++; }
                    foreach (var by in label.By) if (!duplicate.By.Contains(by)) duplicate.By.Add(by);
                    continue;
                }

                label.Id = project.Name + "/J" + next++.ToString("0000", CultureInfo.InvariantCulture);
                res.Added.Add(label);
                labels.Add(label);
                if (label.Kind == LabelKind.Violation) res.Violations++;
                else if (label.Kind == LabelKind.Exempt) res.Exempt++;
                else if (label.Kind == LabelKind.Clean) res.Clean++;
                else res.Ambiguous++;
            }
            return res;
        }

        /// <summary>
        /// Quote, prefix and suffix for the finding's span, with more context when 24 characters do not single it out. The
        /// offsets count variable values (as Bench does); label QA reads the block without them, so the selector must anchor both ways.
        /// </summary>
        private static bool Select(CorpusProject project, JudgeItem item, Label label)
        {
            var f = item.Finding;
            string bare = project.Text.GetText(f.File, f.Block);
            if (bare == null || f.End <= f.Start) return false;
            for (int context = 24; ; context *= 2)
            {
                string quote, prefix, suffix;
                Anchor.MakeSelector(item.Text, f.Start, f.End, context, out quote, out prefix, out suffix);
                var full = Anchor.Resolve(item.Text, quote, prefix, suffix);
                var without = Anchor.Resolve(bare, quote, prefix, suffix);
                if (full.Resolved && !full.Ambiguous && full.Start == f.Start && without.Resolved && !without.Ambiguous && (bare != item.Text || without.Start == f.Start))
                {
                    label.Quote = quote; label.Prefix = prefix; label.Suffix = suffix;
                    return true;
                }
                if (context > item.Text.Length) return false;
            }
        }

        private static bool Overlaps(Label l, JudgeFinding f, JudgeItem item)
        {
            if (l.File != f.File || l.Kind == LabelKind.BlockComplete) return false;
            if (!(l.Rules ?? new List<string>()).Any(r => RuleVocabulary.Intersects(r, f.Rule))) return false;
            if (l.Block != f.Block) return l.Quote == null && f.Block.StartsWith(l.Block + "/", StringComparison.Ordinal);
            if (l.Quote == null || item.WholeElement) return true;
            var r2 = Anchor.Resolve(item.Text, l.Quote, l.Prefix, l.Suffix);
            return !r2.Resolved || r2.Start < f.End && f.Start < r2.End;
        }
    }
}

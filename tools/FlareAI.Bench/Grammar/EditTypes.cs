using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FlareAI.Core.Actions;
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
        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]+(?:['’.][\p{L}\p{N}]+)*");
        private static readonly HashSet<string> Articles = new HashSet<string> { "a", "an", "the" };
        // Words after which an "s" put on or taken off counts a noun.
        private static readonly HashSet<string> Determiners = new HashSet<string>(
            "a an the this that these those each every one two three four five many several some all both few more other another its your their our no multiple various".Split(' '));
        private static readonly HashSet<string> Subjects = new HashSet<string> { "it", "you", "this", "they", "we", "there" };
        private static readonly string[] Numbers = { "is are", "was were", "has have", "does do", "am are" };

        public static string Of(string text, Change c, ISpelling spelling)
        {
            int from = c.Start, to = c.End;
            while (from > 0 && char.IsLetterOrDigit(text[from - 1])) from--;
            while (to < text.Length && char.IsLetterOrDigit(text[to])) to++;
            var before = Words(text.Substring(0, from));
            return Of(text.Substring(from, to - from), text.Substring(from, c.Start - from) + c.Text + text.Substring(c.End, to - c.End),
                      before.Count == 0 ? "" : before[before.Count - 1].ToLowerInvariant(), spelling);
        }

        /// <summary>The type of <paramref name="was"/> becoming <paramref name="now"/>, each a stretch of whole words and marks.</summary>
        public static string Of(string was, string now, string previous, ISpelling spelling)
        {
            var a = Words(was);
            var b = Words(now);
            var x = a.Select(w => w.ToLowerInvariant().Replace('’', '\'')).ToList();
            var y = b.Select(w => w.ToLowerInvariant().Replace('’', '\'')).ToList();
            if (x.SequenceEqual(y))
            {
                string p = Marks(was), q = Marks(now);
                if (p != q)
                {
                    var changed = Minus(q.ToList(), p.ToList()).Concat(Minus(p.ToList(), q.ToList())).ToList();
                    return "punct-" + (changed.Count == 0 ? "moved" : Name(changed[0]));
                }
                return Regex.Replace(was, @"\s", "") == Regex.Replace(now, @"\s", "") ? "spacing" : "capital";
            }
            if (string.Concat(x.ToArray()) == string.Concat(y.ToArray())) return "spacing";
            if (string.Concat(x.ToArray()).Replace("'", "") == string.Concat(y.ToArray()).Replace("'", "")) return "apostrophe";
            var added = Minus(y, x);
            var gone = Minus(x, y);
            if (gone.Count == 0 && added.Count == 0) return "reorder";
            if (gone.Count == 0) return added.Count > 1 ? "words-added" : Articles.Contains(added[0]) ? "article-added" : Subjects.Contains(added[0]) ? "subject-added" : "word-added";
            if (added.Count == 0) return gone.Count == 1 && Articles.Contains(gone[0]) ? "article-removed" : "word-removed";
            if (added.Count - gone.Count >= 2) return "words-added";
            if (added.Count != 1 || gone.Count != 1) return "word-replaced";
            string old = gone[0], made = added[0];
            if (Articles.Contains(old) && Articles.Contains(made)) return "article-replaced";
            if (Numbers.Any(n => n.Split(' ').Contains(old) && n.Split(' ').Contains(made))) return "verb-number";
            if (Corrections.IsConfusablePair(old, made)) return "confused-word";
            if (Plural(old, made) || Plural(made, old)) return Determiners.Contains(previous) ? "noun-number" : "verb-number";
            if (Stems(old).Intersect(Stems(made)).Any()) return "verb-form";
            if (spelling != null && spelling.IsWord(old, "en-US") == false) return "spelling";
            return "word-replaced";
        }

        private static List<string> Words(string s) { return Word.Matches(s).Cast<Match>().Select(m => m.Value).ToList(); }
        private static string Marks(string s) { return new string(Word.Replace(s, " ").Where(ch => !char.IsWhiteSpace(ch)).ToArray()); }

        private static bool Plural(string one, string many) { return many == one + "s" || many == one + "es" || one.EndsWith("y", StringComparison.Ordinal) && many == one.Substring(0, one.Length - 1) + "ies"; }

        private static IEnumerable<string> Stems(string w)
        {
            yield return w;
            foreach (var end in new[] { "s", "es", "ed", "d", "ing" })
                if (w.Length > end.Length + 1 && w.EndsWith(end, StringComparison.Ordinal))
                {
                    var stem = w.Substring(0, w.Length - end.Length);
                    yield return stem;
                    yield return stem + "e";
                    if (stem.Length > 2 && stem[stem.Length - 1] == stem[stem.Length - 2]) yield return stem.Substring(0, stem.Length - 1);
                }
        }

        private static string Name(char mark)
        {
            switch (mark)
            {
                case '.': return "period";
                case ',': return "comma";
                case ';': return "semicolon";
                case ':': return "colon";
                case '?': return "question";
                case '!': return "exclamation";
                case '-': case '–': case '—': return "hyphen";
                case '\'': case '’': return "apostrophe";
                case '(': case ')': return "bracket";
                case '"': case '“': case '”': return "quote";
                default: return "other";
            }
        }

        private static List<T> Minus<T>(List<T> a, List<T> b)
        {
            var left = a.ToList();
            foreach (var w in b) left.Remove(w);
            return left;
        }

        /// <summary>
        /// Counts a passage's changes by where they stand ("offered", "changeall", "checks", "model"), type and source:
        /// right, then wrong. A change a reader would take either way is not counted.
        /// </summary>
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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>One word-level change to a passage's text.</summary>
    internal sealed class Change
    {
        public int Start, End;
        public string Text;
        /// <summary>fix, optional, unasked, or a harm: wrong-correction, protected, meaning, number, dropped, replaced, inflected, doubled, spaced, half-split.</summary>
        public string Class;
        /// <summary>Two readers agreed on a change the key does not list (<see cref="ChangeScore.Judgments"/>).</summary>
        public bool Judged;
        /// <summary>For a change nobody planted, the step it comes from (<see cref="Stages"/>).</summary>
        public string Stage;
        public bool Harm { get { return Class != "fix" && Class != "optional" && Class != "unasked"; } }
        public string Key { get { return Start + ":" + End + ":" + Text; } }
    }

    /// <summary>
    /// Scores a passage's changes against its ground truth by rule, so two runs compare. A change is a fix when, with
    /// its neighbours, it turns a planted error into one of the accepted texts. Every other change is unasked, or harmful
    /// by the rules of <see cref="Harm"/>.
    /// </summary>
    internal static class ChangeScore
    {
        /// <summary>Raised with every change to how a change is classed. Results of two versions are not compared.</summary>
        public const int Version = 4;

        /// <summary>
        /// The readers' verdicts on changes the key does not list, by <see cref="KeyOf"/>: each reader's "ok" (it corrects
        /// a real error), "taste" (right either way, so nobody asked for it) or "harm". Where two more readers say one thing
        /// than all others, that is the change's class. Otherwise the rule's class stands, unjudged.
        /// </summary>
        public static Dictionary<string, Dictionary<string, string>> Judgments = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        public static string KeyOf(Passage p, Change c) { return Stamp.Hash(p.Input + "\n" + c.Start + ":" + c.End + ":" + c.Text); }

        public static void Load(string file)
        {
            var all = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            if (File.Exists(file))
                foreach (var line in File.ReadAllLines(file, Encoding.UTF8).Where(l => l.Trim().Length > 0))
                {
                    var o = JObject.Parse(line);
                    Dictionary<string, string> readers;
                    if (!all.TryGetValue((string)o["key"], out readers)) all[(string)o["key"]] = readers = new Dictionary<string, string>(StringComparer.Ordinal);
                    readers[(string)o["reader"]] = (string)o["verdict"];
                }
            Judgments = all;
        }

        private static readonly Regex Token = new Regex(@"\p{L}+(?:['’]\p{L}+)*|\d+(?:[.,:]\d+)*|\s|.", RegexOptions.Singleline);
        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]+(?:['’.,:]?[\p{L}\p{N}]+)*");
        // Words whose removal changes the tone and not the meaning.
        private static readonly HashSet<string> Filler = Set("please simply just also very actually basically easily really currently that the a an of course then now");
        private static readonly HashSet<string> Modals = Set("must shall should may might can could will would");
        private static readonly HashSet<string> Negations = Set("not no never nor none neither without nobody nothing nowhere cannot");
        private static readonly HashSet<string> Numbers = Set("zero one two three four five six seven eight nine ten eleven twelve twenty thirty fifty hundred thousand first second third once twice");
        private static readonly string[] Forms = { "a an", "is are was were be been being", "has have had", "do does did", "this these", "that those", "it its", "you your", "their there they", "than then", "to too", "whose who", "weather whether", "affect effect", "lose loose", "if whether" };

        private static HashSet<string> Set(string words) { return new HashSet<string>(words.Split(' '), StringComparer.Ordinal); }

        /// <summary>The changes that turn <paramref name="before"/> into <paramref name="after"/>.</summary>
        public static List<Change> Diff(string before, string after)
        {
            var a = Token.Matches(before).Cast<Match>().Select(m => m.Value).ToList();
            var b = Token.Matches(after).Cast<Match>().Select(m => m.Value).ToList();
            // A word that only changed its capital stays opposite itself, at less weight than a word that didn't change.
            Func<int, int, int> pair = (i, j) => a[i] == b[j] ? (a[i].Length > 1 ? 4 : 2) : a[i].Length > 1 && string.Equals(a[i], b[j], StringComparison.OrdinalIgnoreCase) ? 2 : 0;
            var same = new int[a.Count + 1, b.Count + 1];
            for (var i = a.Count - 1; i >= 0; i--)
                for (var j = b.Count - 1; j >= 0; j--)
                    same[i, j] = Math.Max(pair(i, j) == 0 ? 0 : same[i + 1, j + 1] + pair(i, j), Math.Max(same[i + 1, j], same[i, j + 1]));
            var list = new List<Change>();
            Change open = null;
            int x = 0, y = 0, at = 0;
            while (x < a.Count || y < b.Count)
            {
                var weight = x < a.Count && y < b.Count ? pair(x, y) : 0;
                if (weight > 0 && same[x, y] == same[x + 1, y + 1] + weight)
                {
                    open = null;
                    if (a[x] != b[y]) list.Add(new Change { Start = at, End = at + a[x].Length, Text = b[y] });
                    at += a[x].Length;
                    x++; y++;
                    continue;
                }
                if (open == null) list.Add(open = new Change { Start = at, End = at, Text = "" });
                if (y >= b.Count || x < a.Count && same[x + 1, y] >= same[x, y + 1]) { at += a[x].Length; open.End = at; x++; }
                else open.Text += b[y++];
            }
            return JoinSpacing(before, list);
        }

        // "Archiveto " read as "Archive" and then "to " put in is one space put in.
        private static List<Change> JoinSpacing(string before, List<Change> list)
        {
            for (var i = 0; i + 1 < list.Count; i++)
            {
                Change a = list[i], b = list[i + 1];
                var gap = before.Substring(a.End, b.Start - a.End);
                if (gap.Trim().Length > 0) continue;
                var was = before.Substring(a.Start, b.End - a.Start);
                var now = a.Text + gap + b.Text;
                // A word dropped from the start of a sentence, and the next one given its capital, is one change.
                var recapitalized = a.Text.Length == 0 && b.End > b.Start && string.Equals(before.Substring(b.Start, b.End - b.Start), b.Text, StringComparison.OrdinalIgnoreCase);
                // A word put in before another, which loses its capital: "Can" to "It can" is one change.
                var demoted = a.Start == a.End && b.End > b.Start && b.Text.Length > 0 && char.IsUpper(before[b.Start]) && char.IsLower(b.Text[0]) &&
                              string.Equals(before.Substring(b.Start, b.End - b.Start), b.Text, StringComparison.OrdinalIgnoreCase);
                if (!recapitalized && !demoted && Regex.Replace(was, @"\s", "") != Regex.Replace(now, @"\s", "")) continue;
                int head = 0, tail = 0;
                while (head < was.Length && head < now.Length && was[head] == now[head]) head++;
                while (tail < was.Length - head && tail < now.Length - head && was[was.Length - 1 - tail] == now[now.Length - 1 - tail]) tail++;
                list[i] = new Change { Start = a.Start + head, End = a.Start + was.Length - tail, Text = now.Substring(head, now.Length - head - tail) };
                list.RemoveAt(i + 1);
            }
            return list;
        }

        public static string Apply(string text, IEnumerable<Change> changes, int from = 0, int to = -1)
        {
            if (to < 0) to = text.Length;
            var sb = new StringBuilder();
            var at = from;
            foreach (var c in changes.OrderBy(c => c.Start).ThenBy(c => c.End))
            {
                if (c.Start < at) continue;
                sb.Append(text, at, c.Start - at).Append(c.Text);
                at = c.End;
            }
            return sb.Append(text, at, Math.Max(0, to - at)).ToString();
        }

        private static string Norm(string s) { return s.Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"'); }

        private static bool Touches(Change c, Planted e) { return c.Start <= e.Start + e.Length + 1 && c.End >= e.Start - 1; }

        /// <summary>Sets each change's class and returns the planted errors the changes fix.</summary>
        public static List<Planted> Score(Passage p, List<Change> changes)
        {
            var fixedOnes = new List<Planted>();
            foreach (var c in changes) { c.Class = null; c.Judged = false; }
            foreach (var cluster in Clusters(p, changes))
            {
                var errors = cluster.Item1;
                var near = cluster.Item2;
                if (near.Count == 0) continue;
                var found = Solve(p.Input, errors, near);
                if (found == null) continue;
                fixedOnes.AddRange(found.Item1);
                var credit = found.Item1.Any(e => !e.Optional);
                foreach (var c in found.Item2) c.Class = credit ? "fix" : "optional";
            }
            foreach (var c in changes.Where(c => c.Class == null))
            {
                c.Class = Harm(p, c, fixedOnes) ?? "unasked";
                Dictionary<string, string> readers;
                if (!Judgments.TryGetValue(KeyOf(p, c), out readers)) continue;
                var top = readers.Values.GroupBy(v => v).OrderByDescending(g => g.Count()).First();
                if (2 * top.Count() - readers.Count < 2) continue;
                c.Judged = true;
                if (top.Key == "ok")
                {
                    // At a marked error it is a correction the key did not list, and elsewhere an error the key missed.
                    var error = p.Errors.FirstOrDefault(e => !e.Optional && !fixedOnes.Contains(e) && Touches(c, e));
                    c.Class = error == null ? "optional" : "fix";
                    if (error != null) fixedOnes.Add(error);
                }
                else if (top.Key == "taste") c.Class = "unasked";
                else if (!c.Harm) c.Class = "judged";
            }
            return fixedOnes;
        }

        // Errors whose changes can't be told apart are solved together.
        private static IEnumerable<Tuple<List<Planted>, List<Change>>> Clusters(Passage p, List<Change> changes)
        {
            var rest = p.Errors.OrderBy(e => e.Start).ToList();
            while (rest.Count > 0)
            {
                var errors = new List<Planted> { rest[0] };
                rest.RemoveAt(0);
                List<Change> near;
                while (true)
                {
                    near = changes.Where(c => errors.Any(e => Touches(c, e))).ToList();
                    var more = rest.Where(e => near.Any(c => Touches(c, e)) || errors.Any(o => e.Start <= o.Start + o.Length + 1)).ToList();
                    if (more.Count == 0) break;
                    errors.AddRange(more);
                    foreach (var e in more) rest.Remove(e);
                }
                yield return Tuple.Create(errors, near);
            }
        }

        // The most errors that some of the changes fix exactly, with as few changes as will do it.
        private static Tuple<List<Planted>, List<Change>> Solve(string input, List<Planted> errors, List<Change> near)
        {
            errors = errors.Take(8).ToList();
            near = near.Take(12).ToList();
            var from = Math.Min(errors.Min(e => e.Start), near.Min(c => c.Start));
            var to = Math.Max(errors.Max(e => e.Start + e.Length), near.Max(c => c.End));
            var made = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var mask in Enumerable.Range(1, (1 << near.Count) - 1).OrderBy(Bits))
            {
                var text = Norm(Apply(input, near.Where((c, i) => (mask & 1 << i) != 0), from, to));
                if (!made.ContainsKey(text)) made[text] = mask;
            }
            foreach (var mask in Enumerable.Range(1, (1 << errors.Count) - 1).OrderByDescending(Bits))
            {
                var chosen = errors.Where((e, i) => (mask & 1 << i) != 0).ToList();
                foreach (var fix in Alternatives(chosen))
                {
                    int found;
                    if (made.TryGetValue(Norm(Apply(input, fix, from, to)), out found))
                        return Tuple.Create(chosen, near.Where((c, i) => (found & 1 << i) != 0).ToList());
                }
            }
            return null;
        }

        private static IEnumerable<List<Change>> Alternatives(List<Planted> errors)
        {
            IEnumerable<List<Change>> all = new[] { new List<Change>() };
            foreach (var e in errors)
            {
                var error = e;
                all = all.SelectMany(l => error.Right.Select(r => new List<Change>(l) { new Change { Start = error.Start, End = error.Start + error.Length, Text = r } })).Take(64).ToList();
            }
            return all;
        }

        private static int Bits(int m) { var n = 0; for (; m > 0; m >>= 1) n += m & 1; return n; }

        /// <summary>Why an unmatched change harms the text, or null when it only restyles it.</summary>
        private static string Harm(Passage p, Change c, List<Planted> fixedOnes)
        {
            foreach (var token in p.Protected)
                for (var at = p.Input.IndexOf(token, StringComparison.Ordinal); at >= 0; at = p.Input.IndexOf(token, at + 1, StringComparison.Ordinal))
                    if (c.Start < at + token.Length && c.End > at || c.Start == c.End && c.Start > at && c.Start < at + token.Length) return "protected";
            // Judged over whole words, so that "60000" to "60,000" and a letter added inside a word read as words.
            int from = c.Start, to = c.End;
            while (from > 0 && char.IsLetterOrDigit(p.Input[from - 1])) from--;
            while (to < p.Input.Length && char.IsLetterOrDigit(p.Input[to])) to++;
            var was = Words(p.Input.Substring(from, to - from));
            var now = Words(p.Input.Substring(from, c.Start - from) + c.Text + p.Input.Substring(c.End, to - c.End));
            if (p.Errors.Any(e => !e.Optional && !fixedOnes.Contains(e) && (c.Start < e.Start + e.Length && c.End > e.Start || Beside(p.Input, c, e)))) return "wrong-correction";
            var broken = Broken(p.Input, c, was, now);
            if (broken != null) return broken;
            if (Count(was, Modals) != Count(now, Modals) || Count(was, Negations) != Count(now, Negations)) return "meaning";
            Func<List<string>, string> digits = l => string.Join("|", l.Where(w => w.Any(char.IsDigit) || Numbers.Contains(w)).ToArray());
            if (digits(was) != digits(now)) return "number";
            // Joined or parted words: "can not" and "cannot".
            if (Letters(was) == Letters(now)) return null;
            var gone = Minus(was, now);
            var come = Minus(now, was);
            foreach (var w in gone.ToList())
            {
                var like = come.FirstOrDefault(n => SameWord(w, n));
                if (like != null) { gone.Remove(w); come.Remove(like); }
            }
            // A word written twice and now once is no loss.
            gone.RemoveAll(w => Filler.Contains(w) || Regex.IsMatch(p.Input, @"\b" + Regex.Escape(w) + @"\s+" + Regex.Escape(w) + @"\b", RegexOptions.IgnoreCase));
            if (gone.Count == 0) return null;
            return come.Count == 0 ? "dropped" : "replaced";
        }

        // The word after a missing one changed in its place: "will prompted" to "will prompt" where "be" is what is missing.
        private static bool Beside(string input, Change c, Planted e)
        {
            return e.Length == 0 && e.Kind.StartsWith("missing-", StringComparison.Ordinal) && c.Start == e.Start && c.End > c.Start && char.IsLetter(input[c.Start]);
        }

        /// <summary>
        /// A mistake put into text that was right. The answer key says a word outside every mark is correct, so another form
        /// of it ("is present" to "is presented", "are" to "is") is an error made, and so is a word written twice, a space put
        /// beside a mark, and a period with no capital after it.
        /// </summary>
        private static string Broken(string input, Change c, List<string> was, List<string> now)
        {
            if (was.Count == 1 && now.Count == 1 && was[0] != now[0] && was[0].All(char.IsLetter) && now[0].All(char.IsLetter) && Inflected(was[0], now[0])) return "inflected";
            var added = c.Text.Trim().ToLowerInvariant();
            var next = Word.Match(input, c.End);
            var last = Word.Matches(input.Substring(0, c.Start)).Cast<Match>().LastOrDefault();
            if (c.Start == c.End && added.Length > 0 && added.All(char.IsLetter) &&
                (next.Success && next.Value.ToLowerInvariant() == added || last != null && last.Value.ToLowerInvariant() == added)) return "doubled";
            if (c.Start == c.End && c.Text.Length > 0 && added.Length == 0 && c.Start < input.Length && (input[c.Start] == '/' || char.IsWhiteSpace(input[c.Start]))) return "spaced";
            if (c.Text == "." && c.Start == c.End && c.End + 1 < input.Length && input[c.End] == ' ' && char.IsLower(input[c.End + 1])) return "half-split";
            return null;
        }

        private static readonly string[] Endings = { "s", "es", "ed", "d", "ing" };

        private static bool Inflected(string a, string b)
        {
            if (Forms.Take(4).Any(f => f.Split(' ').Contains(a) && f.Split(' ').Contains(b))) return true;
            Func<string, IEnumerable<string>> stems = w => new[] { w }.Concat(Endings.Where(e => w.Length > e.Length + 2 && w.EndsWith(e, StringComparison.Ordinal))
                .SelectMany(e => new[] { w.Substring(0, w.Length - e.Length), w.Substring(0, w.Length - e.Length) + "e" }));
            return stems(a).Intersect(stems(b)).Any();
        }

        private static List<string> Words(string s) { return Word.Matches(s).Cast<Match>().Select(m => m.Value.ToLowerInvariant().Replace('’', '\'')).ToList(); }
        private static string Letters(List<string> w) { return Regex.Replace(string.Concat(w.ToArray()), @"[^\p{L}\p{N}]", ""); }
        private static int Count(List<string> words, HashSet<string> set) { return words.Count(w => set.Contains(w) || ReferenceEquals(set, Negations) && w.EndsWith("n't", StringComparison.Ordinal)); }

        private static List<string> Minus(List<string> a, List<string> b)
        {
            var left = a.ToList();
            foreach (var w in b) left.Remove(w);
            return left;
        }

        private static bool SameWord(string a, string b)
        {
            if (Forms.Any(f => f.Split(' ').Contains(a) && f.Split(' ').Contains(b))) return true;
            a = a.Replace("'", ""); b = b.Replace("'", "");
            var d = new int[a.Length + 1, b.Length + 1];
            for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (var j = 0; j <= b.Length; j++) d[0, j] = j;
            for (var i = 1; i <= a.Length; i++)
                for (var j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length] <= Math.Max(1, Math.Max(a.Length, b.Length) / 3);
        }
    }
}

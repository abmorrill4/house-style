using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FlareAI.Core.Editing;

namespace FlareAI.Core.Actions
{
    /// <summary>What kind of change one change is: an article added, a comma, a capital, a spelling.</summary>
    internal static class GrammarEdit
    {
        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]+(?:['’.][\p{L}\p{N}]+)*");
        private static readonly HashSet<string> Articles = new HashSet<string> { "a", "an", "the" };
        // Words after which an "s" put on or taken off counts a noun.
        private static readonly HashSet<string> Determiners = new HashSet<string>(
            "a an the this that these those each every one two three four five many several some all both few more other another its your their our no multiple various".Split(' '));
        private static readonly HashSet<string> Subjects = new HashSet<string> { "it", "you", "this", "they", "we", "there" };
        private static readonly string[] Numbers = { "is are", "was were", "has have", "does do", "am are" };

        public static string TypeOf(string text, TextChange c, ISpelling spelling)
        {
            int from = c.Start, to = c.End;
            while (from > 0 && char.IsLetterOrDigit(text[from - 1])) from--;
            while (to < text.Length && char.IsLetterOrDigit(text[to])) to++;
            var before = Words(text.Substring(0, from));
            return TypeOf(text.Substring(from, to - from), text.Substring(from, c.Start - from) + c.Text + text.Substring(c.End, to - c.End),
                      before.Count == 0 ? "" : before[before.Count - 1].ToLowerInvariant(), spelling);
        }

        /// <summary>The type of <paramref name="was"/> becoming <paramref name="now"/>, each a stretch of whole words and marks.</summary>
        public static string TypeOf(string was, string now, string previous, ISpelling spelling)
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
    }
}

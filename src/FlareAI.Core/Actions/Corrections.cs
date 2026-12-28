using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Actions
{
    /// <summary>What is known about the text a correction is made in.</summary>
    public sealed class CorrectionContext
    {
        private readonly HashSet<string> _words;
        private readonly Dictionary<string, int> _topic;
        private readonly HashSet<string> _glossary;

        /// <param name="words">Correctly spelled words: those of the bundled guide.</param>
        /// <param name="glossary">The glossary's terms, as they are written.</param>
        /// <param name="topic">The whole topic's text.</param>
        /// <param name="marked">The text being corrected is a link's or bold, so no word may be added or removed.</param>
        public CorrectionContext(IEnumerable<string> words = null, IEnumerable<string> glossary = null, string topic = null, bool marked = false)
        {
            _words = new HashSet<string>((words ?? new string[0]).Select(Corrections.Key), StringComparer.Ordinal);
            _glossary = new HashSet<string>((glossary ?? new string[0]).Where(g => !string.IsNullOrEmpty(g)), StringComparer.Ordinal);
            foreach (var term in _glossary)
                foreach (var w in Corrections.Tokens(term)) _words.Add(w.Key);
            _topic = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var w in Corrections.Tokens(topic ?? ""))
            {
                int n;
                _topic[w.Key] = (_topic.TryGetValue(w.Key, out n) ? n : 0) + 1;
            }
            Marked = marked;
        }

        private CorrectionContext(CorrectionContext from, bool marked)
        {
            _words = from._words; _topic = from._topic; _glossary = from._glossary; Marked = marked;
        }

        public bool Marked { get; private set; }

        public CorrectionContext For(bool marked) { return marked == Marked ? this : new CorrectionContext(this, marked); }

        internal bool IsGlossary(string word) { return _glossary.Contains(word); }

        /// <summary>
        /// Whether changing <paramref name="from"/> to <paramref name="to"/> looks like one real word swapped for another:
        /// the old word is one the guide uses, or both are written elsewhere.
        /// </summary>
        internal bool RealWord(string from, string to)
        {
            if (Listed(from)) return true;
            return Elsewhere(from) && _topic.ContainsKey(to);
        }

        private bool Listed(string key) { return Corrections.Bases(key).Any(_words.Contains); }

        /// <summary>The topic has the word once more than the place being corrected.</summary>
        private bool Elsewhere(string key) { int n; return _topic.TryGetValue(key, out n) && n > 1; }
    }

    /// <summary>
    /// The kinds of change Fix Grammar may make. Anything else is the writer's to make: punctuation and spacing, capitals,
    /// a spelling mistake, another form of the same word, a doubled word, a missing article.
    /// </summary>
    public static class Corrections
    {
        internal struct Token
        {
            public string Raw;
            public string Key;
        }

        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]+(?:[.,:]\d+)*(?:['’‘ʼ`]\p{L}+)*", RegexOptions.Compiled);
        private const string Symbols = "<>=+*^~$€£¥%°×÷±−";
        private const string Marks = ",;:()[]{}\"“”—–";

        private static readonly string[][] Forms =
        {
            new[] { "am", "is", "are", "was", "were", "be", "been", "being" }, new[] { "has", "have", "had" }, new[] { "do", "does", "did" },
            new[] { "a", "an" }, new[] { "this", "these" }, new[] { "that", "those" }, new[] { "who", "whom" },
            new[] { "their", "there", "theyre" }, new[] { "you", "your", "youre" }, new[] { "then", "than" }, new[] { "to", "too" },
            new[] { "affect", "effect" }, new[] { "its", "it" }, new[] { "go", "goes", "went", "gone" }, new[] { "see", "sees", "saw", "seen" },
            new[] { "write", "writes", "wrote", "written" }, new[] { "choose", "chooses", "chose", "chosen" },
            new[] { "send", "sends", "sent" }, new[] { "make", "makes", "made" }, new[] { "take", "takes", "took", "taken" },
            new[] { "give", "gives", "gave", "given" }, new[] { "get", "gets", "got", "gotten" }, new[] { "find", "finds", "found" },
        };

        private static readonly string[] Articles = { "a", "an", "the" };
        private static readonly string[] Opposites = { "un", "in", "im", "il", "ir", "dis", "non", "de", "mis", "anti" };

        internal static string Key(string word) { return Regex.Replace(word.ToLowerInvariant(), "['’‘ʼ`]", ""); }

        /// <summary>The words, contractions written out, so that "cant" and "can't" read as "can not".</summary>
        internal static List<Token> Tokens(string text)
        {
            var list = new List<Token>();
            // "1000" and "1,000" are one number.
            foreach (Match m in Word.Matches(Regex.Replace(text, @"(?<![\d,.])\d{1,3}(?:,\d{3})+(?![\d,])", g => g.Value.Replace(",", ""))))
                foreach (var part in MeaningGuard.WrittenOut(m.Value))
                    list.Add(new Token { Raw = m.Value, Key = Key(part) });
            return list;
        }

        /// <summary>The word and what it could be an ending added to: "changes" and "changed" share "change".</summary>
        internal static IEnumerable<string> Bases(string w)
        {
            yield return w;
            foreach (var end in new[] { "s", "es", "ed", "d", "ing" })
            {
                if (!w.EndsWith(end, StringComparison.Ordinal) || w.Length - end.Length < 3) continue;
                var stem = w.Substring(0, w.Length - end.Length);
                if (end == "d" && !stem.EndsWith("e", StringComparison.Ordinal)) continue;
                yield return stem;
                if (end == "ed" || end == "ing")
                {
                    yield return stem + "e";
                    if (stem.Length > 2 && stem[stem.Length - 1] == stem[stem.Length - 2]) yield return stem.Substring(0, stem.Length - 1);
                }
                if (stem.EndsWith("i", StringComparison.Ordinal)) yield return stem.Substring(0, stem.Length - 1) + "y";
            }
        }

        /// <summary>Why the change from <paramref name="before"/> to <paramref name="after"/> isn't a correction, or null when it is.</summary>
        internal static string Check(string before, string after, string lead, CorrectionContext context)
        {
            if (Symbolic(before) != Symbolic(after)) return lead + " changes a symbol. Edit it yourself if that is meant.";

            var a = Tokens(before);
            var b = Tokens(after);
            if ((long)a.Count * b.Count > Editing.WordDiff.MaxCells) return lead + " changes too much to check. Edit it yourself if that is meant.";
            foreach (var gap in Gaps(a, b))
            {
                if (Allowed(a, b, gap, context)) continue;
                var was = Quoted(a, gap[0], gap[1]);
                var now = Quoted(b, gap[2], gap[3]);
                var what = was.Length == 0 ? "adds \"" + now + "\"" : now.Length == 0 ? "removes \"" + was + "\"" : "replaces \"" + was + "\" with \"" + now + "\"";
                return lead + " " + what + ". Edit it yourself if that is meant.";
            }
            return null;
        }

        /// <summary>The words taken out in one place and put in at another: they were moved.</summary>
        internal static HashSet<string> Moved(string before, string after)
        {
            var a = Tokens(before);
            var b = Tokens(after);
            var gone = new HashSet<string>(StringComparer.Ordinal);
            var come = new HashSet<string>(StringComparer.Ordinal);
            if ((long)a.Count * b.Count <= Editing.WordDiff.MaxCells)
                foreach (var gap in Gaps(a, b))
                {
                    if (gap[2] == gap[3]) for (var i = gap[0]; i < gap[1]; i++) gone.Add(a[i].Key);
                    if (gap[0] == gap[1]) for (var j = gap[2]; j < gap[3]; j++) come.Add(b[j].Key);
                }
            gone.IntersectWith(come);
            return gone;
        }

        /// <summary>The punctuation that comes in pairs or sets off a clause, counted after minus before.</summary>
        internal static Dictionary<char, int> MarkChanges(string before, string after)
        {
            var d = new Dictionary<char, int>();
            foreach (var c in after) if (Marks.IndexOf(c) >= 0) d[c] = (d.ContainsKey(c) ? d[c] : 0) + 1;
            foreach (var c in before) if (Marks.IndexOf(c) >= 0) d[c] = (d.ContainsKey(c) ? d[c] : 0) - 1;
            foreach (var k in d.Where(kv => kv.Value == 0).Select(kv => kv.Key).ToList()) d.Remove(k);
            return d;
        }

        /// <summary>The mark and the one that closes or opens it.</summary>
        internal static string WithPartner(char mark)
        {
            foreach (var pair in new[] { "()", "[]", "{}", "“”" })
                if (pair.IndexOf(mark) >= 0) return pair;
            return mark.ToString();
        }

        /// <summary>The brackets and quotes left without their other half.</summary>
        internal static string Unpaired(string text)
        {
            var odd = "";
            foreach (var pair in new[] { "()", "[]", "{}", "“”" })
                if (text.Count(c => c == pair[0]) != text.Count(c => c == pair[1])) odd += pair;
            if (text.Count(c => c == '"') % 2 != 0) odd += "\"";
            return odd;
        }

        private static string Symbolic(string text)
        {
            // A hyphen before a number that doesn't follow one is a sign.
            var signs = Regex.Matches(text, @"(?<![\w)])-(?=\d)").Count;
            return new string(text.Where(c => Symbols.IndexOf(c) >= 0).ToArray()) + "|" + signs;
        }

        private static string Quoted(List<Token> words, int from, int to)
        {
            var said = new List<string>();
            var last = -1;
            for (var i = from; i < to; i++)
            {
                if (last >= 0 && words[i].Raw == words[last].Raw && words[i].Key != words[last].Key) continue;   // one contraction
                said.Add(words[i].Raw);
                last = i;
            }
            var text = string.Join(" ", said.ToArray());
            return text.Length > 40 ? text.Substring(0, 37) + "…" : text;
        }

        /// <summary>The stretches [a from, a to, b from, b to] between the words both texts have, in order.</summary>
        private static List<int[]> Gaps(List<Token> a, List<Token> b)
        {
            return Editing.WordDiff.Chunks(a.Select(t => t.Key).ToList(), b.Select(t => t.Key).ToList());
        }

        /// <summary>Every word of the stretch is accounted for by one of the kinds of correction.</summary>
        private static bool Allowed(List<Token> a, List<Token> b, int[] gap, CorrectionContext context)
        {
            int n = gap[1] - gap[0], m = gap[3] - gap[2];
            var done = new bool[n + 1, m + 1];
            done[0, 0] = true;
            for (var i = 0; i <= n; i++)
                for (var j = 0; j <= m; j++)
                {
                    if (!done[i, j]) continue;
                    int x = gap[0] + i, y = gap[2] + j;
                    if (i < n && j < m && SameWord(a, x, b[y], context)) done[i + 1, j + 1] = true;
                    // The same letters split or joined: "e-mail" and "email", "alot" and "a lot".
                    if (i < n && j + 1 < m && a[x].Key == b[y].Key + b[y + 1].Key) done[i + 1, j + 2] = true;
                    if (i + 1 < n && j < m && a[x].Key + a[x + 1].Key == b[y].Key) done[i + 2, j + 1] = true;
                    if (context.Marked) continue;
                    if (j < m && Articles.Contains(b[y].Key)) done[i, j + 1] = true;
                    if (i < n && (x > 0 && a[x - 1].Key == a[x].Key || x + 1 < a.Count && a[x + 1].Key == a[x].Key)) done[i + 1, j] = true;
                }
            return done[n, m];
        }

        private static bool SameWord(List<Token> a, int at, Token to, CorrectionContext context)
        {
            var from = a[at];
            string x = from.Key, y = to.Key;
            if (x == y) return true;
            if (x.Any(char.IsDigit) || y.Any(char.IsDigit)) return false;
            if (Opposites.Any(p => y == p + x || x == p + y)) return false;
            if (Forms.Any(f => f.Contains(x) && f.Contains(y))) return true;
            if (Bases(x).Intersect(Bases(y)).Any()) return true;

            // A spelling mistake. An acronym or a unit one letter off is another one.
            if (from.Raw.Count(char.IsUpper) > 1 || to.Raw.Count(char.IsUpper) > 1) return false;
            if (at > 0 && a[at - 1].Key.Any(char.IsDigit) && x.Length < 5) return false;
            var distance = RunText.Distance(x, y);
            var close = distance <= 2 && distance * 3 <= Math.Max(x.Length, y.Length) ||
                        distance == 1 && x.Length == y.Length && x.OrderBy(c => c).SequenceEqual(y.OrderBy(c => c));
            if (!close) return false;
            return context.IsGlossary(to.Raw) || !context.RealWord(x, y);
        }
    }
}

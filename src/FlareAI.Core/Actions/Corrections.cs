using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Actions
{
    /// <summary>What is known about the text a correction is made in.</summary>
    public sealed class CorrectionContext
    {
        private readonly HashSet<string> _words;
        private readonly Dictionary<string, int> _topic;
        private readonly HashSet<string> _glossary;

        private readonly ISpelling _spelling;
        private readonly string _language;

        /// <param name="words">Words known to be spelled correctly, those of the bundled guide, for when there is no dictionary.</param>
        /// <param name="glossary">The glossary's terms, as they are written.</param>
        /// <param name="topic">The whole topic's text, also for when there is no dictionary.</param>
        /// <param name="marked">The text being corrected is a link's or bold, so no word may be added or removed.</param>
        /// <param name="language">The topic's language; en-US when it names none.</param>
        public CorrectionContext(IEnumerable<string> words = null, IEnumerable<string> glossary = null, string topic = null, bool marked = false,
                                 ISpelling spelling = null, string language = null)
        {
            _words = new HashSet<string>((words ?? new string[0]).Select(Corrections.Key), StringComparer.Ordinal);
            foreach (var term in glossary ?? new string[0])
                foreach (var w in Corrections.Tokens(term ?? "")) _words.Add(w.Key);
            _glossary = new HashSet<string>((glossary ?? new string[0]).SelectMany(g => Corrections.Tokens(g ?? "")).Select(w => w.Key), StringComparer.Ordinal);
            _topic = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var w in Corrections.Tokens(topic ?? ""))
            {
                int n;
                _topic[w.Key] = (_topic.TryGetValue(w.Key, out n) ? n : 0) + 1;
            }
            Marked = marked;
            _spelling = spelling;
            _language = string.IsNullOrEmpty(language) ? "en-US" : language;
        }

        private CorrectionContext(CorrectionContext from, bool marked)
        {
            _words = from._words; _topic = from._topic; _glossary = from._glossary; _spelling = from._spelling; _language = from._language;
            Marked = marked;
        }

        public bool Marked { get; private set; }

        public CorrectionContext For(bool marked) { return marked == Marked ? this : new CorrectionContext(this, marked); }

        /// <summary>A correctly spelled word, or one of the glossary's.</summary>
        internal bool Correct(Corrections.Token word)
        {
            return _glossary.Contains(word.Key) || (Dictionary(word) ?? Listed(word.Key));
        }

        /// <summary>
        /// Whether changing <paramref name="from"/> to <paramref name="to"/> swaps one real word for another. Without a
        /// dictionary, the old word is one the guide uses, or both are written elsewhere.
        /// </summary>
        internal bool RealWord(Corrections.Token from, Corrections.Token to)
        {
            if (_glossary.Contains(from.Key)) return true;
            return Dictionary(from) ?? (Listed(from.Key) || Elsewhere(from.Key) && _topic.ContainsKey(to.Key));
        }

        private bool? Dictionary(Corrections.Token word)
        {
            if (_spelling == null) return null;
            // As written, so that capitals and apostrophes count; a part of a contraction by itself.
            return _spelling.IsWord(Corrections.Key(word.Raw) == word.Key ? word.Raw : word.Key, _language);
        }

        private bool Listed(string key) { return Corrections.Bases(key).Any(_words.Contains); }

        /// <summary>The topic has the word once more than the place being corrected.</summary>
        private bool Elsewhere(string key) { int n; return _topic.TryGetValue(key, out n) && n > 1; }
    }

    /// <summary>
    /// The kinds of change Fix Grammar may make. Anything else is the writer's to make: punctuation and spacing, capitals,
    /// a spelling mistake, agreement and another form of the same word, words that are easy to confuse, a doubled word, a
    /// missing a, an, the, to, of or that.
    /// </summary>
    public static class Corrections
    {
        internal struct Token
        {
            public string Raw;
            public string Key;
            /// <summary>Set apart from the word before by something other than a hyphen.</summary>
            public bool Apart;
        }

        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]+(?:[.,:]\d+)*(?:['’‘ʼ`]\p{L}+)*", RegexOptions.Compiled);
        private const string Symbols = "<>=+*^~$€£¥%°×÷±−";
        private const string Marks = ",;:()[]{}\"“”—–";

        // Number agreement. A change of tense is a change of meaning, so is/was and have/had are not here.
        private static readonly string[][] Agreement =
        {
            new[] { "am", "is", "are" }, new[] { "was", "were" }, new[] { "has", "have" }, new[] { "do", "does" }, new[] { "go", "goes" },
            new[] { "a", "an" }, new[] { "this", "these" }, new[] { "that", "those" }, new[] { "who", "whom" },
        };
        // Real words people write for one another, compounds that may be parted, "-ly" pairs that mean different things.
        private static readonly JObject Table = Load("correction-words.json");
        private static readonly string[][] Confused = Pairs("confused");
        private static readonly string[][] ConfusedWithEndings = Pairs("confusedWithEndings");
        private static readonly string[][] Splits = Table["splits"].Select(p => new[] { Key((string)p[0]), Key((string)p[1]) }).ToArray();
        private static readonly string[][] LyChangesMeaning = Pairs("lyChangesMeaning");
        private static readonly HashSet<string> HelpingWords = new HashSet<string>(Table["helpingWords"].Select(w => (string)w), StringComparer.Ordinal);
        private static readonly string[] Endings = { "", "s", "d", "ed", "ing" };

        private static readonly string[] Missable = { "a", "an", "the", "to", "of", "that" };
        private static readonly string[] Opposites = { "un", "in", "im", "il", "ir", "dis", "non", "de", "mis", "anti" };

        private static JObject Load(string name)
        {
            using (var stream = typeof(Corrections).Assembly.GetManifestResourceStream("FlareAI.Core.Actions." + name))
            using (var reader = new StreamReader(stream))
                return JObject.Parse(reader.ReadToEnd());
        }

        private static string[][] Pairs(string name) { return Table[name].Select(p => p.Select(w => Key((string)w)).ToArray()).ToArray(); }

        private static bool Listed(string[][] pairs, string x, string y) { return pairs.Any(p => p[0] == x && p[1] == y || p[0] == y && p[1] == x); }

        /// <summary>The pair with the same ending on both: "affects" and "effects", "losing" and "loosing".</summary>
        private static bool ListedWithEnding(string x, string y)
        {
            return ConfusedWithEndings.Any(p => Endings.Any(e => Listed(new[] { new[] { Ended(p[0], e), Ended(p[1], e) } }, x, y)));
        }

        private static string Ended(string word, string ending)
        {
            var e = word.EndsWith("e", StringComparison.Ordinal);
            if (ending == "ing" && e) return word.Substring(0, word.Length - 1) + ending;
            if (ending == "ed" && e || ending == "d" && !e) return word;
            return word + ending;
        }

        /// <summary>
        /// Whether the change puts a word in the past or takes it out, going by the ending. After a helping word the helper
        /// says when, so "is disable" to "is disabled" is the form being put right.
        /// </summary>
        private static bool ChangesTense(List<Token> a, int at, string x, string y)
        {
            bool was = Past(x, y), now = Past(y, x);
            if (was == now) return false;
            if (x.EndsWith("ing", StringComparison.Ordinal) || y.EndsWith("ing", StringComparison.Ordinal)) return true;
            var before = at - 1;
            while (before >= 0 && a[before].Key.EndsWith("ly", StringComparison.Ordinal)) before--;
            return before < 0 || !HelpingWords.Contains(a[before].Key);
        }

        /// <summary>The word is the other word, or its base, with "-ed" on it.</summary>
        private static bool Past(string word, string other)
        {
            if (!word.EndsWith("d", StringComparison.Ordinal)) return false;
            // Without "-s" and the rest, the two that share a base differ only by the past ending.
            var bases = Bases(word).Where(b => b != word);
            return bases.Intersect(Bases(other)).Any();
        }

        internal static string Key(string word) { return Regex.Replace(word.ToLowerInvariant(), "['’‘ʼ`]", ""); }

        /// <summary>The words, contractions written out, so that "cant" and "can't" read as "can not".</summary>
        internal static List<Token> Tokens(string text)
        {
            var list = new List<Token>();
            // "1000" and "1,000" are one number.
            var plain = Regex.Replace(text, @"(?<![\d,.])\d{1,3}(?:,\d{3})+(?![\d,])", g => g.Value.Replace(",", ""));
            var end = 0;
            foreach (Match m in Word.Matches(plain))
            {
                var apart = plain.Substring(end, m.Index - end) != "-";
                end = m.Index + m.Length;
                foreach (var part in MeaningGuard.WrittenOut(m.Value))
                {
                    list.Add(new Token { Raw = m.Value, Key = Key(part), Apart = apart });
                    apart = true;
                }
            }
            return list;
        }

        /// <summary>The word and what it could be an ending added to: "changes" and "changed" share "change".</summary>
        internal static IEnumerable<string> Bases(string w)
        {
            yield return w;
            // "simple" and "simply".
            if (w.Length > 4 && w.EndsWith("ly", StringComparison.Ordinal)) yield return w.Substring(0, w.Length - 1) + "e";
            foreach (var end in new[] { "s", "es", "ed", "d", "ing", "ly" })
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
                    // A space inside a word is a correction only when it parts two words run together.
                    if (i < n && j + 1 < m && a[x].Key == b[y].Key + b[y + 1].Key &&
                        (!b[y + 1].Apart || Splits.Any(p => p[0] == a[x].Key && p[1] == b[y].Key + " " + b[y + 1].Key) ||
                         !context.Correct(a[x]) && context.Correct(b[y]) && context.Correct(b[y + 1]))) done[i + 1, j + 2] = true;
                    if (i + 1 < n && j < m && a[x].Key + a[x + 1].Key == b[y].Key) done[i + 2, j + 1] = true;
                    if (context.Marked) continue;
                    if (j < m && Missable.Contains(b[y].Key)) done[i, j + 1] = true;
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
            if (Listed(Confused, x, y) || ListedWithEnding(x, y)) return true;
            if (Agreement.Any(f => f.Contains(x) && f.Contains(y))) return true;
            if (Listed(LyChangesMeaning, x, y)) return false;
            if (Bases(x).Intersect(Bases(y)).Any()) return !ChangesTense(a, at, x, y);

            // A spelling mistake. An acronym or a unit one letter off is another one.
            if (from.Raw.Count(char.IsUpper) > 1 || to.Raw.Count(char.IsUpper) > 1) return false;
            if (at > 0 && a[at - 1].Key.Any(char.IsDigit) && x.Length < 5) return false;
            var distance = RunText.Distance(x, y);
            var close = distance <= 2 && distance * 3 <= Math.Max(x.Length, y.Length) ||
                        distance == 1 && x.Length == y.Length && x.OrderBy(c => c).SequenceEqual(y.OrderBy(c => c));
            if (!close) return false;
            return !context.RealWord(from, to);
        }
    }
}

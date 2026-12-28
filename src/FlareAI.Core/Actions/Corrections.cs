using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Actions
{
    /// <summary>What is known about the text a correction is made in.</summary>
    public sealed class CorrectionContext
    {
        private readonly HashSet<string> _glossary;
        private readonly Dictionary<string, int> _topic;
        private readonly ISpelling _spelling;
        private readonly string _language;

        /// <param name="glossary">The glossary's terms, as they are written.</param>
        /// <param name="topic">The whole topic's text, variables filled in.</param>
        /// <param name="marked">The text being corrected is a link's or bold, so no word may be added or removed.</param>
        /// <param name="language">The topic's language; en-US when it names none.</param>
        public CorrectionContext(IEnumerable<string> glossary = null, string topic = null, bool marked = false,
                                 ISpelling spelling = null, string language = null)
        {
            _glossary = new HashSet<string>((glossary ?? new string[0]).SelectMany(g => Corrections.Tokens(g ?? "")).Select(w => w.Key), StringComparer.Ordinal);
            _topic = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var w in Corrections.Tokens(topic ?? ""))
            {
                int n;
                _topic[w.Raw] = (_topic.TryGetValue(w.Raw, out n) ? n : 0) + 1;
            }
            Marked = marked;
            _spelling = spelling;
            _language = string.IsNullOrEmpty(language) ? "en-US" : language;
            HasDictionary = _spelling != null && _spelling.IsWord("the", _language) != null;
        }

        private CorrectionContext(CorrectionContext from, bool marked)
        {
            _glossary = from._glossary; _topic = from._topic; _spelling = from._spelling; _language = from._language;
            HasDictionary = from.HasDictionary;
            Marked = marked;
        }

        public bool Marked { get; private set; }

        /// <summary>There is a spelling dictionary for the topic's language.</summary>
        public bool HasDictionary { get; private set; }

        public CorrectionContext For(bool marked) { return marked == Marked ? this : new CorrectionContext(this, marked); }

        /// <summary>A correctly spelled word, or one of the glossary's. Without a dictionary only the glossary's are known.</summary>
        internal bool Correct(Corrections.Token word)
        {
            if (_glossary.Contains(word.Key)) return true;
            return HasDictionary && _spelling.IsWord(AsWritten(word), _language) == true;
        }

        /// <summary>
        /// Whether the misspelled <paramref name="from"/> may be written <paramref name="to"/>: the dictionary offers it, and
        /// <paramref name="from"/> isn't a name.
        /// </summary>
        internal bool Misspelling(Corrections.Token from, Corrections.Token to)
        {
            if (!HasDictionary || Correct(from) || !Correct(to)) return false;
            var capital = char.IsUpper(from.Raw[0]);
            int used;
            if (from.Identifier || capital && !from.Start || _topic.TryGetValue(from.Raw, out used) && used > 1) return false;

            var offered = _spelling.Suggest(AsWritten(from), _language).Select(s => Corrections.Key(s.TrimEnd('.'))).ToList();
            var rank = offered.IndexOf(to.Key);
            if (rank < 0) return false;
            // A capitalized or short unknown word may well be a name ("Entra", "etcd"), so only the obvious fix is made.
            if (capital && rank > 0) return false;
            return from.Key.Length > 4 || rank == 0 && SlipOfTheKeys(from.Key, to.Key);
        }

        /// <summary>Two letters swapped, or one left out or typed extra: "teh", "adn", "fo".</summary>
        private static bool SlipOfTheKeys(string x, string y)
        {
            if (RunText.Distance(x, y) != 1) return false;
            return x.Length != y.Length || x.OrderBy(c => c).SequenceEqual(y.OrderBy(c => c));
        }

        // As written, so that apostrophes count; a part of a contraction by itself.
        private static string AsWritten(Corrections.Token word) { return Corrections.Key(word.Raw) == word.Key ? word.Raw : word.Key; }
    }

    /// <summary>
    /// The kinds of change Fix Grammar may make. Anything else is the writer's to make: punctuation and spacing, a capital,
    /// a spelling mistake, number agreement, words that are easy to confuse, a doubled word, a missing a, an, the, to, of
    /// or that.
    /// </summary>
    public static class Corrections
    {
        internal struct Token
        {
            public string Raw;
            public string Key;
            /// <summary>Set apart from the word before by something other than a hyphen.</summary>
            public bool Apart;
            /// <summary>Part of a path, a code name, an acronym or a number: digits, "_", "/", an inner dot or capital.</summary>
            public bool Identifier;
            /// <summary>The first word of a sentence.</summary>
            public bool Start;
        }

        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]+(?:[.,:]\d+)*(?:['’‘ʼ`]\p{L}+)*", RegexOptions.Compiled);
        private const string Symbols = "<>=+*^~$€£¥%°×÷±−";
        private const string Marks = ",;:()[]{}\"“”—–";

        private static readonly string[][] Agreement =
        {
            new[] { "is", "are" }, new[] { "was", "were" }, new[] { "has", "have" }, new[] { "do", "does" },
            new[] { "a", "an" }, new[] { "this", "these" }, new[] { "that", "those" },
        };
        // Real words people write for one another, compounds that may be parted, words whose "-s" form is another word.
        private static readonly JObject Table = Load("correction-words.json");
        private static readonly string[][] Confused = Pairs("confused");
        private static readonly string[][] ConfusedOneWay = Pairs("confusedOneWay");
        private static readonly string[][] ConfusedWithEndings = Pairs("confusedWithEndings");
        private static readonly string[][] Splits = Table["splits"].Select(p => new[] { Key((string)p[0]), Key((string)p[1]) }).ToArray();
        private static readonly HashSet<string> NotPlurals = new HashSet<string>(Table["notPlurals"].Select(w => (string)w), StringComparer.Ordinal);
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

        /// <summary>One word is the plural of the other, spelled exactly by the rules.</summary>
        private static bool Plural(string x, string y)
        {
            var one = x.Length < y.Length ? x : y;
            var many = x.Length < y.Length ? y : x;
            if (one.Length < 2 || NotPlurals.Contains(one)) return false;
            if (many == one + "s") return true;
            if (many == one + "es") return Regex.IsMatch(one, "(?:s|x|z|ch|sh)$");
            return Regex.IsMatch(one, "[b-df-hj-np-tv-z]y$") && many == one.Substring(0, one.Length - 1) + "ies";
        }

        internal static string Key(string word) { return Regex.Replace(word.ToLowerInvariant(), "['’‘ʼ`]", ""); }

        /// <summary>The text with "1,000" written "1000", which is the same number.</summary>
        private static string Plain(string text)
        {
            return Regex.Replace(text, @"(?<![\d,.])\d{1,3}(?:,\d{3})+(?![\d,])", g => g.Value.Replace(",", ""));
        }

        /// <summary>The words, contractions written out, so that "cant" and "can't" read as "can not".</summary>
        internal static List<Token> Tokens(string text)
        {
            var list = new List<Token>();
            var plain = Plain(text);
            var end = 0;
            foreach (Match m in Word.Matches(plain))
            {
                var apart = plain.Substring(end, m.Index - end) != "-";
                end = m.Index + m.Length;
                var identifier = IsIdentifier(plain, m.Index, m.Length);
                var start = StartsSentence(plain, m.Index);
                foreach (var part in MeaningGuard.WrittenOut(m.Value))
                {
                    list.Add(new Token { Raw = m.Value, Key = Key(part), Apart = apart, Identifier = identifier, Start = start });
                    apart = true;
                    start = false;
                }
            }
            return list;
        }

        /// <summary>Whether what is typed around the word, up to the spaces, is a path, a name in code, an acronym or an option.</summary>
        private static bool IsIdentifier(string text, int at, int length)
        {
            int from = at, to = at + length;
            while (from > 0 && !char.IsWhiteSpace(text[from - 1])) from--;
            while (to < text.Length && !char.IsWhiteSpace(text[to])) to++;
            var chunk = text.Substring(from, to - from).TrimStart('(', '[', '{', '"', '\'', '“', '‘').TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}', '"', '\'', '”', '’', '…');
            if (chunk.Length == 0) return false;
            return chunk[0] == '-' || chunk.Any(ch => char.IsDigit(ch) || ch == '_' || ch == '/' || ch == '\\') ||
                   chunk.Trim('.').Contains(".") || chunk[0] == '.' || Regex.IsMatch(chunk, @"\p{L}\p{Lu}");
        }

        private static bool StartsSentence(string text, int at)
        {
            var i = at - 1;
            while (i >= 0 && (char.IsWhiteSpace(text[i]) || "([{\"'“‘".IndexOf(text[i]) >= 0)) i--;
            // Text that opens with a space carries on from what is before it.
            if (i < 0) return text.Length == 0 || !char.IsWhiteSpace(text[0]);
            return ".!?".IndexOf(text[i]) >= 0;
        }

        /// <summary>Why the change from <paramref name="before"/> to <paramref name="after"/> isn't a correction, or null when it is.</summary>
        internal static string Check(string before, string after, string lead, CorrectionContext context)
        {
            if (Symbolic(before) != Symbolic(after)) return lead + " changes a symbol. Edit it yourself if that is meant.";

            var a = Tokens(before);
            var b = Tokens(after);
            if ((long)a.Count * b.Count > Editing.WordDiff.MaxCells) return lead + " changes too much to check. Edit it yourself if that is meant.";
            var gaps = Gaps(a, b);
            var capitals = Capitals(a, b, gaps, context);
            if (capitals != null) return lead + " changes the capitals in \"" + capitals + "\". Edit it yourself if that is meant.";
            foreach (var gap in gaps)
            {
                if (Allowed(a, b, gap, context)) continue;
                var was = Quoted(a, gap[0], gap[1]);
                var now = Quoted(b, gap[2], gap[3]);
                var what = was.Length == 0 ? "adds \"" + now + "\"" : now.Length == 0 ? "removes \"" + was + "\"" : "replaces \"" + was + "\" with \"" + now + "\"";
                return lead + " " + what + ". Edit it yourself if that is meant.";
            }
            return null;
        }

        /// <summary>The first word whose capitals the change may not touch, as it was written, or null.</summary>
        private static string Capitals(List<Token> a, List<Token> b, List<int[]> gaps, CorrectionContext context)
        {
            int i = 0, j = 0;
            foreach (var gap in gaps.Concat(new[] { new[] { a.Count, a.Count, b.Count, b.Count } }))
            {
                for (; i < gap[0] && j < gap[2]; i++, j++)
                    if (!CapitalsAllowed(a, i, b[j], context)) return a[i].Raw;
                i = gap[1];
                j = gap[3];
            }
            return null;
        }

        private static bool CapitalsAllowed(List<Token> a, int at, Token to, CorrectionContext context)
        {
            var was = Regex.Replace(a[at].Raw, "['’‘ʼ`]", "");
            var now = Regex.Replace(to.Raw, "['’‘ʼ`]", "");
            if (was == now || !string.Equals(was, now, StringComparison.OrdinalIgnoreCase)) return true;
            // One capital at the front, gained or lost. Names in code, acronyms and units stay as they are.
            if (a[at].Identifier || now.Count(char.IsUpper) > 1 || was.Substring(1) != now.Substring(1)) return false;
            if (at > 0 && a[at - 1].Key.Any(char.IsDigit) || at + 1 < a.Count && a[at + 1].Key.Any(char.IsDigit)) return false;
            if (!to.Start && was.Length <= 3) return false;
            if (char.IsUpper(now[0])) return true;
            return !to.Start && context.Correct(new Token { Raw = now, Key = Key(now) });
        }

        /// <summary>The marks taken from one place in a sentence and put in at another, so what they set off has changed.</summary>
        internal static List<char> MovedMarks(string before, string after)
        {
            var a = Tokens(before);
            var b = Tokens(after);
            var moved = new List<char>();
            if ((long)a.Count * b.Count > Editing.WordDiff.MaxCells) return moved;
            // For each boundary between the words after, the one it is in the words before.
            var map = new int[b.Count + 1];
            int i = 0, j = 0;
            foreach (var gap in Gaps(a, b).Concat(new[] { new[] { a.Count, a.Count, b.Count, b.Count } }))
            {
                for (; j < gap[2]; i++, j++) map[j + 1] = i + 1;
                for (var k = gap[2] + 1; k <= gap[3]; k++) map[k] = k == gap[3] ? gap[1] : gap[0];
                i = gap[1];
                j = gap[3];
            }
            var was = MarksAt(Plain(before));
            var now = MarksAt(Plain(after)).Select(m => Tuple.Create(m.Item1, map[m.Item2], 0)).ToList();
            var sentence = SentenceOfBoundaries(Plain(before));
            foreach (var mark in was.Select(m => m.Item1).Distinct())
            {
                var from = was.Where(m => m.Item1 == mark).Select(m => m.Item2).ToList();
                var to = now.Where(m => m.Item1 == mark).Select(m => m.Item2).ToList();
                foreach (var same in from.ToList()) if (to.Remove(same)) from.Remove(same);
                if (from.Any(f => to.Any(t => sentence[Math.Min(f, a.Count)] == sentence[Math.Min(t, a.Count)]))) moved.Add(mark);
            }
            return moved;
        }

        /// <summary>Each mark with the number of words before it.</summary>
        private static List<Tuple<char, int, int>> MarksAt(string plain)
        {
            var words = Word.Matches(plain).Cast<Match>().SelectMany(m => MeaningGuard.WrittenOut(m.Value).Select(p => m.Index)).ToList();
            return plain.Select((c, at) => Tuple.Create(c, words.Count(w => w < at), at)).Where(m => Marks.IndexOf(m.Item1) >= 0).ToList();
        }

        /// <summary>Which sentence each boundary between words is in: that of the word before it.</summary>
        private static int[] SentenceOfBoundaries(string plain)
        {
            var list = new List<int> { 0 };
            var sentence = 0;
            var end = 0;
            foreach (Match m in Word.Matches(plain))
            {
                if (Regex.IsMatch(plain.Substring(end, m.Index - end), @"[.!?](\s|$)")) sentence++;
                end = m.Index + m.Length;
                foreach (var part in MeaningGuard.WrittenOut(m.Value)) list.Add(sentence);
            }
            return list.ToArray();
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
            if (x.Any(char.IsDigit) || y.Any(char.IsDigit) || from.Identifier) return false;
            if (Listed(Confused, x, y) || ListedWithEnding(x, y) || ConfusedOneWay.Any(p => p[0] == x && p[1] == y)) return true;
            // Without a dictionary nothing else can be told apart: "hash" and "bash".
            if (!context.HasDictionary) return false;
            if (context.Correct(to) && (Agreement.Any(f => f.Contains(x) && f.Contains(y)) || Plural(x, y))) return true;
            if (Opposites.Any(p => y == p + x || x == p + y)) return false;
            // A unit one letter off is another one.
            if (at > 0 && a[at - 1].Key.Any(char.IsDigit) && x.Length < 5) return false;
            return context.Misspelling(from, to);
        }
    }
}

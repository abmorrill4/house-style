using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FlareAI.Core.Style;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Actions
{
    /// <summary>What is known about the text a correction is made in.</summary>
    public sealed class CorrectionContext
    {
        private readonly HashSet<string> _glossary;
        private readonly List<Corrections.Token> _topic;
        private readonly ISpelling _spelling;
        private readonly string _language;

        /// <param name="glossary">The glossary's terms, as they are written.</param>
        /// <param name="topic">The whole topic's text, variables filled in, lines parted by U+2029.</param>
        /// <param name="marked">The text being corrected is a link's or bold, so no word may be added or removed.</param>
        /// <param name="language">The topic's language; en-US when it names none.</param>
        public CorrectionContext(IEnumerable<string> glossary = null, string topic = null, bool marked = false,
                                 ISpelling spelling = null, string language = null)
        {
            _glossary = new HashSet<string>((glossary ?? new string[0]).SelectMany(g => Corrections.Tokens(g ?? "")).Select(w => w.Key), StringComparer.Ordinal);
            _topic = Corrections.Tokens(topic ?? "");
            Marked = marked;
            AtBlockEnd = true;
            Bold = new HashSet<string>(StringComparer.Ordinal);
            _spelling = spelling;
            _language = string.IsNullOrEmpty(language) ? "en-US" : language;
            HasDictionary = _spelling != null && _spelling.IsWord("the", _language) != null;
        }

        /// <summary>The topic's language.</summary>
        internal string Language { get { return _language; } }

        internal ISpelling Spelling { get { return _spelling; } }

        public bool Marked { get; private set; }

        /// <summary>The text ends its paragraph, so the sentence's closing mark may be added to it.</summary>
        public bool AtBlockEnd { get; private set; }

        /// <summary>The words the topic has in bold, as written.</summary>
        public ICollection<string> Bold { get; set; }

        /// <summary>Whether another file of the project writes the word; null when there is no project.</summary>
        public Func<string, bool> InProject { get; set; }

        /// <summary>There is a spelling dictionary for the topic's language.</summary>
        public bool HasDictionary { get; private set; }

        public CorrectionContext For(bool marked, bool atBlockEnd = true)
        {
            var copy = (CorrectionContext)MemberwiseClone();
            copy.Marked = marked;
            copy.AtBlockEnd = atBlockEnd;
            return copy;
        }

        /// <summary>A correctly spelled word, or one of the glossary's. Without a dictionary only the glossary's are known.</summary>
        internal bool Correct(Corrections.Token word)
        {
            if (_glossary.Contains(word.Key)) return true;
            return HasDictionary && _spelling.IsWord(AsWritten(word), _language) == true;
        }

        /// <summary>The topic writes the word this way in the middle of a sentence, or in bold.</summary>
        internal bool Writes(string word) { return Bold.Contains(word) || _topic.Any(t => !t.Start && t.Raw == word); }

        /// <summary>The topic writes the word this way anywhere.</summary>
        internal bool WritesAnywhere(string word) { return Bold.Contains(word) || _topic.Any(t => t.Raw == word); }

        /// <summary>
        /// Whether the misspelled <paramref name="from"/> may be written <paramref name="to"/>: it is the dictionary's first
        /// offer, and <paramref name="from"/> isn't a name.
        /// </summary>
        internal bool Misspelling(Corrections.Token from, Corrections.Token to)
        {
            if (!HasDictionary || from.Key.Length <= 3 || Correct(from) || !Correct(to) || IsName(from)) return false;
            var first = _spelling.Suggest(AsWritten(from), _language).FirstOrDefault();
            return first != null && Corrections.Key(first.TrimEnd('.')) == to.Key;
        }

        /// <summary>
        /// A technical name, a capitalized word inside a sentence, or a word written twice here or anywhere else in the
        /// project, which is how this project writes something.
        /// </summary>
        internal bool IsName(Corrections.Token word)
        {
            if (char.IsUpper(word.Raw[0]) && !word.Start) return true;
            if (Corrections.IsTechnicalName(word.Key)) return true;
            if (_topic.Count(t => string.Equals(t.Raw, word.Raw, StringComparison.OrdinalIgnoreCase)) > 1) return true;
            return InProject != null && InProject(word.Raw);
        }

        // As written, so that apostrophes count; a part of a contraction by itself.
        private static string AsWritten(Corrections.Token word) { return Corrections.Key(word.Raw) == word.Key ? word.Raw : word.Key; }
    }

    /// <summary>
    /// The changes Fix Grammar may make. Each is listed here, and anything else is the writer's to make. A token with
    /// anything but letters in it (a path, a flag, a number, a name in code) is never touched.
    /// </summary>
    public static class Corrections
    {
        internal struct Token
        {
            public string Raw;
            public string Key;
            /// <summary>Where the word as written starts; the two words of a contraction share it.</summary>
            public int At;
            /// <summary>A capital after the first letter, or part of a token that isn't plain prose.</summary>
            public bool Identifier;
            /// <summary>The first word of a sentence.</summary>
            public bool Start;
        }

        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]+(?:[.,:]\d+)*(?:['’‘ʼ`]\p{L}+)*", RegexOptions.Compiled);
        // Letters and apostrophes, with one opening quote or bracket and one closing mark (which may be doubled by mistake).
        private static readonly Regex Prose = new Regex(@"^[(""'“‘]?[\p{L}'’‘ʼ`]*(?:([.,;:?!)""'”’])\1*)?$", RegexOptions.Compiled);
        private static readonly Regex Abbreviation = new Regex(@"(?<![\p{L}.])(?:e\.g|i\.e|etc|vs)\.$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private const string Marks = ",;:()[]{}\"“”—–";
        private const string Pairs = "()\"“”'‘’";
        private static readonly string[] Missable = { "a", "an", "the" };
        // Written twice, these can be what the writer means ("had had").
        private static readonly string[] MeantTwice = { "had", "that", "is", "do" };
        private static readonly string[][] Agreement =
        {
            new[] { "is", "are" }, new[] { "was", "were" }, new[] { "has", "have" }, new[] { "do", "does" },
            new[] { "a", "an" }, new[] { "this", "these" }, new[] { "that", "those" },
        };
        private static readonly string[] Opposites = { "un", "in", "im", "il", "ir", "dis", "non", "de", "mis", "anti" };
        private static readonly string[] Endings = { "", "s", "d", "ed", "ing" };

        // The words that may be changed into one another, parted or joined, and the names no correction touches.
        private static readonly JObject Table = Load("correction-words.json");
        private static readonly string[][] Confused = KeyPairs("confused");
        private static readonly string[][] ConfusedAsWritten = Table["confused"].Select(p => new[] { (string)p[0], (string)p[1] }).ToArray();
        private static readonly string[][] NegatedForms = Table["negatedForms"].Select(p => new[] { (string)p[0], (string)p[1] }).ToArray();
        private static readonly string[][] ConfusedOneWay = KeyPairs("confusedOneWay");
        private static readonly string[][] ConfusedWithEndings = KeyPairs("confusedWithEndings");
        private static readonly string[][] Splits = Table["splits"].Select(p => new[] { (string)p[0], (string)p[1] }).ToArray();
        private static readonly string[][] Apostrophes = Table["apostrophes"].Select(p => new[] { (string)p[0], (string)p[1] }).ToArray();
        private static readonly Dictionary<string, string> Misspellings = InPairs("misspellings");
        private static readonly HashSet<string> NotPlurals = Words("notPlurals");
        private static readonly HashSet<string> NumberWords = Words("numberWords");
        // The verbs that show their subject's number. A plural changed right before one may be the wrong side to change.
        private static readonly string[] NumberVerbs = { "is", "are", "was", "were", "has", "have" };
        private static readonly HashSet<string> TechnicalNames = Words("technicalNames");
        private static readonly HashSet<string> FixedNumbers = Words("fixedNumbers");

        private static JObject Load(string name)
        {
            using (var stream = typeof(Corrections).Assembly.GetManifestResourceStream("FlareAI.Core.Actions." + name))
            using (var reader = new StreamReader(stream))
                return JObject.Parse(reader.ReadToEnd());
        }

        private static string[][] KeyPairs(string name) { return Table[name].Select(p => p.Select(w => Key((string)w)).ToArray()).ToArray(); }

        private static HashSet<string> Words(string name)
        {
            return new HashSet<string>(((string)Table[name]).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
        }

        private static Dictionary<string, string> InPairs(string name)
        {
            var words = ((string)Table[name]).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return Enumerable.Range(0, words.Length / 2).ToDictionary(i => words[2 * i], i => words[2 * i + 1], StringComparer.Ordinal);
        }

        /// <summary>The verbs the grammar checks read a subject's number and a form from.</summary>
        internal static readonly HashSet<string> GrammarVerbs = Words("grammarVerbs");
        /// <summary>Those of them that are seldom nouns, so that a noun before one is its subject.</summary>
        internal static readonly HashSet<string> SureVerbs = Words("sureVerbs");
        /// <summary>The past participle of a verb that a passive takes ("be use" for "be used"), and of a wrong one after "have".</summary>
        internal static readonly Dictionary<string, string> PassiveVerbs = InPairs("passiveVerbs"), Participles = InPairs("participles");

        /// <summary>A contraction typed without its apostrophe, but for "its", which is a word of its own.</summary>
        internal static string Contraction(string word)
        {
            var key = word.ToLowerInvariant();
            var found = key == "its" ? null : Apostrophes.FirstOrDefault(a => a[0] == key);
            return found == null ? null : found[1];
        }

        internal static bool IsDuplicateToKeep(string word)
        {
            var key = Key(word);
            return MeantTwice.Contains(key) || FixedNumbers.Contains(key) || key.Any(char.IsDigit);
        }

        /// <summary>A well-known misspelling and the word it stands for.</summary>
        internal static bool IsListedMisspelling(string from, string to)
        {
            string right;
            return Misspellings.TryGetValue(from, out right) && right == to;
        }

        /// <summary>A pair of words the bundled lists name as confused with each other.</summary>
        internal static bool IsConfusablePair(string from, string to)
        {
            var x = Key(from);
            var y = Key(to);
            return ConfusedAsWritten.Any(p => string.Equals(p[0], from, StringComparison.OrdinalIgnoreCase) && string.Equals(p[1], to, StringComparison.OrdinalIgnoreCase) ||
                                              string.Equals(p[1], from, StringComparison.OrdinalIgnoreCase) && string.Equals(p[0], to, StringComparison.OrdinalIgnoreCase)) ||
                   x != y && (Listed(Confused, x, y) || ConfusedOneWay.Any(p => p[0] == x && p[1] == y));
        }

        internal static bool IsTechnicalName(string key) { return TechnicalNames.Contains(key); }

        internal static string Key(string word) { return Regex.Replace(word.ToLowerInvariant(), "['’‘ʼ`]", ""); }

        private static string Lower(string word) { return Regex.Replace(word.ToLowerInvariant(), "[’‘ʼ`]", "'"); }

        /// <summary>The words, contractions written out, so that "cant" and "can't" read as "can not".</summary>
        internal static List<Token> Tokens(string text)
        {
            var list = new List<Token>();
            foreach (Match m in Word.Matches(text))
            {
                var identifier = m.Value.Skip(1).Any(char.IsUpper) || !Prose.IsMatch(Chunk(text, m.Index, m.Length));
                var start = StartsSentence(text, m.Index);
                foreach (var part in MeaningGuard.WrittenOut(m.Value))
                {
                    list.Add(new Token { Raw = m.Value, Key = Key(part), At = m.Index, Identifier = identifier, Start = start });
                    start = false;
                }
            }
            return list;
        }

        private static string Chunk(string text, int at, int length)
        {
            int from = at, to = at + length;
            while (from > 0 && !char.IsWhiteSpace(text[from - 1])) from--;
            while (to < text.Length && !char.IsWhiteSpace(text[to])) to++;
            return text.Substring(from, to - from);
        }

        private static bool StartsSentence(string text, int at)
        {
            var i = at - 1;
            while (i >= 0 && text[i] != '\u2029' && (char.IsWhiteSpace(text[i]) || "([{\"'“‘".IndexOf(text[i]) >= 0)) i--;
            // The period of an abbreviation ends no sentence.
            // Only the last few characters are read: the text is a whole topic, and this runs before every word of it.
            var tail = Math.Max(0, i - 4);
            if (i >= 0 && Abbreviation.IsMatch(text.Substring(tail, i + 1 - tail))) return false;
            // Text that opens with a space carries on from what is before it.
            if (i < 0) return text.Length == 0 || !char.IsWhiteSpace(text[0]);
            return ".!?\u2029".IndexOf(text[i]) >= 0;
        }

        /// <summary>
        /// Why the change touches a path, flag, number, number word, a word with a capital after its first letter such as
        /// "getUserName" or "iOS", or other token that isn't plain prose; null when none is.
        /// </summary>
        internal static string Technical(string before, string after, string lead)
        {
            var was = TechnicalTokens(before);
            var now = TechnicalTokens(after);
            string token = null;
            if (!was.SequenceEqual(now)) token = FirstDifference(was, now);
            else
            {
                var kept = InnerCapitals(before);
                var written = InnerCapitals(after);
                if (!kept.SequenceEqual(written)) token = FirstDifference(kept, written);
            }
            if (token == null) return null;
            var what = FixedNumbers.Contains(token) || Regex.IsMatch(token, @"^\P{L}*\d\P{L}*$") ? "a number" : "\"" + Short(token) + "\"";
            return lead + " changes " + what + ". Edit it yourself if that is meant.";
        }

        private static string FirstDifference(List<string> was, List<string> now)
        {
            var at = 0;
            while (at < was.Count && at < now.Count && was[at] == now[at]) at++;
            return at < was.Count ? was[at] : now[at];
        }

        /// <summary>Anything that isn't plain prose, and the number words.</summary>
        private static List<string> TechnicalTokens(string text)
        {
            var list = new List<string>();
            foreach (Match m in Chunks.Matches(text))
            {
                // A sentence's own punctuation after a path or a number is no part of it: "3.5.0." names the same version.
                var chunk = m.Value.TrimEnd('.', ',', ';', ':', '!', '?');
                if (!chunk.Any(char.IsLetterOrDigit)) chunk = m.Value;
                // "e.g." is prose however it was typed, so writing it in full changes no term.
                if (LatinShort.IsMatch(chunk)) continue;
                // A dash between words is punctuation, however it is typed.
                if (chunk == "-" || chunk == "–" || chunk == "—") continue;
                // "third-party" holds the number word "third part" does.
                var parts = Hyphenated.IsMatch(chunk) ? chunk.Split('-') : null;
                if (parts != null && parts.Any(p => Word.Matches(p).Cast<Match>().Any(w => FixedNumbers.Contains(Key(w.Value)))))
                    list.AddRange(parts.SelectMany(p => Word.Matches(p).Cast<Match>()).Select(w => Key(w.Value)).Where(FixedNumbers.Contains));
                // "real-time" and "real time" hold the same words. A command such as "apt-get" names a tool, and stays as typed.
                else if (parts != null && !parts.Any(p => IsTechnicalName(Key(p.Trim('(', ')', '"', '\'', '“', '”', '‘', '’'))))) continue;
                else if (Prose.IsMatch(chunk)) list.AddRange(Word.Matches(chunk).Cast<Match>().Select(w => Key(w.Value)).Where(FixedNumbers.Contains));
                // Words joined by a slash take a capital where they start a sentence.
                else if (Slashed.IsMatch(chunk) && StartsSentence(text, m.Index)) list.Add(char.ToLowerInvariant(chunk[0]) + chunk.Substring(1));
                else list.Add(chunk);
            }
            return list;
        }

        private static readonly Regex LatinShort = new Regex(@"^[(""'“‘]*(?:e\.g|i\.e)[)""'”’]*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Chunks = new Regex(@"[^\s—]+", RegexOptions.Compiled);
        private static readonly Regex Hyphenated = new Regex(@"^[(""'“‘]*\p{L}+(?:-\p{L}+)+[)""'”’]*$", RegexOptions.Compiled);
        private static readonly Regex Slashed = new Regex(@"^\p{L}+(?:/\p{L}+)+$", RegexOptions.Compiled);

        private static List<string> InnerCapitals(string text)
        {
            return Word.Matches(text).Cast<Match>().Select(m => m.Value).Where(w => w.Skip(1).Any(char.IsUpper))
                // "CA's" and "CAs" spell the name alike.
                .Select(w => w.Replace("'", "").Replace("’", "")).ToList();
        }

        // What can follow a singular noun without owning it or being named by it.
        private static readonly HashSet<string> AfterSingular = new HashSet<string>(
            "of to in on for with from and or at by that which who can will must should may is was has does when if before after the a an".Split(' '), StringComparer.Ordinal);
        // After one of these comes a noun, not a verb.
        private static readonly HashSet<string> NounOpeners = new HashSet<string>("the a an each every this that your their its my our".Split(' '), StringComparer.Ordinal);
        private static readonly HashSet<string> SentenceOpeners = new HashSet<string>("the a an it you this that these they we each then if when".Split(' '), StringComparer.Ordinal);

        /// <summary>Why the change from <paramref name="before"/> to <paramref name="after"/> isn't a correction, or null when it is.</summary>
        internal static string Check(string before, string after, string lead, CorrectionContext context)
        {
            var technical = Technical(before, after, lead);
            if (technical != null) return technical;

            var a = Tokens(before);
            var b = Tokens(after);
            if ((long)a.Count * b.Count > Editing.WordDiff.MaxCells) return lead + " rewrites the sentence. Edit it yourself if that is meant.";
            var gaps = Gaps(a, b);
            foreach (var gap in gaps)
            {
                if (Allowed(before, a, b, gap, context)) continue;
                var was = Quoted(a, gap[0], gap[1]);
                var now = Quoted(b, gap[2], gap[3]);
                var what = was.Length == 0 ? "adds \"" + now + "\"" : now.Length == 0 ? "removes \"" + was + "\"" : "replaces \"" + was + "\" with \"" + now + "\"";
                return lead + " " + what + ". Edit it yourself if that is meant.";
            }

            var matched = Matched(a, b, gaps);
            var marks = CheckMarks(before, after, a, b, matched, context, lead);
            if (marks != null) return marks;
            return CheckSpelledAlike(before, after, a, b, matched, context, lead);
        }

        /// <summary>The pairs of words both texts have, in order.</summary>
        private static List<int[]> Matched(List<Token> a, List<Token> b, List<int[]> gaps)
        {
            var list = new List<int[]>();
            int i = 0, j = 0;
            foreach (var gap in gaps.Concat(new[] { new[] { a.Count, a.Count, b.Count, b.Count } }))
            {
                for (; i < gap[0] && j < gap[2]; i++, j++) list.Add(new[] { i, j });
                i = gap[1];
                j = gap[3];
            }
            return list;
        }

        /// <summary>The marks between each two words both texts have, and at either end.</summary>
        private static List<string[]> Segments(string before, string after, List<Token> a, List<Token> b, List<int[]> matched)
        {
            Func<string, List<int>> marks = text =>
            {
                var inWord = new HashSet<int>(Word.Matches(text).Cast<Match>().SelectMany(m => Enumerable.Range(m.Index, m.Length)));
                return Enumerable.Range(0, text.Length)
                    .Where(i => !inWord.Contains(i) && !char.IsWhiteSpace(text[i]) && !char.IsLetterOrDigit(text[i])).ToList();
            };
            var was = marks(before);
            var now = marks(after);
            var list = new List<string[]>();
            int fromA = 0, fromB = 0;
            for (var k = 0; k <= matched.Count; k++)
            {
                var toA = k < matched.Count ? a[matched[k][0]].At : before.Length;
                var toB = k < matched.Count ? b[matched[k][1]].At : after.Length;
                list.Add(new[]
                {
                    new string(was.Where(i => i >= fromA && i < toA).Select(i => before[i]).ToArray()),
                    new string(now.Where(i => i >= fromB && i < toB).Select(i => after[i]).ToArray()),
                });
                fromA = toA;
                fromB = toB;
            }
            return list;
        }

        /// <summary>
        /// The changes to marks that may be made: the closing mark at the paragraph's end, a comma for a period or semicolon
        /// or back, one comma added, a pair of quotes or brackets, a doubled mark. Spacing isn't a mark, and a comma taken
        /// away is the writer's call.
        /// </summary>
        private static string CheckMarks(string before, string after, List<Token> a, List<Token> b, List<int[]> matched,
                                         CorrectionContext context, string lead)
        {
            var refused = lead + " changes the punctuation. Edit it yourself if that is meant.";
            var segments = Segments(before, after, a, b, matched);
            var pairs = new Dictionary<char, int>();
            bool added = false, removed = false;
            for (var k = 0; k < segments.Count; k++)
            {
                string was = segments[k][0], now = segments[k][1];
                if (was == now) continue;
                foreach (var c in Pairs)
                {
                    var change = now.Count(x => x == c) - was.Count(x => x == c);
                    if (change == 0) continue;
                    pairs[c] = (pairs.ContainsKey(c) ? pairs[c] : 0) + change;
                    added |= change > 0;
                    removed |= change < 0;
                }
                was = new string(was.Where(c => Pairs.IndexOf(c) < 0).ToArray());
                now = new string(now.Where(c => Pairs.IndexOf(c) < 0).ToArray());
                if (was == now || IsDoubled(was, now)) continue;
                if (IsSwap(was, now)) continue;
                if (IsOneMore(was, now, ",")) { added = true; continue; }
                if (k == segments.Count - 1 && context.AtBlockEnd && !was.Any(c => ".!?".IndexOf(c) >= 0) && IsOneMore(was, now, ".!?"))
                { added = true; continue; }
                return refused;
            }
            // A mark taken from one place and put at another has moved.
            if (added && removed) return refused;
            Func<char, int> net = c => pairs.ContainsKey(c) ? pairs[c] : 0;
            if (net('(') != net(')') || net('“') != net('”') || net('‘') != net('’') || net('"') % 2 != 0 || net('\'') % 2 != 0) return refused;
            return null;
        }

        private static bool IsOneMore(string was, string now, string marks)
        {
            if (now.Length != was.Length + 1) return false;
            return Enumerable.Range(0, now.Length).Any(i => marks.IndexOf(now[i]) >= 0 && now.Remove(i, 1) == was);
        }

        private static bool IsDoubled(string was, string now)
        {
            return was.Length == now.Length + 1 && Enumerable.Range(1, Math.Max(0, was.Length - 1)).Any(i => was[i] == was[i - 1] && was.Remove(i, 1) == now);
        }

        /// <summary>A comma for a period or a semicolon, or back.</summary>
        private static bool IsSwap(string was, string now)
        {
            if (was.Length != now.Length) return false;
            var different = Enumerable.Range(0, was.Length).Where(i => was[i] != now[i]).ToList();
            if (different.Count != 1) return false;
            var x = was[different[0]];
            var y = now[different[0]];
            return x == ',' && (y == '.' || y == ';') || y == ',' && (x == '.' || x == ';');
        }

        /// <summary>The words that match but are written differently: a capital, an apostrophe, a contraction written out.</summary>
        private static string CheckSpelledAlike(string before, string after, List<Token> a, List<Token> b, List<int[]> matched,
                                                CorrectionContext context, string lead)
        {
            var segments = Segments(before, after, a, b, matched);
            for (var k = 0; k < matched.Count;)
            {
                // The words one contraction stands for go together.
                var end = k + 1;
                while (end < matched.Count && (a[matched[end][0]].At == a[matched[end - 1][0]].At || b[matched[end][1]].At == b[matched[end - 1][1]].At)) end++;
                var group = matched.GetRange(k, end - k);
                var was = string.Join(" ", group.Select(p => a[p[0]]).GroupBy(t => t.At).Select(g => g.First().Raw).ToArray());
                var now = string.Join(" ", group.Select(p => b[p[1]]).GroupBy(t => t.At).Select(g => g.First().Raw).ToArray());
                var at = group[0][0];
                var at2 = group[0][1];
                if (was != now)
                {
                    var respelled = Lower(was) != Lower(now);
                    var allowed = !respelled || Respelled(Lower(was), Lower(now));
                    // A period become a comma takes the next word's capital with it.
                    var joined = segments[k][0].Contains(".") && (segments[k][1].Contains(",") || segments[k][1].Contains(";"));
                    if (!allowed)
                        return lead + " replaces \"" + Short(was) + "\" with \"" + Short(now) + "\". Edit it yourself if that is meant.";
                    var capitals = respelled ? SameCapital(a[at], b[at2]) : CapitalsAllowed(a, at, was, b[at2], now, joined, context);
                    if (!capitals)
                        return lead + " changes the capitals in \"" + Short(was) + "\". Edit it yourself if that is meant.";
                }
                k = end;
            }
            return null;
        }

        /// <summary>A contraction given its apostrophe or written out, or a listed compound parted or joined.</summary>
        private static bool Respelled(string was, string now)
        {
            if (Apostrophes.Any(p => p[0] == was && p[1] == now)) return true;
            if (Listed(NegatedForms, was, now)) return true;
            if (ConfusedAsWritten.Any(p => p[0] == was && p[1] == now || p[1] == was && p[0] == now)) return true;
            if (Splits.Any(p => p[0] == was && p[1] == now || p[1] == was && p[0] == now)) return true;
            Func<string, string, bool> writtenOut = (s, full) => s.IndexOf('\'') >= 0 && full.IndexOf('\'') < 0 &&
                (full.IndexOf(' ') >= 0 || full == "cannot") &&
                string.Join(" ", MeaningGuard.WrittenOut(s)) == string.Join(" ", full.Split(' ').SelectMany(MeaningGuard.WrittenOut).ToArray());
            return writtenOut(was, now) || writtenOut(now, was);
        }

        /// <summary>
        /// A capital is added at the start of a sentence to a word the spell checker knows, to "i", or where the topic writes
        /// the word with it elsewhere. It is taken away only after a period became a comma.
        /// </summary>
        private static bool CapitalsAllowed(List<Token> a, int at, string was, Token to, string now, bool joined, CorrectionContext context)
        {
            var x = Regex.Replace(was.Split(' ')[0], "['’‘ʼ`]", "");
            var y = Regex.Replace(now.Split(' ')[0], "['’‘ʼ`]", "");
            if (x.Length == 0 || y.Length == 0) return false;
            var raised = x == x.ToLowerInvariant();
            if (x.Substring(1) == y.Substring(1))
            {
                if (x[0] == y[0]) return true;
                if (char.IsUpper(y[0]))
                {
                    if (!raised || at > 0 && a[at - 1].Key.Any(char.IsDigit)) return false;
                    // "the" takes a capital only where a sentence starts, whatever a title elsewhere in the topic writes.
                    if (!to.Start && SentenceOpeners.Contains(x)) return false;
                    return to.Start && !IsTechnicalName(Key(x)) && context.Correct(new Token { Raw = x, Key = Key(x) }) || to.Start && context.WritesAnywhere(y) || x == "i" || context.Writes(y);
                }
                return joined && x != "I" && !context.Writes(x) && context.Correct(new Token { Raw = y, Key = Key(y) });
            }
            // All capitals ("api" to "API") only when the topic writes it that way elsewhere.
            return raised && string.Equals(x, y, StringComparison.OrdinalIgnoreCase) && y == y.ToUpperInvariant() && context.WritesAnywhere(y);
        }

        /// <summary>One mark is taken away in one place and another added elsewhere, so what they set off has changed.</summary>
        internal static bool MarksMoved(string before, string after)
        {
            var a = Tokens(before);
            var b = Tokens(after);
            if ((long)a.Count * b.Count > Editing.WordDiff.MaxCells) return false;
            var segments = Segments(before, after, a, b, Matched(a, b, Gaps(a, b)));
            Func<string, char, int> count = (s, c) => s.Count(x => x == c);
            Func<string[], bool> gains = s => s[1].Length > s[0].Length;
            Func<string[], bool> loses = s => s[1].Length < s[0].Length && !IsDoubled(s[0], s[1]);
            return segments.Any(gains) && segments.Any(loses);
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

        private static string Short(string text) { return text.Length > 40 ? text.Substring(0, 37) + "…" : text; }

        private static string Quoted(List<Token> words, int from, int to)
        {
            var said = words.GetRange(from, to - from).GroupBy(w => w.At).Select(g => g.First().Raw).ToArray();
            return Short(string.Join(" ", said));
        }

        /// <summary>The stretches [a from, a to, b from, b to] between the words both texts have, in order.</summary>
        private static List<int[]> Gaps(List<Token> a, List<Token> b)
        {
            return Editing.WordDiff.Chunks(a.Select(t => t.Key).ToList(), b.Select(t => t.Key).ToList());
        }

        /// <summary>Every word of the stretch is accounted for by one of the kinds of correction.</summary>
        private static bool Allowed(string before, List<Token> a, List<Token> b, int[] gap, CorrectionContext context)
        {
            int n = gap[1] - gap[0], m = gap[3] - gap[2];
            var done = new bool[n + 1, m + 1];
            done[0, 0] = true;
            for (var i = 0; i <= n; i++)
                for (var j = 0; j <= m; j++)
                {
                    if (!done[i, j]) continue;
                    int x = gap[0] + i, y = gap[2] + j;
                    if (i < n && j < m && (SameWord(a, x, b[y], context) || Proven(before, a[x], b[y], context))) done[i + 1, j + 1] = true;
                    // Only the listed compounds are parted or joined: "setup" and "set up".
                    if (i < n && j + 1 < m && Compound(a[x], b[y], b[y + 1])) done[i + 1, j + 2] = true;
                    if (i + 1 < n && j < m && Compound(b[y], a[x], a[x + 1])) done[i + 2, j + 1] = true;
                    if (context.Marked) continue;
                    if (j < m && Missable.Contains(b[y].Key) && !b[y].Identifier && (b[y].Start || b[y].Raw == b[y].Key)) done[i, j + 1] = true;
                    // Only the repeat goes, never the first of the two, so that no run of changes takes both.
                    if (i < n && (!IsDuplicateToKeep(a[x].Raw) || GrammarCheck.SlippedRepeat(a[x].Raw, before.Substring(a[x].At + a[x].Raw.Length))) && x > 0 && Twice(a[x - 1], a[x])) done[i + 1, j] = true;
                }
            return done[n, m];
        }

        // A change of form or number that the sentence's grammar settles.
        private static bool Proven(string before, Token from, Token to, CorrectionContext context)
        {
            return context.HasDictionary && !from.Identifier && !to.Identifier && SameCapital(from, to) &&
                   GrammarCheck.Proves(before.Substring(0, from.At), from.Raw, to.Raw, before.Substring(from.At + from.Raw.Length), context.Spelling, context.Language);
        }

        private static bool Twice(Token a, Token b) { return string.Equals(a.Raw, b.Raw, StringComparison.OrdinalIgnoreCase); }

        private static bool Compound(Token one, Token first, Token second)
        {
            string joined = Lower(one.Raw), parted = Lower(first.Raw) + " " + Lower(second.Raw);
            return !one.Identifier && !first.Identifier && !second.Identifier && SameCapital(one, first) &&
                   Splits.Any(p => p[0] == joined && p[1] == parted);
        }

        /// <summary>The new word starts as the old one did, or with a capital where it now starts a sentence.</summary>
        private static bool SameCapital(Token from, Token to)
        {
            bool was = char.IsUpper(from.Raw[0]), now = char.IsUpper(to.Raw[0]);
            return was == now || now && to.Start;
        }

        private static bool SameWord(List<Token> a, int at, Token to, CorrectionContext context)
        {
            var from = a[at];
            string x = from.Key, y = to.Key;
            if (x == y || from.Identifier || to.Identifier || !SameCapital(from, to)) return false;
            if (Listed(Confused, x, y) || ListedWithEnding(x, y) || ConfusedOneWay.Any(p => p[0] == x && p[1] == y)) return true;
            if (Listed(NegatedForms, Lower(from.Raw), Lower(to.Raw))) return true;
            // Possessives and contractions are never re-formed, and without a dictionary nothing else can be told apart.
            if (from.Raw.Any(IsApostrophe) || to.Raw.Any(IsApostrophe)) return false;
            if (IsListedMisspelling(x, y) && !context.IsName(from)) return true;
            if (!context.HasDictionary) return false;
            var plural = Plural(x, y);
            if (plural || Agreement.Any(f => f.Contains(x) && f.Contains(y)))
            {
                if (!context.Correct(to)) return false;
                if (char.IsUpper(from.Raw[0]) && !from.Start) return false;   // a name
                if (!plural) return true;
                if (at + 1 < a.Count && NumberVerbs.Contains(a[at + 1].Key)) return false;
                // "The users password" is missing an apostrophe, not a plural too many: an s taken off before another word is the writer's call.
                if (x.Length > y.Length && at > 0 && NounOpeners.Contains(a[at - 1].Key) && (at + 1 >= a.Count || !AfterSingular.Contains(a[at + 1].Key))) return false;
                // "1 minute" and "two files": the number says which it is.
                return !(at > 0 && (a[at - 1].Raw.Any(char.IsDigit) || NumberWords.Contains(a[at - 1].Key)));
            }
            if (Opposites.Any(p => y == p + x || x == p + y)) return false;
            return context.Misspelling(from, to);
        }

        private static bool IsApostrophe(char c) { return "'’‘ʼ`".IndexOf(c) >= 0; }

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
    }
}

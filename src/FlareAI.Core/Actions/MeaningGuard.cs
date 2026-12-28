using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Editing;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// Changes a style edit must never make on its own: a modal verb (must, should, may…: changes an obligation or a
    /// normative keyword) or a code or API term (an identifier, a field or method name, a part number). Measured: 4 of 20
    /// hand-read AI findings did one of these ("should have reported" → "must report", "Clients should" → "Clients must",
    /// dropping the API's own term). The prompts forbid it; this is the check after the model answers.
    /// </summary>
    public static class MeaningGuard
    {
        // Only the modal verbs: "required" or "optional" as adjectives change too often in honest rewording to hold.
        private static readonly string[] Modals = { "must", "shall", "should", "may", "might" };
        private static readonly Regex Word = new Regex(@"[A-Za-z]+(?:['’‘ʼ`][a-z]+)?", RegexOptions.Compiled);
        // How a rewording's modal verbs are counted: a curly or missing apostrophe leaves "mustn’t" uncounted, so turning it
        // into "must" is held. A correction counts the words contractions stand for instead, and checks negatives too.
        private static readonly Regex AsWritten = new Regex(@"[A-Za-z]+(?:'[a-z]+)?", RegexOptions.Compiled);
        private static readonly Regex Number = new Regex(@"\d+(?:[.,:]\d+)*|\b(?:(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[- ]?(?:one|two|three|four|five|six|seven|eight|nine))?|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|hundred|thousand)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Grouped = new Regex(@"(?<![\d,.])\d{1,3}(?:,\d{3})+(?![\d,])", RegexOptions.Compiled);
        // Contractions, with and without the apostrophe people leave out, are counted as the words they stand for, so writing
        // them out or adding the apostrophe changes nothing here.
        private static readonly Dictionary<string, string> Contractions = new Dictionary<string, string>
        {
            { "cannot", "can not" }, { "can't", "can not" }, { "cant", "can not" }, { "won't", "will not" }, { "wont", "will not" }, { "shan't", "shall not" }, { "shant", "shall not" },
            { "ain't", "is not" }, { "aint", "is not" }, { "neednt", "need not" }, { "oughtnt", "ought not" },
            { "dont", "do not" }, { "doesnt", "does not" }, { "dosent", "does not" }, { "didnt", "did not" }, { "isnt", "is not" }, { "arent", "are not" }, { "wasnt", "was not" },
            { "werent", "were not" }, { "wouldnt", "would not" }, { "couldnt", "could not" }, { "shouldnt", "should not" }, { "mustnt", "must not" },
            { "mightnt", "might not" }, { "hasnt", "has not" }, { "havent", "have not" }, { "hadnt", "had not" }
        };
        private static readonly HashSet<string> Negations = new HashSet<string> { "not", "no", "never", "nor", "none", "neither", "without", "nobody", "nothing", "nowhere" };
        // Dropping one of these changes what the reader may or will do, so a correction may not.
        private static readonly string[] Dropped = { "must", "shall", "should", "may", "might", "can", "could", "will", "would" };

        private static readonly Regex Doubled = new Regex(@"(?<![\w.,:-])(?<w>\d+(?:[.,:]\d+)*|\p{L}+(?:['’]\p{L}+)*)\s+\k<w>(?![\w-]|[.,:]\d)", RegexOptions.Compiled);

        // camelCase / PascalCase with an inner capital, snake_case, dotted.names, call(), and codes with digits (GP1, R11, HDMI-2).
        private static readonly Regex CodeTerm = new Regex(@"(?<![\w.])(?:[A-Za-z_][A-Za-z0-9_]+(?:\.[A-Za-z_][A-Za-z0-9_]+)+|[a-z]+[A-Z][A-Za-z0-9]*|[A-Z][a-z0-9]+[A-Z][A-Za-z0-9]*|[A-Za-z0-9]*_[A-Za-z0-9_]+|[A-Za-z_][A-Za-z0-9_]*\(\)|[A-Z]+[0-9][A-Z0-9-]*|[A-Z]{2,}-?[0-9]+)(?![\w])", RegexOptions.Compiled);
        private static readonly HashSet<string> CodeElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "code", "kbd", "samp", "var", "pre", "codeSnippet", "codeSnippetBody" };

        /// <summary>
        /// Why replacing <paramref name="before"/> with <paramref name="after"/> needs the author, or null when it doesn't.
        /// </summary>
        /// <param name="inCode">The text is inside code markup: any change at all needs the author.</param>
        /// <param name="lead">How the reason starts ("House Style didn't apply this change because it", or "This edit" for one the author reviews whole).</param>
        /// <param name="correctsOnly">The change was only meant to correct errors, so a dropped "not" or modal, or a changed number, needs the author too.</param>
        /// <param name="terms">Glossary terms a correction must leave in place.</param>
        /// <param name="context">What a correction is judged against (<see cref="Corrections"/>).</param>
        public static string Check(string before, string after, bool inCode = false, string lead = "House Style didn't apply this change because it",
                                   bool correctsOnly = false, IEnumerable<string> terms = null, CorrectionContext context = null)
        {
            before = before ?? ""; after = after ?? "";
            if (before == after) return null;
            if (inCode) return "House Style left this code as it is. Change it yourself if you need to.";
            if (correctsOnly && (before = SpacedAfterMarks(before, after)) == after) return null;
            // Paths, flags, numbers and the like are never touched, not even to write a doubled one once.
            var technical = correctsOnly ? Corrections.Technical(AsGlossaryWrites(before, after, terms), after, lead) : null;
            if (technical != null) return technical;
            // A link's or bold words are a name, so even a doubled one stays.
            if (correctsOnly) before = AsGlossaryWrites(context != null && context.Marked ? before : Undoubled(before, after), after, terms);
            var was = correctsOnly ? Count(before) : CountAsWritten(before);
            var now = correctsOnly ? Count(after) : CountAsWritten(after);
            // A modal gained is the danger ("should" → "must", or a new "must"). One only dropped is usually the style fix
            // itself ("You should click Save" → "Click Save"), so that passes.
            var lost = Modals.Where(m => Get(now, m) < Get(was, m)).ToList();
            var gained = Modals.Where(m => Get(now, m) > Get(was, m)).ToList();
            if (gained.Count > 0)
            {
                // The words the new one takes the place of, where nothing else was said to be lost.
                if (lost.Count == 0) lost = Replaced(before, after, gained);
                var what = lost.Count > 0 ? "changes " + Quote(lost) + " to " + Quote(gained) : "adds " + Quote(gained);
                return lead + " " + what + ", which changes what the text requires or allows. Edit it yourself if that is meant.";
            }
            var names = correctsOnly ? new List<string>() : CodeTerm.Matches(before).Cast<Match>().Select(m => m.Value).Distinct()
                .Where(t => after.IndexOf(t, StringComparison.Ordinal) < 0).ToList();
            if (names.Count > 0)
                return lead + " drops the term " + Quote(names) + ", which looks like a code or API name. Edit it yourself if that is meant.";
            return correctsOnly ? CheckCorrection(before, after, lead, terms, context ?? new CorrectionContext(terms, spelling: WindowsSpelling.Instance)) : null;
        }

        // A word, a comma or semicolon and the next word typed with no space between them.
        private static readonly Regex Crowded = new Regex(@"(?<!\S)[(""“]?\p{L}+(?:[,;]\p{L}+)+[.,;:?!)""”]*(?!\S)", RegexOptions.Compiled);

        // Two sentences with no space between them, which reads as a file name such as "views.The".
        private static readonly Regex Jammed = new Regex(@"(?<!\S)(?<a>\p{Ll}{2,})\.(?<b>\p{Lu}\p{Ll}+)(?=[.,;:?!)""”]*(?!\S))", RegexOptions.Compiled);

        /// <summary>
        /// <paramref name="before"/> with the space <paramref name="after"/> puts after a comma or semicolon between two words,
        /// or after a period between two dictionary words where the second has a capital. Only whitespace changes, so it is a
        /// correction even though the words and mark read as one token.
        /// </summary>
        internal static string SpacedAfterMarks(string before, string after)
        {
            before = Jammed.Replace(before, m =>
            {
                var spaced = m.Groups["a"].Value + ". " + m.Groups["b"].Value;
                var spelling = WindowsSpelling.Instance;
                return after.Contains(spaced) && !after.Contains(m.Value) && spelling.IsWord(m.Groups["a"].Value, "en-US") == true &&
                       spelling.IsWord(m.Groups["b"].Value.ToLowerInvariant(), "en-US") == true ? spaced : m.Value;
            });
            return Crowded.Replace(before, m =>
            {
                var spaced = Regex.Replace(m.Value, @"(?<=[,;])(?=\p{L})", " ");
                return after.Contains(spaced) && !after.Contains(m.Value) ? spaced : m.Value;
            });
        }

        /// <summary>
        /// For a correction that <see cref="Check"/> held: the text with every change that can be made on its own, leaving
        /// out only the ones that need the author. Returns <paramref name="before"/> when none can.
        /// </summary>
        /// <param name="reasons">Why each change left out needs the author.</param>
        public static string WithoutHeld(string before, string after, string lead, IEnumerable<string> terms, out List<string> reasons,
                                         CorrectionContext context = null)
        {
            reasons = new List<string>();
            var a = WordDiff.Tokens(before);
            var b = WordDiff.Tokens(after);
            if ((long)a.Count * b.Count > WordDiff.MaxCells) return before;   // too long to separate
            var chunks = WordDiff.Chunks(a, b);
            var made = new bool[chunks.Count];
            var why = new string[chunks.Count];
            // Half of a move reads as an added article or a removed duplicate, so neither half is made.
            var moved = Corrections.Moved(before, after);
            var half = chunks.Select(c => Corrections.Tokens(string.Concat(a.GetRange(c[0], c[1] - c[0]).ToArray()))
                .Concat(Corrections.Tokens(string.Concat(b.GetRange(c[2], c[3] - c[2]).ToArray()))).Any(t => moved.Contains(t.Key))).ToArray();
            var movedMarks = Corrections.MarksMoved(before, after);
            var halfMark = chunks.Select(c => movedMarks && Corrections.MarkChanges(string.Concat(a.GetRange(c[0], c[1] - c[0]).ToArray()),
                                                                                  string.Concat(b.GetRange(c[2], c[3] - c[2]).ToArray())).Count > 0).ToArray();
            var kept = before;
            // Again after each one made: a change can depend on the one after it.
            for (var more = true; more;)
            {
                more = false;
                for (var i = 0; i < chunks.Count; i++)
                {
                    if (made[i]) continue;
                    made[i] = true;
                    var next = Join(a, b, chunks, made);
                    why[i] = Check(before, next, false, lead, true, terms, context);
                    if (why[i] == null && half[i]) why[i] = lead + " moves a word. Edit it yourself if that is meant.";
                    if (why[i] == null && halfMark[i]) why[i] = lead + " changes the punctuation. Edit it yourself if that is meant.";
                    if (why[i] == null) { kept = next; more = true; }
                    else made[i] = false;
                }
            }
            // A pair of quotes or brackets stands only with both halves in.
            var halves = Enumerable.Range(0, chunks.Count).Where(i => !made[i] && !half[i] && PairMarks(a, b, chunks[i])).ToList();
            if (halves.Count > 1)
            {
                foreach (var i in halves) made[i] = true;
                var both = Join(a, b, chunks, made);
                if (Check(before, both, false, lead, true, terms, context) == null) kept = both;
                else foreach (var i in halves) made[i] = false;
            }
            // "a" or "an" goes with the word after it: where that word stays as it was, so does the article.
            for (var i = chunks.Count - 2; i >= 0; i--)
                if (made[i] && !made[i + 1] && Article(a, b, chunks[i]) && !HasWord(a, chunks[i][1], chunks[i + 1][0]))
                {
                    made[i] = false;
                    why[i] = why[i + 1];
                    kept = Join(a, b, chunks, made);
                }
            // A mark beside a word that stays as it was, with no word between, was meant for the change that wasn't made.
            for (var i = 0; i < chunks.Count; i++)
                foreach (var other in new[] { i - 1, i + 1 })
                    if (made[i] && other >= 0 && other < chunks.Count && !made[other] && MarksOnly(a, b, chunks[i]) &&
                        !HasWord(a, chunks[Math.Min(i, other)][1], chunks[Math.Max(i, other)][0]))
                    {
                        made[i] = false;
                        why[i] = why[other];
                        kept = Join(a, b, chunks, made);
                    }
            reasons = why.Where((w, i) => !made[i] && w != null).Distinct().ToList();
            return kept;
        }

        private static bool Article(List<string> a, List<string> b, int[] chunk)
        {
            var words = b.GetRange(chunk[2], chunk[3] - chunk[2]).Where(t => t.Any(char.IsLetterOrDigit)).ToList();
            var last = words.LastOrDefault();
            return last != null && (string.Equals(last, "a", StringComparison.OrdinalIgnoreCase) || string.Equals(last, "an", StringComparison.OrdinalIgnoreCase));
        }

        private static bool MarksOnly(List<string> a, List<string> b, int[] chunk)
        {
            var was = string.Concat(a.GetRange(chunk[0], chunk[1] - chunk[0]).ToArray());
            var now = string.Concat(b.GetRange(chunk[2], chunk[3] - chunk[2]).ToArray());
            return !was.Concat(now).Any(char.IsLetterOrDigit) && was.Concat(now).Any(char.IsPunctuation);
        }

        private static bool HasWord(List<string> tokens, int from, int to)
        {
            return tokens.GetRange(from, to - from).Any(t => t.Any(char.IsLetterOrDigit));
        }

        private static bool PairMarks(List<string> a, List<string> b, int[] chunk)
        {
            Func<List<string>, int, int, int> count = (t, from, to) => string.Concat(t.GetRange(from, to - from).ToArray()).Count(c => "()\"“”'‘’".IndexOf(c) >= 0);
            return count(a, chunk[0], chunk[1]) != count(b, chunk[2], chunk[3]);
        }

        /// <summary>
        /// <paramref name="after"/> without the changes that add or remove one of <paramref name="marks"/>: punctuation
        /// whose other half couldn't be made.
        /// </summary>
        internal static string WithoutMarks(string before, string after, ICollection<char> marks)
        {
            var a = WordDiff.Tokens(before);
            var b = WordDiff.Tokens(after);
            if ((long)a.Count * b.Count > WordDiff.MaxCells) return before;
            var chunks = WordDiff.Chunks(a, b);
            var made = chunks.Select(c => !Corrections.MarkChanges(string.Concat(a.GetRange(c[0], c[1] - c[0]).ToArray()),
                                                                  string.Concat(b.GetRange(c[2], c[3] - c[2]).ToArray())).Keys.Any(marks.Contains)).ToArray();
            return Join(a, b, chunks, made);
        }

        /// <summary>
        /// Changes with no word between them are one: each can depend on the other, as "a" does on the word after it.
        /// </summary>
        internal static List<int[]> Together(List<string> a, List<string> b, List<int[]> chunks)
        {
            var groups = new List<int[]>();
            foreach (var c in chunks)
            {
                var last = groups.Count > 0 ? groups[groups.Count - 1] : null;
                if (last != null && !a.GetRange(last[1], c[0] - last[1]).Any(t => t.Any(char.IsLetterOrDigit)))
                {
                    last[1] = c[1];
                    last[3] = c[3];
                }
                else groups.Add((int[])c.Clone());
            }
            return groups;
        }

        private static string Join(List<string> a, List<string> b, List<int[]> chunks, bool[] made)
        {
            var s = new StringBuilder();
            var at = 0;
            for (var i = 0; i < chunks.Count; i++)
            {
                var c = chunks[i];
                for (; at < c[0]; at++) s.Append(a[at]);
                if (made[i]) for (var j = c[2]; j < c[3]; j++) s.Append(b[j]);
                else for (var j = c[0]; j < c[1]; j++) s.Append(a[j]);
                at = c[1];
            }
            for (; at < a.Count; at++) s.Append(a[at]);
            return s.ToString();
        }

        /// <summary>
        /// <paramref name="before"/> with each word or number typed twice in a row written once, where
        /// <paramref name="after"/> has it once. Taking out the second "not" or "10" changes nothing the text says.
        /// </summary>
        private static string Undoubled(string before, string after)
        {
            for (var m = Doubled.Match(before); m.Success;)
            {
                var pair = m.Value;
                if (!Corrections.IsDuplicateToKeep(m.Groups["w"].Value) && Times(after, pair) < Times(before, pair))
                {
                    before = before.Remove(m.Index + m.Groups["w"].Length, m.Length - m.Groups["w"].Length);
                    m = Doubled.Match(before);
                }
                else m = m.NextMatch();
            }
            return before;
        }

        /// <summary>
        /// <paramref name="before"/> with a term the change writes exactly as the glossary has it already written that way.
        /// Correcting toward the glossary's case changes no term, so no check may hold it. Any other form stays as it was.
        /// </summary>
        private static string AsGlossaryWrites(string before, string after, IEnumerable<string> terms)
        {
            foreach (var term in (terms ?? new string[0]).Where(t => !string.IsNullOrEmpty(t)))
            {
                var whole = @"(?<!\w)" + Regex.Escape(term) + @"(?=(?:e?s)?(?!\w))";
                if (Regex.Matches(after, whole).Count > Regex.Matches(before, whole).Count)
                    before = Regex.Replace(before, whole, m => term, RegexOptions.IgnoreCase);
            }
            return before;
        }

        private static int Times(string text, string pair) { return Doubled.Matches(text).Cast<Match>().Count(m => m.Value == pair); }

        private static string CheckCorrection(string before, string after, string lead, IEnumerable<string> terms, CorrectionContext context)
        {
            var gone = Dropped.Where(m => CountOf(after, m) < CountOf(before, m)).ToList();
            if (gone.Count > 0) return lead + " removes " + Quote(gone) + ". Edit it yourself if that is meant.";
            var was = Negated(before);
            var now = Negated(after);
            if (was != now) return lead + (was > now ? " removes" : " adds") + " a \"not\" or other negative. Edit it yourself if that is meant.";
            if (!Numbers(before).SequenceEqual(Numbers(after))) return lead + " changes a number. Edit it yourself if that is meant.";
            var lost = (terms ?? new string[0]).Where(t => !string.IsNullOrEmpty(t) && Uses(after, t) < Uses(before, t)).Distinct().ToList();
            if (lost.Count > 0) return lead + " changes the glossary term " + Quote(lost) + ". Edit it yourself if that is meant.";
            return Corrections.Check(before, after, lead, context);
        }

        /// <summary>The words that one of <paramref name="gained"/> stands in the place of.</summary>
        private static List<string> Replaced(string before, string after, List<string> gained)
        {
            var a = Words(before).ToList();
            var b = Words(after).ToList();
            if ((long)a.Count * b.Count > WordDiff.MaxCells) return new List<string>();
            return WordDiff.Chunks(a, b).Where(c => b.GetRange(c[2], c[3] - c[2]).Any(gained.Contains))
                           .SelectMany(c => a.GetRange(c[0], c[1] - c[0])).ToList();
        }

        /// <summary>The words in lower case, each contraction written out.</summary>
        private static IEnumerable<string> Words(string text)
        {
            return Word.Matches(text).Cast<Match>().SelectMany(m => WrittenOut(m.Value));
        }

        /// <summary>The word in lower case, or the words a contraction stands for.</summary>
        internal static string[] WrittenOut(string word)
        {
            var w = word.ToLowerInvariant().Replace('’', '\'').Replace('‘', '\'').Replace('ʼ', '\'').Replace('`', '\'');
            string full;
            if (Contractions.TryGetValue(w, out full)) { }
            else if (w.EndsWith("n't", StringComparison.Ordinal)) full = w.Substring(0, w.Length - 3) + " not";
            else if (w.EndsWith("'ve", StringComparison.Ordinal)) full = w.Substring(0, w.Length - 3) + " have";
            else if (w.EndsWith("'ll", StringComparison.Ordinal)) full = w.Substring(0, w.Length - 3) + " will";
            else full = w;
            return full.Split(' ');
        }

        private static int Negated(string text) { return Words(text).Count(w => Negations.Contains(w)); }

        private static int CountOf(string text, string modal) { return Words(text).Count(w => w == modal); }

        private static List<string> Numbers(string text)
        {
            return Number.Matches(Grouped.Replace(text, m => m.Value.Replace(",", ""))).Cast<Match>()
                         .Select(m => m.Value.ToLowerInvariant().Replace("-", "").Replace(" ", "")).ToList();
        }

        /// <summary>How often the term is written as the glossary has it, plurals included. A term with capitals keeps its case.</summary>
        private static int Uses(string text, string term)
        {
            var options = term.Any(char.IsUpper) ? RegexOptions.None : RegexOptions.IgnoreCase;
            return Regex.Matches(text, @"(?<!\w)" + Regex.Escape(term) + @"(?=(?:e?s)?(?!\w))", options).Count;
        }

        /// <summary>True when the run sits inside code markup (code, kbd, samp, var, pre, a code snippet).</summary>
        public static bool InCode(XmlNode run)
        {
            for (var n = run == null ? null : run.ParentNode; n != null && n.NodeType == XmlNodeType.Element; n = n.ParentNode)
                if (CodeElements.Contains(n.LocalName)) return true;
            return false;
        }

        private static Dictionary<string, int> Count(string text)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in Words(text))
                if (Array.IndexOf(Modals, w) >= 0) d[w] = Get(d, w) + 1;
            return d;
        }

        private static Dictionary<string, int> CountAsWritten(string text)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in AsWritten.Matches(text))
            {
                var w = m.Value.ToLowerInvariant();
                if (w == "mustn't") w = "must";
                else if (w == "shouldn't") w = "should";
                else if (w == "mightn't") w = "might";
                if (Array.IndexOf(Modals, w) >= 0) d[w] = Get(d, w) + 1;
            }
            return d;
        }

        private static int Get(Dictionary<string, int> d, string k) { int n; return d.TryGetValue(k, out n) ? n : 0; }

        private static string Quote(IEnumerable<string> words) { return string.Join(", ", words.Select(w => "\"" + w + "\"").ToArray()); }
    }
}

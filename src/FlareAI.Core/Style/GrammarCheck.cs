using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FlareAI.Core.Actions;

namespace FlareAI.Core.Style
{
    /// <summary>One correction a grammar check found: its rule, and the text that takes the place of a span.</summary>
    public sealed class GrammarFinding
    {
        public string RuleId { get; set; }
        public int Start { get; set; }
        public int Length { get; set; }
        public string Replacement { get; set; }
        /// <summary>"Error", or "Warning" where a writer may mean what is there.</summary>
        public string Level { get { return RuleId == GrammarCheck.EndMark || RuleId == GrammarCheck.Capital || RuleId == GrammarCheck.Doubled ? "Warning" : "Error"; } }
        /// <summary>What is wrong, in a sentence a writer reads.</summary>
        public string Message { get { return GrammarCheck.Says(RuleId); } }
    }

    /// <summary>What a paragraph's text is judged against.</summary>
    public sealed class GrammarContext
    {
        /// <summary>The spell checker; null leaves only the listed misspellings.</summary>
        public ISpelling Spelling { get; set; }
        public string Language { get; set; }
        /// <summary>Whether a word is a name here: a glossary term, or a word the rest of the project writes.</summary>
        public Func<string, bool> IsName { get; set; }
        /// <summary>Whether a place of the text is code or a label, which no check touches.</summary>
        public Func<int, bool> IsProtected { get; set; }
        /// <summary>
        /// The text is a whole paragraph of prose, which opens with a capital and ends in a mark. Cells, list items,
        /// headings and labels are fragments by design.
        /// </summary>
        public bool IsParagraph { get; set; }
        /// <summary>How the topic and the glossary write a word, ignoring its capitals, or null. See <see cref="GrammarCheck.Forms"/>.</summary>
        public Func<string, string> AsWritten { get; set; }
        /// <summary>How the glossary writes a product's name, ignoring its capitals, or null. See <see cref="GrammarCheck.Names"/>.</summary>
        public Func<string, string> AsNamed { get; set; }
        /// <summary>Whether inline markup starts or ends at a place of the text, where no spacing is judged.</summary>
        public Func<int, bool> IsBoundary { get; set; }
    }

    /// <summary>
    /// The grammar checks that need no AI, each a rule with an id like the structure checks. A check is here only where it
    /// can be nearly sure, so what it can't tell apart it leaves alone. Not part of Lint Topic yet.
    /// </summary>
    public static partial class GrammarCheck
    {
        public const string Doubled = "grammar:doubled-word", Article = "grammar:a-an", Spacing = "grammar:spacing", Capital = "grammar:capital",
            EndMark = "grammar:end-mark", Spelling = "grammar:spelling", Confused = "grammar:confused-word", Apostrophe = "grammar:apostrophe",
            Agreement = "grammar:agreement", VerbForm = "grammar:verb-form", NounNumber = "grammar:noun-number", MissingWord = "grammar:missing-word";
        // Ids of their own for the corrections that rest on a judgment about the words around them, so each is proven by itself.
        public const string SpellingGuess = "grammar:spelling-by-common-word", ConfusedByPlace = "grammar:confused-word-by-place", Possessive = "grammar:possessive",
            VerbAfterHave = "grammar:verb-form-after-have", VerbElsewhere = "grammar:verb-form-by-place";
        public const string Demonstrative = "grammar:demonstrative", SentenceVerb = "grammar:agreement-at-start", AuxiliaryForm = "grammar:verb-form-after-auxiliary";
        public const string RepeatedPhrase = "grammar:repeated-phrase", TwoWords = "grammar:one-word-or-two", LookAlike = "grammar:look-alike-word",
            MethodSpace = "grammar:space-after-method", ProductName = "grammar:product-name";
        public const string Abbreviation = "grammar:abbreviation", Punctuation = "grammar:punctuation", KnownCasing = "grammar:known-casing";

        private static readonly Regex Word = new Regex(@"(?<![\w./\\@#$_-])\p{L}+(?:['’]\p{L}+)*(?![\w/\\@_-]|\.\w)", RegexOptions.Compiled);
        private static readonly Regex Twice = new Regex(@"(?<![\w.'’-])(?<w>\p{L}+)(?<gap>\s+)\k<w>(?![\w'’-]|\.\w)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex AAn = new Regex(@"(?<![\w.'’-])(?<a>a|an|A|An)(?=\s+(?<next>[\p{L}\p{N}]+))", RegexOptions.Compiled);
        private static readonly Regex SpaceBeforeMark = new Regex(@"(?<=[\p{L}\p{N}\)""’”])[ \u00A0]+(?=[,;](?:\s|$)|[:!?.](?:\s*$|\s+\p{Lu}))", RegexOptions.Compiled);
        private static readonly Regex NoSpaceAfter = new Regex(@"(?<=\b\p{L}\p{Ll}+[,;])(?=\p{L}{2})|(?<=(?<![\w.])\p{Ll}{3,}\.)(?=\p{Lu}\p{Ll}+(?![\w.(]))", RegexOptions.Compiled);
        private static readonly Regex Spaces = new Regex(@"(?<=[\p{L}\p{N},;\)]) {2,}(?=[\p{L}\p{N}])", RegexOptions.Compiled);
        private static readonly Regex InsideBrackets = new Regex(@"(?<=\() +(?=[\p{L}\p{N}])|(?<=[\p{L}\p{N}]) +(?=\))", RegexOptions.Compiled);
        private static readonly Regex SentenceStart = new Regex(@"(?:^|(?<=[\p{Ll}\)""”]{2}[.!?]\s+)|(?<=\d\.\d\.\s+))(?<w>\p{Ll}+)(?![\w.'’/\\@:(_-])", RegexOptions.Compiled);
        // Pairs where the words around them settle which one is meant.
        private static readonly Tuple<Regex, string>[] Pairs =
        {
            Pair(@"\bits(?=\s+(?:a|an|the|not|been|also|possible|important|recommended)\b)", "it's"),
            Pair(@"\bit['’]s(?=\s+own\b)", "its"),
            Pair(@"(?<=\b(?:more|less|fewer|rather|other|larger|smaller|higher|lower|greater|newer|older|earlier|later|faster|slower|longer|shorter)\s+(?:\w+\s+)?)then\b", "than"),
            Pair(@"\btheir(?=\s+(?:is|are|was|were)\b)", "there"),
            Pair(@"\byour(?=\s+(?:going|not|able|done|ready)\b)", "you're"),
            Pair(@"(?<=\b(?:could|should|would|must|might)\s+)of\b", "have"),
            Pair(@"(?<=\b(?:make|makes|made)\s+)shure\b", "sure"),
            Pair(@"\bto(?=\s+(?:large|small|long|short|many|much|slow|fast|big|high|low)\s+(?:to|for)\b)", "too"),
            Pair(@"\bits(?=\s+(?:enabled|disabled|installed|checked|called)(?:\s+(?:by|when|on|in)\b|[.,!]|$))", "it's"),
            Pair(@"\byou['’]re(?=\s+(?:own|token|password|account|profile|changes|screen|desired)\b)", "your"),
            Pair(@"\byour(?=\s+on\s+(?:Windows|macOS|Linux)\b)", "you're"),
            Pair(@"\bthere(?=\s+(?:turn|own)\b)", "their"),
            Pair(@"\bwho['’]s(?=\s+(?:entry|account|own|name)\b)", "whose"),
            Pair(@"(?<=,\s*|\band\s+)than(?=\s+(?:save|click|select|check|run|press|enter|open|choose)\b)", "then"),
            Pair(@"\bweather(?=\s+(?:the|to|a|an|you|it|or|two)\b)", "whether"),
            Pair(@"\bbellow\b", "below"),
            Pair(@"\bit['’]s(?=\s+(?:memory|strategy|contents|settings|value|full\s+name)\b)", "its"),
            Pair(@"(?<=^|[.!?]\s+)lets(?=\s+(?:open|start|say|look|take|see)\b)", "let's"),
            Pair(@"(?<=\b(?:might|could|will|can|to|would|may|you)\s+)loose(?=\s+(?:settings|data|your|access|changes|the|them|it|all)\b)", "lose"),
            Pair(@"(?<=\b(?:will|can|may|might|not)\s+)effect(?!\s+(?:a\s+)?change)\b", "affect"),
        };
        private static readonly Regex PhraseThenPreposition = new Regex(@"\b(?:turn(?:s|ed)?|switch(?:es|ed)?|log(?:s|ged)?|sign(?:s|ed)?|carr(?:y|ies|ied))\s+(?:on|in)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Abbreviated = new Regex(@"\b(?:Nos?|e\.g|i\.e|vs|etc|approx|incl|Fig|Mr|Mrs|Dr|St)\.\s+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex SaysSomething = new Regex(@"[.!?]\s|\b(?:is|are|was|were|be|been|can|cannot|will|would|may|might|must|should|could|has|have|had|does|do|if|when|you|we|it|they)\b|^\s*(?:The|This|These|A|An|To|Click|Select|Choose|Enter|Press|Type|Open|Use|Go|Make|For|In|After|Before)\b|\b(?:the|your)\b.*\b(?:the|your)\b", RegexOptions.IgnoreCase);
        private static readonly HashSet<string> TwiceIsFine = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "that", "had", "is", "do", "very", "no", "so", "bye" };
        private static readonly Regex VowelSoundConsonant = new Regex(@"^(?:hour|honest|honor|honour|heir)", RegexOptions.IgnoreCase);
        private static readonly HashSet<string> SaidAsLetters = new HashSet<string>("AI FTP HDMI HTML HTTP LED MFA NFS RSA SD SDK SMS SMTP SSD SSH XML XSS".Split(' '));
        private static readonly Regex ConsonantSoundVowel = new Regex(@"^(?:uni(?!m|n)|use|usa|usu|uti|ubi|ukr|eu|ewe|one(?!r)|once|url|uuid|utf)", RegexOptions.IgnoreCase);

        private static Tuple<Regex, string> Pair(string pattern, string right) { return Tuple.Create(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled), right); }

        internal static string Says(string rule)
        {
            switch (rule)
            {
                case Doubled: return "This word is written twice.";
                case Article: return "Use \"a\" before a consonant sound and \"an\" before a vowel sound.";
                case Spacing: return "Check the spacing here.";
                case Capital: return "Start the sentence with a capital letter.";
                case EndMark: return "The sentence has no period.";
                case Spelling:
                case SpellingGuess: return "This word is misspelled.";
                case Abbreviation: return "Check the punctuation of this abbreviation.";
                case Punctuation: return "Use one punctuation mark here.";
                case KnownCasing: return "Check the capitals in this word.";
                case Confused:
                case ConfusedByPlace: return "This looks like the wrong word.";
                case Apostrophe:
                case Possessive: return "Check the apostrophe.";
                case Demonstrative: return "Check that \"this\" or \"these\" matches the noun.";
                case SentenceVerb:
                case Agreement: return "The verb does not agree with its subject.";
                case AuxiliaryForm:
                case VerbForm:
                case VerbAfterHave:
                case VerbElsewhere: return "Use another form of this verb.";
                case NounNumber: return "Check whether this noun is singular or plural.";
                case MissingWord: return "A word is missing.";
                case RepeatedPhrase: return "The same words are written twice.";
                case TwoWords: return "Check whether this is one word or two.";
                case LookAlike: return "This looks like the wrong word.";
                case MethodSpace: return "A space is missing.";
                case ProductName: return "Check the capitals in this name.";
                default: return null;
            }
        }

        public static List<GrammarFinding> Of(string text, GrammarContext context)
        {
            var found = new List<GrammarFinding>();
            Action<string, int, int, string> add = (rule, start, length, replacement) =>
            {
                if (context.IsProtected != null && Enumerable.Range(start, Math.Max(1, length)).Any(i => i < text.Length && context.IsProtected(i))) return;
                // A space beside a slash, a hyphen, a variable or the edge of inline markup may be the markup's.
                if (rule == Spacing && (Enumerable.Range(start - 1, length + 2).Any(i => i >= 0 && i < text.Length && "/\\-\u2013\u2014\uFFFC".IndexOf(text[i]) >= 0)
                    || context.IsBoundary != null && Enumerable.Range(start, length + 1).Any(context.IsBoundary))) return;
                // A fragment owes no capital, no period and no small word.
                if (!context.IsParagraph && (rule == Capital || rule == EndMark || rule == MissingWord)) return;
                if (Antipattern(text, rule, start, length)) return;
                // Where the noun is what's wrong, "these" before it is left as it is.
                if (rule == Demonstrative && found.Any(f => f.RuleId == NounNumber && f.Start > start && f.Start <= start + length + 16)) return;
                if (found.Any(f => start <= f.Start + f.Length && f.Start <= start + length)) return;
                found.Add(new GrammarFinding { RuleId = rule, Start = start, Length = length, Replacement = replacement });
            };
            Func<string, bool> name = w => Corrections.IsTechnicalName(Corrections.Key(w)) || context.IsName != null && context.IsName(w);

            foreach (Match m in Twice.Matches(text))
            {
                var first = m.Groups["w"].Value;
                // "Set up sales Sales" runs two titles together, and "turned on on the card" is a phrase and its preposition.
                if (TwiceIsFine.Contains(first) ||char.IsUpper(text[m.Index + m.Length - first.Length]) || PhraseThenPreposition.IsMatch(text.Substring(0, m.Index + first.Length))) continue;
                add(Doubled, m.Groups["w"].Index + first.Length, m.Length - first.Length, "");
            }

            foreach (Match m in AAn.Matches(text))
            {
                var next = m.Groups["next"].Value;
                // Initials a reader says letter by letter, and "AI", take "an" whether or not the dictionary knows them.
                if (m.Groups["a"].Value.Length == 1 && SaidAsLetters.Contains(next)) { add(Article, m.Index, 1, m.Groups["a"].Value + "n"); continue; }
                var vowel = VowelSound(next);
                if (vowel == null) continue;
                // How a name or a word the dictionary lacks is said can't be told from its letters.
                if (Corrections.IsTechnicalName(Corrections.Key(next)) || context.Spelling == null || context.Spelling.IsWord(next, context.Language) != true) continue;
                var a = m.Groups["a"].Value;
                // Amps and parts are called "A".
                if (a == "A" && Regex.IsMatch(text.Substring(0, m.Index), @"(?:\d|\bPart|\bor|\band) $")) continue;
                // "A another" has a word too many, not the wrong article.
                if (next == "another") continue;
                // "An x64 device", "an HTML5 player" and "an RJ45 port" are said letter by letter.
                if (a.Length == 2 && "aefhilmnorsx".IndexOf(char.ToLowerInvariant(next[0])) >= 0 && (next.Any(char.IsDigit) || next.Skip(1).Any(char.IsUpper))) continue;
                // "A" opening a clause can be a letter or a label.
                if (vowel == true && a.Length == 1) add(Article, m.Index, 1, a + "n");
                else if (vowel == false && a.Length == 2) add(Article, m.Index, 2, a.Substring(0, 1));
            }

            foreach (Match m in SpaceBeforeMark.Matches(text)) add(Spacing, m.Index, m.Length, "");
            foreach (Match m in Spaces.Matches(text)) add(Spacing, m.Index, m.Length, " ");
            foreach (Match m in InsideBrackets.Matches(text)) add(Spacing, m.Index, m.Length, "");
            foreach (Match m in NoSpaceAfter.Matches(text)) add(Spacing, m.Index, 0, " ");

            foreach (var pair in Pairs)
                foreach (Match m in pair.Item1.Matches(text))
                    add(Confused, m.Index, m.Length, Cased(m.Value, pair.Item2));

            foreach (Match m in Word.Matches(text))
            {
                var typed = Corrections.Contraction(m.Value);
                if (typed != null && !m.Value.Skip(1).Any(char.IsUpper) && !name(m.Value)) add(Apostrophe, m.Index, m.Length, Cased(m.Value, typed));
            }

            foreach (Match m in Word.Matches(text))
            {
                var word = m.Value;
                if (word.Length < 3 || word.Skip(1).Any(char.IsUpper) || name(word)) continue;
                var startsSentence = SentenceStart.IsMatch(text.Substring(0, m.Index) + word.ToLowerInvariant()) && Regex.IsMatch(text.Substring(0, m.Index), @"(?:^\s*|[.!?]\s+)$");
                if (char.IsUpper(word[0]) && !startsSentence) continue;
                if (context.Spelling == null || context.Spelling.IsWord(word, context.Language) != false) continue;
                if (context.Spelling.IsWord(char.ToUpperInvariant(word[0]) + word.Substring(1), context.Language) == true) continue;   // a name that takes a capital
                // A listed misspelling, or the one near word when the slip is two swapped letters or a letter doubled or
                // undoubled. Any other near word takes a tool's name for a typo ("restic" for "rustic").
                var close = context.Spelling.Suggest(word, context.Language).Where(s => s.IndexOf(' ') < 0 && s.IndexOf('-') < 0 && s.IndexOf('\'') < 0 && s.IndexOf('’') < 0).ToList();
                // A British spelling is a style choice.
                if (close.Count > 0 && British(word, close[0])) continue;
                var near = close.FirstOrDefault(s => Corrections.IsListedMisspelling(word, s));
                var guessed = near == null;
                if (near == null && (word.Length >= 4 || word == "wil") && !GrammarLexicon.Common.Contains(word.ToLowerInvariant()))
                {
                    // The one common word a single slip away. A tool's name is near none ("restic" and "rustic"), and a slip
                    // rarely takes the first letter ("strace" isn't "trace").
                    var low = word.ToLowerInvariant();
                    var common = GrammarLexicon.Common.Where(c => c[0] == low[0] && Math.Abs(c.Length - low.Length) <= 1 && RunText.Distance(low, c) == 1
                        // Another form of a word the dictionary lacks is a term ("linkifiers", "timezones", "namespaced").
                        && c + "s" != low && c + "d" != low && c != low + "s" && !(c.Length == low.Length && c.Substring(0, c.Length - 1) == low.Substring(0, low.Length - 1))).ToList();
                    // Swapped letters and a letter doubled or undoubled are the slips typing makes most.
                    var slips = common.Where(c => c.Length >= low.Length && Slip(low, c)).ToList();
                    if (slips.Count > 0) common = slips;
                    // One letter for another in four is as often another word ("jank" and "jack").
                    if (common.Count == 1 && (low.Length >= 5 || slips.Count == 1) && (slips.Count == 1 || close.Contains(common[0]))) near = common[0];
                }
                if (near != null) add(guessed ? SpellingGuess : Spelling, m.Index, m.Length, Cased(word, near));
            }

            Casing(text, context, add);

            Phrases(text, context, add);

            var words = new GrammarText(text, context.IsProtected);
            Verbs(words, add);
            ConfusedWords(words, add);
            NounNumbers(words, add);
            MissingWords(words, add);
            // The plain agreement check is not shown to the writer, so it claims a place only after these.
            Demonstratives(words, context, add);
            SentenceAgreement(words, context, add);
            AuxiliaryForms(words, context, add);
            Agreements(words, context, add);

            // A text that opens with a space has something before it, such as a variable.
            foreach (Match m in SentenceStart.Matches(text))
            {
                var word = m.Groups["w"].Value;
                if (word.Length < 2 || Corrections.IsTechnicalName(Corrections.Key(word)) || context.Spelling == null || context.Spelling.IsWord(word, context.Language) != true) continue;
                var before = text.Substring(0, m.Index);
                // A label that ends in a question mark, an abbreviation such as "Whse.", and a definition that opens "means".
                if (Abbreviated.IsMatch(before) || Regex.IsMatch(before, @"\p{Ll} \p{Lu}\p{Ll}*\?\s+$|\p{Ll} (?:Whse|Qty|Acc|Amt|Gen|Bal|Ref)\.\s+$") || m.Index == 0 && word == "means") continue;
                // A list item or a fragment that opens in lowercase ends in no sentence mark.
                // A long paragraph that opens as a sentence does is one, with or without its period.
                if (m.Index == 0 && !Regex.IsMatch(text, @"[.!?][""”)]?\s*$")
                    && !(context.IsParagraph && Regex.IsMatch(text, @"^(?:to|when|and|the|this|these|if|you|it|for|after|before|once)(?:\s+\S+){7,}") && !Regex.IsMatch(text, @"(?:[,;:]|\b(?:and|or))\s*$"))) continue;
                add(Capital, m.Groups["w"].Index, 1, char.ToUpperInvariant(word[0]).ToString());
            }

            var end = text.TrimEnd();
            if (context.IsParagraph && end.Length > 0 && char.IsLetterOrDigit(end[end.Length - 1]) && Regex.Matches(end, @"\S+").Count >= 7
                && Regex.IsMatch(end, @"^\s*\p{Lu}") && !IsTitle(end) && !Regex.IsMatch(end, @"(?:^\s*(?:Figure|Table)\b|\b(?:and|or)$)")
                // A file name or address takes no period after it, and a line with no verb is a heading or a label.
                && !Regex.IsMatch(end, @"\S[./\\_=]\S*$") && SaysSomething.IsMatch(end)
                // A line that leads into what follows it, such as "by running" or "the following".
                && !Regex.IsMatch(end, @"\b(?:to|from|by|with|of|for|as|at|the|a|an|is|are|run|enter|running|entering|following|follows)$", RegexOptions.IgnoreCase))
                add(EndMark, end.Length, 0, ".");
            return found.OrderBy(f => f.Start).ToList();
        }

        // Most of its longer words take a capital, as a heading or a link's title does.
        private static bool IsTitle(string text)
        {
            var words = Regex.Matches(text, @"(?<![\w-])\p{L}{4,}").Cast<Match>().Skip(1).Select(m => m.Value).ToList();
            return words.Count > 1 && words.Count(w => char.IsUpper(w[0])) * 2 > words.Count;
        }

        private static bool British(string word, string american)
        {
            var w = word.ToLowerInvariant();
            var a = american.ToLowerInvariant();
            return w.Replace("our", "or") == a || w.Replace("tre", "ter") == a || Regex.Replace(w, "is(e|ed|es|er|ers|ing|ation|ations)$", "iz$1") == a || Regex.Replace(w, "ll(ed|ing|er)$", "l$1") == a;
        }

        // The plain form of a listed verb written with an ending it can't take here, or null.
        private static string Plain(string v)
        {
            var forms = new List<string>();
            if (v.EndsWith("s", StringComparison.Ordinal)) forms.Add(v.Substring(0, v.Length - 1));
            if (v.EndsWith("es", StringComparison.Ordinal)) forms.Add(v.Substring(0, v.Length - 2));
            if (v.EndsWith("ies", StringComparison.Ordinal)) forms.Add(v.Substring(0, v.Length - 3) + "y");
            if (v.Length > 4 && v.EndsWith("ed", StringComparison.Ordinal))
            {
                forms.Add(v.Substring(0, v.Length - 2));
                forms.Add(v.Substring(0, v.Length - 1));
            }
            if (v.Length > 4 && v.EndsWith("ing", StringComparison.Ordinal))
            {
                var stem = v.Substring(0, v.Length - 3);
                forms.Add(stem);
                forms.Add(stem + "e");
                if (stem[stem.Length - 1] == stem[stem.Length - 2]) forms.Add(stem.Substring(0, stem.Length - 1));
            }
            return Corrections.GrammarVerbs.Contains(v) ? null : forms.FirstOrDefault(Corrections.GrammarVerbs.Contains);
        }

        private static string Third(string v)
        {
            if (v.EndsWith("ss", StringComparison.Ordinal) || v.EndsWith("ch", StringComparison.Ordinal) || v.EndsWith("sh", StringComparison.Ordinal) || v.EndsWith("x", StringComparison.Ordinal)) return v + "es";
            if (v.Length > 1 && v.EndsWith("y", StringComparison.Ordinal) && "aeiou".IndexOf(v[v.Length - 2]) < 0) return v.Substring(0, v.Length - 1) + "ies";
            return v + "s";
        }

        /// <summary>Whether a word is said with a vowel sound first; null when the spelling doesn't settle it.</summary>
        private static bool? VowelSound(string word)
        {
            if (char.IsDigit(word[0])) return null;
            // A short word in capitals may be read as letters or as a word.
            if (word.Length > 1 && word.All(char.IsUpper)) return "AEIO".IndexOf(word[0]) >= 0 ? true : (bool?)null;
            if (word.Length == 1) return null;
            if (VowelSoundConsonant.IsMatch(word)) return true;
            if (ConsonantSoundVowel.IsMatch(word)) return false;
            if (char.ToLowerInvariant(word[0]) == 'u') return word.StartsWith("un", StringComparison.OrdinalIgnoreCase) || word.StartsWith("up", StringComparison.OrdinalIgnoreCase) ? true : (bool?)null;
            return "aeio".IndexOf(char.ToLowerInvariant(word[0])) >= 0;
        }

        private static string Cased(string was, string now)
        {
            return char.IsUpper(was[0]) ? char.ToUpperInvariant(now[0]) + now.Substring(1) : now;
        }

        // Two neighboring letters swapped, or one of a double letter missing or extra.
        private static bool Slip(string a, string b)
        {
            if (a.Length == b.Length)
            {
                var i = 0;
                while (i < a.Length && a[i] == b[i]) i++;
                return i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && a.Substring(i + 2) == b.Substring(i + 2);
            }
            var longer = a.Length > b.Length ? a : b;
            var shorter = a.Length > b.Length ? b : a;
            if (longer.Length != shorter.Length + 1) return false;
            for (var i = 1; i < longer.Length; i++)
                if (longer[i] == longer[i - 1] && longer.Remove(i, 1) == shorter) return true;
            return false;
        }
    }
}

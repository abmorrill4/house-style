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
        public string Level { get { return RuleId == GrammarCheck.EndMark || RuleId == GrammarCheck.Doubled ? "Warning" : "Error"; } }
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
        // What the case check (FlareAI.Bench cases) switches off to see that an exception earns its place: a pattern run in
        // place of one of the checks', and one of a check's antipatterns.
        internal Func<Regex, Regex> Instead;
        internal string Without;
        internal Regex Use(Regex pattern) { return Instead == null ? pattern : Instead(pattern) ?? pattern; }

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
        public const string Doubled = "grammar:doubled-word", Article = "grammar:a-an", Spacing = "grammar:spacing",
            EndMark = "grammar:end-mark", Spelling = "grammar:spelling", Confused = "grammar:confused-word", Apostrophe = "grammar:apostrophe",
            VerbForm = "grammar:verb-form", NounNumber = "grammar:noun-number", MissingWord = "grammar:missing-word";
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
        private static readonly Regex SentenceStart = new Regex(@"(?:^|(?<=[\p{Ll}\)""”]{2}[.!?]\s+)|(?<=\d\.\d\.\s+))(?<w>\p{Ll}+)", RegexOptions.Compiled);
        // Pairs where the words around them settle which one is meant.
        private static readonly Tuple<Regex, string>[] Pairs =
        {
            Pair(@"\bits(?=\s+(?:a|an|the|not|been|also|possible|important|recommended)\b)", "it's"),
            Pair(@"\bit['’]s(?=\s+own\b)", "its"),
            Pair(@"(?<=\b(?:more|less|fewer|rather|other|larger|smaller|higher|lower|greater|newer|older|earlier|later|faster|slower|longer|shorter)\s+(?:\w+\s+)?)then(?=\s+(?:the|a|an|one|two|three|\d|that|those|these|this|its|their|usual|expected|ever|before|necessary|needed)\b)", "than"),
            Pair(@"\btheir(?=\s+(?:is|are|was|were)\b)", "there"),
            Pair(@"\byour(?=\s+(?:going\s+to|not\s|able\s+to|done(?=\s*(?:[.!,]|$|with\b))|ready\s+(?:to|for)\b))", "you're"),
            Pair(@"(?<=\b(?:could|should|would|must|might)\s+)of\b(?!\s+course\b)", "have"),
            Pair(@"(?<=\b(?:make|makes|made)\s+)shure\b", "sure"),
            Pair(@"(?<=\b(?:is|are|was|were|be|being|seems?|looks?|far|it['’]s)\s+)to(?=\s+(?:large|small|long|short|many|much|slow|fast|big|high|low)\s+(?:to|for)\b)", "too"),
            Pair(@"\bits(?=\s+(?:enabled|disabled|installed|checked|called)(?:\s+(?:by|when|on|in)\b|[.,!]|$))", "it's"),
            Pair(@"\byou['’]re(?=\s+(?:own|token|password|account|profile|changes|screen|desired)\b)", "your"),
            Pair(@"\byour(?=\s+on\s+(?:Windows|macOS|Linux)\b)", "you're"),
            Pair(@"\bthere(?=\s+(?:turn|own)\b)", "their"),
            Pair(@"\bwho['’]s(?=\s+(?:entry|account|own|name)\b)", "whose"),
            Pair(@"(?<=,\s*|\band\s+)than(?=\s+(?:save|click|select|check|run|press|enter|open|choose)\b)", "then"),
            Pair(@"(?<=\b(?:check|checks|checking|determine|determines|see|ask|decide|decides|know|verify|verifies|choose|indicate|indicates|specify|specifies)\s+)weather(?=\s+(?:the|to|a|an|you|it|two)\b)|\bweather(?=\s+or\s+not\b)", "whether"),
            Pair(@"\bbellow\b", "below"),
            Pair(@"\bit['’]s(?=\s+(?:memory|strategy|contents|settings|value|full\s+name)\b)", "its"),
            Pair(@"(?<=^|[.!?]\s+)lets(?=\s+(?:open|start|say|look|take|see)\b)", "let's"),
            Pair(@"(?<=\b(?:might|could|will|can|to|would|may|you)\s+)loose(?=\s+(?:settings|data|your|access|changes|the|them|it|all)\b)", "lose"),
            Pair(@"(?<=\b(?:will|can|may|might|not)\s+)effect(?!\s+(?:(?:a|an|the|these|those|this|that|any|some|such|your)\s+)?(?:\w+\s+)?(?:change|changes|improvement|improvements|transition|transfer|repair|repairs|reconciliation|savings|reduction|increase|outcome|result|cure)\b)\b", "affect"),
        };
        private static readonly Regex Quoted = new Regex("[\"\u201C][^\"\u201C\u201D]*\\s[^\"\u201C\u201D]*\\s[^\"\u201C\u201D]*[\"\u201D]", RegexOptions.Compiled);
        private static readonly Regex PhraseThenPreposition = new Regex(@"\b(?:turn(?:s|ed)?|switch(?:es|ed)?|log(?:s|ged)?|sign(?:s|ed)?|carr(?:y|ies|ied))\s+(?:on|in)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // The verb may stand off from its "on" or "in": "Turn the Wi-Fi on on your phone".
        private static readonly Regex VerbBeforeOnOrIn = new Regex(@"\b(?:turn|switch|log|sign|zoom|opt|plug|fill|type|check|drop|hand|tune|join|kick|phone|load)(?:s|es|ed|ged|ing|ging)?\b[^.!?;]*\b(?:on|in)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex AfterThen = new Regex(@"\bthen\s+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex SaysSomething = new Regex(@"[.!?]\s|\b(?:is|are|was|were|be|been|can|cannot|will|would|may|might|must|should|could|has|have|had|does|do|if|when|you|we|it|they)\b|^\s*(?:The|This|These|A|An|To|Click|Select|Choose|Enter|Press|Type|Open|Use|Go|Make|For|In|After|Before)\b|\b(?:the|your)\b.*\b(?:the|your)\b", RegexOptions.IgnoreCase);
        private static readonly HashSet<string> TwiceIsFine = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "that", "had", "is", "do", "very", "no", "so", "bye" };
        private static readonly Regex Opening = new Regex(@"(?:^|[.!?])\s*$", RegexOptions.Compiled);
        private static readonly Regex NamesALetter = new Regex(@"\b(?:letter|variable|term|value|values|name|character|coefficient|sequence|double|call|write|let)\s+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // Words no article stands before.
        private static readonly HashSet<string> NotAfterArticle = new HashSet<string>(
            "and or of in on to for with at by from as if is are was be been has have had can may will would should must versus than then into onto".Split(' '));
        private static readonly Regex VowelSoundConsonant = new Regex(@"^(?:hour|honest|honor|honour|heir)", RegexOptions.IgnoreCase);
        private static readonly HashSet<string> SaidAsLetters = new HashSet<string>("AI FTP HDMI HTML HTTP LED MFA NFS RSA SD SDK SMS SMTP SSD SSH XML XSS".Split(' '));
        private static readonly Regex ConsonantSoundVowel = new Regex(@"^(?:uni(?!m|n|d(?!irection|imens)|ss|ta)|unanim|unar|use|usa|usu|uti|ubi|ukr|eu|ewe|one(?!r)|once|url|uuid|utf)", RegexOptions.IgnoreCase);

        private static Tuple<Regex, string> Pair(string pattern, string right) { return Tuple.Create(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled), right); }

        private static readonly Regex AfterTitle = new Regex(@"\b(?:Dr|Mr|Mrs|Ms|Prof|St)\.\s+$", RegexOptions.Compiled);
        private const string IdentifierNoun = @"(?:alias|flag|command|function|method|file|column|field|variable|parameter|option|package|library|branch|repository|repo|plugin|lexer|key|tag|keyword|property|table|module|script|class|node|directory|folder)";
        private static readonly Regex IdentifierBefore = new Regex(@"\b(?:" + IdentifierNoun + @"|named|called)\s+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // A field or a column is as often named in words, so only nouns of code follow a name.
        private static readonly Regex IdentifierAfter = new Regex(@"^\s+(?:flag|command|function|method|variable|parameter|package|library|branch|repository|repo|plugin|lexer|matcher|helper|operator|table|attribute)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // "treats dont as a reserved word".
        private static readonly Regex AsKeyword = new Regex(@"^\s+as\s+a\s+(?:reserved\s+word|keyword)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Determiner = new Regex(@"\b(?:the|a|an|its|this|your)\s+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // Words without an apostrophe that are also commands, branches and names.
        private static readonly HashSet<string> NamesWithoutApostrophes = new HashSet<string>(new[] { "whos", "shant", "aint" }, StringComparer.OrdinalIgnoreCase);

        // A word that is there as itself: after a title, in quotation marks, or naming something in code.
        private static bool Literal(string text, int start, int length)
        {
            var before = text.Substring(0, start);
            var after = text.Substring(start + length);
            if (AfterTitle.IsMatch(before) || IdentifierBefore.IsMatch(before)) return true;
            if (before.Length > 0 && "\"\u201C\u2018'`".IndexOf(before[before.Length - 1]) >= 0 || after.Length > 0 && "\"\u201D`".IndexOf(after[0]) >= 0) return true;
            if (before.Count(c => c == '"') % 2 == 1 || before.Count(c => c == '\u201C') > before.Count(c => c == '\u201D')) return true;
            if (AsKeyword.IsMatch(after)) return true;
            return IdentifierAfter.IsMatch(after) && (Determiner.IsMatch(before) || char.IsUpper(text[start]));
        }

        private static bool PronounThenVerb(string text, int at, int length)
        {
            var next = Regex.Match(text.Substring(at + length), @"^\s+(\p{L}+)");
            return next.Success && GrammarLexicon.Bases.ContainsKey(next.Groups[1].Value.ToLowerInvariant())
                && Regex.IsMatch(text.Substring(0, at), @"\b(?:I|you|we|they|it|he|she)\s+$", RegexOptions.IgnoreCase);
        }

        internal static string Says(string rule)
        {
            switch (rule)
            {
                case Doubled: return "This word is written twice.";
                case Article: return "Use \"a\" before a consonant sound and \"an\" before a vowel sound.";
                case Spacing: return "Check the spacing here.";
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
                case SentenceVerb: return "The verb does not agree with its subject.";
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
                if (!context.IsParagraph && (rule == EndMark || rule == MissingWord)) return;
                // "If the queue is longer then wait": the word after "then" is the next step, whatever stands before it.
                if ((rule == VerbForm || rule == VerbElsewhere || rule == VerbAfterHave || rule == AuxiliaryForm) && context.Use(AfterThen).IsMatch(text.Substring(0, start))) return;
                if (Antipattern(text, rule, start, length, context.Without)) return;
                // A sentence in quotation marks is someone's words, or an example of them.
                if (context.Use(Quoted).Matches(text).Cast<Match>().Any(m => start > m.Index && start + length < m.Index + m.Length)) return;
                // Where the noun is what's wrong, "these" before it is left as it is.
                if (rule == Demonstrative && found.Any(f => f.RuleId == NounNumber && f.Start > start && f.Start <= start + length + 16)) return;
                if (found.Any(f => start <= f.Start + f.Length && f.Start <= start + length)) return;
                found.Add(new GrammarFinding { RuleId = rule, Start = start, Length = length, Replacement = replacement });
            };
            Func<string, bool> name = w => Corrections.IsTechnicalName(Corrections.Key(w)) || context.IsName != null && context.IsName(w);

            foreach (Match m in context.Use(Twice).Matches(text))
            {
                var first = m.Groups["w"].Value;
                // "Set up sales Sales" runs two titles together, and "turned on on the card" is a phrase and its preposition.
                if (TwiceIsFine.Contains(first) ||char.IsUpper(text[m.Index + m.Length - first.Length]) || context.Use(PhraseThenPreposition).IsMatch(text.Substring(0, m.Index + first.Length))
                    || context.Use(VerbBeforeOnOrIn).IsMatch(text.Substring(0, m.Index + first.Length))) continue;
                add(Doubled, m.Groups["w"].Index + first.Length, m.Length - first.Length, "");
            }

            foreach (Match m in context.Use(AAn).Matches(text))
            {
                var next = m.Groups["next"].Value;
                // "Part A HTML templates": a capital A is the article only where a sentence starts.
                if (char.IsUpper(m.Groups["a"].Value[0]) && !context.Use(Opening).IsMatch(text.Substring(0, m.Index))) continue;
                // "Type the letter a" and "the term an grows": a letter or a symbol is named, and no noun follows it.
                if (context.Use(NamesALetter).IsMatch(text.Substring(0, m.Index)) || NotAfterArticle.Contains(next.ToLowerInvariant()) && !text.Substring(m.Groups["next"].Index + next.Length).StartsWith("-", StringComparison.Ordinal)
                    || next.EndsWith("s", StringComparison.Ordinal) && GrammarLexicon.Thirds.ContainsKey(next.ToLowerInvariant())) continue;
                // Initials a reader says letter by letter, and "AI", take "an" whether or not the dictionary knows them.
                if (m.Groups["a"].Value.Length == 1 && SaidAsLetters.Contains(next)) { add(Article, m.Index, 1, m.Groups["a"].Value + "n"); continue; }
                var vowel = VowelSound(next, context);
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
                // "An ls command" is said by its letters, and "an converges" is about a term called an.
                else if (vowel == false && a.Length == 2 && next.Length > 2 && !next.EndsWith("s", StringComparison.Ordinal)) add(Article, m.Index, 2, a.Substring(0, 1));
            }

            foreach (Match m in context.Use(SpaceBeforeMark).Matches(text)) add(Spacing, m.Index, m.Length, "");
            foreach (Match m in context.Use(Spaces).Matches(text)) add(Spacing, m.Index, m.Length, " ");
            foreach (Match m in context.Use(InsideBrackets).Matches(text)) add(Spacing, m.Index, m.Length, "");
            foreach (Match m in context.Use(NoSpaceAfter).Matches(text)) add(Spacing, m.Index, 0, " ");

            foreach (var pair in Pairs)
                foreach (Match m in context.Use(pair.Item1).Matches(text))
                    add(Confused, m.Index, m.Length, Cased(m.Value, pair.Item2));

            foreach (Match m in context.Use(Word).Matches(text))
            {
                var typed = Corrections.Contraction(m.Value);
                // "Cant" and "wont" are words of their own, except between a pronoun and a verb: "you cant save".
                if (typed != null && !NamesWithoutApostrophes.Contains(m.Value) && !Literal(text, m.Index, m.Length) && !(char.IsUpper(m.Value[0]) && !Opening.IsMatch(text.Substring(0, m.Index))) && (!m.Value.Equals("cant", StringComparison.OrdinalIgnoreCase) && !m.Value.Equals("wont", StringComparison.OrdinalIgnoreCase) || PronounThenVerb(text, m.Index, m.Length)) && !m.Value.Skip(1).Any(char.IsUpper) && !name(m.Value)) add(Apostrophe, m.Index, m.Length, Cased(m.Value, typed));
            }

            foreach (Match m in context.Use(Word).Matches(text))
            {
                var word = m.Value;
                if (word.Length < 3 || word.Skip(1).Any(char.IsUpper) || name(word) || Literal(text, m.Index, m.Length)) continue;
                var startsSentence = context.Use(SentenceStart).IsMatch(text.Substring(0, m.Index) + word.ToLowerInvariant()) && Regex.IsMatch(text.Substring(0, m.Index), @"(?:^\s*|[.!?]\s+)$");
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
            Demonstratives(words, context, add);
            SentenceAgreement(words, context, add);
            AuxiliaryForms(words, context, add);

            var end = text.TrimEnd();
            if (context.IsParagraph && end.Length > 0 && char.IsLetterOrDigit(end[end.Length - 1]) && Regex.Matches(end, @"\S+").Count >= 7
                && Regex.IsMatch(end, @"^\s*\p{Lu}") && !IsTitle(end) && !Regex.IsMatch(end, @"(?:^\s*(?:Figure|Table)\b|\b(?:and|or)$)")
                // A file name or address takes no period after it, and a line with no verb is a heading or a label.
                && !Regex.IsMatch(end, @"\S[./\\_=]\S*$") && context.Use(SaysSomething).IsMatch(end)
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
        private static bool? VowelSound(string word, GrammarContext context)
        {
            if (char.IsDigit(word[0])) return null;
            // A short word in capitals may be read as letters or as a word.
            if (word.Length > 1 && word.All(char.IsUpper)) return "AEIO".IndexOf(word[0]) >= 0 ? true : (bool?)null;
            if (word.Length == 1) return null;
            if (context.Use(VowelSoundConsonant).IsMatch(word)) return true;
            if (context.Use(ConsonantSoundVowel).IsMatch(word)) return false;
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

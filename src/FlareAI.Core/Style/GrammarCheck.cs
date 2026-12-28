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
        /// <summary>The text is a whole paragraph of prose, which ends in a mark.</summary>
        public bool IsParagraph { get; set; }
    }

    /// <summary>
    /// The grammar checks that need no AI, each a rule with an id like the structure checks. A check is here only where it
    /// can be nearly sure, so what it can't tell apart it leaves alone. Not part of Lint Topic yet.
    /// </summary>
    public static partial class GrammarCheck
    {
        public const string Doubled = "grammar:doubled-word", Article = "grammar:a-an", Spacing = "grammar:spacing", Capital = "grammar:capital",
            EndMark = "grammar:end-mark", Spelling = "grammar:spelling", Confused = "grammar:confused-word", Apostrophe = "grammar:apostrophe",
            Agreement = "grammar:agreement", VerbForm = "grammar:verb-form";

        private static readonly Regex Word = new Regex(@"(?<![\w./\\@#$_-])\p{L}+(?:['’]\p{L}+)*(?![\w/\\@_-]|\.\w)", RegexOptions.Compiled);
        private static readonly Regex Twice = new Regex(@"(?<![\w.'’-])(?<w>\p{L}+)(?<gap>\s+)\k<w>(?![\w'’-]|\.\w)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex AAn = new Regex(@"(?<![\w.'’-])(?<a>a|an|A|An)(?=\s+(?<next>[\p{L}\p{N}]+))", RegexOptions.Compiled);
        private static readonly Regex SpaceBeforeMark = new Regex(@"(?<=[\p{L}\p{N}\)""’”])[ \u00A0]+(?=[,;:!?.](?:\s|$))", RegexOptions.Compiled);
        private static readonly Regex NoSpaceAfter = new Regex(@"(?<=\b\p{L}\p{Ll}+[,;])(?=\p{L}{2})|(?<=\b\p{Ll}{3,}\.)(?=\p{Lu}\p{Ll})", RegexOptions.Compiled);
        private static readonly Regex Spaces = new Regex(@"(?<=[\p{L}\p{N}.,;:!?\)]) {2,}(?=[\p{L}\p{N}])", RegexOptions.Compiled);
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
        // A verb right after "can" or "will" takes its plain form. A question opens with the capital, which is left out.
        private static readonly Regex AfterModal = new Regex(@"(?<![\w'’-])(?:can|cannot|can['’]t|could|will|won['’]t|would|should|must|may|might|does not|do not|did not|doesn['’]t|don['’]t)\s+(?:(?:also|not|only|now|then)\s+)?(?<v>[a-z]+)(?![\w'’-]|\.\w)", RegexOptions.Compiled);
        // "you", "they" and "we" where they open a clause, so that they are its subject and not the object of a verb before them.
        private static readonly Regex AfterSubject = new Regex(@"(?:(?:^|[.!?,;]\s+)(?:[Yy]ou|[Tt]hey|[Ww]e)|\b(?:[Ii]f|[Ww]hen|[Bb]efore|[Aa]fter|that|because|[Oo]nce|until|while|and|so|as|then|where|unless)\s+(?:you|they|we))\s+(?:(?:also|now|then|only)\s+)?(?<v>[a-z]+)(?![\w'’-]|\.\w)", RegexOptions.Compiled);
        // One noun after its article, then "are".
        private static readonly Regex OneAre = new Regex(@"(?:^|[.!?,:]\s+)(?:[Tt]he|[Tt]his|[Ee]ach|[Ee]very)\s+(?:(?!(?:and|or|of|in)\b)[\w-]+\s+)?(?<n>[a-z_]+)\s+(?:now\s+)?(?<v>are|were|have)\b|\bThis\s+(?<v>are)\b", RegexOptions.Compiled);
        // "a file that set some" for "sets", and "The display require four" for "requires".
        private static readonly Regex ThatVerb = new Regex(@"\b(?:[Aa]n?|[Tt]he|[Tt]his|[Ee]ach|[Ee]very)\s+(?:[\w./_-]+\s+)?(?<n>[a-z]+)\s+that\s+(?<v>[a-z]+)(?=\s+(?:the|a|an|some|its|their)\b)", RegexOptions.Compiled);
        private static readonly Regex SubjectVerb = new Regex(@"(?:^|[.!?]\s+)(?:The|This|Each|Every|An?)\s+(?:(?!(?:and|or|of|in)\b)[\w-]+\s+)?(?<n>[a-z]+)\s+(?<v>[a-z]+)(?=\s+(?:the|a|an|some|its|their|that|to|\d+|two|three|four|five)\b)", RegexOptions.Compiled);
        private static readonly Regex ToVerb = new Regex(@"(?<![\w'’-])to\s+(?<v>[a-z]+s)(?=\s+(?:the|a|an|this|all|it|them|your|periodic)\b)", RegexOptions.Compiled);
        private static readonly HashSet<string> NotOne = new HashSet<string>("people data criteria children media staff police number rest majority couple pair set group lot bulk half following above below same two three four five six both latter former first last next remaining other team you they we".Split(' '));
        private static readonly Regex ThereIs = new Regex(@"\b[Tt]here\s+(?<v>is)\s+(?=(?:two|three|four|five|six|seven|eight|nine|ten|several|many|multiple)\s+(?:\w+\s+)?\w+s\b)", RegexOptions.Compiled);
        private static readonly Regex Passive = new Regex(@"(?<![\w'’-])(?:(?:be|been|being)\s+(?<v>[a-z]+)(?=(?:\s+(?:to|in|by|for|from|as|with|on|when|before|after)\b|[.,]))|(?:is|are|was|were)\s+(?<v>[a-z]+)(?=\s+by\b))", RegexOptions.Compiled);
        private static readonly Regex WasVerb = new Regex(@"(?<![\w'’-])(?:was|were)\s+(?<v>[a-z]+)(?=[.,](?:\s|$))", RegexOptions.Compiled);
        private static readonly Regex AfterHave = new Regex(@"(?<![\w'’-])(?:have|has|had)\s+(?<v>[a-z]+)(?![\w'’-])", RegexOptions.Compiled);
        private static readonly HashSet<string> TwiceIsFine = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "that", "had", "is", "do", "very", "no", "so", "bye" };
        private static readonly Regex VowelSoundConsonant = new Regex(@"^(?:hour|honest|honor|honour|heir)", RegexOptions.IgnoreCase);
        private static readonly HashSet<string> SaidAsLetters = new HashSet<string>("AI FTP HDMI HTML HTTP LED MFA NFS RSA SD SDK SMS SMTP SSD SSH XML XSS".Split(' '));
        private static readonly Regex ConsonantSoundVowel = new Regex(@"^(?:uni(?!m|n)|use|usa|usu|uti|ubi|ukr|eu|ewe|one(?!r)|once|url|uuid|utf)", RegexOptions.IgnoreCase);

        private static Tuple<Regex, string> Pair(string pattern, string right) { return Tuple.Create(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled), right); }

        public static List<GrammarFinding> Of(string text, GrammarContext context)
        {
            var found = new List<GrammarFinding>();
            Action<string, int, int, string> add = (rule, start, length, replacement) =>
            {
                if (context.IsProtected != null && Enumerable.Range(start, Math.Max(1, length)).Any(i => i < text.Length && context.IsProtected(i))) return;
                if (found.Any(f => start <= f.Start + f.Length && f.Start <= start + length)) return;
                found.Add(new GrammarFinding { RuleId = rule, Start = start, Length = length, Replacement = replacement });
            };
            Func<string, bool> name = w => Corrections.IsTechnicalName(Corrections.Key(w)) || context.IsName != null && context.IsName(w);

            foreach (Match m in Twice.Matches(text))
                if (!TwiceIsFine.Contains(m.Groups["w"].Value)) add(Doubled, m.Groups["w"].Index + m.Groups["w"].Length, m.Length - m.Groups["w"].Length, "");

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

            Action<Group, string, string> verb = (g, rule, right) => { if (right != null && right != g.Value) add(rule, g.Index, g.Length, Cased(g.Value, right)); };
            foreach (Match m in AfterModal.Matches(text))
            {
                var v = m.Groups["v"].Value;
                verb(m.Groups["v"], VerbForm, v == "has" ? "have" : v == "been" ? "be" : Plain(v));
            }
            foreach (Match m in AfterSubject.Matches(text))
            {
                var v = m.Groups["v"].Value;
                verb(m.Groups["v"], Agreement, v == "is" ? "are" : v == "has" ? "have" : v == "was" ? "were" : v.EndsWith("s", StringComparison.Ordinal) ? Plain(v) : null);
            }
            foreach (Match m in OneAre.Matches(text))
            {
                var noun = m.Groups["n"].Value;
                if (noun.Length > 0 && (noun.EndsWith("s", StringComparison.Ordinal) || NotOne.Contains(noun))) continue;
                var v = m.Groups["v"].Value;
                verb(m.Groups["v"], Agreement, v == "are" ? "is" : v == "were" ? "was" : "has");
            }
            foreach (Match m in ThatVerb.Matches(text))
            {
                var noun = m.Groups["n"].Value;
                var v = m.Groups["v"].Value;
                if (!noun.EndsWith("s", StringComparison.Ordinal) && !NotOne.Contains(noun) && Corrections.GrammarVerbs.Contains(v)) verb(m.Groups["v"], Agreement, Third(v));
            }
            foreach (Match m in SubjectVerb.Matches(text))
            {
                var noun = m.Groups["n"].Value;
                var v = m.Groups["v"].Value;
                if (!noun.EndsWith("s", StringComparison.Ordinal) && !NotOne.Contains(noun) && Corrections.SureVerbs.Contains(v)) verb(m.Groups["v"], Agreement, Third(v));
            }
            foreach (Match m in ToVerb.Matches(text)) verb(m.Groups["v"], VerbForm, Plain(m.Groups["v"].Value));
            foreach (Match m in ThereIs.Matches(text)) verb(m.Groups["v"], Agreement, "are");
            foreach (Match m in WasVerb.Matches(text))
            {
                string past;
                if (Corrections.PassiveVerbs.TryGetValue(m.Groups["v"].Value, out past)) verb(m.Groups["v"], VerbForm, past);
            }
            foreach (Match m in Passive.Matches(text))
            {
                string past;
                if (Corrections.PassiveVerbs.TryGetValue(m.Groups["v"].Value, out past)) verb(m.Groups["v"], VerbForm, past);
            }
            foreach (Match m in AfterHave.Matches(text))
            {
                string past;
                if (Corrections.Participles.TryGetValue(m.Groups["v"].Value, out past)) verb(m.Groups["v"], VerbForm, past);
            }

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
                var near = close.FirstOrDefault(s => Corrections.IsListedMisspelling(word, s));
                var slips = word.Length < 4 ? new List<string>() : close.Where(s => Slip(word.ToLowerInvariant(), s.ToLowerInvariant())).ToList();
                // Another word one letter away ("choose" beside "chose" for "chosse") leaves it open which was meant.
                if (near == null && slips.Count == 1 && close.Count(s => RunText.Distance(word.ToLowerInvariant(), s.ToLowerInvariant()) <= 1) == 1) near = slips[0];
                // A British spelling is a style choice.
                if (near != null && close.Contains(Regex.Replace(word, "is(e|ed|es|ing|ation)$", "iz$1")) && Regex.IsMatch(word, "is(e|ed|es|ing|ation)$")) continue;
                // An extra letter may as well be a wrong one, and then another word is meant ("choose" for "chosse").
                if (near != null && near.Length < word.Length && !Corrections.IsListedMisspelling(word, near) && AnotherWordOneLetterAway(word, near, context)) continue;
                if (near != null) add(Spelling, m.Index, m.Length, Cased(word, near));
            }

            var words = new GrammarText(text, context.IsProtected);
            Verbs(words, add);
            Agreements(words, context, add);

            // A text that opens with a space has something before it, such as a variable.
            foreach (Match m in SentenceStart.Matches(text))
            {
                var word = m.Groups["w"].Value;
                if (word.Length < 2 || Corrections.IsTechnicalName(Corrections.Key(word)) || context.Spelling == null || context.Spelling.IsWord(word, context.Language) != true) continue;
                add(Capital, m.Groups["w"].Index, 1, char.ToUpperInvariant(word[0]).ToString());
            }

            var end = text.TrimEnd();
            if (context.IsParagraph && end.Length > 0 && char.IsLetterOrDigit(end[end.Length - 1]) && Regex.Matches(end, @"\S+").Count >= 7
                && Regex.IsMatch(end, @"^\s*\p{Lu}"))
                add(EndMark, end.Length, 0, ".");
            return found.OrderBy(f => f.Start).ToList();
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

        private static bool AnotherWordOneLetterAway(string word, string near, GrammarContext context)
        {
            for (var i = 0; i < word.Length; i++)
                for (var c = 'a'; c <= 'z'; c++)
                {
                    var other = word.Substring(0, i) + c + word.Substring(i + 1);
                    if (c != word[i] && other != near && context.Spelling.IsWord(other, context.Language) == true) return true;
                }
            return false;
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

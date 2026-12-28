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
            EndMark = "grammar:end-mark", Spelling = "grammar:spelling", Confused = "grammar:confused-word",
            Agreement = "grammar:agreement", VerbForm = "grammar:verb-form";

        private static readonly Regex Word = new Regex(@"(?<![\w./\\@#$_-])\p{L}+(?:['’]\p{L}+)*(?![\w/\\@_-]|\.\w)", RegexOptions.Compiled);
        private static readonly Regex Twice = new Regex(@"(?<![\w.'’-])(?<w>\p{L}+)(?<gap>\s+)\k<w>(?![\w'’-]|\.\w)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex AAn = new Regex(@"(?<![\w.'’-])(?<a>a|an|A|An)(?=\s+(?<next>[\p{L}\p{N}]+))", RegexOptions.Compiled);
        private static readonly Regex SpaceBeforeMark = new Regex(@"(?<=[\p{L}\p{N}\)""’”])[ \u00A0]+(?=[,;:!?.](?:\s|$))", RegexOptions.Compiled);
        private static readonly Regex NoSpaceAfter = new Regex(@"(?<=\b\p{Ll}{2,}[,;])(?=\p{L}{2})|(?<=\b\p{Ll}{3,}\.)(?=\p{Lu}\p{Ll})", RegexOptions.Compiled);
        private static readonly Regex SentenceStart = new Regex(@"(?:^|(?<=[\p{Ll}\)""”]{2}[.!?]\s+))(?<w>\p{Ll}+)(?![\w.'’/\\@:(_-])", RegexOptions.Compiled);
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
        };
        private static readonly HashSet<string> TwiceIsFine = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "that", "had", "is", "do", "very", "no", "so", "bye" };
        private static readonly Regex VowelSoundConsonant = new Regex(@"^(?:hour|honest|honor|honour|heir)", RegexOptions.IgnoreCase);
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
            foreach (Match m in NoSpaceAfter.Matches(text)) add(Spacing, m.Index, 0, " ");

            foreach (var pair in Pairs)
                foreach (Match m in pair.Item1.Matches(text))
                    add(Confused, m.Index, m.Length, Cased(m.Value, pair.Item2));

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
                if (near == null && slips.Count == 1) near = slips[0];
                // A British spelling is a style choice.
                if (near != null && close.Contains(Regex.Replace(word, "is(e|ed|es|ing|ation)$", "iz$1")) && Regex.IsMatch(word, "is(e|ed|es|ing|ation)$")) continue;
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

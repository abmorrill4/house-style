using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace FlareAI.Core.Style
{
    // Slips told by the few words around them, product names told by the glossary, and the places a check leaves alone.
    public static partial class GrammarCheck
    {
        /// <summary>One check's sentences, and the places it leaves alone, as grammar-checks.json lists them.</summary>
        public sealed class Listed
        {
            public string Rule;
            /// <summary>A sentence with the slip, and the same sentence corrected.</summary>
            public string[][] Bad;
            /// <summary>Sentences the check says nothing about.</summary>
            public string[] Clean;
            /// <summary>Patterns of text the check never changes.</summary>
            public string[] Antipatterns;
        }

        private static List<Listed> _listed;
        private static Dictionary<string, Regex[]> _leftAlone;

        public static IList<Listed> Examples
        {
            get
            {
                if (_listed != null) return _listed;
                using (var stream = typeof(GrammarCheck).Assembly.GetManifestResourceStream("FlareAI.Core.Style.grammar-checks.json"))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    return _listed = JsonConvert.DeserializeObject<List<Listed>>(reader.ReadToEnd());
            }
        }

        private static bool Antipattern(string text, string rule, int start, int length)
        {
            var all = _leftAlone ?? (_leftAlone = Examples.ToDictionary(e => e.Rule, e => (e.Antipatterns ?? new string[0]).Select(p => new Regex(p)).ToArray(), StringComparer.Ordinal));
            Regex[] patterns;
            return all.TryGetValue(rule, out patterns) && patterns.Any(p => p.Matches(text).Cast<Match>().Any(m => start >= m.Index && start + length <= m.Index + m.Length));
        }

        /// <summary>
        /// How the glossary writes each product name, such as "macOS", by the word in lowercase. A name is a single word with
        /// a capital.
        /// </summary>
        public static Func<string, string> Names(IEnumerable<string> glossary)
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var term in glossary ?? new string[0])
                if (term.Length > 2 && term.All(char.IsLetter) && term.Any(char.IsUpper) && !term.All(char.IsUpper)) names[term] = term;
            return word => { string name; return names.TryGetValue(word, out name) ? name : null; };
        }

        private static Tuple<string, Regex, string> Phrase(string rule, string pattern, string replacement)
        {
            return Tuple.Create(rule, new Regex(pattern, RegexOptions.Compiled), replacement);
        }

        // Each changes the match alone; what tells it is in the look-arounds.
        private static readonly Tuple<string, Regex, string>[] Fixed =
        {
            Phrase(RepeatedPhrase, @"\b(?<p>(?:which|that|it|there) (?:is|are|was)) \k<p>\b", "${p}"),
            Phrase(RepeatedPhrase, @"(?<=\b(?:if|that|when) )(?<p>you) \k<p>\b", "${p}"),
            Phrase(TwoWords, @"(?<=\b(?:to|you|we|can) )setup(?= (?:the|a|an|your|their|this|with)\b)", "set up"),
            Phrase(TwoWords, @"(?<=\b(?:to|can|cannot|you) )login(?= to\b)", "log in"),
            Phrase(LookAlike, @"(?<=\b(?:[Ww]orks?|[Bb]ehaves?) )similar(?= to\b)", "similarly"),
            Phrase(LookAlike, @"(?<=\b[Ff]ix(?:es|ed)? )and(?= (?:issue|bug)(?:[.,;:)]|$| (?:with|in|on|where|that|which|when)\b))", "an"),
            Phrase(LookAlike, @"(?<=\b(?:[Rr]emove|[Dd]elete|[Cc]opy|[Ii]mport|[Ee]xport|[Mm]ove) (?:it |them |files |data )?)form(?= (?:the|a|an|your|this)\b)", "from"),
            Phrase(LookAlike, @"\bspecially(?= (?:if|when)\b)", "especially"),
            Phrase(Possessive, @"(?<=\b(?:[Tt]hose|[Tt]hese) \p{Lu}{2,})['’](?=s (?:have|are|were|can|will)\b)", ""),
            Phrase(LookAlike, @"(?<=\band )it['’]s(?= (?:version|name|history|owner|contents|settings)(?:[.,;)]|$| are\b| were\b))", "its"),
            Phrase(LookAlike, @"(?<=\b(?:see|whether|if) )its(?= (?:complete|finished|correct|successful)(?:[.,;:?!]|$))", "it's"),
            Phrase(LookAlike, @"(?<=\b\p{Ll}+s )it['’]s(?= (?:original|current|previous) )", "its"),
            Phrase(MethodSpace, @"(?<=(?<![\w/])(?:GET|POST|PUT|PATCH|DELETE))(?=/\p{Ll})", " "),
            Phrase(SentenceVerb, @"(?<=(?:^|[.!?,] )[Tt]he (?:user|server|client|system|administrator) )need(?= to\b)", "needs"),
        };

        // "Most schemas does", "other clients needs": the quantifier says the noun is plural.
        private static readonly Regex Quantified = new Regex(@"(?<!\b(?:of|in|for|with|to|on|by|from) )\b(?:[Mm]ost|[Oo]ther|[Mm]any|[Bb]oth) (?!\p{Ll}*(?:ss|us|is|ics|ews|series|species)\b)\p{Ll}+s (?<verb>does|needs|has|is)\b", RegexOptions.Compiled);

        private static void Phrases(string text, GrammarContext context, Action<string, int, int, string> add)
        {
            foreach (var phrase in Fixed)
                foreach (Match m in phrase.Item2.Matches(text))
                    add(phrase.Item1, m.Index, m.Length, m.Result(phrase.Item3));
            foreach (Match m in Twice.Matches(text))
            {
                var first = m.Groups["w"].Value;
                if (TwiceIsFine.Contains(first) && char.IsLower(first[0]) && SlippedRepeat(first, text.Substring(m.Index + m.Length)))
                    add(RepeatedPhrase, m.Index, m.Length, first);
            }
            foreach (Match m in Quantified.Matches(text))
            {
                var verb = m.Groups["verb"];
                var other = verb.Value == "does" ? "do" : verb.Value == "needs" ? "need" : verb.Value == "has" ? "have" : "are";
                add(SentenceVerb, verb.Index, verb.Length, other);
            }
            if (context.AsNamed == null || context.Spelling == null) return;
            foreach (Match m in AnyWord.Matches(text))
            {
                var name = context.AsNamed(m.Value);
                if (name != null && (Composition.InUrlOrPath(text, m.Index) || Composition.InAddress(text, m.Index, m.Index + m.Length))) continue;
                // A heading in capitals keeps them, and a word the dictionary has in lowercase is a word of its own.
                if (name == null || name == m.Value || m.Value.All(char.IsUpper) || context.Spelling.IsWord(m.Value.ToLowerInvariant(), context.Language) == true) continue;
                add(ProductName, m.Index, m.Length, name);
            }
        }
    }
}

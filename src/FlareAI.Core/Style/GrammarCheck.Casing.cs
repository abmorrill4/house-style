using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Style
{
    // Latin abbreviations, doubled marks, and the capitals of acronyms and product names.
    public static partial class GrammarCheck
    {
        // "eg." and "ie:" have lost their dots. "IE" is a browser and is left alone.
        private static readonly Regex Latin = new Regex(@"(?<![\w./\\@#$_{<-])(?:(?<bare>[Ee]g|[Ii]e)\.?(?=[ :,)])|(?<half>[Ee]\.g|[Ii]\.e)(?![.\w]))", RegexOptions.Compiled);
        private static readonly Regex EtCetera = new Regex(@"(?<![\w./-])[Ee]tc(?:\.{2,}|(?=\)|,\s|$))", RegexOptions.Compiled);
        // Two marks where one belongs. An ellipsis and a path keep theirs.
        private static readonly Regex DoubledMark = new Regex(@"(?<=[\p{Ll}\p{N}\)])(?:\.\.|[!?]\.|\. \.|,,)(?=\s|$)", RegexOptions.Compiled);
        private static readonly Regex AnyWord = new Regex(@"(?<![\w./\\@#$_{<-])\p{L}+(?![\w/\\@_}>(]|[.-]\w|://)", RegexOptions.Compiled);

        /// <summary>
        /// How a text and its glossary write each acronym, such as "API", by the word in lowercase. A word written more often
        /// some other way is not one.
        /// </summary>
        public static Func<string, string> Forms(string topic, IEnumerable<string> glossary)
        {
            var all = string.Join(" ", new[] { topic }.Concat(glossary ?? new string[0]).ToArray());
            var forms = Regex.Matches(all, @"(?<![\w./\\@#$_-])\p{L}+(?![\w/\\@_])")
                .Cast<Match>().Select(m => m.Value).GroupBy(w => w.ToLowerInvariant())
                .Select(g => g.GroupBy(w => w).OrderByDescending(f => f.Count()).First().Key)
                // Only an acronym, plural or not, is told by the topic. A name's capitals are a choice.
                .Where(w => w.TrimEnd('s').Length > 1 && w.TrimEnd('s').All(char.IsUpper))
                .ToDictionary(w => w.ToLowerInvariant(), w => w, StringComparer.Ordinal);
            return word => { string form; return forms.TryGetValue(word.ToLowerInvariant(), out form) ? form : null; };
        }

        private static void Casing(string text, GrammarContext context, Action<string, int, int, string> add)
        {
            foreach (Match m in context.Use(Latin).Matches(text))
            {
                var typed = (m.Groups["bare"].Success ? m.Groups["bare"] : m.Groups["half"]).Value;
                add(Abbreviation, m.Index, m.Length, typed.Substring(0, 1) + (char.ToLowerInvariant(typed[0]) == 'e' ? ".g." : ".e."));
            }
            foreach (Match m in context.Use(EtCetera).Matches(text)) add(Abbreviation, m.Index, m.Length, m.Value.Substring(0, 3) + ".");
            foreach (Match m in context.Use(DoubledMark).Matches(text)) add(Punctuation, m.Index, m.Length, m.Value == ",," ? "," : m.Value.Substring(0, 1));
            if (context.Spelling == null) return;
            foreach (Match m in context.Use(AnyWord).Matches(text))
            {
                var word = m.Value;
                if (word.Length < 3) continue;
                // A word quoted by itself is a value to type.
                var end = m.Index + word.Length;
                if (m.Index > 0 && end < text.Length && "'\"".IndexOf(text[end]) >= 0 && text[m.Index - 1] == text[end]) continue;
                // A scheme, a command or a folder is written as typed.
                if (Composition.InUrlOrPath(text, m.Index) || Composition.InAddress(text, m.Index, m.Index + m.Length)) continue;
                // A word the dictionary takes in lowercase, such as "it" or "id", is a word of its own.
                if (context.Spelling.IsWord(word.ToLowerInvariant(), context.Language) != false) continue;
                var right = context.AsWritten == null || word.Any(char.IsUpper) ? null : context.AsWritten(word);
                if (right == null)
                {
                    if (context.Spelling.IsWord(word, context.Language) != false) continue;
                    // The dictionary's first offer differs by its capitals alone.
                    right = context.Spelling.Suggest(word, context.Language).FirstOrDefault();
                    // "Boolean" may be written either way, and "GZip" is one vendor's way. "URL", "macOS" and "GitHub" are not.
                    if (!string.Equals(right, word, StringComparison.OrdinalIgnoreCase)) continue;
                    // A name typed with a capital inside ("CloudFlare") only ever loses it. "WiFi" is not to become "WIFI".
                    var sure = word.Skip(1).Any(char.IsUpper) ? word.Skip(1).Count(char.IsUpper) == 1 && !right.Skip(1).Any(char.IsUpper)
                        : right.TrimEnd('s').All(char.IsUpper) || right.Skip(1).Any(char.IsUpper) && (char.IsLower(right[0]) || !Regex.IsMatch(right, @"\p{Lu}{2}"));
                    if (!sure) continue;
                }
                if (right != word) add(KnownCasing, m.Index, m.Length, right);
            }
        }
    }
}

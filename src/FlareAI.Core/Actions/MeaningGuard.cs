using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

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
        private static readonly Regex Word = new Regex(@"[A-Za-z]+(?:['’][a-z]+)?", RegexOptions.Compiled);
        private static readonly Regex Number = new Regex(@"\d+(?:[.,:]\d+)*|\b(?:(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[- ]?(?:one|two|three|four|five|six|seven|eight|nine))?|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|hundred|thousand)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Grouped = new Regex(@"(?<![\d,.])\d{1,3}(?:,\d{3})+(?![\d,])", RegexOptions.Compiled);
        // Contractions, with and without the apostrophe people leave out, are counted as the words they stand for, so writing
        // them out or adding the apostrophe changes nothing here.
        private static readonly Dictionary<string, string> Contractions = new Dictionary<string, string>
        {
            { "cannot", "can not" }, { "can't", "can not" }, { "cant", "can not" }, { "won't", "will not" }, { "wont", "will not" }, { "shan't", "shall not" },
            { "dont", "do not" }, { "doesnt", "does not" }, { "didnt", "did not" }, { "isnt", "is not" }, { "arent", "are not" }, { "wasnt", "was not" },
            { "werent", "were not" }, { "wouldnt", "would not" }, { "couldnt", "could not" }, { "shouldnt", "should not" }, { "mustnt", "must not" },
            { "mightnt", "might not" }, { "hasnt", "has not" }, { "havent", "have not" }, { "hadnt", "had not" }
        };
        private static readonly HashSet<string> Negations = new HashSet<string> { "not", "no", "never", "nor", "none", "neither", "without" };
        // Dropping one of these changes what the reader may or will do, so a correction may not.
        private static readonly string[] Dropped = { "must", "shall", "should", "may", "might", "can", "could", "will", "would" };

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
        public static string Check(string before, string after, bool inCode = false, string lead = "House Style didn't apply this change because it",
                                   bool correctsOnly = false, IEnumerable<string> terms = null)
        {
            before = before ?? ""; after = after ?? "";
            if (before == after) return null;
            if (inCode) return "House Style left this code as it is. Change it yourself if you need to.";
            var was = Count(before);
            var now = Count(after);
            // A modal gained is the danger ("should" → "must", or a new "must"). One only dropped is usually the style fix
            // itself ("You should click Save" → "Click Save"), so that passes.
            var lost = Modals.Where(m => Get(now, m) < Get(was, m)).ToList();
            var gained = Modals.Where(m => Get(now, m) > Get(was, m)).ToList();
            if (gained.Count > 0)
            {
                var what = lost.Count > 0 ? "changes " + Quote(lost) + " to " + Quote(gained) : "adds " + Quote(gained);
                return lead + " " + what + ", which changes what the text requires or allows. Edit it yourself if that is meant.";
            }
            var names = CodeTerm.Matches(before).Cast<Match>().Select(m => m.Value).Distinct().Where(t => after.IndexOf(t, StringComparison.Ordinal) < 0).ToList();
            if (names.Count > 0)
                return lead + " drops the term " + Quote(names) + ", which looks like a code or API name. Edit it yourself if that is meant.";
            return correctsOnly ? CheckCorrection(before, after, lead, terms) : null;
        }

        private static string CheckCorrection(string before, string after, string lead, IEnumerable<string> terms)
        {
            var gone = Dropped.Where(m => CountOf(after, m) < CountOf(before, m)).ToList();
            if (gone.Count > 0) return lead + " removes " + Quote(gone) + ". Edit it yourself if that is meant.";
            var was = Negated(before);
            var now = Negated(after);
            if (was != now) return lead + (was > now ? " removes" : " adds") + " a \"not\" or other negative. Edit it yourself if that is meant.";
            if (!Numbers(before).SequenceEqual(Numbers(after))) return lead + " changes a number. Edit it yourself if that is meant.";
            var lost = (terms ?? new string[0]).Where(t => !string.IsNullOrEmpty(t) && Uses(after, t) < Uses(before, t)).Distinct().ToList();
            if (lost.Count > 0) return lead + " changes the glossary term " + Quote(lost) + ". Edit it yourself if that is meant.";
            return null;
        }

        /// <summary>The words in lower case, each contraction written out.</summary>
        private static IEnumerable<string> Words(string text)
        {
            foreach (Match m in Word.Matches(text))
            {
                var w = m.Value.ToLowerInvariant().Replace('’', '\'');
                string full;
                if (Contractions.TryGetValue(w, out full)) { }
                else if (w.EndsWith("n't", StringComparison.Ordinal)) full = w.Substring(0, w.Length - 3) + " not";
                else if (w.EndsWith("'ve", StringComparison.Ordinal)) full = w.Substring(0, w.Length - 3) + " have";
                else if (w.EndsWith("'ll", StringComparison.Ordinal)) full = w.Substring(0, w.Length - 3) + " will";
                else full = w;
                foreach (var part in full.Split(' ')) yield return part;
            }
        }

        private static int Negated(string text) { return Words(text).Count(w => Negations.Contains(w)); }

        private static int CountOf(string text, string modal) { return Words(text).Count(w => w == modal); }

        private static List<string> Numbers(string text)
        {
            return Number.Matches(Grouped.Replace(text, m => m.Value.Replace(",", ""))).Cast<Match>()
                         .Select(m => m.Value.ToLowerInvariant().Replace("-", "").Replace(" ", "")).OrderBy(n => n, StringComparer.Ordinal).ToList();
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

        private static int Get(Dictionary<string, int> d, string k) { int n; return d.TryGetValue(k, out n) ? n : 0; }

        private static string Quote(IEnumerable<string> words) { return string.Join(", ", words.Select(w => "\"" + w + "\"").ToArray()); }
    }
}

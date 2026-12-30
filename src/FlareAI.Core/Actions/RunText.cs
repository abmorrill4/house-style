using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// Reading the model's "plain text" for a run: the XML escapes it copies from the fragment it was shown, any markup it
    /// makes up, and whether a run after inline markup still finishes the sentence begun before it.
    /// </summary>
    internal static class RunText
    {
        private static readonly Regex Entity = new Regex(@"&(amp|lt|gt|quot|apos|nbsp|#[0-9]{1,7}|#x[0-9A-Fa-f]{1,6});", RegexOptions.Compiled);
        private static readonly Regex DoubleEscaped = new Regex(@"&amp;(amp|lt|gt|quot|apos|nbsp|#[0-9]{1,7}|#x[0-9A-Fa-f]{1,6});", RegexOptions.Compiled);
        private static readonly Regex TagStart = new Regex(@"<[A-Za-z/!?]", RegexOptions.Compiled);
        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]+(?:['’][\p{L}]+)*", RegexOptions.Compiled);
        private static readonly char[] Ends = { '.', '!', '?' };
        private const string Closers = ",.;:!?)]}\u201D";

        /// <summary>
        /// <paramref name="answer"/> as the text to write in place of <paramref name="old"/>. The model reads the fragment as
        /// XHTML, so it hands back "&amp;amp;" for "&amp;"; writing that would put the escape itself on the page. A topic whose
        /// text really spells out an escape keeps it unless the answer escaped it a second time.
        /// </summary>
        public static string Unescape(string answer, string old)
        {
            if (Entity.IsMatch(old ?? "") && !DoubleEscaped.IsMatch(answer)) return answer;
            return Entity.Replace(answer, Decode);
        }

        private static string Decode(Match m)
        {
            var name = m.Groups[1].Value;
            switch (name)
            {
                case "amp": return "&";
                case "lt": return "<";
                case "gt": return ">";
                case "quot": return "\"";
                case "apos": return "'";
                case "nbsp": return "\u00A0";
            }
            var hex = name[1] == 'x';
            int code;
            if (!int.TryParse(name.Substring(hex ? 2 : 1), hex ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture, out code)) return m.Value;
            // Only characters XML can hold.
            var fine = code == 9 || code == 10 || code == 13 || code >= 0x20 && code <= 0xD7FF || code >= 0xE000 && code <= 0xFFFD || code >= 0x10000 && code <= 0x10FFFF;
            return fine ? char.ConvertFromUtf32(code) : m.Value;
        }

        /// <summary>The text brings in a tag or a run marker that <paramref name="old"/> didn't have. "File &gt; Open" and "x &lt; 5" are text.</summary>
        public static bool AddsMarkup(string text, string old)
        {
            return TagStart.Matches(text).Count > TagStart.Matches(old ?? "").Count || text.IndexOf('⟦') >= 0 || text.IndexOf('⟧') >= 0;
        }

        /// <summary>
        /// <paramref name="text"/> still opens by finishing the sentence that <paramref name="head"/> finished: the same words,
        /// allowing for corrected spelling and grammar, not a new sentence in their place.
        /// </summary>
        /// <param name="old">The whole run, <paramref name="head"/> first.</param>
        public static bool StillFinishes(string head, string old, string text)
        {
            var t = text.TrimStart();
            if (t.Length == 0) return false;
            if (").]}\u201D".IndexOf(head[0]) >= 0 && t[0] != head[0]) return false;   // closes something opened before the markup
            var was = Words(head);
            if (was.Count == 0) return t.StartsWith(head, StringComparison.Ordinal);
            var end = t.IndexOfAny(Ends);
            var now = Words(end < 0 ? t : t.Substring(0, end + 1));
            // A period put inside the sentence splits it, and its words are still there after the period.
            if (now.Count < was.Count) now = Words(t).Take(was.Count).ToList();
            if (now.Count == 0) return false;
            if (char.IsUpper(t[0]))
            {
                // A capital where the run went on in lower case is a new sentence, unless only the first letter was fixed.
                if (!string.Equals(now[0], was[0], StringComparison.OrdinalIgnoreCase)) return false;
                var rest = Words(old.TrimStart().Substring(head.Length));
                if (rest.Count > 0 && string.Equals(rest[0], was[0], StringComparison.OrdinalIgnoreCase)) return false;
            }
            var inPlace = Similar(was[0], now[0]) || was.Count > 1 && now.Count > 1 && Similar(was[1], now[1])
                // Two words written as one, or one as two ("can not", "cannot").
                || was.Count > 1 && string.Equals(was[0] + was[1], now[0], StringComparison.OrdinalIgnoreCase);
            var left = now.ToList();
            var kept = 0;
            foreach (var w in was)
            {
                var i = left.FindIndex(n => Similar(w, n));
                if (i >= 0) { left.RemoveAt(i); kept++; }
            }
            return inPlace && kept * 2 >= was.Count;
        }

        /// <summary>The two texts open with the same word, spelling corrected or not.</summary>
        public static bool StartsAlike(string a, string b)
        {
            var x = Words(a);
            var y = Words(b);
            return x.Count > 0 && y.Count > 0 && SameWord(x[0], y[0]);
        }

        /// <summary>Short words have to match: nearly any two are one letter apart.</summary>
        private static bool SameWord(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || a.Length > 3 && b.Length > 3 && Similar(a, b);
        }

        /// <summary>
        /// <paramref name="answer"/> with the spaces the run needs at its two ends. The model trims and adds them freely, so
        /// they are decided from what now stands on each side: the old text's own spaces, none before punctuation that was
        /// added, and a space where removing punctuation would join two words.
        /// </summary>
        /// <param name="before">The character before the run ('\0' = none), and <paramref name="after"/> the one after it.</param>
        public static string Spaced(string old, string answer, char before, char after)
        {
            var core = old.Trim();
            var lead = old.Substring(0, old.Length - old.TrimStart().Length);
            var trail = old.Substring(old.TrimEnd().Length);
            var text = KeepNoBreaks(core, answer.Trim());
            if (text.Length == 0) return lead.Length > 0 ? lead : trail.Length > 0 ? trail : " ";   // a deleted run keeps one space

            if (lead.Length > 0)
            {
                // A space before a mark that closes a sentence or a clause goes when the mark is new, or when the answer
                // itself took the space out of "code , and". A trimmed ellipsis keeps its space.
                if (IsClosing(text, 0) && !text.StartsWith("..", StringComparison.Ordinal)
                    && (text[0] != core[0] || !char.IsWhiteSpace(answer[0]) && (char.IsLetterOrDigit(before) || Closers.IndexOf(before) >= 0))) lead = "";
            }
            else if ((char.IsLetterOrDigit(before) || Closers.IndexOf(before) >= 0) && char.IsLetterOrDigit(text[0]))
            {
                if (!char.IsLetterOrDigit(core[0])) lead = Between(Regex.Match(core, @"^([^\p{L}\p{N}\s]+)(\s*)"));
                else if (char.IsWhiteSpace(answer[0])) lead = " ";
            }

            var last = text[text.Length - 1];
            if (trail.Length > 0)
            {
                if (last != core[core.Length - 1] && "([{\u201C".IndexOf(last) >= 0) trail = "";
            }
            else if (char.IsLetterOrDigit(after) && char.IsLetterOrDigit(last))
            {
                if (!char.IsLetterOrDigit(core[core.Length - 1])) trail = Between(Regex.Match(core, @"(?<space>\s*)(?<marks>[^\p{L}\p{N}\s]+)$"));
                else if (char.IsWhiteSpace(answer[answer.Length - 1])) trail = " ";
            }
            return lead + text + trail;
        }

        /// <summary>The space that goes where punctuation was: the one beside it, or one when the marks alone kept the words apart.</summary>
        private static string Between(Match m)
        {
            if (!m.Success) return "";
            var space = m.Groups["space"].Success ? m.Groups["space"].Value : m.Groups[2].Value;
            var marks = m.Groups["marks"].Success ? m.Groups["marks"].Value : m.Groups[1].Value;
            if (space.Length > 0) return space;
            // A hyphen or an apostrophe joins one word: taking it out ("e-mail", "file's") must not split it.
            return marks.IndexOfAny(new[] { ',', ';', ':', '.', '!', '?', '(', ')', '[', ']', '/', '\u2013', '\u2014' }) >= 0 ? " " : "";
        }

        private static bool IsClosing(string text, int i)
        {
            const string marks = ",.;:!?)]}";
            return marks.IndexOf(text[i]) >= 0 && (i + 1 == text.Length || char.IsWhiteSpace(text[i + 1]) || marks.IndexOf(text[i + 1]) >= 0);
        }

        /// <summary>A non-breaking space the model turned into an ordinary one, between the same two words, is put back.</summary>
        private static string KeepNoBreaks(string old, string text)
        {
            foreach (Match m in Regex.Matches(old, "(?<=(?<a>[^\\s]+))\u00A0(?=(?<b>[^\\s]+))"))
            {
                var plain = m.Groups["a"].Value + " " + m.Groups["b"].Value;
                var at = text.IndexOf(plain, StringComparison.Ordinal);
                if (at >= 0) text = text.Substring(0, at) + m.Groups["a"].Value + "\u00A0" + m.Groups["b"].Value + text.Substring(at + plain.Length);
            }
            return text;
        }

        /// <summary>The same words or a corrected spelling of them: about one edit in three letters (swapped letters count once).</summary>
        public static bool Similar(string a, string b)
        {
            a = a.ToLowerInvariant(); b = b.ToLowerInvariant();
            return Distance(a, b) <= Math.Max(1, Math.Max(a.Length, b.Length) / 3);
        }

        private static List<string> Words(string s) { return Word.Matches(s).Cast<Match>().Select(m => m.Value).ToList(); }

        internal static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (var j = 0; j <= b.Length; j++) d[0, j] = j;
            for (var i = 1; i <= a.Length; i++)
                for (var j = 1; j <= b.Length; j++)
                {
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            return d[a.Length, b.Length];
        }
    }
}

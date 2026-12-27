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
            if (now.Count == 0) return false;
            if (char.IsUpper(t[0]))
            {
                // A capital where the run went on in lower case is a new sentence, unless only the first letter was fixed.
                if (!string.Equals(now[0], was[0], StringComparison.OrdinalIgnoreCase)) return false;
                var rest = Words(old.TrimStart().Substring(head.Length));
                if (rest.Count > 0 && string.Equals(rest[0], was[0], StringComparison.OrdinalIgnoreCase)) return false;
            }
            var inPlace = Similar(was[0], now[0]) || was.Count > 1 && now.Count > 1 && Similar(was[1], now[1]);
            var left = now.ToList();
            var kept = 0;
            foreach (var w in was)
            {
                var i = left.FindIndex(n => Similar(w, n));
                if (i >= 0) { left.RemoveAt(i); kept++; }
            }
            return inPlace && kept * 2 >= was.Count;
        }

        /// <summary>The same words or a corrected spelling of them: about one edit in three letters (swapped letters count once).</summary>
        public static bool Similar(string a, string b)
        {
            a = a.ToLowerInvariant(); b = b.ToLowerInvariant();
            return Distance(a, b) <= Math.Max(1, Math.Max(a.Length, b.Length) / 3);
        }

        private static List<string> Words(string s) { return Word.Matches(s).Cast<Match>().Select(m => m.Value).ToList(); }

        private static int Distance(string a, string b)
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

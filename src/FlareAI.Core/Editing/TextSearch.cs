using System;

namespace FlareAI.Core.Editing
{
    /// <summary>What one search for a piece of text selected.</summary>
    public enum SearchHit { Nothing, Elsewhere, InRun }

    /// <summary>
    /// Selects one occurrence of a text with a search that only goes forward from the current selection and doesn't wrap
    /// (Flare's <c>Select(string)</c>, see docs/flare-api-notes.md).
    /// </summary>
    public static class TextSearch
    {
        /// <summary>
        /// Which match of [start, start+length) in a text node it is (0 is the first), counting as a forward search does. When
        /// the matches overlap, so a search can't stop on it, the span is widened until it occurs once.
        /// </summary>
        public static int Occurrence(string text, ref int start, ref int length)
        {
            var target = text.Substring(start, length);
            var n = 0;
            for (var i = text.IndexOf(target, StringComparison.Ordinal); i >= 0 && i <= start;
                 i = text.IndexOf(target, i + length, StringComparison.Ordinal))
            {
                if (i == start) return n;
                n++;
            }
            int s, l;
            Style.TextRuns.UniqueSpan(text, start, length, out s, out l);
            start = s; length = l;
            return 0;
        }

        /// <param name="searchOn">Selects the next occurrence after the selection and says where it landed.</param>
        /// <param name="toTop">Puts the caret at the start of the topic.</param>
        /// <param name="position">Where the selection starts, so a search that stops advancing ends.</param>
        /// <param name="skip">How many matches inside the run come before the wanted one.</param>
        public static bool Select(Func<SearchHit> searchOn, Action toTop, Func<int> position, int skip = 0)
        {
            // From where the selection is, then once more from the top: the text is often behind it (the writer just selected it).
            if (Walk(searchOn, position, skip)) return true;
            toTop();
            return Walk(searchOn, position, skip);
        }

        private static bool Walk(Func<SearchHit> searchOn, Func<int> position, int skip)
        {
            var last = -1;
            while (true)
            {
                var hit = searchOn();
                if (hit == SearchHit.Nothing) return false;
                var at = position();
                if (at <= last) return false;
                last = at;
                if (hit == SearchHit.InRun && skip-- == 0) return true;
            }
        }
    }
}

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
        /// <param name="searchOn">Selects the next occurrence after the selection and says where it landed.</param>
        /// <param name="toTop">Puts the caret at the start of the topic.</param>
        /// <param name="position">Where the selection starts, so a search that stops advancing ends.</param>
        public static bool Select(Func<SearchHit> searchOn, Action toTop, Func<int> position)
        {
            // From where the selection is, then once more from the top: the text is often behind it (the writer just selected it).
            if (Walk(searchOn, position)) return true;
            toTop();
            return Walk(searchOn, position);
        }

        private static bool Walk(Func<SearchHit> searchOn, Func<int> position)
        {
            var last = -1;
            while (true)
            {
                var hit = searchOn();
                if (hit == SearchHit.InRun) return true;
                if (hit == SearchHit.Nothing) return false;
                var at = position();
                if (at <= last) return false;
                last = at;
            }
        }
    }
}

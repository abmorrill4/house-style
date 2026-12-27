using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// A piece of the model's text: words, or a place to fill in. A gap never stays inside a sentence, because no code
    /// can tell that the words left around it still read.
    /// </summary>
    internal sealed class GapPart
    {
        public string Text;
        public bool Gap;
        /// <summary>The sentence that was taken out for this gap, as the model wrote it; null when the gap stood alone.</summary>
        public string Dropped;

        private const string Token = Actions.DraftFacts.GapToken;

        // A full stop that ends a sentence: not after "e.g." or "i.e.", and followed by the start of another.
        private static readonly Regex Sentences = new Regex("(?<!\\b(?:e\\.g|i\\.e|vs)\\.)(?<=[.!?][\"'\u201D\u2019)*`]*)\\s+(?=[A-Z0-9{*`\"\u201C(])");

        // "(see {{GAP}})" reads without its brackets; a gap alone in brackets can simply come out.
        private static readonly Regex Bracketed = new Regex(@"\s*\(\s*(\*\*|`)?\{\{GAP\}\}(\*\*|`)?\s*\)");

        /// <summary>One gap for the whole of a heading or cell.</summary>
        public static GapPart Whole(string text)
        {
            return new GapPart { Gap = true, Dropped = Alone(text) ? null : text };
        }

        /// <summary>The text as sentences to keep and places to fill in, in order.</summary>
        public static List<GapPart> Split(string text)
        {
            var parts = new List<GapPart>();
            if (!text.Contains(Token)) { parts.Add(new GapPart { Text = text }); return parts; }
            var kept = new List<string>();
            var gap = false;
            string dropped = null;
            System.Action flush = () =>
            {
                if (kept.Count > 0) parts.Add(new GapPart { Text = string.Join(" ", kept.ToArray()) });
                kept.Clear();
            };
            System.Action close = () =>
            {
                if (!gap) return;
                parts.Add(new GapPart { Gap = true, Dropped = dropped });
                gap = false; dropped = null;
            };
            foreach (var sentence in Sentences.Split(text))
            {
                if (!sentence.Contains(Token)) { close(); kept.Add(sentence); continue; }
                var without = Bracketed.Replace(sentence, "");
                if (!without.Contains(Token)) { close(); kept.Add(without); flush(); gap = true; continue; }
                flush();
                if (!Alone(sentence)) dropped = dropped == null ? sentence : dropped + " " + sentence;
                gap = true;
            }
            close();
            flush();
            return parts;
        }

        private static bool Alone(string text)
        {
            return Regex.Replace(text.Replace(Token, ""), @"[\s*`.,;:!?()""']+", "").Length == 0;
        }
    }
}

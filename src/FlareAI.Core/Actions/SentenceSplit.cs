using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;
using FlareAI.Core.Editing;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// The sentences an answer split that the guard held: a second, narrow question says whether both parts stand
    /// alone, and only then is the period or semicolon made, with the capital that goes with a period.
    /// </summary>
    internal static class SentenceSplit
    {
        internal static readonly JObject Schema = JObject.Parse(
            "{\"type\":\"object\",\"properties\":{\"both_complete\":{\"type\":\"boolean\"}},\"additionalProperties\":false,\"required\":[\"both_complete\"]}");

        /// <param name="made">The run's text with what the guard let through, and <paramref name="asked"/> the answer's.</param>
        /// <param name="ask">Asks whether the two parts each stand alone.</param>
        internal static string Apply(RunMap map, XmlNode block, string id, string made, string asked, Func<string, JObject> ask)
        {
            if (made == asked) return made;
            var a = WordDiff.Tokens(made);
            var b = WordDiff.Tokens(asked);
            if ((long)a.Count * b.Count > WordDiff.MaxCells) return made;
            var chunks = WordDiff.Chunks(a, b);
            var text = made;
            // From the end, so that the places before stay where they are.
            for (var i = chunks.Count - 1; i >= 0; i--)
            {
                var mark = chunks[i];
                var put = Join(b, mark[2], mark[3]);
                if (mark[0] != mark[1] || put != "." && put != ";") continue;
                int[] capital = null;
                if (put == ".")
                {
                    if (i + 1 >= chunks.Count) continue;
                    capital = chunks[i + 1];
                    var was = Join(a, capital[0], capital[1]);
                    var now = Join(b, capital[2], capital[3]);
                    if (Join(a, mark[1], capital[0]).Trim().Length > 0 || was.Length == 0 || now != char.ToUpperInvariant(was[0]) + was.Substring(1)) continue;
                }
                var at = Join(a, 0, mark[0]).Length;
                var split = text;
                if (capital != null)
                {
                    var word = Join(a, 0, capital[0]).Length;
                    split = split.Remove(word, 1).Insert(word, char.ToUpperInvariant(split[word]).ToString());
                }
                split = split.Insert(at, put);

                int start;
                var all = Readable(map, block, id, split, out start);
                if (start < 0) continue;
                var cut = start + at;
                var from = all.LastIndexOfAny(new[] { '.', '!', '?' }, Math.Max(0, cut - 1));
                var end = all.IndexOfAny(new[] { '.', '!', '?' }, Math.Min(all.Length - 1, cut + 1));
                var first = all.Substring(from + 1, cut - from - 1).Trim();
                var second = (end < 0 ? all.Substring(cut + 1) : all.Substring(cut + 1, end - cut)).Trim();
                if (first.Length == 0 || second.Length == 0) continue;
                // No answer that can be read leaves the sentence whole.
                var answer = ask("First: " + first + "\nSecond: " + second);
                if (answer != null && (bool?)answer["both_complete"] == true) text = split;
            }
            return text;
        }

        private static string Join(List<string> tokens, int from, int to) { return string.Concat(tokens.GetRange(from, to - from).ToArray()); }

        // The block's text with the run's new text in place, and where that run starts in it.
        private static string Readable(RunMap map, XmlNode block, string id, string now, out int at)
        {
            var removed = TrackedChanges.RemoveIds(block.OwnerDocument);
            var readable = new StringBuilder();
            var found = -1;
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                    if (c is XmlCharacterData)
                    {
                        if (c.NodeType == XmlNodeType.Comment) continue;
                        if (map.Runs[id] == c) { found = readable.Length; readable.Append(now); }
                        else readable.Append(c.Value);
                    }
                    else if (c.NodeType == XmlNodeType.Element && !TrackedChanges.IsDeleted(c, removed)) walk(c);
            };
            walk(block);
            at = found;
            return readable.ToString();
        }
    }
}

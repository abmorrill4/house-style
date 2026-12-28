using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// Turns a rewrite into word-level text replacements when the model kept the structure (same elements and
    /// attributes, only text changed). Each replacement is a <see cref="StyleFinding"/> anchored by text and
    /// context, so it is applied through the same re-locating, tracked path as one-click fixes.
    /// Returns null when the structure changed (caller falls back to a block replacement).
    /// </summary>
    public static class WordDiff
    {
        private static readonly Regex Token = new Regex(@"\s+|\w+(?:['’]\w+)*|[^\w\s]", RegexOptions.Compiled);
        internal const int MaxCells = 250000; // token-LCS budget per text slot; beyond it the slot is one edit

        /// <param name="view">What the model was given (<see cref="AcceptedView"/> of the live blocks).</param>
        /// <param name="proposed">The validated proposal.</param>
        /// <param name="live">The live blocks, parallel to <paramref name="view"/>.</param>
        public static List<StyleFinding> Plan(IList<XmlNode> view, IList<XmlNode> proposed, IList<XmlNode> live)
        {
            if (view.Count != proposed.Count || view.Count != live.Count) return null;
            var edits = new List<StyleFinding>();
            for (var i = 0; i < view.Count; i++)
                if (!Compare(view[i], proposed[i], live[i], edits)) return null;
            return edits;
        }

        private static bool Compare(XmlNode a, XmlNode b, XmlNode liveBlock, List<StyleFinding> edits)
        {
            if (a.NodeType != XmlNodeType.Element || b.NodeType != XmlNodeType.Element) return false;
            if (a.LocalName != b.LocalName || a.NamespaceURI != b.NamespaceURI || Attrs(a) != Attrs(b)) return false;

            // Children as alternating text slots and elements: slot0 el0 slot1 el1 … slotN.
            List<List<XmlNode>> slotsA; List<XmlNode> elsA; List<string> slotsB; List<XmlNode> elsB;
            Split(a, out slotsA, out elsA);
            List<List<XmlNode>> unusedB;
            Split(b, out unusedB, out elsB);
            slotsB = new List<string>();
            foreach (var s in unusedB) slotsB.Add(Concat(s));
            if (elsA.Count != elsB.Count) return false;

            for (var i = 0; i < slotsA.Count; i++)
                if (!DiffSlot(slotsA[i], slotsB[i], liveBlock, edits)) return false;
            for (var i = 0; i < elsA.Count; i++)
                if (!Compare(elsA[i], elsB[i], liveBlock, edits)) return false;
            return true;
        }

        /// <summary>A slot holds its text runs and its whitespace nodes: a space node is part of the text, but never a target.</summary>
        private static void Split(XmlNode parent, out List<List<XmlNode>> slots, out List<XmlNode> elements)
        {
            slots = new List<List<XmlNode>> { new List<XmlNode>() };
            elements = new List<XmlNode>();
            foreach (XmlNode c in parent.ChildNodes)
            {
                if (c.NodeType == XmlNodeType.Element) { elements.Add(c); slots.Add(new List<XmlNode>()); }
                else if (c is XmlText || c.NodeType == XmlNodeType.Whitespace || c.NodeType == XmlNodeType.SignificantWhitespace)
                    slots[slots.Count - 1].Add(c);
            }
        }

        private static string Concat(List<XmlNode> runs)
        {
            var s = "";
            foreach (var r in runs) s += r.Value;
            return s;
        }

        /// <summary>
        /// Word-level replacements that turn one run's text into <paramref name="after"/> (a run-level rewrite). False when
        /// the change can't be expressed as edits inside the run.
        /// </summary>
        /// <param name="spacing">Two or more spaces written as one are a change to make, as in a correction.</param>
        public static bool PlanRun(XmlText run, string after, XmlNode liveBlock, List<StyleFinding> edits, bool spacing = false)
        {
            return DiffSlot(new List<XmlNode> { run }, after, liveBlock, edits, true, spacing);
        }

        /// <param name="endsCount">A space added or removed at either end is a change: a run's ends are where it meets the markup.</param>
        private static bool DiffSlot(List<XmlNode> runs, string after, XmlNode liveBlock, List<StyleFinding> edits, bool endsCount = false, bool spacing = false)
        {
            var before = Concat(runs);
            if (Same(before, after) && (!endsCount || SameEnds(before, after)) && !(spacing && DoubledSpaces(before) != DoubledSpaces(after))) return true;

            var ta = Tokens(before);
            var tb = Tokens(after);
            var widened = Widened(ta, tb, spacing);
            if (widened == null) return false;
            foreach (var c in widened)
                if (!Emit(runs, Offset(ta, c[0]), Offset(ta, c[1]), Join(tb, c[2], c[3]), liveBlock, edits)) return false;
            return true;
        }

        /// <summary>
        /// <paramref name="after"/> without the change <see cref="PlanRun"/> would make at the very start of
        /// <paramref name="before"/>: that text stays, and every change past it is kept.
        /// </summary>
        /// <param name="was">The text at the start that would have changed (empty when nothing there did).</param>
        /// <param name="now">What it would have become.</param>
        internal static string WithoutStartChange(string before, string after, out string was, out string now)
        {
            was = now = "";
            if (Same(before, after) && SameEnds(before, after)) return after;
            var ta = Tokens(before);
            var tb = Tokens(after);
            var widened = Widened(ta, tb);
            if (widened == null || widened.Count == 0) return before;   // a text with no word to widen over changes at its start
            var first = widened[0];
            if (first[0] != 0) return after;
            was = Join(ta, first[0], first[1]);
            now = Join(tb, first[2], first[3]);
            var rest = Join(ta, 0, first[1]);
            var at = first[1];
            for (var i = 1; i < widened.Count; i++)
            {
                var c = widened[i];
                rest += Join(ta, at, c[0]) + Join(tb, c[2], c[3]);
                at = c[1];
            }
            return rest + Join(ta, at, ta.Count);
        }

        /// <summary>The changed token ranges [oa,ob,pa,pb] as they are written; null when there is no word to select.</summary>
        private static List<int[]> Widened(List<string> ta, List<string> tb, bool spacing = false)
        {
            var chunks = (long)ta.Count * tb.Count <= MaxCells ? Chunks(ta, tb, spacing) : new List<int[]> { new[] { 0, ta.Count, 0, tb.Count } };

            // Each change as the words it selects. A pure insertion has nothing to select: it is widened over the previous
            // word, or the next one.
            var spans = new List<int[]>();   // [from, to, first chunk, last chunk], from and to counted in the old tokens
            for (var at = 0; at < chunks.Count; at++)
            {
                int oa = chunks[at][0], ob = chunks[at][1];
                // A space by itself has no word to select either.
                var spaceOnly = spacing && oa < ob && Enumerable.Range(oa, ob - oa).All(i => IsSpace(ta[i]));
                if (spaceOnly)
                {
                    var k = oa - 1;
                    while (k >= 0 && IsSpace(ta[k])) k--;
                    if (k >= 0) oa = k;
                }
                else if (oa == ob)
                {
                    var k = oa - 1;
                    while (k >= 0 && IsSpace(ta[k])) k--;
                    if (k >= 0) oa = k;
                    else
                    {
                        k = ob;
                        while (k < ta.Count && IsSpace(ta[k])) k++;
                        if (k >= ta.Count) return null; // empty slot: cannot be edited in place
                        ob = k + 1;
                    }
                }
                var span = new[] { oa, ob, at, at };
                // Changes that overlap, or are separated only by whitespace, read better as one. A widened insertion can
                // reach into the change before or after it, and the two then have to be written together.
                while (spans.Count > 0 && OnlySpace(ta, spans[spans.Count - 1][1], span[0]))
                {
                    var last = spans[spans.Count - 1];
                    span = new[] { Math.Min(last[0], span[0]), Math.Max(last[1], span[1]), last[2], span[3] };
                    spans.RemoveAt(spans.Count - 1);
                }
                while (span[3] + 1 < chunks.Count && chunks[span[3] + 1][0] < span[1])
                {
                    span[3]++;
                    span[1] = Math.Max(span[1], chunks[span[3]][1]);
                    at = span[3];
                }
                spans.Add(span);
            }

            // The same stretch in the new tokens: moved along by what the changes before it, and inside it, added or removed.
            var shift = new int[chunks.Count + 1];
            for (var i = 0; i < chunks.Count; i++)
                shift[i + 1] = shift[i] + (chunks[i][3] - chunks[i][2]) - (chunks[i][1] - chunks[i][0]);
            return spans.ConvertAll(s => new[] { s[0], s[1], s[0] + shift[s[2]], s[1] + shift[s[3] + 1] });
        }

        /// <summary>Maps [start,end) in the slot onto its runs; the first run piece carries the replacement.</summary>
        private static bool Emit(List<XmlNode> runs, int start, int end, string replacement, XmlNode liveBlock, List<StyleFinding> edits)
        {
            var pos = 0;
            var first = true;
            foreach (var node in runs)
            {
                var len = node.Value.Length;
                int s = Math.Max(start, pos), e = Math.Min(end, pos + len);
                var r = node as XmlText;
                if (r != null && s < e)
                {
                    if (r.Value.Trim().Length == 0) return false; // whitespace-only runs are not addressable
                    edits.Add(FindingLocator.ForSpan(r, s - pos, e - s, first ? replacement : "", liveBlock));
                    first = false;
                }
                pos += len;
            }
            return !first;
        }

        /// <summary>LCS over tokens (whitespace equals any whitespace); returns changed ranges [oa,ob,pa,pb].</summary>
        internal static List<int[]> Chunks(List<string> a, List<string> b, bool spacing = false)
        {
            Func<string, string, bool> eq = (p, q) => Eq(p, q) && !(spacing && p != q && (IsDoubleSpace(p) || IsDoubleSpace(q)));
            int n = a.Count, m = b.Count;
            var dp = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    dp[i, j] = eq(a[i], b[j]) ? dp[i + 1, j + 1] + 1 : Math.Max(dp[i + 1, j], dp[i, j + 1]);

            var result = new List<int[]>();
            int x = 0, y = 0, ca = -1, cb = -1;
            while (x < n || y < m)
            {
                if (x < n && y < m && eq(a[x], b[y]))
                {
                    if (ca >= 0) { result.Add(new[] { ca, x, cb, y }); ca = -1; }
                    x++; y++;
                }
                else
                {
                    if (ca < 0) { ca = x; cb = y; }
                    if (y < m && (x == n || dp[x, y + 1] >= dp[x + 1, y])) y++; else x++;
                }
            }
            if (ca >= 0) result.Add(new[] { ca, n, cb, m });
            return result;
        }

        internal static List<string> Tokens(string s)
        {
            var list = new List<string>();
            foreach (Match t in Token.Matches(s)) list.Add(t.Value);
            return list;
        }

        private static int Offset(List<string> tokens, int index)
        {
            var o = 0;
            for (var i = 0; i < index; i++) o += tokens[i].Length;
            return o;
        }

        private static string Join(List<string> tokens, int from, int to)
        {
            return string.Concat(tokens.GetRange(from, to - from).ToArray());
        }

        private static bool OnlySpace(List<string> tokens, int from, int to)
        {
            for (var i = from; i < to; i++) if (!IsSpace(tokens[i])) return false;
            return true; // also true when from >= to (overlap)
        }

        private static bool IsDoubleSpace(string t) { return t.StartsWith("  ", StringComparison.Ordinal) && t.Trim(' ').Length == 0; }
        private static int DoubledSpaces(string s) { return Regex.Matches(s, @"(?<=\S)  +(?=\S)").Count; }

        internal static bool IsSpace(string t) { return t.Length > 0 && char.IsWhiteSpace(t[0]); }
        private static bool Eq(string x, string y) { return x == y || (IsSpace(x) && IsSpace(y)); }
        private static bool Same(string x, string y) { return Regex.Replace(x, @"\s+", " ").Trim() == Regex.Replace(y, @"\s+", " ").Trim(); }

        private static bool SameEnds(string x, string y)
        {
            return (x.Length > 0 && char.IsWhiteSpace(x[0])) == (y.Length > 0 && char.IsWhiteSpace(y[0])) &&
                   (x.Length > 0 && char.IsWhiteSpace(x[x.Length - 1])) == (y.Length > 0 && char.IsWhiteSpace(y[y.Length - 1]));
        }

        private static string Attrs(XmlNode n)
        {
            if (n.Attributes == null) return "";
            var parts = new List<string>();
            foreach (XmlAttribute a in n.Attributes)
                if (!a.Name.StartsWith("xmlns", StringComparison.Ordinal)) parts.Add(a.Name + "=" + a.Value);
            parts.Sort(StringComparer.Ordinal);
            return string.Join("|", parts.ToArray());
        }
    }
}

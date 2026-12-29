using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Editing
{
    /// <summary>One change between two texts: the characters from <see cref="Start"/> to <see cref="End"/> become <see cref="Text"/>.</summary>
    internal class TextChange
    {
        public int Start, End;
        public string Text;
        public string Key { get { return Start + ":" + End + ":" + Text; } }
    }

    /// <summary>Two texts as a list of word-sized changes, each of which can be made or left on its own.</summary>
    internal static class TextChanges
    {
        private static readonly Regex Token = new Regex(@"\p{L}+(?:['’]\p{L}+)*|\d+(?:[.,:]\d+)*|\s|.", RegexOptions.Singleline);

        /// <summary>The changes that turn <paramref name="before"/> into <paramref name="after"/>.</summary>
        public static List<TextChange> Diff(string before, string after)
        {
            var a = Token.Matches(before).Cast<Match>().Select(m => m.Value).ToList();
            var b = Token.Matches(after).Cast<Match>().Select(m => m.Value).ToList();
            // A word that only changed its capital stays opposite itself, at less weight than a word that didn't change.
            Func<int, int, int> pair = (i, j) => a[i] == b[j] ? (a[i].Length > 1 ? 4 : 2) : a[i].Length > 1 && string.Equals(a[i], b[j], StringComparison.OrdinalIgnoreCase) ? 2 : 0;
            var same = new int[a.Count + 1, b.Count + 1];
            for (var i = a.Count - 1; i >= 0; i--)
                for (var j = b.Count - 1; j >= 0; j--)
                    same[i, j] = Math.Max(pair(i, j) == 0 ? 0 : same[i + 1, j + 1] + pair(i, j), Math.Max(same[i + 1, j], same[i, j + 1]));
            var list = new List<TextChange>();
            TextChange open = null;
            int x = 0, y = 0, at = 0;
            while (x < a.Count || y < b.Count)
            {
                var weight = x < a.Count && y < b.Count ? pair(x, y) : 0;
                if (weight > 0 && same[x, y] == same[x + 1, y + 1] + weight)
                {
                    open = null;
                    if (a[x] != b[y]) list.Add(new TextChange { Start = at, End = at + a[x].Length, Text = b[y] });
                    at += a[x].Length;
                    x++; y++;
                    continue;
                }
                if (open == null) list.Add(open = new TextChange { Start = at, End = at, Text = "" });
                if (y >= b.Count || x < a.Count && same[x + 1, y] >= same[x, y + 1]) { at += a[x].Length; open.End = at; x++; }
                else open.Text += b[y++];
            }
            return JoinSpacing(before, list);
        }

        // "Archiveto " read as "Archive" and then "to " put in is one space put in.
        private static List<TextChange> JoinSpacing(string before, List<TextChange> list)
        {
            for (var i = 0; i + 1 < list.Count; i++)
            {
                TextChange a = list[i], b = list[i + 1];
                var gap = before.Substring(a.End, b.Start - a.End);
                if (gap.Trim().Length > 0) continue;
                var was = before.Substring(a.Start, b.End - a.Start);
                var now = a.Text + gap + b.Text;
                // A word dropped from the start of a sentence, and the next one given its capital, is one change.
                var recapitalized = a.Text.Length == 0 && b.End > b.Start && string.Equals(before.Substring(b.Start, b.End - b.Start), b.Text, StringComparison.OrdinalIgnoreCase);
                // A word put in before another, which loses its capital: "Can" to "It can" is one change.
                var demoted = a.Start == a.End && b.End > b.Start && b.Text.Length > 0 && char.IsUpper(before[b.Start]) && char.IsLower(b.Text[0]) &&
                              string.Equals(before.Substring(b.Start, b.End - b.Start), b.Text, StringComparison.OrdinalIgnoreCase);
                if (!recapitalized && !demoted && Regex.Replace(was, @"\s", "") != Regex.Replace(now, @"\s", "")) continue;
                int head = 0, tail = 0;
                while (head < was.Length && head < now.Length && was[head] == now[head]) head++;
                while (tail < was.Length - head && tail < now.Length - head && was[was.Length - 1 - tail] == now[now.Length - 1 - tail]) tail++;
                list[i] = new TextChange { Start = a.Start + head, End = a.Start + was.Length - tail, Text = now.Substring(head, now.Length - head - tail) };
                list.RemoveAt(i + 1);
            }
            return list;
        }

        public static string Apply(string text, IEnumerable<TextChange> changes, int from = 0, int to = -1)
        {
            if (to < 0) to = text.Length;
            var sb = new StringBuilder();
            var at = from;
            foreach (var c in changes.OrderBy(c => c.Start).ThenBy(c => c.End))
            {
                if (c.Start < at) continue;
                sb.Append(text, at, c.Start - at).Append(c.Text);
                at = c.End;
            }
            return sb.Append(text, at, Math.Max(0, to - at)).ToString();
        }
    }
}

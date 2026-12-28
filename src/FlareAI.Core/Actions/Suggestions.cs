using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// One change to an element's text, placed in the text as it was when the change was proposed, so it can still be found
    /// after other changes around it are made.
    /// </summary>
    public sealed class TextEdit
    {
        /// <summary>The paragraph, list item, cell or heading.</summary>
        public XmlElement Element { get; set; }
        /// <summary>The element's text as the writer read it when the change was proposed.</summary>
        public string Original { get; set; }
        public int Start { get; set; }
        public int Length { get; set; }
        public string Text { get; set; }
    }

    /// <summary>A change Fix Grammar offers and doesn't make itself: the writer applies it or ignores it.</summary>
    public sealed class Suggestion
    {
        /// <summary>The changes in one sentence, made or ignored together.</summary>
        public List<TextEdit> Edits { get; set; }
        /// <summary>Why it is the writer's call.</summary>
        public string Reason { get; set; }
        /// <summary>The sentence as it reads now, with the changes marked.</summary>
        public List<DiffSegment> Context { get; set; }
    }

    /// <summary>Sorts what Fix Grammar's answer asked for into corrections, suggestions and changes that aren't offered.</summary>
    internal static class Suggestions
    {
        private const string Lead = "The suggestion";
        private static readonly Regex SentenceBreak = new Regex(@"[.!?][)\]""'”’]*\s+(?=[^\s\p{Ll}])", RegexOptions.Compiled);

        internal const string PairNotOffered = "House Style left out a punctuation change because its other half couldn't be made. Make both changes yourself.";

        /// <summary>A run of the answer: what the topic had, what the answer asked for and what is written as a correction.</summary>
        internal sealed class Run
        {
            public XmlText Node;
            public string Old, Asked, Final;
            public CorrectionContext Context;
        }

        private sealed class Held
        {
            public Run Run;
            public int[] Chunk;                  // [oa, ob, pa, pb] in the tokens of Old and Asked
            public bool Dependent, Pair;
            public TextEdit Edit;
        }

        /// <summary>
        /// Adds to <paramref name="proposal"/> the corrections and suggestions the runs make, and to its Held lines the
        /// changes that aren't offered.
        /// </summary>
        /// <param name="unwritable">The line saying why Flare can't write this change to the run, or null when it can.</param>
        internal static void Sort(IList<Run> runs, IList<string> terms, RewriteProposal proposal, Func<XmlText, string, string, string> unwritable)
        {
            var held = new List<Held>();
            foreach (var run in runs)
            {
                var place = Place.Of(run.Node);
                if (place == null) continue;
                var a = WordDiff.Tokens(run.Old);
                var made = WordDiff.Tokens(run.Final);
                var b = WordDiff.Tokens(run.Asked);
                if ((long)a.Count * Math.Max(b.Count, made.Count) > WordDiff.MaxCells)
                {
                    if (run.Final != run.Asked) Say(proposal, "House Style left out a change that rewrites more than a sentence. Make that change yourself.");
                    continue;
                }
                var written = WordDiff.Chunks(a, made, true);
                foreach (var c in written)
                    proposal.Corrections.Add(place.Edit(Offset(a, c[0]), Offset(a, c[1]) - Offset(a, c[0]), Join(made, c[2], c[3])));
                if (run.Final == run.Asked) continue;

                var movedWords = Corrections.Moved(run.Old, run.Asked);
                var movedMarks = Corrections.MarksMoved(run.Old, run.Asked);
                var raw = WordDiff.Chunks(a, b, true);
                // Neighbouring changes are one, unless a correction made part of them: then each is judged by itself.
                var changes = MeaningGuard.Together(a, b, raw.Select(c => (int[])c.Clone()).ToList()).SelectMany(g =>
                {
                    var got = Written(a, made, written, g[0], g[1]);
                    return got == Join(a, g[0], g[1]) || got == Join(b, g[2], g[3])
                        ? new[] { g }.AsEnumerable() : raw.Where(c => c[0] >= g[0] && c[1] <= g[1] && c[2] >= g[2] && c[3] <= g[3]);
                }).ToList();
                foreach (var g in changes)
                {
                    var was = Join(a, g[0], g[1]);
                    var now = Join(b, g[2], g[3]);
                    var got = Written(a, made, written, g[0], g[1]);
                    if (got == now) continue;            // a correction
                    if (got != was)
                    {
                        Say(proposal, "House Style left out part of a change at \"" + was.Trim() + "\". Check that text yourself.");
                        continue;
                    }

                    var only = Join(a, 0, g[0]) + now + Join(a, g[1], a.Count);
                    var technical = Corrections.Technical(MeaningGuard.SpacedAfterMarks(run.Old, only), only, "House Style left out one change because the suggested wording");
                    if (technical != null) { Say(proposal, technical); continue; }
                    var cannot = unwritable(run.Node, run.Old, only);
                    if (cannot != null) { Say(proposal, cannot); continue; }

                    var pair = PairMarks(was) != PairMarks(now);
                    held.Add(new Held
                    {
                        Run = run, Chunk = g, Pair = pair, Edit = place.Edit(Offset(a, g[0]), was.Length, now),
                        Dependent = pair || movedMarks && Corrections.MarkChanges(was, now).Count > 0 ||
                                    Corrections.Tokens(was).Concat(Corrections.Tokens(now)).Any(t => movedWords.Contains(t.Key))
                    });
                }
            }

            // Changes that depend on each other are one suggestion: within a run for a move, within an element for a pair.
            var groups = new List<List<Held>>();
            foreach (var h in held)
            {
                var group = h.Dependent
                    ? groups.FirstOrDefault(x => x[0].Dependent && (x[0].Run == h.Run || h.Pair && x.Any(o => o.Pair) && x[0].Edit.Element == h.Edit.Element))
                    : null;
                if (group == null) groups.Add(new List<Held> { h });
                else group.Add(h);
            }

            var offered = new List<List<Held>>();
            foreach (var group in groups)
            {
                if (group.Any(h => h.Pair))
                {
                    var element = group[0].Edit.Element;
                    if (!Balanced(proposal.Corrections.Where(e => e.Element == element).ToList(), Edits(group)))
                    {
                        Say(proposal, PairNotOffered);
                        continue;
                    }
                    proposal.Held.Remove(PairNotOffered);
                }
                offered.Add(group);
            }

            foreach (var sentence in BySentence(offered))
            {
                var edits = Edits(sentence.SelectMany(g => g));
                var reasons = sentence.OrderBy(g => g.Min(h => h.Edit.Start)).Select(g => Reason(g, terms)).Distinct().ToList();
                var reason = string.Join(" ", reasons.Take(2).ToArray());
                if (reasons.Count > 2) reason += " And " + Plural.Of(reasons.Count - 2, "more change") + ".";
                proposal.Suggestions.Add(new Suggestion { Edits = edits, Reason = reason, Context = Context(edits) });
            }
        }

        private static List<TextEdit> Edits(IEnumerable<Held> held) { return held.Select(h => h.Edit).OrderBy(e => e.Start).ToList(); }

        /// <summary>The groups that touch the same sentence of an element, together.</summary>
        private static IEnumerable<List<List<Held>>> BySentence(List<List<Held>> groups)
        {
            foreach (var element in groups.GroupBy(g => g[0].Edit.Element))
            {
                var starts = SentenceStarts(element.First()[0].Edit.Original);
                List<List<Held>> together = null;
                var last = -1;
                foreach (var g in element.Select(g => new
                         {
                             Group = g,
                             From = g.Min(h => starts.Count(x => x <= h.Edit.Start)),
                             To = g.Max(h => starts.Count(x => x <= h.Edit.Start + Math.Max(0, h.Edit.Length - 1)))
                         }).OrderBy(g => g.From))
                {
                    if (together != null && g.From <= last) together.Add(g.Group);
                    else
                    {
                        if (together != null) yield return together;
                        together = new List<List<Held>> { g.Group };
                    }
                    last = Math.Max(last, g.To);
                }
                if (together != null) yield return together;
            }
        }

        private static List<int> SentenceStarts(string text)
        {
            return SentenceBreak.Matches(text).Cast<Match>().Select(m => m.Index + m.Length).ToList();
        }

        private static string Reason(List<Held> group, IList<string> terms)
        {
            var run = group[0].Run;
            var a = WordDiff.Tokens(run.Old);
            var b = WordDiff.Tokens(run.Asked);
            var after = new StringBuilder();
            var at = 0;
            foreach (var g in group.Where(h => h.Run == run).Select(h => h.Chunk))
            {
                after.Append(Join(a, at, g[0])).Append(Join(b, g[2], g[3]));
                at = g[1];
            }
            after.Append(Join(a, at, a.Count));
            var why = MeaningGuard.Check(run.Old, after.ToString(), false, Lead, true, terms, run.Context);
            if (why != null) return why.Replace(" Edit it yourself if that is meant.", "");
            // Passes on its own, so it was held for what it goes with.
            return Lead + (Corrections.Moved(run.Old, run.Asked).Count > 0 ? " moves a word." : " changes the punctuation.");
        }

        private static bool Balanced(List<TextEdit> corrections, List<TextEdit> edits)
        {
            var original = edits[0].Original;
            var without = Corrections.Unpaired(Apply(original, corrections));
            var with = Corrections.Unpaired(Apply(original, corrections.Concat(edits)));
            return with.All(c => without.IndexOf(c) >= 0);
        }

        private static string Apply(string text, IEnumerable<TextEdit> edits)
        {
            var sb = new StringBuilder(text);
            foreach (var e in edits.OrderByDescending(e => e.Start).ThenByDescending(e => e.Length))
                sb.Remove(e.Start, e.Length).Insert(e.Start, e.Text);
            return sb.ToString();
        }

        /// <summary>The quote and bracket marks in the text, apostrophes inside words left out.</summary>
        private static string PairMarks(string text)
        {
            return string.Concat(WordDiff.Tokens(text).Where(t => t.Length == 1 && "()\"“”‘’'".IndexOf(t[0]) >= 0).ToArray());
        }

        /// <summary>What the corrections wrote over the old tokens [from, to); null when one of them reaches past either end.</summary>
        private static string Written(List<string> a, List<string> made, List<int[]> written, int from, int to)
        {
            var sb = new StringBuilder();
            var at = from;
            foreach (var c in written.Where(c => c[0] < to && c[1] > from || c[0] == c[1] && c[0] >= from && c[0] <= to))
            {
                if (c[0] < from || c[1] > to) return null;
                sb.Append(Join(a, at, c[0])).Append(Join(made, c[2], c[3]));
                at = c[1];
            }
            return sb.Append(Join(a, at, to)).ToString();
        }

        private static void Say(RewriteProposal proposal, string line)
        {
            if (!proposal.Held.Contains(line)) proposal.Held.Add(line);
        }

        private static int Offset(List<string> tokens, int index)
        {
            var o = 0;
            for (var i = 0; i < index; i++) o += tokens[i].Length;
            return o;
        }

        private static string Join(List<string> tokens, int from, int to) { return string.Concat(tokens.GetRange(from, to - from).ToArray()); }

        // ---- placing ------------------------------------------------------------------------------

        /// <summary>The element's text nodes as the writer reads them: deleted text left out.</summary>
        private static List<XmlText> Readable(XmlElement element)
        {
            var removed = TrackedChanges.RemoveIds(element.OwnerDocument);
            var nodes = new List<XmlText>();
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                {
                    var text = c as XmlText;
                    if (text != null) nodes.Add(text);
                    else if (c.NodeType == XmlNodeType.Element && !TrackedChanges.IsDeleted(c, removed)) walk(c);
                }
            };
            walk(element);
            return nodes;
        }

        private static string Text(List<XmlText> nodes) { return string.Concat(nodes.Select(n => n.Data).ToArray()); }

        /// <summary>A run's place in its element's text, before anything is written.</summary>
        private sealed class Place
        {
            private XmlElement _element;
            private string _original;
            private int _runAt;

            public static Place Of(XmlText run)
            {
                var element = IssuePlace.ElementOf(run);
                if (element == null) return null;
                var nodes = Readable(element);
                var at = nodes.IndexOf(run);
                if (at < 0) return null;
                return new Place { _element = element, _original = Suggestions.Text(nodes), _runAt = nodes.Take(at).Sum(n => n.Data.Length) };
            }

            public TextEdit Edit(int start, int length, string text)
            {
                return new TextEdit { Element = _element, Original = _original, Start = _runAt + start, Length = length, Text = text };
            }
        }

        /// <summary>
        /// The edits marked in their sentence as the topic reads now, a variable shown by its name. Null when the text one of
        /// them changes is no longer there.
        /// </summary>
        internal static List<DiffSegment> Context(List<TextEdit> edits)
        {
            var found = Locate(edits[0].Element, edits);
            if (found == null) return null;
            var text = Text(found.Nodes);
            var names = new SortedDictionary<int, string>();
            var removed = TrackedChanges.RemoveIds(edits[0].Element.OwnerDocument);
            var at = 0;
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                {
                    var e = c as XmlElement;
                    if (c is XmlText) at += c.Value.Length;
                    else if (e == null || TrackedChanges.IsDeleted(e, removed)) continue;
                    else if (e.LocalName == "variable" && e.NamespaceURI == BlockSelector.MadCapNs)
                    {
                        string old;
                        names[at] = (names.TryGetValue(at, out old) ? old : "") + "[" + e.GetAttribute("name") + "]";
                    }
                    else walk(e);
                }
            };
            walk(edits[0].Element);
            Func<int, int, string> slice = (from, to) =>
            {
                var sb = new StringBuilder();
                var x = from;
                foreach (var kv in names.Where(k => k.Key >= from && (k.Key < to || k.Key == text.Length && to == text.Length)))
                {
                    sb.Append(text, x, kv.Key - x).Append(kv.Value);
                    x = kv.Key;
                }
                return sb.Append(text, x, to - x).ToString();
            };

            var starts = SentenceStarts(text);
            var first = found.Ranges[0][0];
            var lastTo = found.Ranges[found.Ranges.Count - 1][1];
            var start = starts.LastOrDefault(x => x <= first);
            var end = starts.Any(x => x > lastTo) ? starts.First(x => x > lastTo) : text.Length;
            while (end > lastTo && char.IsWhiteSpace(text[end - 1])) end--;

            var segments = new List<DiffSegment>();
            Action<DiffKind, string> add = (kind, value) => { if (value.Length > 0) segments.Add(new DiffSegment { Kind = kind, Text = value }); };
            var at2 = start;
            for (var i = 0; i < edits.Count; i++)
            {
                var range = found.Ranges[i];
                add(DiffKind.Same, slice(at2, range[0]));
                add(DiffKind.Deleted, text.Substring(range[0], range[1] - range[0]));
                add(DiffKind.Inserted, edits[i].Text);
                at2 = range[1];
            }
            add(DiffKind.Same, slice(at2, end));
            return segments;
        }

        private sealed class Located
        {
            public List<XmlText> Nodes;
            public List<int[]> Ranges;           // where each edit's [from, to) is in the text now
        }

        /// <summary>Where the edits of one element are in its text now. Null when the text one of them changes is gone.</summary>
        private static Located Locate(XmlElement element, IEnumerable<TextEdit> edits)
        {
            var nodes = Readable(element);
            var a = WordDiff.Tokens(edits.First().Original);
            var b = WordDiff.Tokens(Text(nodes));
            if ((long)a.Count * b.Count > WordDiff.MaxCells) return null;
            var map = Map(a, b, WordDiff.Chunks(a, b, true));

            var ranges = new List<int[]>();
            foreach (var e in edits)
            {
                int s = 0, offset = 0;
                while (s < a.Count && offset < e.Start) offset += a[s++].Length;
                if (offset != e.Start) return null;
                int n = 0, length = 0;
                while (length < e.Length && s + n < a.Count) length += a[s + n++].Length;
                if (length != e.Length) return null;

                int from;
                if (n > 0)
                {
                    for (var k = 0; k < n; k++) if (map[s + k] < 0 || map[s + k] != map[s] + k) return null;
                    from = Offset(b, map[s]);
                }
                else if (s > 0 && map[s - 1] >= 0) from = Offset(b, map[s - 1] + 1);
                else if (s < a.Count && map[s] >= 0) from = Offset(b, map[s]);
                else return null;
                ranges.Add(new[] { from, n > 0 ? Offset(b, map[s] + n) : from });
            }
            return new Located { Nodes = nodes, Ranges = ranges };
        }

        /// <summary>
        /// The word-level replacements that make <paramref name="edits"/> in the topic as it is now. Null when the text one of
        /// them changes is no longer there.
        /// </summary>
        internal static List<StyleFinding> Plan(XmlDocument document, IEnumerable<TextEdit> edits)
        {
            var plan = new List<StyleFinding>();
            foreach (var element in edits.GroupBy(e => e.Element))
            {
                XmlNode root = element.Key;
                while (root.ParentNode != null) root = root.ParentNode;
                if (root != document) return null;
                var found = Locate(element.Key, element);
                if (found == null) return null;

                var targets = new List<KeyValuePair<XmlText, TextEdit>>();
                var i = 0;
                foreach (var e in element)
                {
                    int from = found.Ranges[i][0], to = found.Ranges[i++][1];
                    XmlText node = null;
                    int at = 0, inside = 0;
                    foreach (var t in found.Nodes)
                    {
                        var stop = at + t.Data.Length;
                        // An insertion goes at the end of the node with the word before it.
                        if (from >= at && to <= stop && (from != to ? from < stop : from > at || from == 0)) { node = t; inside = from - at; break; }
                        at = stop;
                    }
                    if (node == null) return null;
                    targets.Add(new KeyValuePair<XmlText, TextEdit>(node, new TextEdit { Start = inside, Length = to - from, Text = e.Text }));
                }

                foreach (var node in targets.GroupBy(t => t.Key, t => t.Value))
                    if (!WordDiff.PlanRun(node.Key, Apply(node.Key.Data, node), TextRuns.BlockOf(node.Key), plan, true)) return null;
            }
            return plan;
        }

        /// <summary>For each old token, the token it is now, or -1 when it changed.</summary>
        private static int[] Map(List<string> a, List<string> b, List<int[]> chunks)
        {
            var map = new int[a.Count];
            int x = 0, y = 0;
            foreach (var c in chunks.Concat(new[] { new[] { a.Count, a.Count, b.Count, b.Count } }))
            {
                for (; x < c[0]; x++, y++) map[x] = y;
                for (; x < c[1]; x++) map[x] = -1;
                y = c[3];
            }
            return map;
        }
    }
}

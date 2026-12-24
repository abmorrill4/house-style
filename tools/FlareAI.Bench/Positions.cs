using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.Scoring;

namespace FlareAI.Bench
{
    /// <summary>Where a finding is, in the labels' terms: block XPath and offsets into the block's plain text (docs/testing/CORPUS.md).</summary>
    public sealed class Position
    {
        public string Block;
        public int Start, End;
    }

    /// <summary>
    /// Positions the engine's findings in one document. The engine says where a finding is in its own terms (lint lines, text runs, anchors);
    /// this maps that to DOM nodes and then to block text with FlareAI.Scoring's own extraction, so the engine's idea of a line never
    /// decides what a block is. Each method returns one entry per finding, null where the finding can't be placed: the caller reports
    /// those as unpositioned.
    /// </summary>
    public sealed class Positions
    {
        private readonly Func<string, string> _variables;
        private readonly Dictionary<XmlElement, BlockText> _blocks = new Dictionary<XmlElement, BlockText>();

        public Positions(Func<string, string> variables) { _variables = variables; }

        /// <summary>
        /// Positions for <see cref="ActionRunner.Lint"/> findings of <paramref name="blocks"/>. Lint is deterministic, so the same lines are
        /// linted again here and hit n is finding n, after the hits the plugin drops (entirely inside variable values). Each pair is verified.
        /// </summary>
        public Position[] Lint(IList<XmlNode> blocks, IStyleService style, string project, IList<StyleFinding> findings)
        {
            var result = new Position[findings.Count];
            var lines = TextLines.Of(blocks, _variables);
            var hits = new List<KeyValuePair<LintHit, List<Segment>>>();
            foreach (var h in style.Lint(lines.ConvertAll(l => l.ToLint()), project))
            {
                var runs = lines[h.Index].Segments.Where(s => s.Offset < h.Start + h.Length && h.Start < s.Offset + s.Text.Length && s.Run != null && s.Run.Value.Trim().Length > 0).ToList();
                if (runs.Count > 0) hits.Add(new KeyValuePair<LintHit, List<Segment>>(h, runs));
            }
            if (hits.Count != findings.Count) return result;
            for (var i = 0; i < hits.Count; i++)
            {
                var h = hits[i].Key;
                Segment first = hits[i].Value[0], last = hits[i].Value[hits[i].Value.Count - 1];
                int from = Math.Max(h.Start, first.Offset) - first.Offset;
                int firstTo = Math.Min(h.Start + h.Length, first.Offset + first.Text.Length) - first.Offset;
                if (findings[i].RuleId != h.RuleId || findings[i].Excerpt != first.Run.Value.Substring(from, firstTo - from)) continue;
                result[i] = Span(first.Run, from, last.Run, Math.Min(h.Start + h.Length, last.Offset + last.Text.Length) - last.Offset);
            }
            return result;
        }

        /// <summary>
        /// Positions for the structure findings of <paramref name="blocks"/> (rule tables applied or not). These are about elements, and the
        /// finding's text anchor may be elsewhere (an image has no text), so the element is found again: the n-th finding of a rule is
        /// the n-th element that breaks it.
        /// </summary>
        public Position[] Structure(IList<XmlNode> blocks, IList<StyleFinding> findings)
        {
            var result = new Position[findings.Count];
            var elements = blocks.OfType<XmlElement>().SelectMany(b => new[] { b }.Concat(Xhtml.Descendants(b))).ToList();
            foreach (var group in Enumerable.Range(0, findings.Count).GroupBy(i => findings[i].Rule))
            {
                var at = group.ToList();
                if (group.Key == "Structure.HardCoded") { HardCoded(findings, at, result); continue; }
                if (group.Key == "Structure.AltText")
                {
                    foreach (var i in at)
                    {
                        XmlElement img;
                        if (FindingLocator.TryLocateImage(findings[i].Block == null ? blocks[0].OwnerDocument : findings[i].Block.OwnerDocument, findings[i], out img))
                            result[i] = new Position { Block = Xhtml.XPathOf(img) };
                    }
                    continue;
                }
                var broken = Broken(group.Key, elements);
                if (group.Key == "Structure.LinkText")
                    broken = broken.Where(e => at.Any(i => findings[i].Suggestion.StartsWith("Link text \"" + LinkTextOf(e) + "\" ", StringComparison.Ordinal))).ToList();
                if (broken.Count != at.Count) continue;
                for (var k = 0; k < at.Count; k++) result[at[k]] = group.Key == "Structure.LinkText" ? Inline(broken[k]) : Whole(broken[k]);
            }
            return result;
        }

        /// <summary>The position of a finding that is anchored on one text run (AI findings).</summary>
        public Position Anchored(XmlDocument doc, StyleFinding f)
        {
            XmlText run; int start;
            if (f.Block == null || string.IsNullOrEmpty(f.Excerpt) || !FindingLocator.TryLocate(doc, f, out run, out start)) return null;
            return Span(run, start, run, start + f.Excerpt.Length);
        }

        private static List<XmlElement> Broken(string rule, List<XmlElement> elements)
        {
            var list = new List<XmlElement>();
            int lastLevel = 0, h1s = 0;
            foreach (var el in elements)
            {
                var name = el.LocalName.ToLowerInvariant();
                if (name.Length == 2 && name[0] == 'h' && char.IsDigit(name[1]))
                {
                    var level = name[1] - '0';
                    if (level == 1 && ++h1s > 1 && rule == "Structure.OneH1") list.Add(el);
                    if (lastLevel > 0 && level > lastLevel + 1 && rule == "Structure.HeadingOrder") list.Add(el);
                    lastLevel = level;
                }
                else if (name == "table" && rule == "Structure.TableHeader" && el.SelectSingleNode(".//*[local-name()='th']") == null) list.Add(el);
                else if (rule == "Structure.LinkText" && (name == "a" || (name == "xref" && el.NamespaceURI == BlockSelector.MadCapNs))) list.Add(el);
            }
            return list;
        }

        private static string LinkTextOf(XmlElement el) { return Regex.Replace(el.InnerText, @"\s+", " ").Trim().TrimEnd('.', '!'); }

        /// <summary>A typed phone number, address or URL is a span of one run; repeats in one block are taken in document order.</summary>
        private void HardCoded(IList<StyleFinding> findings, List<int> at, Position[] result)
        {
            foreach (var group in at.Where(i => findings[i].Block != null).GroupBy(i => new { findings[i].Block, findings[i].Before, findings[i].Excerpt }))
            {
                var found = new List<Position>();
                foreach (var run in TextRuns.Of(new List<XmlNode> { group.Key.Block }))
                {
                    if (InsideLink(run)) continue;
                    for (var i = run.Value.IndexOf(group.Key.Excerpt, StringComparison.Ordinal); i >= 0; i = run.Value.IndexOf(group.Key.Excerpt, i + 1, StringComparison.Ordinal))
                        if (run.Value.Substring(Math.Max(0, i - 40), Math.Min(i, 40)) == group.Key.Before)
                            found.Add(Span(run, i, run, i + group.Key.Excerpt.Length));
                }
                var which = group.ToList();
                if (found.Count != which.Count) continue;
                for (var k = 0; k < which.Count; k++) result[which[k]] = found[k];
            }
        }

        private static bool InsideLink(XmlNode n)
        {
            for (var p = n.ParentNode; p != null; p = p.ParentNode)
                if (p.LocalName == "a" || p.LocalName == "xref") return true;
            return false;
        }

        /// <summary>A whole element: a heading or a table.</summary>
        private Position Whole(XmlElement el)
        {
            return new Position { Block = Xhtml.XPathOf(el), End = Text(el).Text.Length };
        }

        /// <summary>An inline element, as a span of the block it is in.</summary>
        private Position Inline(XmlElement el)
        {
            var runs = TextRuns.Of(new List<XmlNode> { el });
            return runs.Count == 0 ? null : Span(runs[0], 0, runs[runs.Count - 1], runs[runs.Count - 1].Value.Length);
        }

        private Position Span(XmlText first, int from, XmlText last, int to)
        {
            var block = BlockOf(first);
            if (block == null) return null;
            var text = Text(block);
            var start = Xhtml.OffsetOf(text, first, from);
            var end = BlockOf(last) == block ? Xhtml.OffsetOf(text, last, to) : text.Text.Length;   // a hit that runs on into a nested block ends with its own
            return start < 0 || end < start ? null : new Position { Block = text.XPath, Start = start, End = end };
        }

        private static XmlElement BlockOf(XmlNode n)
        {
            for (var p = n.ParentNode as XmlElement; p != null; p = p.ParentNode as XmlElement)
                if (Xhtml.IsBlock(p.Name)) return p;
            return null;
        }

        private BlockText Text(XmlElement el)
        {
            BlockText t;
            if (!_blocks.TryGetValue(el, out t)) _blocks[el] = t = Xhtml.Extract(el, _variables);
            return t;
        }
    }
}

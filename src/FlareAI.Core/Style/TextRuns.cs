using System;
using System.Collections.Generic;
using System.Xml;
using FlareAI.Core.Editing;

namespace FlareAI.Core.Style
{
    /// <summary>
    /// The text nodes of a block that an author can actually edit: in document order, skipping pending
    /// tracked deletions and text owned by opaque MadCap elements (snippets, index keywords, …).
    /// Lint and fixes work per run, so a match never spans markup.
    /// </summary>
    public static class TextRuns
    {
        private static readonly HashSet<string> Opaque = new HashSet<string>
        {
            "snippetBlock", "snippetText", "keyword", "concept", "annotation", "variable", "glossaryTerm", "toggler"
        };

        /// <summary>
        /// Literal text: file paths, commands, JSON, and an equation. Never linted (a path isn't a sentence) and never an editable
        /// run, so no AI edit can change it. A sentence is read with one word in its place. Bench: the linter flagged
        /// "FlareAI/owners.txt" as a product name to replace.
        /// </summary>
        public static readonly HashSet<string> Literal = new HashSet<string> { "code", "pre", "kbd", "samp", "var" };

        public static bool IsLiteral(XmlNode n)
        {
            if (n.NodeType != XmlNodeType.Element) return false;
            if (n.NamespaceURI == BlockSelector.MadCapNs) return n.LocalName == "equation";
            return n.LocalName == "math" || n.NamespaceURI.Length == 0 && Literal.Contains(n.LocalName);   // MathML has its own namespace
        }

        /// <summary>
        /// Code that isn't part of any sentence: a script, a style block, and everything in a code snippet but its caption. Never
        /// linted and never an editable run, like <see cref="IsLiteral"/>. The caption is the writer's own words.
        /// </summary>
        public static bool IsCode(XmlNode n)
        {
            if (n.ParentNode != null && IsMadCap(n.ParentNode, "codeSnippet")) return !IsMadCap(n, "codeSnippetCaption");
            return IsMadCap(n, "codeSnippetBody") || n.NodeType == XmlNodeType.Element && n.NamespaceURI != BlockSelector.MadCapNs && (n.LocalName == "script" || n.LocalName == "style");
        }

        private static bool IsMadCap(XmlNode n, string name) { return n.NamespaceURI == BlockSelector.MadCapNs && n.LocalName == name; }

        public static List<XmlText> Of(IList<XmlNode> blocks)
        {
            var runs = new List<XmlText>();
            var removed = TrackedChanges.RemoveIds(blocks.Count > 0 ? blocks[0].OwnerDocument : null);
            foreach (var b in blocks) Walk(b, removed, runs);
            return runs;
        }

        private static void Walk(XmlNode n, HashSet<string> removed, List<XmlText> runs)
        {
            if (IsCode(n)) return;
            if (n.NodeType == XmlNodeType.Text)
            {
                if (n.Value.Trim().Length > 0) runs.Add((XmlText)n);
                return;
            }
            if (n.NodeType != XmlNodeType.Element) return;
            if (n.NamespaceURI == BlockSelector.MadCapNs && Opaque.Contains(n.LocalName)) return;
            if (IsLiteral(n)) return;
            if (TrackedChanges.IsDeleted(n, removed)) return;
            foreach (XmlNode c in n.ChildNodes) Walk(c, removed, runs);
        }

        /// <summary>
        /// True when Flare can't write a tracked change at the start of this run: in a paragraph, heading, cell or div,
        /// replacing text that begins right after an element (a link, variable, image, bold, an earlier tracked change)
        /// puts a paragraph inside the paragraph. List items and definitions take the change as it should be
        /// (verified Flare 2026, docs/flare-api-notes.md).
        /// </summary>
        public static bool SplitsBlockAtStart(XmlNode run) { return SplitsBlockAfter(run) != null; }

        /// <summary>The element (or comment) that <see cref="SplitsBlockAtStart"/> is about; null when the run can be written.</summary>
        public static XmlNode SplitsBlockAfter(XmlNode run)
        {
            // The first text of formatted text starts where the formatting does.
            var node = run;
            while (node.PreviousSibling == null && node.ParentNode != null && Inline.Contains(node.ParentNode.LocalName)) node = node.ParentNode;
            var parent = node.ParentNode;
            if (parent == null || parent.LocalName == "li" || parent.LocalName == "dd") return null;
            var before = node.PreviousSibling;
            return before != null && (before.NodeType == XmlNodeType.Element || before.NodeType == XmlNodeType.Comment) ? before : null;
        }

        private static readonly HashSet<string> Inline = new HashSet<string>(StringComparer.Ordinal)
        {
            // HTML phrasing elements that can hold text, and the older ones topics still use.
            "a", "abbr", "acronym", "b", "bdi", "bdo", "big", "button", "cite", "code", "data", "del", "dfn", "em", "font", "i", "ins",
            "kbd", "label", "mark", "output", "q", "ruby", "s", "samp", "small", "span", "strike", "strong", "sub", "sup", "time",
            "tt", "u", "var",
            // MadCap's.
            "xref", "change", "footnote", "dropDownHotspot", "togglerHotSpot", "expandingHead", "expandingBody"
        };

        /// <summary>True when the run sits in an h1–h6 (heading-only rules such as sentence case apply).</summary>
        public static bool IsHeading(XmlNode run)
        {
            for (var n = run.ParentNode; n != null && n.NodeType == XmlNodeType.Element; n = n.ParentNode)
                if (n.NamespaceURI.Length == 0 && n.LocalName.Length == 2 && n.LocalName[0] == 'h' && char.IsDigit(n.LocalName[1])) return true;
            return false;
        }

        /// <summary>Smallest widening of [start, start+length) that occurs exactly once in <paramref name="text"/>.</summary>
        public static void UniqueSpan(string text, int start, int length, out int s, out int l)
        {
            s = start; l = Math.Max(length, 1);
            if (s + l > text.Length) s = Math.Max(0, text.Length - l);
            while (true)
            {
                var piece = text.Substring(s, l);
                var first = text.IndexOf(piece, StringComparison.Ordinal);
                if (first == text.LastIndexOf(piece, StringComparison.Ordinal)) return;
                if (s + l < text.Length) l++;          // grow right first: keeps the change start where it is
                else if (s > 0) { s--; l++; }
                else return;                            // whole run repeats itself: cannot do better
            }
        }

        /// <summary>The body-level block containing a node, or null when the node is detached.</summary>
        public static XmlNode BlockOf(XmlNode n)
        {
            for (var cur = n; cur != null && cur.ParentNode != null; cur = cur.ParentNode)
                if (cur.ParentNode.NodeType == XmlNodeType.Element && cur.ParentNode.LocalName == "body") return cur;
            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// Maps whatever the editor says is "selected" onto whole body-level blocks, which is the unit
    /// we send to the model and replace. v1 rule: nearest ancestor whose parent is &lt;body&gt;.
    /// Falls back to all body children when nothing is selected. Text typed straight into the body, outside any
    /// paragraph, is a block too: a topic that shows text is never treated as empty.
    /// </summary>
    public static class BlockSelector
    {
        public const string MadCapNs = "http://www.madcapsoftware.com/Schemas/MadCap.xsd";

        public static XmlElement FindBody(XmlDocument doc)
        {
            if (doc == null || doc.DocumentElement == null) return null;
            foreach (XmlNode n in doc.DocumentElement.ChildNodes)
                if (n.NodeType == XmlNodeType.Element && n.LocalName == "body") return (XmlElement)n;
            return null;
        }

        public static IList<XmlNode> SelectBlocks(XmlDocument doc, IList<XmlNode> selectionNodes)
        {
            var body = FindBody(doc);
            var result = new List<XmlNode>();
            if (body == null) return result;

            // Select all (Ctrl+A) hands us the body (or html) element itself: that's the whole topic.
            var whole = selectionNodes == null || selectionNodes.Count == 0;
            if (!whole) foreach (var n in selectionNodes) if (n == body || n == doc.DocumentElement) whole = true;
            if (whole) return BodyBlocks(body);

            var seen = new HashSet<XmlNode>();
            foreach (var n in selectionNodes)
            {
                var block = BodyLevelAncestor(n, body);
                if (block == null || seen.Contains(block)) continue;
                // A sentence straight in the body is one block, however many nodes it is in.
                foreach (var piece in InLooseText(block) ? Run(block).Where(c => c.NodeType == XmlNodeType.Element || IsLooseText(c)) : new[] { block })
                    if (seen.Add(piece)) result.Add(piece);
            }

            // document order, in case the editor handed us nodes end-first
            result.Sort((a, b) => IndexInParent(a).CompareTo(IndexInParent(b)));

            // Inside one list or table, send only the items/rows touched (siblings), not the whole list or table:
            // smaller prompts, smaller tracked changes. Mixed or structural selections keep the whole block.
            if (result.Count == 1 && IsContainer(result[0]))
            {
                var units = Units(selectionNodes, result[0]);
                if (units != null) return units;
            }
            return result;
        }

        /// <summary>The body's children that are content: its elements, and any text that sits outside them.</summary>
        public static List<XmlNode> BodyBlocks(XmlElement body)
        {
            var result = new List<XmlNode>();
            foreach (XmlNode child in body.ChildNodes)
                if (child.NodeType == XmlNodeType.Element || IsLooseText(child)) result.Add(child);
            return result;
        }

        // What is a block, for the whole engine. Anything else in the body is inline, like a tracked change, a link or an
        // element we don't know, and belongs to the sentence around it.
        private static readonly HashSet<string> BlockNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "address", "article", "aside", "blockquote", "caption", "center", "col", "colgroup", "dd", "details", "dir", "div", "dl",
            "dt", "fieldset", "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li",
            "main", "menu", "nav", "noscript", "ol", "p", "pre", "script", "section", "style", "summary", "table", "tbody", "td",
            "tfoot", "th", "thead", "title", "tr", "ul"
        };
        private static readonly HashSet<string> MadCapBlockNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "codeSnippet", "codeSnippetBody", "dropDown", "dropDownBody", "dropDownHead", "dropDownHotspot", "expandingBody",
            "expandingHead", "microContent", "multipleChoice", "pageBreak", "question", "slideshow", "snippetBlock", "togglerHotSpot"
        };

        /// <summary>A block element, or a wrapper (a tracked change, a condition) with a block inside it.</summary>
        public static bool IsBlock(XmlNode n)
        {
            if (n.NodeType != XmlNodeType.Element) return false;
            var madcap = n.NamespaceURI == MadCapNs;
            if (madcap ? MadCapBlockNames.Contains(n.LocalName) || n.LocalName.EndsWith("Proxy", StringComparison.Ordinal) : BlockNames.Contains(n.LocalName)) return true;
            return n.ChildNodes.Cast<XmlNode>().Any(IsBlock);
        }

        /// <summary>
        /// True for a piece of a sentence that sits straight in the body, outside any paragraph: its words, or inline markup
        /// beside them. An inline element with no words anywhere around it (an image on its own) is not one.
        /// </summary>
        public static bool InLooseText(XmlNode n)
        {
            if (n.ParentNode == null || n.ParentNode.LocalName != "body" || IsBlock(n)) return false;
            var removed = TrackedChanges.RemoveIds(n.OwnerDocument);
            return Run(n).Any(c => HasWords(c, removed));
        }

        /// <summary>The node and the non-blocks on both sides of it.</summary>
        private static IEnumerable<XmlNode> Run(XmlNode n)
        {
            var first = n;
            while (first.PreviousSibling != null && !IsBlock(first.PreviousSibling)) first = first.PreviousSibling;
            for (var c = first; c != null && !IsBlock(c); c = c.NextSibling) yield return c;
        }

        private static bool HasWords(XmlNode n, HashSet<string> removed)
        {
            if (n.NodeType == XmlNodeType.Text || n.NodeType == XmlNodeType.CDATA) return n.Value.Trim().Length > 0;
            if (n.NodeType != XmlNodeType.Element || TrackedChanges.IsDeleted(n, removed)) return false;
            return (n.NamespaceURI == MadCapNs && n.LocalName == "variable") || n.ChildNodes.Cast<XmlNode>().Any(c => HasWords(c, removed));
        }

        /// <summary>A text node with words in it, not just the indentation between elements.</summary>
        public static bool IsLooseText(XmlNode n)
        {
            return n.NodeType == XmlNodeType.Text && n.Value.Trim().Length > 0;
        }

        private static bool IsContainer(XmlNode block)
        {
            return block.NamespaceURI.Length == 0 && (block.LocalName == "ul" || block.LocalName == "ol" || block.LocalName == "table" || block.LocalName == "dl");
        }

        /// <summary>The li / tr / dt-dd items holding the selection, if they are siblings; otherwise null.</summary>
        private static IList<XmlNode> Units(IList<XmlNode> selectionNodes, XmlNode container)
        {
            var units = new List<XmlNode>();
            foreach (var n in selectionNodes)
            {
                XmlNode unit = null;
                for (var cur = n; cur != null && cur != container; cur = cur.ParentNode)
                    if (cur.NodeType == XmlNodeType.Element && cur.NamespaceURI.Length == 0 &&
                        (cur.LocalName == "li" || cur.LocalName == "tr" || cur.LocalName == "dt" || cur.LocalName == "dd"))
                        unit = cur; // keep climbing: the outermost item below the container wins (nested lists stay whole)
                if (unit == null) return null;
                if (!units.Contains(unit)) units.Add(unit);
            }
            if (units.Count == 0) return null;
            var parent = units[0].ParentNode;
            if (units.Exists(u => u.ParentNode != parent)) return null;
            units.Sort((a, b) => IndexInParent(a).CompareTo(IndexInParent(b)));
            return units;
        }

        /// <summary>Snippet blocks and other opaque includes cannot be rewritten in place.</summary>
        public static bool IsOpaque(XmlNode block)
        {
            if (block == null || block.NamespaceURI != MadCapNs) return false;
            switch (block.LocalName)
            {
                case "snippetBlock":
                case "snippetText":
                case "variable":
                case "keyword":
                case "concept":
                case "pageBreak":
                    return true;
                default:
                    return false;
            }
        }

        private static XmlNode BodyLevelAncestor(XmlNode n, XmlElement body)
        {
            var cur = n;
            while (cur != null && cur.ParentNode != null)
            {
                if (cur.ParentNode == body) return cur.NodeType == XmlNodeType.Element || IsLooseText(cur) ? cur : null;
                cur = cur.ParentNode;
            }
            return null;
        }

        private static int IndexInParent(XmlNode n)
        {
            var i = 0;
            for (var s = n.ParentNode.FirstChild; s != null; s = s.NextSibling, i++)
                if (s == n) return i;
            return int.MaxValue;
        }
    }
}

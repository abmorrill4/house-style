using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// What a new topic's body may hold, checked before the file is written. It is separate from
    /// <see cref="XhtmlValidator"/>, which compares a rewrite with its original.
    /// </summary>
    public static class NewTopicCheck
    {
        private static readonly string[] Allowed = { "h1", "h2", "h3", "h4", "p", "ul", "ol", "li", "table", "thead", "tbody", "tr", "th", "td", "strong", "em", "code", "pre" };

        // Every attribute MadCap's schema requires of an annotation.
        private static readonly string[] Annotation = { "createDate", "creator", "initials", "comment", "editor", "editDate" };

        /// <summary>Why these body blocks can't be written, or null when they can.</summary>
        public static string Refusal(IList<XmlElement> blocks)
        {
            if (blocks == null || blocks.Count == 0 || blocks[0].Name != "h1") return "The topic has no title.";
            var level = 1;
            foreach (var block in blocks)
            {
                var bad = Problem(block);
                if (bad != null) return bad;
                if (block.Name.Length != 2 || block.Name[0] != 'h') continue;
                var at = block.Name[1] - '0';
                if (at == 1 && block != blocks[0]) return "The topic has more than one title.";
                if (at > level + 1) return "The topic skips a heading level.";
                level = at;
            }
            return null;
        }

        private static string Problem(XmlElement e)
        {
            if (e.NamespaceURI == BlockSelector.MadCapNs && e.LocalName == "variable")
                return e.Attributes.Count == 1 && e.HasAttribute("name") && !e.HasChildNodes ? null : "The topic holds a variable that can't be written.";
            if (e.NamespaceURI == BlockSelector.MadCapNs && e.LocalName == "annotation")
                return e.Attributes.Count == Annotation.Length && Annotation.All(a => e.HasAttribute(a, BlockSelector.MadCapNs))
                    && e.ChildNodes.Cast<XmlNode>().All(n => n is XmlText) ? null : "The topic holds an annotation that can't be written.";
            if (!string.IsNullOrEmpty(e.NamespaceURI) || Array.IndexOf(Allowed, e.Name) < 0 || e.Attributes.Count > 0)
                return "The topic holds markup a new topic can't have.";
            foreach (var child in e.ChildNodes.OfType<XmlElement>())
            {
                var bad = Problem(child);
                if (bad != null) return bad;
            }
            return null;
        }
    }
}

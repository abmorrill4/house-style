using System.Linq;
using System.Xml;

namespace FlareAI.Core.Style
{
    // What the checks need to know about the topic around a run of text.
    public static partial class GrammarCheck
    {
        /// <summary>
        /// An element with nothing inside it (a variable, a snippet, an image), which stands for words or a picture. The text to
        /// check holds a U+FFFC in its place, so the spaces around it are left as they are.
        /// </summary>
        public static bool StandsForSomething(XmlElement element)
        {
            return !element.HasChildNodes;
        }

        /// <summary>
        /// A paragraph of running text, the only place a capital, an end mark or a missing word is judged. A cell, a list item,
        /// a definition or a quotation is often a fragment, and a paragraph beside a code block or a list carries its sentence on.
        /// </summary>
        public static bool IsRunningText(XmlElement paragraph)
        {
            if (paragraph.LocalName != "p") return false;
            for (var up = paragraph.ParentNode as XmlElement; up != null; up = up.ParentNode as XmlElement)
                if (up.LocalName == "li" || up.LocalName == "td" || up.LocalName == "th" || up.LocalName == "dd" || up.LocalName == "dt" || up.LocalName == "blockquote") return false;
            return Beside(paragraph.PreviousSibling, false) != "pre" && !new[] { "pre", "ul", "ol" }.Contains(Beside(paragraph.NextSibling, true));
        }

        private static string Beside(XmlNode node, bool after)
        {
            while (node != null && !(node is XmlElement)) node = after ? node.NextSibling : node.PreviousSibling;
            return node == null ? "" : node.LocalName;
        }
    }
}

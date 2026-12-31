using System.Text;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// The characters XML has no way to hold: most control characters (Word's line break is one), U+FFFE, U+FFFF and half of
    /// a surrogate pair. A topic with one doesn't open again.
    /// </summary>
    public static class XmlChars
    {
        /// <summary>True when a topic can hold every character of <paramref name="text"/>.</summary>
        public static bool Fine(string text) { return FirstBad(text, 0) < 0; }

        /// <summary><paramref name="text"/> with a space for each run of characters a topic can't hold; none beside a space.</summary>
        public static string Clean(string text)
        {
            var bad = FirstBad(text, 0);
            if (bad < 0) return text;
            var sb = new StringBuilder(text.Length);
            var at = 0;
            while (bad >= 0)
            {
                sb.Append(text, at, bad - at);
                at = bad + 1;
                while (at < text.Length && FirstBad(text, at) == at) at++;
                if ((sb.Length == 0 || !char.IsWhiteSpace(sb[sb.Length - 1])) && at < text.Length && !char.IsWhiteSpace(text[at])) sb.Append(' ');
                bad = FirstBad(text, at);
            }
            return sb.Append(text, at, text.Length - at).ToString();
        }

        /// <summary>Cleans every text, attribute, comment and the like of <paramref name="node"/> and what is in it.</summary>
        public static void Clean(XmlNode node)
        {
            if (node.Attributes != null)
                foreach (XmlAttribute a in node.Attributes)
                    if (!Fine(a.Value)) a.Value = Clean(a.Value);
            if (node is XmlCharacterData && !Fine(node.Value)) node.Value = Clean(node.Value);
            foreach (XmlNode c in node.ChildNodes) Clean(c);
        }

        private static int FirstBad(string text, int from)
        {
            for (var i = from; text != null && i < text.Length; i++)
            {
                if (XmlConvert.IsXmlChar(text[i])) continue;
                if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i])) { i++; continue; }
                return i;
            }
            return -1;
        }
    }
}

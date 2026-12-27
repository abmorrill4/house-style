using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// The blocks of a draft as rich text for a preview: headings, lists with hanging indents, tables and code samples, laid
    /// out as they will read in the topic. Every word comes from the blocks or from the variable values.
    /// </summary>
    public static class DraftRtf
    {
        // Measurements are in twips (1/1440 inch).
        private const int Indent = 360, Edge = 120;

        /// <param name="points">The size of body text.</param>
        /// <param name="width">The room for text, for the table columns.</param>
        public static string Of(IEnumerable<XmlElement> blocks, Func<string, string> variableValue, string font, float points, int width)
        {
            var size = (int)Math.Round(points * 2);
            var sb = new StringBuilder(@"{\rtf1\ansi\deff0{\fonttbl{\f0\fnil ");
            sb.Append(font).Append(@";}{\f1\fmodern Consolas;}}{\colortbl;\red190\green190\blue190;}");
            var first = true;
            foreach (var block in blocks)
            {
                if (IsList(block)) List(sb, block, 0, size, variableValue);
                else if (block.Name == "table") Table(sb, block, size, width, variableValue);
                else if (block.Name == "pre")
                {
                    Paragraph(sb, @"\li" + (Edge + Indent) + @"\ri" + Edge + @"\sa160", size);
                    sb.Append(@"\f1 ");
                    var lines = block.InnerText.Replace("\r\n", "\n").Split('\n');
                    for (var i = 0; i < lines.Length; i++)
                    {
                        if (i > 0) sb.Append(@"\line ");
                        Text(sb, lines[i]);
                    }
                    sb.Append(@"\f0\par ");
                }
                else if (block.Name.Length == 2 && block.Name[0] == 'h')
                {
                    // More room above a heading than below it, so it reads with the text it introduces.
                    var level = block.Name[1] - '0';
                    var heading = level == 1 ? size * 3 / 2 : level == 2 ? size * 5 / 4 : size;
                    Paragraph(sb, @"\li" + Edge + @"\ri" + Edge + (first ? @"\sb80" : @"\sb280") + @"\sa120", heading);
                    sb.Append(@"\b ");
                    Inline(sb, block, variableValue);
                    sb.Append(@"\b0\par ");
                }
                else
                {
                    Paragraph(sb, @"\li" + Edge + @"\ri" + Edge + @"\sa160", size);
                    Inline(sb, block, variableValue);
                    sb.Append(@"\par ");
                }
                first = false;
            }
            return sb.Append('}').ToString();
        }

        private static void Paragraph(StringBuilder sb, string format, int size)
        {
            sb.Append(@"\pard").Append(format).Append(@"\f0\fs").Append(size).Append(' ');
        }

        private static void List(StringBuilder sb, XmlElement list, int depth, int size, Func<string, string> variableValue)
        {
            var items = list.ChildNodes.OfType<XmlElement>().ToList();
            for (var i = 0; i < items.Count; i++)
            {
                // The marker hangs to the left of the text, and wrapped lines start where the text starts.
                var at = Edge + Indent * (depth + 2);
                var last = depth == 0 && i == items.Count - 1;
                Paragraph(sb, @"\fi-" + Indent + @"\li" + at + @"\ri" + Edge + @"\tx" + at + (last ? @"\sa160" : @"\sa60"), size);
                if (list.Name == "ol") sb.Append(i + 1).Append('.');
                else sb.Append(@"\bullet");
                sb.Append(@"\tab ");
                Inline(sb, items[i], variableValue);
                sb.Append(@"\par ");
                foreach (var nested in items[i].ChildNodes.OfType<XmlElement>().Where(IsList)) List(sb, nested, depth + 1, size, variableValue);
            }
        }

        private static bool IsList(XmlElement e)
        {
            return e.Name == "ul" || e.Name == "ol";
        }

        private static void Table(StringBuilder sb, XmlElement table, int size, int width, Func<string, string> variableValue)
        {
            var rows = table.GetElementsByTagName("tr").Cast<XmlElement>().ToList();
            if (rows.Count == 0) return;
            var columns = Math.Max(1, rows.Max(r => r.ChildNodes.OfType<XmlElement>().Count()));
            var column = Math.Max(Indent * 2, (width - 3 * Edge) / columns);
            foreach (var row in rows)
            {
                var cells = row.ChildNodes.OfType<XmlElement>().ToList();
                sb.Append(@"\trowd\trgaph100\trleft").Append(Edge);
                for (var i = 0; i < columns; i++)
                {
                    foreach (var side in "tlbr") sb.Append(@"\clbrdr").Append(side).Append(@"\brdrs\brdrw10\brdrcf1");
                    sb.Append(@"\cellx").Append((Edge + column * (i + 1)).ToString(CultureInfo.InvariantCulture));
                }
                for (var i = 0; i < columns; i++)
                {
                    Paragraph(sb, @"\intbl", size);
                    if (i < cells.Count)
                    {
                        var head = cells[i].Name == "th";
                        if (head) sb.Append(@"\b ");
                        Inline(sb, cells[i], variableValue);
                        if (head) sb.Append(@"\b0 ");
                    }
                    sb.Append(@"\cell ");
                }
                sb.Append(@"\row ");
            }
            Paragraph(sb, "", size / 2);
            sb.Append(@"\par ");
        }

        private static void Inline(StringBuilder sb, XmlNode node, Func<string, string> variableValue)
        {
            foreach (XmlNode child in node.ChildNodes)
            {
                var element = child as XmlElement;
                if (element == null) { Text(sb, child.Value); continue; }
                if (IsList(element)) continue;
                if (element.LocalName == "variable")
                {
                    var name = element.GetAttribute("name");
                    Text(sb, (variableValue == null ? null : variableValue(name)) ?? name);
                    continue;
                }
                var tag = element.Name == "strong" ? "b" : element.Name == "em" ? "i" : element.Name == "code" ? "f" : null;
                if (tag != null) sb.Append(tag == "f" ? @"\f1 " : "\\" + tag + " ");
                Inline(sb, element, variableValue);
                if (tag != null) sb.Append(tag == "f" ? @"\f0 " : "\\" + tag + "0 ");
            }
        }

        private static void Text(StringBuilder sb, string text)
        {
            foreach (var c in text ?? "")
            {
                if (c == '\\' || c == '{' || c == '}') sb.Append('\\').Append(c);
                else if (c == '\n' || c == '\r' || c == '\t') sb.Append(' ');
                else if (c < 128) sb.Append(c);
                else sb.Append(@"\u").Append(unchecked((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
            }
        }
    }
}

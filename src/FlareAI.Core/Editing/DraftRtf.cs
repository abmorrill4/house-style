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
        /// <param name="measure">How wide a piece of body text is, in twips, given whether it is bold. Estimated when null.</param>
        public static string Of(IEnumerable<XmlElement> blocks, Func<string, string> variableValue, string font, float points, int width,
            Func<string, bool, int> measure = null)
        {
            if (measure == null) measure = (text, bold) => (int)(text.Length * points * (bold ? 12 : 11));
            var size = (int)Math.Round(points * 2);
            var sb = new StringBuilder(@"{\rtf1\ansi\deff0{\fonttbl{\f0\fnil ");
            sb.Append(font).Append(@";}{\f1\fmodern Consolas;}}{\colortbl;\red190\green190\blue190;\red255\green240\blue150;}");
            var first = true;
            foreach (var block in blocks)
            {
                if (IsList(block)) List(sb, block, 0, size, variableValue);
                else if (block.Name == "table") Table(sb, block, size, width, variableValue, measure);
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

        private static void Table(StringBuilder sb, XmlElement table, int size, int width, Func<string, string> variableValue, Func<string, bool, int> measure)
        {
            var rows = table.GetElementsByTagName("tr").Cast<XmlElement>().ToList();
            if (rows.Count == 0) return;
            var columns = Math.Max(1, rows.Max(r => r.ChildNodes.OfType<XmlElement>().Count()));
            var widths = Columns(rows, columns, width - 3 * Edge, variableValue, measure);
            foreach (var row in rows)
            {
                var cells = row.ChildNodes.OfType<XmlElement>().ToList();
                sb.Append(@"\trowd\trgaph100\trleft").Append(Edge);
                var right = Edge;
                for (var i = 0; i < columns; i++)
                {
                    foreach (var side in "tlbr") sb.Append(@"\clbrdr").Append(side).Append(@"\brdrs\brdrw10\brdrcf1");
                    right += widths[i];
                    sb.Append(@"\cellx").Append(right.ToString(CultureInfo.InvariantCulture));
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

        // A cell's margins and borders, and a little so text that just fits doesn't wrap.
        private const int CellPad = 300;

        /// <summary>
        /// Column widths from what the cells hold. A table that fits takes only the room it needs; a wider one keeps each
        /// column's longest word whole, when there is room for that, and shares the rest by how much text is left.
        /// </summary>
        private static int[] Columns(List<XmlElement> rows, int columns, int room, Func<string, string> variableValue, Func<string, bool, int> measure)
        {
            var whole = new int[columns];
            var word = new int[columns];
            foreach (var row in rows)
            {
                var cells = row.ChildNodes.OfType<XmlElement>().ToList();
                for (var i = 0; i < cells.Count; i++)
                {
                    var bold = cells[i].Name == "th";
                    var text = Words(cells[i], variableValue);
                    whole[i] = Math.Max(whole[i], measure(text, bold) + CellPad);
                    foreach (var w in text.Split(' '))
                        word[i] = Math.Max(word[i], measure(w, bold) + CellPad);
                }
            }
            for (var i = 0; i < columns; i++)
            {
                whole[i] = Math.Max(Indent * 2, whole[i]);
                word[i] = Math.Max(Indent * 2, word[i]);
            }
            var all = whole.Sum();
            if (all <= room) return whole;
            var least = word.Sum();
            if (least >= room) return word.Select(w => Math.Max(1, (int)((long)w * room / least))).ToArray();
            return word.Select((w, i) => w + (int)((long)(whole[i] - w) * (room - least) / Math.Max(1, all - least))).ToArray();
        }

        /// <summary>A cell's words as the preview shows them.</summary>
        private static string Words(XmlNode node, Func<string, string> variableValue)
        {
            var element = node as XmlElement;
            if (element == null) return node.Value ?? "";
            if (element.LocalName == "variable") return Value(element, variableValue);
            return string.Concat(element.ChildNodes.Cast<XmlNode>().Select(c => Words(c, variableValue)).ToArray());
        }

        private static string Value(XmlElement variable, Func<string, string> variableValue)
        {
            var name = variable.GetAttribute("name");
            return (variableValue == null ? null : variableValue(name)) ?? name;
        }

        private static void Inline(StringBuilder sb, XmlNode node, Func<string, string> variableValue)
        {
            foreach (XmlNode child in node.ChildNodes)
            {
                var element = child as XmlElement;
                if (element == null) { Text(sb, child.Value); continue; }
                if (IsList(element)) continue;
                // Shaded, as the editor shades annotated text.
                if (element.LocalName == "annotation")
                {
                    sb.Append(@"\highlight2 ");
                    Inline(sb, element, variableValue);
                    sb.Append(@"\highlight0 ");
                    continue;
                }
                if (element.LocalName == "variable")
                {
                    Text(sb, Value(element, variableValue));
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

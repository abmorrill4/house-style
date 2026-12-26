using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FlareAI.Core.Style
{
    /// <summary>
    /// The blank rules workbook, made from the plugin's Templates files: a Rules sheet (the CSV's header and example rows,
    /// with drop-down lists for Type and Level) and an Instructions sheet. Written as the smallest workbook Excel opens,
    /// in a zip with stored entries, so nothing extra ships.
    /// </summary>
    public static class RulesTemplate
    {
        /// <summary>The plugin folder's subfolder that holds the template and prompt files.</summary>
        public const string Folder = "Templates";
        public const string CsvFile = "rules-template.csv";
        public const string InstructionsFile = "rules-template-instructions.txt";
        public const string PromptFile = "convert-prompt.txt";

        /// <summary>The prompt that has a writer's own AI convert their style guide.</summary>
        public static string Prompt(string templates) { return File.ReadAllText(Path.Combine(templates, PromptFile), Encoding.UTF8); }

        /// <summary>Writes the blank template workbook to <paramref name="path"/>.</summary>
        public static void Save(string templates, string path)
        {
            var bytes = Workbook(File.ReadAllText(Path.Combine(templates, CsvFile), Encoding.UTF8),
                                 File.ReadAllText(Path.Combine(templates, InstructionsFile), Encoding.UTF8));
            File.WriteAllBytes(path, bytes);
        }

        /// <summary>The workbook's bytes, from the CSV of its Rules sheet and the lines of its Instructions sheet.</summary>
        public static byte[] Workbook(string rulesCsv, string instructions)
        {
            var rows = Csv(rulesCsv);
            var lines = (instructions ?? "").Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Select(l => l.Split('\t').ToList()).ToList();   // a tab starts the next column
            const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
            const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            const string Pkg = "http://schemas.openxmlformats.org/package/2006/relationships";
            const string Ct = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

            var parts = new List<KeyValuePair<string, string>>();
            Action<string, string> part = (name, xml) => parts.Add(new KeyValuePair<string, string>(name, Head + xml));
            part("[Content_Types].xml",
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/xl/workbook.xml\" ContentType=\"" + Ct + "sheet.main+xml\"/>" +
                "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"" + Ct + "worksheet+xml\"/>" +
                "<Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"" + Ct + "worksheet+xml\"/>" +
                "<Override PartName=\"/xl/styles.xml\" ContentType=\"" + Ct + "styles+xml\"/>" +
                "</Types>");
            part("_rels/.rels",
                "<Relationships xmlns=\"" + Pkg + "\"><Relationship Id=\"rId1\" Type=\"" + Rel + "/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            part("xl/workbook.xml",
                "<workbook xmlns=\"" + Main + "\" xmlns:r=\"" + Rel + "\"><sheets>" +
                "<sheet name=\"Rules\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"Instructions\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>");
            part("xl/_rels/workbook.xml.rels",
                "<Relationships xmlns=\"" + Pkg + "\">" +
                "<Relationship Id=\"rId1\" Type=\"" + Rel + "/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                "<Relationship Id=\"rId2\" Type=\"" + Rel + "/worksheet\" Target=\"worksheets/sheet2.xml\"/>" +
                "<Relationship Id=\"rId3\" Type=\"" + Rel + "/styles\" Target=\"styles.xml\"/>" +
                "</Relationships>");
            // Style 1 is the bold heading, style 2 wraps a cell's text. Both rows and the instructions are stored as text.
            part("xl/styles.xml",
                "<styleSheet xmlns=\"" + Main + "\">" +
                "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
                "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
                "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
                "<xf numFmtId=\"49\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf></cellXfs>" +
                "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");

            var type = Math.Max(0, rows.Count == 0 ? 0 : rows[0].IndexOf("Type"));
            var level = rows.Count == 0 ? -1 : rows[0].IndexOf("Level");
            var lists = new StringBuilder("<dataValidations count=\"" + (level >= 0 ? 2 : 1) + "\">" + List(type, "Word,Term,Guideline,Pattern"));
            if (level >= 0) lists.Append(List(level, "Error,Warning,Suggestion"));
            part("xl/worksheets/sheet1.xml",
                "<worksheet xmlns=\"" + Main + "\">" +
                "<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>" +
                Columns(new[] { 12, 24, 22, 40, 12, 30, 30, 30, 30 }) + SheetData(rows) + lists + "</dataValidations></worksheet>");
            part("xl/worksheets/sheet2.xml", "<worksheet xmlns=\"" + Main + "\">" + Columns(new[] { 18, 110 }) + SheetData(lines) + "</worksheet>");
            return Zip(parts);
        }

        private static string List(int column, string values)
        {
            var c = Letter(column);
            return "<dataValidation type=\"list\" allowBlank=\"1\" showErrorMessage=\"1\" sqref=\"" + c + "2:" + c + (RulesFile.MaxRules + 1) + "\"><formula1>\"" + values + "\"</formula1></dataValidation>";
        }

        private static string Letter(int column) { return ((char)('A' + column)).ToString(); }

        private static string Columns(int[] widths)
        {
            return "<cols>" + string.Concat(widths.Select((w, i) => "<col min=\"" + (i + 1) + "\" max=\"" + (i + 1) + "\" width=\"" + w + "\" style=\"2\" customWidth=\"1\"/>").ToArray()) + "</cols>";
        }

        private static string SheetData(List<List<string>> rows)
        {
            var sb = new StringBuilder("<sheetData>");
            for (var r = 0; r < rows.Count; r++)
            {
                sb.Append("<row r=\"" + (r + 1) + "\">");
                for (var c = 0; c < rows[r].Count; c++)
                    if (rows[r][c].Length > 0)
                        sb.Append("<c r=\"" + Letter(c) + (r + 1) + "\" t=\"inlineStr\" s=\"" + (r == 0 ? 1 : 2) + "\"><is><t xml:space=\"preserve\">" +
                                  System.Security.SecurityElement.Escape(rows[r][c]) + "</t></is></c>");
                sb.Append("</row>");
            }
            return sb.Append("</sheetData>").ToString();
        }

        /// <summary>The template's own CSV (quoted cells may hold commas).</summary>
        private static List<List<string>> Csv(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            var quoted = false;
            text = (text ?? "").TrimStart('﻿').Replace("\r\n", "\n").TrimEnd('\n') + "\n";
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else cell.Append(c);
                }
                else if (c == '"' && cell.Length == 0) quoted = true;
                else if (c == ',' || c == '\n')
                {
                    row.Add(cell.ToString()); cell.Length = 0;
                    if (c == '\n') { rows.Add(row); row = new List<string>(); }
                }
                else cell.Append(c);
            }
            return rows;
        }

        // ---- zip: stored entries only (ZipArchive is .NET 4.5+) -------------------------------------------------

        private static byte[] Zip(List<KeyValuePair<string, string>> parts)
        {
            var file = new MemoryStream();
            var directory = new MemoryStream();
            var w = new BinaryWriter(file);
            var d = new BinaryWriter(directory);
            const ushort Date = 0x2821, Time = 0;   // 2000-01-01: the same files make the same bytes
            foreach (var p in parts)
            {
                var name = Encoding.UTF8.GetBytes(p.Key);
                var data = new UTF8Encoding(false).GetBytes(p.Value);
                var crc = Crc(data);
                var offset = (uint)file.Position;
                w.Write(0x04034B50u); w.Write((ushort)20); w.Write((ushort)0x0800); w.Write((ushort)0);
                w.Write(Time); w.Write(Date); w.Write(crc); w.Write((uint)data.Length); w.Write((uint)data.Length);
                w.Write((ushort)name.Length); w.Write((ushort)0); w.Write(name); w.Write(data);
                d.Write(0x02014B50u); d.Write((ushort)20); d.Write((ushort)20); d.Write((ushort)0x0800); d.Write((ushort)0);
                d.Write(Time); d.Write(Date); d.Write(crc); d.Write((uint)data.Length); d.Write((uint)data.Length);
                d.Write((ushort)name.Length); d.Write((ushort)0); d.Write((ushort)0); d.Write((ushort)0); d.Write((ushort)0);
                d.Write(0u); d.Write(offset); d.Write(name);
            }
            var start = (uint)file.Position;
            var central = directory.ToArray();
            w.Write(central);
            w.Write(0x06054B50u); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)parts.Count); w.Write((ushort)parts.Count);
            w.Write((uint)central.Length); w.Write(start); w.Write((ushort)0);
            w.Flush();
            return file.ToArray();
        }

        private static uint Crc(byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
            {
                crc ^= b;
                for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
            return ~crc;
        }
    }
}

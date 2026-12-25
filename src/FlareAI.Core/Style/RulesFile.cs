using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace FlareAI.Core.Style
{
    /// <summary>The rules a rules file holds, and what the writer should know about the rows that didn't make it.</summary>
    public sealed class RulesFileResult
    {
        public List<RuleCandidate> Rules { get; private set; } = new List<RuleCandidate>();
        /// <summary>One plain sentence per row (or column, or cap) that was skipped or needs a look.</summary>
        public List<string> Notes { get; private set; } = new List<string>();
        private readonly Dictionary<RuleCandidate, string> _where = new Dictionary<RuleCandidate, string>();

        /// <summary>"Row 5" (spreadsheets and CSV) or "Line 12" (Markdown): where the rule came from in the file.</summary>
        public string Where(RuleCandidate c) { string w; return _where.TryGetValue(c, out w) ? w : ""; }

        internal void Add(RuleCandidate c, string where) { _where[c] = where; Rules.Add(c); }
    }

    /// <summary>
    /// Reads a rules file (the template's Excel workbook, CSV or Markdown table) into the candidates Import Rules reviews,
    /// with no AI. The file is untrusted input: every cell is checked, sizes are capped, nothing in it is followed as a
    /// path or a link, and a row can only ever describe the one rule it is.
    /// </summary>
    public static class RulesFile
    {
        public const int MaxBytes = 10 * 1024 * 1024;
        public const int MaxRules = 2000;
        public const int MaxWordsChars = 500;
        public const int MaxWords = 50;
        public const int MaxWordChars = 100;
        public const int MaxTextChars = 1000;
        public const int MaxPatternChars = 300;
        private const int MaxColumns = 40;
        private const int MaxNotes = 200;

        /// <summary>The source-sentence value of the template's example rows, which are skipped.</summary>
        public const string ExampleMarker = "Template example";

        // ---- columns ---------------------------------------------------------------------------------------

        private enum Field { Type, Avoid, Write, Guideline, Level, Reason, Bad, Good, Quote }

        private static readonly Dictionary<string, Field> Headings = BuildHeadings();

        private static Dictionary<string, Field> BuildHeadings()
        {
            var map = new Dictionary<string, Field>(StringComparer.Ordinal);
            Action<Field, string> add = (f, names) => { foreach (var n in names.Split('|')) map[n] = f; };
            add(Field.Type, "type|ruletype|kind|kindofrule");
            add(Field.Avoid, "dontwrite|donotwrite|avoid|dontuse|donotuse|insteadof|notthis|wordstoavoid|wordtoavoid|wrong|pattern");
            add(Field.Write, "writeinstead|write|use|useinstead|writethis|prefer|preferred|preferredterm|replacement|correct|term");
            add(Field.Guideline, "guideline|guidance|rule|ruletext");
            add(Field.Level, "level|severity|priority");
            add(Field.Reason, "reason|why|rationale|explanation");
            add(Field.Bad, "badexample|bad|incorrectexample|wrongexample|before|example");
            add(Field.Good, "goodexample|good|correctexample|after");
            add(Field.Quote, "sourcesentence|source|evidence|quote|fromyourguide|originaltext");
            return map;
        }

        private static string Key(string heading) { return Regex.Replace((heading ?? "").ToLowerInvariant(), "[^a-z]", ""); }

        private static string PartWay(string where) { return where + " was skipped. The file ends partway through a row."; }

        private sealed class Row { public bool Open; public string Where; public List<string> Cells = new List<string>(); public HashSet<int> Formulas = new HashSet<int>(); }

        private sealed class Table { public List<Row> Rows = new List<Row>(); public bool Capped; }

        private sealed class Header
        {
            public int Row, Width;
            /// <summary>What separates cells, to put a pattern that holds it back together.</summary>
            public string Delimiter = "|";
            public Dictionary<Field, int> Columns = new Dictionary<Field, int>();
            public List<string> Unknown = new List<string>(), Repeated = new List<string>();
        }

        /// <summary>
        /// The header of a rules table, or null: the words to avoid with what to write (or a rule type), or a rule type
        /// with a guideline.
        /// </summary>
        private static Header ReadHeader(IList<string> cells, int row)
        {
            var h = new Header { Row = row, Width = cells.Count };
            for (var i = 0; i < cells.Count && i < MaxColumns; i++)
            {
                var name = Plain(cells[i]).Trim();
                if (name.Length == 0) continue;
                Field f;
                if (!Headings.TryGetValue(Key(name), out f)) h.Unknown.Add(Short(name));
                else if (h.Columns.ContainsKey(f)) h.Repeated.Add(Short(name));
                else h.Columns[f] = i;
            }
            var c = h.Columns;
            var type = c.ContainsKey(Field.Type);
            var ok = c.ContainsKey(Field.Avoid) && (c.ContainsKey(Field.Write) || type) || type && c.ContainsKey(Field.Guideline);
            return ok ? h : null;
        }

        // ---- reading ---------------------------------------------------------------------------------------

        /// <summary>The rules of a rules file, or null when the file isn't one (read it the usual way).</summary>
        public static RulesFileResult TryRead(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var zip = false;
                var head = new byte[4];
                if (fs.Read(head, 0, 4) == 4) zip = head[0] == 'P' && head[1] == 'K' && head[2] == 3 && head[3] == 4;
                if (fs.Length > MaxBytes)
                {
                    if (zip) return null;
                    fs.Position = 0;
                    var start = new byte[64 * 1024];
                    var n = fs.Read(start, 0, start.Length);
                    var text = NoteText.DecodeText(start.Take(n).ToArray());
                    var peek = TryReadText(text);
                    if (peek == null) return null;
                    var refused = new RulesFileResult();
                    refused.Notes.Add("This rules file is larger than 10 MB, so nothing was read. Split it into smaller files.");
                    return refused;
                }
                fs.Position = 0;
                using (var ms = new MemoryStream())
                {
                    var buf = new byte[81920]; int r;
                    while ((r = fs.Read(buf, 0, buf.Length)) > 0 && ms.Length <= MaxBytes) ms.Write(buf, 0, r);
                    return TryReadBytes(ms.ToArray());
                }
            }
        }

        /// <summary>As <see cref="TryRead"/>, for a file's bytes.</summary>
        public static RulesFileResult TryReadBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 4) return null;
            if (bytes[0] == 'P' && bytes[1] == 'K') return FromXlsx(bytes);
            // PDF, old Office and Rich Text are documents, never tables.
            if (bytes[0] == '%' && bytes[1] == 'P' || bytes[0] == 0xD0 && bytes[1] == 0xCF || bytes[0] == '{' && bytes[1] == '\\') return null;
            return TryReadText(NoteText.DecodeText(bytes));
        }

        /// <summary>A Markdown table or CSV (an AI's reply pasted into the notes box, or a text file), or null.</summary>
        public static RulesFileResult TryReadText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            return FromMarkdown(text) ?? FromCsv(text);
        }

        private static RulesFileResult FromXlsx(byte[] zip)
        {
            const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            try
            {
                if (NoteText.ZipEntryBytes(zip, "xl/workbook.xml") == null) return null;
                var shared = new List<string>();
                var ss = NoteText.ZipEntryBytes(zip, "xl/sharedStrings.xml");
                if (ss != null)
                    foreach (var si in Elements(ss, "si", S))
                    {
                        // Phonetic guides (rPh) are not part of the cell's text.
                        shared.Add(Cut(string.Concat(si.Descendants(XName.Get("t", S)).Where(t => t.Parent.Name.LocalName != "rPh").Select(t => t.Value).ToArray())));
                        if (shared.Count > 100000) break;
                    }
                var result = new RulesFileResult();
                var found = false;
                for (var n = 1; n <= 30; n++)
                {
                    var sheet = NoteText.ZipEntryBytes(zip, "xl/worksheets/sheet" + n + ".xml");
                    if (sheet == null) { if (n == 1) continue; break; }
                    var table = new Table();
                    Header header = null;
                    var seen = 0;
                    foreach (var row in Elements(sheet, "row", S))
                    {
                        var number = (string)row.Attribute("r") ?? (seen + 1).ToString();
                        var r = new Row { Where = "Row " + Short(number) };
                        foreach (var c in row.Elements(XName.Get("c", S)))
                        {
                            var at = Column((string)c.Attribute("r"), r.Cells.Count);
                            if (at >= MaxColumns) continue;
                            while (r.Cells.Count < at) r.Cells.Add("");
                            var type = (string)c.Attribute("t");
                            var v = c.Element(XName.Get("v", S));
                            var value = "";
                            int i;
                            if (type == "s") { if (v != null && int.TryParse(v.Value, out i) && i >= 0 && i < shared.Count) value = shared[i]; }
                            else if (type == "inlineStr") value = Cut(string.Concat(c.Descendants(XName.Get("t", S)).Select(t => t.Value).ToArray()));
                            else if (v != null) value = Cut(v.Value);
                            if (c.Element(XName.Get("f", S)) != null) r.Formulas.Add(at);
                            if (r.Cells.Count == at) r.Cells.Add(value); else r.Cells[at] = value;
                        }
                        if (r.Cells.All(x => x.Trim().Length == 0)) continue;
                        seen++;
                        if (header == null)
                        {
                            header = ReadHeader(r.Cells, seen);
                            if (header == null && seen >= 5) break;   // not a rules sheet (the instructions sheet)
                            continue;
                        }
                        table.Rows.Add(r);
                        if (table.Rows.Count > MaxRules) { table.Capped = true; break; }
                    }
                    if (header == null) continue;
                    found = true;
                    Read(table, header, result);
                }
                return found ? result : null;
            }
            catch (InvalidDataException ex)
            {
                Diagnostics.Log("Rules file: xlsx", ex);
                return null;   // the usual reader says what is wrong with it
            }
            catch (XmlException ex)
            {
                Diagnostics.Log("Rules file: xlsx", ex);
                return null;
            }
        }

        /// <summary>Each element of that name, read one at a time so a very large sheet is never one tree.</summary>
        private static IEnumerable<XElement> Elements(byte[] xml, string name, string ns)
        {
            using (var r = XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            {
                r.MoveToContent();
                while (!r.EOF)
                {
                    if (r.NodeType == XmlNodeType.Element && r.LocalName == name && r.NamespaceURI == ns) yield return (XElement)XNode.ReadFrom(r);
                    else r.Read();
                }
            }
        }

        /// <summary>The zero-based column of a cell reference such as "C7"; <paramref name="next"/> when it has none.</summary>
        private static int Column(string reference, int next)
        {
            if (string.IsNullOrEmpty(reference)) return next;
            var n = 0;
            var i = 0;
            for (; i < reference.Length && i < 4 && reference[i] >= 'A' && reference[i] <= 'Z'; i++) n = n * 26 + (reference[i] - 'A' + 1);
            return i == 0 ? next : n - 1;
        }

        // ---- Markdown ---------------------------------------------------------------------------------------

        private static readonly Regex Separator = new Regex(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$", RegexOptions.Compiled);

        private static RulesFileResult FromMarkdown(string text)
        {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var result = new RulesFileResult();
            var found = false;
            var hasType = false;
            var outside = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.IndexOf('|') >= 0 && i + 1 < lines.Length && lines[i + 1].IndexOf('-') >= 0 && Separator.IsMatch(lines[i + 1]))
                {
                    var header = ReadHeader(SplitRow(line), 1);
                    if (header != null)
                    {
                        found = true;
                        hasType |= header.Columns.ContainsKey(Field.Type);
                        var table = new Table();
                        var last = lines.Length - 1;
                        while (last > 0 && lines[last].Trim().Length == 0) last--;
                        var width = SplitRow(line).Count;
                        var closed = line.TrimEnd().EndsWith("|");
                        for (i += 2; i < lines.Length && lines[i].IndexOf('|') >= 0; i++)
                        {
                            if (table.Rows.Count >= MaxRules) { table.Capped = true; continue; }
                            var row = new Row { Where = "Line " + (i + 1), Cells = SplitRow(lines[i]) };
                            if (i == last && (closed && !lines[i].TrimEnd().EndsWith("|") || row.Cells.Count < width))
                            {
                                result.Notes.Add(PartWay(row.Where));
                                continue;
                            }
                            if (row.Cells.Any(c => c.Trim().Length > 0)) table.Rows.Add(row);
                        }
                        i--;
                        Read(table, header, result);
                        continue;
                    }
                }
                var t = line.Trim();
                if (t.Length > 0 && !t.StartsWith("#") && !t.StartsWith("```")) outside++;
            }
            if (!found) return null;
            // A table with a rule type is the template's. Without one, a long document that happens to hold a word list is
            // still a document, and goes the usual way so none of its other rules are lost.
            if (!hasType && outside > 3) return null;
            if (outside > 0) result.Notes.Add("Only the table was read. Lines outside it were left out.");
            return result;
        }

        /// <summary>The cells of a Markdown table row. "\|" is a pipe inside a cell.</summary>
        private static List<string> SplitRow(string line)
        {
            var cells = new List<string>();
            var sb = new StringBuilder();
            var t = line.Trim();
            for (var i = t.StartsWith("|") ? 1 : 0; i < t.Length; i++)
            {
                if (t[i] == '\\' && i + 1 < t.Length && t[i + 1] == '|') { sb.Append('|'); i++; }
                else if (t[i] == '|') { cells.Add(Cut(sb.ToString().Trim())); sb.Length = 0; if (cells.Count >= MaxColumns) return cells; }
                else if (sb.Length <= MaxTextChars * 2) sb.Append(t[i]);
            }
            if (sb.ToString().Trim().Length > 0) cells.Add(Cut(sb.ToString().Trim()));
            return cells;
        }

        // ---- CSV --------------------------------------------------------------------------------------------

        private static RulesFileResult FromCsv(string text)
        {
            var fence = Regex.Match(text, @"^[ \t]*```[a-zA-Z]*[ \t]*\r?\n(.*?)(^[ \t]*```|\z)", RegexOptions.Singleline | RegexOptions.Multiline);
            if (fence.Success) text = fence.Groups[1].Value;
            var unclosed = fence.Success && fence.Groups[2].Length == 0;
            text = text.TrimStart('﻿', '\r', '\n', ' ', '\t');
            var end = text.IndexOf('\n');
            var first = end < 0 ? text : text.Substring(0, end);
            if (first.Length > 4000) return null;
            foreach (var delimiter in new[] { ',', ';', '\t' })
            {
                if (first.IndexOf(delimiter) < 0) continue;
                var records = Records(text, delimiter).GetEnumerator();
                if (!records.MoveNext()) return null;
                var header = ReadHeader(records.Current.Cells, 1);
                if (header == null) continue;
                header.Delimiter = delimiter.ToString();
                var table = new Table();
                var result = new RulesFileResult();
                var width = records.Current.Cells.Count;
                while (records.MoveNext())
                {
                    if (records.Current.Cells.All(c => c.Trim().Length == 0)) continue;
                    if (records.Current.Open || unclosed && !text.EndsWith("\n") && records.Current.Cells.Count < width)
                    {
                        result.Notes.Add(PartWay(records.Current.Where));
                        continue;
                    }
                    if (table.Rows.Count >= MaxRules) { table.Capped = true; break; }
                    table.Rows.Add(records.Current);
                }
                Read(table, header, result);
                return result;
            }
            return null;
        }

        /// <summary>CSV records (quotes may hold the delimiter, line breaks and doubled quotes), numbered as a spreadsheet numbers them.</summary>
        private static IEnumerable<Row> Records(string text, char delimiter)
        {
            var row = new Row { Where = "Row 1" };
            var cell = new StringBuilder();
            var quoted = false;
            var n = 1;
            Action end = () => { if (row.Cells.Count < MaxColumns) row.Cells.Add(Cut(cell.ToString())); cell.Length = 0; };
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { if (cell.Length <= MaxTextChars * 2) cell.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else if (cell.Length <= MaxTextChars * 2) cell.Append(c);
                }
                else if (c == '"' && cell.Length == 0) quoted = true;
                else if (c == delimiter) end();
                else if (c == '\n' || c == '\r')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    end();
                    yield return row;
                    row = new Row { Where = "Row " + (++n) };
                }
                else if (cell.Length <= MaxTextChars * 2) cell.Append(c);
            }
            if (cell.Length > 0 || row.Cells.Count > 0) { row.Open = quoted; end(); yield return row; }
        }

        /// <summary>A cell kept only as long as it takes to see that it is too long.</summary>
        private static string Cut(string s) { return s.Length > MaxTextChars * 2 ? s.Substring(0, MaxTextChars * 2) : s; }

        // ---- rows -------------------------------------------------------------------------------------------

        private static void Read(Table table, Header header, RulesFileResult result)
        {
            foreach (var u in header.Unknown) result.Notes.Add("The column \"" + u + "\" isn't one House Style knows, so it wasn't read.");
            foreach (var u in header.Repeated) result.Notes.Add("The column \"" + u + "\" repeats an earlier column, so it wasn't read.");
            var skipped = 0;
            var examples = 0;
            foreach (var row in table.Rows.Take(MaxRules))
            {
                if (result.Rules.Count >= MaxRules) { table.Capped = true; break; }
                Func<Field, string> cell = f => { int i; return header.Columns.TryGetValue(f, out i) && i < row.Cells.Count ? row.Cells[i] : ""; };
                if (string.Equals(Plain(cell(Field.Quote)).Trim(), ExampleMarker, StringComparison.OrdinalIgnoreCase)) { examples++; continue; }
                string problem = null;
                var notes = new List<string>();
                // Only a spreadsheet may hold more cells than its header. In text, a delimiter split one of them.
                var fits = header.Delimiter == null || row.Cells.Skip(header.Width).All(x => x.Trim().Length == 0) || Rejoin(header, row, notes);
                if (!fits) problem = "It has more cells than the header. Write a | inside a cell as \\|.";
                var c = fits ? Candidate(header, row, cell, notes, out problem) : null;
                if (c == null)
                {
                    if (problem != null) { skipped++; if (result.Notes.Count < MaxNotes) result.Notes.Add(row.Where + " was skipped. " + problem); }
                    continue;
                }
                var same = result.Rules.FirstOrDefault(r => RuleCandidate.SameRule(r, c));
                if (same != null) { if (result.Notes.Count < MaxNotes) result.Notes.Add(row.Where + " was skipped. It repeats " + Lower(result.Where(same)) + "."); skipped++; continue; }
                c.Id = "file:" + (result.Rules.Count + 1);
                foreach (var other in result.Rules.Where(r => RuleCandidate.Contradicts(r, c)).ToList())
                {
                    Doubts(other, row.Where + " disagrees with this rule. Select only one.");
                    Doubts(c, result.Where(other) + " disagrees with this rule. Select only one.");
                    if (result.Notes.Count < MaxNotes) result.Notes.Add(result.Where(other) + " and " + Lower(row.Where) + " disagree. Both are in the list, so select the one you want.");
                }
                result.Add(c, row.Where);
                foreach (var note in notes) if (result.Notes.Count < MaxNotes) result.Notes.Add(row.Where + ". " + note);
            }
            // What Import Rules' writer doesn't keep yet, so nothing is dropped without a word.
            if (result.Rules.Any(c => c.Form == "guideline" && (c.Why.Length > 0 || c.Severity != Severity.Warning)))
                result.Notes.Add("A guideline's level and reason aren't saved yet.");
            if (result.Rules.Any(c => c.Form != "guideline" && c.Good != null))
                result.Notes.Add("A good example on a Word, Term or Pattern row isn't saved yet.");
            if (examples > 0) result.Notes.Add(Plural.Of(examples, "template example row") + (examples == 1 ? " was" : " were") + " skipped.");
            if (result.Notes.Count >= MaxNotes && skipped > MaxNotes) result.Notes.Add("Only the first " + MaxNotes + " problems are listed. " + skipped + " rows were skipped in all.");
            if (table.Capped) result.Notes.Add("Only the first " + MaxRules + " rules were read. Split the file to add the rest.");
        }

        /// <summary>
        /// A regular expression often holds the delimiter ("a|b" in a Markdown table, "{2,}" in CSV). Joins the extra cells
        /// back into a Pattern row's Don't write, when the level then lands in its own column.
        /// </summary>
        private static bool Rejoin(Header header, Row row, List<string> notes)
        {
            int type, at, level;
            if (!header.Columns.TryGetValue(Field.Type, out type) || !header.Columns.TryGetValue(Field.Avoid, out at) || type >= at || at >= row.Cells.Count) return false;
            string form;
            if (!Types.TryGetValue(Key(Plain(row.Cells[type])), out form) || form != "pattern") return false;
            var extra = row.Cells.Count - header.Width;
            var cells = row.Cells.Take(at).ToList();
            cells.Add(string.Join(header.Delimiter, row.Cells.Skip(at).Take(extra + 1).ToArray()));
            cells.AddRange(row.Cells.Skip(at + extra + 1));
            if (header.Columns.TryGetValue(Field.Level, out level) && level > at)
            {
                var severity = level < cells.Count ? Severity.Normalize(Plain(cells[level])) : "";
                if (severity != Severity.Error && severity != Severity.Warning && severity != Severity.Tip) return false;
            }
            row.Cells = cells;
            notes.Add("The pattern had an unescaped " + header.Delimiter + ", so it was joined back together.");
            return true;
        }

        /// <summary>Adds a reason to look at a rule before picking it.</summary>
        public static void Doubts(RuleCandidate c, string why)
        {
            c.Doubt = c.Doubt == null ? why : c.Doubt + " " + why;
        }

        private static string Lower(string where) { return where.Length == 0 ? "an earlier row" : char.ToLowerInvariant(where[0]) + where.Substring(1); }

        private static string Short(string s) { s = Regex.Replace(s ?? "", @"[\x00-\x1f]+", " "); return s.Length > 40 ? s.Substring(0, 40) + "…" : s; }

        private static readonly Regex Tags = new Regex(@"<\s*/?\s*[A-Za-z!?][^<>]*>", RegexOptions.Compiled);
        private static readonly Regex Breaks = new Regex(@"<\s*br\s*/?\s*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Link = new Regex(@"\[([^\[\]]*)\]\([^()\s]*\)", RegexOptions.Compiled);
        private static readonly Regex Wrapped = new Regex(@"^(\*\*|__|`|\*)(.+)\1$", RegexOptions.Compiled);
        private static readonly Regex Formula = new Regex(@"^(=|[+\-@]\s*[A-Za-z_.]+\s*\(|[+\-@].*\|.*!)", RegexOptions.Compiled);

        /// <summary>A cell as plain text: Markdown emphasis and links become their words, line breaks and runs of spaces one space.</summary>
        private static string Plain(string s, bool keepSpaces = false)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Breaks.Replace(s, " ");
            var b = new StringBuilder(s.Length);
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { b.Append(c).Append(s[++i]); continue; }
                if (char.IsSurrogate(c) || c == '￾' || c == '￿') continue;
                b.Append(c < ' ' ? ' ' : c);
            }
            s = (keepSpaces ? b.ToString() : Regex.Replace(b.ToString(), @" {2,}", " ")).Trim();
            s = Link.Replace(s, "$1");
            var m = Wrapped.Match(s);
            return m.Success ? m.Groups[2].Value.Trim() : s;
        }

        private static readonly Dictionary<string, string> Types = BuildTypes();

        private static Dictionary<string, string> BuildTypes()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            Action<string, string> add = (form, names) => { foreach (var n in names.Split('|')) map[n] = form; };
            add("word", "word|words|replace|replacement|phrase|wordorphrase|useadifferentwordorphrase|avoid|wordswap");
            add("term", "term|terms|spelling|spell|capitalization|writeatermoneway");
            add("guideline", "guideline|guidelines|guidance|judgment|followaguideline");
            add("pattern", "pattern|regex|regularexpression|matchapattern|matchapatternadvanced");
            return map;
        }

        /// <summary>The rule of one row, or null with the reason (null reason: an empty row).</summary>
        private static RuleCandidate Candidate(Header header, Row row, Func<Field, string> cell, List<string> notes, out string problem)
        {
            problem = null;
            foreach (var kv in header.Columns)
            {
                if (kv.Value >= row.Cells.Count) continue;
                var raw = row.Cells[kv.Value].Trim();
                if (row.Formulas.Contains(kv.Value) || Formula.IsMatch(raw))
                {
                    problem = "A cell looks like a spreadsheet formula. Type plain text in its place.";
                    return null;
                }
            }

            var typeText = Plain(cell(Field.Type));
            var guideline = Plain(cell(Field.Guideline));
            var write = Plain(cell(Field.Write));
            // A pattern is a regular expression, so Markdown emphasis in it is part of the pattern.
            var rawAvoid = cell(Field.Avoid).Trim();
            if (rawAvoid.Length > 2 && rawAvoid[0] == '`' && rawAvoid[rawAvoid.Length - 1] == '`') rawAvoid = rawAvoid.Substring(1, rawAvoid.Length - 2);

            string form;
            if (typeText.Length == 0)
            {
                if (guideline.Length > 0 && rawAvoid.Length == 0) form = "guideline";
                else if (rawAvoid.Length == 0 && write.Length == 0) return null;
                else form = "word";
            }
            else if (!Types.TryGetValue(Key(typeText), out form))
            {
                problem = "\"" + Short(typeText) + "\" isn't a rule type. Use Word, Term, Guideline or Pattern.";
                return null;
            }
            // A space at the start or end of a CSV or Excel pattern is part of it.
            var typed = cell(Field.Avoid);
            var avoid = form != "pattern" ? Plain(typed) : rawAvoid.Length == 0 || rawAvoid != typed.Trim() ? rawAvoid : typed;

            var reason = Shorten(Plain(cell(Field.Reason)), "reason", notes);
            var quote = Shorten(Plain(cell(Field.Quote)), "source sentence", notes);
            var bad = Plain(cell(Field.Bad), true);
            var good = Plain(cell(Field.Good), true);
            foreach (var s in new[] { guideline, write, reason, bad, good, form == "pattern" ? "" : avoid })
                if (Tags.IsMatch(s)) { problem = "A cell holds HTML or XML tags. Remove the tags."; return null; }
            if (bad.Length > MaxTextChars || good.Length > MaxTextChars) { problem = "An example is longer than " + MaxTextChars + " characters."; return null; }

            var level = Severity.Normalize(Plain(cell(Field.Level)));
            if (level.Length == 0) level = Severity.Warning;
            else if (level != Severity.Error && level != Severity.Warning && level != Severity.Tip)
            {
                notes.Add("\"" + Short(level) + "\" isn't a level, so the rule is a Warning.");
                level = Severity.Warning;
            }

            var c = new RuleCandidate { Kind = "file", Form = form, Severity = level, Why = reason, Quote = quote.Length > 0 ? quote : null };

            if (form == "guideline")
            {
                if (guideline.Length == 0) { problem = "A guideline needs its words in the Guideline column."; return null; }
                if (guideline.Length > MaxTextChars) { problem = "The guideline is longer than " + MaxTextChars + " characters."; return null; }
                if (Regex.IsMatch(guideline, @"^(Bad|Good|Why):", RegexOptions.IgnoreCase)) { problem = "Start the guideline with your own words."; return null; }
                if (avoid.Length > 0 || write.Length > 0) notes.Add("A guideline doesn't use Don't write or Write instead, so they were left out.");
                c.Title = guideline; c.Text = guideline;
                c.Bad = bad.Length > 0 ? bad : null;
                c.Good = good.Length > 0 ? good : null;
                return c;
            }

            if (guideline.Length > 0) notes.Add("Only a guideline uses the Guideline column, so it was left out.");
            if (write.Length > MaxWordsChars) { problem = "Write instead is longer than " + MaxWordsChars + " characters."; return null; }
            c.Use = write;
            c.Example = bad;
            c.Good = good.Length > 0 ? good : null;

            if (form == "pattern")
            {
                // Some models write every backslash twice, and then the pattern looks for backslashes.
                if (bad.Length > 0 && avoid.Contains(@"\\") && (PatternProblem(avoid) != null || !Matches(avoid, bad)))
                {
                    var halved = avoid.Replace(@"\\", @"\");
                    if (PatternProblem(halved) == null && Matches(halved, bad))
                    {
                        avoid = halved;
                        notes.Add("The pattern had doubled backslashes, so each pair was read as one.");
                    }
                }
                problem = PatternProblem(avoid);
                if (problem != null) return null;
                if (avoid != avoid.Trim()) notes.Add("The pattern starts or ends with a space, so it matches only where that space is.");
                c.Avoid = KeepSpaces(avoid);
                c.Title = "Match the pattern " + c.Avoid;
                if (bad.Length > 0 && !Matches(c.Avoid, bad))
                {
                    Doubts(c, "The pattern doesn't match the bad example.");
                    notes.Add("The pattern doesn't match the bad example, so check the pattern.");
                }
                if (good.Length > 0 && Matches(c.Avoid, good))
                {
                    Doubts(c, "The pattern matches the good example.");
                    notes.Add("The pattern matches the good example, so it would flag correct text.");
                }
                return c;
            }

            if (avoid.Length > MaxWordsChars) { problem = "Don't write is longer than " + MaxWordsChars + " characters."; return null; }
            // Quotation marks around the words would have to be in the topic too, so one pair comes off.
            var bare = Unquote(avoid);
            var words = SplitWords(bare);
            var unquoted = words.Select(Unquote).ToList();
            if (bare != avoid || !unquoted.SequenceEqual(words)) notes.Add("The quotation marks around the words were left out.");
            words = unquoted.Distinct(StringComparer.Ordinal).ToList();
            if (words.Count > MaxWords || words.Any(w => w.Length > MaxWordChars))
            {
                problem = "Don't write takes at most " + MaxWords + " words of up to " + MaxWordChars + " characters each.";
                return null;
            }
            // The whole cell, before the split at semicolons takes the end off an entity.
            if (LintPatterns.MatchesMarkup(avoid)) { problem = "House Style checks the text of a topic, so the words can't hold markup."; return null; }

            if (form == "term")
            {
                if (write.Length == 0) { problem = "A term needs the way to write it in Write instead."; return null; }
                if (write.IndexOfAny(new[] { ',', ';' }) >= 0 || write.Length > MaxWordChars) { problem = "Type one term in Write instead, without commas or semicolons."; return null; }
                // A lowercase term with a capital first letter is how it starts a sentence, so that spelling isn't wrong.
                if (words.RemoveAll(w => SentenceStartOf(w, write)) > 0)
                    notes.Add("\"" + UpperFirst(write) + "\" was left out, because sentences start with a capital.");
                words.RemoveAll(w => w == write);
                // A name's other capitals and spacings are wrong too, listed or not. For an ordinary word, the spellings
                // given are the rule, and with none it's the word in other capitals.
                var usual = NameVariants(write);
                if (usual.Count > 0) words = words.Union(usual, StringComparer.Ordinal).Take(MaxWords).ToList();
                else if (words.Count == 0) words = CapitalVariants(write);
                if (words.Count == 0) { problem = "Add the other ways people write the term to Don't write."; return null; }
                c.Title = "Write \"" + write + "\" one way";
            }
            else
            {
                // A capital that only starts the cell would make the row match in that exact case, so a word in the
                // middle of a sentence would be missed.
                if (words.Any(StartsAsASentence))
                {
                    words = words.Select(w => StartsAsASentence(w) ? LowerFirst(w) : w).Distinct(StringComparer.Ordinal).ToList();
                    // The replacement starts the same way, unless the row shows it's a name by its capital mid-sentence.
                    if (StartsAsASentence(write) && !CapitalMidSentence(write, good, quote)) write = c.Use = LowerFirst(write);
                }
                if (words.Count == 0) { problem = "It has no word in Don't write. For symbols or spacing, use a Pattern row."; return null; }
                if (!GuideLayer.IsDelete(write) && !GuideLayer.IsFlagOnly(write) && words.Any(w => string.Equals(w, write, StringComparison.OrdinalIgnoreCase)))
                {
                    problem = "Write instead is the same as Don't write. To fix capitals, set the type to Term.";
                    return null;
                }
                foreach (var w in words.Where(GuideBuilder.ContextDependent.Contains))
                    notes.Add("\"" + w + "\" is right in some sentences, so this rule may flag correct text.");
                c.Title = GuideLayer.IsDelete(write) ? "Delete \"" + string.Join(", ", words.ToArray()) + "\""
                        : GuideLayer.IsFlagOnly(write) ? "Avoid \"" + string.Join(", ", words.ToArray()) + "\""
                        : "Use \"" + write + "\" instead of \"" + string.Join(", ", words.ToArray()) + "\"";
            }
            c.Avoid = string.Join(", ", words.ToArray());
            var symbols = words.FirstOrDefault(w => !w.Any(char.IsLetterOrDigit));
            if (symbols != null)
            {
                Doubts(c, "\"" + symbols + "\" is flagged everywhere, even inside other text. A Pattern row can say exactly where.");
                notes.Add("\"" + symbols + "\" is only symbols, so it's flagged everywhere, even inside other text. Use a Pattern row, or select the rule to keep it as it is.");
            }
            if (bad.Length > 0 && !words.Any(w => bad.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                notes.Add("The bad example doesn't use a word from Don't write, so Test Rules will report it.");
            return c;
        }

        private static string Shorten(string s, string name, List<string> notes)
        {
            if (s.Length <= MaxTextChars) return s;
            notes.Add("The " + name + " was cut to " + MaxTextChars + " characters.");
            return s.Substring(0, MaxTextChars);
        }

        private static string Unquote(string s)
        {
            foreach (var pair in new[] { "\"\"", "''", "\u201c\u201d", "\u2018\u2019" })
                if (s.Length > 2 && s[0] == pair[0] && s[s.Length - 1] == pair[1] && s.Substring(1, s.Length - 2).IndexOfAny(pair.ToCharArray()) < 0)
                    return s.Substring(1, s.Length - 2).Trim();
            return s;
        }

        private static bool SentenceStartOf(string variant, string term)
        {
            return term == term.ToLowerInvariant() && variant != term && variant == UpperFirst(term);
        }

        /// <summary>
        /// A pattern as the guide can hold it. Reading a topic collapses runs of spaces and trims its cells, so a space
        /// that would be lost is written as \x20, which means the same to the pattern.
        /// </summary>
        public static string KeepSpaces(string pattern)
        {
            var b = new StringBuilder();
            for (var i = 0; i < pattern.Length; i++)
            {
                if (pattern[i] != ' ' || i > 0 && i < pattern.Length - 1 && pattern[i - 1] != ' ') { b.Append(pattern[i]); continue; }
                var slashes = 0;
                while (slashes < b.Length && b[b.Length - 1 - slashes] == '\\') slashes++;
                if (slashes % 2 == 1) b.Length--;   // "\ " is a space too
                b.Append(@"\x20");
            }
            return b.ToString();
        }

        private static List<string> SplitWords(string words)
        {
            return Regex.Split(words ?? "", @"[,;]").Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>"Navigate to": a capital first letter and no other.</summary>
        private static bool StartsAsASentence(string s)
        {
            return s.Length > 1 && char.IsUpper(s[0]) && char.IsLower(s[1]) && !s.Skip(1).Any(char.IsUpper);
        }

        private static string LowerFirst(string s) { return char.ToLowerInvariant(s[0]) + s.Substring(1); }

        private static bool CapitalMidSentence(string word, params string[] texts)
        {
            return texts.Any(t => t != null && Regex.IsMatch(t, @"[\p{Ll},] " + Regex.Escape(word) + @"(?!\w)"));
        }

        private static string UpperFirst(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        /// <summary>
        /// The term in other capitals that lint flags with it (as the glossary does): title case, all capitals and all
        /// lower case, for a term with lower-case letters, leaving out a lowercase term as it starts a sentence.
        /// </summary>
        public static List<string> CapitalVariants(string term)
        {
            term = (term ?? "").Trim();
            if (!term.Any(char.IsLower)) return new List<string>();
            var title = Regex.Replace(term.ToLowerInvariant(), @"\b[a-z]", m => m.Value.ToUpperInvariant());
            return new[] { title, term.ToUpperInvariant(), term.ToLowerInvariant() }.Distinct(StringComparer.Ordinal)
                .Where(v => v != term && v.Length > 3 && !SentenceStartOf(v, term)).ToList();
        }

        /// <summary>
        /// The ways a name is usually misspelled: other capitals, and its parts run together, spaced or hyphenated
        /// ("Git Hub" for "GitHub", "TidewellPay" for "Tidewell Pay"). A name has a capital after its first letter, so
        /// "Ethernet" or "sign-in" has none: their other forms can be ordinary words.
        /// </summary>
        public static List<string> NameVariants(string term)
        {
            term = (term ?? "").Trim();
            if (!term.Skip(1).Any(char.IsUpper)) return new List<string>();
            var spacings = new List<string>();
            var parts = term.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1)
            {
                spacings.Add(string.Join("", parts));
                if (term.IndexOf('-') >= 0) spacings.Add(string.Join(" ", parts));
            }
            else
            {
                // Split where a capital follows a small letter, when both sides are words ("Mac OS", not "i OS").
                var split = Regex.Split(term, @"(?<=\p{Ll})(?=\p{Lu})");
                if (split.Length > 1 && split.All(p => p.Length > 1)) spacings.Add(string.Join(" ", split));
            }
            var forms = CapitalVariants(term);
            foreach (var s in spacings)
            {
                forms.Add(s);
                forms.Add(s.ToLowerInvariant());
                forms.Add(Regex.Replace(s, @"\b\p{Ll}", m => m.Value.ToUpperInvariant()));
            }
            return forms.Distinct(StringComparer.Ordinal).Where(f => f != term && !SentenceStartOf(f, term)).ToList();
        }

        /// <summary>
        /// Why a pattern is refused, or null: it doesn't compile, looks for markup, matches empty text or runs too long
        /// (the limit <see cref="RegexLimit.Apply"/> sets).
        /// </summary>
        public static string PatternProblem(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return "A pattern needs the regular expression in Don't write.";
            if (pattern.Length > MaxPatternChars) return "The pattern is longer than " + MaxPatternChars + " characters.";
            if (pattern.Any(c => c < ' ')) return "The pattern can't hold line breaks or tabs.";
            Regex rx;
            try { rx = new Regex(pattern, RegexOptions.CultureInvariant); }
            catch (ArgumentException) { return "The pattern isn't a valid regular expression."; }
            if (LintPatterns.MatchesMarkup(pattern)) return "House Style checks the text of a topic, so the pattern can't look for markup.";
            try
            {
                if (rx.IsMatch("")) return "The pattern matches empty text, so it would match everywhere.";
                // Long runs of one kind of character are where a pattern that backtracks badly shows itself.
                foreach (var probe in new[] { new string('a', 40) + "!", new string(' ', 40) + "!", new string('1', 40) + "!", string.Join(" ", Enumerable.Repeat("word", 30).ToArray()) + "!" })
                    rx.IsMatch(probe);
            }
            catch (TimeoutException) { return "The pattern takes too long to run. Use a simpler pattern."; }
            return null;
        }

        private static bool Matches(string pattern, string text)
        {
            try { return Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant); }
            catch (TimeoutException) { return true; }
        }

        // ---- against the guide ------------------------------------------------------------------------------

        /// <summary>
        /// Takes out the rules the guide already has and says in <see cref="RulesFileResult.Notes"/> which rows were left
        /// out and why. Words are compared as <see cref="CoveredRows"/> does.
        /// </summary>
        public static void LeaveOutKnown(RulesFileResult result, StyleEngine style, string project)
        {
            if (style == null || result.Rules.Count == 0) return;
            var covered = CoveredRows(result.Rules, style, project);
            var patterns = new HashSet<string>(style.Compose(project).Layers.SelectMany(l => l.Rules).Where(r => r.IsPattern).SelectMany(r => r.Avoid), StringComparer.Ordinal);
            var guidelines = new HashSet<string>(style.Rules(project).Where(r => !r.IsLint).Select(r => RuleCandidate.Exact(r.Text)), StringComparer.Ordinal);

            foreach (var c in result.Rules.ToList())
            {
                string why = null;
                if (!c.IsRow) { if (guidelines.Contains(RuleCandidate.Exact(c.Text))) why = "The guide already has this guideline."; }
                else if (c.Form == "pattern") { if (patterns.Contains(c.Avoid)) why = "The guide already has this pattern."; }
                else covered.TryGetValue(c, out why);
                if (why == null) continue;
                result.Rules.Remove(c);
                result.Notes.Add(result.Where(c) + " was skipped. " + why);
            }
        }

        /// <summary>
        /// The word rows the guide already covers, each with why. The team's guide comes first: words the team's own rules
        /// flag are a repeat, but words only Google flags are a repeat just when the row gives the same replacement or
        /// none. A row that gives another one isn't covered, and gets Google's suggestion in
        /// <see cref="RuleCandidate.GuideNote"/>.
        /// </summary>
        public static Dictionary<RuleCandidate, string> CoveredRows(IEnumerable<RuleCandidate> rules, StyleEngine style, string project)
        {
            var covered = new Dictionary<RuleCandidate, string>();
            var rows = rules.Where(c => c.IsRow && c.Form != "pattern").ToList();
            var words = rows.SelectMany(c => SplitWords(c.Avoid)).Distinct().ToList();
            if (words.Count == 0) return covered;

            // Each word follows a comma, so no replacement is capitalized as the start of a sentence.
            const string Lead = ", ";
            var flagged = new Dictionary<string, LintHit>(StringComparer.Ordinal);
            foreach (var h in style.Lint(words.Select(w => Lead + w).ToList(), new List<int>(), project))
                if (h.Start == Lead.Length && h.Length >= words[h.Index].Length && !flagged.ContainsKey(words[h.Index])) flagged[words[h.Index]] = h;

            // Google's rules and the unchanged starter rules give way to the team's. The team's own don't.
            var composition = style.Compose(project);
            Func<LintHit, bool> given = h => IsGoogle(h) || composition.IsStarter(h.RuleId);
            foreach (var c in rows)
            {
                var avoid = SplitWords(c.Avoid);
                // Several words may each have their own replacement, in the same order.
                var each = Regex.Split(c.Use ?? "", @"[,;]");
                Func<int, string> use = i => (each.Length == avoid.Count ? each[i] : c.Use ?? "").Trim();
                // The words Google or the starter rules flag with another suggestion than the row's.
                var differs = Enumerable.Range(0, avoid.Count)
                    .Where(i => flagged.ContainsKey(avoid[i]) && given(flagged[avoid[i]]) &&!GuideLayer.IsFlagOnly(use(i)) && !SameSuggestion(use(i), flagged[avoid[i]].Replacement)).ToList();
                if (differs.Count == 0 && avoid.Count > 0 && avoid.All(flagged.ContainsKey))
                {
                    var word = avoid.FirstOrDefault(w => !given(flagged[w])) ?? avoid[0];
                    var hit = flagged[word];
                    var plural = given(hit);
                    var who = IsGoogle(hit) ? "Google's rules already flag \"" : plural ? "The starter rules already flag \"" : "Your guide already flags \"";
                    covered[c] = who + word + "\"" +
                                 (string.IsNullOrEmpty(hit.Replacement) ? "." : (plural ? " and suggest \"" : " and suggests \"") + hit.Replacement + "\".");
                }
                else if (differs.Count > 0)
                    c.GuideNote = string.Join(" ", differs.Select(i => OtherSays(flagged[avoid[i]], avoid.Count > 1 ? avoid[i] : null)).ToArray()) + " Your rule will be used instead.";
            }
            return covered;
        }

        private static string OtherSays(LintHit hit, string word)
        {
            var google = IsGoogle(hit);
            var who = google ? "Google" : "The starter rules";
            if (hit.Replacement == null) return who + (google ? " flags \"" : " flag \"") + (word ?? hit.Match) + "\".";
            var suggests = who + (google ? " suggests " : " suggest ");
            var says = hit.Replacement.Length == 0 ? suggests + "removing " + (word == null ? "it" : "\"" + word + "\"")
                : suggests + "\"" + hit.Replacement + "\"" + (word == null ? "" : " for \"" + word + "\"");
            return says + ".";
        }

        private static bool IsGoogle(LintHit hit) { return string.Equals(hit.Layer, "google", StringComparison.OrdinalIgnoreCase); }

        /// <summary>True when what a row says to write is what the rule already there puts in its place.</summary>
        private static bool SameSuggestion(string use, string replacement)
        {
            if (GuideLayer.IsDelete(use)) return replacement != null && replacement.Trim().Length == 0;
            return replacement != null && string.Equals(use, replacement.Trim(), StringComparison.Ordinal);
        }
    }
}

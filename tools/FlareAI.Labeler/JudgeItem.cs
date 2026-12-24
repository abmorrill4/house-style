using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Style;
using FlareAI.Scoring;

namespace FlareAI.Labeler
{
    /// <summary>One positioned finding of a Bench run (<c>scored-findings.jsonl</c>).</summary>
    public sealed class JudgeFinding
    {
        public string Project, File, Block, Rule, Origin, Excerpt, Replacement;
        public int Start, End;
        /// <summary>The scorer's outcome and deciding label. Used to choose findings; never shown to a judge.</summary>
        public string Outcome, Label;
    }

    /// <summary>What a judge is shown about one finding: the question's text, and the hash its answer is stored under.</summary>
    public sealed class JudgeItem
    {
        public JudgeFinding Finding;
        public string Body;
        public string Hash;
        /// <summary>The block's plain text with variables expanded (what the finding's offsets refer to); empty for an element with no text.</summary>
        public string Text;
        public bool WholeElement;
        public List<string> Line, Span;
    }

    /// <summary>A corpus project as the judge reads it: topics with variables expanded, and the rules of its own guide stack.</summary>
    public sealed class JudgeProject
    {
        public CorpusProject Corpus { get; private set; }
        public Composition Composition { get; private set; }
        private RuleCatalog _catalog;
        private Dictionary<string, string> _variables;

        public string Name { get { return Path.GetFileName(Corpus.Root.TrimEnd('\\', '/')); } }

        public static JudgeProject Open(string root, StyleEngine style)
        {
            var p = new JudgeProject { Corpus = CorpusProject.Open(root), _variables = FlareVariables.Load(root) };
            var files = p.Corpus.ContentFiles();
            if (files.Count == 0) throw new InvalidDataException("No topics under " + root);
            // the guide stack is found from a path inside the project, as Bench does
            p.Composition = style.Compose(Path.GetFullPath(Path.Combine(root, files[0])));
            p._catalog = RuleCatalog.Build(p.Composition);
            return p;
        }

        public string Variable(string name) { string v; return _variables.TryGetValue(name ?? "", out v) ? v : null; }

        /// <summary>The rule with a finding's id (<c>google:word-list/244</c>, <c>structure:AltText</c>, <c>project:glossaryterms</c>), or null.</summary>
        public CatalogRule Rule(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id.StartsWith("structure:", StringComparison.Ordinal)) return _catalog.Find(StructureCheck.IdOf("Structure." + id.Substring("structure:".Length)));
            var found = _catalog.Find(id);
            // generated rules (project variables, glossary terms) have no id, only a name
            return found ?? _catalog.Rules.FirstOrDefault(r => string.Equals(r.Name, id.Replace(':', '.'), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The table rows behind a rule id (empty for a prose rule or a structure check).</summary>
        public List<LintRule> LintRules(string id)
        {
            var rule = Rule(id);
            if (rule == null || !rule.IsTable) return new List<LintRule>();
            return Composition.Rules.Where(l => rule.Id != null ? string.Equals(l.Id, rule.Id, StringComparison.OrdinalIgnoreCase) : l.Name == rule.Name).ToList();
        }

        public XmlElement Element(string file, string xpath)
        {
            var doc = Corpus.Doc(file);
            return doc == null ? null : Xhtml.Resolve(doc, xpath);
        }

        public BlockText Extract(XmlElement el) { return Xhtml.Extract(el, Variable); }
    }

    public static class JudgeItems
    {
        public const string Open = "\u27E6", Close = "\u27E7";
        private const int BlockChars = 1200, NeighbourChars = 500, MarkupChars = 1500;

        public static List<JudgeFinding> ReadFindings(string path)
        {
            return File.ReadAllLines(path, Encoding.UTF8).Where(l => l.Trim().Length > 0)
                .Select(Newtonsoft.Json.JsonConvert.DeserializeObject<JudgeFinding>).ToList();
        }

        /// <summary>
        /// The item for a finding. Fails on anything that would leave the judge guessing: a rule the guide stack does not have,
        /// or a position that does not resolve to the flagged text (a findings file older than the corpus).
        /// </summary>
        public static JudgeItem Build(JudgeProject project, JudgeFinding f, string systemPrompt)
        {
            string where = project.Name + "/" + f.File + " " + f.Block + " (" + f.Rule + ")";
            var rule = project.Rule(f.Rule);
            if (rule == null) throw new InvalidDataException("No rule " + f.Rule + " in the guide of " + project.Name);
            var element = project.Element(f.File, f.Block);
            if (element == null) throw new InvalidDataException("No element for the finding at " + where + ": rerun Bench");
            var block = project.Extract(element);
            if (f.Start < 0 || f.End < f.Start || f.End > block.Text.Length) throw new InvalidDataException("Offsets outside the block at " + where + ": rerun Bench");
            string marked = block.Text.Substring(f.Start, f.End - f.Start);
            if (f.Origin == "lint" && !Squash(marked).Contains(Squash(f.Excerpt)) && !Squash(f.Excerpt).StartsWith(Squash(marked), StringComparison.Ordinal))
                throw new InvalidDataException("The text at " + where + " is not what the finding flagged: rerun Bench");

            var item = new JudgeItem
            {
                Finding = f,
                Text = block.Text,
                WholeElement = f.End == f.Start || f.Origin == "structure" && f.Start == 0 && f.End == block.Text.Length,
                Line = Xhtml.LineContext(element),
                Span = Xhtml.SpanContext(block, f.Start, f.End, f.File, false)
            };

            var sb = new StringBuilder();
            sb.Append("Rule, from the guide page \"").Append(rule.Page).Append('"');
            if (!string.IsNullOrEmpty(rule.Section)) sb.Append(", under \"").Append(rule.Section).Append('"');
            sb.Append(": ").Append(One(rule.Text)).Append('\n');
            if (!string.IsNullOrEmpty(rule.Example)) sb.Append("The rule's example: ").Append(One(rule.Example)).Append('\n');
            if (!string.IsNullOrEmpty(rule.Bad)) sb.Append("The rule's \"Bad\" example: ").Append(One(rule.Bad)).Append('\n');
            if (!string.IsNullOrEmpty(rule.Good)) sb.Append("The rule's \"Good\" example: ").Append(One(rule.Good)).Append('\n');
            sb.Append("Suggested replacement: ").Append(Replacement(project, f, marked)).Append('\n');
            sb.Append("Topic title: ").Append(Title(project, f.File)).Append('\n');
            sb.Append("Where the marked text is: ").Append(Describe(element, item.Line, item.Span)).Append('\n');
            if (f.Origin == "structure") sb.Append("Headings of the topic, in order: ").Append(Outline(project, f.File)).Append('\n');

            XmlElement before, after;
            Neighbours(project, f.File, element, out before, out after);
            Neighbour(sb, "Block before", project, before);
            if (item.WholeElement)
                sb.Append("The flag is on this whole element (").Append(element.LocalName).Append("): ").Append(Open)
                  .Append(Markup(element)).Append(Close).Append('\n');
            else
                sb.Append("Block with the flag: ").Append(Mark(block.Text, f.Start, f.End)).Append('\n');
            Neighbour(sb, "Block after", project, after);
            item.Body = sb.ToString();
            item.Hash = Hash(systemPrompt, item.Body);
            return item;
        }

        public static string Hash(string system, string body) { return LabelPlan.Sha(system + "\n\u0001\n" + body); }

        public static string Mark(string text, int start, int end)
        {
            // a long block is cut to a window around the flag
            int room = Math.Max(0, BlockChars - (end - start)) / 2;
            int from = Math.Max(0, start - room), to = Math.Min(text.Length, end + room);
            return (from > 0 ? "..." : "") + text.Substring(from, start - from) + Open + text.Substring(start, end - start) + Close
                + text.Substring(end, to - end) + (to < text.Length ? "..." : "");
        }

        private static string Replacement(JudgeProject project, JudgeFinding f, string marked)
        {
            if (f.Rule == "project:variables")
            {
                var name = project.LintRules(f.Rule).SelectMany(r => r.Swaps).Where(s => s.Key.IsMatch(marked)).Select(s => s.Value).FirstOrDefault()
                           ?? project.LintRules(f.Rule).SelectMany(r => r.Swaps).Where(s => s.Key.IsMatch(f.Excerpt ?? "")).Select(s => s.Value).FirstOrDefault();
                return name == null ? "none" : "insert the variable " + name + " instead of typing the text";
            }
            if (f.Replacement == null) return "none";
            return f.Replacement.Length == 0 ? "delete the marked text" : "\"" + f.Replacement + "\"";
        }

        private static string Title(JudgeProject project, string file)
        {
            var doc = project.Corpus.Doc(file);
            var head = Xhtml.Descendants(doc.DocumentElement).FirstOrDefault(e => e.Name == "h1")
                       ?? Xhtml.Descendants(doc.DocumentElement).FirstOrDefault(e => e.Name == "title");
            var text = head == null ? "" : project.Extract(head).Text;
            if (CorpusProject.IsSnippet(file)) return "(a reusable snippet, inserted into other topics)";
            return text.Length == 0 ? "(no title)" : text;
        }

        private static string Outline(JudgeProject project, string file)
        {
            var headings = Xhtml.Descendants(project.Corpus.Doc(file).DocumentElement)
                .Where(e => e.Name.Length == 2 && e.Name[0] == 'h' && char.IsDigit(e.Name[1]))
                .Select(e => e.Name + " \"" + Clip(project.Extract(e).Text, 80) + "\"").ToArray();
            return headings.Length == 0 ? "(none)" : string.Join(", ", headings);
        }

        private static readonly Dictionary<string, string> LineWords = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "step", "a step in a numbered procedure" }, { "list", "an item in a bulleted list" }, { "table-header", "a table header cell" },
            { "table-cell", "a table cell" }, { "note", "a note" }, { "warning", "a warning or caution" }, { "caption", "a caption" },
            { "quote", "a block quotation" }, { "code-block", "a code block" }, { "dropdown-head", "the head of a drop-down section" },
            { "toggler", "a toggler" }, { "glossary-def", "a definition" }, { "paragraph", "a paragraph" }
        };

        private static readonly Dictionary<string, string> SpanWords = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ui-label", "bold or UI-control formatting" }, { "link-text", "link text" }, { "xref", "cross-reference link text" },
            { "emphasis", "italics" }, { "inline-code", "inline code formatting" }, { "kbd", "keyboard-key formatting" },
            { "variable-adjacent", "next to an inserted variable" }, { "in-snippet-block", "in a reusable snippet" },
            { "conditional", "in conditionally published content" }
        };

        public static string Describe(XmlElement element, IList<string> line, IList<string> span)
        {
            var parts = new List<string>();
            foreach (var l in line)
            {
                string w;
                parts.Add(l.StartsWith("heading:h", StringComparison.Ordinal) ? "a level " + l.Substring(l.Length - 1) + " heading"
                    : LineWords.TryGetValue(l, out w) ? w : l);
            }
            // Scoring names the nearest container only (a step inside a block quotation is "step"): the judge needs the others too
            foreach (var outer in Containers(element)) if (!line.Contains(outer)) parts.Add("inside " + LineWords[outer]);
            foreach (var s in span) { string w; parts.Add(SpanWords.TryGetValue(s, out w) ? w : s); }
            return string.Join("; ", parts.ToArray());
        }

        /// <summary>The quotations, notes, warnings, code blocks and tables an element sits in, as context.line names.</summary>
        private static IEnumerable<string> Containers(XmlElement element)
        {
            var found = new List<string>();
            for (var p = element.ParentNode as XmlElement; p != null; p = p.ParentNode as XmlElement)
            {
                string cls = " " + p.GetAttribute("class").ToLowerInvariant() + " ";
                string name = p.Name == "blockquote" ? "quote" : p.Name == "pre" ? "code-block" : p.Name == "td" ? "table-cell" : p.Name == "th" ? "table-header"
                    : cls.Contains(" warning ") || cls.Contains(" caution ") || cls.Contains(" danger ") ? "warning" : cls.Contains(" note ") || cls.Contains(" tip ") ? "note" : null;
                if (name != null && !found.Contains(name)) found.Add(name);
            }
            return found;
        }

        private static void Neighbours(JudgeProject project, string file, XmlElement element, out XmlElement before, out XmlElement after)
        {
            before = null; after = null;
            bool passed = false;
            foreach (var e in Xhtml.Descendants(project.Corpus.Doc(file).DocumentElement))
            {
                if (e == element) { passed = true; continue; }
                if (!Xhtml.IsBlock(e.Name) || Inside(e, element) || Inside(element, e) && !passed) continue;
                if (project.Extract(e).Text.Length == 0) continue;
                if (!passed) before = e;
                else { after = e; return; }
            }
        }

        private static bool Inside(XmlNode node, XmlNode container)
        {
            for (var p = node.ParentNode; p != null; p = p.ParentNode) if (p == container) return true;
            return false;
        }

        private static void Neighbour(StringBuilder sb, string name, JudgeProject project, XmlElement el)
        {
            if (el == null) return;
            sb.Append(name).Append(" (").Append(Describe(el, Xhtml.LineContext(el), new List<string>())).Append("): ")
              .Append(Clip(project.Extract(el).Text, NeighbourChars)).Append('\n');
        }

        private static string Markup(XmlElement el)
        {
            var xml = Regex.Replace(el.OuterXml, @"\s+xmlns(:\w+)?=""[^""]*""", "");
            return Clip(Regex.Replace(xml, @"\s+", " "), MarkupChars);
        }

        private static string Clip(string s, int max) { return s.Length <= max ? s : s.Substring(0, max) + "..."; }
        private static string One(string s) { return Regex.Replace(s ?? "", @"\s*[\r\n]+\s*", " ").Trim(); }
        private static string Squash(string s) { return Regex.Replace(s ?? "", @"\s+", " ").Trim(); }
    }
}

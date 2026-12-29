using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Editing;

namespace FlareAI.Core.Style
{
    /// <summary>One piece of a line: an editable text run, the resolved value of a MadCap:variable, a line break, or a space between inline elements.</summary>
    public sealed class Segment
    {
        public XmlText Run { get; set; }
        public string Variable { get; set; }
        public string Text { get; set; }
        public int Offset { get; set; }
        /// <summary>The inline markup this piece sits in (UI label, link text, emphasis, code placeholder).</summary>
        public TextContext Context { get; set; }
        /// <summary>
        /// Where the line leaves something out, so the text on each side only looks adjacent: what it is ("image",
        /// "keyword", "comment"), in words a report can send. Null everywhere else.
        /// </summary>
        public string Dropped { get; set; }
    }

    /// <summary>What the linter sees as one paragraph: a p, li, heading, table cell, … with inline markup flattened.</summary>
    public sealed class TextLine
    {
        public List<Segment> Segments = new List<Segment>();
        public bool IsHeading;
        /// <summary>Where the line sits: heading, procedure step, list item, table cell, note, ….</summary>
        public TextContext Context;
        /// <summary>The condition tags of the line's element and everything around it, the topic included.</summary>
        public HashSet<string> Conditions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string Text { get { var sb = new StringBuilder(); foreach (var s in Segments) sb.Append(s.Text); return sb.ToString(); } }

        /// <summary>The line as lint input: its text, its line context, and the inline spans (UI labels, links, …) by offset.</summary>
        public LintLine ToLint()
        {
            var l = new LintLine { Text = Text, Known = true, Context =Context | (IsHeading ? TextContext.Heading : TextContext.None), Conditions = Conditions };
            foreach (var s in Segments)
            {
                if (s.Dropped != null) l.Gaps.Add(s.Offset);
                var inline = s.Context & TextContext.Inline;
                if (inline == TextContext.None || s.Text.Length == 0) continue;
                var last = l.Spans.Count == 0 ? null : l.Spans[l.Spans.Count - 1];
                if (last != null && last.Context == inline && last.Start + last.Length == s.Offset) last.Length += s.Text.Length;   // one label across runs
                else l.Spans.Add(new ContextSpan { Start = s.Offset, Length = s.Text.Length, Context = inline });
            }
            return l;
        }
    }

    /// <summary>
    /// Flattens blocks into lint lines so sentence rules see whole sentences: text across &lt;b&gt;, &lt;a&gt;, xrefs and
    /// variables (resolved to their values) joins up; each list item, cell, and paragraph stays its own line.
    /// Same exclusions as <see cref="TextRuns"/>: pending deletions and opaque MadCap content.
    /// A br or hr stays inside its line as <see cref="TextLines.LineBreak"/>, which separates the text on each side.
    /// Whitespace that a whitespace-preserving load keeps in its own node (the space in "&lt;i&gt;log&lt;/i&gt; &lt;i&gt;in&lt;/i&gt;") is
    /// one space when a line has text on both sides of it. Anywhere else it is indentation between blocks, not text.
    /// Each line carries where it sits (step, list item, cell, note, …) and each segment the inline markup it is in
    /// (UI label, link text, …), so lint can honour a rule's Content scope.
    /// </summary>
    public static class TextLines
    {
        /// <summary>
        /// A br or hr in a line's text. Patterns see whitespace there (\s, \b), but not a typed space, so rules about
        /// spacing and punctuation don't read it as one. It belongs to no text run, so no fix can replace it.
        /// </summary>
        public const char LineBreak = '\u2028';

        private static readonly HashSet<string> LineElements = new HashSet<string>(StringComparer.Ordinal)
        {
            "p", "li", "h1", "h2", "h3", "h4", "h5", "h6", "td", "th", "dt", "dd", "caption", "figcaption", "pre", "blockquote", "div", "title"
        };
        private static readonly HashSet<string> MadCapLines = new HashSet<string>(StringComparer.Ordinal)
        {
            "dropDownHotspot", "togglerHotSpot", "expandingHead", "expandingBody"
        };
        private static readonly HashSet<string> Opaque = new HashSet<string>(StringComparer.Ordinal)
        {
            "snippetBlock", "snippetText", "keyword", "concept", "annotation", "glossaryTerm", "toggler"
        };

        private static readonly HashSet<string> Phrasing = new HashSet<string>(StringComparer.Ordinal)
        {
            "a", "abbr", "acronym", "b", "big", "br", "cite", "code", "dfn", "em", "font", "i", "img", "kbd", "label", "mark", "q", "s", "samp",
            "small", "span", "strike", "strong", "sub", "sup", "tt", "u", "var"
        };
        private static readonly HashSet<string> MadCapPhrasing = new HashSet<string>(StringComparer.Ordinal)
        {
            "annotation", "concept", "conditionalText", "footnote", "glossaryTerm", "keyword", "variable", "xref"
        };

        public static List<TextLine> Of(IList<XmlNode> blocks, Func<string, string> variableValue)
        {
            var lines = new List<TextLine>();
            var removed = TrackedChanges.RemoveIds(blocks.Count > 0 ? blocks[0].OwnerDocument : null);
            // Text typed straight into the body and the inline markup beside it show as one line, spaces included.
            TextLine run = null;
            XmlNode last = null;
            foreach (var b in blocks)
            {
                if (b.ParentNode == null || b.ParentNode.LocalName != "body" || !(b is XmlText || IsPhrasing(b)))
                {
                    run = null;
                    Walk(b, null, lines, removed, variableValue);
                    continue;
                }
                // Spaces and comments between two pieces aren't blocks, so they are read from the body itself.
                var between = new Stack<XmlNode>();
                var previous = b.PreviousSibling;
                while (previous != null && previous != last && IsBetweenWords(previous)) { between.Push(previous); previous = previous.PreviousSibling; }
                if (run == null || previous != last) { run = NewLine(b.ParentNode, false); lines.Add(run); }
                else foreach (var gap in between) Walk(gap, run, lines, removed, variableValue);
                Walk(b, run, lines, removed, variableValue);
                last = b;
            }
            lines.ForEach(Settle);
            lines.RemoveAll(l => l.Text.Trim().Length == 0);
            foreach (var l in lines) if (NoteStart.IsMatch(l.Text)) l.Context |= TextContext.Notes;
            return lines;
        }

        /// <summary>Markup that sits inside a sentence. Anything else in the body starts its own line.</summary>
        private static bool IsPhrasing(XmlNode n)
        {
            if (n.NodeType != XmlNodeType.Element) return false;
            return (n.NamespaceURI == BlockSelector.MadCapNs ? MadCapPhrasing : Phrasing).Contains(n.LocalName);
        }

        private static bool IsBetweenWords(XmlNode n)
        {
            return n.NodeType == XmlNodeType.Whitespace || n.NodeType == XmlNodeType.SignificantWhitespace || n.NodeType == XmlNodeType.Comment ||
                   (n.NodeType == XmlNodeType.Text && n.Value.Trim().Length == 0);   // a typed non-breaking space
        }

        private static void Walk(XmlNode n, TextLine line, List<TextLine> lines, HashSet<string> removed, Func<string, string> variableValue)
        {
            if (n.NodeType == XmlNodeType.Text)
            {
                if (line == null) { line = NewLine(n.ParentNode, false); lines.Add(line); }
                Add(line, new Segment { Run = (XmlText)n, Text = n.Value, Context = InlineOf(n.ParentNode) });
                return;
            }
            if (n.NodeType == XmlNodeType.Whitespace || n.NodeType == XmlNodeType.SignificantWhitespace)
            {
                // No run: a fix can't write into it. One space, as the page shows it, whatever the source indentation.
                if (line != null) Add(line, new Segment { Text = " ", Context = InlineOf(n.ParentNode) });
                return;
            }
            if (n.NodeType == XmlNodeType.Comment) { Drop(line, n); return; }
            if (n.NodeType != XmlNodeType.Element || TrackedChanges.IsDeleted(n, removed)) return;
            var madcap = n.NamespaceURI == BlockSelector.MadCapNs;
            if (madcap && Opaque.Contains(n.LocalName)) { Drop(line, n); return; }
            if (TextRuns.IsLiteral(n))
            {
                // Keeps the sentence readable for the linter ("Edit x to…") without linting the code itself.
                if (line == null) { line = NewLine(n.ParentNode, false); lines.Add(line); }
                Add(line, new Segment { Text = "x", Context = InlineOf(n.ParentNode) | TextContext.Code });
                return;
            }
            if (madcap && n.LocalName == "variable")
            {
                var name = ((XmlElement)n).GetAttribute("name");
                string value = null;
                try { value = variableValue == null ? null : variableValue(name); } catch (Exception) { }
                if (line == null) { line = NewLine(n.ParentNode, false); lines.Add(line); }
                Add(line, new Segment { Variable = name, Text = value ?? "", Context = InlineOf(n.ParentNode), Dropped = string.IsNullOrEmpty(value) ? "variable" : null });
                return;
            }

            if (!madcap && IsBreak(n.LocalName))
            {
                if (line != null) Add(line, new Segment { Text = LineBreak.ToString(), Context = InlineOf(n.ParentNode) });
                return;
            }

            // A new line starts at every line-level element; inline elements continue the current line.
            var startsLine = (!madcap && LineElements.Contains(n.LocalName)) || (madcap && MadCapLines.Contains(n.LocalName));
            var had = line == null ? 0 : line.Segments.Count;
            if (startsLine)
            {
                line = NewLine(n, !madcap && IsHeadingName(n.LocalName));
                lines.Add(line);
            }
            foreach (XmlNode c in n.ChildNodes)
            {
                Walk(c, line, lines, removed, variableValue);
                // A nested line element (a p inside an li) ends the outer line's flow: text after it is a new line.
                if (line != null && c.NodeType == XmlNodeType.Element && lines.Count > 0 && lines[lines.Count - 1] != line && !Inline(c))
                {
                    line = new TextLine { IsHeading = line.IsHeading, Context = line.Context, Conditions = line.Conditions };
                    lines.Add(line);
                }
            }
            // An image, a named anchor or an empty span puts nothing in the line.
            if (!startsLine && line != null && Inline(n) && !line.Segments.Skip(had).Any(s => s.Text.Length > 0 || s.Dropped != null)) Drop(line, n);
        }

        private static void Drop(TextLine line, XmlNode at)
        {
            if (line != null) Add(line, new Segment { Text = "", Context = InlineOf(at.ParentNode), Dropped = KindOf(at) });
        }

        /// <summary>A fixed set of names, so a report never carries a name taken from the topic.</summary>
        private static string KindOf(XmlNode n)
        {
            if (n.NodeType == XmlNodeType.Comment) return "comment";
            switch (n.LocalName)
            {
                case "img": return "image";
                case "a": return "anchor";
                case "span": return "empty span";
                case "keyword": case "concept": return "keyword";
                case "annotation": return "comment";
                case "snippetText": case "snippetBlock": return "snippet";
                default: return "element";
            }
        }

        private static bool IsBreak(string name) { return name == "br" || name == "hr"; }

        /// <summary>
        /// A break or a space node separates the text on each side of it, so it is dropped where it has nothing to separate:
        /// at the start or end of a line. A space node is also dropped beside whitespace that is already there.
        /// </summary>
        private static void Settle(TextLine line)
        {
            var first = line.Segments.FindIndex(HasText);
            var last = line.Segments.FindLastIndex(HasText);
            var all = line.Segments;
            line.Segments = new List<Segment>();
            for (var i = 0; i < all.Count; i++)
            {
                var s = all[i];
                if ((IsBreakSegment(s) || IsSpaceSegment(s)) && (i < first || i > last)) continue;
                if (IsSpaceSegment(s) && EndsInSpace(line)) continue;
                var before = line.Segments.FindLastIndex(x => x.Text.Length > 0);
                if (before >= 0 && IsSpaceSegment(line.Segments[before]) && s.Text.Length > 0 && char.IsWhiteSpace(s.Text[0]))
                    line.Segments.RemoveAt(before);
                Add(line, s);
            }
        }

        private static bool IsBreakSegment(Segment s) { return s.Run == null && s.Variable == null && s.Text.Length == 1 && s.Text[0] == LineBreak; }

        private static bool IsSpaceSegment(Segment s) { return s.Run == null && s.Variable == null && s.Text == " "; }

        private static bool EndsInSpace(TextLine line)
        {
            var at = line.Segments.FindLastIndex(x => x.Text.Length > 0);
            return at >= 0 && char.IsWhiteSpace(line.Segments[at].Text[line.Segments[at].Text.Length - 1]);
        }

        private static bool HasText(Segment s) { return s.Text.Trim().Length > 0; }

        /// <summary>A node's InnerText with each br and hr as a space, so the words on each side stay two words.</summary>
        public static string InnerTextOf(XmlNode n)
        {
            if (n is XmlCharacterData) return n is XmlComment ? "" : n.Value;
            if (n.NamespaceURI != BlockSelector.MadCapNs && IsBreak(n.LocalName)) return " ";
            var sb = new StringBuilder();
            foreach (XmlNode c in n.ChildNodes) sb.Append(InnerTextOf(c));
            return sb.ToString();
        }

        /// <summary>
        /// <see cref="InnerTextOf"/> for a whole block: each list item, cell and paragraph is on its own line, so the last
        /// word of one never joins the first word of the next.
        /// </summary>
        public static string BlockTextOf(XmlNode n)
        {
            if (n is XmlCharacterData) return n is XmlComment ? "" : n.Value;
            var madcap = n.NamespaceURI == BlockSelector.MadCapNs;
            if (!madcap && IsBreak(n.LocalName)) return " ";
            var sb = new StringBuilder();
            foreach (XmlNode c in n.ChildNodes) sb.Append(BlockTextOf(c));
            var line = madcap ? MadCapLines.Contains(n.LocalName) : LineElements.Contains(n.LocalName) || n.LocalName == "tr" || n.LocalName == "ul" || n.LocalName == "ol";
            return line ? "\n" + sb + "\n" : sb.ToString();
        }

        private static TextLine NewLine(XmlNode at, bool heading)
        {
            var line = new TextLine { IsHeading = heading, Context = LineOf(at) | (heading ? TextContext.Heading : TextContext.None) };
            AddConditions(at, line.Conditions);
            return line;
        }

        /// <summary>Adds the condition tags (MadCap:conditions="Set.Tag,Set.Other") of the node and its ancestors, up to the topic's root.</summary>
        public static void AddConditions(XmlNode at, ICollection<string> into)
        {
            for (var n = at; n != null && n.NodeType == XmlNodeType.Element; n = n.ParentNode)
                foreach (var c in ((XmlElement)n).GetAttribute("conditions", BlockSelector.MadCapNs).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    if (c.Trim().Length > 0) into.Add(c.Trim());
        }

        private static bool IsHeadingName(string name) { return name.Length == 2 && name[0] == 'h' && char.IsDigit(name[1]); }

        private static bool Inline(XmlNode e)
        {
            var madcap = e.NamespaceURI == BlockSelector.MadCapNs;
            return !(madcap ? MadCapLines.Contains(e.LocalName) : LineElements.Contains(e.LocalName) || e.LocalName == "ul" || e.LocalName == "ol" || e.LocalName == "table");
        }

        private static void Add(TextLine line, Segment s)
        {
            var offset = 0;
            foreach (var x in line.Segments) offset += x.Text.Length;
            s.Offset = offset;
            line.Segments.Add(s);
        }

        // ---- context ---------------------------------------------------------------------------------------------

        private static readonly Regex NoteStart = new Regex(@"^\s*(?:Note|Tip|Important|Caution|Warning|Key point)\s*:", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex NoteClass = new Regex(@"(?:^|[\s_-])(?:note|tip|warning|caution|important|attention|danger)(?:$|[\s_\d-])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex UiClass = new Regex(@"(?:^|\s)(?:ui-?control|guilabel|guibutton|guimenu(?:item)?|menucascade|wintitle|ui-?label|ui)(?:$|\s)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Where a line element (or the parent of loose text) sits, from itself and its ancestors up to the body.</summary>
        public static TextContext LineOf(XmlNode at)
        {
            var c = TextContext.None;
            var nearestItem = true;
            for (var n = at; n != null && n.NodeType == XmlNodeType.Element; n = n.ParentNode)
            {
                var e = (XmlElement)n;
                var name = e.LocalName;
                if (e.NamespaceURI == BlockSelector.MadCapNs)
                {
                    if (name == "dropDownHotspot" || name == "togglerHotSpot" || name == "expandingHead") c |= TextContext.Hotspot;
                    continue;
                }
                if (name == "body") break;
                switch (name)
                {
                    case "li":
                        c |= TextContext.Lists;
                        // The nearest list item decides: a bullet nested in a step is a list item, not a step.
                        if (nearestItem && e.ParentNode != null && e.ParentNode.LocalName == "ol") c |= TextContext.Steps;
                        nearestItem = false;
                        break;
                    case "dt": case "dd": c |= TextContext.Lists; break;
                    case "td": c |= TextContext.TableCell; break;
                    case "th": c |= TextContext.TableHeader; break;
                    case "caption": c |= TextContext.TableCaption; break;
                    case "figcaption": c |= TextContext.Caption; break;
                    case "blockquote": c |= TextContext.Quote; break;
                    case "pre": c |= TextContext.Code; break;
                    default:
                        if (IsHeadingName(name)) c |= TextContext.Heading;
                        break;
                }
                if (NoteClass.IsMatch(e.GetAttribute("class"))) c |= TextContext.Notes;
            }
            return c;
        }

        /// <summary>True when the text node is quoted text (in a blockquote or q), which no text finding may be about.</summary>
        public static bool IsQuoted(XmlText text) { return ((LineOf(text.ParentNode) | InlineOf(text.ParentNode)) & TextContext.Quote) != 0; }

        /// <summary>The inline markup a text node's parent puts it in, up to its line element.</summary>
        public static TextContext InlineOf(XmlNode parent)
        {
            var c = TextContext.None;
            for (var n = parent; n != null && n.NodeType == XmlNodeType.Element; n = n.ParentNode)
            {
                var e = (XmlElement)n;
                var madcap = e.NamespaceURI == BlockSelector.MadCapNs;
                if (madcap ? MadCapLines.Contains(e.LocalName) : LineElements.Contains(e.LocalName) || e.LocalName == "body") break;
                if (madcap)
                {
                    if (e.LocalName == "xref") c |= TextContext.Link;
                    continue;
                }
                switch (e.LocalName)
                {
                    case "b": case "strong": case "uicontrol": case "guilabel": c |= TextContext.UI; break;
                    case "a": if (e.HasAttribute("href")) c |= TextContext.Link; break;
                    case "i": case "em": case "cite": c |= TextContext.Emphasis; break;
                    case "q": c |= TextContext.Quote; break;
                }
                if (UiClass.IsMatch(e.GetAttribute("class"))) c |= TextContext.UI;
            }
            return c;
        }
    }
}

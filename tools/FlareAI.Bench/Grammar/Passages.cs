using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>One planted error: where it is in the text as typed, and every text that fixes it.</summary>
    internal sealed class Planted
    {
        public string Kind;
        public int Start, Length;
        public string Wrong;
        /// <summary>The error was in the source text already, and nobody planted it.</summary>
        public bool Natural;
        public List<string> Right;
        /// <summary>
        /// A change a reader would take either way: making it is neither credit nor fault. One whose typed text is itself
        /// accepted is of this sort, whatever its kind says.
        /// </summary>
        public bool Optional { get { return Kind == "optional" || Kind == "comma" || Right.Contains(Wrong); } }
    }

    /// <summary>
    /// One passage of tests/grammar/passages.jsonl. "text" is the paragraph's inner markup with each planted error written
    /// as [[kind|typed|fixed~other fix]]. Spans are places in the paragraph's readable text (its text nodes joined).
    /// </summary>
    internal sealed class Passage
    {
        public const string MadCap = "http://www.madcapsoftware.com/Schemas/MadCap.xsd";
        private static readonly Regex Mark = new Regex(@"\[\[([a-z-]+)\|(.*?)\|(.*?)\]\]", RegexOptions.Singleline);
        private static readonly Regex Tags = new Regex(@"</?[A-Za-z][^>]*>");

        public string Id, Topic, Markup;
        public List<string> Protected;
        public string InputMarkup, ExpectedMarkup, Input, Expected;
        public List<Planted> Errors = new List<Planted>();

        public bool Clean { get { return Errors.All(e => e.Optional); } }
        public bool Technical
        {
            get { return Protected.Count >= 2 || Protected.Count == 1 && Regex.IsMatch(Markup, @"<code|<kbd|<b>|uicontrol"); }
        }
        /// <summary>
        /// "dev" or "test", frozen in the data. Failures are read and variants tuned on the development part only. The test
        /// part was planted before anything was run on it and is only ever scored.
        /// </summary>
        public string Part;
        /// <summary>The element the text is the content of: p, li, td or h2.</summary>
        public string Tag = "p";
        /// <summary>Every block of the topic is in the set, so the topic can be scored whole.</summary>
        public bool Whole;
        public int Words { get { return Input.Split(new[] { ' ', '\t', '\n', '\r', '\u00A0' }, StringSplitOptions.RemoveEmptyEntries).Length; } }

        public static List<Passage> Load(string file)
        {
            return File.ReadAllLines(file, Encoding.UTF8).Where(l => l.Trim().Length > 0).Select(l => Read(JObject.Parse(l))).ToList();
        }

        /// <summary>A passage of one sentence with nothing wrong in it.</summary>
        public static Passage Sentence(string id, string topic, string text)
        {
            return Read(new JObject
            {
                ["id"] = id, ["part"] = "dev", ["topic"] = topic, ["element"] = "p", ["protected"] = new JArray(),
                ["text"] = System.Security.SecurityElement.Escape(text)
            });
        }

        private static Passage Read(JObject o)
        {
            var p = new Passage
            {
                Id = (string)o["id"], Part = (string)o["part"], Topic = (string)o["topic"], Tag = (string)o["element"] ?? "p", Markup = (string)o["text"], Whole = (bool?)o["whole"] ?? false,
                Protected = o["protected"].Select(t => (string)t).ToList()
            };
            p.InputMarkup = Mark.Replace(p.Markup, m => m.Groups[2].Value);
            p.ExpectedMarkup = Mark.Replace(p.Markup, m => m.Groups[3].Value.Split('~')[0]);
            var marked = Readable(Element(Mark.Replace(p.Markup, m => "\uE000" + m.Groups[2].Value + "\uE001")));
            var marks = Mark.Matches(p.Markup).Cast<Match>().ToList();
            var text = new StringBuilder();
            var starts = new Stack<int>();
            var at = 0;
            var natural = new HashSet<int>((o["natural"] ?? new JArray()).Select(i => (int)i));
            foreach (var c in marked)
            {
                if (c == '\uE000') starts.Push(text.Length);
                else if (c == '\uE001')
                {
                    var m = marks[at];
                    var start = starts.Pop();
                    p.Errors.Add(new Planted
                    {
                        Kind = m.Groups[1].Value, Natural = p.Part == "natural" | natural.Contains(at++), Start = start, Length = text.Length - start, Wrong = text.ToString(start, text.Length - start),
                        Right = m.Groups[3].Value.Split('~').Select(r => WebUtility.HtmlDecode(Tags.Replace(r, ""))).ToList()
                    });
                }
                else text.Append(c);
            }
            p.Input = text.ToString();
            p.Expected = Readable(Element(p.ExpectedMarkup));
            return p;
        }

        /// <summary>The paragraph as an element of its own document.</summary>
        public static XmlElement Element(string inner)
        {
            var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            doc.LoadXml("<p xmlns:MadCap=\"" + MadCap + "\" xmlns:o=\"urn:schemas-microsoft-com:office:office\">" + inner + "</p>");
            return doc.DocumentElement;
        }

        /// <summary>The element's text nodes joined, comments left out: the text a correction's place is counted in.</summary>
        public static string Readable(XmlNode element)
        {
            var sb = new StringBuilder();
            Walk(element, sb);
            return sb.ToString();
        }

        private static void Walk(XmlNode n, StringBuilder sb)
        {
            foreach (XmlNode c in n.ChildNodes)
                if (c is XmlCharacterData) { if (c.NodeType != XmlNodeType.Comment) sb.Append(c.Value); }
                else if (c.NodeType == XmlNodeType.Element) Walk(c, sb);
        }
    }
}

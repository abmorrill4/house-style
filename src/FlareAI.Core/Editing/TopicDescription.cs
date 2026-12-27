using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// A topic's description (<c>meta name="description"</c> in its head): read it, check a new one and write it. Flare stores a
    /// variable in it as <c>[%=Set.Name%]</c>. The write is never tracked, because Flare's review tools don't see a tracked change
    /// in the head (docs/flare-api-notes.md, "Topic descriptions").
    /// </summary>
    public static class TopicDescription
    {
        /// <summary>The length Flare's help gives for a description. Longer ones are allowed.</summary>
        public const int Limit = 155;

        private static readonly Regex Variable = new Regex(@"\[%=([^%\]]+)%\]");
        private static readonly Regex Markup = new Regex(@"</?[A-Za-z!]|`");

        public static string Token(string variableName) { return "[%=" + variableName + "%]"; }

        /// <summary>True for a topic with a head, where a description can be written. A snippet has no description of its own.</summary>
        public static bool CanWrite(IDocumentAdapter doc)
        {
            var ext = Path.GetExtension(doc.SourcePath ?? "").ToLowerInvariant();
            return (ext == ".htm" || ext == ".html") && Head(doc.Document) != null;
        }

        public static XmlElement Head(XmlDocument doc)
        {
            if (doc == null || doc.DocumentElement == null) return null;
            foreach (XmlNode c in doc.DocumentElement.ChildNodes)
                if (c is XmlElement && c.LocalName == "head") return (XmlElement)c;
            return null;
        }

        /// <summary>The first description element in the head, or null.</summary>
        public static XmlElement Find(XmlDocument doc)
        {
            var head = Head(doc);
            if (head == null) return null;
            foreach (XmlNode c in head.ChildNodes)
            {
                var e = c as XmlElement;
                if (e != null && e.LocalName == "meta" && string.Equals(e.GetAttribute("name"), "description", StringComparison.OrdinalIgnoreCase))
                    return e;
            }
            return null;
        }

        /// <summary>The description as stored, or null when the topic has none.</summary>
        public static string Current(XmlDocument doc)
        {
            var meta = Find(doc);
            return meta == null ? null : meta.GetAttribute("content");
        }

        /// <summary>The element to write: a copy of the one there with the new text, or a new one.</summary>
        public static XmlElement Build(XmlDocument doc, XmlElement old, string content)
        {
            var meta = old != null ? (XmlElement)old.CloneNode(true) : doc.CreateElement("meta", Head(doc).NamespaceURI);
            if (old == null) meta.SetAttribute("name", "description");
            meta.SetAttribute("content", content);
            return meta;
        }

        /// <summary>The text with each variable's value in place of its name.</summary>
        public static string Resolved(string text, Func<string, string> value)
        {
            return Variable.Replace(text ?? "", m => (value == null ? null : value(m.Groups[1].Value)) ?? m.Value);
        }

        /// <summary>The length a reader sees, with variables filled in.</summary>
        public static int Length(string text, Func<string, string> value) { return Resolved(Clean(text), value).Length; }

        /// <summary>One line, with no space at either end.</summary>
        public static string Clean(string text) { return Regex.Replace(text ?? "", @"\s+", " ").Trim(); }

        /// <summary>Why this text can't be written as a description, or null.</summary>
        public static string Problem(string text, Func<string, string> value)
        {
            var clean = Clean(text);
            if (clean.Length == 0) return "Type a description first.";
            if (Markup.IsMatch(clean)) return "Remove the tags or backticks from the description.";
            foreach (Match m in Variable.Matches(clean))
                if (value == null || value(m.Groups[1].Value) == null) return "This project has no variable named " + m.Groups[1].Value + ".";
            return null;
        }

        /// <summary>Puts each variable's name back where the text spells out its value, so product names stay variables.</summary>
        public static string UseVariables(string text, IDictionary<string, string> values)
        {
            var result = text ?? "";
            var names = new List<string>(values.Keys);
            names.Sort((a, b) => values[b].Length.CompareTo(values[a].Length));
            foreach (var name in names)
            {
                var v = values[name];
                if (v.Trim().Length < 3) continue;
                // A token already there is left alone.
                var pattern = @"(\[%=[^%\]]+%\])|(?<!\w)" + Regex.Escape(v) + @"(?!\w)";
                result = Regex.Replace(result, pattern, m => m.Groups[1].Success ? m.Value : Token(name));
            }
            return result;
        }

        /// <summary>Writes a new description into the topic, one step the writer can undo. The text is checked first.</summary>
        public static void Write(IDocumentAdapter doc, string text, string operationName)
        {
            TextViews.RequireWritable(doc);
            if (!CanWrite(doc)) throw new ChangeNotMadeException("House Style can't add a description to this file.");
            var problem = Problem(text, doc.VariableValue);
            if (problem != null) throw new ChangeNotMadeException(problem);
            doc.SetDescription(operationName, Clean(text));
        }

        /// <summary>Puts back what <see cref="Current"/> returned before the write. Null takes the description out again.</summary>
        public static void PutBack(IDocumentAdapter doc, string previous, string operationName)
        {
            TextViews.RequireWritable(doc);
            doc.SetDescription(operationName, previous);
        }
    }
}

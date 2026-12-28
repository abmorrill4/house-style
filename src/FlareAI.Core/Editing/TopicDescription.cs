using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        private static readonly Regex Bracketed = new Regex(@"\[([^\[\]%=]+\.[^\[\]%=]+)\]");

        /// <summary>
        /// The text as a writer reads it, each variable written as [Set.Name], the way the Issues pane and the Rewrite window
        /// show one. A variable the project doesn't have keeps the stored form.
        /// </summary>
        public static string Shown(string text, Func<string, string> value)
        {
            return Variable.Replace(text ?? "", m => Known(m.Groups[1].Value, value) ? "[" + m.Groups[1].Value + "]" : m.Value);
        }

        /// <summary>The reverse of <see cref="Shown"/>: the text as Flare stores it.</summary>
        public static string Stored(string text, Func<string, string> value)
        {
            return Bracketed.Replace(text ?? "", m => Known(m.Groups[1].Value, value) ? Token(m.Groups[1].Value) : m.Value);
        }

        // Flare's own variables, which have no value to look up until the output is built.
        private static readonly HashSet<string> Built = new HashSet<string>(StringComparer.Ordinal)
        {
            "System.ChapterNumber", "System.SectionNumber", "System.VolumeNumber", "System.LongDate", "System.LongTime",
            "System.ShortDate", "System.ShortTime", "System.LinkedFile", "System.LinkedHeader", "System.LinkedTitle",
            "System.PageCount", "System.PageNumber", "System.SourceFile", "System.Title",
            "Heading.Level1", "Heading.Level2", "Heading.Level3", "Heading.Level4", "Heading.Level5", "Heading.Level6"
        };

        /// <summary>True for a variable the project has, so brackets around any other words stay as they were typed.</summary>
        private static bool Known(string name, Func<string, string> value)
        {
            return Built.Contains(name) || value != null && value(name) != null;
        }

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

        /// <summary>The description elements in the head, in order. A topic should have one; a hand-edited one can have more.</summary>
        public static List<XmlElement> FindAll(XmlDocument doc)
        {
            var found = new List<XmlElement>();
            var head = Head(doc);
            if (head == null) return found;
            foreach (XmlNode c in head.ChildNodes)
            {
                var e = c as XmlElement;
                if (e != null && e.LocalName == "meta" && string.Equals(e.GetAttribute("name"), "description", StringComparison.OrdinalIgnoreCase))
                    found.Add(e);
            }
            return found;
        }

        /// <summary>The description as stored in the element a write changes, or null when it has none.</summary>
        public static string Current(XmlDocument doc)
        {
            var meta = Target(FindAll(doc));
            var content = meta == null ? "" : meta.GetAttribute("content");
            return content.Trim().Length > 0 ? content : null;
        }

        /// <summary>
        /// True when there are several description tags and one has a condition or another attribute. A write then changes
        /// one of them and removes none, because each may be for a different output.
        /// </summary>
        public static bool KeepsSeveral(XmlDocument doc) { return KeepsSeveral(FindAll(doc)); }

        private static bool KeepsSeveral(List<XmlElement> all)
        {
            return all.Count > 1 && all.Exists(meta => meta.Attributes.Cast<XmlAttribute>().Any(a =>
                a.Name != "name" && a.Name != "content" && a.Name != "xmlns" && a.Prefix != "xmlns"));
        }

        /// <summary>
        /// The element a write changes: the first without a condition when several are kept, and otherwise the first with
        /// text, or the first. Null when there is none.
        /// </summary>
        private static XmlElement Target(List<XmlElement> all)
        {
            if (all.Count == 0) return null;
            var found = KeepsSeveral(all)
                ? all.Find(meta => !meta.Attributes.Cast<XmlAttribute>().Any(a => a.LocalName == "conditions"))
                : all.Find(meta => meta.GetAttribute("content").Trim().Length > 0);
            return found ?? all[0];
        }

        /// <summary>The description tags as they are now, each with its place in the head, for <see cref="PutBack"/>.</summary>
        public static IList<KeyValuePair<int, XmlElement>> Snapshot(XmlDocument doc)
        {
            var head = Head(doc);
            var state = new List<KeyValuePair<int, XmlElement>>();
            foreach (var meta in FindAll(doc))
            {
                var at = 0;
                for (var n = head.FirstChild; n != meta; n = n.NextSibling) at++;
                state.Add(new KeyValuePair<int, XmlElement>(at, (XmlElement)meta.CloneNode(true)));
            }
            return state;
        }

        /// <summary>
        /// Puts <paramref name="meta"/> in place of <paramref name="old"/>. Plain repeats of the tag are removed, so one is left.
        /// </summary>
        private static void Set(XmlDocument doc, XmlElement old, XmlElement meta, IHeadNodes nodes)
        {
            var all = FindAll(doc);
            if (!KeepsSeveral(all))
                for (var i = all.Count - 1; i >= 0; i--)
                    if (all[i] != old) nodes.Remove(all[i]);
            if (old != null) nodes.Replace(old, meta);
            else nodes.Insert(Head(doc), meta, Head(doc).ChildNodes.Count);
        }

        /// <summary>Takes out the description tags there are and puts the ones in <paramref name="state"/> back where they were.</summary>
        private static void Restore(XmlDocument doc, IList<KeyValuePair<int, XmlElement>> state, IHeadNodes nodes)
        {
            var all = FindAll(doc);
            for (var i = all.Count - 1; i >= 0; i--) nodes.Remove(all[i]);
            foreach (var kv in state)
                nodes.Insert(Head(doc), kv.Value, Math.Min(kv.Key, Head(doc).ChildNodes.Count));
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

        /// <summary>The length a reader sees, with variables filled in. System variables Flare fills in later aren't counted.</summary>
        public static int Length(string text, Func<string, string> value)
        {
            var clean = Clean(text);
            foreach (var name in Uncounted(clean, value)) clean = clean.Replace(Token(name), "");
            return Resolved(clean, value).Length;
        }

        /// <summary>The system variables in the text whose value isn't known until Flare builds the output.</summary>
        public static List<string> Uncounted(string text, Func<string, string> value)
        {
            var names = new List<string>();
            foreach (Match m in Variable.Matches(text ?? ""))
            {
                var name = m.Groups[1].Value;
                if (IsSystem(name) && (value == null || value(name) == null) && !names.Contains(name)) names.Add(name);
            }
            return names;
        }

        private static bool IsSystem(string name) { return name.StartsWith("System.", StringComparison.Ordinal); }

        /// <summary>Heading variables take their text from the page they print on, so a description has nothing to give them.</summary>
        public static bool IsHeading(string name) { return name.StartsWith("Heading.", StringComparison.Ordinal); }

        /// <summary>One line, with no space at either end.</summary>
        public static string Clean(string text) { return Regex.Replace(text ?? "", @"\s+", " ").Trim(); }

        /// <summary>Why this text can't be written as a description, or null.</summary>
        public static string Problem(string text, Func<string, string> value)
        {
            var clean = Clean(text);
            if (clean.Length == 0) return "Type a description first.";
            if (Markup.IsMatch(clean)) return "Remove the tags or backticks from the description.";
            // A control character or half of a surrogate pair can't be saved.
            try { XmlConvert.VerifyXmlChars(clean); }
            catch (XmlException) { return "Remove the characters that can't be saved in a topic."; }
            foreach (Match m in Variable.Matches(clean))
            {
                var name = m.Groups[1].Value;
                if (IsHeading(name)) return "House Style can't use the heading variable " + name + " in a description. Type the text instead.";
                // Flare's help allows system variables in meta tags. Their value can be unknown until the output is built.
                if (!IsSystem(name) && (value == null || value(name) == null)) return "This project has no variable named " + name + ".";
            }
            return null;
        }

        /// <summary>
        /// Puts a variable back where the model spelled out its value, only where the topic itself writes that text through
        /// that variable: one variable has the value, the topic never types it, and it stands on its own, not as part of
        /// "Acme.com". A value alone says nothing, since a variable can hold an ordinary word.
        /// </summary>
        /// <param name="values">The variables the topic's text uses, with their values.</param>
        /// <param name="typed">The topic's text without its variables.</param>
        public static string UseVariables(string text, IDictionary<string, string> values, string typed)
        {
            var result = text ?? "";
            var names = new List<string>(values.Keys);
            names.Sort((a, b) => values[b].Length.CompareTo(values[a].Length));
            foreach (var name in names)
            {
                var v = values[name];
                if (v.Trim().Length == 0 || names.FindAll(n => string.Equals(values[n], v, StringComparison.OrdinalIgnoreCase)).Count > 1) continue;
                var alone = @"(?<!\w|\w[.\-/@])" + Regex.Escape(v) + @"(?!\w|[.\-/@]\w)";
                if (Regex.IsMatch(typed ?? "", alone, RegexOptions.IgnoreCase)) continue;
                // A token already there is left alone.
                result = Regex.Replace(result, @"(\[%=[^%\]]+%\])|" + alone, m => m.Groups[1].Success ? m.Value : Token(name));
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
            var old = Target(FindAll(doc.Document));
            var meta = Build(doc.Document, old, Clean(text));
            doc.ChangeDescription(operationName, nodes => Set(doc.Document, old, meta, nodes));
        }

        /// <summary>Returns the head's description tags to what <see cref="Snapshot"/> saw, empty or repeated ones included.</summary>
        public static void PutBack(IDocumentAdapter doc, IList<KeyValuePair<int, XmlElement>> before, string operationName)
        {
            TextViews.RequireWritable(doc);
            if (before.Count == 0 && FindAll(doc.Document).Count == 0) return;
            // Every element is made before the operation starts. Flare records a new element's attributes as changes of their
            // own when they are set inside one, and its Redo then crashes Flare.
            var copies = new List<KeyValuePair<int, XmlElement>>();
            foreach (var kv in before) copies.Add(new KeyValuePair<int, XmlElement>(kv.Key, (XmlElement)kv.Value.CloneNode(true)));
            doc.ChangeDescription(operationName, nodes => Restore(doc.Document, copies, nodes));
        }
    }
}

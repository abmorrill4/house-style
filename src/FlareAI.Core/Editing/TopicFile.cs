using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// A new topic as a file: the template's <c>html</c> and <c>head</c>, a checked body, and a name that can only land in
    /// the project's Content folder.
    /// </summary>
    public static class TopicFile
    {
        public const string NameTaken = "A topic with this name is already in the folder.";
        public const string BadName = "This file name can't be used. Choose another name.";
        public const string BadFolder = "Choose a folder inside the Content folder.";

        /// <summary>The project's Content folder, for any path inside the project; null when there is none.</summary>
        public static string ContentFolder(string pathInProject)
        {
            var project = ProjectAdapter.For(pathInProject);
            if (project == null) return null;
            var content = Path.Combine(Path.GetDirectoryName(project.SourcePath), "Content");
            return Directory.Exists(content) ? content : null;
        }

        /// <summary>The folders a new topic can go in, relative to Content ("" is Content itself), without Resources.</summary>
        public static List<string> Folders(string content)
        {
            var list = new List<string> { "" };
            list.AddRange(Below(content)
                .Select(d => d.Substring(content.Length).TrimStart('\\'))
                .Where(d => !d.Split('\\')[0].Equals("Resources", StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase));
            return list;
        }

        // A junction or symbolic link leads somewhere else, maybe to another computer, so it isn't followed.
        // A folder that can't be read is left out, so the lists still open.
        private static List<string> Below(string folder)
        {
            var found = new List<string>();
            foreach (var sub in Directory.GetDirectories(folder).Where(d => !SafePath.IsLinkedFolder(d)))
            {
                try
                {
                    var under = Below(sub);
                    found.Add(sub);
                    found.AddRange(under);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException) { Diagnostics.Log("new topic folders: " + ex.GetType().Name); }
            }
            return found;
        }

        /// <summary>The topics that can serve as a template, relative to Content, without Resources.</summary>
        public static List<string> Topics(string content)
        {
            return new[] { content }.Concat(Below(content))
                .SelectMany(d => TopicFiles.In(d))
                .Where(f => SafePath.IsInside(f, content))
                .Select(f => f.Substring(content.Length).TrimStart('\\'))
                .Where(f => !f.Split('\\')[0].Equals("Resources", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A file name made from a topic title: no characters Windows refuses, spaces as hyphens.</summary>
        public static string FileNameFor(string title)
        {
            var name = Regex.Replace(title ?? "", @"[\\/:*?""<>|#%&\x00-\x1f]+", " ");
            name = Regex.Replace(name.Trim(), @"\s+", "-");
            name = Regex.Replace(name, @"\.{2,}", ".");
            name = Regex.Replace(name, "-{2,}", "-");
            if (name.Length > 80) name = name.Substring(0, 80);
            name = name.Trim('.', '-', ' ');
            return (name.Length == 0 ? "New-topic" : name) + ".htm";
        }

        /// <summary>
        /// The full path for a new topic. <paramref name="folder"/> is relative to Content ("" for Content) and may name
        /// folders that don't exist yet. Throws, in words for the writer, when the file can't be created there.
        /// </summary>
        public static string Target(string content, string folder, string fileName)
        {
            var name = (fileName ?? "").Trim();
            if (name.Length == 0) throw new InvalidOperationException(BadName);
            var ext = Path.GetExtension(name.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ? "" : name);
            if (!ext.Equals(".htm", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".html", StringComparison.OrdinalIgnoreCase)) name += ".htm";
            if (!SafePath.IsSafeSegment(name) || Reserved(name)) throw new InvalidOperationException(BadName);
            var full = content.TrimEnd('\\');
            foreach (var part in (folder ?? "").Trim().Replace('/', '\\').Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!SafePath.IsSafeSegment(part) || Reserved(part)) throw new InvalidOperationException(BadFolder);
                full = Path.Combine(full, part);
            }
            var rooted = (folder ?? "").Trim();
            if (rooted.Length > 0 && (rooted[0] == '\\' || rooted[0] == '/' || rooted.IndexOf(':') >= 0)) throw new InvalidOperationException(BadFolder);
            if (!SafePath.IsInside(full, content)) throw new InvalidOperationException(BadFolder);
            full = Path.Combine(full, name);
            if (File.Exists(full) || Directory.Exists(full)) throw new InvalidOperationException(NameTaken);
            return full;
        }

        private static bool Reserved(string segment)
        {
            return Regex.IsMatch(segment.Split('.')[0].Trim(), @"^(con|prn|aux|nul|com\d|lpt\d|conin\$|conout\$)$", RegexOptions.IgnoreCase);
        }

        // ---- template ----------------------------------------------------------------------------

        /// <summary>A topic template: what a new topic copies from a topic, or the blank topic.</summary>
        public sealed class Template
        {
            /// <summary>The template file; null for the blank topic.</summary>
            public string Path;
            /// <summary>The template document (the blank topic's when <see cref="Path"/> is null).</summary>
            public XmlDocument Document;
            /// <summary>Its headings below the title ("h2 Fixed issues"), the structure sent to the AI.</summary>
            public List<string> Outline = new List<string>();
        }

        private const string Blank = "<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head></head><body></body></html>";

        public static Template LoadTemplate(string path)
        {
            var t = new Template { Path = path, Document = path == null ? SafeXml.LoadXml(Blank) : SafeXml.Load(path) };
            var body = BlockSelector.FindBody(t.Document);
            if (body == null) throw new InvalidOperationException("This topic can't be used as a template because it has no body.");
            foreach (XmlNode h in body.SelectNodes(".//*[local-name()='h2' or local-name()='h3' or local-name()='h4']"))
            {
                var text = Regex.Replace(h.InnerText, @"\s+", " ").Trim();
                if (text.Length > 0 && t.Outline.Count < 40) t.Outline.Add(h.LocalName + " " + text);
            }
            return t;
        }

        /// <summary>What happens to the links copied from a template, for the writer to check.</summary>
        public sealed class TemplateLinks
        {
            /// <summary>Links taken out because they name a network path.</summary>
            public List<string> Network = new List<string>();
            /// <summary>Links taken out because they lead outside the project.</summary>
            public List<string> Outside = new List<string>();
            /// <summary>Links of a template from outside the project that were taken out: no such file in the project.</summary>
            public List<string> Missing = new List<string>();
            /// <summary>Addresses starting "//", kept as written.</summary>
            public List<string> ProtocolRelative = new List<string>();
            /// <summary>Links that can't be corrected for another folder.</summary>
            public List<string> Uncorrected = new List<string>();
            /// <summary>Elements that stay without the file they linked to.</summary>
            public List<LeftEmpty> Empty = new List<LeftEmpty>();
            /// <summary>A link was taken out of a style, which can take more of the style with it.</summary>
            public bool StyleChanged;
        }

        /// <summary>What <see cref="Build"/> will do to the links of <paramref name="template"/> in this project.</summary>
        public static TemplateLinks CheckTemplate(Template template, string content)
        {
            var links = new TemplateLinks();
            if (template.Path == null) return links;
            // Which links are taken out or left doesn't depend on which other folder the topic goes to.
            var project = System.IO.Path.GetDirectoryName(content.TrimEnd('\\'));
            var folder = SafePath.IsInside(template.Path, project) ? System.IO.Path.GetDirectoryName(template.Path) : content;
            Build(template, new XmlElement[0], "", System.IO.Path.Combine(folder, @"new\new.htm"), content, links);
            return links;
        }

        /// <summary>
        /// The new topic's whole document: the template's root and head, the title, and <paramref name="blocks"/> as the body.
        /// Snippets and proxies directly in the template's body stay, before the new text when they came before the
        /// template's own text and after it otherwise. Relative links in what is copied are corrected for the new folder.
        /// </summary>
        public static XmlDocument Build(Template template, IList<XmlElement> blocks, string title, string target, string content)
        {
            return Build(template, blocks, title, target, content, new TemplateLinks());
        }

        public static XmlDocument Build(Template template, IList<XmlElement> blocks, string title, string target, string content, TemplateLinks links)
        {
            var doc = (XmlDocument)template.Document.CloneNode(true);
            var body = (XmlElement)BlockSelector.FindBody(doc);
            var head = doc.DocumentElement.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.LocalName == "head");
            if (head == null) head = (XmlElement)doc.DocumentElement.InsertBefore(doc.CreateElement("head", doc.DocumentElement.NamespaceURI), doc.DocumentElement.FirstChild);

            var before = new List<XmlNode>();
            var after = new List<XmlNode>();
            var own = false;
            foreach (var child in body.ChildNodes.OfType<XmlElement>())
            {
                if (IsKept(child)) (own ? after : before).Add(child);
                else own = true;
            }
            while (body.FirstChild != null) body.RemoveChild(body.FirstChild);
            foreach (var n in before) body.AppendChild(n);
            foreach (var b in blocks) body.AppendChild(Import(doc, b, body.NamespaceURI));
            foreach (var n in after) body.AppendChild(n);

            var titleNode = head.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.LocalName == "title");
            if (titleNode != null) titleNode.InnerText = title ?? "";
            // A description written for the template topic doesn't describe the new one.
            foreach (var meta in head.ChildNodes.OfType<XmlElement>().Where(e => e.LocalName == "meta" && e.GetAttribute("name") == "description").ToList())
                head.RemoveChild(meta);

            DeclareMadCap(doc);
            var folder = System.IO.Path.GetDirectoryName(target);
            var project = System.IO.Path.GetDirectoryName(content.TrimEnd('\\'));
            if (template.Path != null)
            {
                // Before the stylesheet check, so a template whose only stylesheet is taken out still gets one.
                doc = Relink(template, doc, target, project, links);
                head = doc.DocumentElement.ChildNodes.OfType<XmlElement>().First(e => e.LocalName == "head");
            }
            if (!head.ChildNodes.OfType<XmlElement>().Any(IsStylesheet))
            {
                var sheet = CommonStylesheet(content);
                if (sheet != null)
                {
                    var link = doc.CreateElement("link", head.NamespaceURI);
                    link.SetAttribute("href", Relative(folder, sheet));
                    link.SetAttribute("rel", "stylesheet");
                    link.SetAttribute("type", "text/css");
                    head.AppendChild(link);
                }
            }
            return doc;
        }

        /// <summary>
        /// A block as a node of <paramref name="doc"/>. Its elements take the body's namespace, so a template that declares
        /// XHTML as its default namespace doesn't get <c>xmlns=""</c> on the new text.
        /// </summary>
        private static XmlNode Import(XmlDocument doc, XmlNode node, string ns)
        {
            var e = node as XmlElement;
            if (e == null || ns.Length == 0) return doc.ImportNode(node, true);
            var copy = e.NamespaceURI.Length == 0 ? doc.CreateElement(e.LocalName, ns) : (XmlElement)doc.ImportNode(e, false);
            if (e.NamespaceURI.Length == 0)
                foreach (XmlAttribute a in e.Attributes) copy.SetAttribute(a.Name, a.Value);
            foreach (XmlNode child in e.ChildNodes) copy.AppendChild(Import(doc, child, ns));
            return copy;
        }

        private static bool IsKept(XmlElement e)
        {
            return e.NamespaceURI == BlockSelector.MadCapNs && (e.LocalName == "snippetBlock" || e.LocalName.EndsWith("Proxy", StringComparison.Ordinal));
        }

        // Variables are written into the body, so the root declares their namespace.
        private static void DeclareMadCap(XmlDocument doc)
        {
            if (!doc.DocumentElement.HasAttribute("xmlns:MadCap")) doc.DocumentElement.SetAttribute("xmlns:MadCap", BlockSelector.MadCapNs);
        }

        private static bool IsStylesheet(XmlElement e)
        {
            return e.LocalName == "link" && e.GetAttribute("rel").IndexOf("stylesheet", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The stylesheet most topics link to; null when most link to none. A project with a primary stylesheet has none.</summary>
        public static string CommonStylesheet(string content)
        {
            var project = System.IO.Path.GetDirectoryName(content.TrimEnd('\\'));
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int total = 0, none = 0;
            foreach (var relative in Topics(content).Take(300))
            {
                var file = System.IO.Path.Combine(content, relative);
                try
                {
                    var doc = SafeXml.Load(file);
                    var links = doc.SelectNodes("//*[local-name()='head']/*[local-name()='link']").OfType<XmlElement>().Where(IsStylesheet).ToList();
                    total++;
                    var sheet = links.Select(l => SafePath.Resolve(project, System.IO.Path.GetDirectoryName(file), l.GetAttribute("href").Split('#')[0])).FirstOrDefault(p => p != null && File.Exists(p));
                    if (sheet == null) { none++; continue; }
                    int n;
                    counts.TryGetValue(sheet, out n);
                    counts[sheet] = n + 1;
                }
                catch (Exception ex) { Diagnostics.Log("template stylesheet: " + ex.GetType().Name); }
            }
            if (counts.Count == 0 || none * 2 > total) return null;
            return counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.OrdinalIgnoreCase).First().Key;
        }

        /// <summary>
        /// Corrects the links copied from a template for the new folder and takes out those that lead outside the project
        /// or to a network path, saying what it did in <paramref name="notes"/>. A template from outside the project (one
        /// of Flare's) is read from the new topic's folder, and its links to files that aren't there are taken out too.
        /// </summary>
        private static XmlDocument Relink(Template template, XmlDocument doc, string target, string project, TemplateLinks notes)
        {
            var inProject = SafePath.IsInside(template.Path, project);
            var source = XmlSource.Parse(new UTF8Encoding(false).GetBytes(Write(doc)), target);
            var links = TopicLinks.Rebase(new ProjectFolder(project), source, inProject ? template.Path : target);
            foreach (var link in links.Outside)
                (link.Kind == OutsideKind.NetworkPath ? notes.Network : link.Kind == OutsideKind.OutsideProject ? notes.Outside : notes.ProtocolRelative).Add(link.Value);
            notes.Uncorrected.AddRange(links.NotHandled.Select(l => l.Value));
            var gone = links.Outside.Where(l => l.Kind != OutsideKind.ProtocolRelative).ToList();
            if (!inProject)
            {
                var missing = TopicLinks.Missing(new ProjectFolder(project), source);
                notes.Missing.AddRange(missing.Select(l => l.Value));
                gone.AddRange(missing);
            }
            notes.StyleChanged = gone.Any(l => l.Attribute == "style" || l.Element == "style");
            if (gone.Count > 0) notes.Empty.AddRange(TopicLinks.Drop(source, gone));
            return SafeXml.LoadXml(Encoding.UTF8.GetString(source.ToBytes()).TrimStart('\uFEFF'));
        }

        private static string Relative(string folder, string file)
        {
            var from = new Uri(folder.TrimEnd('\\') + "\\");
            return Uri.UnescapeDataString(from.MakeRelativeUri(new Uri(file)).ToString());
        }

        // ---- writing -----------------------------------------------------------------------------

        private static readonly string[] Containers = { "html", "head", "body", "ul", "ol", "table", "thead", "tbody", "tr" };

        /// <summary>
        /// The document as Flare lays a topic out: block containers indented, everything else on one line, so no space is
        /// added inside a sentence. The result is parsed again before it is returned.
        /// </summary>
        public static string Write(XmlDocument doc)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n");
            var defaultNs = doc.DocumentElement.GetAttribute("xmlns");
            foreach (XmlNode node in doc.ChildNodes)
            {
                var root = node as XmlElement;
                if (root != null) Write(sb, root, 0, defaultNs);
                else if (node.NodeType != XmlNodeType.XmlDeclaration && node.NodeType != XmlNodeType.Whitespace) sb.Append(node.OuterXml).Append("\r\n");
            }
            var xml = sb.ToString();
            SafeXml.LoadXml(xml);
            return xml;
        }

        private static void Write(StringBuilder sb, XmlElement e, int depth, string defaultNs)
        {
            var indent = new string(' ', depth * 4);
            var children = e.ChildNodes.Cast<XmlNode>().Where(n => n.NodeType != XmlNodeType.Whitespace && n.NodeType != XmlNodeType.SignificantWhitespace).ToList();
            var mixed = e.ChildNodes.Cast<XmlNode>().Any(n => (n.NodeType == XmlNodeType.Text || n.NodeType == XmlNodeType.CDATA) && n.Value.Trim().Length > 0);
            if (!Containers.Contains(e.LocalName) || mixed || children.Count == 0)
            {
                var one = e.OuterXml;
                // The root already declares these.
                if (depth > 0) one = one.Replace(" xmlns:MadCap=\"" + BlockSelector.MadCapNs + "\"", "");
                if (depth > 0 && defaultNs.Length > 0) one = one.Replace(" xmlns=\"" + defaultNs + "\"", "");
                sb.Append(indent).Append(one).Append("\r\n");
                return;
            }
            sb.Append(indent).Append('<').Append(e.Name);
            foreach (XmlAttribute a in e.Attributes)
                sb.Append(' ').Append(a.Name).Append("=\"").Append(Escape(a.Value)).Append('"');
            sb.Append(">\r\n");
            foreach (var c in children)
            {
                if (c is XmlElement) Write(sb, (XmlElement)c, depth + 1, defaultNs);
                else sb.Append(indent).Append("    ").Append(c.OuterXml).Append("\r\n");
            }
            sb.Append(indent).Append("</").Append(e.Name).Append(">\r\n");
        }

        private static string Escape(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace("\"", "&quot;");
        }
    }
}

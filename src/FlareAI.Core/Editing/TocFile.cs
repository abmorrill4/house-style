using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>One entry of a TOC or browse sequence.</summary>
    public sealed class TocEntry
    {
        internal TocEntry() { Children = new List<TocEntry>(); }

        /// <summary>The label as the file has it, variables unresolved.</summary>
        public string Title { get; internal set; }
        /// <summary>The link as the file has it; null for a book without one.</summary>
        public string Link { get; internal set; }
        /// <summary>The condition tags on the entry; null without any.</summary>
        public string Conditions { get; internal set; }
        /// <summary>The full path of the project file the link leads to; null for none, or one outside the project.</summary>
        public string Target { get; internal set; }
        public string Bookmark { get; internal set; }
        /// <summary>True when the entry pulls in another TOC or browse sequence.</summary>
        public bool IsLinkedToc
        {
            get
            {
                var ext = Target == null ? "" : Path.GetExtension(Target);
                return ext.Equals(".fltoc", StringComparison.OrdinalIgnoreCase) || ext.Equals(".flbrs", StringComparison.OrdinalIgnoreCase);
            }
        }
        public TocEntry Parent { get; internal set; }
        public IList<TocEntry> Children { get; private set; }
        internal XmlSourceElement Element { get; set; }
    }

    /// <summary>An entry to add.</summary>
    public sealed class NewTocEntry
    {
        /// <summary>The label; the topic's own title when null.</summary>
        public string Title;
        /// <summary>The full path of the topic.</summary>
        public string Target;
        public string Bookmark;
        /// <summary>Condition tags, as <see cref="TocEntry.Conditions"/> gives them.</summary>
        public string Conditions;
    }

    /// <summary>
    /// A TOC (.fltoc) or browse sequence (.flbrs), which share a format. Entries are added and removed as text, so the
    /// rest of the file stays as it was. Links are moved with <see cref="TopicLinks"/>, into the same sources.
    /// </summary>
    public sealed class TocFile
    {
        public const string LinkedTitle = "[%=System.LinkedTitle%]";
        public const string ConditionsUnder = "A TOC entry with a condition has entries under it with their own conditions.";

        private readonly XmlSource _source;
        private readonly ProjectFolder _folder;

        private TocFile(ProjectFolder folder, XmlSource source)
        {
            _folder = folder;
            _source = source;
            Entries = new List<TocEntry>();
            Read(source.Root, null, Entries);
        }

        public string FilePath { get { return _source.Path; } }
        /// <summary>The top level entries. <see cref="Remove"/> takes entries out of it.</summary>
        public IList<TocEntry> Entries { get; private set; }

        public static TocFile Read(ProjectSources sources, string path)
        {
            var source = sources.Get(path);
            if (source.Root.Name != "CatapultToc") throw new XmlException("This file isn't a TOC.");
            return new TocFile(sources.Folder, source);
        }

        /// <summary>The project's TOCs, or its browse sequences, by full path.</summary>
        public static List<string> Files(ProjectFolder folder, bool browseSequences = false)
        {
            var extension = browseSequences ? ".flbrs" : ".fltoc";
            var project = Path.Combine(folder.Root, "Project");
            if (folder.TryRequire(project) == null || !Directory.Exists(project)) return new List<string>();
            return folder.Files(project, f => Path.GetExtension(f).Equals(extension, StringComparison.OrdinalIgnoreCase), null, null);
        }

        /// <summary>Every entry, parents before their children.</summary>
        public IEnumerable<TocEntry> All()
        {
            var stack = new Stack<TocEntry>(Entries.Reverse());
            while (stack.Count > 0)
            {
                var entry = stack.Pop();
                yield return entry;
                foreach (var child in entry.Children.Reverse()) stack.Push(child);
            }
        }

        private void Read(XmlSourceElement parent, TocEntry owner, IList<TocEntry> into)
        {
            foreach (var element in parent.Children.Where(c => c.Name == "TocEntry"))
            {
                var entry = new TocEntry
                {
                    Element = element, Parent = owner, Title = element.Value("Title"), Link = element.Value("Link"),
                    Conditions = element.Value("conditions") ?? element.Value("MadCap:conditions")
                };
                Resolve(entry);
                Read(element, entry, entry.Children);
                into.Add(entry);
            }
        }

        private void Resolve(TocEntry entry)
        {
            var link = entry.Link;
            if (string.IsNullOrEmpty(link) || link.IndexOf(':') >= 0 || SafePath.IsNetworkPath(link)) return;
            var hash = link.IndexOf('#');
            if (hash >= 0) entry.Bookmark = link.Substring(hash + 1);
            var path = (hash < 0 ? link : link.Substring(0, hash)).Replace('/', '\\');
            if (path.Length == 0) return;
            foreach (var candidate in path.IndexOf('%') < 0 ? new[] { path } : new[] { path, Uri.UnescapeDataString(path) })
            {
                if (candidate.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
                var full = _folder.TryRequire(candidate.StartsWith("\\")
                    ? Path.Combine(_folder.Root, candidate.TrimStart('\\'))
                    : Path.Combine(Path.GetDirectoryName(FilePath), candidate));
                if (full == null) continue;
                entry.Target = full;
                if (File.Exists(full)) return;
            }
        }

        // ---- changes -----------------------------------------------------------------------------

        /// <summary>Adds entries at the end of <paramref name="parent"/>, or of the TOC when it is null.</summary>
        public void AddUnder(TocEntry parent, IList<NewTocEntry> entries)
        {
            if (entries.Count == 0) return;
            var element = parent == null ? _source.Root : parent.Element;
            var nl = _source.NewLine;
            var indent = Indent(element);
            var first = element.Children.FirstOrDefault(c => c.Name == "TocEntry");
            var inner = first != null ? Indent(first) : indent + (indent.StartsWith("\t") ? "\t" : "    ");
            var lines = string.Join(nl, entries.Select(e => inner + Tag(e)).ToArray());
            if (element.IsEmpty)
            {
                // "<TocEntry … />" opens up. Only what follows the last attribute is replaced.
                var last = element.Attributes.LastOrDefault();
                var from = last != null ? last.ValueStart + last.ValueLength + 1 : element.NameEnd;
                _source.Replace(from, element.End - from, ">" + nl + lines + nl + indent + "</" + element.Name + ">");
                return;
            }
            var line = LineStart(element.InnerEnd);
            if (_source.Text.Substring(line, element.InnerEnd - line).Trim().Length == 0) _source.Replace(line, 0, lines + nl);
            else _source.Replace(element.InnerEnd, 0, nl + lines + nl + indent);
        }

        /// <summary>Adds entries after <paramref name="entry"/>, beside it.</summary>
        public void AddAfter(TocEntry entry, IList<NewTocEntry> entries)
        {
            var indent = Indent(entry.Element);
            foreach (var e in entries) _source.Replace(entry.Element.End, 0, _source.NewLine + indent + Tag(e));
        }

        /// <summary>
        /// Takes an entry out. Its children move up to its place, and take its condition when they have none. When both
        /// have one, nothing changes and a <see cref="ChangeNotMadeException"/> is thrown, because no one attribute can say both.
        /// </summary>
        public void Remove(TocEntry entry)
        {
            var element = entry.Element;
            var siblings = entry.Parent == null ? Entries : entry.Parent.Children;
            var at = siblings.IndexOf(entry);
            if (at < 0) return;   // already taken out
            if (entry.Children.Count == 0)
            {
                Cut(element.Start, element.End);
                siblings.RemoveAt(at);
                return;
            }
            if (entry.Conditions != null)
            {
                if (entry.Children.Any(c => c.Conditions != null)) throw new ChangeNotMadeException(ConditionsUnder);
                var name = element.Attribute("conditions") != null ? "conditions" : "MadCap:conditions";
                foreach (var child in entry.Children)
                {
                    _source.Replace(child.Element.NameEnd, 0, " " + name + "=\"" + XmlSource.EscapeAttribute(entry.Conditions, '"') + "\"");
                    child.Conditions = entry.Conditions;
                }
            }
            Cut(element.Start, element.InnerStart);
            Cut(element.InnerEnd, element.End);
            siblings.RemoveAt(at);
            foreach (var child in entry.Children)
            {
                child.Parent = entry.Parent;
                siblings.Insert(at++, child);
            }
        }

        // With its line, when nothing else is on it.
        private void Cut(int start, int end)
        {
            var text = _source.Text;
            var line = LineStart(start);
            var after = end;
            while (after < text.Length && (text[after] == ' ' || text[after] == '\t' || text[after] == '\r')) after++;
            if (text.Substring(line, start - line).Trim().Length == 0 && after < text.Length && text[after] == '\n')
            {
                start = line;
                end = after + 1;
            }
            _source.Remove(start, end - start);
        }

        private int LineStart(int at)
        {
            return at == 0 ? 0 : _source.Text.LastIndexOf('\n', at - 1) + 1;
        }

        private string Indent(XmlSourceElement e)
        {
            var line = LineStart(e.Start);
            var before = _source.Text.Substring(line, e.Start - line);
            return before.Trim().Length == 0 ? before : "";
        }

        private string Tag(NewTocEntry entry)
        {
            // Spaces as %20, as the TOCs that ship with Flare have them, so that "#" in a file name isn't read as a bookmark.
            var path = _folder.Relative(_folder.Require(entry.Target)).Replace('\\', '/').Replace("%", "%25").Replace("#", "%23").Replace(" ", "%20");
            var link = "/" + path + (entry.Bookmark == null ? "" : "#" + entry.Bookmark);
            var sb = new StringBuilder("<TocEntry Title=\"").Append(XmlSource.EscapeAttribute(entry.Title ?? LinkedTitle, '"'))
                .Append("\" Link=\"").Append(XmlSource.EscapeAttribute(link, '"')).Append('"');
            if (entry.Conditions != null) sb.Append(" conditions=\"").Append(XmlSource.EscapeAttribute(entry.Conditions, '"')).Append('"');
            return sb.Append(" />").ToString();
        }

        // ---- labels ------------------------------------------------------------------------------

        /// <summary>
        /// The label as Flare shows it: the topic's title or first heading for Flare's linked variables, and the project's
        /// values for its own. The file name when nothing gives a label.
        /// </summary>
        public static string Label(ProjectSources sources, TocEntry entry)
        {
            var label = Regex.Replace(entry.Title ?? "", @"\[%=([^%\]]+)%\]", m =>
            {
                var name = m.Groups[1].Value;
                if (name == "System.LinkedTitle") return Title(sources, entry, true) ?? "";
                if (name == "System.LinkedHeader") return Title(sources, entry, false) ?? "";
                return sources.VariableValue(name) ?? name;
            }).Trim();
            if (label.Length > 0) return label;
            return entry.Target != null ? Path.GetFileNameWithoutExtension(entry.Target) : entry.Link ?? "";
        }

        private static string Title(ProjectSources sources, TocEntry entry, bool preferTitle)
        {
            if (entry.Target == null || entry.IsLinkedToc || !File.Exists(entry.Target)) return null;
            try
            {
                var source = sources.Get(entry.Target);
                var title = source.Elements.FirstOrDefault(e => e.Name == "title" && e.Parent != null && e.Parent.Name == "head");
                var heading = source.Elements.FirstOrDefault(e => Regex.IsMatch(e.Name, "^h[1-6]$"));
                var first = preferTitle ? title ?? heading : heading ?? title;
                if (first == null || first.IsEmpty) return null;
                var doc = SafeXml.LoadXml("<x xmlns:MadCap=\"" + BlockSelector.MadCapNs + "\">" + source.Text.Substring(first.InnerStart, first.InnerEnd - first.InnerStart) + "</x>");
                var text = Regex.Replace(doc.DocumentElement.InnerText, @"\s+", " ").Trim();
                return text.Length == 0 ? null : text;
            }
            catch (Exception ex) when (ex is XmlException || ex is IOException || ex is UnauthorizedAccessException || ex is ChangeNotMadeException)
            {
                Diagnostics.Log("TOC label: " + ex.GetType().Name);
                return null;
            }
        }
    }
}

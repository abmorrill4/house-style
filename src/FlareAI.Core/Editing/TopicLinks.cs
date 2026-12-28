using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Editing
{
    /// <summary>One link to move: every link to <see cref="From"/>, or only those to one of its bookmarks.</summary>
    public sealed class LinkMove
    {
        public LinkMove(string from, string to) : this(from, null, to, null) { }

        public LinkMove(string from, string bookmark, string to, string toBookmark)
        {
            From = Path.GetFullPath(from);
            Bookmark = string.IsNullOrEmpty(bookmark) ? null : bookmark;
            To = Path.GetFullPath(to);
            ToBookmark = string.IsNullOrEmpty(toBookmark) ? null : toBookmark;
        }

        public string From { get; private set; }
        /// <summary>Null for every link to the file, whose own bookmark is then kept.</summary>
        public string Bookmark { get; private set; }
        public string To { get; private set; }
        /// <summary>With <see cref="Bookmark"/>, the bookmark in <see cref="To"/>; null for the top of it.</summary>
        public string ToBookmark { get; private set; }
    }

    /// <summary>Why a link is in <see cref="LinkChanges.Outside"/>.</summary>
    public enum OutsideKind
    {
        /// <summary>A UNC path, a file: address on another computer or a device path.</summary>
        NetworkPath,
        /// <summary>A path on this computer that leads out of the project.</summary>
        OutsideProject,
        /// <summary>
        /// An address such as "//fonts.example.com/a.css". In published output this is usually a legitimate web resource,
        /// but opened from disk it can be taken for a network path.
        /// </summary>
        ProtocolRelative
    }

    /// <summary>An element that stays after <see cref="TopicLinks.Drop(XmlSource, IList{TopicLink})"/> with nothing to load.</summary>
    public sealed class LeftEmpty
    {
        public string File { get; internal set; }
        public string Element { get; internal set; }
        /// <summary>Its alt text or the words inside it; empty when it has neither.</summary>
        public string Text { get; internal set; }
    }

    /// <summary>A link found in a project file.</summary>
    public sealed class TopicLink
    {
        public string File { get; internal set; }
        /// <summary>Null for a link in a style sheet or a file that isn't XML.</summary>
        public string Element { get; internal set; }
        /// <summary>Null when the link isn't in an attribute.</summary>
        public string Attribute { get; internal set; }
        /// <summary>The link as the file has it; null when only the file's name was seen in it.</summary>
        public string Value { get; internal set; }
        /// <summary>The full path of the file it leads to.</summary>
        public string Target { get; internal set; }
        public string Bookmark { get; internal set; }
        /// <summary>False for a link in a form House Style doesn't rewrite. It is only reported.</summary>
        public bool Handled { get; internal set; }
        /// <summary>Null unless the link is one of <see cref="LinkChanges.Outside"/>.</summary>
        public OutsideKind? Kind { get; internal set; }

        // Where the link starts in the file's text, for Drop; -1 when only the file's name was seen.
        internal int At = -1;
    }

    /// <summary>What a repoint did. A caller refuses or warns when <see cref="NotHandled"/> isn't empty.</summary>
    public sealed class LinkChanges
    {
        internal LinkChanges()
        {
            Changed = new List<TopicLink>();
            NotHandled = new List<TopicLink>();
            Outside = new List<TopicLink>();
        }

        /// <summary>The links that were rewritten, as they were.</summary>
        public IList<TopicLink> Changed { get; private set; }
        /// <summary>Found but not handled: these still say what they said.</summary>
        public IList<TopicLink> NotHandled { get; private set; }
        /// <summary>
        /// Links that lead outside the project or to a network path, each with its <see cref="TopicLink.Kind"/>; the caller
        /// decides which to drop. Web and mail addresses, data: and bookmarks aren't among them. They still say what they said;
        /// <see cref="TopicLinks.Drop"/> takes one out. <see cref="TopicLink.Value"/> is the one address, also from a url()
        /// or a list, and <see cref="TopicLink.Target"/> is null.
        /// </summary>
        public IList<TopicLink> Outside { get; private set; }
    }

    /// <summary>
    /// Finds and moves links across a project. Only the attributes in <see cref="IsLink"/>, url() in styles and style
    /// sheets, and @import are rewritten. Anything else that names a file asked about is reported and left as it is.
    /// </summary>
    public static class TopicLinks
    {
        // Text for the reader, which may name a file without linking to it.
        private static readonly string[] Prose = { "title", "Title", "alt", "Comment", "comment" };

        // The links of a topic's and Flare's own markup, by element. From MadCapSchema.xsd, the files that ship with Flare
        // and the corpus. data-mc-skin is a link on any element.
        private static readonly Dictionary<string, string[]> Links = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "a", new[] { "href" } }, { "area", new[] { "href" } }, { "link", new[] { "href" } },
            { "img", new[] { "src", "srcset" } }, { "script", new[] { "src" } }, { "iframe", new[] { "src" } },
            { "frame", new[] { "src" } }, { "embed", new[] { "src" } }, { "audio", new[] { "src" } },
            { "video", new[] { "src", "poster" } }, { "source", new[] { "src", "srcset" } }, { "track", new[] { "src" } },
            { "input", new[] { "src" } }, { "object", new[] { "data" } }, { "body", new[] { "background" } },
            { "table", new[] { "background" } }, { "tr", new[] { "background" } }, { "td", new[] { "background" } },
            { "th", new[] { "background" } },
            { "MadCap:xref", new[] { "href" } }, { "MadCap:snippetBlock", new[] { "src" } },
            { "MadCap:snippetText", new[] { "src" } }, { "MadCap:relatedTopic", new[] { "src", "href" } },
            { "TocEntry", new[] { "Link", "PageLayout", "Skin" } },
            { "Map", new[] { "Link" } }, { "MicroContentResponse", new[] { "href" } },
            { "CatapultProject", new[] { "MasterToc", "MasterStylesheet", "MasterPageLayout", "BrandingStylesheet" } },
            { "CatapultTarget", new[] { "MasterToc", "StartTopic", "DefaultUrl", "MasterPage", "MasterPageLayout", "Skin",
                                        "TopicToolbarSkin", "ELearningToolbarSkin", "GlossaryMasterPage", "MasterStylesheet",
                                        "BrandingStylesheet" } }
        };

        internal static bool IsLink(string element, string attribute)
        {
            string[] names;
            return attribute == "data-mc-skin" || Links.TryGetValue(element, out names) && Array.IndexOf(names, attribute) >= 0;
        }

        // The only attributes where "#name" alone is a link.
        private static readonly string[] BookmarkOnly = { "href", "src", "Link" };

        // Quoted strings in a script or an event attribute. A path in one is only reported.
        private static readonly Regex Quoted = new Regex("\"(?<v>[^\"\\r\\n]+)\"|'(?<v>[^'\\r\\n]+)'|`(?<v>[^`\\r\\n]+)`", RegexOptions.CultureInvariant);
        private static readonly Regex CssEscape = new Regex(@"\\(?:(?<h>[0-9A-Fa-f]{1,6})[ \t\r\n]?|(?<c>.))", RegexOptions.CultureInvariant);
        private static readonly Regex Candidate = new Regex(@"(?:^|,)\s*(?<u>[^\s,][^\s]*?)(?=\s|,|$)", RegexOptions.CultureInvariant);
        private static readonly Regex Variable = new Regex(@"\[%=[^\]]*%\]", RegexOptions.CultureInvariant);

        // One place a link can be written: a value, with where each of its characters is in the file.
        private sealed class Slot
        {
            public XmlSourceElement Element;
            public XmlSourceAttribute Text;
            public string Attribute;
            public int Start, End;      // the link within Text.Value
            public bool Link, Css;      // Link: one of the forms House Style rewrites
            public char CssQuote;
        }

        private sealed class Part
        {
            public Slot Slot;
            public int PathLength;
            public string Path, Bookmark, Target;
            public bool Handled;
            public string Value { get { return Slot.Text.Value.Substring(Slot.Start, Slot.End - Slot.Start); } }
        }

        /// <summary>Every link to <paramref name="target"/>, or only to one bookmark in it.</summary>
        public static List<TopicLink> Find(ProjectSources sources, string target, string bookmark = null)
        {
            var full = System.IO.Path.GetFullPath(target);
            var found = new List<TopicLink>();
            var names = new[] { System.IO.Path.GetFileName(full) };
            foreach (var source in sources.All())
                foreach (var part in Parts(sources.Folder, source, source.Path, names, p => Same(p, full)))
                    if (bookmark == null || bookmark == part.Bookmark) found.Add(Describe(source, part));
            found.AddRange(Mentions(sources, new[] { full }));
            return found;
        }

        /// <summary>
        /// Points every link the moves cover somewhere else, as edits in <paramref name="sources"/>. A move of one bookmark
        /// wins over a move of its whole file.
        /// </summary>
        public static LinkChanges Repoint(ProjectSources sources, IList<LinkMove> moves)
        {
            var result = new LinkChanges();
            var from = new HashSet<string>(moves.Select(m => m.From), StringComparer.OrdinalIgnoreCase);
            var names = from.Select(System.IO.Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var source in sources.All())
                foreach (var part in Parts(sources.Folder, source, source.Path, names, from.Contains))
                {
                    var move = moves.FirstOrDefault(m => Same(m.From, part.Target) && m.Bookmark != null && m.Bookmark == part.Bookmark)
                               ?? moves.FirstOrDefault(m => Same(m.From, part.Target) && m.Bookmark == null);
                    // "#name" travels with its file.
                    if (move == null || part.Path.Length == 0 && move.Bookmark == null) continue;
                    var link = Describe(source, part);
                    if (!part.Handled) result.NotHandled.Add(link);
                    else if (Rewrite(sources.Folder, source, part, move)) result.Changed.Add(link);
                }
            foreach (var source in sources.All())
                foreach (var link in sources.OutsideLinks(source, () => Outside(sources.Folder, source, source.Path, sources.Inside)))
                    result.Outside.Add(link);
            var whole = moves.Where(m => m.Bookmark == null && !Same(m.From, m.To)).Select(m => m.From).ToArray();
            foreach (var link in Mentions(sources, whole)) result.NotHandled.Add(link);
            return result;
        }

        /// <summary>
        /// For text that moved from <paramref name="oldPath"/> to the path <paramref name="source"/> has now. Relative links
        /// are corrected for the new folder. A bookmark written alone that stayed behind is pointed at the old file, and a
        /// link to the old file's bookmark that came along is pointed at this one. Text that stayed and links to a bookmark
        /// that moved is <see cref="Repoint"/>'s work.
        /// </summary>
        public static LinkChanges Rebase(ProjectFolder folder, XmlSource source, string oldPath)
        {
            var result = new LinkChanges();
            var old = System.IO.Path.GetFullPath(oldPath);
            var here = System.IO.Path.GetDirectoryName(source.Path);
            var sameFolder = Same(System.IO.Path.GetDirectoryName(old), here);
            foreach (var link in Outside(folder, source, old, p => SafePath.IsInside(p, folder.Root))) result.Outside.Add(link);
            var moved = Bookmarks(source);
            HashSet<string> stayed = null;
            foreach (var slot in Slots(source))
                foreach (var part in Read(folder, old, slot, null, p => true))
                {
                    var itself = Same(part.Target, old);
                    var came = part.Bookmark != null && moved.Contains(part.Bookmark);
                    string path = null, tail = null;
                    if (part.Path.Length == 0)
                    {
                        if (came || Same(old, source.Path)) continue;
                        if (stayed == null) stayed = BookmarksOf(folder, old);
                        if (!stayed.Contains(part.Bookmark)) continue;   // a broken link stays as it is
                        if (!part.Handled)
                        {
                            result.NotHandled.Add(Describe(source, part));
                            continue;
                        }
                        path = Encode(Relative(here, old), "", slot.Attribute);
                    }
                    else if (part.Handled && itself && came)
                    {
                        path = "";
                    }
                    else
                    {
                        if (sameFolder || part.Path[0] == '/' || part.Path[0] == '\\') continue;
                        var relative = Encode(Separators(Relative(here, part.Target), part.Path), part.Path, slot.Attribute);
                        if (!part.Handled)
                        {
                            // Only worth reporting when the value does name a file from where it was.
                            if (folder.FileExists(part.Target)) result.NotHandled.Add(Describe(source, part));
                            continue;
                        }
                        path = relative;
                    }
                    if (path == part.Path) continue;
                    var link = Describe(source, part);
                    Write(source, part, path, tail);
                    result.Changed.Add(link);
                }
            if (!sameFolder)
                foreach (var slot in Slots(source).Where(s => s.Link))
                {
                    var value = slot.Text.Value.Substring(slot.Start, slot.End - slot.Start);
                    if (value.Contains("[%=") && value.IndexOf(':') < 0 && value[0] != '/')
                        result.NotHandled.Add(new TopicLink { File = source.Path, Element = Name(slot), Attribute = slot.Attribute, Value = value, At = slot.Text.Position(slot.Start) });
                }
            return result;
        }

        /// <summary>A link from one file to another, as a topic writes it: relative, with "/" and spaces as %20.</summary>
        public static string LinkTo(string fromFile, string target, string bookmark = null)
        {
            var path = Encode(Relative(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(fromFile)), System.IO.Path.GetFullPath(target)), "", "href");
            return bookmark == null ? path : path + "#" + bookmark;
        }

        private static string Name(Slot slot) { return slot.Element == null ? null : slot.Element.Name; }

        private static TopicLink Describe(XmlSource source, Part part)
        {
            return new TopicLink
            {
                File = source.Path, Element = Name(part.Slot), Attribute = part.Slot.Attribute, Value = part.Value,
                Target = part.Target, Bookmark = part.Bookmark, Handled = part.Handled,
                At = part.Slot.Text.Position(part.Slot.Start)
            };
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static HashSet<string> Bookmarks(XmlSource source)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in source.Elements)
            {
                var id = e.Value("id");
                if (id != null) names.Add(id);
                var name = e.Name == "a" ? e.Value("name") : null;
                if (name != null) names.Add(name);
            }
            return names;
        }

        private static HashSet<string> BookmarksOf(ProjectFolder folder, string file)
        {
            if (!folder.FileExists(file)) return new HashSet<string>();
            try { return Bookmarks(XmlSource.Read(file)); }
            catch (Exception ex) when (ex is System.Xml.XmlException || ex is IOException || ex is UnauthorizedAccessException)
            {
                Diagnostics.Log("bookmarks: " + ex.GetType().Name);
                return new HashSet<string>();
            }
        }

        // ---- where links are ----------------------------------------------------------------------

        private static IEnumerable<Slot> Slots(XmlSource source)
        {
            if (source.IsPlainText)
            {
                var text = new XmlSourceAttribute(null, source.Text, 0, '\0', false);
                foreach (var slot in Css(null, text, null)) yield return slot;
                yield break;
            }
            var notTopic = !IsTopicFile(source.Path);
            foreach (var element in source.Elements)
            {
                foreach (var attribute in element.Attributes)
                {
                    if (Prose.Contains(attribute.Name) || attribute.Name.StartsWith("xmlns", StringComparison.Ordinal)) continue;
                    if (attribute.Name.StartsWith("on", StringComparison.Ordinal))
                    {
                        foreach (var slot in Script(element, attribute, attribute.Name)) yield return slot;
                        continue;
                    }
                    if (attribute.Name == "style")
                    {
                        foreach (var slot in Css(element, attribute, "style")) yield return slot;
                        continue;
                    }
                    var link = IsLink(element.Name, attribute.Name);
                    var value = attribute.Value;
                    if (link && attribute.Name == "srcset")
                    {
                        foreach (Match m in Candidate.Matches(value))
                            yield return new Slot { Element = element, Text = attribute, Attribute = attribute.Name, Start = m.Groups["u"].Index, End = m.Groups["u"].Index + m.Groups["u"].Length, Link = true };
                        continue;
                    }
                    // "a.htm||b.htm" is two links; "|" can't be in a file name.
                    for (var start = 0; start < value.Length;)
                    {
                        var end = value.IndexOf('|', start);
                        if (end < 0) end = value.Length;
                        // What Flare does with space around a link isn't known, so such a link is only reported.
                        int from = start, to = end;
                        while (from < to && char.IsWhiteSpace(value[from])) from++;
                        while (to > from && char.IsWhiteSpace(value[to - 1])) to--;
                        if (to > from) yield return new Slot { Element = element, Text = attribute, Attribute = attribute.Name, Start = from, End = to, Link = link && from == start && to == end };
                        start = end + 1;
                    }
                }
                if (element.IsEmpty || element.Children.Count > 0 || element.InnerEnd <= element.InnerStart) continue;
                var style = element.Name == "style";
                var script = element.Name == "script";
                if (!style && !script && !notTopic) continue;
                var inner = new XmlSourceAttribute(null, source.Text.Substring(element.InnerStart, element.InnerEnd - element.InnerStart), element.InnerStart, '\0');
                if (style)
                    foreach (var slot in Css(element, inner, null)) yield return slot;
                else if (script)
                    foreach (var slot in Script(element, inner, null)) yield return slot;
                else if (inner.Value.Trim().Length > 0)
                    yield return new Slot { Element = element, Text = inner, Start = 0, End = inner.Value.Length };
            }
        }

        private static IEnumerable<Slot> Script(XmlSourceElement element, XmlSourceAttribute text, string attribute)
        {
            foreach (Match m in Quoted.Matches(text.Value))
            {
                var g = m.Groups["v"];
                yield return new Slot { Element = element, Text = text, Attribute = attribute, Start = g.Index, End = g.Index + g.Length };
            }
        }

        // The paths of url() and @import, read the way CSS is: what is in a string or a comment is neither.
        private static IEnumerable<Slot> Css(XmlSourceElement element, XmlSourceAttribute text, string attribute)
        {
            var css = text.Value;
            var import = false;
            var images = 0;   // how deep in image-set(), whose strings are addresses
            for (var i = 0; i < css.Length;)
            {
                var c = css[i];
                if (c == '/' && i + 1 < css.Length && css[i + 1] == '*')
                {
                    var close = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = close < 0 ? css.Length : close + 2;
                    continue;
                }
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '"' || c == '\'')
                {
                    var end = StringEnd(css, i);
                    if ((import || images == 1) && end > i + 1) yield return CssSlot(element, text, attribute, i + 1, end, c);
                    import = false;
                    i = end + 1;
                    continue;
                }
                if (At(css, i, "@import")) { import = true; i += 7; continue; }
                if (At(css, i, "image-set(")) { images = 1; i += 10; continue; }
                if (At(css, i, "url(") && (i == 0 || !IsName(css[i - 1])))
                {
                    var from = i + 4;
                    while (from < css.Length && char.IsWhiteSpace(css[from])) from++;
                    var quote = from < css.Length && (css[from] == '"' || css[from] == '\'') ? css[from] : '\0';
                    int to;
                    if (quote != '\0') { from++; to = StringEnd(css, from - 1); i = to + 1; }
                    else
                    {
                        to = css.IndexOf(')', from);
                        if (to < 0) to = css.Length;
                        i = to + 1;
                        while (to > from && char.IsWhiteSpace(css[to - 1])) to--;
                    }
                    if (to > from) yield return CssSlot(element, text, attribute, from, to, quote);
                    import = false;
                    continue;
                }
                if (images > 0 && c == '(') images++;
                else if (images > 0 && c == ')') images--;
                import = false;
                i += c == '\\' ? 2 : 1;
            }
        }

        // The closing quote, or where an unclosed string stops: the end of its line.
        private static int StringEnd(string css, int open)
        {
            for (var i = open + 1; i < css.Length; i++)
            {
                if (css[i] == '\\') i++;
                else if (css[i] == css[open] || css[i] == '\n') return i;
            }
            return css.Length;
        }

        private static bool At(string css, int i, string word)
        {
            return string.Compare(css, i, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;
        }

        private static bool IsName(char c) { return char.IsLetterOrDigit(c) || c == '-' || c == '_'; }

        private static Slot CssSlot(XmlSourceElement element, XmlSourceAttribute text, string attribute, int from, int to, char quote)
        {
            // A quoted path with space around it is as unknown as such a link in an attribute.
            var start = from;
            var end = to;
            while (start < end && char.IsWhiteSpace(text.Value[start])) start++;
            while (end > start && char.IsWhiteSpace(text.Value[end - 1])) end--;
            if (end == start) { start = from; end = to; }
            return new Slot { Element = element, Text = text, Attribute = attribute, Start = start, End = end, Link = start == from && end == to, Css = true, CssQuote = quote };
        }

        private static bool IsTopicFile(string path)
        {
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return ext == ".htm" || ext == ".html" || ext == ".flsnp" || ext == ".flmsp";
        }

        // The links of a file whose targets are wanted. With names, a path that doesn't hold one of them is passed over
        // before it is worked out, which keeps a large project quick.
        private static IEnumerable<Part> Parts(ProjectFolder folder, XmlSource source, string from, string[] names, Func<string, bool> wanted)
        {
            return Slots(source).SelectMany(slot => Read(folder, from, slot, names, wanted));
        }

        // None or one.
        private static IEnumerable<Part> Read(ProjectFolder folder, string from, Slot slot, string[] names, Func<string, bool> wanted)
        {
            var value = slot.Text.Value;
            var start = slot.Start;
            var length = slot.End - start;
            var mark = value.IndexOfAny(new[] { '#', '?' }, start, length);
            var path = value.Substring(start, (mark < 0 ? slot.End : mark) - start);
            var hash = value.IndexOf('#', start, length);
            var bookmark = hash < 0 ? null : Decode(value.Substring(hash + 1, slot.End - hash - 1));
            var part = new Part { Slot = slot, PathLength = path.Length, Path = path, Bookmark = string.IsNullOrEmpty(bookmark) ? null : bookmark, Handled = slot.Link };

            // "[%=" holds a "%", which is not a mark, and a variable's value is not the path.
            var variable = value.IndexOf("[%=", start, length, StringComparison.Ordinal);
            if (variable >= 0)
            {
                var whole = value.Substring(start, length);
                var last = whole.Substring(Math.Max(whole.LastIndexOf('/'), whole.LastIndexOf('\\')) + 1);
                if (names == null) yield break;
                foreach (var name in names)
                {
                    var pattern = "^" + string.Join(".*", Variable.Split(last).Select(Regex.Escape).ToArray()) + "([#?].*)?$";
                    if (!Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase) && !Regex.IsMatch(Uri.EscapeUriString(name), pattern, RegexOptions.IgnoreCase)) continue;
                    var target = WantedNamed(folder, name, wanted);
                    if (target == null) continue;
                    part.Target = target;
                    part.Handled = false;
                    yield return part;
                }
                yield break;
            }

            if (path.Length == 0)
            {
                if (part.Bookmark == null || !BookmarkOnly.Contains(slot.Attribute)) yield break;
                part.Target = from;
                if (wanted(from)) yield return part;
                yield break;
            }
            // What a CSS escape stands for isn't rewritten, only reported.
            if (slot.Css && value.IndexOf('\\', start, length) >= 0 && Target(folder, from, path, wanted) == null)
            {
                var plain = Unescape(value.Substring(start, length)).Split('#', '?')[0];
                var meant = plain.Length == 0 ? null : Target(folder, from, plain, wanted);
                if (meant != null)
                {
                    part.Target = meant;
                    part.Handled = false;
                    yield return part;
                    yield break;
                }
            }
            if (names != null && !Names(path, names) && !(path.IndexOf('%') >= 0 && Names(Decode(path), names))) yield break;
            var found = Target(folder, from, path, wanted);
            if (found == null && !slot.Link)
            {
                // Not one of the known forms: it may be written from the project or its Content folder.
                var root = System.IO.Path.Combine(folder.Root, "x");
                found = Target(folder, root, path, wanted) ?? Target(folder, System.IO.Path.Combine(folder.Root, @"Content\x"), path, wanted);
            }
            if (found == null) yield break;
            part.Target = found;
            yield return part;
        }

        // For a path with variables only the file name can be compared, so the wanted file of that name is looked for.
        private static string WantedNamed(ProjectFolder folder, string name, Func<string, bool> wanted)
        {
            return folder.Files(folder.Root, f => Same(System.IO.Path.GetFileName(f), name), null, null).FirstOrDefault(wanted);
        }

        private static string Target(ProjectFolder folder, string from, string path, Func<string, bool> wanted)
        {
            var literal = Resolve(folder, from, path);
            if (literal != null && wanted(literal) && (path.IndexOf('%') < 0 || folder.FileExists(literal))) return literal;
            if (path.IndexOf('%') < 0) return null;
            var decoded = Resolve(folder, from, Decode(path));
            // A file really named with "%20" is what the link means.
            if (decoded == null || literal != null && folder.FileExists(literal) || !wanted(decoded)) return null;
            return decoded;
        }

        private static string Unescape(string css)
        {
            return CssEscape.Replace(css, m =>
            {
                if (!m.Groups["h"].Success) return m.Groups["c"].Value;
                var code = Convert.ToInt32(m.Groups["h"].Value, 16);
                return code > 0x10FFFF || code >= 0xD800 && code <= 0xDFFF ? "" : char.ConvertFromUtf32(code);
            });
        }

        // Files that aren't read as XML or a style sheet can only be searched for the name.
        private static IEnumerable<TopicLink> Mentions(ProjectSources sources, string[] targets)
        {
            if (targets.Length == 0) yield break;
            foreach (var file in sources.OtherText)
            {
                var text = sources.TextOf(file);
                if (text == null) continue;
                foreach (var target in targets)
                {
                    var name = System.IO.Path.GetFileName(target);
                    if (text.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf(Uri.EscapeUriString(name), StringComparison.OrdinalIgnoreCase) >= 0)
                        yield return new TopicLink { File = file, Target = target };
                }
            }
        }

        private static bool Names(string path, string[] names)
        {
            foreach (var name in names)
                if (path.EndsWith(name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string Decode(string s) { return Uri.UnescapeDataString(s); }

        // Null for an address or anything that leads out of the project. It never looks at the disk.
        private static string Resolve(ProjectFolder folder, string from, string path)
        {
            if (path.IndexOf(':') >= 0 || SafePath.IsNetworkPath(path) || path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0
                || path.IndexOfAny(new[] { '*', '?' }) >= 0) return null;
            var local = path.Replace('/', '\\');
            try
            {
                var full = System.IO.Path.GetFullPath(local[0] == '\\'
                    ? System.IO.Path.Combine(folder.Root, local.TrimStart('\\'))
                    : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(from), local));
                return folder.Holds(full) ? full : null;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (PathTooLongException) { return null; }
        }

        // ---- links that leave the project ---------------------------------------------------------

        private static readonly Regex Scheme = new Regex(@"^[A-Za-z][A-Za-z0-9+.\-]+:", RegexOptions.CultureInvariant);

        // The places a file is loaded or linked from: link attributes, url() and @import. Not strings in a script.
        private static bool IsReference(Slot slot)
        {
            return slot.Css || slot.Element != null && slot.Attribute != null && IsLink(slot.Element.Name, slot.Attribute);
        }

        private static List<TopicLink> Outside(ProjectFolder folder, XmlSource source, string from, Func<string, bool> inside)
        {
            var links = new List<TopicLink>();
            foreach (var slot in Slots(source).Where(IsReference))
            {
                var value = slot.Text.Value.Substring(slot.Start, slot.End - slot.Start);
                var kind = Leaves(folder, from, value.Trim(), inside) ?? (slot.Css ? Leaves(folder, from, Unescape(value).Trim(), inside) : null);
                if (kind == null) continue;
                links.Add(new TopicLink
                {
                    File = source.Path, Element = Name(slot), Attribute = slot.Attribute, Value = value, Handled = slot.Link, Kind = kind,
                    At = slot.Text.Position(slot.Start)
                });
            }
            return links;
        }

        // Null for a link that stays in the project, and for a web or mail address, which leads nowhere on this computer.
        private static OutsideKind? Leaves(ProjectFolder folder, string from, string value, Func<string, bool> inside)
        {
            value = WithoutControls(value);
            // A file: address is told apart by its text alone, however its slashes and letters are written.
            var flat = WithoutControls(Decode(value)).Replace('\\', '/').Trim();
            if (flat.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                return NamesAHost(flat.Substring(5)) ? OutsideKind.NetworkPath : OutsideKind.OutsideProject;
            if (Scheme.IsMatch(value)) return null;
            var network = SafePath.IsNetworkPath(value);
            var mark = network ? -1 : value.IndexOfAny(new[] { '#', '?' });
            var path = Variable.Replace(mark < 0 ? value : value.Substring(0, mark), "x");
            if (path.Length == 0) return null;
            var kind = PathLeaves(folder, from, path, inside);
            if (kind != null || path.IndexOf('%') < 0) return kind;
            // "//" written with escapes is no web address.
            kind = PathLeaves(folder, from, Decode(path), inside);
            return kind == OutsideKind.ProtocolRelative ? OutsideKind.NetworkPath : kind;
        }

        private static string WithoutControls(string s)
        {
            return s.Any(char.IsControl) ? new string(s.Where(c => !char.IsControl(c)).ToArray()) : s;
        }

        // What follows "file:", with forward slashes. A drive letter or localhost is this computer.
        private static bool NamesAHost(string rest)
        {
            var path = rest.TrimStart('/');
            var slashes = rest.Length - path.Length;
            if (path.StartsWith("localhost/", StringComparison.OrdinalIgnoreCase))
                return path.Substring("localhost/".Length).StartsWith("/", StringComparison.Ordinal);
            if (path.Length > 1 && char.IsLetter(path[0]) && (path[1] == ':' || path[1] == '|')) return false;
            return slashes >= 2;
        }

        // By name first, so another host is never looked at. Only a path already below the project is checked on disk, for a
        // junction or symbolic link on the way that leads out.
        private static OutsideKind? PathLeaves(ProjectFolder folder, string from, string path, Func<string, bool> inside)
        {
            if (path.Length == 0) return null;
            var local = path.Replace('/', '\\');
            var network = SafePath.IsNetworkPath(path);
            if (network && !folder.Holds(local))
                return path.StartsWith("//") && !path.StartsWith("//?") && !path.StartsWith("//./")
                    ? OutsideKind.ProtocolRelative : OutsideKind.NetworkPath;
            if (path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0 || path.IndexOfAny(new[] { '*', '?' }) >= 0) return null;
            try
            {
                var drive = local.Length > 1 && local[1] == ':';
                var full = System.IO.Path.GetFullPath(drive || network ? local
                    : local[0] == '\\' ? System.IO.Path.Combine(folder.Root, local.TrimStart('\\'))
                    : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(from), local)).TrimEnd('\\');
                if (Same(full, folder.Root)) return null;
                if (full.StartsWith(@"\\.\")) return OutsideKind.NetworkPath;   // a device name such as CON
                return folder.Holds(full) && inside(full) ? (OutsideKind?)null : OutsideKind.OutsideProject;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return OutsideKind.OutsideProject;
            }
        }

        /// <summary>
        /// Links to a file that would be inside the project and isn't there, for <see cref="Drop(XmlSource, IList{TopicLink})"/>.
        /// Web, mail and data: addresses, "//" addresses, bookmarks and links that leave the project aren't among them.
        /// </summary>
        internal static IList<TopicLink> Missing(ProjectFolder folder, XmlSource source)
        {
            var missing = new List<TopicLink>();
            foreach (var slot in Slots(source).Where(IsReference))
            {
                var value = slot.Text.Value.Substring(slot.Start, slot.End - slot.Start);
                var address = (slot.Css ? Unescape(value) : value).Trim();
                if (Scheme.IsMatch(address) || address.StartsWith("//") || address.Contains("[%=")
                    || Leaves(folder, source.Path, address, p => SafePath.IsInside(p, folder.Root)) != null) continue;
                var mark = address.IndexOfAny(new[] { '#', '?' });
                var path = mark < 0 ? address : address.Substring(0, mark);
                if (path.Length == 0) continue;
                var full = Resolve(folder, source.Path, path);
                if (full == null || Exists(folder, full)) continue;
                if (path.IndexOf('%') >= 0 && Exists(folder, Resolve(folder, source.Path, Decode(path)))) continue;
                missing.Add(new TopicLink
                {
                    File = source.Path, Element = Name(slot), Attribute = slot.Attribute, Value = value, Handled = slot.Link,
                    At = slot.Text.Position(slot.Start)
                });
            }
            return missing;
        }

        private static bool Exists(ProjectFolder folder, string full)
        {
            return full != null && (folder.FileExists(full) || Directory.Exists(full));
        }

        // ---- taking a link out --------------------------------------------------------------------

        // Elements that are there to load a file.
        private static readonly string[] LoadsAFile =
        {
            "link", "img", "script", "iframe", "frame", "embed", "track", "source", "audio", "video", "Map",
            "MadCap:snippetBlock", "MadCap:snippetText", "MadCap:relatedTopic"
        };

        // Attributes that only say how the file is loaded or shown, and mean nothing without it.
        private static readonly string[] AboutTheFile =
        {
            "rel", "type", "charset", "media", "width", "height", "sizes", "async", "defer", "language", "crossorigin",
            "integrity", "referrerpolicy", "frameborder", "loading", "kind", "srclang", "border", "hspace", "vspace",
            "align", "controls", "autoplay", "loop", "muted", "preload"
        };

        /// <summary>Takes one link out of the file it was found in, as <see cref="Drop(XmlSource, IList{TopicLink})"/> does.</summary>
        public static IList<LeftEmpty> Drop(XmlSource source, TopicLink link)
        {
            if (link == null) throw new ArgumentNullException("link");
            return Drop(source, new[] { link });
        }

        /// <summary>
        /// Takes links out of the file they were found in, as edits like the others. From a list ("a||b", srcset, the
        /// comma-separated values of a CSS property) only that item goes, and otherwise from CSS the declaration or @import
        /// that holds it. A link in an attribute takes the attribute with it, and the element too when it is one of
        /// <see cref="LoadsAFile"/> that is empty and has no attribute left that means anything without the file. An xref
        /// loses its tags and keeps its words. The result doesn't depend on the order of the links, and a link whose text is
        /// already being taken out is passed over. A CSS declaration that can't do without an address goes whole.
        /// </summary>
        /// <param name="source">The source the links were read from, not yet <see cref="XmlSource.Accept"/>ed.</param>
        /// <returns>
        /// The elements that stay without the file they loaded or linked to, such as an img with only its alt text, after
        /// everything dropped from this source so far.
        /// </returns>
        public static IList<LeftEmpty> Drop(XmlSource source, IList<TopicLink> links)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (links == null) throw new ArgumentNullException("links");
            var slots = Slots(source).Where(IsReference).ToList();
            var places = new HashSet<int>(slots.Select(s => s.Text.Position(s.Start)));
            if (links.Any(l => l == null || !Same(l.File, source.Path) || !places.Contains(l.At)))
                throw new ArgumentException("A link isn't in this file.", "links");
            foreach (var link in links) source.Dropped.Add(link.At);

            // CSS first, so that a style attribute which goes is gone when its element is looked at. Everything dropped so far
            // is worked out again, since what a later link takes can leave an element with nothing.
            foreach (var slot in slots.Where(s => source.Dropped.Contains(s.Text.Position(s.Start))).OrderBy(s => s.Css ? 0 : 1))
            {
                if (IsGone(source, slot.Element)) continue;
                if (slot.Css) DropFromCss(source, slot, slots);
                else DropFromAttribute(source, slot, slots);
            }
            return Left(source, slots);
        }

        private static readonly string[] SourceAttributes = { "src", "srcset", "href", "data", "Link" };

        // Elements that load through the elements inside them.
        private static readonly string[] LoadsThroughChildren = { "picture", "video", "audio", "object" };

        private static IList<LeftEmpty> Left(XmlSource source, IList<Slot> slots)
        {
            var changed = new HashSet<XmlSourceElement>();
            foreach (var slot in slots.Where(s => !s.Css && SourceAttributes.Contains(s.Attribute) && source.Dropped.Contains(s.Text.Position(s.Start))))
            {
                changed.Add(slot.Element);
                for (var parent = slot.Element.Parent; parent != null && IsGone(source, slot.Element); parent = parent.Parent)
                    if (LoadsThroughChildren.Contains(parent.Name)) changed.Add(parent);
            }
            return changed.Where(e => !IsGone(source, e) && !HasSource(source, e)).OrderBy(e => e.Start).Select(e =>
            {
                var alt = e.Attributes.FirstOrDefault(a => a.Name == "alt" && !source.IsRemoved(a.ValueStart, a.ValueLength));
                var inner = e.IsEmpty ? "" : Regex.Replace(source.Text.Substring(e.InnerStart, e.InnerEnd - e.InnerStart), "<[^>]*>", "").Trim();
                return new LeftEmpty { File = source.Path, Element = e.Name, Text = alt != null ? alt.Value : inner };
            }).ToList();
        }

        private static bool HasSource(XmlSource source, XmlSourceElement element)
        {
            if (element.Attributes.Any(a => a.Name != "poster" && IsLink(element.Name, a.Name) && !source.IsRemoved(a.ValueStart, a.ValueLength)))
                return true;
            return LoadsThroughChildren.Contains(element.Name)
                   && element.Children.Any(c => !IsGone(source, c) && c.Name != "track" && HasSource(source, c));
        }

        // The element or, for an xref that was unwrapped, its start tag.
        private static bool IsGone(XmlSource source, XmlSourceElement element)
        {
            if (element == null) return false;
            var tag = element.IsEmpty ? element.End - element.Start : element.InnerStart - element.Start;
            return source.IsRemoved(element.Start, tag);
        }

        private static void DropFromAttribute(XmlSource source, Slot slot, IList<Slot> slots)
        {
            var value = slot.Text.Value;
            var items = slot.Attribute == "srcset" ? Items(value, ',') : Items(value, '|');
            var gone = items.Select(i => slots.Any(s => s.Element == slot.Element && s.Attribute == slot.Attribute
                                                        && s.Start >= i.Key && s.Start < i.Value && source.Dropped.Contains(s.Text.Position(s.Start)))).ToList();
            if (gone.All(g => g)) DropAttribute(source, slot.Element, slot.Text);
            else RemoveItems(source, slot.Text, items, gone);
        }

        // The start and end of each item of a list, without the space around it.
        private static List<KeyValuePair<int, int>> Items(string value, char separator)
        {
            var items = new List<KeyValuePair<int, int>>();
            for (var start = 0; start < value.Length;)
            {
                var end = value.IndexOf(separator, start);
                // A comma inside an address, as in data:, is followed by no space and belongs to it.
                while (separator == ',' && end >= 0 && end + 1 < value.Length && !char.IsWhiteSpace(value[end + 1])
                       && value.Substring(start, end - start).Trim().IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) < 0)
                    end = value.IndexOf(separator, end + 1);
                if (end < 0) end = value.Length;
                Add(items, value, start, end);
                start = end + 1;
            }
            return items;
        }

        private static void Add(List<KeyValuePair<int, int>> items, string value, int from, int to)
        {
            while (from < to && char.IsWhiteSpace(value[from])) from++;
            while (to > from && char.IsWhiteSpace(value[to - 1])) to--;
            if (to > from) items.Add(new KeyValuePair<int, int>(from, to));
        }

        private static void RemoveItems(XmlSource source, XmlSourceAttribute text, IList<KeyValuePair<int, int>> items, IList<bool> gone)
        {
            foreach (var span in Spans(items, gone))
            {
                var from = text.Position(span.Key);
                source.Remove(from, text.Position(span.Value) - from);
            }
        }

        // What to take out so that the items that stay keep one separator between them: each run of items that go takes the
        // separator after it, or before it at the end of the list. No two runs overlap. When all go, the items themselves.
        private static IEnumerable<KeyValuePair<int, int>> Spans(IList<KeyValuePair<int, int>> items, IList<bool> gone)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!gone[i]) continue;
                var j = i;
                while (j + 1 < items.Count && gone[j + 1]) j++;
                if (j + 1 < items.Count) yield return new KeyValuePair<int, int>(items[i].Key, items[j + 1].Key);
                else yield return new KeyValuePair<int, int>(i > 0 ? items[i - 1].Value : items[i].Key, items[j].Value);
                i = j;
            }
        }

        private static void DropFromCss(XmlSource source, Slot slot, IList<Slot> slots)
        {
            var css = slot.Text.Value;
            var declarations = Declarations(css);
            var at = declarations.FindIndex(d => d.Key <= slot.Start && slot.Start < d.Value);
            if (at < 0) throw new ArgumentException("The link isn't in a declaration.", "slot");
            // The references of this text, and which are to go.
            var here = slots.Where(s => s.Css && s.Element == slot.Element && s.Attribute == slot.Attribute).ToList();
            Func<int, int, List<Slot>> within = (a, b) => here.Where(s => s.Start >= a && s.Start < b).ToList();
            Func<Slot, bool> dropped = s => source.Dropped.Contains(s.Text.Position(s.Start));
            Action<IEnumerable<KeyValuePair<int, int>>> remove = spans =>
            {
                foreach (var span in spans)
                {
                    var position = slot.Text.Position(span.Key);
                    source.Remove(position, slot.Text.Position(span.Value) - position);
                }
            };

            // What goes from inside a declaration that stays, or null when the whole declaration has to go.
            Func<KeyValuePair<int, int>, List<KeyValuePair<int, int>>> plan = d =>
            {
                var references = within(d.Key, d.Value);
                var spans = new List<KeyValuePair<int, int>>();
                if (!references.Any(dropped)) return spans;
                var colon = css[d.Key] == '@' ? -1 : css.IndexOf(':', d.Key, d.Value - d.Key);
                if (colon < 0) return null;
                var important = Important.Match(css, colon + 1, d.Value - colon - 1);
                var arguments = Arguments(css, colon + 1, important.Success ? important.Index : d.Value);
                return Prune(css, arguments, true, within, dropped, spans) ? spans : null;
            };

            if (slot.Attribute == "style")
            {
                var plans = declarations.Select(plan).ToList();
                var gone = plans.Select(p => p == null).ToList();
                if (gone.All(g => g)) { DropAttribute(source, slot.Element, slot.Text); return; }
                remove(Spans(declarations, gone));
                foreach (var spans in plans.Where(p => p != null)) remove(spans);
                return;
            }

            var inside = plan(declarations[at]);
            if (inside != null) { remove(inside); return; }
            var from = declarations[at].Key;
            var to = declarations[at].Value;
            var next = to;
            while (next < css.Length && char.IsWhiteSpace(css[next])) next++;
            if (next < css.Length && css[next] == ';')
            {
                to = next + 1;
                while (to < css.Length && char.IsWhiteSpace(css[to])) to++;
            }
            remove(new[] { new KeyValuePair<int, int>(from, to) });
        }

        private static readonly Regex Important = new Regex(@"!\s*important\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Functions that still mean something with one argument fewer.
        private static readonly string[] TakesFewer = { "image-set", "-webkit-image-set", "image", "cross-fade" };

        // Adds what goes from a list of arguments, each a sequence of components. An argument goes when every address in it
        // does. False when what is left wouldn't be valid.
        private static bool Prune(string css, List<List<KeyValuePair<int, int>>> arguments, bool mayLose, Func<int, int, List<Slot>> within,
                                  Func<Slot, bool> dropped, List<KeyValuePair<int, int>> spans)
        {
            Func<KeyValuePair<int, int>, bool> goes = range =>
            {
                var references = within(range.Key, range.Value);
                return references.Count > 0 && references.All(dropped);
            };
            var ranges = arguments.Select(a => new KeyValuePair<int, int>(a[0].Key, a[a.Count - 1].Value)).ToList();
            var gone = ranges.Select(goes).ToList();
            if (gone.Any(g => g) && (!mayLose || gone.All(g => g))) return false;
            spans.AddRange(Spans(ranges, gone));
            for (var i = 0; i < arguments.Count; i++)
            {
                if (gone[i] || !within(ranges[i].Key, ranges[i].Value).Any(dropped)) continue;
                var components = arguments[i];
                var out_ = components.Select(goes).ToList();
                spans.AddRange(Spans(components, out_));
                for (var j = 0; j < components.Count; j++)
                {
                    var c = components[j];
                    if (out_[j] || !within(c.Key, c.Value).Any(dropped)) continue;
                    var open = css.IndexOf('(', c.Key, c.Value - c.Key);
                    if (open < 0) return false;
                    var name = css.Substring(c.Key, open - c.Key).ToLowerInvariant();
                    var end = css[c.Value - 1] == ')' ? c.Value - 1 : c.Value;
                    if (!Prune(css, Arguments(css, open + 1, end), TakesFewer.Contains(name), within, dropped, spans)) return false;
                }
            }
            return true;
        }

        // The arguments between commas, each as its components: what stands between spaces and comments, a function with its
        // brackets and a string with its quotes being one.
        private static List<List<KeyValuePair<int, int>>> Arguments(string css, int from, int to)
        {
            var arguments = new List<List<KeyValuePair<int, int>>>();
            var components = new List<KeyValuePair<int, int>>();
            for (var i = from; i < to;)
            {
                if (char.IsWhiteSpace(css[i])) { i++; continue; }
                if (At(css, i, "/*")) { i = CommentEnd(css, i); continue; }
                if (css[i] == ',')
                {
                    if (components.Count > 0) arguments.Add(components);
                    components = new List<KeyValuePair<int, int>>();
                    i++;
                    continue;
                }
                var start = i;
                while (i < to && !char.IsWhiteSpace(css[i]) && css[i] != ',' && !At(css, i, "/*"))
                {
                    if (css[i] == '"' || css[i] == '\'') i = StringEnd(css, i) + 1;
                    else if (css[i] == '(')
                    {
                        var first = i + 1;
                        while (first < to && char.IsWhiteSpace(css[first])) first++;
                        // An address without quotes may hold quotes, commas and "/*".
                        var bare = i - start == 3 && string.Compare(css, start, "url", 0, 3, StringComparison.OrdinalIgnoreCase) == 0
                                   && first < to && css[first] != '"' && css[first] != '\'';
                        var close = bare ? css.IndexOf(')', first, to - first) : Closing(css, i + 1, to);
                        i = (close < 0 ? to : close) + 1;
                        break;
                    }
                    else i += css[i] == '\\' ? 2 : 1;
                }
                i = Math.Min(i, to);
                components.Add(new KeyValuePair<int, int>(start, i));
            }
            if (components.Count > 0) arguments.Add(components);
            return arguments;
        }

        private static int CommentEnd(string css, int start)
        {
            var close = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
            return close < 0 ? css.Length : close + 2;
        }

        // Where the bracket opened just before "from" closes, or "to".
        private static int Closing(string css, int from, int to)
        {
            var depth = 0;
            for (var i = from; i < to; i++)
            {
                if (css[i] == '"' || css[i] == '\'') i = StringEnd(css, i);
                else if (At(css, i, "/*")) i = CommentEnd(css, i) - 1;
                else if (css[i] == '(') depth++;
                else if (css[i] == ')' && depth-- == 0) return i;
            }
            return to;
        }

        private static readonly string[] Wrappers = { "<![CDATA[", "]]>", "<!--", "-->" };

        // What stands between ";", "{" and "}", without the comments and space around it. A ";" in a string or in
        // brackets, as in url(data:a;b), doesn't end one.
        private static List<KeyValuePair<int, int>> Declarations(string css)
        {
            var found = new List<KeyValuePair<int, int>>();
            int from = -1, to = -1, depth = 0;
            for (var i = 0; i < css.Length;)
            {
                var c = css[i];
                if (c == '/' && i + 1 < css.Length && css[i + 1] == '*')
                {
                    var close = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = close < 0 ? css.Length : close + 2;
                    continue;
                }
                if (char.IsWhiteSpace(c)) { i++; continue; }
                // The XML around the rules of a <style> element is never part of one.
                var wrapper = Array.Find(Wrappers, w => At(css, i, w));
                if (wrapper != null || depth == 0 && (c == ';' || c == '{' || c == '}'))
                {
                    if (from >= 0) found.Add(new KeyValuePair<int, int>(from, to));
                    from = -1;
                    i += wrapper == null ? 1 : wrapper.Length;
                    continue;
                }
                if (from < 0) from = i;
                if (c == '"' || c == '\'') i = Math.Min(StringEnd(css, i) + 1, css.Length);
                else
                {
                    if (c == '(') depth++;
                    else if (c == ')' && depth > 0) depth--;
                    i = Math.Min(i + (c == '\\' ? 2 : 1), css.Length);
                }
                to = i;
            }
            if (from >= 0) found.Add(new KeyValuePair<int, int>(from, to));
            return found;
        }

        private static void DropAttribute(XmlSource source, XmlSourceElement element, XmlSourceAttribute attribute)
        {
            if (element.Name == "MadCap:xref" && attribute.Name == "href")
            {
                if (element.IsEmpty) source.Remove(element.Start, element.End - element.Start);
                else
                {
                    source.Remove(element.Start, element.InnerStart - element.Start);
                    source.Remove(element.InnerEnd, element.End - element.InnerEnd);
                }
                return;
            }
            if (LoadsAFile.Contains(element.Name) && IsLink(element.Name, attribute.Name) && !HasSomethingElse(source, element, attribute))
            {
                source.Remove(element.Start, element.End - element.Start);
                return;
            }
            // Back from the value over its quote, "=" and the name, and the space before the name.
            var t = source.Text;
            var from = attribute.ValueStart - 1;
            while (char.IsWhiteSpace(t[from - 1])) from--;
            from--;   // "="
            while (char.IsWhiteSpace(t[from - 1])) from--;
            from -= attribute.Name.Length;
            while (char.IsWhiteSpace(t[from - 1])) from--;
            source.Remove(from, attribute.ValueStart + attribute.ValueLength + 1 - from);
        }

        // Content, or an attribute that stays and means something without the file.
        private static bool HasSomethingElse(XmlSource source, XmlSourceElement element, XmlSourceAttribute dropping)
        {
            if (element.Children.Count > 0) return true;
            if (!element.IsEmpty && source.Text.Substring(element.InnerStart, element.InnerEnd - element.InnerStart).Trim().Length > 0) return true;
            return element.Attributes.Any(a => a != dropping && !source.IsRemoved(a.ValueStart, a.ValueLength)
                                               && a.Value.Length > 0 && !AboutTheFile.Contains(a.Name));
        }

        // ---- writing ------------------------------------------------------------------------------

        private static bool Rewrite(ProjectFolder folder, XmlSource source, Part part, LinkMove move)
        {
            var path = part.Path;
            var newPath = path;
            var attribute = part.Slot.Attribute;
            if (!Same(move.To, part.Target))
            {
                if (path.Length == 0)
                {
                    // "#name" in a file that moves travels with it. Only a move of that bookmark takes it elsewhere.
                    if (move.Bookmark == null) return false;
                    if (!Same(move.To, source.Path))
                        newPath = Encode(Relative(System.IO.Path.GetDirectoryName(source.Path), move.To), path, attribute);
                }
                else if (Same(System.IO.Path.GetDirectoryName(move.To), System.IO.Path.GetDirectoryName(part.Target)))
                {
                    // Only the name changed, so the way to the folder stays as the writer has it.
                    var slash = path.LastIndexOfAny(new[] { '/', '\\' });
                    newPath = path.Substring(0, slash + 1) + Encode(System.IO.Path.GetFileName(move.To), path, attribute);
                }
                else
                {
                    var rooted = path[0] == '/' || path[0] == '\\';
                    var relative = rooted ? "/" + folder.Relative(move.To).Replace('\\', '/') : Relative(System.IO.Path.GetDirectoryName(source.Path), move.To);
                    newPath = Encode(Separators(relative, path), path, attribute);
                }
            }

            string tail = null;   // null: leave what follows the path alone
            var old = part.Value.Substring(part.PathLength);
            var hash = old.IndexOf('#');
            if (move.Bookmark != null && move.ToBookmark != part.Bookmark)
                tail = (hash < 0 ? old : old.Substring(0, hash)) + (move.ToBookmark == null ? "" : "#" + move.ToBookmark);
            else if (move.Bookmark == null && move.ToBookmark != null && part.Bookmark == null)
                tail = old + "#" + move.ToBookmark;

            if (newPath == path && tail == null) return false;
            Write(source, part, newPath, tail);
            return true;
        }

        private static void Write(XmlSource source, Part part, string newPath, string newTail)
        {
            var slot = part.Slot;
            if (slot.Css)
            {
                if (slot.CssQuote == '\0') newPath = newPath.Replace(" ", "%20").Replace("(", "%28").Replace(")", "%29").Replace("\"", "%22").Replace("'", "%27");
                else if (slot.CssQuote == '\'') newPath = newPath.Replace("'", "%27");
            }
            var start = slot.Text.Position(slot.Start);
            var pathEnd = slot.Text.Position(slot.Start + part.PathLength);
            var end = slot.Text.Position(slot.End);
            if (newTail == null) source.Replace(start, pathEnd - start, Escape(source, slot, newPath));
            else if (newPath == part.Path) source.Replace(pathEnd, end - pathEnd, Escape(source, slot, newTail));
            else source.Replace(start, end - start, Escape(source, slot, newPath + newTail));
        }

        private static string Escape(XmlSource source, Slot slot, string text)
        {
            if (source.IsPlainText) return text;
            if (slot.Text.Quote != '\0') return XmlSource.EscapeAttribute(text, slot.Text.Quote);
            return text.Replace("&", "&amp;").Replace("<", "&lt;");
        }

        private static string Separators(string path, string like)
        {
            return like.IndexOf('\\') >= 0 && like.IndexOf('/') < 0 ? path.Replace('/', '\\') : path;
        }

        private static string Relative(string folder, string file)
        {
            // MakeRelativeUri escapes, and would read "%" and "#" in a file name as its own.
            var from = new Uri(folder.Replace("%", "%25").Replace("#", "%23").TrimEnd('\\') + "\\");
            var to = new Uri(file.Replace("%", "%25").Replace("#", "%23"));
            return Uri.UnescapeDataString(from.MakeRelativeUri(to).ToString());
        }

        // New text is written the way the link it replaces was: with %20 where that had escapes, plain where it had spaces.
        private static string Encode(string path, string like, string attribute)
        {
            var escaped = Regex.IsMatch(like, "%[0-9A-Fa-f]{2}")
                          || like.IndexOf(' ') < 0 && (attribute == "href" || attribute == "src" || attribute == "srcset" || attribute == "Link");
            var nonAscii = Regex.IsMatch(like, "%[89A-Fa-f][0-9A-Fa-f]");
            var sb = new StringBuilder();
            foreach (var c in path)
            {
                if (c == '%') sb.Append("%25");
                else if (c == '#') sb.Append("%23");
                else if (c == ' ' && escaped) sb.Append("%20");
                else sb.Append(c);
            }
            var result = sb.ToString();
            return nonAscii ? Regex.Replace(result, @"[^\x00-\x7f]+", m => Uri.EscapeDataString(m.Value)) : result;
        }
    }
}

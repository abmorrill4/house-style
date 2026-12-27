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

    /// <summary>A link found in a project file.</summary>
    public sealed class TopicLink
    {
        public string File { get; internal set; }
        public string Element { get; internal set; }
        public string Attribute { get; internal set; }
        /// <summary>The link as the file has it.</summary>
        public string Value { get; internal set; }
        /// <summary>The full path of the file it leads to.</summary>
        public string Target { get; internal set; }
        public string Bookmark { get; internal set; }
    }

    /// <summary>
    /// Finds and moves links across a project. Every attribute of every XML file is read as a possible link, so links,
    /// cross-references, snippets, TOC entries, aliases, targets and relationship tables need no code of their own.
    /// A value is a link only when its path leads to the file asked about.
    /// </summary>
    public static class TopicLinks
    {
        // Text for the reader, which may name a file without linking to it.
        private static readonly string[] Prose = { "title", "Title", "alt", "Comment", "comment" };
        // The only attributes where "#name" alone is a link; elsewhere it can be a colour.
        private static readonly string[] BookmarkOnly = { "href", "src", "Link", "link", "Url", "url" };

        private sealed class Part
        {
            public XmlSourceElement Element;
            public XmlSourceAttribute Attribute;
            public int Start, PathLength, End;   // into Attribute.Value
            public string Path, Bookmark, Target;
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
            return found;
        }

        /// <summary>
        /// Points every link the moves cover somewhere else, as edits in <paramref name="sources"/>. Returns the links as
        /// they were. A move of one bookmark wins over a move of its whole file.
        /// </summary>
        public static List<TopicLink> Repoint(ProjectSources sources, IList<LinkMove> moves)
        {
            var changed = new List<TopicLink>();
            var from = new HashSet<string>(moves.Select(m => m.From), StringComparer.OrdinalIgnoreCase);
            var names = from.Select(System.IO.Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var source in sources.All())
                foreach (var part in Parts(sources.Folder, source, source.Path, names, from.Contains))
                {
                    var move = moves.FirstOrDefault(m => Same(m.From, part.Target) && m.Bookmark != null && m.Bookmark == part.Bookmark)
                               ?? moves.FirstOrDefault(m => Same(m.From, part.Target) && m.Bookmark == null);
                    if (move != null && Rewrite(sources.Folder, source, part, move)) changed.Add(Describe(source, part));
                }
            return changed;
        }

        /// <summary>
        /// For text that moved from <paramref name="oldPath"/> to the path <paramref name="source"/> has now: relative links
        /// are corrected for the new folder. A bookmark written alone is left, because its bookmark moves with the text or is
        /// moved by <see cref="Repoint"/>.
        /// </summary>
        public static void Rebase(ProjectFolder folder, XmlSource source, string oldPath)
        {
            var old = System.IO.Path.GetFullPath(oldPath);
            var to = System.IO.Path.GetDirectoryName(source.Path);
            if (Same(System.IO.Path.GetDirectoryName(old), to)) return;
            foreach (var part in Parts(folder, source, old, null, p => true).ToList())
            {
                if (part.Path.Length == 0 || part.Path[0] == '/' || part.Path[0] == '\\') continue;
                // A value that names no file here is text that only looks like a path.
                if (!File.Exists(part.Target) && !Directory.Exists(part.Target)) continue;
                var path = Encode(Separators(Relative(to, part.Target), part.Path), part.Path, part.Attribute.Name);
                Write(source, part, path, null);
            }
        }

        /// <summary>A link from one file to another, as a topic writes it: relative, with "/" and spaces as %20.</summary>
        public static string LinkTo(string fromFile, string target, string bookmark = null)
        {
            var path = Encode(Relative(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(fromFile)), System.IO.Path.GetFullPath(target)), "", "href");
            return bookmark == null ? path : path + "#" + bookmark;
        }

        private static TopicLink Describe(XmlSource source, Part part)
        {
            return new TopicLink
            {
                File = source.Path, Element = part.Element.Name, Attribute = part.Attribute.Name,
                Value = part.Attribute.Value.Substring(part.Start, part.End - part.Start), Target = part.Target, Bookmark = part.Bookmark
            };
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        // The links of a file whose targets are wanted. "a.htm||b.htm" is two links; "|" can't be in a file name. With names,
        // a path that doesn't hold one of them is passed over before it is worked out, which keeps a large project quick.
        private static IEnumerable<Part> Parts(ProjectFolder folder, XmlSource source, string from, string[] names, Func<string, bool> wanted)
        {
            foreach (var element in source.Elements)
                foreach (var attribute in element.Attributes)
                {
                    if (Prose.Contains(attribute.Name) || attribute.Name.StartsWith("xmlns", StringComparison.Ordinal)) continue;
                    var value = attribute.Value;
                    for (var start = 0; start < value.Length;)
                    {
                        var end = value.IndexOf('|', start);
                        if (end < 0) end = value.Length;
                        var part = Read(folder, from, value, start, end, attribute.Name, names, wanted);
                        if (part != null)
                        {
                            part.Element = element;
                            part.Attribute = attribute;
                            yield return part;
                        }
                        start = end + 1;
                    }
                }
        }

        private static Part Read(ProjectFolder folder, string from, string value, int start, int end, string attribute, string[] names, Func<string, bool> wanted)
        {
            if (end <= start) return null;
            var mark = value.IndexOfAny(new[] { '#', '?' }, start, end - start);
            var path = value.Substring(start, (mark < 0 ? end : mark) - start);
            var hash = value.IndexOf('#', start, end - start);
            var bookmark = hash < 0 ? null : Decode(value.Substring(hash + 1, end - hash - 1));
            var part = new Part { Start = start, PathLength = path.Length, End = end, Path = path, Bookmark = string.IsNullOrEmpty(bookmark) ? null : bookmark };
            if (path.Length == 0)
            {
                if (part.Bookmark == null || !BookmarkOnly.Contains(attribute)) return null;
                part.Target = from;
                return wanted(from) ? part : null;
            }
            if (names != null && !Names(path, names) && !(path.IndexOf('%') >= 0 && Names(Decode(path), names))) return null;
            var literal = Resolve(folder, from, path);
            if (literal != null && wanted(literal) && (path.IndexOf('%') < 0 || File.Exists(literal))) { part.Target = literal; return part; }
            if (path.IndexOf('%') < 0) return null;
            var decoded = Resolve(folder, from, Decode(path));
            // A file really named with "%20" is what the link means.
            if (decoded == null || literal != null && File.Exists(literal) || !wanted(decoded)) return null;
            part.Target = decoded;
            return part;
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

        private static bool Rewrite(ProjectFolder folder, XmlSource source, Part part, LinkMove move)
        {
            var path = part.Path;
            var newPath = path;
            if (!Same(move.To, part.Target))
            {
                if (path.Length == 0)
                {
                    // "#name" in a file that moves travels with it. Only a move of that bookmark takes it elsewhere.
                    if (move.Bookmark == null) return false;
                    if (!Same(move.To, source.Path))
                        newPath = Encode(Relative(System.IO.Path.GetDirectoryName(source.Path), move.To), path, part.Attribute.Name);
                }
                else if (Same(System.IO.Path.GetDirectoryName(move.To), System.IO.Path.GetDirectoryName(part.Target)))
                {
                    // Only the name changed, so the way to the folder stays as the writer has it.
                    var slash = path.LastIndexOfAny(new[] { '/', '\\' });
                    newPath = path.Substring(0, slash + 1) + Encode(System.IO.Path.GetFileName(move.To), path, part.Attribute.Name);
                }
                else
                {
                    var rooted = path[0] == '/' || path[0] == '\\';
                    var relative = rooted ? "/" + folder.Relative(move.To).Replace('\\', '/') : Relative(System.IO.Path.GetDirectoryName(source.Path), move.To);
                    newPath = Encode(Separators(relative, path), path, part.Attribute.Name);
                }
            }

            string tail = null;   // null: leave what follows the path alone
            var value = part.Attribute.Value;
            var old = value.Substring(part.Start + part.PathLength, part.End - part.Start - part.PathLength);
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
            var quote = part.Attribute.Quote;
            var start = part.Attribute.Position(part.Start);
            var pathEnd = part.Attribute.Position(part.Start + part.PathLength);
            if (newTail == null) source.Replace(start, pathEnd - start, XmlSource.EscapeAttribute(newPath, quote));
            else if (newPath == part.Path) source.Replace(pathEnd, part.Attribute.Position(part.End) - pathEnd, XmlSource.EscapeAttribute(newTail, quote));
            else source.Replace(start, part.Attribute.Position(part.End) - start, XmlSource.EscapeAttribute(newPath + newTail, quote));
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
                          || like.IndexOf(' ') < 0 && (attribute == "href" || attribute == "src");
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

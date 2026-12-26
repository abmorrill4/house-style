using System;
using System.Collections.Generic;
using System.Text;
using System.Xml;
using FlareAI.Core.Editing;

namespace FlareAI.Core.Style
{
    /// <summary>
    /// Where an issue's own text is: its element (list item, paragraph, cell) and how far into that element's text it starts.
    /// Identical list items and repeated sentences have the same text and context, so text alone can't tell them apart.
    /// The element's text is read as it was when the issue was found: changes tracked since then are left out, so earlier
    /// fixes don't move the place.
    /// </summary>
    public sealed class IssuePlace
    {
        public enum Result
        {
            Found,
            /// <summary>The text is where it was, as a pending deletion.</summary>
            Removed,
            /// <summary>The element's text before or at the place is different now.</summary>
            Changed
        }

        private static readonly HashSet<string> Blocks = new HashSet<string>
        {
            "p", "li", "td", "th", "h1", "h2", "h3", "h4", "h5", "h6", "dt", "dd", "caption", "div"
        };

        private XmlElement _element;
        private int[] _path;                   // element indexes from the body, to find the element in another copy of the file
        private HashSet<string> _added, _removed;   // the tracked changes there were when the issue was found
        private string _prefix;

        /// <summary>How often the issue's text was in the element.</summary>
        public int Count { get; private set; }

        private IssuePlace() { }

        /// <summary>The element a run's issues belong to: the closest paragraph, list item, cell or heading.</summary>
        public static XmlElement ElementOf(XmlNode run)
        {
            for (var n = run.ParentNode as XmlElement; n != null; n = n.ParentNode as XmlElement)
                if ((n.NamespaceURI.Length == 0 && Blocks.Contains(n.LocalName)) || (n.ParentNode != null && n.ParentNode.LocalName == "body"))
                    return n;
            return run.ParentNode as XmlElement;
        }

        public static IssuePlace Of(XmlText run, int start, string excerpt)
        {
            var element = ElementOf(run);
            if (element == null) return null;
            var p = new IssuePlace
            {
                _element = element,
                _added = Ids(run.OwnerDocument, "AddChange"),
                _removed = TrackedChanges.RemoveIds(run.OwnerDocument)
            };
            var nodes = new List<XmlCharacterData>();
            var starts = new List<int>();
            var text = p.TextOf(element, Ids(run.OwnerDocument, "AddChange"), nodes, starts);
            var at = nodes.IndexOf(run);
            if (at < 0) return null;
            p._prefix = text.Substring(0, starts[at] + start);
            p.Count = CountOf(text, excerpt);
            p._path = p.PathOf(element);
            return p;
        }

        /// <summary>Forgets the element, so a file loaded only to be checked isn't kept in memory.</summary>
        public void Detach() { _element = null; }

        /// <summary>
        /// The issue's element in <paramref name="doc"/>; null when it is gone. <paramref name="same"/> says it is the very
        /// element the issue was found in.
        /// </summary>
        public XmlElement Resolve(XmlDocument doc, out bool same)
        {
            same = false;
            if (_element != null && _element.OwnerDocument == doc)
            {
                XmlNode n = _element;
                while (n.ParentNode != null) n = n.ParentNode;
                same = n == doc;
                return same ? _element : null;
            }
            XmlNode cur = BlockSelector.FindBody(doc);
            var added = Ids(doc, "AddChange");
            foreach (var index in _path)
            {
                if (cur == null) return null;
                var i = 0;
                XmlNode next = null;
                foreach (XmlNode c in cur.ChildNodes)
                    if (c.NodeType == XmlNodeType.Element && !AddedSince(c, added) && i++ == index) { next = c; break; }
                cur = next;
            }
            return cur as XmlElement;
        }

        /// <summary>The issue's text in its element (from <see cref="Resolve"/>).</summary>
        public Result Find(XmlElement element, string excerpt, out XmlText run, out int start)
        {
            run = null; start = -1;
            var nodes = new List<XmlCharacterData>();
            var starts = new List<int>();
            var text = TextOf(element, Ids(element.OwnerDocument, "AddChange"), nodes, starts);
            var at = _prefix.Length;
            if (at + excerpt.Length > text.Length || string.CompareOrdinal(text, 0, _prefix, 0, at) != 0 ||
                string.CompareOrdinal(text, at, excerpt, 0, excerpt.Length) != 0) return Result.Changed;
            for (var i = 0; i < nodes.Count; i++)
            {
                if (at < starts[i] || at + excerpt.Length > starts[i] + nodes[i].Data.Length) continue;
                if (TrackedChanges.IsGone(nodes[i], TrackedChanges.RemoveIds(element.OwnerDocument))) return Result.Removed;
                run = nodes[i] as XmlText;
                start = at - starts[i];
                return run == null ? Result.Changed : Result.Found;
            }
            return Result.Changed;
        }

        private string TextOf(XmlElement element, HashSet<string> addedNow, List<XmlCharacterData> nodes, List<int> starts)
        {
            var sb = new StringBuilder();
            if (!Skipped(element, addedNow)) Walk(element, addedNow, sb, nodes, starts);
            return sb.ToString();
        }

        private void Walk(XmlNode n, HashSet<string> addedNow, StringBuilder sb, List<XmlCharacterData> nodes, List<int> starts)
        {
            foreach (XmlNode c in n.ChildNodes)
            {
                var data = c as XmlCharacterData;
                if (data != null && c.NodeType != XmlNodeType.Comment) { nodes.Add(data); starts.Add(sb.Length); sb.Append(data.Data); }
                else if (c.NodeType == XmlNodeType.Element && !Skipped(c, addedNow)) Walk(c, addedNow, sb, nodes, starts);
            }
        }

        // Left out: what was already deleted when the issue was found, and what has been added since.
        private bool Skipped(XmlNode n, HashSet<string> addedNow)
        {
            return TrackedChanges.IsDeleted(n, _removed) || AddedSince(n, addedNow);
        }

        private bool AddedSince(XmlNode n, HashSet<string> addedNow)
        {
            var attr = n.Attributes == null ? null : n.Attributes["changes", BlockSelector.MadCapNs];
            if (attr == null) return false;
            foreach (var id in attr.Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (addedNow.Contains(id) && !_added.Contains(id)) return true;
            return false;
        }

        private int[] PathOf(XmlElement element)
        {
            var path = new List<int>();
            for (XmlNode n = element; n != null && n.LocalName != "body" && n.ParentNode != null; n = n.ParentNode)
            {
                var i = 0;
                foreach (XmlNode c in n.ParentNode.ChildNodes)
                {
                    if (c == n) break;
                    if (c.NodeType == XmlNodeType.Element) i++;
                }
                path.Insert(0, i);
            }
            return path.ToArray();
        }

        private static int CountOf(string text, string excerpt)
        {
            var n = 0;
            if (excerpt.Length == 0) return n;
            for (var i = text.IndexOf(excerpt, StringComparison.Ordinal); i >= 0; i = text.IndexOf(excerpt, i + 1, StringComparison.Ordinal)) n++;
            return n;
        }

        private static HashSet<string> Ids(XmlDocument doc, string kind)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("MadCap", BlockSelector.MadCapNs);
            foreach (XmlElement e in doc.SelectNodes("//MadCap:changeData/MadCap:" + kind, ns))
                ids.Add(e.GetAttribute("id", BlockSelector.MadCapNs));
            return ids;
        }
    }
}

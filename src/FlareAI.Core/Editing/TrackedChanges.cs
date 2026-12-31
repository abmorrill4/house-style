using System;
using System.Collections.Generic;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// Flare stores pending tracked changes inline: content carries <c>MadCap:changes="id[ id…]"</c> and
    /// <c>head/MadCap:changeData</c> says whether each id is an AddChange or a RemoveChange.
    /// </summary>
    public static class TrackedChanges
    {
        /// <summary>True if any node in the blocks carries pending tracked-change markup.</summary>
        public static bool HasPending(IList<XmlNode> blocks)
        {
            foreach (var b in blocks)
                if (b.NodeType == XmlNodeType.Element && b.SelectSingleNode("descendant-or-self::*[@MadCap:changes]", Ns(b.OwnerDocument)) != null)
                    return true;
            return false;
        }

        /// <summary>Detached clones of the blocks with pending deletions removed — what the author actually sees as current text.</summary>
        public static IList<XmlNode> WithoutDeletions(IList<XmlNode> blocks)
        {
            var result = new List<XmlNode>();
            if (blocks.Count == 0) return result;
            var removed = RemoveIds(blocks[0].OwnerDocument);
            foreach (var b in blocks)
            {
                if (IsDeleted(b, removed)) continue;
                var clone = b.CloneNode(true);
                if (removed.Count > 0 && clone.NodeType == XmlNodeType.Element)
                    foreach (XmlNode n in clone.SelectNodes(".//*[@MadCap:changes]", Ns(clone.OwnerDocument)))
                        if (n.ParentNode != null && IsDeleted(n, removed)) n.ParentNode.RemoveChild(n);
                result.Add(clone);
            }
            return result;
        }

        public static bool IsDeleted(XmlNode n, HashSet<string> removed)
        {
            var attr = n.Attributes == null ? null : n.Attributes["changes", BlockSelector.MadCapNs];
            if (attr == null) return false;
            foreach (var id in attr.Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (removed.Contains(id)) return true;
            return false;
        }

        /// <summary>True when the node, or anything it sits in, is a pending deletion.</summary>
        public static bool IsGone(XmlNode n, HashSet<string> removed)
        {
            for (; n != null; n = n.ParentNode)
                if (IsDeleted(n, removed)) return true;
            return false;
        }

        /// <summary>
        /// Every change id the topic's content carries. Taken before an operation, it tells that operation's own changes from
        /// earlier ones: their ids reach the topic's head, and <see cref="RemoveIds"/>, only when the operation ends.
        /// </summary>
        public static HashSet<string> IdsInUse(XmlDocument doc)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (XmlNode a in doc.SelectNodes("//@MadCap:changes", Ns(doc))) ids.UnionWith(a.Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return ids;
        }

        /// <summary>True when the node, or anything it sits in, carries a change that isn't in <paramref name="earlier"/>.</summary>
        public static bool IsInNewChange(XmlNode n, HashSet<string> earlier)
        {
            for (; n != null; n = n.ParentNode)
            {
                var attr = n.Attributes == null ? null : n.Attributes["changes", BlockSelector.MadCapNs];
                if (attr == null) continue;
                foreach (var id in attr.Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    if (!earlier.Contains(id)) return true;
            }
            return false;
        }

        /// <summary>
        /// Change ids the content carries that the topic's head doesn't list. Flare lists the ids of an operation some time after
        /// it ends, and until then nothing says which of its words are deleted.
        /// </summary>
        public static HashSet<string> UnlistedIds(XmlDocument doc)
        {
            var ids = IdsInUse(doc);
            foreach (XmlElement e in doc.SelectNodes("//MadCap:changeData/*", Ns(doc))) ids.Remove(e.GetAttribute("id", BlockSelector.MadCapNs));
            return ids;
        }

        public static HashSet<string> RemoveIds(XmlDocument doc)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (doc == null) return ids;
            foreach (XmlElement e in doc.SelectNodes("//MadCap:changeData/MadCap:RemoveChange", Ns(doc)))
                ids.Add(e.GetAttribute("id", BlockSelector.MadCapNs));
            return ids;
        }

        private static XmlNamespaceManager Ns(XmlDocument doc)
        {
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("MadCap", BlockSelector.MadCapNs);
            return ns;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace FlareAI.Core.Editing
{
    public sealed class ValidationResult
    {
        public bool IsValid { get { return Errors.Count == 0; } }
        public List<string> Errors { get; private set; }
        public List<string> Warnings { get; private set; }
        /// <summary>What happened, in the writer's words, when the refusal is about links, settings, embedded items or comments.</summary>
        public string Refusal { get; set; }
        public ValidationResult() { Errors = new List<string>(); Warnings = new List<string>(); }
        public override string ToString() { return string.Join("\n", Errors.ToArray()); }
    }

    /// <summary>
    /// The gate between the model and the DOM. Compares the original blocks with the proposed
    /// replacement and refuses anything that would lose Flare-specific structure.
    /// Fail closed: a validator bug should block an edit, never let a bad one through.
    /// </summary>
    public static class XhtmlValidator
    {
        private static readonly HashSet<string> AllowedHtml = new HashSet<string>(StringComparer.Ordinal)
        {
            "p","h1","h2","h3","h4","h5","h6","ul","ol","li","dl","dt","dd","table","thead","tbody","tfoot","tr","th","td",
            "caption","colgroup","col","div","span","a","img","br","hr","pre","code","em","strong","b","i","u","sup","sub",
            "blockquote","cite","q","abbr","kbd","var","samp","small","del","ins","mark","figure","figcaption","section",
            "article","aside","nav","header","footer","details","summary","object","param","video","audio","source","iframe","tt"
        };

        /// <summary>Elements that load outside content.</summary>
        private static readonly HashSet<string> Embedded = new HashSet<string>(StringComparer.Ordinal)
        {
            "object","param","video","audio","source","iframe"
        };

        /// <summary>
        /// Layout and label attributes, which a suggestion may set freely. Everything else (links, ids, styles, handlers) belongs
        /// to the element that has it in the original. <c>class</c> has its own rule, see <see cref="CheckAttributes"/>.
        /// </summary>
        private static readonly HashSet<string> Addable = new HashSet<string>(StringComparer.Ordinal)
        {
            "colspan","rowspan","span","scope","start","type","title","alt","lang","dir"
        };

        public static ValidationResult Validate(IList<XmlNode> original, IList<XmlNode> proposed)
        {
            var r = new ValidationResult();
            if (proposed == null || proposed.Count == 0) { r.Errors.Add("Model returned no blocks."); return r; }

            // 1. element vocabulary / namespaces, node kinds, class names, namespace declarations and condition values
            foreach (var p in proposed) CheckVocabulary(p, r);
            CheckAttributes(original, proposed, r);
            CheckOtherNodes(original, proposed, r);

            // 2. every element that carries more than layout corresponds to exactly one element of the original, and back
            MatchElements(original, proposed, r);
            var before = Conditions(original);
            var after = Conditions(proposed);
            foreach (var kv in before)
            {
                int have;
                after.TryGetValue(kv.Key, out have);
                if (have < kv.Value) r.Errors.Add("Dropped or altered: MadCap:conditions=\"" + kv.Key + "\" (had " + kv.Value + ", now " + have + ")");
            }

            // 2b. every condition still marks the text it marked: it may move to another tag (p → li, li → tr), never to
            //     other text (a print-only item must not become a different item).
            CheckConditionPlacement(original, proposed, r);

            // 3. sanity: wildly different size suggests the model answered in prose instead of editing
            var lenBefore = TextLength(original);
            var lenAfter = TextLength(proposed);
            if (lenBefore > 200 && lenAfter > lenBefore * 3)
                r.Warnings.Add("Replacement is more than 3x the original length (" + lenBefore + " → " + lenAfter + " chars).");
            if (lenBefore > 200 && lenAfter < lenBefore / 4)
                r.Warnings.Add("Replacement is less than a quarter of the original length (" + lenBefore + " → " + lenAfter + " chars).");

            return r;
        }

        private static void CheckVocabulary(XmlNode n, ValidationResult r)
        {
            if (n.NodeType == XmlNodeType.Element)
            {
                var ns = n.NamespaceURI ?? "";
                if (ns == BlockSelector.MadCapNs)
                {
                    // fine — MadCap elements pass vocabulary; MatchElements guards their identity
                }
                else if (ns.Length == 0)
                {
                    if (!AllowedHtml.Contains(n.LocalName))
                        r.Errors.Add("Unknown element <" + n.LocalName + ">");
                }
                else
                {
                    r.Errors.Add("Element <" + n.Name + "> in unexpected namespace " + ns);
                }
                foreach (XmlNode c in n.ChildNodes) CheckVocabulary(c, r);
            }
        }

        private const string LinkReason = "it added, changed or removed a link";
        private const string EmbeddedReason = "it added, changed or removed an image, video or other embedded item";
        private const string SettingReason = "it added, changed or removed formatting or other settings";
        private const string CommentReason = "it added or changed a hidden comment or code";

        private static void Refuse(ValidationResult r, string reason, string error)
        {
            r.Errors.Add(error);
            if (reason != null && r.Refusal == null) r.Refusal = "House Style didn't use this suggestion because " + reason + ".";
        }

        private static IEnumerable<XmlElement> Elements(IEnumerable<XmlNode> nodes)
        {
            foreach (var n in nodes)
            {
                var e = n as XmlElement;
                if (e == null) continue;
                yield return e;
                foreach (var c in Elements(e.ChildNodes.Cast<XmlNode>())) yield return c;
            }
        }

        private static bool IsDeclaration(XmlAttribute a) { return a.Prefix == "xmlns" || a.Name == "xmlns"; }
        private static bool IsClass(XmlAttribute a) { return a.NamespaceURI.Length == 0 && a.LocalName == "class"; }
        private static bool IsCondition(XmlAttribute a) { return a.NamespaceURI == BlockSelector.MadCapNs && a.LocalName == "conditions"; }
        private static string[] Tokens(string value) { return value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries); }

        /// <summary>
        /// A class may be used on an element name the original already used it on, so no suggestion can bring in a class that
        /// restyles or hides text. New namespace declarations and condition values are refused.
        /// </summary>
        private static void CheckAttributes(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var classes = new HashSet<string>(StringComparer.Ordinal);
            var declarations = new HashSet<string>(StringComparer.Ordinal) { "xmlns:MadCap=" + BlockSelector.MadCapNs };
            var conditions = new HashSet<string>(StringComparer.Ordinal);
            foreach (var o in Elements(original))
                foreach (XmlAttribute a in o.Attributes)
                {
                    if (IsDeclaration(a)) declarations.Add(a.Name + "=" + a.Value);
                    else if (IsClass(a)) foreach (var c in Tokens(a.Value)) classes.Add(o.Name + " " + c);
                    else if (IsCondition(a)) conditions.Add(a.Value);
                }

            foreach (var e in Elements(proposed))
                foreach (XmlAttribute a in e.Attributes)
                {
                    var bad = IsDeclaration(a) ? !declarations.Contains(a.Name + "=" + a.Value)
                            : IsClass(a) ? Tokens(a.Value).Any(c => !classes.Contains(e.Name + " " + c))
                            : IsCondition(a) && !conditions.Contains(a.Value);
                    if (bad) Refuse(r, SettingReason, "Introduced an attribute the original did not have: " + a.Name + "=\"" + a.Value + "\" on <" + e.Name + ">");
                }
        }

        /// <summary>Comments, processing instructions, CDATA and the like must each be one of the original's, in the same place.</summary>
        private static void CheckOtherNodes(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var had = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var n in OtherNodes(original)) Count(had, Place(n));
            foreach (var n in OtherNodes(proposed))
            {
                var key = Place(n);
                int left;
                if (had.TryGetValue(key, out left) && left > 0) had[key] = left - 1;
                else Refuse(r, CommentReason, "Introduced or altered a " + n.NodeType + " node.");
            }
        }

        private static IEnumerable<XmlNode> OtherNodes(IEnumerable<XmlNode> nodes)
        {
            foreach (var n in nodes)
            {
                if (n.NodeType == XmlNodeType.Element)
                    foreach (var c in OtherNodes(n.ChildNodes.Cast<XmlNode>())) yield return c;
                else if (n.NodeType != XmlNodeType.Text && n.NodeType != XmlNodeType.Whitespace && n.NodeType != XmlNodeType.SignificantWhitespace)
                    yield return n;
            }
        }

        private static string Place(XmlNode n)
        {
            var parent = n.ParentNode as XmlElement;
            return n.NodeType + "|" + n.OuterXml + (parent == null ? "" : "|" + parent.Name + "|" + VisibleText(parent));
        }

        /// <summary>An element that carries more than layout: what it is, what it carries, and what it shows.</summary>
        private sealed class Carrier
        {
            public string Key, Label, Text, Reason;
            public bool IsLink, Used;
        }

        private static List<Carrier> Carriers(IList<XmlNode> nodes)
        {
            var result = new List<Carrier>();
            foreach (var e in Elements(nodes))
            {
                var madCap = e.NamespaceURI == BlockSelector.MadCapNs;
                var embedded = !madCap && Embedded.Contains(e.LocalName);
                var image = !madCap && e.LocalName == "img";
                var link = madCap ? e.LocalName == "xref" : e.LocalName == "a";
                var parts = new List<string>();
                foreach (XmlAttribute a in e.Attributes)
                {
                    if (IsDeclaration(a)) continue;
                    // MadCap and embedded elements stay exactly as they are.
                    if (!madCap && !embedded)
                    {
                        if (IsClass(a) || (a.NamespaceURI.Length == 0 && Addable.Contains(a.LocalName))) continue;
                        // A condition may move to another tag (p to li); CheckConditionPlacement holds it to its text.
                        if (IsCondition(a) && !image && !link) continue;
                        // Numbering that carries on after a split list.
                        if (a.NamespaceURI == BlockSelector.MadCapNs && a.LocalName == "continue" && (e.LocalName == "ol" || e.LocalName == "ul") &&
                            (a.Value == "true" || a.Value == "false")) continue;
                    }
                    parts.Add((a.NamespaceURI == BlockSelector.MadCapNs ? "MadCap:" + a.LocalName : a.Name) + "=\"" + a.Value + "\"");
                }
                if (!madCap && !embedded && !image && parts.Count == 0) continue;
                parts.Sort(StringComparer.Ordinal);
                var label = (madCap ? "MadCap:" : "") + e.LocalName + (parts.Count == 0 ? "" : "[" + string.Join(" ", parts.ToArray()) + "]");
                result.Add(new Carrier
                {
                    Key = e.NamespaceURI + "|" + label, Label = label, Text = VisibleText(e), IsLink = link,
                    Reason = link ? LinkReason : embedded || image ? EmbeddedReason : madCap ? null : SettingReason
                });
            }
            return result;
        }

        /// <summary>
        /// Pairs the carriers one to one, so none can be added, copied or removed: same name and attributes, and the same text
        /// first. A link must keep its text exactly; another element may be reworded as long as half of its words stay and half
        /// of the new words are its own, so its settings can't move to other text.
        /// </summary>
        private static void MatchElements(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var had = Carriers(original);
            var have = Carriers(proposed);
            foreach (var exact in new[] { true, false })
                foreach (var now in have)
                {
                    if (now.Used) continue;
                    var was = had.FirstOrDefault(c => !c.Used && c.Key == now.Key && (exact ? c.Text == now.Text : !c.IsLink && Similar(c.Text, now.Text)));
                    if (was != null) was.Used = now.Used = true;
                }
            foreach (var c in had.Where(c => !c.Used)) Refuse(r, c.Reason, "Dropped or altered: " + c.Label);
            foreach (var c in have.Where(c => !c.Used))
                Refuse(r, c.Reason, (c.Label.StartsWith("MadCap:", StringComparison.Ordinal) ? "Introduced a MadCap element" : "Introduced an element") +
                                    " that was not in the original, or copied or moved one: " + c.Label);
        }

        private static bool Similar(string was, string now)
        {
            var a = WordsOf(was);
            var b = WordsOf(now);
            var shared = a.Count(b.Contains);
            return shared > 0 && shared * 2 >= a.Count && shared * 2 >= b.Count;
        }

        private static HashSet<string> WordsOf(string text)
        {
            return new HashSet<string>(Word.Matches(text).Cast<Match>().Select(m => m.Value.ToLowerInvariant()), StringComparer.Ordinal);
        }

        /// <summary>The text the element shows, with variables by name and comments left out.</summary>
        private static string VisibleText(XmlNode n)
        {
            var sb = new StringBuilder();
            AppendText(n, sb);
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }

        private static void AppendText(XmlNode n, StringBuilder sb)
        {
            foreach (XmlNode c in n.ChildNodes)
            {
                var e = c as XmlElement;
                if (e != null)
                {
                    if (e.NamespaceURI == BlockSelector.MadCapNs && e.LocalName == "variable") sb.Append('[').Append(e.GetAttribute("name")).Append(']');
                    AppendText(e, sb);
                }
                else if (c.NodeType == XmlNodeType.Text || c.NodeType == XmlNodeType.Whitespace || c.NodeType == XmlNodeType.SignificantWhitespace) sb.Append(c.Value);
            }
        }

        private static Dictionary<string, int> Conditions(IList<XmlNode> nodes)
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var e in Elements(nodes))
                foreach (XmlAttribute a in e.Attributes)
                    if (IsCondition(a)) Count(d, a.Value);
            return d;
        }

        private static void Count(Dictionary<string, int> d, string key)
        {
            int c; d.TryGetValue(key, out c); d[key] = c + 1;
        }

        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}']{2,}", RegexOptions.Compiled);

        /// <summary>
        /// Refuses a proposal in which a condition now marks other text than before. Per condition value, compares the words
        /// only it marked (and only the unmarked text had) before and after: rewording is fine, but when at least half of the
        /// marked words are now unmarked, or half of the words it marks now come from unmarked text, the condition has moved.
        /// </summary>
        private static void CheckConditionPlacement(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var before = ConditionTexts(original);
            var after = ConditionTexts(proposed);
            foreach (var cond in before.Keys)
            {
                if (cond.Length == 0) continue;
                Words now;
                if (!after.TryGetValue(cond, out now) || now.In.Count == 0) continue;   // dropped altogether: the condition count reports it
                var was = before[cond];
                var markedOnly = new HashSet<string>(was.In.Where(w => !was.Out.Contains(w)));
                var unmarkedOnly = new HashSet<string>(was.Out.Where(w => !was.In.Contains(w)));
                var leaked = markedOnly.Count(w => now.Out.Contains(w) && !now.In.Contains(w));
                var captured = unmarkedOnly.Count(w => now.In.Contains(w) && !now.Out.Contains(w));
                var moved = (markedOnly.Count > 0 && leaked > 0 && leaked * 2 >= markedOnly.Count)
                            || (captured > 0 && captured * 2 >= now.In.Count);
                if (!moved) continue;
                r.Errors.Add("Moved a condition: MadCap:conditions=\"" + cond + "\" marked \"" + Clip(was.Text) + "\", but in the suggestion it marks \"" +
                             Clip(now.Text) + "\". A condition decides which output shows the text, so this would change what readers see. " +
                             "Ask again, or make this change yourself.");
            }
        }

        private sealed class Words
        {
            public readonly HashSet<string> In = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> Out = new HashSet<string>(StringComparer.Ordinal);
            public string Text = "";
        }

        /// <summary>Per condition value: the words inside elements carrying it, the words outside them, and the marked text.</summary>
        private static Dictionary<string, Words> ConditionTexts(IList<XmlNode> nodes)
        {
            var runs = new List<KeyValuePair<string, HashSet<string>>>();
            foreach (var n in nodes) CollectRuns(n, new HashSet<string>(StringComparer.Ordinal), runs);
            var all = new HashSet<string>(runs.SelectMany(x => x.Value), StringComparer.Ordinal);
            var d = new Dictionary<string, Words>(StringComparer.Ordinal);
            foreach (var cond in all)
            {
                var w = new Words();
                var text = new StringBuilder();
                foreach (var run in runs)
                {
                    var inside = run.Value.Contains(cond);
                    foreach (Match m in Word.Matches(run.Key)) (inside ? w.In : w.Out).Add(m.Value.ToLowerInvariant());
                    if (inside) text.Append(run.Key);
                }
                w.Text = Regex.Replace(text.ToString(), @"\s+", " ").Trim();
                d[cond] = w;
            }
            return d;
        }

        private static void CollectRuns(XmlNode n, HashSet<string> conds, List<KeyValuePair<string, HashSet<string>>> runs)
        {
            if (n.NodeType == XmlNodeType.Text || n.NodeType == XmlNodeType.CDATA || n.NodeType == XmlNodeType.SignificantWhitespace || n.NodeType == XmlNodeType.Whitespace)
            {
                runs.Add(new KeyValuePair<string, HashSet<string>>(n.Value ?? "", conds));
                return;
            }
            if (n.NodeType != XmlNodeType.Element) return;
            var here = conds;
            var attr = n.Attributes == null ? null : n.Attributes["conditions", BlockSelector.MadCapNs];
            if (attr != null && attr.Value.Trim().Length > 0)
            {
                here = new HashSet<string>(conds, StringComparer.Ordinal);
                here.Add(attr.Value);
            }
            foreach (XmlNode c in n.ChildNodes) CollectRuns(c, here, runs);
        }

        private static string Clip(string s)
        {
            return s.Length > 60 ? s.Substring(0, 57) + "…" : s;
        }

        private static int TextLength(IList<XmlNode> nodes)
        {
            var len = 0;
            foreach (var n in nodes) len += (n.InnerText ?? "").Length;
            return len;
        }
    }
}

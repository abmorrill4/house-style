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
        /// <summary>What to tell the model when it is asked again: which protected element or text to return exactly.</summary>
        public List<string> Corrections { get; private set; }
        public ValidationResult() { Errors = new List<string>(); Warnings = new List<string>(); Corrections = new List<string>(); }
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
        /// to the element that has it in the original. <c>class</c> and conditions have their own rule, see <see cref="MatchMarks"/>.
        /// </summary>
        private static readonly HashSet<string> Addable = new HashSet<string>(StringComparer.Ordinal)
        {
            "colspan","rowspan","span","scope","start","type","title","alt","lang","dir"
        };

        public static ValidationResult Validate(IList<XmlNode> original, IList<XmlNode> proposed)
        {
            var r = new ValidationResult();
            if (proposed == null || proposed.Count == 0) { r.Errors.Add("Model returned no blocks."); return r; }

            CheckCharacters(proposed, r);
            if (!r.IsValid) return r;   // nothing below can write out such a character to compare it
            if (proposed.All(n => n.InnerText.Trim().Length == 0) && original.Any(n => n.InnerText.Trim().Length > 0)) r.Errors.Add("The suggestion has no text.");
            else if (Elements(proposed).Count(IsEmptyParagraph) > Elements(original).Count(IsEmptyParagraph)) r.Errors.Add("The suggestion has an empty paragraph.");

            // 1. element vocabulary / namespaces, namespace declarations, comments and other nodes
            foreach (var p in proposed) CheckVocabulary(p, r);
            CheckDeclarations(original, proposed, r);
            CheckOtherNodes(original, proposed, r);

            // 2. every element that carries more than layout corresponds to exactly one element of the original, and back;
            //    a class or condition marks the text it marked
            MatchElements(original, proposed, r);
            MatchMarks(original, proposed, r);
            CheckConditions(original, proposed, r);
            MatchCode(original, proposed, r);

            // 3. sanity: wildly different size suggests the model answered in prose instead of editing
            var lenBefore = TextLength(original);
            var lenAfter = TextLength(proposed);
            if (lenBefore > 200 && lenAfter > lenBefore * 3)
                r.Warnings.Add("Replacement is more than 3x the original length (" + lenBefore + " → " + lenAfter + " chars).");
            if (lenBefore > 200 && lenAfter < lenBefore / 4)
                r.Warnings.Add("Replacement is less than a quarter of the original length (" + lenBefore + " → " + lenAfter + " chars).");

            return r;
        }

        /// <summary>
        /// The elements a suggestion has to return as they are, for the request to list: every one that carries more than layout,
        /// a class or a condition. One inside another that is listed isn't listed again.
        /// </summary>
        public static IList<XmlNode> Protected(IList<XmlNode> blocks)
        {
            var result = new List<XmlNode>();
            foreach (var e in Elements(blocks))
            {
                var marked = e.Attributes.Cast<XmlAttribute>().Any(a => IsClass(a) || IsCondition(a));
                // Blocks are not listed: a paragraph with a class can still be split, which the request says in words.
                if (Blocks.Contains(e.LocalName) || (!marked && !IsItem(e) && Kept(e).Count == 0)) continue;
                var listed = false;
                for (var p = e.ParentNode; p != null && !listed; p = p.ParentNode) listed = result.Contains(p);
                if (!listed) result.Add(e);
            }
            return result;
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

        private static readonly HashSet<string> Paragraphs = new HashSet<string>(StringComparer.Ordinal) { "p", "li", "h1", "h2", "h3", "h4", "h5", "h6", "dt", "dd" };

        private static bool IsEmptyParagraph(XmlElement e)
        {
            return Paragraphs.Contains(e.LocalName) && e.InnerText.Trim().Length == 0 && !Elements(e.ChildNodes.Cast<XmlNode>()).Any(IsItem);
        }

        private static void CheckCharacters(IList<XmlNode> proposed, ValidationResult r)
        {
            foreach (var n in proposed)
                if (!XmlChars.Fine(n.Value) || !XmlChars.Fine(n.InnerText) || Elements(new[] { n }).Any(e => e.Attributes.Cast<XmlAttribute>().Any(a => !XmlChars.Fine(a.Value))))
                    { r.Errors.Add("Remove the characters that can't be saved in a topic."); return; }
        }

        private static readonly HashSet<string> CodeNames = new HashSet<string>(StringComparer.Ordinal) { "code", "kbd", "samp", "var", "pre" };

        /// <summary>
        /// Words that the original has only under a condition can be internal, so the suggestion has them only under the same
        /// condition. <see cref="MatchMarks"/> sees that the marked text is still there, not that it was also copied out.
        /// </summary>
        private static void CheckConditions(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var had = WordsByCondition(original);
            var moved = new List<string>();
            foreach (var word in WordsByCondition(proposed))
            {
                HashSet<string> before;
                if (had.TryGetValue(word.Key, out before) && !before.Contains("") && !word.Value.IsSubsetOf(before)) moved.Add(word.Key);
            }
            if (moved.Count == 0) return;
            Refuse(r, MarkThing, true, "Moved words out of a condition: " + Clip(string.Join(" ", moved.ToArray())));
            r.Corrections.Add("These words may be used only inside the element whose MadCap:conditions they had: " + string.Join(", ", moved.ToArray()) + ".");
        }

        /// <summary>Each word with the conditions it is under, "" for none.</summary>
        private static Dictionary<string, HashSet<string>> WordsByCondition(IEnumerable<XmlNode> nodes)
        {
            var words = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in nodes) AddWords(n, new string[0], words);
            return words;
        }

        /// <summary>Words that say nothing by themselves, so a new sentence may use one that was only under a condition.</summary>
        private static readonly HashSet<string> SmallWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a", "an", "and", "are", "as", "at", "be", "but", "by", "can", "do", "does", "for", "from", "has", "have", "how", "if", "in", "into", "is", "it", "its",
            "no", "not", "of", "on", "or", "so", "that", "the", "their", "them", "then", "there", "these", "they", "this", "to", "up", "was", "we", "what", "when",
            "which", "will", "with", "you", "your"
        };

        /// <summary>A word with what follows its apostrophes: Sam's, don't, O'Hara.</summary>
        private static readonly Regex Word = new Regex(@"\w+(?:['’]\w+)*");

        /// <summary>The words in a text that say something: Sam for "Sam's", you for "you've", O and Hara for "O'Hara", and none for "don't".</summary>
        private static IEnumerable<string> TellingWords(string text)
        {
            foreach (Match m in Word.Matches(text))
            {
                if (Regex.IsMatch(m.Value, @"n['’]t$", RegexOptions.IgnoreCase)) continue;
                foreach (var part in Regex.Replace(m.Value, @"['’](?:s|d|m|ll|re|ve)$", "", RegexOptions.IgnoreCase).Split('\'', '’'))
                    if (!SmallWords.Contains(part)) yield return part;
            }
        }

        // The conditions of what the text is in count only inside the nodes given: outside them they are the same for all of it.
        private static void AddWords(XmlNode at, ICollection<string> above, Dictionary<string, HashSet<string>> words)
        {
            var tags = new SortedSet<string>(above, StringComparer.Ordinal);
            if (at is XmlElement)
                foreach (var tag in ((XmlElement)at).GetAttribute("conditions", BlockSelector.MadCapNs).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    if (tag.Trim().Length > 0) tags.Add(tag.Trim());
            var key = string.Join(",", tags.ToArray());
            foreach (XmlNode c in at.ChildNodes)
            {
                if (c.NodeType == XmlNodeType.Element) { AddWords(c, tags, words); continue; }
                if (!IsText(c) && c.NodeType != XmlNodeType.CDATA) continue;
                foreach (var word in TellingWords(c.Value))
                {
                    HashSet<string> under;
                    if (!words.TryGetValue(word, out under)) words[word] = under = new HashSet<string>(StringComparer.Ordinal);
                    under.Add(key);
                }
            }
        }

        /// <summary>What the reader types or reads as code comes back word for word, in any place. More of it is fine.</summary>
        private static void MatchCode(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var have = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var e in Elements(proposed).Where(IsCode)) Count(have, CodeText(e));
            foreach (var e in Elements(original).Where(IsCode))
            {
                var key = CodeText(e);
                int left;
                if (have.TryGetValue(key, out left) && left > 0) { have[key] = left - 1; continue; }
                Refuse(r, "text formatted as code", false, "Dropped or altered code: " + Clip(VisibleText(e)));
                r.Corrections.Add("The " + e.LocalName + " text '" + VisibleText(e) + "' was changed or removed. Return it exactly.");
            }
        }

        /// <summary>The code to compare. Line breaks and spaces count only where the reader sees them, in pre.</summary>
        private static string CodeText(XmlElement e) { return e.LocalName == "pre" ? "pre " + e.InnerText.Replace("\r\n", "\n").Trim('\n') : Content(e, false); }

        private static bool IsCode(XmlElement e) { return e.NamespaceURI.Length == 0 && CodeNames.Contains(e.LocalName) && e.InnerText.Trim().Length > 0; }

        private const string LinkThing = "a link";
        private const string EmbeddedThing = "an image, video or other embedded item";
        private const string SettingThing = "formatting or other settings";
        private const string MarkThing = "a style class or condition";
        private const string CommentThing = "a hidden comment or code";

        /// <summary>Elements whose edges separate words, so line breaks between them in the answer don't matter.</summary>
        private static readonly HashSet<string> Blocks = new HashSet<string>(StringComparer.Ordinal)
        {
            "p","h1","h2","h3","h4","h5","h6","ul","ol","li","dl","dt","dd","table","thead","tbody","tfoot","tr","th","td",
            "caption","div","blockquote","pre","section","article","aside","nav","header","footer","figure","figcaption","br"
        };

        /// <summary>The elements a class or condition may move between, with its text unchanged.</summary>
        private static readonly HashSet<string> Movable = new HashSet<string>(StringComparer.Ordinal) { "p","li","ul","ol","tr","td" };

        private static void Refuse(ValidationResult r, string thing, bool moved, string error)
        {
            r.Errors.Add(error);
            if (thing == null || r.Refusal != null) return;
            r.Refusal = "House Style didn't use this suggestion because it " +
                        (moved ? "moved or copied " + thing + ", or changed its text." : "added, changed or removed " + thing + ".");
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

        /// <summary>A suggestion declares no namespace the original didn't.</summary>
        private static void CheckDeclarations(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var had = new HashSet<string>(StringComparer.Ordinal) { Enc("xmlns:MadCap") + Enc(BlockSelector.MadCapNs) };
            foreach (var e in Elements(original))
                foreach (XmlAttribute a in e.Attributes)
                    if (IsDeclaration(a)) had.Add(Enc(a.Name) + Enc(a.Value));
            foreach (var e in Elements(proposed))
                foreach (XmlAttribute a in e.Attributes)
                    if (IsDeclaration(a) && !had.Contains(Enc(a.Name) + Enc(a.Value)))
                        Refuse(r, SettingThing, false, "Introduced an attribute the original did not have: " + a.Name + " on <" + e.Name + ">");
        }

        /// <summary>Comments, processing instructions, CDATA and the like are the original's, each in the same place, all of them.</summary>
        private static void CheckOtherNodes(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var had = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var n in OtherNodes(original)) Count(had, Place(n));
            foreach (var n in OtherNodes(proposed))
            {
                var key = Place(n);
                int left;
                if (had.TryGetValue(key, out left) && left > 0) had[key] = left - 1;
                else Refuse(r, CommentThing, false, "Introduced or altered a " + n.NodeType + " node.");
            }
            if (had.Values.Any(left => left > 0)) Refuse(r, CommentThing, false, "Dropped or altered a comment or other hidden node.");
        }

        private static IEnumerable<XmlNode> OtherNodes(IEnumerable<XmlNode> nodes)
        {
            foreach (var n in nodes)
            {
                if (n.NodeType == XmlNodeType.Element)
                    foreach (var c in OtherNodes(n.ChildNodes.Cast<XmlNode>())) yield return c;
                else if (!IsText(n))
                    yield return n;
            }
        }

        private static bool IsText(XmlNode n)
        {
            return n.NodeType == XmlNodeType.Text || n.NodeType == XmlNodeType.Whitespace || n.NodeType == XmlNodeType.SignificantWhitespace;
        }

        private static string Place(XmlNode n)
        {
            var parent = n.ParentNode as XmlElement;
            return Enc(n.NodeType.ToString()) + Enc(n.OuterXml) + (parent == null ? "" : Enc(parent.Name) + Content(parent, false));
        }

        /// <summary>Length first, so no value can pass for two, or for part of the next.</summary>
        private static string Enc(string s) { return s.Length + ":" + s; }

        /// <summary>MadCap elements, images and embedded content: what they are is part of the content around them.</summary>
        private static bool IsItem(XmlElement e)
        {
            return e.NamespaceURI == BlockSelector.MadCapNs || IsEmbedded(e);
        }

        /// <summary>A picture, video or other item the reader sees that has no words.</summary>
        internal static bool IsEmbedded(XmlNode n) { return n.LocalName == "img" || Embedded.Contains(n.LocalName); }

        /// <summary>
        /// The parsed values an element must keep. MadCap and embedded elements keep every attribute. Other elements keep all but
        /// the Addable ones, class and condition (see <see cref="MatchMarks"/>) and the numbering of a split list.
        /// </summary>
        private static List<XmlAttribute> Kept(XmlElement e)
        {
            var whole = e.NamespaceURI == BlockSelector.MadCapNs || Embedded.Contains(e.LocalName);
            var result = new List<XmlAttribute>();
            foreach (XmlAttribute a in e.Attributes)
            {
                if (IsDeclaration(a)) continue;
                if (!whole)
                {
                    if (IsClass(a) || IsCondition(a) || (a.NamespaceURI.Length == 0 && Addable.Contains(a.LocalName))) continue;
                    if (a.NamespaceURI == BlockSelector.MadCapNs && a.LocalName == "continue" && (e.LocalName == "ol" || e.LocalName == "ul") &&
                        (a.Value == "true" || a.Value == "false")) continue;
                }
                result.Add(a);
            }
            return result.OrderBy(a => a.NamespaceURI, StringComparer.Ordinal).ThenBy(a => a.LocalName, StringComparer.Ordinal).ToList();
        }

        private static string Key(XmlElement e)
        {
            return Enc(e.NamespaceURI) + Enc(e.LocalName) + string.Concat(Kept(e).Select(a => Enc(a.NamespaceURI) + Enc(a.LocalName) + Enc(a.Value)).ToArray());
        }

        private static string Label(XmlElement e)
        {
            var parts = Kept(e).Select(a => (a.NamespaceURI == BlockSelector.MadCapNs ? "MadCap:" + a.LocalName : a.Name) + "=\"" + a.Value + "\"").ToArray();
            return (e.NamespaceURI == BlockSelector.MadCapNs ? "MadCap:" : "") + e.LocalName + (parts.Length == 0 ? "" : "[" + string.Join(" ", parts) + "]");
        }

        /// <summary>
        /// What an element holds, whitespace collapsed: its text and the items in it. With <paramref name="everyElement"/>
        /// (links), the other child elements too.
        /// </summary>
        private static string Content(XmlElement e, bool everyElement, bool keepNoBreak = false)
        {
            var sb = new StringBuilder();
            AppendContent(e, everyElement, sb);
            return Regex.Replace(sb.ToString(), @"\s+",
                m => keepNoBreak && m.Value.All(c => c == '\u00A0' || c == '\u2007' || c == '\u202F') ? "\u00A0" : " ").Trim();
        }

        private static void AppendContent(XmlElement parent, bool everyElement, StringBuilder sb)
        {
            foreach (XmlNode c in parent.ChildNodes)
            {
                if (IsText(c) || c.NodeType == XmlNodeType.CDATA) { sb.Append(c.Value); continue; }
                var e = c as XmlElement;
                if (e == null) continue;
                var block = Blocks.Contains(e.LocalName);
                var named = IsItem(e) || everyElement;
                if (block) sb.Append(' ');
                if (named) sb.Append('\u0001').Append(IsItem(e) ? Key(e) : Enc(e.Name));
                AppendContent(e, everyElement, sb);
                if (named) sb.Append('\u0002');
                if (block) sb.Append(' ');
            }
        }

        /// <summary>The text a writer sees, for messages.</summary>
        private static string VisibleText(XmlElement e)
        {
            return Regex.Replace(e.InnerText, @"\s+", " ").Trim();
        }

        /// <summary>An element that carries more than layout.</summary>
        private sealed class Carrier
        {
            public string Key, Label, Content, Thing, Text, Xml;
            public bool Link, Used;
        }

        private static List<Carrier> Carriers(IList<XmlNode> nodes)
        {
            var result = new List<Carrier>();
            foreach (var e in Elements(nodes))
            {
                if (!IsItem(e) && Kept(e).Count == 0) continue;
                var madCap = e.NamespaceURI == BlockSelector.MadCapNs;
                var link = madCap ? e.LocalName == "xref" : e.LocalName == "a";
                result.Add(new Carrier
                {
                    Key = Key(e), Label = Label(e), Content = Content(e, link), Link = link, Text = VisibleText(e),
                    Xml = XhtmlFragment.Serialize(new XmlNode[] { e }).Trim(),
                    Thing = link ? LinkThing : !madCap && IsItem(e) ? EmbeddedThing : madCap ? null : SettingThing
                });
            }
            return result;
        }

        /// <summary>
        /// Pairs the carriers one to one, so none can be added, copied or removed: same name, same values and the same content.
        /// </summary>
        private static void MatchElements(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var had = Carriers(original);
            var have = Carriers(proposed);
            foreach (var now in have)
            {
                var was = had.FirstOrDefault(c => !c.Used && c.Key == now.Key && c.Content == now.Content);
                if (was != null) was.Used = now.Used = true;
            }
            foreach (var c in have.Where(c => !c.Used))
                Refuse(r, c.Thing, had.Any(o => o.Key == c.Key),
                       (c.Label.StartsWith("MadCap:", StringComparison.Ordinal) ? "Introduced a MadCap element" : "Introduced an element") +
                       " that was not in the original, or copied, moved or rewrote one: " + c.Label);
            foreach (var c in had.Where(c => !c.Used))
            {
                Refuse(r, c.Thing, false, "Dropped or altered: " + c.Label);
                var reworded = c.Link && have.Any(o => !o.Used && o.Key == c.Key && o.Text != c.Text);
                r.Corrections.Add(reworded ? "The link text '" + c.Text + "' was changed. Return it exactly."
                                           : "This was changed or removed. Return it exactly: " + c.Xml);
            }
            // Something extra, with every original accounted for, is a copy or an addition.
            if (r.Corrections.Count == 0)
                foreach (var c in have.Where(c => !c.Used)) r.Corrections.Add("Don't add or copy this: " + c.Xml);
        }

        /// <summary>One class name or condition on one element.</summary>
        private sealed class Mark
        {
            public string Id, Attribute, Element, Content, Text;
            /// <summary><see cref="Content"/>, position for position, with a space that does not break a line kept as one.</summary>
            public string Breaks;
            public XmlElement Node;
            public bool IsCondition, Used;
            public bool Splittable { get { return Element == "p" || Element == "li"; } }
            public bool Piece { get { return Splittable || Element == "ul" || Element == "ol"; } }
        }

        private static List<Mark> Marks(IList<XmlNode> nodes)
        {
            var result = new List<Mark>();
            foreach (var e in Elements(nodes))
                foreach (XmlAttribute a in e.Attributes)
                {
                    var condition = IsCondition(a);
                    if (!condition && !IsClass(a)) continue;
                    var values = condition ? new[] { a.Value } : a.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
                    foreach (var value in values.Where(v => v.Trim().Length > 0))
                        result.Add(new Mark
                        {
                            Id = (condition ? "c" : "s") + value, IsCondition = condition,
                            Attribute = (condition ? "MadCap:conditions" : "class") + "=\"" + value + "\"",
                            Node = e, Element = e.LocalName, Text = VisibleText(e),
                            Content = (IsItem(e) ? Key(e) : "") + Content(e, false),
                            Breaks = (IsItem(e) ? Key(e) : "") + Content(e, false, true)
                        });
                }
            return result;
        }

        /// <summary>
        /// A class or condition marks the same text as before: never more, less or other text. The one allowance is a paragraph or
        /// list item split into several paragraphs, list items or lists, where every piece carries it and the pieces together hold the original's text.
        /// </summary>
        private static void MatchMarks(IList<XmlNode> original, IList<XmlNode> proposed, ValidationResult r)
        {
            var had = Marks(original);
            var have = Marks(proposed);
            foreach (var sameElement in new[] { true, false })
                foreach (var was in had.Where(m => !m.Used))
                {
                    var now = have.FirstOrDefault(m => !m.Used && m.Id == was.Id && m.Content == was.Content &&
                        (m.Element == was.Element || (!sameElement && Movable.Contains(m.Element) && Movable.Contains(was.Element))));
                    if (now != null) was.Used = now.Used = true;
                }
            foreach (var was in had.Where(m => !m.Used && m.Splittable))
                MatchPieces(was, Pieces(have, was.Id));

            foreach (var id in had.Concat(have).Where(m => !m.Used).Select(m => m.Id).Distinct().ToList())
            {
                var was = had.FirstOrDefault(m => !m.Used && m.Id == id);
                var now = have.FirstOrDefault(m => !m.Used && m.Id == id);
                var moved = now != null && had.Any(m => m.Id == id);
                var error = was != null && now != null && was.IsCondition
                    ? "Moved a condition: " + was.Attribute + " marked \"" + Clip(was.Text) + "\", but in the suggestion it marks \"" + Clip(now.Text) +
                      "\". A condition decides which output shows the text, so this would change what readers see. Ask again, or make this change yourself."
                    : was != null ? "Dropped or altered: " + was.Attribute : "Introduced or copied: " + now.Attribute;
                Refuse(r, MarkThing, moved, error);
                r.Corrections.Add(was == null ? "Don't add or copy " + now.Attribute + "."
                                  : was.Splittable ? "Keep " + was.Attribute + " on every piece of the text '" + was.Text + "', and keep its words and punctuation exactly as they are."
                                  : "The text marked " + was.Attribute + " was changed: '" + was.Text + "'. Return it exactly, with that mark.");
            }
        }

        /// <summary>
        /// The elements that can be pieces of a split: never one inside another, or around or inside one already paired, so no
        /// text counts twice.
        /// </summary>
        private static List<Mark> Pieces(List<Mark> have, string id)
        {
            var same = have.Where(m => m.Id == id).ToList();
            var free = same.Where(m => !m.Used && m.Piece).ToList();
            return free.Where(m => !free.Any(o => IsInside(m.Node, o.Node)) &&
                                   !same.Any(o => o.Used && (IsInside(m.Node, o.Node) || IsInside(o.Node, m.Node)))).ToList();
        }

        private static bool IsInside(XmlNode inner, XmlNode outer)
        {
            for (var p = inner.ParentNode; p != null; p = p.ParentNode)
                if (p == outer) return true;
            return false;
        }

        private static void MatchPieces(Mark was, List<Mark> pieces)
        {
            var whole = was.Content;
            for (var start = 0; start < pieces.Count; start++)
            {
                int at = 0, next = start;
                while (next < pieces.Count && at < whole.Length)
                {
                    if (was.Breaks[at] == ' ') at++;
                    // A new piece starts between words: at a space, or after a full stop that needs none (Chinese, Japanese).
                    else if (next > start && "。！？".IndexOf(whole[at - 1]) < 0) break;
                    var piece = pieces[next].Content;
                    if (piece.Length == 0 || string.CompareOrdinal(whole, at, piece, 0, piece.Length) != 0 || at + piece.Length > whole.Length) break;
                    at += piece.Length;
                    next++;
                }
                if (at != whole.Length || next == start) continue;
                was.Used = true;
                for (var i = start; i < next; i++) pieces[i].Used = true;
                return;
            }
        }

        private static void Count(Dictionary<string, int> d, string key)
        {
            int c; d.TryGetValue(key, out c); d[key] = c + 1;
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

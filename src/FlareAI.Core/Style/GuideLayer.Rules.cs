using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;

namespace FlareAI.Core.Style
{
    /// <summary>
    /// The rule formats Add Rule reads and writes. All of them are read by older versions too: a Good column, an
    /// "Only in topics tagged" column or line, a "Why:" line, class="rule-term" and class="level-…" add to the formats.
    /// </summary>
    public sealed partial class GuideLayer
    {
        /// <summary>The column heading (and bullet line) that limits a rule to topics with one of the condition tags listed.</summary>
        public const string TopicsHeading = "Only in topics tagged";
        /// <summary>The class of a row that writes a term one way.</summary>
        public const string TermClass = "rule-term";
        private const string LevelClass = "level-";

        private static readonly Regex WhyLine = new Regex(@"^Why:\s*", RegexOptions.IgnoreCase);
        private static readonly Regex TopicsLine = new Regex("^" + TopicsHeading + @":\s*", RegexOptions.IgnoreCase);

        private static List<string> TagList(string s)
        {
            return (s ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
        }

        internal static string TopicNote(List<string> topics)
        {
            return topics.Count == 0 ? "" : "  (only in topics tagged " + string.Join(", ", topics.ToArray()) + ")";
        }

        private static bool HasClass(XmlElement el, string name)
        {
            return el.GetAttribute("class").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Contains(name);
        }

        private static void SetClass(XmlElement el, Func<string, bool> remove, string add)
        {
            var classes = el.GetAttribute("class").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Where(c => !remove(c)).ToList();
            if (add != null) classes.Add(add);
            if (classes.Count == 0) el.RemoveAttribute("class");
            else el.SetAttribute("class", string.Join(" ", classes.ToArray()));
        }

        private static string LevelFromClass(XmlElement el)
        {
            return Severities.FirstOrDefault(s => HasClass(el, LevelClass + s));
        }

        /// <summary>What a rule bullet carries besides its words and examples.</summary>
        private static void BulletRule(GuideRule item, XmlElement li)
        {
            item.Level = LevelFromClass(li);
            var examples = ExampleNodes(li);
            XmlElement node;
            if (examples.TryGetValue("Why", out node)) item.Why = ExampleText(node);
            if (examples.TryGetValue(TopicsHeading, out node)) item.Topics = TagList(ExampleText(node));
        }

        // ---- reading a rule back ---------------------------------------------------------------------------

        /// <summary>The columns of a lint table, as the loader finds them.</summary>
        private sealed class Columns
        {
            public int Avoid, Pattern, Use, Level, Why, Example, Good, Topics;

            public static Columns Of(IList<string> heads)
            {
                var h = heads.Select(x => x.ToLowerInvariant()).ToList();
                Func<string[], int> col = names => { for (var i = 0; i < h.Count; i++) foreach (var n in names) if (h[i].StartsWith(n)) return i; return -1; };
                if (col(new[] { "role name" }) >= 0) return null;
                int term = col(new[] { "term", "when" }), prose = col(new[] { "rule", "guidance" });
                if (term >= 0 && prose >= 0 && term != prose) return null;
                var c = new Columns
                {
                    Avoid = col(new[] { "avoid" }), Pattern = col(new[] { "pattern" }), Use = col(new[] { "use", "prefer", "write" }),
                    Level = col(new[] { "severity", "level" }), Why = col(new[] { "why", "reason", "note" }), Example = col(new[] { "example" }),
                    Good = col(new[] { "good" }), Topics = col(new[] { TopicsHeading.ToLowerInvariant() })
                };
                return (c.Avoid >= 0 || c.Pattern >= 0) && c.Use >= 0 ? c : null;
            }

            public bool Takes(RuleDraft d) { return d.Form == RuleForms.Pattern ? Avoid < 0 : Avoid >= 0; }
        }

        /// <summary>
        /// The rule with this id in topic <paramref name="file"/> as the Add Rule window edits it, or null when it isn't
        /// there any more or is written another way (a Term/Rule row, a Rule/Setting row).
        /// </summary>
        public RuleDraft ReadRule(string id, string file, string text)
        {
            var item = Find(id, file, text);
            return item == null ? null : DraftOf(item);
        }

        private RuleDraft DraftOf(GuideRule item)
        {
            var el = item.Element;
            if (el.LocalName == "li")
            {
                var nodes = ExampleNodes(el);
                Func<string, string> line = k => { XmlElement n; return nodes.TryGetValue(k, out n) ? ExampleText(n) : ""; };
                return new RuleDraft
                {
                    Form = RuleForms.Guideline, Text = OwnWords(el), Level = item.Level ?? Severity.Warning,
                    Why = line("Why"), Bad = line("Bad"), Good = line("Good"), Topics = new List<string>(item.Topics)
                };
            }
            if (el.LocalName != "tr") return null;
            var col = Columns.Of(HeadsOf(el));
            if (col == null) return null;
            var cells = Cells(el);
            Func<int, string> cell = i => i >= 0 && i < cells.Count ? TextOf(cells[i]) : "";
            var level = Severity.Normalize(cell(col.Level));
            var marked = HasClass(el, TermClass);
            var avoid = RuleDraft.Split(cell(col.Avoid));
            // A row whose every word differs from the replacement only in capitals writes a term one way, marked or not.
            var capitals = avoid.Count > 0 && cell(col.Use).Length > 0 && avoid.All(a => string.Equals(a, cell(col.Use), StringComparison.OrdinalIgnoreCase));
            var d = new RuleDraft
            {
                Form = col.Avoid < 0 ? RuleForms.Pattern : marked || capitals ? RuleForms.Term : RuleForms.Word,
                Use = cell(col.Use), Level = Severities.Contains(level) ? level : Severity.Warning,
                Why = cell(col.Why), Bad = cell(col.Example), Good = cell(col.Good), Topics = TagList(cell(col.Topics))
            };
            if (d.Form == RuleForms.Pattern) d.Pattern = cell(col.Pattern);
            else d.Words = string.Join(", ", avoid.ToArray());
            // A marked row's capital variants were generated; another row keeps every spelling it lists.
            if (d.Form == RuleForms.Term)
                d.Words = string.Join(", ", (marked ? avoid.Except(RuleDraft.CapitalVariants(d.Use)) : avoid.Where(a => a != d.Use)).ToArray());
            return d;
        }

        // ---- writing ---------------------------------------------------------------------------------------

        /// <summary>
        /// Rewrites the rule <see cref="ReadRule"/> read as <paramref name="draft"/> and saves its topic; the rule keeps its
        /// id, and cells the window doesn't show are left alone. <paramref name="opened"/> is what <see cref="ReadRule"/>
        /// gave when the editing started: when any part of the rule differs from it now, someone else changed the rule and
        /// nothing is written. Returns the topic, or null when the rule changed or isn't there any more.
        /// </summary>
        public string UpdateRule(string id, string file, string text, RuleDraft opened, RuleDraft draft)
        {
            if (opened == null) throw new ArgumentNullException("opened");
            if (draft == null) throw new ArgumentNullException("draft");
            var item = Find(id, file, text);
            if (item == null) return null;
            var now = DraftOf(item);
            if (now == null || !Same(now, opened)) return null;
            var problem = draft.Problem(false, now);
            if (problem != null) throw new ArgumentException(problem);
            var before = now.Normalize();
            var d = draft.Normalize();
            if (RuleDraft.SameTags(before.Topics, d.Topics)) d.Topics = before.Topics;   // the window lists them its own way
            var el = item.Element;
            if (before.IsRow != d.IsRow || (before.Form == RuleForms.Pattern) != (d.Form == RuleForms.Pattern))
                throw new ArgumentException("A rule keeps its kind. Delete it and add a new one.");
            if (Same(before, d)) return item.Source;   // nothing to write
            return SaveRule(item, () =>
            {
                if (el.LocalName == "tr") FillRow(el, d, before);
                else FillBullet(el, d, before);
            });
        }

        private static bool Same(RuleDraft a, RuleDraft b)
        {
            return a.Form == b.Form && a.Words == b.Words && a.Use == b.Use && a.Pattern == b.Pattern && a.Text == b.Text &&
                   a.Level == b.Level && a.Why == b.Why && a.Bad == b.Bad && a.Good == b.Good && a.Topics.SequenceEqual(b.Topics);
        }

        /// <summary>
        /// Holds the topic's lock file while a rule is added or edited, so two writers on one guide don't drop each other's
        /// rule.
        /// </summary>
        internal static IDisposable LockTopic(string path)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)));
            for (var tries = 0; ; tries++)
            {
                try { return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)   // taken, or being deleted
                {
                    if (tries >= 100) throw new GuideWriteException(path, ex);
                    Thread.Sleep(50);
                }
            }
        }

        private static RuleDraft Checked(RuleDraft draft)
        {
            if (draft == null) throw new ArgumentNullException("draft");
            var problem = draft.Problem(false);
            if (problem != null) throw new ArgumentException(problem);
            return draft.Normalize();
        }

        /// <summary>
        /// Adds the rule to the topic <paramref name="path"/> (created when missing), after giving the topic's rules their
        /// permanent keys so none of them changes its id. Returns the new rule's key.
        /// </summary>
        public static string AddRuleTo(string path, RuleDraft draft, string title = "From our content")
        {
            var d = Checked(draft);
            GuideCopy.RefuseWrite(path);
            using (LockTopic(path))
                return Insert(path, new[] { d }, title);
        }

        /// <summary>Adds many rules to one topic. Every rule is checked before any is written.</summary>
        public static void AddRulesTo(string path, IList<RuleDraft> drafts, string title)
        {
            if (drafts.Count == 0) return;
            var rules = drafts.Select(Checked).ToList();
            GuideCopy.RefuseWrite(path);
            using (LockTopic(path))
                Insert(path, rules, title);
        }

        /// <summary>Returns the key of the last rule added.</summary>
        private static string Insert(string path, IList<RuleDraft> rules, string title)
        {
            try
            {
                var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
                if (File.Exists(path))
                {
                    var existing = new GuideLayer { Name = "guide", Path = folder };
                    existing.LoadTopic(path);
                    var broken = existing.Problems.FirstOrDefault(p => p.File == path);
                    if (broken != null) throw new InvalidOperationException("House Style couldn't read " + path + ", so it wasn't changed. " + broken.Message);
                    existing.AssignKeys(path);
                }
                else Directory.CreateDirectory(folder);
                var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
                if (File.Exists(path)) SafeXml.Load(doc, path);
                else SafeXml.LoadXml(doc, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\">\r\n<head><title>" +
                                          title + "</title></head>\r\n<body>\r\n<h1>" + title + "</h1>\r\n</body>\r\n</html>");
                var body = BlockSelector.FindBody(doc) as XmlElement;
                if (body == null) throw new InvalidOperationException(path + " has no body, so it wasn't changed.");

                var rnd = new Random(Guid.NewGuid().GetHashCode());
                var taken = new HashSet<string>(doc.SelectNodes("//@id").Cast<XmlNode>().Select(n => n.Value), StringComparer.Ordinal);
                string key = null;
                foreach (var d in rules)
                {
                    do key = "k" + Base36(rnd.Next(36 * 36 * 36, 36 * 36 * 36 * 36));
                    while (!taken.Add(KeyPrefix + key));

                    if (d.IsRow) AddRow(body, d, key);
                    else AddBullet(body, d, key);
                }
                Save(doc, path);
                return key;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException) { throw new GuideWriteException(path, ex); }
        }

        private static XmlElement Element(XmlElement parent, string name, string text = null)
        {
            var e = parent.OwnerDocument.CreateElement(name, parent.NamespaceURI);
            if (text != null) e.InnerText = text;
            return e;
        }

        private static XmlElement Append(XmlElement parent, XmlElement child)
        {
            parent.AppendChild(child);
            parent.AppendChild(parent.OwnerDocument.CreateWhitespace("\r\n"));
            return child;
        }

        /// <summary>False when the element would pick up a scope from its own condition tags or a tagged heading above it.</summary>
        private static bool Unscoped(XmlElement el)
        {
            if (el.HasAttribute("conditions", BlockSelector.MadCapNs)) return false;
            var heading = el.SelectSingleNode("preceding::*[local-name()='h2' or local-name()='h3' or local-name()='h4'][1]") as XmlElement;
            return heading == null || !heading.HasAttribute("conditions", BlockSelector.MadCapNs);
        }

        private static List<XmlElement> Rows(XmlElement table) { return table.SelectNodes(".//*[local-name()='tr']").Cast<XmlElement>().ToList(); }

        private static void AddRow(XmlElement body, RuleDraft d, string key)
        {
            XmlElement header = null, table = null;
            foreach (XmlElement t in body.SelectNodes(".//*[local-name()='table']"))
            {
                var first = Rows(t).FirstOrDefault(r => Cells(r).Any(c => TextOf(c).Length > 0));
                if (first == null || !Unscoped(t)) continue;
                var found = Columns.Of(Cells(first).Select(c => TextOf(c)).ToList());
                if (found != null && found.Takes(d)) { table = t; header = first; break; }
            }
            if (table == null)
            {
                Append(body, Element(body, "h2", d.Form == RuleForms.Pattern ? "Patterns" : "Terms"));
                table = Element(body, "table");
                header = Element(table, "tr");
                foreach (var h in new[] { d.Form == RuleForms.Pattern ? "Pattern" : "Avoid", "Use", "Severity", "Why", "Example", "Good" })
                    header.AppendChild(Element(header, "th", h));
                Append(table, header);
                Append(body, table);
            }
            var rows = Rows(table);
            var last = rows[rows.Count - 1];
            var row = Element(table, "tr");
            row.SetAttribute("id", KeyPrefix + key);
            var parent = (XmlElement)last.ParentNode;
            if (parent.LocalName == "thead") parent = table;   // a new row is never a heading row
            for (var i = Cells(header).Count; i > 0; i--) row.AppendChild(Element(row, "td", ""));
            Append(parent, row);
            FillRow(row, d, null);
        }

        /// <summary>The index of a column, adding it (an empty cell in every other row) when the table has none.</summary>
        private static int Column(XmlElement row, int index, string heading)
        {
            if (index >= 0) return index;
            XmlNode table = row;
            while (table != null && table.LocalName != "table") table = table.ParentNode;
            var rows = Rows((XmlElement)table);
            var header = rows.First(r => Cells(r).Any(c => TextOf(c).Length > 0));
            index = Cells(header).Count;
            foreach (var r in rows)
            {
                if (r == header) r.AppendChild(Element(r, "th", heading));
                else r.AppendChild(Element(r, "td", ""));
            }
            return index;
        }

        private static void SetCell(XmlElement row, int index, string value)
        {
            var cells = Cells(row);
            while (cells.Count <= index) { var td = Element(row, "td", ""); row.AppendChild(td); cells.Add(td); }
            if (TextOf(cells[index]) == value) return;   // an unchanged cell keeps its formatting
            cells[index].InnerText = value;
            KeepRuns((XmlElement)cells[index]);
        }

        /// <summary>A table cell or example line whose runs of spaces are kept when the guide is read back.</summary>
        private static void KeepRuns(XmlElement e)
        {
            if (e.InnerText.Contains("  ")) e.SetAttribute("space", "http://www.w3.org/XML/1998/namespace", "preserve");
        }

        /// <param name="before">What the row said, when it is being edited: only what changed is written.</param>
        private static void FillRow(XmlElement row, RuleDraft d, RuleDraft before)
        {
            var col = Columns.Of(HeadsOf(row));
            if (col == null) throw new ArgumentException("This rule's table has changed. Open it in Flare.");
            Action<int, string, string, string> set = (index, heading, value, was) =>
            {
                if (before != null && value == was || index < 0 && value.Length == 0) return;
                SetCell(row, Column(row, index, heading), value);
            };
            Func<RuleDraft, string> avoid = x => x == null ? null : string.Join(", ", x.AvoidList().ToArray());
            Func<RuleDraft, Func<RuleDraft, string>, string> old = (x, of) => x == null ? null : of(x);
            if (d.Form == RuleForms.Pattern) set(col.Pattern, "Pattern", d.Pattern, old(before, x => x.Pattern));
            else set(col.Avoid, "Avoid", avoid(d), before != null && before.Form == d.Form ? avoid(before) : null);
            set(col.Use, "Use", d.Use, old(before, x => x.Use));
            set(col.Level, "Severity", d.Level, old(before, x => x.Level));
            set(col.Why, "Why", d.Why, old(before, x => x.Why));
            set(col.Example, "Example", d.Bad, old(before, x => x.Bad));
            set(col.Good, "Good", d.Good, old(before, x => x.Good));
            set(col.Topics, TopicsHeading, string.Join(", ", d.Topics.ToArray()), old(before, x => string.Join(", ", x.Topics.ToArray())));
            // Only a change of the words marks or unmarks the row: changing a level must not change what a row flags.
            if (before == null || before.Form != d.Form || before.Use != d.Use || avoid(before) != avoid(d))
                SetClass(row, c => c == TermClass, d.Form == RuleForms.Term ? TermClass : null);
        }

        private static void AddBullet(XmlElement body, RuleDraft d, string key)
        {
            var list = body.SelectNodes("./*[local-name()='ul']").Cast<XmlElement>().LastOrDefault();
            if (list != null)
            {
                // A "Bad:" paragraph after a list belongs to its last bullet; another bullet would take it over.
                XmlNode next = list.NextSibling;
                while (next != null && next.NodeType != XmlNodeType.Element) next = next.NextSibling;
                if (!Unscoped(list) || next != null && AfterListLine.IsMatch(TextOf(next))) list = null;
            }
            if (list == null)
            {
                Append(body, Element(body, "h2", "Conventions"));
                list = Append(body, Element(body, "ul"));
            }
            var li = Element(list, "li");
            li.SetAttribute("id", KeyPrefix + key);
            Append(list, li);
            FillBullet(li, d, null);
        }

        private static void FillBullet(XmlElement li, RuleDraft d, RuleDraft before)
        {
            if (before == null || d.Text != before.Text)
            {
                var keep = new HashSet<XmlNode>(ExampleNodes(li).Values);
                foreach (var c in li.ChildNodes.Cast<XmlNode>().Where(c => !IsList(c) && !keep.Contains(c)).ToList()) li.RemoveChild(c);
                li.InsertBefore(li.OwnerDocument.CreateTextNode(d.Text), li.FirstChild);
            }
            Action<string, string, string> line = (kind, value, was) =>
            {
                if (before != null && value == was) return;
                XmlElement node;
                ExampleNodes(li).TryGetValue(kind, out node);
                if (value.Length == 0) { if (node != null) RemoveWithEmptyList(node); return; }
                if (node == null)
                {
                    var nested = li.ChildNodes.Cast<XmlNode>().OfType<XmlElement>().FirstOrDefault(IsList) ?? (XmlElement)li.AppendChild(Element(li, "ul"));
                    node = (XmlElement)nested.AppendChild(Element(nested, "li"));
                }
                node.InnerText = kind + ": " + value;
                KeepRuns(node);
            };
            line("Why", d.Why, before == null ? null : before.Why);
            line("Bad", d.Bad, before == null ? null : before.Bad);
            line("Good", d.Good, before == null ? null : before.Good);
            line(TopicsHeading, string.Join(", ", d.Topics.ToArray()), before == null ? null : string.Join(", ", before.Topics.ToArray()));
            if (before == null || d.Level != before.Level) SetClass(li, c => c.StartsWith(LevelClass, StringComparison.Ordinal), LevelClass + d.Level);
        }
    }
}

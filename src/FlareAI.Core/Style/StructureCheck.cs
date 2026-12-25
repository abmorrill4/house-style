using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;

namespace FlareAI.Core.Style
{
    /// <summary>One built-in structure check as a rule: its citable id, its legacy name (what <see cref="StructureCheck.Of"/> sets on a finding), its text and its default level.</summary>
    public sealed class StructureRule
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Statement { get; set; }
        public string Level { get; set; }
        /// <summary>Plain lowercase phrases that name the check in ordinary words, matched against an AI issue's name and explanation.</summary>
        public string[] Terms { get; set; }
    }

    /// <summary>
    /// Accessibility, structure and white-label checks a text linter can't see: images without alt text, skipped heading
    /// levels, a second h1, tables without a header row, link text that doesn't say where it goes, and hard-coded
    /// phone numbers, email addresses and URLs (in white-label docs these belong in variables). Each finding is
    /// anchored on nearby text so Go to can select it; fixing it is the author's call (Kind "manual").
    /// </summary>
    public static class StructureCheck
    {
        private static readonly Regex Phone = new Regex(@"(?<!\d)(?:\+?1[ .-]?)?(?:\(\d{3}\)\s?|\d{3}[ .-])\d{3}[ .-]\d{4}(?!\d)", RegexOptions.Compiled);
        private static readonly Regex Email = new Regex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+", RegexOptions.Compiled);
        private static readonly Regex Url = new Regex(@"\b(?:https?://|www\.)[^\s<>""]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly HashSet<string> VagueLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "here", "click here", "this link", "link", "more", "read more", "learn more", "this page", "this", "go", "details" };

        /// <summary>The built-in checks, in the order <see cref="Of"/> makes them. Their levels are the defaults Of sets.</summary>
        public static readonly ReadOnlyCollection<StructureRule> Rules = new ReadOnlyCollection<StructureRule>(new List<StructureRule>
        {
            new StructureRule { Id = "structure:alt-text", Name = "Structure.AltText", Level = "error", Statement = "Images have alt text. Describe what each one shows, or mark it decorative.", Terms = new[] { "alt text", "alternative text", "alt attribute" } },
            new StructureRule { Id = "structure:one-h1", Name = "Structure.OneH1", Level = "warning", Statement = "A topic has one h1, its title. Other headings are h2 or lower.", Terms = new[] { "one h1", "second h1", "more than one h1", "multiple h1", "single h1" } },
            new StructureRule { Id = "structure:heading-order", Name = "Structure.HeadingOrder", Level = "warning", Statement = "Headings go down one level at a time.", Terms = new[] { "heading order", "heading level", "heading jump", "heading hierarchy", "skipped heading", "skips a level", "skipped a level", "skips from h" } },
            new StructureRule { Id = "structure:table-header", Name = "Structure.TableHeader", Level = "warning", Statement = "Tables have a header row of th cells.", Terms = new[] { "table header", "header row", "header cell", "th cell" } },
            new StructureRule { Id = "structure:link-text", Name = "Structure.LinkText", Level = "warning", Statement = "Link text says where the link goes.", Terms = new[] { "link text", "vague link", "descriptive link", "click here" } },
            new StructureRule { Id = "structure:hard-coded", Name = "Structure.HardCoded", Level = "suggestion", Statement = "Phone numbers, email addresses and URLs are variables in white-label docs, not typed in.", Terms = new[] { "hard coded", "hardcoded" } },
        });

        /// <summary>The built-in rule with this id or name (matched exactly, ignoring case), or null.</summary>
        public static StructureRule Find(string idOrName)
        {
            if (string.IsNullOrEmpty(idOrName)) return null;
            return Rules.FirstOrDefault(r => string.Equals(r.Id, idOrName, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Name, idOrName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The id of the built-in rule with this id or name; the input unchanged when no built-in rule matches it.</summary>
        public static string IdOf(string idOrName)
        {
            var rule = Find(idOrName);
            return rule == null ? idOrName : rule.Id;
        }

        /// <summary>True when an AI issue repeats this built-in check: it cites the rule by id or name, or its name and explanation use the check's own words.</summary>
        public static bool Names(StructureRule rule, StyleFinding ai)
        {
            if (rule == null || ai == null) return false;
            var cited = Find(ai.RuleId) ?? Find(ai.Rule);
            if (cited != null && string.Equals(cited.Id, rule.Id, StringComparison.OrdinalIgnoreCase)) return true;
            if (rule.Terms == null) return false;
            var text = " " + Regex.Replace((ai.Rule + " " + ai.Suggestion).ToLowerInvariant(), "[^a-z0-9]+", " ") + " ";
            foreach (var term in rule.Terms)
            {
                var t = Regex.Replace((term ?? "").ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();
                if (t.Length > 0 && text.Contains(" " + t + " ")) return true;
            }
            return false;
        }

        /// <summary>
        /// Gives each built-in finding its rule id, then applies the Rule/Setting tables: "off" drops the finding, a level
        /// changes its level. Other findings (AI findings, or a name no built-in rule has) pass through unchanged.
        /// </summary>
        /// <param name="settingOf">What the guides and the project say about a rule, by id and name (Composition.SettingOf).</param>
        public static List<StyleFinding> Settle(IEnumerable<StyleFinding> found, Func<string, string, string> settingOf)
        {
            var kept = new List<StyleFinding>();
            foreach (var f in found)
            {
                var rule = f.Source == "structure" ? Find(f.Rule) : null;
                if (rule == null) { kept.Add(f); continue; }
                f.RuleId = rule.Id;
                var setting = settingOf(rule.Id, rule.Name);
                if (setting == "off") continue;
                if (setting != null && GuideLayer.Severities.Contains(setting)) f.Severity = setting;
                kept.Add(f);
            }
            return kept;
        }

        /// <summary>The built-in checks as a guide layer named "structure": one rule per check, a lint row that never fires on text, so the tables can turn it off or re-level it.</summary>
        public static GuideLayer Layer()
        {
            var items = new List<GuideRule>();
            var rules = new List<LintRule>();
            foreach (var r in Rules)
            {
                items.Add(new GuideRule { Id = r.Id, Layer = "structure", Section = "Structure and accessibility", Page = "Structure and accessibility", Text = r.Statement, IsLint = true });
                rules.Add(new LintRule { Id = r.Id, LocalName = r.Name.Substring("Structure.".Length), Layer = "structure", Severity = r.Level, Action = "flag" });
            }
            return GuideLayer.InCode("structure", items, rules);
        }

        public static List<StyleFinding> Of(IList<XmlNode> blocks)
        {
            var found = new List<StyleFinding>();
            var lastLevel = 0;
            var h1s = 0;
            foreach (var block in blocks)
            {
                foreach (var el in CurrentElements(block))
                {
                    var name = el.LocalName.ToLowerInvariant();
                    if (name == "img")
                    {
                        var alt = el.GetAttribute("alt");
                        if (alt.Trim().Length == 0 && el.GetAttribute("role") != "presentation")
                            AddImage(found, el, "This image has no alt text: describe what it shows (or mark it decorative) for screen readers.");
                    }
                    else if (name.Length == 2 && name[0] == 'h' && char.IsDigit(name[1]))
                    {
                        var level = name[1] - '0';
                        if (level == 1 && ++h1s > 1) Add(found, el, "Structure.OneH1", "warning", "A topic has one h1 (its title); make this an h2.");
                        if (lastLevel > 0 && level > lastLevel + 1)
                            Add(found, el, "Structure.HeadingOrder", "warning", "Heading jumps from h" + lastLevel + " to h" + level + ": use h" + (lastLevel + 1) + " so screen readers and the TOC keep the outline.");
                        lastLevel = level;
                    }
                    else if (name == "table")
                    {
                        if (CurrentElements(el).All(e => e.LocalName != "th"))
                            Add(found, el, "Structure.TableHeader", "warning", "This table has no header row: use th cells for column headings so screen readers can announce them.");
                    }
                    else if (name == "a" || (name == "xref" && el.NamespaceURI == BlockSelector.MadCapNs))
                    {
                        var text = LinkTextOf(el);
                        if (VagueLinks.Contains(text))
                            Add(found, el, "Structure.LinkText", "warning", "Link text \"" + text + "\" doesn't say where it goes: name the destination.");
                    }
                }
                foreach (var run in TextRuns.Of(new List<XmlNode> { block }))
                {
                    if (InsideLink(run)) continue;
                    foreach (var pair in new[] { new KeyValuePair<Regex, string>(Phone, "phone number"), new KeyValuePair<Regex, string>(Email, "email address"), new KeyValuePair<Regex, string>(Url, "URL") })
                        foreach (Match m in pair.Key.Matches(run.Value))
                        {
                            var f = FindingLocator.ForSpan(run, m.Index, m.Length, null, TextRuns.BlockOf(run));
                            Set(f, "Structure.HardCoded", "suggestion", "Hard-coded " + pair.Value + ": in white-label docs, insert a variable so each client's value shows.");
                            found.Add(f);
                        }
                }
            }
            return found;
        }

        /// <summary>
        /// The block and its elements in document order, without pending tracked deletions and what is inside them: a
        /// deleted image or heading is not in the topic any more.
        /// </summary>
        public static IEnumerable<XmlElement> CurrentElements(XmlNode block)
        {
            return Current(block, TrackedChanges.RemoveIds(block.OwnerDocument));
        }

        private static IEnumerable<XmlElement> Current(XmlNode n, HashSet<string> removed)
        {
            var el = n as XmlElement;
            if (el == null || TrackedChanges.IsDeleted(el, removed)) yield break;
            yield return el;
            foreach (XmlNode c in el.ChildNodes)
                foreach (var e in Current(c, removed)) yield return e;
        }

        /// <summary>A link's text as the check reads it and quotes it.</summary>
        public static string LinkTextOf(XmlElement link) { return Squash(CurrentText(link)).TrimEnd('.', '!'); }

        /// <summary>The node's text as it reads now, without pending tracked deletions.</summary>
        private static string CurrentText(XmlNode n)
        {
            return string.Concat(AcceptedView.Of(new List<XmlNode> { n }).Select(v => v.InnerText).ToArray());
        }

        private static bool InsideLink(XmlNode n)
        {
            for (var p = n.ParentNode; p != null; p = p.ParentNode)
                if (p.LocalName == "a" || p.LocalName == "xref") return true;
            return false;
        }

        /// <summary>Anchors on the element's own text, or the nearest text before it (an image has none).</summary>
        private static void Add(List<StyleFinding> found, XmlElement el, string rule, string severity, string message)
        {
            var runs = TextRuns.Of(new List<XmlNode> { el });
            XmlText run = runs.Count > 0 ? runs[0] : null;
            if (run == null)
            {
                // The last text before the element in its block, else the block's first text. A block with no text at
                // all (an image in its own paragraph, the usual Flare pattern) anchors on the nearest text in the topic.
                var block = TextRuns.BlockOf(el) ?? el;
                if (TextRuns.Of(new List<XmlNode> { block }).TrueForAll(t => t.Value.Trim().Length == 0))
                    block = BlockSelector.FindBody(el.OwnerDocument) ?? block;
                var order = new List<XmlNode>();
                Walk(block, order);
                var at = order.IndexOf(el);
                var editable = new HashSet<XmlNode>(TextRuns.Of(new List<XmlNode> { block }));   // not text in a pending deletion, which no check can find again
                foreach (var n in order)
                {
                    var t = n as XmlText;
                    if (t == null || t.Value.Trim().Length == 0 || !editable.Contains(t)) continue;
                    if (order.IndexOf(n) < at || run == null) run = t;
                    if (order.IndexOf(n) > at) break;
                }
            }
            if (run == null) return;
            var text = run.Value;
            var start = text.Length - text.TrimStart().Length;
            var length = Math.Min(60, text.Trim().Length);
            if (length == 0) return;
            var f = FindingLocator.ForSpan(run, start, length, null, TextRuns.BlockOf(run));
            Set(f, rule, severity, message);
            found.Add(f);
        }

        /// <summary>
        /// A missing alt text issue is about the image: it is named by its file name, Go To selects the image, and the card
        /// shows its file name and any title or caption. The text next to the image still anchors the issue for the checks
        /// that follow text (ignore, exempt),, so a topic with no text at all has no issue, as before.
        /// </summary>
        private static void AddImage(List<StyleFinding> found, XmlElement img, string message)
        {
            var before = found.Count;
            Add(found, img, "Structure.AltText", "error", message);
            if (found.Count == before) return;   // a topic with no text at all has nothing to anchor an issue on, as before
            var f = found[found.Count - 1];
            var src = img.GetAttribute("src");
            var name = FileName(src);
            // index counts deleted images, as TryLocateImage does. What the writer reads ("image 1 of 2") doesn't.
            var removed = TrackedChanges.RemoveIds(img.OwnerDocument);
            var index = 0; var same = 0; var nth = 0; var current = 0; var all = 0;
            foreach (var other in FindingLocator.ImagesOf(img.OwnerDocument))
            {
                var gone = TrackedChanges.IsGone(other, removed);
                if (other == img) { index = same; nth = current; }
                if (other.GetAttribute("src") == src) { same++; if (!gone) current++; }
                if (!gone && string.Equals(FileName(other.GetAttribute("src")), name, StringComparison.OrdinalIgnoreCase)) all++;
            }
            f.ImageSrc = src;
            f.ImageIndex = index;
            f.ImageDetail = Detail(img);
            f.Title = name == null ? "Alt text for an image" : "Alt text for \"" + name + "\"";
            if (all > 1)
            {
                var words = Words(TextRuns.BlockOf(img));
                f.Title += words.Length > 0 ? " in \"" + words + "\"" : " (image " + (nth + 1) + " of " + current + ")";
            }
        }

        /// <summary>The file name of an image path as written (the part after the last slash, without a query), or null when there is none.</summary>
        public static string FileName(string src)
        {
            if (string.IsNullOrEmpty(src)) return null;
            var s = src;
            var cut = s.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0) s = s.Substring(0, cut);
            s = s.Substring(s.LastIndexOfAny(new[] { '/', '\\' }) + 1);
            try { s = Uri.UnescapeDataString(s); } catch (UriFormatException) { }
            return s.Length == 0 ? null : s;
        }

        private static string Words(XmlNode block)
        {
            if (block == null) return "";
            var text = Squash(CurrentText(block));
            if (text.Length <= 30) return text;
            var cut = text.LastIndexOf(' ', 30);
            return text.Substring(0, cut > 10 ? cut : 30).TrimEnd(',', ';', '.') + "...";
        }

        /// <summary>The image's title attribute, else the text of a caption next to it (a figcaption, or a paragraph styled as a caption), else null.</summary>
        private static string Detail(XmlElement img)
        {
            var title = Regex.Replace(img.GetAttribute("title"), @"\s+", " ").Trim();
            if (title.Length > 0) return title;
            var removed = TrackedChanges.RemoveIds(img.OwnerDocument);
            for (XmlNode p = img.ParentNode; p != null && p.NodeType == XmlNodeType.Element && p.LocalName != "body"; p = p.ParentNode)
            {
                if (p.LocalName == "figure")
                {
                    var cap = p.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == "figcaption" && !TrackedChanges.IsDeleted(c, removed));
                    if (cap != null) return Squash(CurrentText(cap));
                }
            }
            var block = TextRuns.BlockOf(img);
            if (block == null) return null;
            foreach (var forward in new[] { true, false })
            {
                var e = forward ? block.NextSibling : block.PreviousSibling;
                while (e != null && (e.NodeType != XmlNodeType.Element || TrackedChanges.IsDeleted(e, removed))) e = forward ? e.NextSibling : e.PreviousSibling;
                var el = e as XmlElement;
                if (el != null && el.GetAttribute("class").IndexOf("caption", StringComparison.OrdinalIgnoreCase) >= 0 && Squash(CurrentText(el)).Length > 0) return Squash(CurrentText(el));
            }
            return null;
        }

        private static string Squash(string s) { return Regex.Replace(s ?? "", @"\s+", " ").Trim(); }

        private static void Set(StyleFinding f, string rule, string severity, string message)
        {
            f.Source = "structure"; f.Layer = "structure"; f.Rule = rule; f.Severity = severity; f.Suggestion = message; f.Replacement = null;
        }

        private static void Walk(XmlNode n, List<XmlNode> order)
        {
            order.Add(n);
            foreach (XmlNode c in n.ChildNodes) Walk(c, order);
        }
    }
}

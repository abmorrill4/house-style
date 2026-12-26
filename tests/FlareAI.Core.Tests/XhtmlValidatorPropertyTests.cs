using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>Random changes to real corpus blocks: what the validator accepts and what it refuses.</summary>
    public class XhtmlValidatorPropertyTests
    {
        private static readonly List<string> Fragments = LoadFragments();

        private static List<string> LoadFragments()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (!File.Exists(Path.Combine(dir.FullName, "FlareAI.sln"))) dir = dir.Parent;
            var result = new List<string>();
            foreach (var file in Directory.GetFiles(Path.Combine(dir.FullName, "corpus", "v2"), "*.htm", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                XmlDocument doc;
                try { doc = SafeXml.Load(file, true); }
                catch (XmlException) { continue; }
                var body = BlockSelector.FindBody(doc);
                if (body == null) continue;
                var blocks = body.ChildNodes.OfType<XmlElement>().ToList();
                for (var i = 0; i + 3 <= blocks.Count; i += 3)
                {
                    var three = blocks.GetRange(i, 3);
                    if (three.Any(b => b.SelectNodes("descendant-or-self::*[@*]").Count > 0))
                        result.Add(XhtmlFragment.Serialize(AcceptedView.Of(three.Cast<XmlNode>().ToList())));
                }
            }
            var random = new Random(1);
            return result.OrderBy(x => random.Next()).Take(600).ToList();
        }

        private static List<XmlNode> Parse(string fragment) { return XhtmlFragment.ParseInto(fragment, new XmlDocument { PreserveWhitespace = true }).ToList(); }

        private static List<XmlElement> Elements(IList<XmlNode> blocks)
        {
            return blocks.SelectMany(b => b.SelectNodes("descendant-or-self::*").Cast<XmlElement>()).ToList();
        }

        /// <summary>The attributes a suggestion may not add, move or alter. Conditions have their own tests.</summary>
        private static List<XmlAttribute> Fixed(XmlElement e)
        {
            var free = new[] { "class", "colspan", "rowspan", "span", "scope", "start", "type", "title", "alt", "lang", "dir" };
            return e.Attributes.Cast<XmlAttribute>().Where(a => a.Prefix != "xmlns" && a.Name != "MadCap:conditions" && a.Name != "MadCap:continue" &&
                                                               !(a.NamespaceURI.Length == 0 && free.Contains(a.LocalName))).ToList();
        }

        [Fact]
        public void UnchangedReorderedAndRelabelledBlocksAreAccepted()
        {
            Assert.True(Fragments.Count > 100);
            var random = new Random(2);
            var accepted = 0;
            foreach (var fragment in Fragments)
            {
                var original = Parse(fragment);
                var same = XhtmlValidator.Validate(original, Parse(fragment));
                if (same.Errors.Any(e => e.StartsWith("Unknown element", StringComparison.Ordinal))) continue;
                Assert.True(same.IsValid, fragment + "\n" + same);

                var proposed = Parse(fragment);
                proposed.Reverse();
                // Labels on plain HTML elements are free to change. MadCap and embedded elements stay exactly as they are.
                var plain = Elements(proposed).Where(e => e.NamespaceURI.Length == 0 && !new[] { "object", "param", "video", "audio", "source", "iframe" }.Contains(e.LocalName)).ToList();
                if (plain.Count > 0)
                {
                    plain[random.Next(plain.Count)].SetAttribute("title", "More");
                    plain[random.Next(plain.Count)].SetAttribute("lang", "en");
                }
                var r = XhtmlValidator.Validate(original, proposed);
                Assert.True(r.IsValid, fragment + "\n" + r);
                accepted++;
            }
            Assert.True(accepted > 100);
        }

        /// <summary>A style, class or condition that is widened, slid onto other text, copied or dropped.</summary>
        [Fact]
        public void MarkedTextCannotBeWidenedSlidCopiedOrDropped()
        {
            var random = new Random(4);
            var tried = new int[12];
            foreach (var fragment in Fragments)
                for (var round = 0; round < 20; round++)
                {
                    var mark = random.Next(3);
                    var kind = random.Next(4);
                    var original = Parse(fragment);
                    var proposed = Parse(fragment);
                    var before = Elements(original);
                    var after = Elements(proposed);
                    var candidates = Enumerable.Range(0, before.Count).Where(i => before[i].NamespaceURI.Length == 0 && before[i].InnerText.Trim().Length > 0).ToList();
                    if (candidates.Count == 0) continue;
                    var at = candidates[random.Next(candidates.Count)];
                    Mark(before[at], mark);
                    var element = after[at];
                    Mark(element, mark);
                    var others = candidates.Where(i => i != at && after[i].InnerText.Trim() != element.InnerText.Trim()).ToList();
                    switch (kind)
                    {
                        case 0:
                            element.AppendChild(element.OwnerDocument.CreateTextNode(" and more words"));
                            break;
                        case 1:
                        case 2:
                            if (others.Count == 0) continue;
                            var other = after[others[random.Next(others.Count)]];
                            Mark(other, mark);
                            if (kind == 1) Unmark(element, mark);
                            break;
                        default:
                            Unmark(element, mark);
                            break;
                    }
                    tried[mark * 4 + kind]++;
                    var r = XhtmlValidator.Validate(original, proposed);
                    Assert.False(r.IsValid, "mark " + mark + " kind " + kind + "\n" + fragment + "\n" + XhtmlFragment.Serialize(proposed));
                }
            Assert.All(tried, n => Assert.True(n > 20, string.Join(",", tried)));
        }

        private static void Mark(XmlElement e, int mark)
        {
            if (mark == 0) e.SetAttribute("style", "zz");
            else if (mark == 1) e.SetAttribute("class", "zz-mark");
            else e.SetAttribute("conditions", BlockSelector.MadCapNs, "zz.Mark");
        }

        private static void Unmark(XmlElement e, int mark)
        {
            if (mark == 0) e.RemoveAttribute("style");
            else if (mark == 1) e.RemoveAttribute("class");
            else e.RemoveAttribute("conditions", BlockSelector.MadCapNs);
        }

        [Fact]
        public void AddedMovedCopiedOrAlteredContentIsRefused()
        {
            var random = new Random(3);
            var tried = new int[9];
            foreach (var fragment in Fragments)
            {
                var original = Parse(fragment);
                for (var round = 0; round < 30; round++)
                {
                    var proposed = Parse(fragment);
                    var elements = Elements(proposed);
                    var target = elements[random.Next(elements.Count)];
                    var doc = target.OwnerDocument;
                    var carriers = elements.Where(e => Fixed(e).Count > 0).ToList();
                    var source = carriers.Count == 0 ? null : carriers[random.Next(carriers.Count)];
                    var kind = random.Next(9);
                    switch (kind)
                    {
                        case 0:
                            var name = new[] { "style", "onclick", "href", "src", "data-x", "id", "name", "srcdoc", "width" }[random.Next(9)];
                            if (target.HasAttribute(name)) continue;
                            target.SetAttribute(name, "added");
                            break;
                        case 1:
                            if (source == null) continue;
                            Fixed(source)[0].Value += "x";
                            break;
                        case 2:
                            if (source == null || source.LocalName == target.LocalName || target.HasAttribute(Fixed(source)[0].Name)) continue;
                            var moved = Fixed(source)[0];
                            source.Attributes.Remove(moved);
                            target.Attributes.Append(moved);
                            break;
                        case 3:
                            if (source == null || source.ParentNode == null) continue;
                            source.ParentNode.InsertAfter(source.CloneNode(true), source);
                            break;
                        case 4: target.AppendChild(doc.CreateComment(" added ")); break;
                        case 5: target.AppendChild(doc.CreateProcessingInstruction("x", "added")); break;
                        case 6: target.AppendChild(doc.CreateCDataSection("added")); break;
                        case 7:
                            var element = new[] { "script", "iframe", "object", "video", "audio", "source", "param", "img", "form" }[random.Next(9)];
                            target.AppendChild(doc.CreateElement(element));
                            break;
                        default:
                            if (target.HasAttribute("class")) continue;
                            target.SetAttribute("class", "added-class");
                            break;
                    }
                    tried[kind]++;
                    var r = XhtmlValidator.Validate(original, proposed);
                    Assert.False(r.IsValid, "kind " + kind + "\n" + fragment + "\n" + XhtmlFragment.Serialize(proposed));
                }
            }
            Assert.All(tried, n => Assert.True(n > 20, string.Join(",", tried)));
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using FlareAI.Scoring;
using Xunit;

namespace FlareAI.Bench.Tests
{
    public class PositionsTests
    {
        private const string Variable = "General.ProductName", Value = "Acme Relay";

        private static readonly StyleEngine Style = MakeStyle();

        private static StyleEngine MakeStyle()
        {
            var dir = AppDomain.CurrentDomain.BaseDirectory;
            while (!Directory.Exists(Path.Combine(dir, "styleguide"))) dir = Path.GetDirectoryName(dir);
            var guide = Path.Combine(dir, "styleguide");
            return new StyleEngine(new[] { guide }, guide);
        }

        private static string Variables(string name) { return name == Variable ? Value : null; }

        private sealed class Topic
        {
            public XmlDocument Doc;
            public List<XmlNode> Blocks;

            public Topic(string body)
            {
                Doc = Xhtml.Parse("<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><body>" + body + "</body></html>");
                Blocks = Doc.DocumentElement["body"].ChildNodes.Cast<XmlNode>().Where(n => n.NodeType == XmlNodeType.Element).ToList();
            }

            public string Text(string block) { return Xhtml.Extract(Xhtml.Resolve(Doc, block), Variables).Text; }
        }

        private sealed class Placed { public StyleFinding Finding; public Position At; }

        private static List<Placed> Lint(Topic t)
        {
            var runner = new ActionRunner(null, PromptBuilder.For(Style, null), 16000, Style, null, null) { VariableValue = Variables };
            var found = runner.Lint(t.Blocks);
            var at = new Positions(Variables).Lint(t.Blocks, Style, null, found);
            return found.Select((f, i) => new Placed { Finding = f, At = at[i] }).ToList();
        }

        private static List<Placed> Structure(Topic t)
        {
            var found = StructureCheck.Of(t.Blocks);
            var at = new Positions(Variables).Structure(t.Blocks, found);
            return found.Select((f, i) => new Placed { Finding = f, At = at[i] }).ToList();
        }

        /// <summary>The one finding on this text, checked against the block text the labels use.</summary>
        private static Position One(Topic t, string excerpt)
        {
            var p = Assert.Single(Lint(t).Where(x => string.Equals(x.Finding.Excerpt, excerpt, StringComparison.OrdinalIgnoreCase)));
            Assert.NotNull(p.At);
            Assert.Equal(p.Finding.Excerpt, t.Text(p.At.Block).Substring(p.At.Start, p.At.End - p.At.Start));
            return p.At;
        }

        [Fact]
        public void CellNextToACodeBlockIsNotAttributedToTheCodeBlocksLabel()
        {
            var t = new Topic("<pre>curl -X DELETE</pre>\n<table><tbody><tr><td>Delete a queue via the API.</td></tr></tbody></table>");
            var at = One(t, "via");
            Assert.Equal("/html/body/table[1]/tbody[1]/tr[1]/td[1]", at.Block);

            var label = new Label { Id = "p/N1", File = "a.htm", Block = "/html/body/pre[1]", Kind = LabelKind.Exempt };
            var rule = Lint(t).Single(x => x.Finding.Excerpt == "via").Finding.RuleId;
            label.Rules.Add(rule);
            var finding = new ScoreFinding { File = "a.htm", RuleId = rule, Excerpt = "via", Block = at.Block, Start = at.Start, End = at.End };
            Assert.Equal(Outcome.Unscored, Scorer.Score(new[] { label }, new[] { finding }).Findings.Single().Outcome);
        }

        [Fact]
        public void StructureFindingsArePlacedWithoutWhatWasDeleted()
        {
            var t = new Topic("<MadCap:changeData><MadCap:RemoveChange MadCap:id=\"7\" /></MadCap:changeData>"
                + "<table><tr MadCap:changes=\"7\"><th>Name</th></tr><tr><td>Rent</td></tr></table>"
                + "<p>See <a href=\"x.htm\"><MadCap:change MadCap:changes=\"7\">the old </MadCap:change>here</a> now.</p>");

            var found = Structure(t);

            Assert.Equal(new[] { "Structure.TableHeader", "Structure.LinkText" }, found.Select(x => x.Finding.Rule).ToArray());
            Assert.All(found, x => Assert.NotNull(x.At));
        }

        [Fact]
        public void NestedListItemIsItsOwnBlock()
        {
            var t = new Topic("<ol>\n  <li>Open the page.\n    <ul>\n      <li>Utilize the filter.</li>\n    </ul>\n  </li>\n</ol>");
            var at = One(t, "Utilize");
            Assert.Equal("/html/body/ol[1]/li[1]/ul[1]/li[1]", at.Block);
            Assert.Equal(0, at.Start);
        }

        [Fact]
        public void OffsetsCountInlineCodeTextThatTheLinterDoesNotRead()
        {
            var t = new Topic("<p>Run <code>relay --delete-everything</code>   and then\n   utilize the report.</p>");
            var at = One(t, "utilize");
            Assert.Equal("Run relay --delete-everything and then utilize the report.".IndexOf("utilize", StringComparison.Ordinal), at.Start);
        }

        [Fact]
        public void OffsetsCountAVariablesValue()
        {
            var t = new Topic("<p>With <MadCap:variable name=\"" + Variable + "\" /> you can utilize filters.</p>");
            var at = One(t, "utilize");
            Assert.Equal(("With " + Value + " you can ").Length, at.Start);
        }

        [Fact]
        public void RepeatedTextInOneTableLandsInEachCell()
        {
            var t = new Topic("<table><tbody><tr><td>via</td><td>via</td></tr></tbody></table>");
            Assert.Equal(new[] { "/html/body/table[1]/tbody[1]/tr[1]/td[1]", "/html/body/table[1]/tbody[1]/tr[1]/td[2]" },
                Lint(t).Where(x => x.Finding.Excerpt == "via").Select(x => x.At.Block).ToArray());
        }

        [Fact]
        public void StructureFindingsArePlacedOnTheirElements()
        {
            var t = new Topic("<h1>Title</h1>\n<p>Intro.</p>\n<h3>Deep</h3>\n<p><img src=\"a.png\" /></p>\n" +
                "<table><tbody><tr><td><a href=\"x.htm\">here</a></td><td><a href=\"y.htm\">here</a></td></tr></tbody></table>\n<p>Call 555-123-4567 today.</p>");
            var placed = Structure(t).ToDictionary(p => p.Finding.Rule + " " + (p.At == null ? "?" : p.At.Block), p => p.At);
            Assert.Equal(new[]
            {
                "Structure.AltText /html/body/p[2]/img[1]",
                "Structure.HardCoded /html/body/p[3]",
                "Structure.HeadingOrder /html/body/h3[1]",
                "Structure.LinkText /html/body/table[1]/tbody[1]/tr[1]/td[1]",
                "Structure.LinkText /html/body/table[1]/tbody[1]/tr[1]/td[2]",
                "Structure.TableHeader /html/body/table[1]"
            }, placed.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            var phone = placed["Structure.HardCoded /html/body/p[3]"];
            Assert.Equal("555-123-4567", t.Text(phone.Block).Substring(phone.Start, phone.End - phone.Start));
        }
    }
}

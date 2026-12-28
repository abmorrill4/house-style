using System.Linq;
using System.Xml;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class DraftRtfTests
    {
        private static string Rtf(string blocks)
        {
            var doc = new XmlDocument();
            doc.LoadXml("<body>" + blocks + "</body>");
            return DraftRtf.Of(doc.DocumentElement.ChildNodes.Cast<XmlElement>(), name => name == "Sets.Product" ? "Acme" : null, "Segoe UI", 9f, 7000);
        }

        [Fact]
        public void ListItemsHangUnderTheirTextAndNestedListsIndentFurther()
        {
            var rtf = Rtf("<ol><li>One<ul><li>Inside</li></ul></li><li>Two</li></ol>");
            Assert.Contains(@"\fi-360\li840\ri120\tx840\sa60\f0\fs18 1.\tab One\par ", rtf);
            Assert.Contains(@"\fi-360\li1200\ri120\tx1200\sa60\f0\fs18 \bullet\tab Inside\par ", rtf);
            Assert.Contains(@"2.\tab Two\par ", rtf);
        }

        [Fact]
        public void HeadingsTablesAndCodeKeepTheirShape()
        {
            var rtf = Rtf("<h1>Title</h1><h2>More</h2><table><thead><tr><th>Name</th><th>Value</th></tr></thead></table><pre>a {\n  b\\c</pre>");
            Assert.Contains(@"\sb80\sa120\f0\fs27 \b Title\b0\par ", rtf);
            Assert.Contains(@"\sb280\sa120\f0\fs22 \b More\b0\par ", rtf);
            // A table that fits takes the room its words need, not the whole width.
            Assert.Contains(@"\cellx852", rtf);
            Assert.Contains(@"\cellx1692", rtf);
            Assert.Contains(@"\b Name\b0 \cell ", rtf);
            Assert.Contains(@"\f1 a \{\line   b\\c\f0", rtf);
        }

        [Fact]
        public void AWideTableFitsTheWidthAndKeepsShortColumnsWhole()
        {
            var note = string.Join(" ", Enumerable.Repeat("delivered", 30).ToArray());
            var rtf = Rtf("<table><thead><tr><th>Channel</th><th>Arrival time</th><th>Cost</th></tr></thead><tbody><tr><td>Email</td><td>" + note + "</td><td>Free</td></tr></tbody></table>");
            var edges = System.Text.RegularExpressions.Regex.Matches(rtf, @"\\cellx(\d+)").Cast<System.Text.RegularExpressions.Match>().Take(3).Select(m => int.Parse(m.Groups[1].Value)).ToArray();
            Assert.True(edges[2] <= 7000 - 2 * 120, "the table is wider than the preview");
            Assert.True(edges[0] - 120 >= "Channel".Length * 108, "a short column is crushed");
            Assert.True(edges[1] - edges[0] > 2 * (edges[0] - 120), "the long column gets the room");
        }

        [Fact]
        public void VariablesShowTheirValueAndTextCannotAddFormatting()
        {
            var rtf = Rtf("<p><MadCap:variable xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\" name=\"Sets.Product\" /> \\par <strong>é</strong></p>");
            Assert.Contains(@"Acme \\par \b \u233?\b0 ", rtf);
        }
    }
}

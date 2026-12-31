using System.Xml;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>Where Flare puts a paragraph inside the paragraph instead of making the change (real Flare 2026).</summary>
    public class SplitsBlockAtStartTests
    {
        [Theory]
        [InlineData("<p>See <b>x</b>here</p>", true)]
        [InlineData("<td>See <img src=\"a.png\" />here</td>", true)]
        [InlineData("<p>See <!-- c -->here</p>", true)]
        [InlineData("<li><p>See <b>x</b>here</p></li>", true)]
        [InlineData("<li>See <b>x</b>here</li>", false)]
        [InlineData("<dd>See <b>x</b>here</dd>", false)]
        [InlineData("<p>here</p>", false)]
        [InlineData("<p><a href=\"a.htm\">x</a><b>here</b></p>", true)]
        [InlineData("<p><a href=\"a.htm\">x</a><b><i>here</i></b></p>", true)]
        [InlineData("<p>See <b>here</b></p>", false)]
        [InlineData("<p><a href=\"a.htm\">x</a><cite>here</cite></p>", true)]
        [InlineData("<p><a href=\"a.htm\">x</a><q><small>here</small></q></p>", true)]
        [InlineData("<p><b>here</b></p>", false)]
        public void TheStartOfTextAfterAnElement(string xml, bool expected)
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.LoadXml(xml);
            Assert.Equal(expected, TextRuns.SplitsBlockAtStart(doc.SelectSingleNode("(//text()[contains(., 'here')])[last()]")));
        }
    }
}

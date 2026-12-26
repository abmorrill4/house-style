using System.Linq;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class XhtmlValidatorTests
    {
        private static FakeDocumentAdapter Doc() { return new FakeDocumentAdapter("sample-topic.htm"); }

        [Fact]
        public void UnchangedFragment_IsValid()
        {
            var doc = Doc();
            doc.SelectXPath("//body/p[1]/text()[1]");
            var blocks = BlockSelector.SelectBlocks(doc.Document, doc.SelectionNodes);
            var proposed = XhtmlFragment.ParseInto(XhtmlFragment.Serialize(blocks), doc.Document);
            var r = XhtmlValidator.Validate(blocks, proposed);
            Assert.True(r.IsValid, r.ToString());
        }

        [Fact]
        public void DroppedVariable_IsRejected()
        {
            var doc = Doc();
            doc.SelectXPath("//body/p[1]/text()[1]");
            var blocks = BlockSelector.SelectBlocks(doc.Document, doc.SelectionNodes);
            var proposed = XhtmlFragment.ParseInto("<p>To use SSO, make sure your administrator has granted you permission. SAML 2.0 and OIDC are supported.</p>", doc.Document);
            var r = XhtmlValidator.Validate(blocks, proposed);
            Assert.False(r.IsValid);
            Assert.Contains(r.Errors, e => e.Contains("MadCap:variable"));
        }

        [Fact]
        public void ChangedXrefHref_IsRejected()
        {
            var doc = Doc();
            doc.SelectXPath("//body/p[3]/text()[1]");
            var blocks = BlockSelector.SelectBlocks(doc.Document, doc.SelectionNodes);
            var proposed = XhtmlFragment.ParseInto("<p>See <MadCap:xref href=\"Other.htm\">Troubleshoot SSO</MadCap:xref>.</p>", doc.Document);
            var r = XhtmlValidator.Validate(blocks, proposed);
            Assert.False(r.IsValid);
        }

        [Fact]
        public void RewordedXrefText_IsAllowed()
        {
            var doc = Doc();
            doc.SelectXPath("//body/p[3]/text()[1]");
            var blocks = BlockSelector.SelectBlocks(doc.Document, doc.SelectionNodes);
            var proposed = XhtmlFragment.ParseInto("<p>See <MadCap:xref href=\"Troubleshooting-SSO.htm\">Troubleshoot SSO</MadCap:xref> for details.</p>", doc.Document);
            var r = XhtmlValidator.Validate(blocks, proposed);
            Assert.True(r.IsValid, r.ToString());
        }

        [Fact]
        public void DroppedConditionAttribute_IsRejected()
        {
            var doc = Doc();
            doc.SelectXPath("//body/p[2]/text()");
            var blocks = BlockSelector.SelectBlocks(doc.Document, doc.SelectionNodes);
            var proposed = XhtmlFragment.ParseInto("<p>This paragraph is only in print output.</p>", doc.Document);
            var r = XhtmlValidator.Validate(blocks, proposed);
            Assert.False(r.IsValid);
        }

        [Fact]
        public void UnknownElement_IsRejected()
        {
            var doc = Doc();
            doc.SelectXPath("//body/p[2]/text()");
            var blocks = BlockSelector.SelectBlocks(doc.Document, doc.SelectionNodes);
            var proposed = XhtmlFragment.ParseInto("<p MadCap:conditions=\"Default.Print\">Only in <blink>print</blink>.</p>", doc.Document);
            var r = XhtmlValidator.Validate(blocks, proposed);
            Assert.Contains(r.Errors, e => e.Contains("<blink>"));
        }

        [Fact]
        public void InventedMadCapElement_IsRejected()
        {
            var doc = Doc();
            doc.SelectXPath("//body/p[2]/text()");
            var blocks = BlockSelector.SelectBlocks(doc.Document, doc.SelectionNodes);
            var proposed = XhtmlFragment.ParseInto("<p MadCap:conditions=\"Default.Print\">Only in print <MadCap:variable name=\"General.Made.Up\" />.</p>", doc.Document);
            var r = XhtmlValidator.Validate(blocks, proposed);
            Assert.Contains(r.Errors, e => e.Contains("Introduced"));
        }

        [Fact]
        public void MalformedXml_Throws()
        {
            var doc = Doc();
            Assert.ThrowsAny<System.Xml.XmlException>(() => XhtmlFragment.ParseInto("<p>unclosed", doc.Document));
        }

        [Fact]
        public void ParagraphToList_Restructure_IsValid()
        {
            var doc = Doc();
            doc.SelectXPath("//body/p[2]/text()");
            var blocks = BlockSelector.SelectBlocks(doc.Document, doc.SelectionNodes);
            var proposed = XhtmlFragment.ParseInto("<ul MadCap:conditions=\"Default.Print\"><li>Only in print output.</li></ul>", doc.Document);
            var r = XhtmlValidator.Validate(blocks, proposed);
            Assert.True(r.IsValid, r.ToString());
            Assert.Equal("ul", proposed.First().LocalName);
        }

        private static ValidationResult Check(string original, string proposed)
        {
            var doc = new System.Xml.XmlDocument();
            doc.LoadXml("<body xmlns:MadCap=\"" + BlockSelector.MadCapNs + "\">" + original + "</body>");
            var blocks = doc.DocumentElement.ChildNodes.Cast<System.Xml.XmlNode>().ToList();
            return XhtmlValidator.Validate(blocks, XhtmlFragment.ParseInto(proposed, doc));
        }

        private const string Plain = "<p>Open the guide and follow the steps.</p>";
        private const string Rich = "<p class=\"note\" style=\"color: red\">Watch <a href=\"guide.htm\" target=\"_blank\">the guide</a>. <iframe src=\"https://example.com/v\" width=\"400\"></iframe></p>";

        [Theory]
        [InlineData("<p onclick=\"go()\">Open the guide and follow the steps.</p>")]
        [InlineData("<p style=\"display: none\">Open the guide and follow the steps.</p>")]
        [InlineData("<p data-x=\"1\">Open the guide and follow the steps.</p>")]
        [InlineData("<p>Open <a href=\"https://example.com/\">the guide</a> and follow the steps.</p>")]
        [InlineData("<p>Open <a href=\"guide.htm\">the guide</a> and follow the steps.</p>")]
        [InlineData("<p>Open the guide and follow the steps.<img src=\"https://example.com/x.png\" /></p>")]
        [InlineData("<p>Open the guide and follow the steps.<iframe></iframe></p>")]
        [InlineData("<p>Open the guide and follow the steps.<object data=\"x.swf\"></object></p>")]
        [InlineData("<p>Open the guide and follow the steps.<video autoplay=\"autoplay\"></video></p>")]
        [InlineData("<p MadCap:autonum=\"Step\">Open the guide and follow the steps.</p>")]
        public void Restructure_CannotAddWhatTheTopicDidNotHave(string proposed)
        {
            Assert.False(Check(Plain, proposed).IsValid);
        }

        [Theory]
        [InlineData("<p class=\"note\" style=\"color: blue\">Watch <a href=\"guide.htm\" target=\"_blank\">the guide</a>. <iframe src=\"https://example.com/v\" width=\"400\"></iframe></p>")]
        [InlineData("<p class=\"note\" style=\"color: red\">Watch <a href=\"guide.htm\" target=\"_top\">the guide</a>. <iframe src=\"https://example.com/v\" width=\"400\"></iframe></p>")]
        [InlineData("<p class=\"note\" style=\"color: red\">Watch <a href=\"guide.htm\" target=\"_blank\">the guide</a>. <iframe src=\"https://example.com/v\" width=\"400\" srcdoc=\"hello\"></iframe></p>")]
        [InlineData("<p class=\"note\" style=\"color: red\">Watch <a href=\"guide.htm\" target=\"_blank\">the guide</a>.</p>")]
        public void Restructure_CannotChangeEmbeddedContentOrAttributes(string proposed)
        {
            Assert.False(Check(Rich, proposed).IsValid);
        }

        [Theory]
        [InlineData(Rich, Rich)]
        [InlineData(Rich, "<ul><li class=\"note\" style=\"color: red\">Watch <a href=\"guide.htm\" target=\"_blank\">the guide</a>.</li><li><iframe src=\"https://example.com/v\" width=\"400\"></iframe></li></ul>")]
        [InlineData(Plain, "<ol start=\"2\" type=\"a\"><li>Open the guide.</li><li>Follow the steps.</li></ol>")]
        [InlineData(Plain, "<table class=\"steps\"><colgroup><col span=\"2\" /></colgroup><tbody><tr><th scope=\"row\" colspan=\"2\" rowspan=\"1\">Open the guide</th><td>Follow the steps.</td></tr></tbody></table>")]
        public void Restructure_KeepsWhatTheTopicHad_AndAddsLayoutAttributes(string original, string proposed)
        {
            var r = Check(original, proposed);
            Assert.True(r.IsValid, r.ToString());
        }

        private static ValidationResult ListTo(string proposedXml)
        {
            var doc = new System.Xml.XmlDocument();
            doc.LoadXml("<body xmlns:MadCap=\"" + BlockSelector.MadCapNs + "\"><ul><li>Alpha step</li><li MadCap:conditions=\"Default.Print\">Beta step</li><li>Gamma step</li></ul></body>");
            var blocks = new System.Collections.Generic.List<System.Xml.XmlNode> { doc.DocumentElement.FirstChild };
            return XhtmlValidator.Validate(blocks, XhtmlFragment.ParseInto(proposedXml, doc));
        }

        [Theory]
        [InlineData("<table><tbody><tr><td>Alpha step</td></tr><tr MadCap:conditions=\"Default.Print\"><td>Beta step</td></tr><tr><td>Gamma step</td></tr></tbody></table>", true)]
        [InlineData("<ol><li>Alpha step</li><li MadCap:conditions=\"Default.Print\">Run the beta step</li><li>Gamma step</li></ol>", true)]
        [InlineData("<table><tbody><tr><td>Alpha step</td></tr><tr><td>Beta step</td></tr><tr MadCap:conditions=\"Default.Print\"><td>Gamma step</td></tr></tbody></table>", false)]
        [InlineData("<ul><li MadCap:conditions=\"Default.Print\">Alpha step</li><li>Beta step</li><li>Gamma step</li></ul>", false)]
        [InlineData("<ul MadCap:conditions=\"Default.Print\"><li>Alpha step</li><li>Beta step</li><li>Gamma step</li></ul>", false)]
        public void Condition_MayMoveToAnotherTag_ButNotToOtherText(string proposed, bool valid)
        {
            var r = ListTo(proposed);
            Assert.Equal(valid, r.IsValid);
            if (!valid) Assert.Contains(r.Errors, e => e.StartsWith("Moved a condition: MadCap:conditions=\"Default.Print\" marked \"Beta step\"", System.StringComparison.Ordinal));
        }
    }
}

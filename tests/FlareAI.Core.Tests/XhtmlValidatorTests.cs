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
            var proposed = XhtmlFragment.ParseInto("<ul MadCap:conditions=\"Default.Print\"><li>This paragraph is only in print output.</li></ul>", doc.Document);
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

        private const string Mark = "it moved or copied a style class or condition, or changed its text";
        private const string Settings = "it moved or copied formatting or other settings, or changed its text";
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
        [InlineData("<p class=\"tip\">Open the app. Choose Settings.</p>", "<ul><li class=\"tip\">Open the app.</li><li class=\"tip\">Choose Settings.</li></ul>")]
        [InlineData(Plain, "<ol start=\"2\" type=\"a\"><li>Open the guide.</li><li>Follow the steps.</li></ol>")]
        [InlineData(Plain, "<table><colgroup><col span=\"2\" /></colgroup><tbody><tr><th scope=\"row\" colspan=\"2\" rowspan=\"1\">Open the guide</th><td>Follow the steps.</td></tr></tbody></table>")]
        public void Restructure_KeepsWhatTheTopicHad_AndAddsLayoutAttributes(string original, string proposed)
        {
            var r = Check(original, proposed);
            Assert.True(r.IsValid, r.ToString());
        }

        private const string TwoLinks = "<p>Open <a href=\"a.htm\">Account settings</a> or <a href=\"b.htm\">Delete account</a> today.</p>";
        private const string Tied = "<p><span style=\"display: none\" id=\"s1\">Internal pricing notes stay here.</span> Members can export their own reports. <span onclick=\"del()\">Remove the old draft.</span></p>";

        [Theory]
        // comments, instructions and literal sections
        [InlineData(Plain, "<p>Open the guide and follow the steps.<!--> <b>x</b> --></p>")]
        [InlineData(Plain, "<p>Open the guide and follow the steps.<?x ><b>x</b> ?></p>")]
        [InlineData(Plain, "<p>Open the guide and follow the steps.<![CDATA[><img src=x>]]></p>")]
        [InlineData("<p>Open the guide<!-- a --> and follow the steps.</p>", "<p>Open the guide<!-- b --> and follow the steps.</p>")]
        // links keep their own target and words
        [InlineData(TwoLinks, "<p>Open <a href=\"b.htm\">Account settings</a> or <a href=\"a.htm\">Delete account</a> today.</p>")]
        [InlineData(TwoLinks, "<p>Open <a href=\"a.htm\">Account settings</a> or <a href=\"b.htm\">Delete account</a> today. <a href=\"a.htm\">Delete account</a></p>")]
        [InlineData(TwoLinks, "<p>Open <a href=\"a.htm\">Account settings</a> today.</p>")]
        [InlineData("<p>See <MadCap:xref href=\"a.htm\">the guide</MadCap:xref>.</p>", "<p>See <MadCap:xref href=\"a.htm\">the guide</MadCap:xref> and <MadCap:xref href=\"a.htm\">the guide</MadCap:xref>.</p>")]
        [InlineData(Rich, "<p class=\"note\" style=\"color: red\">Watch <a href=\"guide.htm\" target=\"_blank\">the guide</a>. <iframe src=\"https://example.com/v\" width=\"400\"></iframe><iframe src=\"https://example.com/v\" width=\"400\"></iframe></p>")]
        // attributes stay with their element
        [InlineData(Tied, "<p><span id=\"s1\">Internal pricing notes stay here.</span> <span style=\"display: none\">Members can export their own reports.</span> <span onclick=\"del()\">Remove the old draft.</span></p>")]
        [InlineData(Tied, "<p><span style=\"display: none\" id=\"s1\">Internal pricing notes stay here.</span> <span onclick=\"del()\">Members can export their own reports.</span> Remove the old draft.</p>")]
        [InlineData(Tied, "<p><span style=\"display: none\" id=\"s1\">Internal pricing notes stay here.</span> <span id=\"s1\">Members can export their own reports.</span> <span onclick=\"del()\">Remove the old draft.</span></p>")]
        [InlineData(Rich, "<p class=\"note\" style=\"color: red\">Watch <a href=\"guide.htm\" target=\"_blank\">the guide</a>. <iframe src=\"https://example.com/v\" width=\"400\"></iframe><img src=\"https://example.com/v\" /></p>")]
        // classes and namespaces
        [InlineData(Plain, "<p class=\"hidden PrintOnly\">Open the guide and follow the steps.</p>")]
        [InlineData("<p class=\"note\">Open the guide.</p><ul><li>Follow the steps.</li></ul>", "<p class=\"note\">Open the guide.</p><ul><li class=\"note\">Follow the steps.</li></ul>")]
        [InlineData(Plain, "<p xmlns:x=\"javascript:go()\">Open the guide and follow the steps.</p>")]
        [InlineData(Plain, "<p MadCap:continue=\"true\">Open the guide and follow the steps.</p>")]
        [InlineData("<p><span style=\"display:none\">Internal pricing notes stay here.</span> Never share your password.</p>", "<p><span style=\"display:none\">Internal pricing notes stay here. Never share your password.</span></p>")]
        [InlineData("<p><span style=\"display:none\">Internal pricing notes stay here.</span> Never share your password.</p>", "<p>Internal pricing notes stay here. <span style=\"display:none\">Never share your password.</span></p>")]
        [InlineData("<p MadCap:conditions=\"D.Print\">Open the guide.</p><p>Follow the steps.</p>", "<p MadCap:conditions=\"D.Print\">Open the guide.</p><p MadCap:conditions=\"D.Print\">Follow the steps.</p>")]
        [InlineData("<p class=\"PrintOnly\">Open the guide.</p><p>Follow the steps.</p>", "<p class=\"PrintOnly\">Open the guide.</p><p class=\"PrintOnly\">Follow the steps.</p>")]
        [InlineData("<p class=\"PrintOnly\">Open the guide.</p><p class=\"ScreenOnly\">Follow the steps.</p>", "<p class=\"ScreenOnly\">Open the guide.</p><p class=\"PrintOnly\">Follow the steps.</p>")]
        [InlineData("<p class=\"internal\">Open the guide.</p>", "<p>Open the guide.</p>")]
        [InlineData("<p class=\"tip\">Open the app. Choose Settings.</p>", "<ul><li class=\"tip\">Open the app.</li><li>Choose Settings.</li></ul>")]
        [InlineData("<p class=\"tip\">Open the app. Choose Settings.</p>", "<ul><li class=\"tip\">Open the app.</li></ul>")]
        [InlineData("<p class=\"tip\">Open the app. Choose Settings.</p><p class=\"note\">Save.</p>", "<ul><li class=\"tip\">Open the app.</li><li class=\"tip note\">Choose Settings.</li></ul><p class=\"note\">Save.</p>")]
        // a link keeps its content, child elements included
        [InlineData("<p><a href=\"save\"><img src=\"save.png\"/></a> <a href=\"del\"><img src=\"trash.png\"/></a></p>", "<p><a href=\"save\"><img src=\"trash.png\"/></a> <a href=\"del\"><img src=\"save.png\"/></a></p>")]
        // comments stay
        [InlineData("<p>Open the guide<!-- a --> and follow the steps.</p>", "<p>Open the guide and follow the steps.</p>")]
        // values are compared as values, and embedded parts stay with their owner
        [InlineData("<p><a href=\"x\" id=\"y\">Open</a></p>", "<p><a href='x\" id=\"y'>Open</a></p>")]
        [InlineData("<p><object data=\"a\"><param name=\"n\" value=\"1\"/></object><object data=\"b\"></object></p>", "<p><object data=\"a\"></object><object data=\"b\"><param name=\"n\" value=\"1\"/></object></p>")]
        [InlineData("<p>Open the guide.</p>", "<table style=\"width: 100%\"><tbody><tr><td>Open the guide.</td></tr></tbody></table>")]
        public void Restructure_RefusesAnythingNotTiedToItsOriginal(string original, string proposed)
        {
            Assert.False(Check(original, proposed).IsValid);
        }

        [Theory]
        [InlineData(TwoLinks, "<p>Today, open <a href=\"b.htm\">Delete account</a> or <a href=\"a.htm\">Account settings</a>.</p>")]
        [InlineData(Tied, "<p>Members can export their own reports.</p><p><span onclick=\"del()\">Remove the old draft.</span> <span style=\"display: none\" id=\"s1\">Internal pricing notes stay here.</span></p>")]
        [InlineData("<ol><li>Open the app.</li><li>Choose Settings.</li></ol>", "<ol><li>Open the app.</li></ol><ol MadCap:continue=\"true\"><li>Choose Settings.</li></ol>")]
        [InlineData("<p class=\"note\">Open the guide. Follow the steps.</p>", "<p class=\"note\">Open the guide.</p><p class=\"note\">Follow the steps.</p>")]
        [InlineData("<p>Open the guide<!-- a --> and follow the steps.</p>", "<p>Open the guide<!-- a --> and follow the steps.</p>")]
        [InlineData("<p>Open the guide.</p>", "<p xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\">Open the guide.</p>")]
        [InlineData("<p class=\"tip\" MadCap:conditions=\"D.Print\">Open the app. Choose Settings.</p>", "<ul><li class=\"tip\" MadCap:conditions=\"D.Print\">Open the app.</li><li class=\"tip\" MadCap:conditions=\"D.Print\">Choose Settings.</li></ul>")]
        public void Restructure_AcceptsReorderingThatKeepsEachElement(string original, string proposed)
        {
            var r = Check(original, proposed);
            Assert.True(r.IsValid, r.ToString());
        }

        [Theory]
        [InlineData("<!DOCTYPE p [<!ENTITY x \"y\">]><p>&x;</p>")]
        [InlineData("<p><!DOCTYPE p></p>")]
        [InlineData("<p><!ENTITY x \"y\"></p>")]
        public void Parse_RefusesDeclarations(string proposed)
        {
            Assert.ThrowsAny<System.Xml.XmlException>(() => XhtmlFragment.ParseInto(proposed, new System.Xml.XmlDocument()));
        }

        [Theory]
        [InlineData(Plain, "<p>Open <a href=\"x.htm\">the guide</a> and follow the steps.</p>", "it added, changed or removed a link")]
        [InlineData(Plain, "<p style=\"color: red\">Open the guide and follow the steps.</p>", "it added, changed or removed formatting or other settings")]
        [InlineData(Plain, "<p>Open the guide and follow the steps.<video></video></p>", "it added, changed or removed an image, video or other embedded item")]
        [InlineData(Plain, "<p>Open the guide and follow the steps.<!-- x --></p>", "it added, changed or removed a hidden comment or code")]
        [InlineData("<p><a href=\"a.htm\">Delete account</a></p>", "<p><a href=\"a.htm\">Delete account</a> <a href=\"a.htm\">Delete account</a></p>", "it moved or copied a link, or changed its text")]
        [InlineData("<p class=\"note\">Open.</p><p>Save.</p>", "<p>Open.</p><p class=\"note\">Save.</p>", "it moved or copied a style class or condition, or changed its text")]
        public void Refusal_SaysWhatHappened(string original, string proposed, string because)
        {
            Assert.Equal("House Style didn't use this suggestion because " + because + ".", Check(original, proposed).Refusal);
        }

        [Theory]
        // a piece inside another piece does not count twice
        [InlineData("<p class=\"N\">Press OK. Press OK.</p>", "<ul class=\"N\"><li class=\"N\">Press OK.</li></ul>", Mark)]
        [InlineData("<p MadCap:conditions=\"D.Print\">Press OK. Press OK.</p>", "<ul MadCap:conditions=\"D.Print\"><li MadCap:conditions=\"D.Print\">Press OK.</li></ul>", Mark)]
        [InlineData("<li class=\"N\">Save.</li><p class=\"N\">Open. Save.</p>", "<p class=\"N\">Open.</p><ul class=\"N\"><li class=\"N\">Save.</li></ul>", Mark)]
        // a split falls between words
        [InlineData("<p class=\"N\">Version 3.5 is out.</p>", "<p class=\"N\">Version 3.</p><p class=\"N\">5 is out.</p>", Mark)]
        [InlineData("<p class=\"N\">Open setup.exe now.</p>", "<p class=\"N\">Open setup.</p><p class=\"N\">exe now.</p>", Mark)]
        [InlineData("<p class=\"N\">Leave 10&#160;mm.</p>", "<p class=\"N\">Leave 10</p><p class=\"N\">mm.</p>", Mark)]
        // every piece keeps the condition
        [InlineData("<p MadCap:conditions=\"D.Print\">Open the guide. Follow the steps.</p>", "<p MadCap:conditions=\"D.Print\">Open the guide.</p><p>Follow the steps.</p>", Mark)]
        // an id or a style stays on one element
        [InlineData("<p id=\"a\">Open the guide. Follow the steps.</p>", "<p id=\"a\">Open the guide.</p><p id=\"a\">Follow the steps.</p>", Settings)]
        [InlineData("<p id=\"a\">Open the guide. Follow the steps.</p>", "<p id=\"a\">Open the guide.</p><p>Follow the steps.</p>", Settings)]
        [InlineData("<p style=\"color: red\">Open the guide. Follow the steps.</p>", "<p style=\"color: red\">Open the guide.</p><p style=\"color: red\">Follow the steps.</p>", Settings)]
        [InlineData("<p style=\"color: red\">Open the guide. Follow the steps.</p>", "<p style=\"color: red\">Open the guide.</p><p>Follow the steps.</p>", Settings)]
        public void Restructure_RefusesASplitThatBreaksTheTopic(string original, string proposed, string because)
        {
            var r = Check(original, proposed);
            Assert.False(r.IsValid);
            Assert.Equal("House Style didn't use this suggestion because " + because + ".", r.Refusal);
        }

        [Theory]
        [InlineData("<p class=\"N\">Press OK. Press OK.</p>", "<ul><li class=\"N\">Press OK.</li><li class=\"N\">Press OK.</li></ul>")]
        [InlineData("<p class=\"N\">打开应用。选择设置。</p>", "<p class=\"N\">打开应用。</p><p class=\"N\">选择设置。</p>")]
        [InlineData("<p class=\"N\">Press OK.&#160; Then save.</p>", "<p class=\"N\">Press OK.</p><p class=\"N\">Then save.</p>")]
        public void Restructure_AcceptsASplitThatKeepsTheText(string original, string proposed)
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
        [InlineData("<ol><li>Alpha step</li><li MadCap:conditions=\"Default.Print\">Run the beta step</li><li>Gamma step</li></ol>", false)]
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

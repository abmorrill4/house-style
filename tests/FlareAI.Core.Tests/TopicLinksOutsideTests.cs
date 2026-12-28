using System;
using System.Linq;
using System.Text;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>Links that lead outside the project or to a network path: finding them and taking them out.</summary>
    [Collection("Core statics")]
    public class TopicLinksOutsideTests : ProjectFilesFixture
    {
        private const string Head = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\">\r\n";

        private XmlSource Source(string body, string relative = @"Content\a\t.htm")
        {
            return XmlSource.Parse(Utf8Bom.GetPreamble().Concat(Encoding.UTF8.GetBytes(Head + body)).ToArray(), Full(relative));
        }

        private static string Text(XmlSource source)
        {
            var bytes = source.ToBytes();
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
            var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            Assert.StartsWith(Head, text);
            return text.Substring(Head.Length);
        }

        private LinkChanges Rebase(XmlSource source)
        {
            return TopicLinks.Rebase(Project, source, source.Path);
        }

        // Rebases where the file is, so that only dropping changes it, then drops everything outside.
        private string Dropped(string body, string relative = @"Content\a\t.htm")
        {
            var source = Source(body, relative);
            foreach (var link in Rebase(source).Outside) TopicLinks.Drop(source, link);
            return Text(source);
        }

        [Theory]
        [InlineData("//server/share/x.png")]
        [InlineData(@"\\server\share\x.png")]
        [InlineData(@"\\?\C:\x.png")]
        [InlineData("file://server/share/x.png")]
        [InlineData("file:///C:/x.png")]
        [InlineData("C:/Windows/x.png")]
        [InlineData("../../../x.png")]
        [InlineData("/../x.png")]
        [InlineData("%2E%2E/%2E%2E/%2E%2E/x.png")]
        [InlineData("%2F%2Fserver/share/x.png")]
        [InlineData(" ../../../x.png ")]
        public void ALinkThatLeavesTheProjectIsReported(string value)
        {
            var link = Assert.Single(Rebase(Source("<body><img src=\"" + value + "\" /></body></html>")).Outside);
            Assert.Equal("img", link.Element);
            Assert.Equal("src", link.Attribute);
            Assert.Equal(value.Trim(), link.Value.Trim());
        }

        [Theory]
        [InlineData(@"\\server\share\x.png", OutsideKind.NetworkPath)]
        [InlineData("file://server/share/x.png", OutsideKind.NetworkPath)]
        [InlineData("file:////server/share/x.png", OutsideKind.NetworkPath)]
        [InlineData(@"\\?\C:\x.png", OutsideKind.NetworkPath)]
        [InlineData("//./pipe/x", OutsideKind.NetworkPath)]
        [InlineData("%2F%2Fserver/share/x.png", OutsideKind.NetworkPath)]
        [InlineData("file:///C:/x.png", OutsideKind.OutsideProject)]
        [InlineData("file://localhost/C:/x.png", OutsideKind.OutsideProject)]
        [InlineData("C:/Windows/x.png", OutsideKind.OutsideProject)]
        [InlineData("../../../x.png", OutsideKind.OutsideProject)]
        [InlineData("//fonts.example.com/a.png", OutsideKind.ProtocolRelative)]
        public void EachOutsideLinkSaysWhatKindItIs(string value, OutsideKind kind)
        {
            Assert.Equal(kind, Assert.Single(Rebase(Source("<body><img src=\"" + value + "\" /></body></html>")).Outside).Kind);
        }

        [Theory]
        [InlineData("https://example.com/x.png")]
        [InlineData("data:image/png;base64,AAAA")]
        [InlineData("http://example.com/x.png")]
        [InlineData("mailto:a@example.com")]
        [InlineData("../b/x.png")]
        [InlineData("../../x.png")]
        [InlineData("/Content/x.png")]
        [InlineData("#top")]
        [InlineData("x.png?v=1")]
        public void ALinkThatStaysIsNot(string value)
        {
            Assert.Empty(Rebase(Source("<body><a href=\"" + value + "\">x</a></body></html>")).Outside);
        }

        [Fact]
        public void TextThatIsntALinkIsNotReported()
        {
            var body = "<body title=\"//server/x\" data-note=\"../../../x\"><p onclick=\"open('//server/x')\">//server/share</p></body></html>";
            Assert.Empty(Rebase(Source(body)).Outside);
        }

        [Fact]
        public void RepointReportsThemToo_AndCssFiles()
        {
            Write("Content/s.css", "a { background: url(\\2f\\2f server/x.png) }");
            Topic("Content/t.htm", "<p><a href=\"../../x.htm\">x</a></p>");
            var result = TopicLinks.Repoint(Sources(), new LinkMove[0]);
            Assert.Equal(2, result.Outside.Count);
        }

        [Fact]
        public void TheElementGoes_WhenItIsThereOnlyForTheFile()
        {
            Assert.Equal("<head>\r\n    \r\n    <link href=\"ok.css\" rel=\"stylesheet\" />\r\n</head><body><p></p></body></html>",
                Dropped("<head>\r\n    <link href=\"//server/s.css\" rel=\"stylesheet\" />\r\n    <link href=\"ok.css\" rel=\"stylesheet\" />\r\n</head>"
                        + "<body><p><img src=\"C:/a.png\" width=\"4\" alt=\"\" /><script src=\"//server/a.js\"></script></p></body></html>"));
        }

        [Theory]
        [InlineData("<video src=\"//x/v.mp4\">No video.</video>", "<video>No video.</video>")]
        [InlineData("<img src=\"//x/a.png\" alt=\"Diagram\" />", "<img alt=\"Diagram\" />")]
        [InlineData("<img src=\"//x/a.png\" style=\"width: 1px; background: url(//x/b.png)\" />", "<img style=\"width: 1px\" />")]
        [InlineData("<img src=\"//x/a.png\" style=\"background: url(//x/b.png)\" />", "")]
        [InlineData("<p><MadCap:xref href=\"//x/s.htm\" style=\"background: url(//x/b.png)\">Setup</MadCap:xref></p>", "<p>Setup</p>")]
        public void LocalContentStays_AndTheOrderOfTheLinksDoesNotMatter(string before, string after)
        {
            var body = "<body>" + before + "</body></html>";
            for (var way = 0; way < 3; way++)
            {
                var source = Source(body);
                var links = Rebase(source).Outside;
                if (way == 0) TopicLinks.Drop(source, links);
                else foreach (var link in way == 1 ? links : links.Reverse()) TopicLinks.Drop(source, link);
                Assert.Equal("<body>" + after + "</body></html>", Text(source));
            }
        }

        [Theory]
        [InlineData("src: url(//x/a.woff), url(a.woff)", "src: url(a.woff)")]
        [InlineData("src: url(a.eot) format('e'), url(//x/a.woff) format('w'); c: 1", "src: url(a.eot) format('e'); c: 1")]
        [InlineData("b: image-set(url(//x/a.png) 1x, 'a.png' 2x)", "b: image-set('a.png' 2x)")]
        [InlineData("content: url(//x/a.png) url(a.png)", "content: url(a.png)")]
        [InlineData("b: url(//x/a.png), url(//x/b.png), red; c: url(//x/c.png)", "b: red")]
        public void OnlyTheOutsideItemOfACssListGoes(string before, string after)
        {
            Assert.Equal("<body style=\"" + after + "\"></body></html>", Dropped("<body style=\"" + before + "\"></body></html>"));
            Assert.Equal("<head><style>p { " + after + " }</style></head></html>", Dropped("<head><style>p { " + before + " }</style></head></html>")
                .Replace(";  }", " }").Replace("; }", " }"));
        }

        [Theory]
        [InlineData("<![CDATA[ @import url(//x/s.css); ]]>", "<![CDATA[ ]]>")]
        [InlineData("<![CDATA[@import url(//x/s.css)]]>", "<![CDATA[]]>")]
        [InlineData("<!-- @import url(//x/s.css); p { c: 1 } -->", "<!-- p { c: 1 } -->")]
        public void WhatIsAroundTheRulesStays(string before, string after)
        {
            Assert.Equal("<head><style>" + after + "</style></head></html>", Dropped("<head><style>" + before + "</style></head></html>"));
        }

        [Fact]
        public void TheAttributeGoes_WhenTheElementHasMoreToIt()
        {
            Assert.Equal("<body><a name=\"n\" class='c'>words</a> <script>var a;</script><video controls=\"controls\"><source src=\"v.mp4\" /></video></body></html>",
                Dropped("<body background = \"//server/b.png\"><a name=\"n\"  href='../../../x.htm' class='c'>words</a> "
                        + "<script src=\"//server/a.js\">var a;</script><video src=\"//server/v.mp4\" controls=\"controls\"><source src=\"v.mp4\" /></video></body></html>"));
        }

        [Fact]
        public void AnXrefKeepsItsWords()
        {
            Assert.Equal("<body><p>See Setup.</p></body></html>",
                Dropped("<body><p>See <MadCap:xref href=\"../../../s.htm\">Setup</MadCap:xref>.</p></body></html>"));
        }

        [Theory]
        [InlineData("//x/a.png 1x, b.png 2x, c.png 3x", "b.png 2x, c.png 3x")]
        [InlineData("a.png 1x, //x/b.png 2x, c.png 3x", "a.png 1x, c.png 3x")]
        [InlineData("a.png 1x, b.png 2x, //x/c.png 3x", "a.png 1x, b.png 2x")]
        [InlineData("//x/a.png 1x, //x/b.png 2x, c.png 3x", "c.png 3x")]
        [InlineData("a.png 1x, //x/b.png 2x, //x/c.png 3x", "a.png 1x")]
        [InlineData("//x/a.png 1x, b.png 2x, //x/c.png 3x", "b.png 2x")]
        public void OnlyTheSrcsetItemGoes(string before, string after)
        {
            Assert.Equal("<body><img srcset=\"" + after + "\" src=\"a.png\" /></body></html>",
                Dropped("<body><img srcset=\"" + before + "\" src=\"a.png\" /></body></html>"));
        }

        [Fact]
        public void AnElementWithNothingLeftToLoadGoes()
        {
            Assert.Equal("<body></body></html>",
                Dropped("<body><img src=\"//x/a.png\" srcset=\"//x/b.png 1x, //x/c.png 2x\" /></body></html>"));
        }

        [Fact]
        public void OnlyOneOfTwoLinksInAValueGoes()
        {
            Assert.Equal("<body><a href=\"a.htm\">x</a><a href=\"b.htm\">y</a></body></html>",
                Dropped("<body><a href=\"a.htm||../../../b.htm\">x</a><a href=\"//x/a.htm||b.htm\">y</a></body></html>"));
        }

        [Theory]
        [InlineData("color: red; background: url('//x/a.png'); margin: 0;", "color: red; margin: 0;")]
        [InlineData("background: url(//x/a.png); margin: 0", "margin: 0")]
        [InlineData("margin: 0; background: url(//x/a.png);", "margin: 0;")]
        [InlineData("a: url(&quot;//x/a;b.png&quot;); b: url(data:image/png;base64,AA); c: url(//x/c.png)", "b: url(data:image/png;base64,AA)")]
        public void OnlyTheDeclarationGoesFromAStyleAttribute(string before, string after)
        {
            Assert.Equal("<body style=\"" + after + "\"></body></html>", Dropped("<body style=\"" + before + "\"></body></html>"));
        }

        [Fact]
        public void AStyleAttributeWithNothingLeftGoes()
        {
            Assert.Equal("<body></body></html>",
                Dropped("<body style=\"mc-master-page: url('//server/share/m.flmsp'); background: url('../../../../out.png');\"></body></html>"));
        }

        [Fact]
        public void OnlyTheDeclarationOrImportGoesFromAStyleSheet()
        {
            var css = "@import url(//x/s.css);\r\n@import \"ok.css\";\r\na {\r\n    color: red;\r\n    /* kept */\r\n    background: url(//x/a.png);\r\n    margin: 0;\r\n}\r\nb { x: url(//x/b.png), url(//x/c.png) }\r\n";
            var after = "@import \"ok.css\";\r\na {\r\n    color: red;\r\n    /* kept */\r\n    margin: 0;\r\n}\r\nb {  }\r\n";
            var source = XmlSource.ParseText(Encoding.UTF8.GetBytes(css), Full("Content/s.css"));
            foreach (var link in TopicLinks.Rebase(Project, source, source.Path).Outside) TopicLinks.Drop(source, link);
            Assert.Equal(after, Encoding.UTF8.GetString(source.ToBytes()));
            Assert.Equal("<head><style>p { c: 1; }</style></head></html>", Dropped("<head><style>p { c: 1; d: url(//x/a.png); }</style></head></html>"));
        }

        [Fact]
        public void ALinkCorrectedForTheNewFolderStaysCorrectedBesideADroppedOne()
        {
            var source = Source("<body style=\"a: url(x.png); b: url(//x/y.png)\"><img srcset=\"x.png 1x, //x/y.png 2x\" /></body></html>", @"Content\a\deeper\t.htm");
            var changes = TopicLinks.Rebase(Project, source, Full(@"Content\a\t.htm"));
            foreach (var link in changes.Outside) TopicLinks.Drop(source, link);
            Assert.Equal("<body style=\"a: url(../x.png)\"><img srcset=\"../x.png 1x\" /></body></html>", Text(source));
        }

        [Fact]
        public void ALinkFromAnotherFileIsRefused()
        {
            var link = Rebase(Source("<body><img src=\"//x/a.png\" /></body></html>")).Outside.Single();
            Assert.Throws<ArgumentException>(() => TopicLinks.Drop(Source("<body></body></html>", @"Content\other.htm"), link));
        }
    }
}

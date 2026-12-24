using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>A br or hr inside a block separates the text before it from the text after it.</summary>
    public class LineBreakTests : IDisposable
    {
        private readonly string _temp = Path.Combine(Path.GetTempPath(), "flareai-linebreak-" + Guid.NewGuid().ToString("N"));

        public void Dispose() { try { if (Directory.Exists(_temp)) Directory.Delete(_temp, true); } catch (IOException) { } }

        private static string Guide
        {
            get
            {
                var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                while (d != null && !File.Exists(Path.Combine(d.FullName, "FlareAI.sln"))) d = d.Parent;
                return Path.Combine(d.FullName, "styleguide");
            }
        }

        private static StyleEngine Bundled() { return new StyleEngine(new[] { Guide }, Guide); }

        private FakeDocumentAdapter Doc(string body)
        {
            Directory.CreateDirectory(_temp);
            var path = Path.Combine(_temp, Guid.NewGuid().ToString("N") + ".htm");
            File.WriteAllText(path, "<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head><title>t</title></head><body>" + body + "</body></html>");
            return new FakeDocumentAdapter(path, true);
        }

        private static List<XmlNode> Blocks(FakeDocumentAdapter doc)
        {
            return doc.Document.SelectSingleNode("//body").ChildNodes.Cast<XmlNode>().Where(n => n.NodeType == XmlNodeType.Element).ToList();
        }

        private static string Body(FakeDocumentAdapter doc) { return doc.Document.SelectSingleNode("//body").InnerXml; }

        private static ActionRunner Runner() { return new ActionRunner(null, null, 4000, Bundled()); }

        /// <summary>The words each lint hit covers, as the rules saw them.</summary>
        private List<string> Flagged(string body)
        {
            var lines = TextLines.Of(Blocks(Doc(body)), null);
            return Bundled().Lint(lines.ConvertAll(l => l.ToLint()), null).Select(h => lines[h.Index].Text.Substring(h.Start, h.Length)).ToList();
        }

        [Theory]
        [InlineData("<p>in this article.<br />If the location</p>")]
        [InlineData("<p>in this article.<hr />If the location</p>")]
        public void TextAcrossABreak_IsNotRunTogether(string body)
        {
            var line = Assert.Single(TextLines.Of(Blocks(Doc(body)), null)).Text;
            Assert.DoesNotContain("article.If", line);
            Assert.Matches(@"article\.\sIf", line);
        }

        [Theory]
        [InlineData("<p>Save the file. <br />Then close the editor.</p>", " ")]
        [InlineData("<p>Save the file.<br /> Then close the editor.</p>", " ")]
        [InlineData("<p>The update is complete<br />—restart the app.</p>", "\u2014")]
        public void SpacingRules_DoNotReadABreakAsTypedSpaces(string body, string mark)
        {
            Assert.DoesNotContain(Flagged(body), f => mark == " " ? f.Trim().Length == 0 : f.Contains(mark));
        }

        [Fact]
        public void APattern_DoesNotMatchAcrossABreakAsOneWord()
        {
            Assert.DoesNotContain(Flagged("<p>Ask your admin to uti<br />lize it.</p>"), f => f.StartsWith("uti", StringComparison.Ordinal));
            Assert.Contains(Flagged("<p>Ask your admin to utilize<br />it.</p>"), f => f == "utilize");
        }

        [Theory]
        [InlineData("<p>Read this first.<br />You can utilize the form.</p>", "<p>Read this first.<br />You can use the form.</p>")]
        [InlineData("<p>You can utilize the form.<br />Read this first.</p>", "<p>You can use the form.<br />Read this first.</p>")]
        [InlineData("<p>Read this first.<br /><br />You can utilize the form.</p>", "<p>Read this first.<br /><br />You can use the form.</p>")]
        [InlineData("<p><b>Form<br />name</b> that you can utilize.</p>", "<p><b>Form<br />name</b> that you can use.</p>")]
        public void Change_EditsTheFlaggedWords_AndLeavesTheBreak(string body, string expected)
        {
            var doc = Doc(body);
            var runner = Runner();
            var finding = Assert.Single(runner.Lint(Blocks(doc)), f => f.Excerpt == "utilize");

            Assert.Equal(1, runner.ApplyFixes(doc, new[] { finding }, "Change"));

            Assert.Equal(expected, Body(doc));
        }

        [Theory]
        [InlineData("<p>Options<br />Utilize the form.</p>", "<p>Options<br />Use the form.</p>")]
        [InlineData("<p>Options<br />Simply click Save.</p>", "<p>Options<br />Click Save.</p>")]
        [InlineData("<p>You can simply<br />click Save.</p>", "<p>You can <br />click Save.</p>")]
        public void Change_AfterOrBeforeABreak_KeepsTheCapitalization(string body, string expected)
        {
            var doc = Doc(body);
            var runner = Runner();
            var finding = Assert.Single(runner.Lint(Blocks(doc)), f => f.CanFix);

            Assert.Equal(1, runner.ApplyFixes(doc, new[] { finding }, "Change"));

            Assert.Equal(expected, Body(doc));
        }

        [Theory]
        [InlineData("<p>Simply<br />click Save.</p>", "Simply")]
        [InlineData("<p>Read the form. Please<br />sign it.</p>", "Please")]
        public void RemovingASentencesFirstWord_BeforeABreak_IsNotOneStep(string body, string word)
        {
            var finding = Assert.Single(Runner().Lint(Blocks(Doc(body))), f => f.Excerpt == word);

            Assert.False(finding.CanFix);
        }

        [Fact]
        public void APhraseSplitByABreak_IsNamedWithOneSpace()
        {
            var lines = TextLines.Of(Blocks(Doc("<p>Save it in order <br />to keep it.</p>")), null);

            var hit = Assert.Single(Bundled().Lint(lines.ConvertAll(l => l.ToLint()), null), h => h.Match.StartsWith("in order", StringComparison.Ordinal));

            Assert.Equal("in order to", hit.Match);
            Assert.DoesNotContain("  ", hit.Message);
        }

        [Fact]
        public void ABreakAtTheEnd_SeparatesNothing()
        {
            var lines = TextLines.Of(Blocks(Doc("<h2><br />Set up the form.<br /></h2>")), null);
            Assert.Equal("Set up the form.", Assert.Single(lines).Text);
        }

        [Fact]
        public void APhraseSplitByABreak_IsNotReportedAsItsOwnWrongSpelling()
        {
            var e = Bundled();
            var lines = TextLines.Of(Blocks(Doc("<p>Open the Google<br />Cloud console.</p>")), null);
            Assert.DoesNotContain(e.Lint(lines.ConvertAll(l => l.ToLint()), null), h => h.Match.Contains("Google"));
        }
    }
}

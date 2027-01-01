using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>
    /// Code in a topic isn't prose: a code snippet's code, a script, a style block and an equation. No rule reads it and no
    /// change writes into it. Before, Change All turned <c>print('please utilize');</c> into <c>print('use');</c>.
    /// </summary>
    public class CodeLeftAloneTests
    {
        private const string Wrong = "please utilize the API, e.g. www.example.com, and click on Allow";
        private const string Before = "<p>First utilize it.</p>", After = "<p>Then utilize it.</p>";

        /// <summary>{0} is code that every rule would have something to say about.</summary>
        public static IEnumerable<object[]> Code()
        {
            return new[]
            {
                "<MadCap:codeSnippet><MadCap:codeSnippetCopyButton /><MadCap:codeSnippetBody MadCap:useLineNumbers=\"False\" MadCap:lineNumberStart=\"1\" MadCap:continue=\"False\" xml:space=\"preserve\" style=\"mc-code-lang: JavaScript;\">{0}</MadCap:codeSnippetBody></MadCap:codeSnippet>",
                "<MadCap:codeSnippet><MadCap:codeSnippetBody><span style=\"color: blue;\">{0}</span> {0}</MadCap:codeSnippetBody></MadCap:codeSnippet>",
                "<MadCap:codeSnippet>{0}</MadCap:codeSnippet>",
                "<MadCap:codeSnippet><MadCap:anythingElse>{0}</MadCap:anythingElse></MadCap:codeSnippet>",
                "<ol><li><p>Run this.</p><MadCap:codeSnippet><MadCap:codeSnippetBody>{0}</MadCap:codeSnippetBody></MadCap:codeSnippet></li></ol>",
                "<div class=\"note\"><MadCap:codeSnippetBody>{0}</MadCap:codeSnippetBody></div>",
                "<script type=\"text/javascript\">{0}</script>",
                "<div><script>/*<![CDATA[*/ var a = 1; /*]]>*/ {0}</script></div>",
                "<style type=\"text/css\">{0}</style>",
                "<p><MadCap:equation>{0}</MadCap:equation></p>",
                "<p>Work out <MadCap:equation style=\"font-size: 12pt;\">{0}</MadCap:equation> first.</p>",
                "<p>Work out <math xmlns=\"http://www.w3.org/1998/Math/MathML\"><mi>{0}</mi></math> first.</p>",
                "<p>Work out <math><mtext>{0}</mtext></math> first.</p>"
            }.Select(x => new object[] { x });
        }

        [Theory]
        [MemberData(nameof(Code))]
        public void CodeIsNotLinted_AndFixAllLeavesItAsItIs(string markup)
        {
            var code = string.Format(markup, Wrong);
            using (var fx = ReviewFixture.Scratch(Before + code + After))
            {
                fx.Check();

                Assert.DoesNotContain(fx.Session.Findings, f => Wrong.Contains(f.Excerpt) && f.Excerpt != "utilize");
                Assert.Equal(2, fx.Session.Findings.Count(f => f.Excerpt == "utilize"));   // the words around the code are still read

                fx.Session.FixAll();

                Assert.Equal(CodeIn(code), CodeIn(fx.Doc.Xml));
                Assert.Contains("First use it.", fx.AcceptedText);
                Assert.Contains("Then use it.", fx.AcceptedText);
                Assert.Empty(fx.Session.Open());
            }
        }

        [Theory]
        [InlineData("<MadCap:codeSnippet><MadCap:codeSnippetCaption>Utilize the API</MadCap:codeSnippetCaption><MadCap:codeSnippetBody>utilize();</MadCap:codeSnippetBody></MadCap:codeSnippet>", "Utilize")]
        [InlineData("<MadCap:codeSnippet><MadCap:codeSnippetCopyButton /><MadCap:codeSnippetCaption><p>Utilize the API</p></MadCap:codeSnippetCaption><MadCap:codeSnippetBody>utilize();</MadCap:codeSnippetBody></MadCap:codeSnippet>", "Utilize")]
        [InlineData("<div class=\"code\">Always utilize the API.</div>", "utilize")]
        [InlineData("<div class=\"equation\">Always utilize the API.</div>", "utilize")]
        [InlineData("<p>A code snippet can utilize <b>math</b> and a script.</p>", "utilize")]
        [InlineData("<p><code>run()</code> will utilize <b>the API</b>.</p>", "utilize")]
        [InlineData("<p>Solve <MadCap:equation>a + b</MadCap:equation>, then utilize it.</p>", "utilize")]
        public void WordsBesideCode_AreStillLintedAndChanged(string body, string word)
        {
            using (var fx = ReviewFixture.Scratch(body))
            {
                fx.Check();
                fx.Session.Select(Assert.Single(fx.Session.Findings, f => f.Excerpt == word));

                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());

                Assert.Equal(new XmlDocument { InnerXml = fx.Original }.InnerText.Replace(word, word == "Utilize" ? "Use" : "use"), "Topic" + fx.AcceptedText);
            }
        }

        [Fact]
        public void AnEquationKeepsItsSentenceTogether()
        {
            using (var fx = ReviewFixture.Scratch("<p>Work out <MadCap:equation>a + b</MadCap:equation> first.</p>"))
            {
                var line = Assert.Single(TextLines.Of(Blocks(fx), null));
                Assert.Equal("Work out x first.", line.Text);
            }
        }

        /// <summary>The AI sees code as context. It gets no number for it, so no answer can name it.</summary>
        [Theory]
        [MemberData(nameof(Code))]
        public void TheAiCantNameCode(string markup)
        {
            using (var fx = ReviewFixture.Scratch(Before + string.Format(markup, Wrong) + After))
                Assert.DoesNotContain(RunMap.Of(Blocks(fx)).Texts.Values, t => t.Contains(Wrong));
        }

        private static IList<XmlNode> Blocks(ReviewFixture fx) { return BlockSelector.BodyBlocks(BlockSelector.FindBody(fx.Doc.Document)); }

        /// <summary>From the first tag that holds code to the end of the last one, as it is in the file.</summary>
        private static string CodeIn(string xml)
        {
            var start = new[] { "<MadCap:codeSnippet", "<script", "<style", "<MadCap:equation", "<math" }.Select(t => xml.IndexOf(t, System.StringComparison.Ordinal)).Where(i => i >= 0).Min();
            var end = new[] { "</MadCap:codeSnippet", "</script>", "</style>", "</MadCap:equation>", "</math>" }.Select(t => xml.LastIndexOf(t, System.StringComparison.Ordinal)).Max();
            return xml.Substring(start, end - start);
        }
    }
}

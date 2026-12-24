using FlareAI.Core.Actions;
using FlareAI.Integration.Tests.Support;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>A topic with line breaks: Lint Topic reads them as breaks, and Change edits the words after one.</summary>
    public class LineBreakTests
    {
        [Fact]
        public void Change_AfterALineBreak_EditsTheWordsAndKeepsTheBreak()
        {
            using (var fx = ReviewFixture.Scratch("<p>Read the steps in this article.<br />If the form is open, you can utilize it.</p>"))
            {
                var found = fx.LintOnlyCheck();
                Assert.DoesNotContain(found, f => f.Excerpt.Contains("article.If"));
                var finding = Assert.Single(found, f => f.Excerpt == "utilize");
                fx.Session.Select(finding);

                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());

                Assert.Contains("article.<br", fx.Doc.Xml);
                Assert.Contains("you can use it.", fx.AcceptedText);
            }
        }
    }
}

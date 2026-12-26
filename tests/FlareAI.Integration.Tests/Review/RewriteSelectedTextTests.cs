using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>
    /// A change to text that is already selected, as it is after the writer selects its issue in the pane (#550: Rewrite
    /// Paragraph on a numbered step said "Applied 0 of 1").
    /// </summary>
    public class RewriteSelectedTextTests
    {
        private const string Sentence = "Check the details on the screen.";

        private static ReviewFixture Fixture(string body)
        {
            return ReviewFixture.Scratch(body, new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("Check the", "Read the")));
        }

        private static XmlText Run(ReviewFixture fx)
        {
            return TextRuns.Of(new List<XmlNode> { BlockSelector.FindBody(fx.Doc.Document) }).Single(t => t.Value == Sentence);
        }

        private static RewriteProposal Rewrite(ReviewFixture fx)
        {
            var blocks = BlockSelector.SelectBlocks(fx.Doc.Document, new List<XmlNode>()).Take(1).ToList();
            return fx.Runner.Rewrite(fx.Doc, blocks, "Make this plainer.", lint: false);
        }

        [Theory]
        [InlineData("<ol><li>On the main menu, select <b>Alerts</b>.</li><li>" + Sentence + "</li></ol>")]
        [InlineData("<ul><li>First.<ul><li>" + Sentence + "</li></ul></li></ul>")]
        public void TheSentenceIsSelected_Rewrite_ChangesIt(string body)
        {
            using (var fx = Fixture(body))
            {
                Assert.True(fx.Doc.SelectText(Run(fx), 0, Sentence.Length));
                var proposal = Rewrite(fx);

                var summary = fx.Runner.Apply(fx.Doc, proposal, "House Style: rewrite");

                Assert.Equal("Applied as 1 word-level tracked change.", summary);
                Assert.Contains("Read the details on the screen.", fx.AcceptedText);
                Assert.Equal(1, fx.Doc.UndoCount);
                Assert.Empty(fx.Doc.UntrackedWrites);
            }
        }

        [Fact]
        public void TheSameSentenceBeforeAndAfter_TheSelectedOneChanges()
        {
            var item = "<li>" + Sentence + "</li>";
            using (var fx = Fixture("<ol>" + item + item + item + "</ol>"))
            {
                var second = BlockSelector.FindBody(fx.Doc.Document).FirstChild.ChildNodes[1];
                Assert.True(fx.Doc.SelectText((XmlText)second.FirstChild, 0, Sentence.Length));
                var proposal = fx.Runner.Rewrite(fx.Doc, new List<XmlNode> { second }, "Make this plainer.", lint: false);

                fx.Runner.Apply(fx.Doc, proposal, "House Style: rewrite");

                var items = AcceptedView.Of(new List<XmlNode> { BlockSelector.FindBody(fx.Doc.Document).FirstChild })[0].ChildNodes;
                Assert.Equal(new[] { Sentence, "Read the details on the screen.", Sentence }, items.Cast<XmlNode>().Select(n => n.InnerText).ToArray());
            }
        }

        [Fact]
        public void FlareCantSelectTheText_NothingChanges_AndTheWriterIsToldWhy()
        {
            using (var fx = Fixture("<ol><li>" + Sentence + "</li></ol>"))
            {
                var proposal = Rewrite(fx);
                fx.Doc.CantSelect = true;

                var refused = Assert.Throws<ChangeNotMadeException>(() => fx.Runner.Apply(fx.Doc, proposal, "House Style: rewrite"));

                Assert.Equal("Flare couldn't select the text to change, so nothing was changed. Make this change in the topic yourself.", refused.Message);
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Fact]
        public void FlareCantSelectTheText_ChangeInThePane_SaysSo()
        {
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the new list.</p>"))
            {
                fx.Check();
                fx.Session.Select(fx.Session.Findings.First(f => f.Excerpt == "utilize"));
                fx.Doc.CantSelect = true;

                Assert.Equal(AcceptOutcome.NotApplied, fx.Session.Accept());

                Assert.Equal("Flare couldn't select that text, so nothing was changed. Make this change in the topic yourself.", fx.Session.Status);
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }
    }
}

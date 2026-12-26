using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>
    /// Issues with the same text in identical list items, identical paragraphs, or twice in one paragraph (#535): Go To and
    /// Change act on the selected one, and undoing brings back that one.
    /// </summary>
    public class TwinIssueTests
    {
        private const string Sentence = "Always utilize the History page.";
        private const string Changed = "Always use the History page.";

        [Theory]
        [InlineData("<ol><li>" + Sentence + "</li><li>" + Sentence + "</li></ol>")]
        [InlineData("<p>" + Sentence + "</p><p>" + Sentence + "</p>")]
        [InlineData("<p>" + Sentence + " " + Sentence + "</p>")]
        [InlineData("<p><b>Note</b> " + Sentence + "<br/> " + Sentence + "</p>")]
        public void TheSecondTwin_GoToAndChange_ActOnIt(string body)
        {
            using (var fx = ReviewFixture.Scratch(body))
            {
                fx.Check();
                var twins = Twins(fx);
                var before = fx.AcceptedText;

                fx.Session.GoTo(twins[1], true);
                Assert.Equal("utilize", fx.Doc.SelectionText);
                var selected = fx.Doc.SelectedRun;
                var offset = fx.Doc.SelectionStart;
                fx.Session.GoTo(twins[0], true);
                Assert.True(selected != fx.Doc.SelectedRun || offset != fx.Doc.SelectionStart, "the two issues select different places");

                fx.Session.Select(twins[1]);
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());

                var at = before.LastIndexOf("utilize", System.StringComparison.Ordinal);
                Assert.Equal(before.Substring(0, at) + "use" + before.Substring(at + 7), fx.AcceptedText);
                Assert.True(twins[1].IsFixed);
                Assert.False(twins[0].IsFixed);
                Assert.Equal(1, fx.Doc.UndoCount);
                Assert.Equal(0, fx.Session.RecheckApplied());   // the other twin doesn't bring it back

                fx.Doc.Undo();
                Assert.Equal(1, fx.Session.RecheckApplied());
                Assert.False(twins[1].IsFixed);
                Assert.False(twins[1].IsStale);
                Assert.Equal(before, fx.AcceptedText);
                Assert.Empty(fx.Doc.UntrackedWrites);
            }
        }

        [Theory]
        [InlineData("<ol><li>" + Sentence + "</li><li>" + Sentence + "</li><li>" + Sentence + "</li></ol>")]
        [InlineData("<p>" + Sentence + " " + Sentence + " " + Sentence + "</p>")]
        public void EachTwinInTurn_ChangesItsOwnPlace(string body)
        {
            foreach (var order in new[] { new[] { 0, 1, 2 }, new[] { 1, 0, 2 }, new[] { 2, 1, 0 } })
                using (var fx = ReviewFixture.Scratch(body))
                {
                    fx.Check();
                    var twins = Twins(fx);
                    var done = new bool[3];
                    var sentences = fx.AcceptedText;
                    foreach (var i in order)
                    {
                        fx.Session.Select(twins[i]);
                        Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());
                        done[i] = true;
                        var parts = sentences.Split(new[] { "utilize" }, System.StringSplitOptions.None);
                        var expected = parts[0];
                        for (var k = 0; k < 3; k++) expected += (done[k] ? "use" : "utilize") + parts[k + 1];
                        Assert.Equal(expected, fx.AcceptedText);
                    }
                }
        }

        [Fact]
        public void TheSecondStep_Rewrite_TakesOnlyThatStep()
        {
            using (var fx = ReviewFixture.Scratch("<ol><li>" + Sentence + "</li><li>" + Sentence + "</li></ol>"))
            {
                fx.Check();
                var twins = Twins(fx);
                System.Collections.Generic.List<StyleFinding> related;

                var block = fx.Session.RewriteTarget(twins[1], out related);

                Assert.Same(block.ParentNode.LastChild, block);
                Assert.Equal("li", block.LocalName);
                Assert.Contains(twins[1], related);
                Assert.DoesNotContain(twins[0], related);
            }
        }

        // #535's own case: the same spacing issue after each of two bold words, in runs that read alike.
        [Fact]
        public void TwoSpacesAfterEachBoldWord_ChangeTheSecondOne()
        {
            using (var fx = ReviewFixture.Scratch("<p><b>Start</b>.  Then open it. <b>Next</b>.  Then close it.</p>"))
            {
                fx.Check();
                var spacing = fx.Session.Findings.Where(f => f.Rule == "Google.Periods22").OrderBy(f => f.Order).ToArray();
                Assert.Equal(2, spacing.Length);

                fx.Session.Select(spacing[1]);
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());

                Assert.Equal("Start.  Then open it. Next. Then close it.", fx.AcceptedText.Trim());
                Assert.False(spacing[0].IsFixed);
            }
        }

        private static StyleFinding[] Twins(ReviewFixture fx)
        {
            return fx.Session.Findings.Where(f => f.Excerpt == "utilize").OrderBy(f => f.Order).ToArray();
        }
    }
}

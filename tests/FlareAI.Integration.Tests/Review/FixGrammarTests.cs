using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>Rewrite's Fix Grammar (#573): the ordinary rewrite path, with only errors corrected.</summary>
    public class FixGrammarTests
    {
        private static RewriteProposal Fix(ReviewFixture fx)
        {
            var blocks = new List<XmlNode> { BlockSelector.FindBody(fx.Doc.Document).FirstChild };
            return fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", RewritePresets.FixGrammar.CorrectsOnly);
        }

        [Theory]
        // Only the change that needs the author is left out.
        [InlineData("The files are readies. The page is not open.", "The files are ready. The page is open.",
                    "The files are ready. The page is not open.", "removes a \"not\"")]
        // A word or number typed twice in a row is an error, not a change of meaning.
        [InlineData("Do not not close the window.", "Do not close the window.", "Do not close the window.", null)]
        public void OnlyTheChangeThatNeedsTheAuthorIsLeftOut(string before, string answer, string result, string why)
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun(before, answer));
            using (var fx = ReviewFixture.Scratch("<p>" + before + "</p>", llm))
            {
                var proposal = Fix(fx);
                var said = proposal.Held.Concat(proposal.Suggestions.Select(s => s.Reason)).Where(r => why == null || r.Contains(why)).ToList();
                if (proposal.CorrectionsLeft) fx.Runner.Apply(fx.Doc, proposal, "x");
                foreach (var row in proposal.Suggestions.Where(s => why == null || !s.Reason.Contains(why)).ToList()) fx.Runner.Apply(fx.Doc, proposal, row, "x");

                Assert.Contains(result, fx.AcceptedText);
                if (why != null) Assert.Single(said);
            }
        }

        [Fact]
        public void AnErrorIsCorrected_AsOneTrackedChange()
        {
            var llm = new ScriptedLlmClient().WhenTask("rewrite", "{\"changes\":[]}");
            using (var fx = ReviewFixture.Scratch("<p>You recieve the balance.</p>", llm))
            {
                var proposal = Fix(fx);
                fx.Runner.Apply(fx.Doc, proposal, "House Style: Fix Grammar");

                Assert.Contains("change nothing else", llm.Requests[0].System);
                Assert.Contains("You receive the balance.", fx.AcceptedText);
                Assert.Equal(1, fx.Doc.UndoCount);
                Assert.Empty(fx.Doc.UntrackedWrites);
            }
        }

        [Fact]
        public void ACleanParagraphStaysAsItIs()
        {
            var llm = new ScriptedLlmClient().WhenTask("rewrite", "{\"changes\":[],\"needs_restructure\":false,\"note\":\"\"}");
            using (var fx = ReviewFixture.Scratch("<p>The screen shows the balance.</p>", llm))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.WordPlan);
                Assert.Empty(proposal.Held);
                Assert.Equal(1, llm.Calls);
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Fact]
        public void StyleIssuesAlreadyThereAreNotHandedToTheModel_AndGetNoSecondTry()
        {
            var llm = new ScriptedLlmClient().WhenTask("rewrite", "{\"changes\":[],\"needs_restructure\":false,\"note\":\"\"}");
            using (var fx = ReviewFixture.Scratch("<p>Please click on the button, e.g. Save.</p>", llm))
            {
                var proposal = Fix(fx);

                Assert.NotEmpty(proposal.RemainingLint);   // still reported to the writer
                Assert.Equal(1, llm.Calls);
                Assert.DoesNotContain("click", llm.Requests[0].System);
            }
        }

        [Fact]
        public void ASecondSpaceIsTakenOutAsATrackedChange()
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("Open  the file.", "Open the file."));
            using (var fx = ReviewFixture.Scratch("<p>Open  the file.</p>", llm))
            {
                var proposal = Fix(fx);
                fx.Runner.Apply(fx.Doc, proposal, Assert.Single(proposal.Suggestions), "x");

                Assert.Contains("Open the file.", fx.AcceptedText);
            }
        }

        [Fact]
        public void AWordAnotherTopicWritesIsAName()
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("Start the recieve.", "Start the receive."));
            using (var fx = ReviewFixture.Scratch("<p>Start the recieve.</p>", llm))
            {
                fx.Ws.WriteFile("Project.flprj", "<CatapultProject />");
                fx.Ws.WriteFile("Content/Other.htm", "<html><body><p>The recieve service.</p></body></html>");

                var proposal = Fix(fx);

                Assert.Empty(proposal.WordPlan);
                Assert.Empty(proposal.Suggestions);
            }
        }

        [Fact]
        public void AChangeTheSecondCheckRefuses_IsNamedAndNotOffered()
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("list is", "list was"))
                                             .Choosing((a, b) => a.Contains("was") ? "B" : "A");
            using (var fx = ReviewFixture.Scratch("<p>The list is empty.</p>", llm))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.WordPlan);
                Assert.Empty(proposal.Suggestions);
                Assert.Contains("A second check read it as correct.", Assert.Single(proposal.Held));
            }
        }

        [Fact]
        public void TheSameParagraphAskedAgain_TakesTheSavedAnswers()
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("list is", "list was"));
            using (var fx = ReviewFixture.Scratch("<p>The list is empty.</p>", llm))
            {
                fx.Runner.Answers = new ReviewCache();
                var first = Fix(fx);
                var calls = llm.Calls;
                var second = Fix(fx);

                Assert.Equal(calls, llm.Calls);
                Assert.Equal(first.Suggestions.Single().Reason, second.Suggestions.Single().Reason);
            }
        }

        [Fact]
        public void CodeIsLeftAlone()
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("get_recieved", "get_received"));
            using (var fx = ReviewFixture.Scratch("<p>Call <code>get_recieved</code> to read the list.</p>", llm))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.WordPlan);
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }
    }
}

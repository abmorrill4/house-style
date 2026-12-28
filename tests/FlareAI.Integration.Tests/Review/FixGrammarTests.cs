using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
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
        [InlineData("The page send users to it, which use OpenId connect.", "The page sends users to it, which uses OpenID connect.",
                    "The page sends users to it, which uses OpenId connect.", "drops the term \"OpenId\"")]
        [InlineData("You receives 10 emails each months.", "You receive 12 emails each month.",
                    "You receive 10 emails each month.", "changes a number")]
        [InlineData("The files is ready but the page are not open.", "The files are ready but the page is open.",
                    "The files are ready but the page are not open.", "removes a \"not\"")]
        // Writing a term as the glossary has it is a correction. Writing it any other way is not.
        [InlineData("The page send users to it, which use OpenId connect.", "The page sends users to it, which uses OpenID Connect.",
                    "The page sends users to it, which uses OpenID Connect.", null)]
        [InlineData("It use OpenID Connect.", "It uses OpenId Connect.", "It uses OpenID Connect.", "drops the term \"")]
        // A word or number typed twice in a row is an error, not a change of meaning.
        [InlineData("Do not not close the window.", "Do not close the window.", "Do not close the window.", null)]
        public void OnlyTheChangeThatNeedsTheAuthorIsLeftOut(string before, string answer, string result, string why)
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun(before, answer));
            using (var fx = ReviewFixture.Scratch("<p>" + before + "</p>", llm))
            {
                var proposal = Fix(fx);
                fx.Runner.Apply(fx.Doc, proposal, "x");

                Assert.Contains(result, fx.AcceptedText);
                if (why == null) { Assert.Empty(proposal.Held); return; }
                var held = Assert.Single(proposal.Held);
                Assert.StartsWith("House Style left out one change because the suggested wording " + why, held);
            }
        }

        private static bool SentNoFindings(string prompt)
        {
            return Regex.IsMatch(prompt, @"unless the task says otherwise\):\s+\(none\)");
        }

        [Fact]
        public void AnErrorIsCorrected_AsOneTrackedChange()
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("screen show", "screen shows"));
            using (var fx = ReviewFixture.Scratch("<p>The screen show the balance.</p>", llm))
            {
                var proposal = Fix(fx);
                fx.Runner.Apply(fx.Doc, proposal, "House Style: Fix Grammar");

                Assert.Contains("change nothing else", llm.Requests[0].User);
                Assert.Contains("The screen shows the balance.", fx.AcceptedText);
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
                Assert.True(SentNoFindings(llm.Requests[0].User), llm.Requests[0].User);
            }
        }

        [Fact]
        public void AnIssueTheCorrectionAddsGetsASecondTry()
        {
            var llm = new ScriptedLlmClient()
                .Then(ScriptedReview.RewriteRun("Do it in order save.", "Do it in order to save."))
                .Then(ScriptedReview.RewriteRun("Do it in order save.", "Do it in order save."));
            using (var fx = ReviewFixture.Scratch("<p>Do it in order save.</p>", llm))
            {
                var proposal = Fix(fx);

                Assert.Equal(2, llm.Calls);
                Assert.Contains("Your first version added these.", llm.Requests[1].User);
                Assert.True(SentNoFindings(llm.Requests[1].User), llm.Requests[1].User);
                Assert.Empty(proposal.RemainingLint);
            }
        }

        [Fact]
        public void ASecondSpaceIsTakenOutAsATrackedChange()
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("Open  the file.", "Open the file."));
            using (var fx = ReviewFixture.Scratch("<p>Open  the file.</p>", llm))
            {
                var proposal = Fix(fx);
                fx.Runner.Apply(fx.Doc, proposal, "x");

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

                Assert.NotEmpty(Fix(fx).Held);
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

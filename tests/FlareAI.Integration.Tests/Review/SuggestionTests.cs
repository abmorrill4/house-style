using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>The changes Fix Grammar offers instead of making: made or ignored one at a time.</summary>
    public class SuggestionTests
    {
        private static ReviewFixture Topic(string body, params string[] oldThenNew)
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun(oldThenNew[0], oldThenNew[1]));
            return ReviewFixture.Scratch(body, llm);
        }

        private static RewriteProposal Fix(ReviewFixture fx)
        {
            var blocks = BlockSelector.FindBody(fx.Doc.Document).ChildNodes.OfType<XmlElement>().Cast<XmlNode>().ToList();
            return fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);
        }

        // One word to correct, and two changes that are the writer's call: a tense and a negative.
        private const string Before = "The screen show the menu. The file is saved. The list is not empty.";
        private const string Asked = "The screen shows the menu. The file was saved. The list is empty.";

        [Fact]
        public void TheAnswerIsSortedAndNothingIsWrittenYet()
        {
            using (var fx = Topic("<p>" + Before + "</p>", Before, Asked))
            {
                var proposal = Fix(fx);

                Assert.NotEmpty(proposal.WordPlan);
                Assert.Equal(new[] { "The suggestion replaces \"is\" with \"was\".", "The suggestion removes a \"not\" or other negative." },
                             proposal.Suggestions.Select(s => s.Reason).ToArray());
                Assert.Empty(proposal.Held);
                Assert.Equal("House Style found " + Plural.Of(proposal.WordPlan.Count, "correction") + " and 2 suggestions.", proposal.Summary);
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Fact]
        public void ASuggestionIsMadeAsOneTrackedChange_AndUndone()
        {
            using (var fx = Topic("<p>" + Before + "</p>", Before, Asked))
            {
                var proposal = Fix(fx);
                var first = proposal.Suggestions[0];

                Assert.True(fx.Runner.Apply(fx.Doc, proposal, first, "x"));

                Assert.Contains("The screen show the menu. The file was saved. The list is not empty.", fx.AcceptedText);
                Assert.Equal(1, fx.Doc.UndoCount);
                Assert.Empty(fx.Doc.UntrackedWrites);
                Assert.Single(proposal.Suggestions);
                fx.Doc.Undo();
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Fact]
        public void SuggestionsAndCorrectionsGoInInAnyOrder()
        {
            using (var fx = Topic("<p>" + Before + "</p>", Before, Asked))
            {
                var proposal = Fix(fx);

                Assert.True(fx.Runner.Apply(fx.Doc, proposal, proposal.Suggestions[1], "x"));
                fx.Runner.Apply(fx.Doc, proposal, "x");
                Assert.True(fx.Runner.Apply(fx.Doc, proposal, proposal.Suggestions[0], "x"));

                Assert.Contains(Asked, fx.AcceptedText);
                Assert.Empty(proposal.Suggestions);
                Assert.Empty(fx.Doc.UntrackedWrites);
            }
        }

        [Fact]
        public void TheCorrectionsLeaveTheSuggestionsToBeMade()
        {
            using (var fx = Topic("<p>" + Before + "</p>", Before, Asked))
            {
                var proposal = Fix(fx);
                fx.Runner.Apply(fx.Doc, proposal, "x");
                fx.Runner.Prune(fx.Doc, proposal);

                Assert.Equal(2, proposal.Suggestions.Count);
                foreach (var s in proposal.Suggestions.ToList()) Assert.True(fx.Runner.Apply(fx.Doc, proposal, s, "x"));
                Assert.Contains(Asked, fx.AcceptedText);
            }
        }

        [Fact]
        public void AnIgnoredSuggestionLeavesItsTextAlone()
        {
            using (var fx = Topic("<p>" + Before + "</p>", Before, Asked))
            {
                var proposal = Fix(fx);
                proposal.Suggestions.RemoveAt(1);   // what Ignore does

                fx.Runner.Apply(fx.Doc, proposal, proposal.Suggestions[0], "x");
                fx.Runner.Apply(fx.Doc, proposal, "x");

                Assert.Contains("The screen shows the menu. The file was saved. The list is not empty.", fx.AcceptedText);
            }
        }

        [Fact]
        public void ASuggestionWhoseTextHasChangedIsDropped()
        {
            using (var fx = Topic("<p>" + Before + "</p>", Before, Asked))
            {
                var proposal = Fix(fx);
                var tense = proposal.Suggestions[0];
                var run = (XmlText)fx.Doc.Document.SelectSingleNode("//*[local-name()='p']").FirstChild;
                fx.Doc.Edit("writer", () => fx.Doc.ReplaceSpan(run, run.Value.IndexOf("is saved"), 2, "had been"));

                Assert.False(fx.Runner.Apply(fx.Doc, proposal, tense, "x"));
                Assert.DoesNotContain(tense, proposal.Suggestions);
                Assert.Contains("had been", fx.AcceptedText);
                Assert.DoesNotContain("was saved", fx.AcceptedText);
            }
        }

        [Fact]
        public void AWordAddedByASuggestionGoesWhereItWasProposed()
        {
            const string before = "Save the file it closes. Open it.";
            const string after = "Save the file. It closes. Open it.";
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                fx.Runner.Apply(fx.Doc, proposal, Assert.Single(proposal.Suggestions), "x");

                Assert.Contains(after, fx.AcceptedText);
            }
        }

        private static string Shown(Suggestion s, DiffKind without)
        {
            return string.Concat(s.Context.Where(p => p.Kind != without).Select(p => p.Text).ToArray());
        }

        [Fact]
        public void TheHeldChangesInOneSentenceAreOneSuggestion()
        {
            const string before = "Open it. The file is saved and the list is not empty and it will stay. Close it.";
            const string after = "Open it. The file was saved and the list is empty and it would stay. Close it.";
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                var row = Assert.Single(proposal.Suggestions);
                Assert.Equal("The suggestion replaces \"is\" with \"was\". The suggestion removes a \"not\" or other negative. And 1 more change.", row.Reason);
                Assert.Equal("The file is saved and the list is not empty and it will stay.", Shown(row, DiffKind.Inserted));
                Assert.True(fx.Runner.Apply(fx.Doc, proposal, row, "x"));
                Assert.Contains(after, fx.AcceptedText);
                Assert.Equal(1, fx.Doc.UndoCount);
                Assert.Empty(fx.Doc.UntrackedWrites);
            }
        }

        // A correction and a held change in one sentence.
        private const string Mixed = "The screens shows the list is not empty. Close it.";
        private const string MixedAsked = "The screens show the list is empty. Close it.";

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARowAndTheCorrectionsOfItsSentenceGoInInEitherOrder(bool correctionsFirst)
        {
            using (var fx = Topic("<p>" + Mixed + "</p>", Mixed, MixedAsked))
            {
                var proposal = Fix(fx);
                var row = Assert.Single(proposal.Suggestions);
                Assert.NotEmpty(proposal.WordPlan);
                Assert.Equal("The screens shows the list is not empty.", Shown(row, DiffKind.Inserted));

                if (correctionsFirst)
                {
                    fx.Runner.Apply(fx.Doc, proposal, "x");
                    fx.Runner.Prune(fx.Doc, proposal);
                    Assert.Equal("The screens show the list is not empty.", Shown(row, DiffKind.Inserted));
                    Assert.Equal("The screens show the list is empty.", Shown(row, DiffKind.Deleted));
                    Assert.True(fx.Runner.Apply(fx.Doc, proposal, row, "x"));
                }
                else
                {
                    Assert.True(fx.Runner.Apply(fx.Doc, proposal, row, "x"));
                    fx.Runner.Apply(fx.Doc, proposal, "x");
                }

                Assert.Contains(MixedAsked, fx.AcceptedText);
                Assert.Empty(fx.Doc.UntrackedWrites);
            }
        }

        [Theory]
        [InlineData("Call getUserName to start.", "Call getUsername to start.", "\"getUserName\"")]
        [InlineData("Sign in with OAuth now.", "Sign in with Oauth now.", "\"OAuth\"")]
        [InlineData("Use the iOS app.", "Use the ios app.", "\"iOS\"")]
        [InlineData("Wait one minute.", "Wait two minutes.", "a number")]
        [InlineData("Press it twice.", "Press it.", "a number")]
        [InlineData("Open the first tab.", "Open the second tab.", "a number")]
        [InlineData("Cut it in half.", "Cut it in halves.", "a number")]
        public void ATechnicalWordOrNumberWordIsNeverOffered(string before, string after, string what)
        {
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.Suggestions);
                Assert.Empty(proposal.WordPlan);
                Assert.Equal("House Style left out one change because the suggested wording changes " + what + ". Edit it yourself if that is meant.",
                             Assert.Single(proposal.Held));
            }
        }

        [Theory]
        // A flag and text right after a link can't be offered, and are named.
        [InlineData("<p>Pass --force to it.</p>", "Pass --force to it.", "Pass -force to it.")]
        [InlineData("<p>See <a href=\"a.htm\">this</a>were it is.</p>", "were it is.", "here it is.")]
        public void WhatCantBeOfferedIsNamedWithoutAButton(string body, string before, string after)
        {
            using (var fx = Topic(body, before, after))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.Suggestions);
                Assert.Empty(proposal.WordPlan);
                Assert.NotEmpty(proposal.Held.Concat(proposal.LeftOut.Values));
            }
        }

        [Fact]
        public void TextInCodeIsNeitherOfferedNorChanged()
        {
            using (var fx = Topic("<p>Type <code>dont stop</code> now.</p>", "dont stop", "don't go"))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.Suggestions);
                Assert.Empty(proposal.WordPlan);
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Fact]
        public void AFixedIssueAndAnAddedOneStillGetASecondTry()
        {
            // One rule, one hit taken out of the first paragraph by a comma and one added to the second: the count is the same.
            var llm = new ScriptedLlmClient()
                .Then(ScriptedReview.RewriteRun("Cancel it in order to stop.", "Cancel it in order, to stop."))
                .Then(ScriptedReview.RewriteRun("Do it in order save.", "Do it in order to save."))
                .Then(ScriptedReview.RewriteRun("Cancel it in order to stop.", "Cancel it in order, to stop."))
                .Then(ScriptedReview.RewriteRun("Do it in order save.", "Do it in order save."));
            using (var fx = ReviewFixture.Scratch("<p>Cancel it in order to stop.</p><p>Do it in order save.</p>", llm))
            {
                Fix(fx);

                Assert.Equal(4, llm.Calls);
                Assert.Contains("Your first version added these.", llm.Requests[2].User + llm.Requests[3].User);
            }
        }
    }
}

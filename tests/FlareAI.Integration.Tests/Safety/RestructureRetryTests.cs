using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Llm;
using FlareAI.Integration.Tests.Support;
using FlareAI.Core.Editing;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Integration.Tests.Safety
{
    /// <summary>What a restructure asks for, and the one more try it gets when a protected element comes back changed.</summary>
    public class RestructureRetryTests
    {
        private const string Body = "<h1>Setup</h1><p>Open the app and read <a href=\"guide.htm\">the setup guide</a> before you start.</p>";
        private const string Reworded = "<p>Open the app.</p><p>Read <a href=\"guide.htm\">the guide</a> before you start.</p>";
        private const string Kept = "<p>Open the app.</p><p>Read <a href=\"guide.htm\">the setup guide</a> before you start.</p>";

        private static IList<XmlNode> Second(ReviewFixture fx)
        {
            return new List<XmlNode> { BlockSelector.SelectBlocks(fx.Doc.Document, new List<XmlNode>())[1] };
        }

        [Fact]
        public void TheRequestStatesWhatComesBackUnchanged_AndListsIt()
        {
            var llm = new ScriptedLlmClient().Then(ScriptedReview.Revised(Kept));
            using (var fx = ReviewFixture.Scratch(Body, llm))
            {
                fx.Runner.Restructure(fx.Doc, Second(fx), "Split this into two paragraphs.");

                var user = llm.Requests[0].User;
                Assert.Contains("character for character", user);
                Assert.Contains("including a link's own words", user);
                Assert.Contains("\n<a href=\"guide.htm\">the setup guide</a>\n", user);
                Assert.Equal(1, llm.Calls);
            }
        }

        [Fact]
        public void ARewordedLink_IsAskedForOnceMore_AndTheSecondReplyIsApplied()
        {
            var llm = new ScriptedLlmClient().Then(ScriptedReview.Revised(Reworded)).Then(ScriptedReview.Revised(Kept));
            using (var fx = ReviewFixture.Scratch(Body, llm))
            {
                int before, after; double usd;
                Usage.Totals(out before, out usd);
                var proposal = fx.Runner.Restructure(fx.Doc, Second(fx), "Split this into two paragraphs.");
                Usage.Totals(out after, out usd);

                Assert.True(proposal.Validation.IsValid);
                Assert.Equal(2, llm.Calls);
                Assert.True(after >= before + 2);   // both calls are in the session's cost
                Assert.Contains("The link text 'the setup guide' was changed. Return it exactly.", llm.Requests[1].User);
                Assert.StartsWith(llm.Requests[0].User, llm.Requests[1].User);
                fx.Runner.Apply(fx.Doc, proposal, "House Style: rewrite");
                Assert.Contains(">the setup guide</a>", fx.Doc.Xml);
            }
        }

        [Fact]
        public void ALinkRewordedTwice_IsRefusedAfterOneRetry()
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "restructure", ScriptedReview.Revised(Reworded));
            using (var fx = ReviewFixture.Scratch(Body, llm))
            {
                var proposal = fx.Runner.Restructure(fx.Doc, Second(fx), "Split this into two paragraphs.");

                Assert.False(proposal.Validation.IsValid);
                Assert.Equal(2, llm.Calls);
                Assert.Equal("House Style didn't use this suggestion because it moved or copied a link, or changed its text.", proposal.Validation.Refusal);
                Assert.Throws<ChangeNotMadeException>(() => fx.Runner.Apply(fx.Doc, proposal, "House Style: rewrite"));
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        private const string Note = "<h1>Setup</h1><p class=\"Note\">Save your <span class=\"Term\">work file</span> first. The update closes every open file.</p>";
        private const string NoteWhole = "<p class=\"Note\">Save your <span class=\"Term\">work file</span> first. The update closes every open file.</p>";
        private const string NoteSplit = "<p class=\"Note\">Save your <span class=\"Term\">work file</span> first.</p><p class=\"Note\">The update closes every open file.</p>";
        private const string NoteHalfMarked = "<p class=\"Note\">Save your <span class=\"Term\">work file</span> first.</p><p>The update closes every open file.</p>";

        [Fact]
        public void TheRequestLetsAClassedParagraphBeSplit_AndListsOnlyWhatIsInline()
        {
            var llm = new ScriptedLlmClient().Then(ScriptedReview.Revised(NoteSplit));
            using (var fx = ReviewFixture.Scratch(Note, llm))
            {
                var proposal = fx.Runner.Restructure(fx.Doc, Second(fx), "Split this into two paragraphs.");

                var user = llm.Requests[0].User;
                Assert.Contains("can be split", user);
                Assert.Contains("Give every piece the same class and condition", user);
                Assert.Contains("these are:\n<span class=\"Term\">work file</span>\n\n", user);   // the span, not its paragraph
                Assert.DoesNotContain("any text that carries a class", user);
                Assert.True(proposal.Validation.IsValid);
                Assert.Null(proposal.NoChange);
                Assert.Equal(1, llm.Calls);
            }
        }

        [Fact]
        public void APieceThatLostTheClass_IsAskedForOnEveryPiece()
        {
            var llm = new ScriptedLlmClient().Then(ScriptedReview.Revised(NoteHalfMarked)).Then(ScriptedReview.Revised(NoteSplit));
            using (var fx = ReviewFixture.Scratch(Note, llm))
            {
                var proposal = fx.Runner.Restructure(fx.Doc, Second(fx), "Split this into two paragraphs.");

                Assert.Contains("Keep class=\"Note\" on every piece", llm.Requests[1].User);
                Assert.DoesNotContain("Return it exactly, with that mark", llm.Requests[1].User);
                Assert.True(proposal.Validation.IsValid);
            }
        }

        [Fact]
        public void ARetryThatGivesTheTextBackUnchanged_KeepsTheRefusal()
        {
            var llm = new ScriptedLlmClient().Then(ScriptedReview.Revised(NoteHalfMarked)).Then(ScriptedReview.Revised(NoteWhole));
            using (var fx = ReviewFixture.Scratch(Note, llm))
            {
                var proposal = fx.Runner.Restructure(fx.Doc, Second(fx), "Split this into two paragraphs.");

                Assert.Equal(2, llm.Calls);
                Assert.False(proposal.Validation.IsValid);
                Assert.Equal("House Style didn't use this suggestion because it moved or copied a style class or condition, or changed its text.", proposal.Validation.Refusal);
            }
        }

        [Fact]
        public void AFirstReplyThatIsUnchanged_SaysItCouldNotRestructure()
        {
            var llm = new ScriptedLlmClient().Then(ScriptedReview.Revised(NoteWhole));
            using (var fx = ReviewFixture.Scratch(Note, llm))
            {
                var proposal = fx.Runner.Restructure(fx.Doc, Second(fx), "Split this into two paragraphs.");

                Assert.Equal("House Style couldn't restructure this text. Try describing the new paragraphs or list you want.", proposal.NoChange);
                Assert.Equal(1, llm.Calls);
            }
        }
    }
}

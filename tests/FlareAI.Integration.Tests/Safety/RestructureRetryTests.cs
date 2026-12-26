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
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }
    }
}

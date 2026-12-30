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
    /// <summary>
    /// With the shipped table: a change that a check with a poor or unjudged record proposed is never above Low, whatever
    /// route made it a correction, so Change All leaves it.
    /// </summary>
    public class FixLevelSourceTests
    {
        [Theory]
        [InlineData("Declare dont before you use it.", "Declare don't before you use it.", "don't")]
        [InlineData("The adn field is empty.", "The and field is empty.", "and")]
        [InlineData("Set the buttom property.", "Set the bottom property.", "bottom")]
        [InlineData("Open the calender.", "Open the calendar.", "calendar")]
        [InlineData("Three attempts is the limit.", "Three attempts are the limit.", "are")]
        [InlineData("The command to run is git push origin main", "The command to run is git push origin main.", ".")]
        [InlineData("Enter the following command: docker compose up", "Enter the following command: docker compose up.", ".")]
        public void AThinSourceIsNeverAboveLow(string before, string answer, string now)
        {
            var llm = new ScriptedLlmClient()
                .Choosing((a, b) => a == answer ? "A" : "B")
                .When(r => r.Task == "rewrite", ScriptedReview.RewriteRun(before, answer));
            using (var fx = ReviewFixture.Scratch("<p>" + before + "</p>", llm))
            {
                var blocks = new List<XmlNode> { BlockSelector.FindBody(fx.Doc.Document).FirstChild };
                var proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);

                var rows = FixList.Of(proposal, fx.Runner.Spelling).Rows;
                if (now != ".") Assert.NotEmpty(rows);
                Assert.All(rows, r => Assert.True(r.Level == FixLevel.Low,
                    string.Join(", ", r.Change.Edits.Select(e => e.Text).ToArray()) + " is " + r.Level + " (" + r.Change.Source + ")"));
            }
        }
    }
}

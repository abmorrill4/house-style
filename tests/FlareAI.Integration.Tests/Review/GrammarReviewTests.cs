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
    /// <summary>What Fix Grammar does with an answer it can't use, and with what the second check hasn't seen.</summary>
    public class GrammarReviewTests
    {
        private const string Unreadable = "not an answer";

        private static RewriteProposal Fix(ReviewFixture fx)
        {
            var blocks = BlockSelector.FindBody(fx.Doc.Document).ChildNodes.OfType<XmlElement>().Cast<XmlNode>().ToList();
            return fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);
        }

        private static ScriptedLlmClient Proposes(string read, string asked)
        {
            return new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun(read, asked));
        }

        private static ScriptedLlmClient NoChanges() { return new ScriptedLlmClient().WhenTask("rewrite", "{\"changes\":[]}"); }

        // The second check takes whichever version lacks the words.
        private static ScriptedLlmClient Rejecting(ScriptedLlmClient llm, string words)
        {
            return llm.Choosing((a, b) => a.Contains(words) ? "B" : "A");
        }

        private static string Corrected(ReviewFixture fx, RewriteProposal proposal)
        {
            if (proposal.WordPlan.Count > 0) fx.Runner.Apply(fx.Doc, proposal, "x");
            return fx.AcceptedText;
        }

        [Fact]
        public void AGuessTheSecondCheckRejectsIsNotMade()
        {
            using (var fx = ReviewFixture.Scratch("<p>We think its already saved.</p>", Rejecting(NoChanges(), "it's")))
                Assert.Contains("We think its already saved.", Corrected(fx, Fix(fx)));
        }

        [Fact]
        public void AChangeOnTopOfACheckIsAskedAbout_AndTheChecksOwnCorrectionStays()
        {
            var llm = Rejecting(Proposes("Open an account in the menu.", "Open the account in the menu."), "the account");
            using (var fx = ReviewFixture.Scratch("<p>Open a account in the menu.</p>", llm))
                Assert.Contains("Open an account in the menu.", Corrected(fx, Fix(fx)));
        }

        [Fact]
        public void AnArticleThatDoesNotFitTheNextWordIsNotACorrection()
        {
            using (var fx = ReviewFixture.Scratch("<p>Add a user to the list.</p>", Proposes("Add a user to the list.", "Add an user to the list.")))
                Assert.Contains("Add a user to the list.", Corrected(fx, Fix(fx)));
        }

        [Fact]
        public void ASentenceCheckThatCantBeReadKeepsTheRestOfTheResult()
        {
            const string typed = "You recieve the menu when you select Save it closes the window.";
            var llm = new ScriptedLlmClient()
                .When(r => r.Schema?["properties"]?["both_complete"] != null, ScriptedLlmClient.Reply.Text(Unreadable))
                .When(r => r.Task == "rewrite", ScriptedReview.RewriteRun(typed.Replace("recieve", "receive"), "You receive the menu when you select Save. It closes the window."));
            using (var fx = ReviewFixture.Scratch("<p>" + typed + "</p>", llm))
            {
                var proposal = Fix(fx);

                Assert.Contains(llm.Requests, r => r.Schema["properties"]["both_complete"] != null);
                Assert.Contains("You receive the menu", Corrected(fx, proposal));
            }
        }

        [Fact]
        public void AnAnswerThatCantBeReadIsSaid()
        {
            var llm = new ScriptedLlmClient().WhenTask("rewrite", Unreadable);
            using (var fx = ReviewFixture.Scratch("<p>The list of files are shown in the pane.</p>", llm))
            {
                var proposal = Fix(fx);

                Assert.Contains(proposal.Notes, n => n.Contains("The list of files") && n.Contains("Run Fix Grammar again"));
                Assert.DoesNotContain("no errors", proposal.Summary);
            }
        }

        [Theory]
        [InlineData("en-US", "US English")]
        [InlineData("en-GB", "English (United Kingdom)")]
        public void TheModelIsToldTheTopicsLanguage(string language, string named)
        {
            var llm = NoChanges();
            using (var fx = ReviewFixture.Scratch("<p>The list is shown in the pane.</p>", llm))
            {
                fx.Doc.Document.DocumentElement.SetAttribute("lang", "http://www.w3.org/XML/1998/namespace", language);
                Fix(fx);

                Assert.Contains(named + " technical documentation", Assert.Single(llm.Requests).System);
            }
        }

        [Fact]
        public void TheSecondCheckIsNotShownTextThatIsDeleted()
        {
            var shown = new List<string>();
            var llm = Proposes("list are empty.", "list are blank.").Choosing((a, b) => { lock (shown) shown.Add(a + "|" + b); return "both"; });
            using (var fx = ReviewFixture.Scratch("<p>The <MadCap:change MadCap:changes=\"1\">old </MadCap:change>list are empty.</p>", llm))
            {
                var document = fx.Doc.Document;
                var data = document.CreateElement("MadCap", "changeData", BlockSelector.MadCapNs);
                var removed = document.CreateElement("MadCap", "RemoveChange", BlockSelector.MadCapNs);
                removed.SetAttribute("id", BlockSelector.MadCapNs, "1");
                data.AppendChild(removed);
                var head = document.CreateElement("head", document.DocumentElement.NamespaceURI);
                head.AppendChild(data);
                document.DocumentElement.PrependChild(head);

                Fix(fx);

                Assert.NotEmpty(shown);
                Assert.DoesNotContain(shown, s => s.Contains("old"));
            }
        }
    }
}

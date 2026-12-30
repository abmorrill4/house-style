using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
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
            // The checks that need no AI have already run on the text the model reads.
            var read = oldThenNew[0].Replace("recieve", "receive").Replace("teh ", "the ").Replace("a email", "an email.");
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun(read, oldThenNew[1]));
            return ReviewFixture.Scratch(body, llm);
        }

        private static RewriteProposal Fix(ReviewFixture fx)
        {
            var blocks = BlockSelector.FindBody(fx.Doc.Document).ChildNodes.OfType<XmlElement>().Cast<XmlNode>().ToList();
            return fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);
        }

        // One misspelling to correct, and two changes that are the writer's call: a tense and a negative.
        private const string Before = "You recieve the menu. The file is saved. The list is not empty.";
        private const string Asked = "You receive the menu. The file was saved. The list is empty.";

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

                fx.Runner.Apply(fx.Doc, proposal, first, "x");

                Assert.Contains("You recieve the menu. The file was saved. The list is not empty.", fx.AcceptedText);
                Assert.Equal(1, fx.Doc.UndoCount);
                Assert.Empty(fx.Doc.UntrackedWrites);
                Assert.Single(proposal.Suggestions);
                fx.Doc.Undo();
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Fact]
        public void EachUndoTakesBackOneStepExactly_WithNoSpaceLeftBehind()
        {
            const string typed = "You can see and recieve a balance. The list is empty. Select Save.";
            const string asked = "You must see and receive a balance. The list was empty. Select Save.";
            using (var fx = Topic("<p>" + typed + "</p>", typed, asked))
            {
                var proposal = Fix(fx);
                fx.Runner.Apply(fx.Doc, proposal, "x");
                var corrected = fx.Doc.Xml;
                fx.Runner.Apply(fx.Doc, proposal, proposal.Suggestions[0], "x");
                Assert.Contains("You must see and receive a balance. The list is empty.", fx.AcceptedText);
                Assert.DoesNotContain("  ", fx.AcceptedText.Trim().Split('\n').Last().Trim());

                fx.Doc.Undo();
                Assert.Equal(corrected, fx.Doc.Xml);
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

                fx.Runner.Apply(fx.Doc, proposal, proposal.Suggestions[1], "x");
                fx.Runner.Apply(fx.Doc, proposal, "x");
                fx.Runner.Apply(fx.Doc, proposal, proposal.Suggestions[0], "x");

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

                Assert.Equal(2, proposal.Suggestions.Count);
                foreach (var s in proposal.Suggestions.ToList()) fx.Runner.Apply(fx.Doc, proposal, s, "x");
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

                Assert.Contains("You receive the menu. The file was saved. The list is not empty.", fx.AcceptedText);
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

                var said = Assert.Throws<ChangeNotMadeException>(() => fx.Runner.Apply(fx.Doc, proposal, tense, "x"));
                Assert.Equal("The text has changed since House Style checked it, so nothing was changed. Run Fix Grammar again.", said.Message);
                Assert.Contains(tense, proposal.Suggestions);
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
        public void EachHeldChangeInASentenceIsItsOwnSuggestion()
        {
            const string before = "Open it. The file is saved and the list is not empty and it will stay. Close it.";
            const string after = "Open it. The file was saved and the list is empty and it would stay. Close it.";
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                Assert.Equal(3, proposal.Suggestions.Count);
                Assert.Equal(new[] { "The suggestion replaces \"is\" with \"was\".", "The suggestion removes a \"not\" or other negative." },
                             proposal.Suggestions.Take(2).Select(s => s.Reason).ToArray());
                Assert.All(proposal.Suggestions, s => Assert.Equal("The file is saved and the list is not empty and it will stay.", Shown(s, DiffKind.Inserted)));
                foreach (var row in proposal.Suggestions.ToList()) fx.Runner.Apply(fx.Doc, proposal, row, "x");
                Assert.Contains(after, fx.AcceptedText);
                Assert.Equal(3, fx.Doc.UndoCount);
                Assert.Empty(fx.Doc.UntrackedWrites);
            }
        }

        // A correction and a held change in one sentence.
        private const string Mixed = "You recieve the list and it is not empty. Close it.";
        private const string MixedAsked = "You receive the list and it is empty. Close it.";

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
                Assert.Equal("You recieve the list and it is not empty.", Shown(row, DiffKind.Inserted));
                Assert.Equal("You recieve the list and it is empty.", Shown(row, DiffKind.Deleted));

                if (correctionsFirst)
                {
                    fx.Runner.Apply(fx.Doc, proposal, "x");
                    Assert.Equal("You receive the list and it is not empty.", Shown(row, DiffKind.Inserted));
                    Assert.Equal("You receive the list and it is empty.", Shown(row, DiffKind.Deleted));
                    fx.Runner.Apply(fx.Doc, proposal, row, "x");
                }
                else
                {
                    fx.Runner.Apply(fx.Doc, proposal, row, "x");   // the sentence's correction stays for Change All
                    Assert.True(proposal.CorrectionsLeft);
                    fx.Runner.Apply(fx.Doc, proposal, "x");
                }

                Assert.Contains(MixedAsked, fx.AcceptedText);
                Assert.Empty(fx.Doc.UntrackedWrites);
            }
        }

        [Theory]
        [InlineData("Wait one minute.", "Wait two minutes.", "a number")]
        [InlineData("Press it twice.", "Press it.", "a number")]
        [InlineData("Open the first tab.", "Open the second tab.", "a number")]
        [InlineData("Cut it in half.", "Cut it in halves.", "a number")]
        [InlineData("Wait thirty days.", "Wait forty days.", "a number")]
        [InlineData("It has millions of rows.", "It has billions of rows.", "a number")]
        [InlineData("Add zero rows.", "Add dozens rows.", "a number")]
        [InlineData("Buy a phone today.", "Buy an iPhone today.", "\"iPhone\"")]
        public void ANumberWordOrANewNameIsNeverOffered(string before, string after, string what)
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

        // A name is never shown to the AI as text it can rewrite, so an answer that rewrites it is dropped without a word.
        [Theory]
        [InlineData("Call getUserName to start.", "Call getUsername to start.")]
        [InlineData("Sign in with OAuth now.", "Sign in with Oauth now.")]
        [InlineData("Use the iOS app.", "Use the ios app.")]
        [InlineData("Use the api now.", "Use the API now.")]
        [InlineData("Pass --force to it.", "Pass -force to it.")]
        public void ATechnicalWordIsNeverChanged(string before, string after)
        {
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.Suggestions);
                Assert.Empty(proposal.WordPlan);
            }
        }

        // What Fix Grammar isn't sure of: offered or named, and Change All writes none of it.
        [Theory]
        [InlineData("The signature are locked.", "The signatures are locked.")]
        [InlineData("He said that that works.", "He said that works.")]
        [InlineData("He had had enough.", "He had enough.")]
        [InlineData("What it is is a file.", "What it is a file.")]
        [InlineData("First, open it.", "First open it.")]
        [InlineData("Install it. nginx starts.", "Install it. Nginx starts.")]
        [InlineData("Use a tool, e.g. make.", "Use a tool, e.g. Make.")]
        [InlineData("You want go.", "You want to go.")]
        [InlineData("Make sure it runs.", "Make sure that it runs.")]
        [InlineData("Run nmcli now.", "Run nuclei now.")]
        [InlineData("Deploy with nuxt today.", "Deploy with next today.")]
        [InlineData("Scan it with trivy.", "Scan it with trivia.")]
        [InlineData("Sign in to zitadel.", "Sign in to citadel.")]
        [InlineData("Check mdadm now.", "Check mad now.")]
        [InlineData("Run isort first.", "Run sort first.")]
        public void WhatIsntCertainIsNeverChangedByChangeAll(string before, string after)
        {
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.WordPlan);
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Theory]
        [InlineData("You recieve teh mail.", "You receive the mail.")]
        [InlineData("It was seperate untill now.", "It was separate until now.")]
        [InlineData("The the file is open.", "The file is open.")]
        [InlineData("Open the file and and close it.", "Open the file and close it.")]
        [InlineData("Read the documenttation.", "Read the documentation.")]
        public void WhatIsCertainIsACorrection(string before, string after)
        {
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.Suggestions);
                Assert.Empty(proposal.Held);
                fx.Runner.Apply(fx.Doc, proposal, "x");
                Assert.Contains(after, fx.AcceptedText);
            }
        }

        // Right as they are, but no check without AI says the same, so each one is the writer's to make.
        [Theory]
        [InlineData("Save it, then close it.", "Save it. Then close it.")]
        public void WhatNoCheckBacksIsASuggestion(string before, string after)
        {
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                Assert.NotEmpty(proposal.Suggestions);
                if (proposal.CorrectionsLeft) fx.Runner.Apply(fx.Doc, proposal, "x");
                foreach (var row in proposal.Suggestions.ToList()) fx.Runner.Apply(fx.Doc, proposal, row, "x");
                Assert.Contains(after, fx.AcceptedText);
            }
        }

        [Theory]
        [InlineData("This are the recent payments.", "These are the recent payments.")]
        [InlineData("Done. These is the last step.", "Done. This is the last step.")]
        public void ADemonstrativeThatStartsASentenceAndDisagreesIsACorrection(string before, string after)
        {
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.Suggestions);
                fx.Runner.Apply(fx.Doc, proposal, "x");
                Assert.Contains(after, fx.AcceptedText);
            }
        }

        [Fact]
        public void ADemonstrativeInsideASentenceIsTheWritersCall()
        {
            const string before = "The settings for this are on the menu.";
            const string after = "The settings for these are on the menu.";
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.WordPlan);
                Assert.Equal("The suggestion changes \"this\" to \"these\" to agree with \"are\".", Assert.Single(proposal.Suggestions).Reason);
            }
        }

        [Fact]
        public void AnAnswerThatLosesANameIsAskedForAgain_AndThenNamed()
        {
            const string body = "<p>They are readies for the API.</p>";
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("They are readies for the {{1}}.", "They are ready."));
            using (var fx = ReviewFixture.Scratch(body, llm))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.Suggestions);
                Assert.Equal("House Style left \"They are readies for the API.\" as it was. The AI's correction changed a name, number, or code in it.",
                             Assert.Single(proposal.Held));
                Assert.Equal(2, llm.Requests.Count);
            }
        }

        [Fact]
        public void AMarkerWithABraceDroppedIsPutBack()
        {
            const string body = "<p>They are readies for the API.</p>";
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("They are readies for the {{1}}.", "They were ready for the {{1}."));
            using (var fx = ReviewFixture.Scratch(body, llm))
            {
                var row = Assert.Single(Fix(fx).Suggestions);
                Assert.Equal("They were ready for the API.", Shown(row, DiffKind.Deleted));
            }
        }

        [Fact]
        public void ACommaNoCheckAsksForIsNotOffered()
        {
            using (var fx = Topic("<p>Then open it.</p>", "Then open it.", "Then, open it."))
            {
                var proposal = Fix(fx);

                Assert.Empty(proposal.Suggestions);
                Assert.Empty(proposal.WordPlan);
            }
        }

        // Change All and two rows, in every order.
        private const string Job = "The job is not done. The file is saved and you will recieve a email";
        private const string JobAsked = "The job is done. The file was saved and you will receive an email.";

        [Theory]
        [InlineData("all", "0", "1")]
        [InlineData("all", "1", "0")]
        [InlineData("0", "all", "1")]
        [InlineData("1", "all", "0")]
        [InlineData("0", "1", "all")]
        [InlineData("1", "0", "all")]
        public void ChangeAllAndTheRowsGoInInEveryOrder(string first, string second, string third)
        {
            using (var fx = Topic("<p>" + Job + "</p>", Job, JobAsked))
            {
                var proposal = Fix(fx);
                var rows = proposal.Suggestions.ToList();
                Assert.Equal(2, rows.Count);

                foreach (var step in new[] { first, second, third })
                    if (step != "all") fx.Runner.Apply(fx.Doc, proposal, rows[int.Parse(step)], "x");
                    else if (proposal.CorrectionsLeft) fx.Runner.Apply(fx.Doc, proposal, "x");

                Assert.Contains(JobAsked, fx.AcceptedText);
                Assert.Empty(fx.Doc.UntrackedWrites);
                Assert.False(proposal.CorrectionsLeft);
            }
        }

        [Fact]
        public void AReplacedModalIsNamedAsAChange()
        {
            const string before = "You can close the window.";
            const string after = "You must close the window.";
            using (var fx = Topic("<p>" + before + "</p>", before, after))
            {
                Assert.Equal("The suggestion changes \"can\" to \"must\", which changes what the text requires or allows.",
                             Assert.Single(Fix(fx).Suggestions).Reason);
            }
        }

        // The paragraph as Flare 2026 held it after Change All on the test VM: CDATA spaces and both sides of the change.
        [Fact]
        public void ARowReadsTheTrackedChangeAsFlareWritesIt()
        {
            const string body = "<p><a href=\"a.htm\">The payments page</a><![CDATA[ ]]><MadCap:change MadCap:changes=\"2\">shows</MadCap:change>" +
                                "<![CDATA[]]><MadCap:change MadCap:changes=\"1\">show</MadCap:change> your history and you can see alerts.</p>";
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite",
                ScriptedReview.RewriteRun(" your history and you can see alerts.", " your history and you must see alerts."));
            using (var fx = ReviewFixture.Scratch(body, llm))
            {
                var document = fx.Doc.Document;
                var data = document.CreateElement("MadCap", "changeData", BlockSelector.MadCapNs);
                var removed = document.CreateElement("MadCap", "RemoveChange", BlockSelector.MadCapNs);
                removed.SetAttribute("id", BlockSelector.MadCapNs, "1");
                data.AppendChild(removed);
                var head = document.CreateElement("head", document.DocumentElement.NamespaceURI);
                head.AppendChild(data);
                document.DocumentElement.PrependChild(head);

                var proposal = Fix(fx);
                var row = Assert.Single(proposal.Suggestions);

                Assert.Equal("The payments page shows your history and you can see alerts.", Shown(row, DiffKind.Inserted));
                fx.Runner.Apply(fx.Doc, proposal, row, "x");
                Assert.Contains("must", fx.AcceptedText);
            }
        }

        [Theory]
        // Text right after a link can't be offered, and is named.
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
    }
}

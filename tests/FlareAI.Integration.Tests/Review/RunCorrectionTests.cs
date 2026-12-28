using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>
    /// What the run contract lets through for each preset on the Rewrite menu (#573): legitimate corrections after inline
    /// markup, with "&gt;" or "&amp;", and not the damage the contract is there to stop. And what the writer is told.
    /// </summary>
    public class RunCorrectionTests
    {
        public static IEnumerable<object[]> Presets()
        {
            return new[] { RewritePresets.FixGrammar, RewritePresets.Shorten, RewritePresets.Simplify }.Select(p => new object[] { p.Id });
        }

        private static RewritePreset Preset(string id)
        {
            return new[] { RewritePresets.FixGrammar, RewritePresets.Shorten, RewritePresets.Simplify }.Single(p => p.Id == id);
        }

        private static RewriteProposal Run(ReviewFixture fx, string preset)
        {
            var p = Preset(preset);
            var blocks = new List<XmlNode> { BlockSelector.FindBody(fx.Doc.Document).FirstChild };
            return fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(p), true, "rewrite", p.CorrectsOnly);
        }

        /// <summary>A model that answers the run holding <paramref name="old"/> with <paramref name="text"/>, every time.</summary>
        private static ScriptedLlmClient Answers(string run, string text, string note = "")
        {
            var json = new JObject
            {
                ["changes"] = run == null ? new JArray() : new JArray(new JObject { ["run_id"] = run, ["text"] = text }),
                ["needs_restructure"] = false, ["note"] = note
            };
            return new ScriptedLlmClient().WhenTask("rewrite", json.ToString());
        }

        private const string AfterBold = "<p>Click <b>Save</b> to stores youre changes.</p>";

        [Theory, MemberData(nameof(Presets))]
        public void OnlyFixGrammarCorrectsTheWordsAfterBold(string preset)
        {
            var llm = Answers("r3", " to store your changes.");
            using (var fx = ReviewFixture.Scratch(AfterBold, llm))
            {
                var proposal = Run(fx, preset);
                if (!Preset(preset).CorrectsOnly)
                {
                    // A rewording must keep the words that finish the sentence exactly, so this answer is refused after a retry.
                    Assert.Empty(proposal.WordPlan);
                    Assert.Single(proposal.LeftOut);
                    return;
                }
                fx.Runner.Apply(fx.Doc, proposal, "x");

                Assert.Equal(1, llm.Calls);
                Assert.Contains("Click Save to store your changes.", fx.AcceptedText);
                Assert.Empty(proposal.LeftOut);
            }
        }

        [Theory, MemberData(nameof(Presets))]
        public void ANewSentenceInPlaceOfTheWordsAfterBoldIsLeftOut_AndTheWriterIsTold(string preset)
        {
            using (var fx = ReviewFixture.Scratch(AfterBold, Answers("r3", "screen appears.")))
            {
                var proposal = Run(fx, preset);

                Assert.Empty(proposal.WordPlan);
                Assert.Equal(fx.Original, fx.Doc.Xml);
                Assert.Equal("No wording changes. House Style didn't make a suggested change to \"to stores youre changes.\". Check that text yourself.",
                             proposal.NothingToApply(Preset(preset).CorrectsOnly));
            }
        }

        [Theory, MemberData(nameof(Presets))]
        public void TheWordsAfterBoldDroppedForTheNextSentenceArePutBack(string preset)
        {
            using (var fx = ReviewFixture.Scratch("<p>Open the <b>Transfers</b> page. Your transfer are ready.</p>", Answers("r3", "Your transfer is ready.")))
            {
                var proposal = Run(fx, preset);
                fx.Runner.Apply(fx.Doc, proposal, "x");

                Assert.Contains("Open the Transfers page. Your transfer is ready.", fx.AcceptedText);
            }
        }

        [Theory, MemberData(nameof(Presets))]
        public void AGreaterThanSignIsText(string preset)
        {
            using (var fx = ReviewFixture.Scratch("<p>Select File &gt; Open to view youre files.</p>", Answers("r1", "Select File > Open to view your files.")))
            {
                var proposal = Run(fx, preset);
                fx.Runner.Apply(fx.Doc, proposal, "x");

                Assert.Contains("Select File > Open to view your files.", fx.AcceptedText);
            }
        }

        [Theory, MemberData(nameof(Presets))]
        public void AnEscapeTheModelCopiedIsNotWrittenOnThePage(string preset)
        {
            using (var fx = ReviewFixture.Scratch("<p>Read the terms &amp; condition.</p>", Answers("r1", "Read the terms &amp; conditions.")))
            {
                var proposal = Run(fx, preset);
                fx.Runner.Apply(fx.Doc, proposal, "x");

                Assert.Contains("Read the terms & conditions.", fx.AcceptedText);
                Assert.DoesNotContain("&amp;amp;", fx.Doc.Xml);
            }
        }

        [Theory, MemberData(nameof(Presets))]
        public void MarkupAndRunMarkersAreRefused(string preset)
        {
            foreach (var bad in new[] { "Save <b>the</b> file.", "Save &lt;br/&gt; the file.", "⟦r1⟧Save the file.⟦/r1⟧" })
                using (var fx = ReviewFixture.Scratch("<p>Save the flie.</p>", Answers("r1", bad)))
                {
                    var proposal = Run(fx, preset);

                    Assert.Empty(proposal.WordPlan);
                    Assert.Equal(fx.Original, fx.Doc.Xml);
                    Assert.Single(proposal.LeftOut);
                    Assert.DoesNotContain("found no", proposal.NothingToApply(true));
                }
        }

        [Fact]
        public void ANoteWithNoChangeIsShown()
        {
            using (var fx = ReviewFixture.Scratch("<p>Click the to continue.</p>", Answers(null, null, "A word is missing after \"the\".")))
                Assert.Equal("No wording changes. The AI left a note for you. A word is missing after \"the\".", Run(fx, "fixgrammar").NothingToApply(true));
        }

        [Fact]
        public void NothingChangedAndNothingSaidIsTheOnlyWayToReadNoErrors()
        {
            using (var fx = ReviewFixture.Scratch("<p>Save the file.</p>", Answers(null, null)))
                Assert.Equal("House Style found no grammar, spelling, or punctuation errors.", Run(fx, "fixgrammar").NothingToApply(true));
        }

        [Theory]
        [InlineData("Do not delete the file.", "Delete the file.", "removes a \"not\"")]
        [InlineData("You can't undo this.", "You can undo this.", "removes a \"not\"")]
        [InlineData("Wait 30 seconds.", "Wait 3 seconds.", "changes a number")]
        [InlineData("The file may be deleted.", "The file is deleted.", "removes \"may\"")]
        public void FixGrammarHoldsBackAChangeOfMeaning(string before, string after, string why)
        {
            using (var fx = ReviewFixture.Scratch("<p>" + before + "</p>", Answers("r1", after)))
            {
                var proposal = Run(fx, "fixgrammar");

                Assert.Empty(proposal.WordPlan);
                Assert.Contains(why, Assert.Single(proposal.Held));
                Assert.Contains(why, proposal.NothingToApply(true));
            }
        }

        [Theory]
        [InlineData("You cant undo this.", "You can't undo this.")]
        [InlineData("It dont open the file.", "It doesn't open the file.")]
        [InlineData("The files is not save.", "The files are not saved.")]
        public void FixGrammarStillCorrectsAroundANegative(string before, string after)
        {
            using (var fx = ReviewFixture.Scratch("<p>" + before + "</p>", Answers("r1", after)))
                Assert.Empty(Run(fx, "fixgrammar").Held);
        }

        [Theory]
        [InlineData("You should've saved.", "You should have saved.")]
        [InlineData("Enter up to 1000 rows.", "Enter up to 1,000 rows.")]
        [InlineData("Wait twentyfive seconds.", "Wait twenty-five seconds.")]
        [InlineData("It'll open, and they've seen it.", "It will open, and they have seen it.")]
        public void WritingTheSameThingOutIsNotAChangeOfMeaning(string before, string after)
        {
            Assert.Null(MeaningGuard.Check(before, after, false, "x", true));
        }

        [Theory]
        [InlineData("You can't undo this.", "You can undo this.")]
        [InlineData("Enter 1000 rows.", "Enter 100 rows.")]
        [InlineData("Wait twenty-five seconds.", "Wait twenty seconds.")]
        public void AndTheseStillAre(string before, string after)
        {
            Assert.NotNull(MeaningGuard.Check(before, after, false, "x", true));
        }

        [Theory, MemberData(nameof(Presets))]
        public void ASecondVersionThatTakesAChangeBack(string preset)
        {
            // The first version fixes one paragraph and adds an issue to the other; the second drops the fix.
            var llm = new ScriptedLlmClient()
                .When(r => r.User.Contains("The files is here.") && !r.User.Contains("first version"), ScriptedReview.RewriteRun("files is", "files are"))
                .When(r => r.User.Contains("Open it.") && !r.User.Contains("first version"), ScriptedReview.RewriteRun("Open it.", "Simply open it."))
                .WhenTask("rewrite", "{\"changes\":[],\"needs_restructure\":false,\"note\":\"\"}");
            using (var fx = ReviewFixture.Scratch("<p>The files is here.</p><p>Open it.</p>", llm))
            {
                var p = Preset(preset);
                var blocks = BlockSelector.FindBody(fx.Doc.Document).ChildNodes.OfType<XmlElement>().Cast<XmlNode>().ToList();
                var proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(p), true, "rewrite", p.CorrectsOnly);

                // Fix Grammar keeps its correction. A rewording preset takes the second version, and says what it left out.
                if (p.CorrectsOnly) Assert.NotEmpty(proposal.WordPlan);
                else
                {
                    Assert.Empty(proposal.WordPlan);
                    Assert.DoesNotContain("already follows", proposal.NothingToApply(false));
                }
            }
        }

        [Fact]
        public void FixGrammarKeepsTheGlossarysTerms()
        {
            using (var fx = ReviewFixture.Scratch("<p>Open Bill Pay to pays a bill.</p>", Answers("r1", "Open bill payment to pay a bill.")))
            {
                fx.Ws.WriteFile("Content/Resources/StyleGuide/glossary.json", "{\"terms\":[{\"term\":\"Bill Pay\"}]}");

                Assert.Contains("changes the glossary term \"Bill Pay\"", Assert.Single(Run(fx, "fixgrammar").Held));
            }
        }

        [Fact]
        public void AnIssueFixedInOnePlaceAndAddedInAnotherStillGetsASecondTry()
        {
            // Both hits belong to one rule, so a count per rule would see nothing new.
            var llm = new ScriptedLlmClient()
                .Then(ScriptedReview.RewriteRun("Open the web site. Send an email.", "Open the website. Send an e-mail."))
                .Then(ScriptedReview.RewriteRun("Open the web site. Send an email.", "Open the web site. Send an email."));
            using (var fx = ReviewFixture.Scratch("<p>Open the web site. Send an email.</p>", llm))
            {
                Run(fx, "fixgrammar");

                Assert.Equal(2, llm.Calls);
                var asked = llm.Requests[1].User;
                Assert.Contains("Your first version added these.", asked);
                Assert.Matches(new Regex("Don't add them:\\s+- "), asked);
            }
        }
    }
}

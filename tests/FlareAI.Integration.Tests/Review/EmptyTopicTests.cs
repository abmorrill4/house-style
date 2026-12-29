using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>A topic with nothing in its body (#600): a check of it finds nothing, and a command that needs text says so. Text typed
    /// straight into the body, outside a paragraph, is still text: it is linted, and nothing calls its topic empty.</summary>
    public class EmptyTopicTests
    {
        [Theory]
        [InlineData("")]
        [InlineData("\n  \n")]
        public void Lint_OfAnEmptyTopic_FindsNothing_AndCallsNoModel(string body)
        {
            var llm = ScriptedLlmClient.NoFindings();
            using (var fx = ReviewFixture.Scratch(body, llm))
            {
                Assert.Empty(fx.Runner.PickAllBlocks(fx.Doc));
                Assert.Empty(fx.Runner.PickCheckBlocks(fx.Doc));
                var cache = new ReviewCache();
                int calls;
                Assert.Empty(fx.PaneCheck(cache, out calls));
                Assert.Empty(fx.Runner.CheckStyle(fx.Doc));
                Assert.Equal(0, calls);
                Assert.Equal(0, llm.Calls);
            }
        }

        private const string Wordy = "company:plain-language/1";

        [Theory]
        [InlineData("Always utilize the console.")]
        [InlineData("Always <span>utilize</span> the console.")]
        [InlineData("<p>Fine.</p>Always utilize the console.<p>Fine.</p>")]
        public void Lint_ReadsTextThatIsNotInAParagraph(string body)
        {
            using (var fx = ReviewFixture.Scratch(body))
            {
                Assert.Contains(fx.Check(), f => f.RuleId == Wordy);
                var cache = new ReviewCache();
                int calls;
                Assert.Contains(fx.PaneCheck(cache, out calls), f => f.RuleId == Wordy);

                var f1 = fx.Find(Wordy);
                Assert.False(f1.IsStale);
                Assert.Equal(1, fx.Runner.ApplyFixes(fx.Doc, new[] { f1 }, "House Style: fix"));
                Assert.Contains("use the console", fx.AcceptedText);
            }
        }

        [Fact]
        public void LintProject_ReadsTextThatIsNotInAParagraph()
        {
            using (var fx = ReviewFixture.Scratch(""))
            {
                fx.Ws.WriteFile("Content/other.htm", string.Format(ReviewFixture.Wrapper, "Always utilize the console."));

                var found = fx.Runner.LintFiles(ActionRunner.ProjectFiles(fx.Doc.SourcePath));

                Assert.Contains(found, f => f.RuleId == Wordy && f.DocumentPath.EndsWith("other.htm"));
            }
        }

        /// <summary>What Rewrite, Simplify, Shorten, Ask AI and Topic Metadata ask before they start.</summary>
        [Theory]
        [InlineData("", ActionRunner.EmptyTopic)]
        [InlineData("Loose text.", ActionRunner.LooseText)]
        [InlineData("<p>Fine.</p>", null)]
        public void ACommandThatNeedsText_SaysWhyItCannotStart(string body, string refusal)
        {
            using (var fx = ReviewFixture.Scratch(body))
                Assert.Equal(refusal, fx.Runner.TextRefusal(fx.Doc));
        }

        [Fact]
        public void ASelectionOutsideTheText_DoesNotMakeTheTopicEmpty()
        {
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the console.</p>"))
            {
                Assert.True(fx.Doc.SelectNode(fx.Doc.Document.SelectSingleNode("//*[local-name()='title']")));

                Assert.Equal(ActionRunner.NoTextHere, fx.Runner.TextRefusal(fx.Doc));
                Assert.Equal(ActionRunner.NoTextHere, Assert.Throws<InvalidOperationException>(() => fx.Runner.PickBlocks(fx.Doc)).Message);
                Assert.Contains(fx.Runner.Lint(fx.Runner.PickCheckBlocks(fx.Doc)), f => f.RuleId == Wordy);
            }
        }

        /// <summary>Text straight in the body reads as the page shows it: the space between two pieces of markup is text.</summary>
        [Theory]
        [InlineData("<span>Click</span> <b>Save</b>", "Click Save")]
        [InlineData("Use <b>Save</b> <i>now</i> please", "Use Save now please")]
        [InlineData("<span>Click</span>\n  <b>Save</b>", "Click Save")]
        [InlineData("<span>Click</span>&#160;<b>Save</b>", "Click\u00a0Save")]
        [InlineData("Salt <b>&amp;</b> <i>pepper</i> &amp; oil", "Salt & pepper & oil")]
        [InlineData("Click<!-- note --> <b>Save</b>", "Click Save")]
        [InlineData("<span>Click</span> <!-- note --> <b>Save</b>", "Click Save")]
        [InlineData("Open <MadCap:xref href=\"a.htm\">the guide</MadCap:xref> <i>now</i>", "Open the guide now")]
        [InlineData("<b>Use <i>it</i></b> <i>now</i>", "Use it now")]
        [InlineData("Before<br/>after", "Before\u2028after")]
        [InlineData("<span>One</span><p>Two</p> <span>Three</span>", "One|Two|Three")]
        [InlineData("<span>One</span> <MadCap:snippetBlock src=\"a.flsnp\" /> <span>Two</span>", "One|Two")]
        [InlineData("<figure>One</figure>\n<figure>Two</figure>", "One|Two")]
        public void BodyLevelText_KeepsItsSpaces(string body, string lines)
        {
            using (var fx = ReviewFixture.Scratch(body))
                Assert.Equal(lines, string.Join("|", TextLines.Of(fx.Runner.PickAllBlocks(fx.Doc), null).Select(l => l.Text).ToArray()));
        }

        [Theory]
        [InlineData("<b>Always</b> <span>utilize</span>&#160;<i>it</i>")]
        [InlineData("Fish &amp; chips <!-- note -->\n<span>always</span> <MadCap:xref href=\"a.htm\">here</MadCap:xref>, utilize it.")]
        public void Change_LandsOnTheWord_InBodyLevelText(string body)
        {
            using (var fx = ReviewFixture.Scratch(body))
            {
                var before = fx.AcceptedText;
                fx.Check();

                Assert.Equal(1, fx.Runner.ApplyFixes(fx.Doc, new[] { fx.Find(Wordy) }, "House Style: fix"));
                Assert.Equal(before.Replace("utilize", "use"), fx.AcceptedText);
            }
        }

        /// <summary>Topic Metadata reads the whole topic, so where the cursor is doesn't matter to it.</summary>
        [Theory]
        [InlineData("<p>Fine.</p>Loose line.", null)]
        [InlineData("Loose line.", null)]
        [InlineData("", ActionRunner.EmptyTopic)]
        [InlineData("<![CDATA[Words.]]>", ActionRunner.LooseText)]
        public void ACommandThatReadsTheTopic_DoesNotDependOnTheCursor(string body, string refusal)
        {
            using (var fx = ReviewFixture.Scratch(body))
            {
                Assert.Equal(refusal, fx.Runner.TopicRefusal(fx.Doc));
                fx.Doc.SelectNode(fx.Doc.Document.SelectSingleNode("//*[local-name()='title']"));
                Assert.Equal(refusal, fx.Runner.TopicRefusal(fx.Doc));
                var loose = fx.Doc.Document.SelectSingleNode("//*[local-name()='body']/text()");
                if (loose == null) return;
                fx.Doc.SelectNode(loose);
                Assert.Equal(refusal, fx.Runner.TopicRefusal(fx.Doc));
            }
        }

        [Fact]
        public void AQuestion_CanBeAskedAboutTextThatIsNotInAParagraph()
        {
            using (var fx = ReviewFixture.Scratch("<p>Fine.</p>Loose line."))
            {
                Assert.True(fx.Doc.SelectNode(fx.Doc.Document.SelectSingleNode("//*[local-name()='body']/text()")));

                Assert.Null(fx.Runner.QuestionRefusal(fx.Doc));
                Assert.Equal("Loose line.", Assert.Single(fx.Runner.PickQuestionBlocks(fx.Doc)).Value);
                Assert.Equal(ActionRunner.LooseText, fx.Runner.TextRefusal(fx.Doc));   // Rewrite needs a paragraph
            }
        }

        [Fact]
        public void ACdataOnlyTopic_IsNotCalledEmpty()
        {
            using (var fx = ReviewFixture.Scratch("<![CDATA[Words.]]>"))
                Assert.Equal(ActionRunner.LooseText, fx.Runner.TextRefusal(fx.Doc));
        }

        [Fact]
        public void Rewrite_OfAWholeTopic_SaysWhatItLeftAlone()
        {
            var llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("utilize", "use"));
            using (var fx = ReviewFixture.Scratch("<p>Always utilize it.</p>Loose line.", llm))
                Assert.Contains(ActionRunner.LeftAsItIs, fx.Runner.Rewrite(fx.Doc, "").Notes);
            llm = new ScriptedLlmClient().When(r => r.Task == "rewrite", ScriptedReview.RewriteRun("utilize", "use"));
            using (var fx = ReviewFixture.Scratch("<p>Always utilize it.</p>", llm))
                Assert.DoesNotContain(ActionRunner.LeftAsItIs, fx.Runner.Rewrite(fx.Doc, "").Notes);
        }

        [Fact]
        public void AConversation_SaysWhatItsChangeLeavesAlone()
        {
            var reply = "{\"kind\":\"change\",\"answer\":\"Plainer.\",\"rule_ids\":[],\"changes\":[{\"run_id\":\"r1\",\"text\":\"Always use it.\"}],\"needs_restructure\":false,\"note\":\"\"}";
            using (var fx = ReviewFixture.Scratch("<p>Always utilize it.</p>Loose line.", new ScriptedLlmClient().Always(reply)))
            {
                var turn = fx.Runner.Converse(fx.Doc, new Conversation(fx.Runner.PickBlocks(fx.Doc)), "Plainer, please.");

                Assert.True(turn.IsChange);
                Assert.Equal(ActionRunner.LeftAsItIs, turn.Note);
            }
        }

        [Fact]
        public void RewriteParagraph_IsRefused_ForTextThatIsNotInAParagraph()
        {
            using (var fx = ReviewFixture.Scratch("Always utilize the console."))
            {
                fx.Check();
                List<StyleFinding> related;

                Assert.Null(fx.Session.RewriteTarget(fx.Find(Wordy), out related));
                Assert.Equal(ActionRunner.LooseText, fx.Session.Status);
            }
        }
    }
}

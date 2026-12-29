using System;
using System.Collections.Generic;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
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

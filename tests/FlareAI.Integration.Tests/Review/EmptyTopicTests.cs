using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>A topic with nothing in its body (#600): a check of it finds nothing, and a command that needs text says so.</summary>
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

        [Fact]
        public void LintProject_WithAnEmptyTopic_LintsTheOtherTopics()
        {
            using (var fx = ReviewFixture.Scratch(""))
            {
                fx.Ws.WriteFile("Content/other.htm", string.Format(ReviewFixture.Wrapper, "<p>Always utilize the console.</p>"));

                var found = fx.Runner.LintFiles(ActionRunner.ProjectFiles(fx.Doc.SourcePath));

                Assert.NotEmpty(found);
                Assert.All(found, f => Assert.EndsWith("other.htm", f.DocumentPath));
            }
        }

        /// <summary>What Rewrite, Simplify, Shorten, Ask AI and Topic Metadata ask before they start.</summary>
        [Fact]
        public void ACommandThatNeedsText_IsToldTheTopicIsEmpty()
        {
            using (var fx = ReviewFixture.Scratch(""))
                Assert.Equal("This topic is empty. Add some text, then try again.", fx.Runner.EmptyRefusal(fx.Doc));
            using (var fx = ReviewFixture.Scratch("<p>Fine.</p>"))
                Assert.Null(fx.Runner.EmptyRefusal(fx.Doc));
        }
    }
}

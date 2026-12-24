using FlareAI.Core.Actions;
using FlareAI.Integration.Tests.Support;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>Lint Project loads each topic from disk, where a space between two inline elements is its own kind of node.</summary>
    public class SpaceBetweenInlinesTests
    {
        [Fact]
        public void LintProject_ReadsTheSpaceBetweenInlineElements()
        {
            using (var fx = ReviewFixture.Scratch("\n  <p>You can <i>log</i> <i>in</i> to utilize the form.</p>\n  <p>Click Save <span>in order</span> <span>to</span> keep it.</p>\n"))
            {
                var found = fx.Runner.LintFiles(ActionRunner.ProjectFiles(fx.Doc.SourcePath));

                Assert.Single(found, f => f.Excerpt == "log");
                Assert.Single(found, f => f.Excerpt == "in order");
                Assert.True(Assert.Single(found, f => f.Excerpt == "utilize").CanFix);
                Assert.DoesNotContain(found, f => f.Excerpt == "login");
            }
        }
    }
}

using System.Diagnostics;
using System.Linq;
using FlareAI.Core.Actions;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class SentenceStartTests
    {
        [Theory]
        [InlineData("Use a tool, e.g. restic.")]
        [InlineData("Use a tool, i.e. restic.")]
        [InlineData("Logs, caches, etc. restic keeps them.")]
        [InlineData("Borg vs. restic.")]
        public void TheWordAfterAnAbbreviationStartsNoSentence(string text)
        {
            Assert.False(Corrections.Tokens(text).Single(t => t.Raw == "restic").Start);
        }

        [Fact]
        public void ALongTopicIsReadInAMoment()
        {
            var topic = string.Concat(Enumerable.Repeat("Select Save. The page reloads, e.g. after a change. ", 3000));
            var watch = Stopwatch.StartNew();
            var tokens = Corrections.Tokens(topic);
            Assert.True(watch.ElapsedMilliseconds < 5000, watch.ElapsedMilliseconds + " ms");
            Assert.True(tokens.Count > 20000);
        }
    }
}

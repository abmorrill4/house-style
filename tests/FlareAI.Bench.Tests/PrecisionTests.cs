using FlareAI.Bench.Grammar;
using Xunit;

namespace FlareAI.Bench.Tests
{
    /// <summary>Which changes join or split sentences, and so are made without a ruling.</summary>
    public class PrecisionTests
    {
        [Theory]
        [InlineData("Added new option to the list.", "li", true)]
        [InlineData("Present if stream is present", "p", true)]
        [InlineData("The number of records to return.", "td", true)]
        [InlineData("The server restarts when you save the file.", "p", false)]
        [InlineData("To restart the server, do the following:", "p", false)]
        public void ClippedBlocksAreRecognized(string text, string element, bool expected)
        {
            Assert.Equal(expected, Precise.Between.Clipped(text, element));
        }

        [Theory]
        [InlineData("Open the file, then save it.", "Open the file. Then save it.", true)]
        [InlineData("Open the file then save it.", "Open the file; then save it.", true)]
        [InlineData("Restart the server. Which clears the cache.", "Restart the server, which clears the cache.", true)]
        [InlineData("Restart the server", "Restart the server.", false)]
        [InlineData("Select the file and save it.", "Select a file and save it.", false)]
        [InlineData("Open the file and save it.", "Open the file, and save it.", false)]
        public void SentenceBreaksAreRecognized(string was, string now, bool expected)
        {
            var changes = ChangeScore.Diff(was, now);
            Assert.NotEmpty(changes);
            for (var i = 0; i < changes.Count; i++)
                Assert.Equal(expected, Precise.Between.Break(was, changes, i));
        }
    }
}

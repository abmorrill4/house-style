using System.Windows.Forms;
using Xunit;

namespace FlareAI.Flare.Tests
{
    public class OpenTopicsTests
    {
        [Fact]
        public void TheMainWindow_IsAskedForWhereTheReaderIsMade_NotByTheThreadThatLints()
        {
            var asked = 0;

            new FlareOpenTopics(() => { asked++; return (Control)null; });

            Assert.Equal(1, asked);   // on the UI thread; Read runs on a worker thread and has no way to ask again
        }
    }
}

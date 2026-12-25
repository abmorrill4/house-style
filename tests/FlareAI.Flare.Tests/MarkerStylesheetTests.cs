using System;
using System.IO;
using Xunit;

namespace FlareAI.Flare.Tests
{
    public class MarkerStylesheetTests
    {
        [Fact]
        public void WriteStylesheet_MakesTheFolderAgain_WhenItWasCleared()
        {
            var dir = Path.Combine(Path.GetTempPath(), "hs-markers-" + Guid.NewGuid().ToString("N"));
            var file = Path.Combine(dir, "m1.css");
            try
            {
                EditorIntegration.WriteStylesheet(file, "a");
                Directory.Delete(dir, true);
                EditorIntegration.WriteStylesheet(file, "b");
                Assert.Equal("b", File.ReadAllText(file));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}

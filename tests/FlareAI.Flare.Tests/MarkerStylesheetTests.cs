using System;
using System.IO;
using Xunit;

namespace FlareAI.Flare.Tests
{
    public class MarkerStylesheetTests
    {
        [Fact]
        public void Startup_KeepsTheStylesheetsOfAnotherRunningFlare()
        {
            var dir = Path.Combine(Path.GetTempPath(), "hs-markers-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Func<string, string> write = name => { var f = Path.Combine(dir, name); File.WriteAllText(f, "x"); return f; };
                var other = write(EditorIntegration.StylesheetName(200, "ab", 1));
                var gone = write(EditorIntegration.StylesheetName(300, "ab", 1));
                var reused = write(EditorIntegration.StylesheetName(100, "ab", 1));
                var unnamed = write("mab-1.css");
                var oldUnnamed = write("mcd-1.css");
                File.SetLastWriteTimeUtc(oldUnnamed, DateTime.UtcNow.AddDays(-2));

                EditorIntegration.RemoveLeftoverStylesheets(dir, 100, p => p == 200);

                Assert.True(File.Exists(other), "another running Flare's markers");
                Assert.True(File.Exists(unnamed), "an earlier version may still be using it");
                Assert.False(File.Exists(gone));
                Assert.False(File.Exists(reused));   // this process hasn't written any yet
                Assert.False(File.Exists(oldUnnamed));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void IsRunning_KnowsThisProcess_AndNotOneThatCannotExist()
        {
            Assert.True(EditorIntegration.IsRunning(System.Diagnostics.Process.GetCurrentProcess().Id));
            Assert.False(EditorIntegration.IsRunning(int.MaxValue));
        }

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

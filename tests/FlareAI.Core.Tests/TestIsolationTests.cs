using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class TestIsolationTests
    {
        // The test run moves what Paths.Folder returns under a temp folder. Code that asks Windows itself escapes that.
        [Fact]
        public void OnlyPathsAsksWindowsForAFolderThatIsWrittenTo()
        {
            var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "FlareAI.sln"))) d = d.Parent;
            var reads = new[] { "ReportBuilder.cs", "FindingsPanel.cs" };   // to take paths out of a report, and where a file dialog opens
            var asks = new Regex(@"Environment\.GetFolderPath\(Environment\.SpecialFolder\.(ApplicationData|LocalApplicationData|MyDocuments)\b");
            var offenders = Directory.GetFiles(Path.Combine(d.FullName, "src"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(@"\obj\") && !reads.Contains(Path.GetFileName(f)) && asks.IsMatch(File.ReadAllText(f)))
                .Select(Path.GetFileName).ToArray();
            Assert.Empty(offenders);
        }
    }
}

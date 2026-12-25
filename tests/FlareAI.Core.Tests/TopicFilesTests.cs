using System;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>A .html topic is returned once by everything that walks a project: *.htm also matches .html on Windows.</summary>
    public class TopicFilesTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "flareai-topics-" + Guid.NewGuid().ToString("N"));

        public TopicFilesTests()
        {
            Directory.CreateDirectory(Path.Combine(_root, @"Content\Resources\StyleGuide"));
            File.WriteAllText(Path.Combine(_root, "Demo.flprj"), "<CatapultProject />");
            Write(@"Content\one.html");
            Write(@"Content\two.htm");
            Write(@"Content\three.flsnp");
            Write(@"Content\notes.htmx");
        }

        public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

        private void Write(string relative)
        {
            File.WriteAllText(Path.Combine(_root, relative), "<html><body><p>We utilize it.</p></body></html>");
        }

        [Fact]
        public void ProjectFiles_ReturnsEachTopicAndSnippetOnce()
        {
            var files = ActionRunner.ProjectFiles(Path.Combine(_root, @"Content\two.htm"));
            Assert.Equal(new[] { "one.html", "three.flsnp", "two.htm" }, files.Select(Path.GetFileName).ToArray());
        }

        [Fact]
        public void TheStyleMiner_ReadsEachFileOnce()
        {
            var mined = StyleMiner.Mine(_root);
            Assert.Equal(3, mined.Files);
            Assert.Equal(3, mined.Blocks);
        }

        [Fact]
        public void AGuideTopicSavedAsHtml_IsLoadedOnce()
        {
            File.WriteAllText(Path.Combine(_root, @"Content\Resources\StyleGuide\Settings.html"),
                "<html><body><table><tr><th>Rule</th><th>Setting</th></tr><tr><td>company:plain-language/1</td><td>Off</td></tr></table></body></html>");
            var layer = GuideLayer.Load(Path.Combine(_root, @"Content\Resources\StyleGuide"), "Team");
            Assert.Single(layer.Overrides);
        }

        [Fact]
        public void BackupAndLookalikeFiles_AreNotReadAsGuideTopics()
        {
            var folder = Path.Combine(_root, @"Content\Resources\StyleGuide");
            const string table = "<html><body><table><tr><th>Rule</th><th>Setting</th></tr><tr><td>company:plain-language/1</td><td>Off</td></tr></table></body></html>";
            File.WriteAllText(Path.Combine(folder, "Settings.htm"), table);
            File.WriteAllText(Path.Combine(folder, "Settings.htm~"), table);
            File.WriteAllText(Path.Combine(folder, "Settings.htmx"), table);

            Assert.Single(GuideLayer.LoadOverrides(_root, "Bundled").Overrides);
            Assert.Single(GuideOverrides.Read(_root));
        }
    }
}

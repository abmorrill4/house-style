using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Update;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>Snippets and images are read only from inside the project.</summary>
    public sealed class SnippetPathTests : IDisposable
    {
        private const string Ns = "xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"";
        private readonly string _temp = Path.Combine(Path.GetTempPath(), "flareai-inside-" + Guid.NewGuid().ToString("N"));
        private readonly string _project, _other, _topic;
        private readonly List<string> _junctions = new List<string>();

        public SnippetPathTests()
        {
            _project = Path.Combine(_temp, "Project");
            _other = Path.Combine(_temp, "ProjectOther");   // shares the project folder's name as a prefix
            _topic = Path.Combine(_project, @"Content\Guide\Topic.htm");
            Write(Path.Combine(_project, "Test.flprj"), "<CatapultProject />");
            Snippet(Path.Combine(_project, @"Content\Shared\Parent.flsnp"), "<p>Parent snippets utilize it.</p><MadCap:snippetBlock src=\"Deeper/Nested.flsnp\" />");
            Snippet(Path.Combine(_project, @"Content\Shared\Deeper\Nested.flsnp"), "<p>Nested snippets utilize it.</p>");
            Snippet(Path.Combine(_temp, "Outside.flsnp"), "<p>Outside snippets utilize it.</p>");
            Snippet(Path.Combine(_other, "Sibling.flsnp"), "<p>Sibling snippets utilize it.</p>");
        }

        public void Dispose()
        {
            foreach (var j in _junctions) Junction.Remove(j);
            try { Directory.Delete(_temp, true); } catch (IOException) { }
        }

        private static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        private static void Snippet(string path, string body) { Write(path, "<html " + Ns + "><body>" + body + "</body></html>"); }

        private List<string> LintedSnippets(string src, string topicPath = null)
        {
            Write(_topic, "<html " + Ns + "><head /><body><p>Clean text.</p><MadCap:snippetBlock src=\"" + src + "\" /></body></html>");
            var runner = new ActionRunner(new FakeLlmClient(r => "[]"), new PromptBuilder(null), 1024, new FakeStyleService());
            return runner.CheckStyle(new FakeDocumentAdapter(topicPath ?? _topic, true))
                .Where(f => f.DocumentPath != null).Select(f => Path.GetFileName(f.DocumentPath)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        }

        [Fact]
        public void SnippetsInAParentFolderAndNestedSnippets_AreLinted()
        {
            Assert.Equal(new[] { "Nested.flsnp", "Parent.flsnp" }, LintedSnippets("../Shared/Parent.flsnp"));
        }

        [Fact]
        public void TheProjectPathMayDifferInCase()
        {
            Write(_topic, "");
            Assert.Equal(new[] { "Nested.flsnp", "Parent.flsnp" }, LintedSnippets("../Shared/Parent.flsnp", _topic.ToUpperInvariant()));
            Assert.NotNull(SafePath.Resolve(_project.ToUpperInvariant(), Path.GetDirectoryName(_topic), "../Shared/Parent.flsnp"));
        }

        [Theory]
        [InlineData("{temp}/Outside.flsnp")]
        [InlineData("../../../Outside.flsnp")]
        [InlineData("../../../ProjectOther/Sibling.flsnp")]
        [InlineData(@"\\?\{temp}\Outside.flsnp")]
        [InlineData("{rooted}/Outside.flsnp")]
        public void ASnippetOutsideTheProject_IsSkippedLikeAMissingOne(string src)
        {
            src = src.Replace("{temp}", _temp).Replace("{rooted}", _temp.Substring(2));
            Assert.Empty(LintedSnippets(src));
            Assert.Empty(LintedSnippets("Missing.flsnp"));
        }

        [Theory]
        [InlineData(@"\\server\share\a.flsnp")]
        [InlineData("//server/share/a.flsnp")]
        [InlineData(@"\/server\share\a.flsnp")]
        [InlineData(@"\\?\C:\a.flsnp")]
        [InlineData(@"\\?\UNC\server\share\a.flsnp")]
        [InlineData(@"\\.\pipe\a")]
        [InlineData(@"\??\C:\a.flsnp")]
        [InlineData(@"C:\a.flsnp")]
        [InlineData("C:a.flsnp")]
        [InlineData(@"\a.flsnp")]
        [InlineData("/a.flsnp")]
        [InlineData("file://server/share/a.flsnp")]
        [InlineData("http://example.com/a.flsnp")]
        [InlineData("a.flsnp:stream")]
        [InlineData("../../../Outside.flsnp")]
        [InlineData("../../../ProjectOther/Sibling.flsnp")]
        [InlineData("NUL")]
        [InlineData("a|b.flsnp")]
        [InlineData("")]
        public void ARefusedReference_NeverReachesTheDisk(string reference)
        {
            var looked = new List<string>();
            var full = SafePath.Resolve(_project, Path.GetDirectoryName(_topic), reference, (p, root) => { looked.Add(p); return true; });
            Assert.Null(full);
            Assert.Empty(looked);
        }

        [Fact]
        public void AnAllowedReference_IsResolved()
        {
            Assert.Equal(Path.Combine(_project, @"Content\Shared\Parent.flsnp"),
                SafePath.Resolve(_project + @"\", Path.GetDirectoryName(_topic), "../Shared/./Parent.flsnp"));
            Assert.True(SafePath.IsInside(_project, _project));
            Assert.False(SafePath.IsInside(_other, _project));
        }

        [Fact]
        public void AJunctionIsFollowedOnlyWhenItLeadsBackIntoTheProject()
        {
            Junctioned(Path.Combine(_project, @"Content\Out"), _other);
            Junctioned(Path.Combine(_project, @"Content\In"), Path.Combine(_project, @"Content\Shared"));
            Assert.Empty(LintedSnippets("../Out/Sibling.flsnp"));
            Assert.Equal(new[] { "Nested.flsnp", "Parent.flsnp" }, LintedSnippets("../In/Parent.flsnp"));
        }

        [Fact]
        public void AJunctionWhoseTargetCannotBeOpened_IsRefused()
        {
            var target = Path.Combine(_project, @"Content\Gone");
            Directory.CreateDirectory(target);
            var link = Path.Combine(_project, @"Content\Link");
            Junctioned(link, target);
            Assert.True(SafePath.IsInside(Path.Combine(link, "a.flsnp"), _project));
            Directory.Delete(target);
            Assert.False(SafePath.IsInside(Path.Combine(link, "a.flsnp"), _project));
            Assert.False(SafePath.IsInside(link, _project));
        }

        private void Junctioned(string link, string target)
        {
            Junction.Create(link, target);
            _junctions.Add(link);
        }

        [Fact]
        public void AnImageOutsideTheProject_IsNotRead()
        {
            var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
            Write(Path.Combine(_project, @"Content\Images\in.png"), "");
            File.WriteAllBytes(Path.Combine(_project, @"Content\Images\in.png"), png);
            File.WriteAllBytes(Path.Combine(_temp, "out.png"), png);
            Assert.Equal("image/png", AltText.Load(_topic, "../Images/in.png").MediaType);
            foreach (var src in new[] { "../../../out.png", "%2E%2E/%2E%2E/%2E%2E/out.png" })
                Assert.Contains("only reads images in the project", Assert.Throws<InvalidOperationException>(() => AltText.Load(_topic, src)).Message);
        }
    }
}

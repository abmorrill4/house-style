using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Editor;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>Lint Project and Lint Folders check an open topic as the writer sees it, saved or not.</summary>
    public class ProjectCheckOpenTopicsTests
    {
        private const string Rule = "company:plain-language/1";

        private static void Type(FlareSimDocument doc, string from, string to)
        {
            doc.AuthorEdits(() =>
            {
                var run = (XmlText)doc.Document.SelectSingleNode("//*[local-name()='p']/text()[contains(., '" + from + "')]");
                run.Value = run.Value.Replace(from, to);
            });
        }

        private static int Listed(ReviewFixture fx, string path)
        {
            fx.Runner.OpenTopics = fx.Ws.OpenTopics;
            return fx.Runner.LintFiles(ActionRunner.ProjectFiles(fx.Doc.SourcePath)).Count(f => f.RuleId == Rule && f.DocumentPath == path);
        }

        [Fact]
        public void AnUnsavedChange_IsWhatTheProjectCheckReads_FixedAndAddedAlike()
        {
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the console.</p>"))
            {
                var saved = File.ReadAllText(fx.Doc.SourcePath);

                Type(fx.Doc, "utilize", "use");
                Assert.Equal(0, Listed(fx, fx.Doc.SourcePath));

                Type(fx.Doc, "use", "utilize");
                Type(fx.Doc, "console.", "console and utilize it.");
                Assert.Equal(2, Listed(fx, fx.Doc.SourcePath));

                Assert.Equal(saved, File.ReadAllText(fx.Doc.SourcePath));   // nothing was saved for the writer
                Assert.Equal(0, fx.Doc.SaveCount);
            }
        }

        [Fact]
        public void AnOpenTopicThatIsNotActive_IsReadFromTheEditor_AndAClosedOneFromDisk()
        {
            using (var fx = ReviewFixture.Scratch("<p>Fine.</p>"))
            {
                fx.Ws.WriteFile("Content/other.htm", string.Format(ReviewFixture.Wrapper, "<p>Fine.</p>"));
                fx.Ws.WriteFile("Content/closed.htm", string.Format(ReviewFixture.Wrapper, "<p>Always utilize it.</p>"));
                var other = fx.Ws.PathOf("Content/other.htm");
                Type(fx.Ws.Open(other), "Fine.", "Always utilize it.");

                Assert.Equal(1, Listed(fx, other));
                Assert.Equal(1, Listed(fx, fx.Ws.PathOf("Content/closed.htm")));
                Assert.Equal(2, fx.Ws.OpenDocuments.Count);   // the check opened nothing
            }
        }

        [Fact]
        public void LintFolders_ReadsTheOpenTopicToo()
        {
            using (var fx = ReviewFixture.Scratch("<p>Fine.</p>", topic: "Content/Sub/topic.htm"))
            {
                Type(fx.Doc, "Fine.", "Always utilize it.");
                fx.Runner.OpenTopics = fx.Ws.OpenTopics;
                var content = Path.Combine(fx.Ws.ProjectDir, "Content");
                var files = FolderScope.Filter(ActionRunner.ProjectFiles(fx.Doc.SourcePath), content, new[] { @"Sub\" });

                fx.Session.Add(fx.Runner.LintFiles(files));

                var found = Assert.Single(fx.Session.Findings, f => f.RuleId == Rule);
                Assert.Equal(fx.Doc.SourcePath, found.DocumentPath);
                Assert.False(found.IsFixed);
            }
        }
    }
}

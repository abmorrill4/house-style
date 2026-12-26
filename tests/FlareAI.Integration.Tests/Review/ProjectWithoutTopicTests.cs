using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Llm;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>Lint Project with a project open and no topic (#526): the report works from <see cref="ProjectAdapter"/>.</summary>
    public class ProjectWithoutTopicTests
    {
        private const string Topic = "Content/start.htm", Other = "Content/other.htm";

        private static string Xml(string p)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head><title>T</title></head><body><h1>Title</h1><p>" +
                   p + "</p></body></html>";
        }

        private static FakeWorkspace Scratch()
        {
            var ws = FakeWorkspace.Empty();
            ws.WriteFile(Topic, Xml("Read the start page."));
            ws.WriteFile(Other, Xml("Please utilize the menu to continue."));
            return ws;
        }

        [Fact]
        public void For_TakesTheProjectFile_TheFolder_OrAPathInside_AndSkipsWhatIsNoProject()
        {
            using (var ws = Scratch())
            {
                var file = Directory.GetFiles(ws.ProjectDir, "*.flprj").Single();
                foreach (var candidate in new[] { file, ws.ProjectDir, ws.ProjectDir + "\\", ws.PathOf(Topic) })
                    Assert.Equal(Path.GetFullPath(file), ProjectAdapter.For(candidate).SourcePath);
                Assert.Equal(Path.GetFullPath(file), ProjectAdapter.For(null, "", ws.ProjectDir).SourcePath);
                Assert.Null(ProjectAdapter.For(null, ""));
                Assert.Null(ProjectAdapter.For(Path.Combine(Path.GetPathRoot(ws.ProjectDir), "no-such-folder-526")));
                Assert.Equal(2, ActionRunner.ProjectFiles(ProjectAdapter.For(file).SourcePath).Count);
            }
        }

        [Fact]
        public void FromFlare_UsesTheFolderWhenTheProjectFileFails_AndIsNullWithNoProject()
        {
            using (var ws = Scratch())
            {
                var file = Path.GetFullPath(Directory.GetFiles(ws.ProjectDir, "*.flprj").Single());
                Assert.Equal(file, ProjectAdapter.FromFlare(() => file, () => null).SourcePath);
                Assert.Equal(file, ProjectAdapter.FromFlare(() => { throw new NullReferenceException(); }, () => ws.ProjectDir).SourcePath);
                Assert.Null(ProjectAdapter.FromFlare(() => null, () => { throw new NullReferenceException(); }));
            }
        }

        [Fact]
        public void Current_KeepsATopicThatIsInAProject_ElseTakesTheOpenProject()
        {
            using (var ws = Scratch())
            {
                var open = ProjectAdapter.For(ws.ProjectDir);
                var topic = ws.Open(Topic);
                Assert.Same(topic, ProjectAdapter.Current(topic, () => { throw new InvalidOperationException(); }));
                Assert.Same(open, ProjectAdapter.Current(null, () => open));
                Assert.Same(open, ProjectAdapter.Current(FlareSimDocument.FromXml(Xml("Loose file."), @"C:\no-project-526\loose.htm"), () => open));
            }
        }

        [Fact]
        public void VariableValue_ReadsTheProjectsVariableSet()
        {
            using (var ws = Scratch())
            {
                ws.WriteFile("Project/VariableSets/General.flvar",
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<CatapultVariableSet><Variable Name=\"Product\">House Style</Variable></CatapultVariableSet>");
                var project = ProjectAdapter.For(ws.ProjectDir);
                Assert.Equal("House Style", project.VariableValue("General.Product"));
                Assert.Null(project.VariableValue("General.Missing"));
                Assert.Null(project.VariableValue("NoSet.Product"));
                Assert.Null(project.VariableValue(@"..\..\x.Product"));
                Assert.Null(project.VariableValue("noDot"));
            }
        }

        [Fact]
        public void TheReport_LintsTheProject_GoToOpensTheTopic_AndChangeWritesAndCloses()
        {
            using (var ws = Scratch())
            {
                var project = ProjectAdapter.For(ws.ProjectDir);
                var style = new StyleEngine(new[] { Repo.StyleGuide }, Repo.StyleGuide);
                var runner = new ActionRunner(ScriptedLlmClient.NoFindings(), PromptBuilder.For(style, project.SourcePath), 16000, style, project.SourcePath) { VariableValue = project.VariableValue };
                var host = new TestHost(ws);
                var session = new ReviewSession(runner, project, host, null, true)
                {
                    CurrentTeam = () => null,
                    RecordFeedback = (f, topic, decision, reason) => null,
                    IgnoredAiRules = p => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    SnippetUsage = p => 1,
                    WhyNotWritable = p => null
                };
                session.Add(runner.LintFiles(ActionRunner.ProjectFiles(project.SourcePath)));
                var issue = session.Findings.First(f => f.Excerpt == "utilize" && f.Replacement != null);
                Assert.Empty(ws.OpenDocuments);

                session.Select(issue);
                session.GoToCurrent();
                var opened = Assert.Single(ws.OpenDocuments);
                Assert.Equal(ws.PathOf(Other), opened.SourcePath);
                Assert.Equal("utilize", opened.SelectionText);

                Assert.Equal(AcceptOutcome.Applied, session.Accept());
                Assert.True(issue.IsFixed);
                Assert.Empty(ws.OpenDocuments);   // opened for the writer, so saved and closed after the write
                var after = ws.Open(Other);
                after.AcceptAll();
                Assert.Contains("Please use the menu", after.BodyText);
                Assert.Empty(host.Errors);
            }
        }
    }
}

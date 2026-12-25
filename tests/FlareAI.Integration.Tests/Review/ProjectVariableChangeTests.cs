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
    /// <summary>Change on a "use the variable" issue: the snippet question, the right document, and stale text (#526).</summary>
    public class ProjectVariableChangeTests : IDisposable
    {
        private const string Topic = "Content/start.htm", Snippet = "Content/Resources/Snippets/note.flsnp";
        private readonly FakeWorkspace _ws = FakeWorkspace.Empty();
        private readonly TestHost _host;
        private readonly ProjectAdapter _project;

        public ProjectVariableChangeTests()
        {
            _ws.WriteFile("Project/VariableSets/General.flvar",
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<CatapultVariableSet><Variable Name=\"ProductName\">Acme Hub</Variable></CatapultVariableSet>");
            _ws.WriteFile(Topic, Xml("Open Acme Hub to start."));
            _ws.WriteFile(Snippet, Xml("Restart Acme Hub after the update."));
            _host = new TestHost(_ws);
            _project = ProjectAdapter.For(_ws.ProjectDir);
        }

        public void Dispose() { _ws.Dispose(); }

        private static string Xml(string p)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head><title>T</title></head><body><p>" +
                   p + "</p></body></html>";
        }

        private ReviewSession Session(IDocumentAdapter active, bool projectTab, out StyleFinding topic, out StyleFinding snippet)
        {
            var style = new StyleEngine(new[] { Repo.StyleGuide }, Repo.StyleGuide);
            var runner = new ActionRunner(ScriptedLlmClient.NoFindings(), PromptBuilder.For(style, _project.SourcePath), 16000, style, _project.SourcePath) { VariableValue = _project.VariableValue };
            var session = new ReviewSession(runner, active, _host, null, projectTab)
            {
                CurrentTeam = () => null,
                RecordFeedback = (f, t, d, r) => null,
                IgnoredAiRules = p => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                SnippetUsage = p => 3,
                WhyNotWritable = p => null
            };
            var found = runner.LintFiles(ActionRunner.ProjectFiles(_project.SourcePath)).Where(f => f.Kind == "variable").ToList();
            session.Add(found);
            topic = session.Findings.Single(f => f.Kind == "variable" && f.DocumentPath.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));
            snippet = session.Findings.Single(f => f.Kind == "variable" && f.DocumentPath.EndsWith(".flsnp", StringComparison.OrdinalIgnoreCase));
            return session;
        }

        private FlareSimDocument Doc(string path) { return _ws.OpenDocuments.Single(d => d.SourcePath == _ws.PathOf(path)); }

        [Fact]
        public void ATopicIssue_InsertsIntoItsTopic_WithoutASnippetQuestion()
        {
            StyleFinding topic, snippet;
            var session = Session(_project, true, out topic, out snippet);
            session.Select(topic);
            Assert.Equal(AcceptOutcome.Applied, session.Accept());
            Assert.Equal("General.ProductName", Assert.Single(Doc(Topic).InsertedVariables));
            Assert.Empty(_host.Confirms);
        }

        [Fact]
        public void AChange_RedrawsTheList_AndTheCount()
        {
            StyleFinding topic, snippet;
            var session = Session(_project, true, out topic, out snippet);
            var redrawn = 0;
            var happened = new List<ReviewEvent>();
            session.ListChanged += () => redrawn++;
            session.Happened += happened.Add;
            session.Select(topic);
            var before = session.Summary();
            Assert.Equal(AcceptOutcome.Applied, session.Accept());
            Assert.True(redrawn > 0);
            Assert.NotEqual(before, session.Status);
            Assert.Equal(session.Summary(), session.Status);
            Assert.Contains(ReviewEvent.Changed, happened);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASnippetIssue_AsksBeforeTheSharedSnippetChanges(bool answer)
        {
            StyleFinding topic, snippet;
            var session = Session(_project, true, out topic, out snippet);
            _host.ConfirmAnswer = answer;
            session.Select(snippet);
            Assert.Equal(answer ? AcceptOutcome.Applied : AcceptOutcome.Declined, session.Accept());
            Assert.Single(_host.Confirms);
            Assert.Equal(answer, snippet.IsFixed);
            Assert.Equal(answer ? 1 : 0, _ws.OpenDocuments.Sum(d => d.InsertedVariables.Count));
        }

        [Fact]
        public void TextThatChangedSinceTheCheck_IsStale_AndNothingIsInserted()
        {
            StyleFinding topic, snippet;
            var session = Session(_project, true, out topic, out snippet);
            var doc = _ws.Open(Topic);
            var run = (System.Xml.XmlText)doc.Document.GetElementsByTagName("p")[0].FirstChild;
            run.Value = "Open the program to start.";
            Assert.True(doc.SelectText(run, 0, 4));   // the writer's caret is somewhere else
            session.Select(topic);
            Assert.Equal(AcceptOutcome.Stale, session.Accept());
            Assert.Empty(doc.InsertedVariables);
            Assert.False(topic.IsFixed);
            Assert.True(topic.IsStale);
        }

        [Fact]
        public void ASnippetIssueOnThisTopic_InsertsIntoTheSnippet_NotAtTheTopicsCaret()
        {
            var active = _ws.Open(Topic);
            var run = (System.Xml.XmlText)active.Document.GetElementsByTagName("p")[0].FirstChild;
            Assert.True(active.SelectText(run, 0, 4));
            StyleFinding topic, snippet;
            var session = Session(active, false, out topic, out snippet);
            session.Select(snippet);
            Assert.Equal(AcceptOutcome.Applied, session.Accept());
            Assert.Empty(active.InsertedVariables);
            Assert.Single(Doc(Snippet).InsertedVariables);
        }

        [Fact]
        public void AFileThatCantBeOpened_SaysSo()
        {
            StyleFinding topic, snippet;
            var session = Session(_project, true, out topic, out snippet);
            topic.DocumentPath = Path.Combine(Path.GetTempPath(), "outside-the-project.htm");   // refused, as an unopenable file is
            session.Select(topic);
            Assert.Equal(AcceptOutcome.NotApplied, session.Accept());
            Assert.Equal("Could not open outside-the-project.htm", session.Status);
        }
    }
}

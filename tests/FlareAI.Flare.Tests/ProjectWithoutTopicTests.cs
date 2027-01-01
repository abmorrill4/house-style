using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Flare.UI;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>The project tab with no topic open (#526): the pane is made from <see cref="ProjectAdapter"/>.</summary>
    [Collection("Panes")]
    public class ProjectWithoutTopicTests : IDisposable
    {
        private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hs-noTopic-" + Guid.NewGuid().ToString("N"));
        private readonly string _prevRoot = FlareAI.Core.Paths.Root;

        public ProjectWithoutTopicTests() { System.IO.Directory.CreateDirectory(_root); FlareAI.Core.Paths.Root = _root; FlareAI.Core.Settings.GuidedTour.Stop(); }
        public void Dispose() { FlareAI.Core.Paths.Root = _prevRoot; try { System.IO.Directory.Delete(_root, true); } catch (Exception) { } }

        [Fact]
        public void TheProjectPane_Lints_NamesTheProject_AndSelectingARowIsSafe()
        {
            var content = System.IO.Path.Combine(_root, "proj", "Content");
            System.IO.Directory.CreateDirectory(content);
            System.IO.File.WriteAllText(System.IO.Path.Combine(_root, "proj", "Billpay.flprj"), "");
            var file = System.IO.Path.Combine(content, "t.htm");
            System.IO.File.WriteAllText(file, "<html><body><h1>Fees</h1><p>Please utilize the menu.</p></body></html>");

            UiThread.Run(() =>
            {
                var project = ProjectAdapter.For(System.IO.Path.Combine(_root, "proj"));
                var style = new FlareAI.Core.Style.StyleEngine(new[] { StyleGuideFolder() }, StyleGuideFolder());
                var runner = new ActionRunner(new ScriptedLlmClient(), PromptBuilder.For(style, project.SourcePath), 1024, style, project.SourcePath);
                var panel = FindingsPanel.ForProject(runner, project, () => runner, p => null, new List<string> { file }, "Billpay");
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false, ClientSize = new Size(320, 700) })
                {
                    panel.Dock = DockStyle.Fill;
                    form.Controls.Add(panel);
                    form.Show();
                    panel.Begin();
                    var list = All(panel).OfType<ListView>().Single();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < 30000 && (list.Items.Count == 0 || All(panel).OfType<ProgressBar>().Any(p => p.Visible))) { Application.DoEvents(); Thread.Sleep(10); }
                    Assert.True(list.Items.Count > 0, "no issues listed");
                    All(panel).OfType<RadioButton>().Single(r => r.Text == "By file").PerformClick();
                    for (var i = 0; i < 30; i++) { Application.DoEvents(); Thread.Sleep(10); }
                    list.Items[list.Items.Count - 1].Selected = true;
                    for (var i = 0; i < 30; i++) { Application.DoEvents(); Thread.Sleep(10); }
                    Assert.Contains("Billpay (1 file)", panel.Title);
                    Assert.True(All(panel).OfType<Button>().Single(b => b.Text == "Go To").Enabled);
                    Assert.False(All(panel).OfType<Button>().Single(b => b.Text == "Lint Paragraph").Enabled);
                }
            }, 60000);
        }

        /// <summary>
        /// An error after the list was filled left the line at "Linting 252 of 252 files…" for good, and went to Flare, which
        /// showed its own error box (a live test of 0.3.26).
        /// </summary>
        [Fact]
        public void AnErrorWhileTheIssuesAreShown_IsNotFlares_AndThePaneSaysSo()
        {
            var content = System.IO.Path.Combine(_root, "proj", "Content");
            System.IO.Directory.CreateDirectory(content);
            System.IO.File.WriteAllText(System.IO.Path.Combine(_root, "proj", "Billpay.flprj"), "");
            var file = System.IO.Path.Combine(content, "t.htm");
            System.IO.File.WriteAllText(file, "<html><body><h1>Fees</h1><p>Please utilize the menu.</p></body></html>");

            UiThread.Run(() =>
            {
                var project = new NotHouseStyle.ClosedProject(ProjectAdapter.For(System.IO.Path.Combine(_root, "proj")));
                var style = new FlareAI.Core.Style.StyleEngine(new[] { StyleGuideFolder() }, StyleGuideFolder());
                var runner = new ActionRunner(new ScriptedLlmClient(), PromptBuilder.For(style, project.SourcePath), 1024, style, project.SourcePath);
                var panel = FindingsPanel.ForProject(runner, project, () => runner, p => null, new List<string> { file }, "Billpay");
                Exception escaped = null;
                ThreadExceptionEventHandler flares = (s, e) => escaped = e.Exception;
                Action<FindingsPanel> filled = p => { if (p == panel) project.Gone = true; };   // raised once the list is filled
                Application.ThreadException += flares;   // in place of UiThread's: this test reads it
                FindingsPanel.Changed += filled;
                try
                {
                    using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false, ClientSize = new Size(320, 700) })
                    {
                        panel.Dock = DockStyle.Fill;
                        form.Controls.Add(panel);
                        form.Show();
                        panel.Begin();
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        while (clock.ElapsedMilliseconds < 30000 && (!project.Gone || panel.IsBusy)) { Application.DoEvents(); Thread.Sleep(10); }
                        Assert.True(project.Gone, "the list was never filled");
                        project.Gone = false;   // the pane can be read again
                        Assert.True(escaped == null, "the error went to Flare: " + escaped);
                        Assert.False(panel.IsBusy);
                        Assert.Contains(All(panel).OfType<Label>(), l => l.Text == FindingsPanel.NotShown);
                        Assert.DoesNotContain(All(panel).OfType<Label>(), l => l.Text.StartsWith("Linting ", StringComparison.Ordinal));
                        // Nothing changes every issue while the writer may not see them all, whatever row is picked.
                        All(panel).OfType<ListView>().First().Items[0].Selected = true;
                        Application.DoEvents();
                        var fixAll = All(panel).OfType<Button>().Single(b => System.Text.RegularExpressions.Regex.IsMatch(b.Text, @"^Fix All \([1-9]"));
                        Assert.False(fixAll.Enabled);
                    }
                }
                finally { FindingsPanel.Changed -= filled; Application.ThreadException -= flares; }
            }, 60000);
        }

        /// <summary>
        /// Lint Topic fills its list while it runs, not when it ends. One error there went to Flare, and then the pane said
        /// "No issues found in this topic."
        /// </summary>
        [Fact]
        public void AnErrorWhileATopicsIssuesAreAdded_IsNotFlares_AndThePaneNeverSaysNoIssues()
        {
            UiThread.Run(() =>
            {
                var topic = new NotHouseStyle.ClosedProject(FlareAI.TestKit.Editor.FlareSimDocument.FromXml(
                    "<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head /><body><h1>Fees</h1><p>Please utilize the menu.</p></body></html>"));
                var llm = ScriptedLlmClient.NoFindings();
                var style = new FlareAI.Core.Style.StyleEngine(new[] { StyleGuideFolder() }, StyleGuideFolder());
                var runner = new ActionRunner(llm, new PromptBuilder(null), 1024, style);
                Exception escaped = null;
                ThreadExceptionEventHandler flares = (s, e) => escaped = e.Exception;
                Application.ThreadException += flares;   // in place of UiThread's: this test reads it
                try
                {
                    using (var panel = new FindingsPanel(runner, topic, () => runner, p => null, null, false))
                    using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false, ClientSize = new Size(500, 800) })
                    {
                        panel.Dock = DockStyle.Fill;
                        form.Controls.Add(panel);
                        form.Show();
                        panel.Begin();
                        // Queued behind the start of the lint and ahead of its first issues.
                        panel.BeginInvoke((Action)(() => topic.GoneOnceOn = Thread.CurrentThread));
                        WaitForLint(panel);
                        Assert.True(topic.GoneOnceOn == null, "nothing read the topic while the issues were added");
                        Assert.True(escaped == null, "the error went to Flare: " + escaped);
                        Assert.False(panel.IsBusy);
                        Assert.Contains(All(panel).OfType<Label>(), l => l.Text == FindingsPanel.NotShown);
                        Assert.DoesNotContain(All(panel).OfType<Label>(), l => l.Text.StartsWith("No issues found", StringComparison.Ordinal));

                        // Lint Again repeats the lint that failed. This one used no AI, so neither does the repeat.
                        All(panel).OfType<Button>().Single(b => b.Text == "Lint Again").PerformClick();
                        WaitForLint(panel);
                        Assert.True(escaped == null, "the error went to Flare: " + escaped);
                        Assert.DoesNotContain(All(panel).OfType<Label>(), l => l.Text == FindingsPanel.NotShown);
                        Assert.NotEmpty(All(panel).OfType<ListView>().First().Items);
                        Assert.Empty(llm.Requests);
                    }
                }
                finally { Application.ThreadException -= flares; }
            }, 60000);
        }

        private static void WaitForLint(FindingsPanel panel)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!panel.IsBusy && clock.ElapsedMilliseconds < 30000) { Application.DoEvents(); Thread.Sleep(1); }
            while (panel.IsBusy && clock.ElapsedMilliseconds < 30000) { Application.DoEvents(); Thread.Sleep(10); }
        }

        [Fact]
        public void TheReportBeforeABuild_RunsOnTheOpenProject_WithNoTopic()
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(_root, "Billpay.flprj"), "");
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(_root, "Content"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(_root, "Content", "t.htm"), "<html><body><p>Text.</p></body></html>");
            var project = ProjectAdapter.For(_root);
            IDocumentAdapter checkedOn = null;
            var editor = new EditorIntegration(null, () => null, a => { checkedOn = a; return null; }, () => null, null, null, null, null);
            editor.OnCompileStart(() => project);
            Assert.Same(project, checkedOn);
        }

        private static string StyleGuideFolder()
        {
            var dir = new System.IO.DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir.FullName, "styleguide"))) dir = dir.Parent;
            return System.IO.Path.Combine(dir.FullName, "styleguide");
        }

        private static IEnumerable<Control> All(Control c)
        {
            foreach (Control k in c.Controls) { yield return k; foreach (var d in All(k)) yield return d; }
        }
    }
}

namespace NotHouseStyle
{
    /// <summary>A project whose file can't be told any more, as a Flare document answers once it is gone. In a
    /// namespace of its own, because an error that Flare throws offers the writer no report.</summary>
    internal sealed class ClosedProject : IDocumentAdapter
    {
        private readonly IDocumentAdapter _p;
        public bool Gone;
        public ClosedProject(IDocumentAdapter p) { _p = p; }
        /// <summary>The thread whose next read fails. The one after that answers again.</summary>
        public Thread GoneOnceOn;
        public string SourcePath
        {
            get
            {
                var once = GoneOnceOn == Thread.CurrentThread;
                if (once) GoneOnceOn = null;
                if (Gone || once) throw new NullReferenceException();
                return _p.SourcePath;
            }
        }
        public bool IsEditableTopic { get { return _p.IsEditableTopic; } }
        public TextView TextView { get { return _p.TextView; } }
        public System.Xml.XmlDocument Document { get { return _p.Document; } }
        public string SelectionText { get { return _p.SelectionText; } }
        public IList<System.Xml.XmlNode> SelectionNodes { get { return _p.SelectionNodes; } }
        public void ReplaceBlocks(string operationName, IList<System.Xml.XmlNode> oldNodes, IList<System.Xml.XmlNode> newNodes) { _p.ReplaceBlocks(operationName, oldNodes, newNodes); }
        public void InsertBlocks(string operationName, System.Xml.XmlNode parent, int index, IList<System.Xml.XmlNode> newNodes) { _p.InsertBlocks(operationName, parent, index, newNodes); }
        public bool SelectText(System.Xml.XmlText run, int start, int length) { return _p.SelectText(run, start, length); }
        public bool SelectNode(System.Xml.XmlNode node) { return _p.SelectNode(node); }
        public bool InsertVariable(string name) { return _p.InsertVariable(name); }
        public void Edit(string operationName, Action body) { _p.Edit(operationName, body); }
        public bool ReplaceSpan(System.Xml.XmlText run, int start, int length, string replacement) { return _p.ReplaceSpan(run, start, length, replacement); }
        public void ChangeDescription(string operationName, Action<IHeadNodes> change) { _p.ChangeDescription(operationName, change); }
        public string VariableValue(string qualifiedName) { return _p.VariableValue(qualifiedName); }
    }
}

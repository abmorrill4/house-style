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

            Exception error = null;
            var thread = new Thread(() =>
            {
                UiThread.Enter();
                try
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
                }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(60000), "the pane didn't finish");
            if (error != null) throw new Exception(error.Message, error);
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

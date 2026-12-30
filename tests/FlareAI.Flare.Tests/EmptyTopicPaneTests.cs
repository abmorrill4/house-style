using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using FlareAI.Flare.UI;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>Lint Topic on an empty topic (#600): the pane says there are no issues, and nothing else.</summary>
    public class EmptyTopicPaneTests
    {
        [Fact]
        public void LintingAnEmptyTopic_SaysOnlyThatNoIssuesWereFound()
        {
            Exception error = null;
            string ribbon = null, followed = null;
            var t = new Thread(() =>
            {
                try
                {
                    UiThread.Enter();   // inside the try: a throw outside it ends the thread with nothing failing
                    ribbon = Lint(true);     // Lint Topic on the ribbon reviews with AI
                    followed = Lint(false);  // the pane following the writer to another topic doesn't
                }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            Assert.True(t.Join(90000), "the pane didn't finish linting");
            if (error != null) throw new Exception(error.Message, error);
            Assert.Equal("No issues found in this topic.", ribbon);
            Assert.Equal("No issues found in this topic.", followed);
        }

        /// <summary>The pane's status line once it has linted an empty topic.</summary>
        private static string Lint(bool aiOnStart)
        {
            var doc = FlareSimDocument.FromXml("<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head /><body></body></html>");
            var runner = new ActionRunner(ScriptedLlmClient.NoFindings(), new PromptBuilder(null), 1024, new StyleEngine(new[] { Guide() }, Guide()));
            using (var panel = new FindingsPanel(runner, doc, () => runner, p => null, null, aiOnStart))
            using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                         ClientSize = new Size(500, 800) })
            {
                panel.Dock = DockStyle.Fill;
                form.Controls.Add(panel);
                form.Show();
                panel.Begin();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                // The check has started once the pane has a worker, and ended once it is no longer reviewing.
                while ((Field(panel, "_worker") == null || (bool)Field(panel, "_reviewing")) && clock.ElapsedMilliseconds < 30000)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                var status = (Control)Field(panel, "_status");
                return status.Text.Trim();
            }
        }

        private static object Field(object o, string name) { return o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }

        private static string Guide()
        {
            var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "FlareAI.sln"))) d = d.Parent;
            return Path.Combine(d.FullName, "styleguide");
        }
    }
}

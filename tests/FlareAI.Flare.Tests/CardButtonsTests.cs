using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Flare.UI;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>The details card's main buttons for each kind of issue: never two that do the same thing (#551).</summary>
    [Collection("Panes")]
    public class CardButtonsTests : IDisposable
    {
        private const string Topic = "<html><head /><body><h1>Fees</h1><p>Please utilize the tool at https://www.example.com.</p></body></html>";
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "hs-card-" + Guid.NewGuid().ToString("N"));
        private readonly string _prevRoot = FlareAI.Core.Paths.Root;

        public CardButtonsTests()
        {
            Directory.CreateDirectory(_dir);
            FlareAI.Core.Paths.Root = _dir;
            FlareAI.Core.Settings.GuidedTour.Stop();
        }

        public void Dispose()
        {
            FlareAI.Core.Paths.Root = _prevRoot;
            try { Directory.Delete(_dir, true); } catch (Exception) { }
        }

        private static IEnumerable<Control> All(Control c)
        {
            foreach (Control k in c.Controls) { yield return k; foreach (var d in All(k)) yield return d; }
        }

        [Theory]
        [InlineData("manual", "structure", "Structure.HardCoded", null, null, "Go To")]
        [InlineData("wording", "ai", "Google.WordList", "use", null, "Change|Go To")]
        [InlineData("mechanical", "lint", "Google.WordList", "use", null, "Change|Go To")]
        [InlineData("variable", "lint", "Project.Variables", null, "General.Tool", "Change|Go To")]
        [InlineData("restructure", "ai", "Google.Lists", null, null, "Change…|Go To")]
        [InlineData("manual", "structure", "Structure.AltText", null, null, "Add Alt Text…|Go To")]
        public void TheCardOffersEachActionOnce(string kind, string source, string rule, string replacement, string variable, string expected)
        {
            Exception error = null;
            var t = new Thread(() =>
            {
                UiThread.Enter();
                try
                {
                    var doc = FlareSimDocument.FromXml(Topic);
                    var runner = new ActionRunner(new ScriptedLlmClient(), new PromptBuilder(null), 1024);
                    using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-20000, -20000), ShowInTaskbar = false, ClientSize = new System.Drawing.Size(420, 700) })
                    using (var panel = new FindingsPanel(runner, doc, () => runner, p => null, null, false))
                    {
                        panel.Dock = DockStyle.Fill; form.Controls.Add(panel); form.Show();
                        var session = (ReviewSession)typeof(FindingsPanel).GetField("_session", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(panel);
                        var issue = new StyleFinding { Source = source, Layer = "google", Rule = rule, Severity = "suggestion", Excerpt = "utilize", Replacement = replacement,
                                                       Variable = variable, Before = "Please ", Suggestion = "Use plain words.", Section = "Fees" };
                        session.Add(new List<StyleFinding> { issue });
                        All(panel).OfType<ListView>().Single().Items[0].Selected = true;
                        Application.DoEvents();

                        Assert.Equal(kind, issue.Kind);
                        var shown = All(panel).OfType<Button>().Where(b => b.Parent.AccessibleName == "Decision for the selected issue" && b.Visible).Select(b => b.Text).ToList();
                        var main = shown.Where(x => x == "Go To" || x.StartsWith("Change", StringComparison.Ordinal) || x.StartsWith("Add Alt", StringComparison.Ordinal));
                        Assert.Equal(expected, string.Join("|", main.ToArray()));
                    }
                }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            if (!t.Join(180000)) throw new TimeoutException("The UI test didn't finish in 180 s.");
            if (error != null) throw new Exception(error.Message, error);
        }
    }
}

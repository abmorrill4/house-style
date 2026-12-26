using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using FlareAI.Flare.UI;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>The team guide's windows: your own rules in Rules, and the New Style Guide text.</summary>
    [Collection("Panes")]
    public class GuideFormsTests : IDisposable
    {
        private readonly string _temp = Path.Combine(Path.GetTempPath(), "flareai-gf-" + Guid.NewGuid().ToString("N").Substring(0, 10));

        public void Dispose() { try { Directory.Delete(_temp, true); } catch (Exception) { } }

        private string Guide(string name, string word, string owners = null)
        {
            var root = Path.Combine(_temp, name);
            Write(root, "G.flprj", "<CatapultProject />");
            Write(root, @"Content\Resources\StyleGuide\Words.htm", "<html><body><h1>Words</h1><table><tr><th>Avoid</th><th>Use</th><th>Example</th></tr><tr><td>" +
                                                                  word + "</td><td>adjust</td><td>We " + word + " it.</td></tr></table></body></html>");
            if (owners != null) Write(root, @"FlareAI\owners.txt", owners);
            return root;
        }

        private static void Write(string root, string rel, string text)
        {
            var p = Path.Combine(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p, text);
        }

        [Fact]
        public void AWriterOnATeamGuide_CanEditTheirOwnRules_ButNotTheTeams()
        {
            var shared = Guide("team", "frobnicate", "lead@example.com");
            var mine = Guide("mine", "wibble");
            var team = Team.Load(shared, null, "pat@example.com");
            team.PersonalGuide = mine;
            var engine = new StyleEngine(new[] { shared, mine }, Path.Combine(_temp, "none")) { PersonalGuide = mine };
            var catalog = RuleCatalog.Build(engine.Compose(null), p => false);
            Sta(() =>
            {
                using (var form = new StyleRulesForm(team, engine, null, null, p => false))
                {
                    var editable = typeof(StyleRulesForm).GetMethod("Editable", BindingFlags.NonPublic | BindingFlags.Instance);
                    Func<string, bool> can = word => (bool)editable.Invoke(form, new object[] { catalog.Rules.Single(r => r.Avoid.Contains(word)) });
                    Assert.True(can("wibble"));
                    Assert.False(can("frobnicate"));
                }
            });
        }

        [Fact]
        public void TheGuideBeingReplaced_KeepsItsAmpersand()
        {
            Sta(() =>
            {
                using (var form = new NewGuideForm(_temp, false, "R&D Help"))
                    Assert.Contains(form.Controls.OfType<Label>(), l => l.Text == "The new guide takes the place of R&&D Help.");
            });
        }

        private static void Sta(Action body)
        {
            Exception failed = null;
            var t = new Thread(() => { try { body(); } catch (Exception ex) { failed = ex; } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (failed != null) throw new Exception(failed.ToString(), failed);
        }
    }
}

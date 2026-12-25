using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>New Style Guide, Share with My Team, Style Guide Settings and the way a guide's settings are read.</summary>
    public class GuideProjectTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "flareai-newguide-" + Guid.NewGuid().ToString("N"));

        public GuideProjectTests() { Directory.CreateDirectory(_dir); }

        public void Dispose() { try { Directory.Delete(_dir, true); } catch (Exception) { } }

        private static string Template { get { return Path.Combine(GuideSourceTests.Repo, @"src\FlareAI.Flare\GuideTemplate"); } }

        private string At(string name) { return Path.Combine(_dir, name); }

        private static void Write(string root, string rel, string text)
        {
            var p = Path.Combine(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p, text);
        }

        private static string Words(string avoid)
        {
            return "<html><body><h1>Words</h1><table><tr><th>Avoid</th><th>Use</th><th>Example</th></tr><tr><td>" + avoid +
                   "</td><td>adjust</td><td>We " + avoid + " it.</td></tr></table></body></html>";
        }

        /// <summary>The writer's own guide as House Style keeps it, with one rule of theirs.</summary>
        private string Personal(string avoid = "wibble")
        {
            var root = At("style-guide");
            Write(root, "Mine.flprj", "<CatapultProject />");
            Write(root, @"FlareAI\layer.txt", "company");
            Write(root, @"FlareAI\personal.txt", "personal");
            Write(root, @"Content\Resources\StyleGuide\Company\Mine.htm", Words(avoid));
            return root;
        }

        private static StyleEngine Engine(params string[] guides)
        {
            return new StyleEngine(guides, GuideSourceTests.Bundled) { Fallback = () => new[] { GuideSourceTests.Bundled } };
        }

        private static IList<LintHit> Lint(StyleEngine e, string line) { return e.Lint(new[] { line }, null, null); }

        [Fact]
        public void ANewGuide_IsAValidEmptyFlareProject_NamedAsAsked()
        {
            var folder = At("Acme");
            GuideProject.Create(Template, folder, "Acme Help");

            Assert.Single(Directory.GetFiles(folder, "*.flprj"));
            Assert.Equal("Acme Help", GuideSettings.Read(folder).Name);
            Assert.Equal("Acme Help", GuideSettings.DisplayName(folder));
            var e = Engine(folder);
            Assert.Equal(0, e.Validate(null).Errors);
            var comp = e.Compose(null);
            Assert.DoesNotContain(comp.Rules, r => r.Layer == "company");
            Assert.False(comp.GoogleOff);
            Assert.NotEmpty(Lint(e, "Click here to learn more."));   // Google's rules apply
            var about = File.ReadAllText(Path.Combine(folder, @"Content\Resources\StyleGuide\About.htm"));
            Assert.Contains("Style Guide Settings", about);
        }

        [Theory]
        [InlineData("", "C:\\x", "Enter a name for your style guide.")]
        [InlineData("Google", "C:\\x", "Enter a name for your style guide.")]
        [InlineData("Acme", "", "Choose a folder for your style guide.")]
        [InlineData("Acme", "relative\\folder", "Enter the folder's full path.")]
        public void AGuideNeedsANameAndAFolder(string name, string folder, string problem)
        {
            Assert.Equal(problem, GuideProject.Problem(name, folder));
        }

        [Fact]
        public void ANewGuide_NeedsAnEmptyFolderOutsideHouseStyle()
        {
            Write(At("Used"), "a.txt", "a");
            Assert.Equal("Choose an empty folder.", GuideProject.Problem("Acme", At("Used")));
            Assert.Equal("Choose a folder outside House Style's own folders.", GuideProject.Problem("Acme", At(@"own\guide"), At("own")));
            Assert.Null(GuideProject.Problem("Acme", At("New")));
        }

        [Fact]
        public void Sharing_CarriesTheWritersRulesAndTheStarterRules_AndSetsTheirOwnGuideAside()
        {
            var mine = Personal();
            var folder = At("Shared");
            GuideProject.Share(Template, GuideSourceTests.Bundled, mine, folder, "Acme Help");

            var e = Engine(folder);
            Assert.Contains(Lint(e, "We wibble it."), h => h.Match == "wibble");
            Assert.Contains(Lint(e, "We utilize it."), h => h.Match == "utilize");
            Assert.Equal(0, e.Validate(null).Errors);
            Assert.False(File.Exists(Path.Combine(folder, @"FlareAI\personal.txt")));

            var backup = GuideProject.SetAside(mine);
            Assert.False(Directory.Exists(mine));
            Assert.True(File.Exists(Path.Combine(backup, @"Content\Resources\StyleGuide\Company\Mine.htm")));
        }

        [Fact]
        public void TheWritersOwnChanges_StillApplyOnATeamGuide_AndTheStarterRulesDoNot()
        {
            var team = At("Team");
            GuideProject.Create(Template, team, "Acme Help");
            Write(team, @"Content\Resources\StyleGuide\Company\Team.htm", Words("frobnicate"));
            var mine = Personal();
            var settings = new PluginSettings { StyleLayers = team };
            var plugin = At("plugin");
            Write(plugin, @"styleguide\Bundled.flprj", "<CatapultProject />");

            var roots = settings.GuideRoots(plugin, mine);
            Assert.Equal(new[] { team, mine }, roots);

            var e = Engine(roots.ToArray());
            e.PersonalGuide = mine;
            var comp = e.Compose(null);
            var theirs = Lint(e, "We frobnicate it.").Single(h => h.Match == "frobnicate");
            var own = Lint(e, "We wibble it.").Single(h => h.Match == "wibble");
            Assert.Equal("Acme Help", e.SourceName(comp, theirs.Layer, theirs.RuleId));
            Assert.Equal("My style guide", e.SourceName(comp, own.Layer, own.RuleId));
            Assert.DoesNotContain(Lint(e, "We utilize it."), h => h.Match == "utilize" && h.Layer == "company");
        }

        [Fact]
        public void GoogleTurnedOff_LeavesGoogleOutOfLintingAndTheAiReview_AndSaysSo()
        {
            var team = At("Team");
            GuideProject.Create(Template, team, "Acme Help", false);
            Write(team, @"Content\Resources\StyleGuide\Company\Team.htm", Words("frobnicate"));
            var e = Engine(team);

            Assert.True(e.Compose(null).GoogleOff);
            Assert.DoesNotContain(Lint(e, "Click here to learn more."), h => h.Layer == "google");
            Assert.Contains("This team doesn't use the Google developer documentation style guide.", e.Guide(null));
            var status = GuideInUse.Describe(team);
            Assert.StartsWith("Using your team style guide Acme Help with ", status.Line);
            Assert.EndsWith("Google's rules are turned off in this guide.", status.Line);
        }

        [Theory]
        [InlineData("google = no")]
        [InlineData("google = OFFF")]
        [InlineData("google")]
        public void OnlyTheExactValueOffTurnsGoogleOff(string line)
        {
            Write(At("g"), GuideSettings.FileRelative, line);
            Assert.NotEqual(false, GuideSettings.Read(At("g")).UseGoogle);
        }

        [Fact]
        public void AHostileSettingsFile_IsCleanedAndNeverFollowed()
        {
            var g = At("g");
            Write(g, GuideSettings.FileRelative, "name = \u202EAcme\t\t" + new string('x', 500) + "\r\ngit = \\\\evil\\share\\run.exe\r\n");
            var name = GuideSettings.Read(g).Name;
            Assert.StartsWith("Acme x", name);
            Assert.True(name.Length <= GuideSettings.MaxNameLength);

            Write(g, GuideSettings.FileRelative, "name = Starter rules");
            Assert.Null(GuideSettings.Read(g).Name);

            Write(g, GuideSettings.FileRelative, "google = off\r\n" + new string('#', 20000));
            Assert.Null(GuideSettings.Read(g).UseGoogle);   // too big to be a settings file
        }

        [Fact]
        public void AGuideWithoutSettings_WorksAsBefore()
        {
            var team = At("Old Team Guide");
            Write(team, "Guide.flprj", "<CatapultProject />");
            Write(team, @"FlareAI\layer.txt", "company");
            Write(team, @"Content\Resources\StyleGuide\Mine.htm", Words("frobnicate"));
            var e = Engine(team);

            Assert.False(e.Compose(null).GoogleOff);
            Assert.Equal("Old Team Guide", GuideSettings.DisplayName(team));
            var hit = Lint(e, "We frobnicate it.").Single(h => h.Match == "frobnicate");
            Assert.StartsWith("company:", hit.RuleId);
            Assert.NotEmpty(Lint(e, "Click here to learn more."));
        }

        [Fact]
        public void OnlyAnOwnerSavesTheSettings_AndAnOwnerStaysOnTheList()
        {
            var team = At("Team");
            GuideProject.Create(Template, team, "Acme Help");
            var pat = Team.Load(team, null, "pat@example.com");

            Assert.Equal("Add at least one owner.", GuideProject.OwnersProblem(pat, true, new List<string>()));
            Assert.NotNull(GuideProject.OwnersProblem(pat, true, new[] { "lee@example.com" }));
            var owners = GuideProject.ParseOwners("pat@example.com\r\nlee@example.com # docs lead\r\nPAT@example.com");
            Assert.Equal(new[] { "pat@example.com", "lee@example.com" }, owners);

            GuideProject.SaveSettings(pat, "Acme Docs", false, owners);
            Assert.Equal("Acme Docs", GuideSettings.Read(team).Name);
            Assert.False(GuideSettings.Read(team).UseGoogle);
            Assert.True(Team.Load(team, null, "lee@example.com").IsOwner);

            var sam = Team.Load(team, null, "sam@example.com");
            Assert.False(sam.IsOwner);
            Assert.ThrowsAny<Exception>(() => GuideProject.SaveSettings(sam, "Mine now", true, null));
            Assert.Equal("Acme Docs", GuideSettings.Read(team).Name);

            GuideProject.SaveSettings(Team.Load(team, null, "pat@example.com"), "Acme Docs", true, null);
            Assert.False(File.Exists(Path.Combine(team, @"FlareAI\owners.txt")));
        }
    }
}

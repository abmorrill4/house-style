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
        [InlineData("Google", "C:\\x", "That name is already used by House Style. Enter a different name.")]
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
            var backup = GuideProject.Share(Template, GuideSourceTests.Bundled, mine, folder, "Acme Help");

            var e = Engine(folder);
            Assert.Contains(Lint(e, "We wibble it."), h => h.Match == "wibble");
            Assert.Contains(Lint(e, "We utilize it."), h => h.Match == "utilize");
            Assert.Equal(0, e.Validate(null).Errors);
            Assert.False(File.Exists(Path.Combine(folder, @"FlareAI\personal.txt")));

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
            Assert.EndsWith("Google's rules are disabled in this guide.", status.Line);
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

            GuideProject.SaveSettings(pat, "Acme Docs", false, owners, GuideProject.OwnersText(pat));
            Assert.Equal("Acme Docs", GuideSettings.Read(team).Name);
            Assert.False(GuideSettings.Read(team).UseGoogle);
            Assert.True(Team.Load(team, null, "lee@example.com").IsOwner);

            var sam = Team.Load(team, null, "sam@example.com");
            Assert.False(sam.IsOwner);
            Assert.ThrowsAny<Exception>(() => GuideProject.SaveSettings(sam, "Mine now", true, null, GuideProject.OwnersText(sam)));
            Assert.Equal("Acme Docs", GuideSettings.Read(team).Name);

            var again = Team.Load(team, null, "pat@example.com");
            GuideProject.SaveSettings(again, "Acme Docs", true, null, GuideProject.OwnersText(again));
            Assert.False(File.Exists(Path.Combine(team, @"FlareAI\owners.txt")));
        }

        // ---- review fixes ----------------------------------------------------------------------------------------

        [Fact]
        public void AnOwnersChangeAfterSharing_WinsOverTheSharersOldChange()
        {
            var mine = Personal();
            GuideOverrides.Set(mine, "company:terminology/1", "off", "Mine.", "pat@example.com");
            var folder = At("Shared");
            GuideProject.Share(Template, GuideSourceTests.Bundled, mine, folder, "Acme Help");

            var shared = Assert.Single(GuideOverrides.Read(folder), o => o.RuleId == "company:terminology/1");
            Assert.Equal("off", shared.Setting);
            Assert.Equal("pat@example.com", shared.By);

            var lee = Team.Load(folder, null, "lee@example.com");
            lee.PersonalGuide = At("style-guide");
            GuideOverrides.Set(lee, "company:terminology/1", "error", "We care.");
            Assert.False(Engine(folder).IsOff(null, "company:terminology/1"));
            var row = Assert.Single(GuideOverrides.Read(folder), o => o.RuleId == "company:terminology/1");
            Assert.Equal("error", row.Setting);
        }

        [Fact]
        public void WhenYourOwnGuideCantBeMoved_ItSaysSo()
        {
            var mine = Personal();
            using (new FileStream(Path.Combine(mine, @"FlareAI\layer.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.ThrowsAny<Exception>(() => GuideProject.SetAside(mine));
            Assert.True(Directory.Exists(mine));
        }

        [Fact]
        public void AFolderInsideAFlareProjectsContent_IsRefused()
        {
            Write(At("Docs"), "Docs.flprj", "<CatapultProject />");
            Directory.CreateDirectory(At(@"Docs\Content\Resources\Guide"));
            Assert.Equal("Choose a folder outside your Flare project's Content folder.", GuideProject.Problem("Acme", At(@"Docs\Content\Resources\Guide")));
        }

        [Fact]
        public void AFreshClone_CanTakeANewGuide()
        {
            Write(At("Clone"), @".git\HEAD", "ref: refs/heads/main");
            Assert.Null(GuideProject.Problem("Acme", At("Clone")));
        }

        [Fact]
        public void AFailedCreate_LeavesTheFolderAsItWas()
        {
            var template = At("template");
            Write(template, "a.txt", "a");
            Write(template, "G.flprj", "<CatapultProject />");
            Write(At("Clone"), @".git\HEAD", "x");
            using (new FileStream(Path.Combine(template, "G.flprj"), FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.ThrowsAny<Exception>(() => GuideProject.Create(template, At("Clone"), "Acme"));
            Assert.Equal(new[] { At(@"Clone\.git") }, Directory.GetFileSystemEntries(At("Clone")));
            Assert.Null(GuideProject.Problem("Acme", At("Clone")));
        }

        [Fact]
        public void Sharing_CarriesConditionTagsPromptsAndModels_ButNotOwners()
        {
            var mine = Personal();
            Write(mine, @"Project\ConditionTagSets\Product.flcts", "<CatapultConditionTagSet><ConditionTag Name=\"Pro\" /></CatapultConditionTagSet>");
            Write(mine, @"FlareAI\prompts\ask.md", "Ask.");
            Write(mine, @"FlareAI\models.json", "{}");
            Write(mine, @"FlareAI\owners.txt", "pat@example.com");
            var folder = At("Shared");
            GuideProject.Share(Template, GuideSourceTests.Bundled, mine, folder, "Acme Help");

            Assert.Contains("Pro", File.ReadAllText(Path.Combine(folder, @"Project\ConditionTagSets\Product.flcts")));
            Assert.True(File.Exists(Path.Combine(folder, @"FlareAI\prompts\ask.md")));
            Assert.True(File.Exists(Path.Combine(folder, @"FlareAI\models.json")));
            Assert.False(File.Exists(Path.Combine(folder, @"FlareAI\owners.txt")));
        }

        [Theory]
        [InlineData("Google")]
        [InlineData("Google's guide")]
        [InlineData("G\u043E\u043Egle")]
        public void ANameHouseStyleUses_GetsItsOwnMessage(string name)
        {
            Assert.Null(GuideSettings.CleanName(name));
            Assert.Equal("That name is already used by House Style. Enter a different name.", GuideProject.Problem(name, At("New")));
        }

        [Fact]
        public void ADriveRootStaysARoot()
        {
            Assert.Equal(@"D:\", GuideProject.FullFolder(@"D:\"));
            Assert.Equal(@"D:\a", GuideProject.FullFolder(@"D:\a\"));
        }

        [Fact]
        public void TheFolderCheck_UsesTheSameNameAsThePane()
        {
            var team = At("Old Team Guide");
            Write(team, "Other.flprj", "<CatapultProject />");
            Write(team, @"Content\Resources\StyleGuide\Mine.htm", Words("frobnicate"));
            Assert.StartsWith("\u2713 Old Team Guide (", GuideFolderCheck.Check(team, "pat@example.com").Message);
        }

        [Fact]
        public void TheRuleReference_GivesTheOrderRulesStackIn()
        {
            var script = File.ReadAllText(Path.Combine(GuideSourceTests.Repo, @"docs-site\scripts\sync.mjs"));
            Assert.Contains("then your team\\'s guide, then this project\\'s rules, then your own changes.", script);
        }

        [Fact]
        public void ATeamProjectAndPersonalConflict_EndsWithTheWritersChange_UnlessTheProjectMadeAnException()
        {
            var team = At("Team");
            GuideProject.Create(Template, team, "Acme Help");
            Write(team, @"Content\Resources\StyleGuide\Company\Team.htm", Words("frobnicate"));
            var mine = Personal();
            var project = At("Docs");
            Write(project, "Docs.flprj", "<CatapultProject />");
            Write(project, @"Content\a.htm", "<html><body><p>a</p></body></html>");
            var topic = Path.Combine(project, @"Content\a.htm");
            var e = Engine(team, mine);
            e.PersonalGuide = mine;
            var rule = Lint(e, "We frobnicate it.").Single(h => h.Match == "frobnicate").RuleId;

            Func<string> level = () =>
            {
                e.Invalidate();
                var found = e.Lint(new[] { "We frobnicate it." }, null, topic).Where(h => h.Match == "frobnicate").ToList();
                return found.Count == 0 ? "off" : found[0].Severity;
            };
            GuideOverrides.Set(team, rule, "error", "Team.");
            Assert.Equal("error", level());
            GuideOverrides.Set(mine, rule, "off", "Mine.");
            Assert.Equal("off", level());
            GuideOverrides.Set(mine, rule, "suggestion", "Mine again.");   // enabled again, at their level
            Assert.Equal("suggestion", level());
            ProjectRules.Ignore(topic, new StyleFinding { RuleId = rule, Rule = "Team.Words", Layer = "company" }, "off", "Here it is fine.", "pat@example.com");
            Assert.Equal("off", level());
        }

        [Fact]
        public void AShareThatCantSetYourGuideAside_LeavesNothingBehind_AndCanBeRetried()
        {
            var mine = Personal();
            var folder = At("Shared");
            using (new FileStream(Path.Combine(mine, @"FlareAI\layer.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Throws<InvalidOperationException>(() => GuideProject.Share(Template, GuideSourceTests.Bundled, mine, folder, "Acme Help"));
            Assert.True(Directory.Exists(mine));
            Assert.False(Directory.Exists(folder));
            Assert.NotNull(GuideProject.Share(Template, GuideSourceTests.Bundled, mine, folder, "Acme Help"));
        }

        [Fact]
        public void SavingOwners_KeepsComments_AndNeverWritesOverSomeoneElsesChange()
        {
            var team = At("Team");
            GuideProject.Create(Template, team, "Acme Help");
            var file = Path.Combine(team, @"FlareAI\owners.txt");
            Write(team, @"FlareAI\owners.txt", "# Docs leads\r\npat@example.com # primary\r\nold@example.com\r\n");
            var pat = Team.Load(team, null, "pat@example.com");
            var opened = GuideProject.OwnersText(pat);
            GuideProject.SaveSettings(pat, "Acme Help", true, new[] { "pat@example.com", "lee@example.com" }, opened);
            Assert.Equal(new[] { "# Docs leads", "pat@example.com # primary", "lee@example.com" }, File.ReadAllLines(file));

            opened = GuideProject.OwnersText(pat);
            File.AppendAllText(file, "sam@example.com\r\n");
            var ex = Assert.Throws<InvalidOperationException>(() => GuideProject.SaveSettings(pat, "Renamed", true, new[] { "pat@example.com" }, opened));
            Assert.StartsWith("Someone else changed the owners list", ex.Message);
            Assert.Contains("sam@example.com", File.ReadAllText(file));
            Assert.Equal("Acme Help", GuideSettings.Read(team).Name);
        }

        [Fact]
        public void AnOwnersListThatCantBeRead_IsSaidInPlainWords()
        {
            var team = At("Team");
            GuideProject.Create(Template, team, "Acme Help");
            Write(team, @"FlareAI\owners.txt", "pat@example.com");
            using (new FileStream(Path.Combine(team, @"FlareAI\owners.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Equal("House Style can't read the owners list, so you can't change these settings.", GuideProject.Locked(Team.Load(team, null, "pat@example.com")));
        }

        [Theory]
        [InlineData("name = <b>Acme</b>\u0007\u0000", "<b>Acme</b>")]
        [InlineData("name = \\\\evil\\share\\x", "\\\\evil\\share\\x")]
        [InlineData("name = ..\\..\\Windows", "..\\..\\Windows")]
        public void APathOrMarkupInTheSettings_IsOnlyEverAName(string line, string name)
        {
            var g = At("g");
            Write(g, GuideSettings.FileRelative, line + "\r\ngoogle = \\\\evil\\share\r\n");
            var read = GuideSettings.Read(g);
            Assert.Equal(name, read.Name);
            Assert.DoesNotContain(read.Name, c => char.IsControl(c));
            Assert.True(read.UseGoogle);
        }

        [Fact]
        public void HostileOwnerLines_AreLimited()
        {
            var owners = GuideProject.ParseOwners(new string('a', 100000) + "\r\npat\u0007@example.com\r\n\\\\evil\\share");
            Assert.Equal(new[] { "pat@example.com", "\\\\evil\\share" }, owners);
        }


    }
}

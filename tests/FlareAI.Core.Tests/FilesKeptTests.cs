using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FlareAI.Core.Actions;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// Files that must survive something odd: the team's list of rule changes when a reason holds a character XML can't, a
    /// settings or ignored-issues file that is cut off or held by another program, and a team folder that isn't there.
    /// </summary>
    [Collection("Core statics")]
    public class FilesKeptTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "flareai-kept-" + Guid.NewGuid().ToString("N"));
        private readonly string _data = Paths.Root;
        private readonly Team _team = Team.Current;

        public FilesKeptTests()
        {
            Directory.CreateDirectory(Path.Combine(_root, "data"));
            Paths.Root = Path.Combine(_root, "data");
        }

        public void Dispose()
        {
            Paths.Root = _data;
            Team.Current = _team;
            try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // ---- the team's list of rule changes ----

        private string Guide()
        {
            var guide = Path.Combine(_root, "guide");
            Directory.CreateDirectory(Path.Combine(guide, "Content", "Resources", "StyleGuide"));
            File.WriteAllText(Path.Combine(guide, "Guide.flprj"), "<CatapultProject />");
            return guide;
        }

        // Not InlineData: an attribute can't hold half of an emoji.
        public static readonly IEnumerable<object[]> Unwritable = new[]
        {
            new object[] { "000B" },   // Word's line break
            new object[] { "0007" },   // Word's end of a table cell
            new object[] { "0000" }, new object[] { "FFFF" }, new object[] { "D83D" }, new object[] { "DE00" }
        };

        [Theory]
        [MemberData(nameof(Unwritable))]
        public void AReasonWithACharacterATopicCantHold_KeepsTheListAndSavesTheReason(string code)
        {
            var bad = OddAnswerTests.Chars(code);
            var guide = Guide();
            GuideOverrides.Set(guide, "google:lists/1", "off", "First reason", "Ana");

            GuideOverrides.Set(guide, "google:lists/2", "off", "Before" + bad + "after", "Sam" + bad + "P");

            var rows = GuideOverrides.Read(guide);
            Assert.Equal(new[] { "google:lists/1", "google:lists/2" }, rows.Select(r => r.RuleId).OrderBy(id => id));
            Assert.Equal("First reason", rows.Single(r => r.RuleId == "google:lists/1").Note);
            Assert.Equal("Before after", rows.Single(r => r.RuleId == "google:lists/2").Note);
            Assert.Equal("Sam P", rows.Single(r => r.RuleId == "google:lists/2").By);
        }

        [Theory]
        [InlineData("a \uD83D\uDE00 b")]
        [InlineData("a \u4E2D\u6587 b")]
        [InlineData("a ]]> <b> & \"c\" b")]
        [InlineData("a\u2028b")]
        public void AReasonWithAnUnusualCharacterATopicCanHold_IsKeptAsTyped(string reason)
        {
            var guide = Guide();
            GuideOverrides.Set(guide, "google:lists/1", "off", reason, "Ana");
            Assert.Equal(System.Text.RegularExpressions.Regex.Replace(reason, @"\s+", " "),
                         System.Text.RegularExpressions.Regex.Replace(GuideOverrides.Read(guide).Single().Note, @"\s+", " "));
        }

        [Theory]
        [MemberData(nameof(Unwritable))]
        public void ARuleWithACharacterATopicCantHold_KeepsTheRulesAlreadyThere(string code)
        {
            var bad = OddAnswerTests.Chars(code);
            var topic = Path.Combine(_root, "rules.htm");
            GuideBuilder.Write(topic, new[] { new RuleCandidate { Text = "First rule." } }, "From our content");

            GuideBuilder.Write(topic, new[] { new RuleCandidate { Text = "Second" + bad + "rule." } }, "From our content");

            var text = File.ReadAllText(topic);
            Assert.Contains("First rule.", text);
            Assert.Contains("Second rule.", text);
        }

        // ---- settings and ignored issues ----

        private const string CutOff = "{\r\n  \"StyleLayers\": \"D:\\\\Guide\",\r\n  \"MaxTok";

        [Theory]
        [InlineData(CutOff)]
        [InlineData("{ \"MaxTokens\": \"many\" }")]
        [InlineData("[]")]
        public void ADamagedSettingsFile_IsCopiedBeforeItIsSavedOver(string damaged)
        {
            File.WriteAllText(PluginSettings.SettingsPath, damaged, new UTF8Encoding(false));

            var s = PluginSettings.Load();
            Assert.Equal(damaged, File.ReadAllText(PluginSettings.SettingsPath));   // reading changes nothing
            Assert.Single(Directory.GetFiles(Paths.Root));
            s.ShowMarkers = false;
            s.Save();
            s.Save();

            Assert.False(PluginSettings.Load().ShowMarkers);
            var copy = Directory.GetFiles(Paths.Root).Single(f => f != PluginSettings.SettingsPath);   // one copy, not one a save
            Assert.StartsWith("settings.damaged-", Path.GetFileName(copy));
            Assert.Equal(damaged, File.ReadAllText(copy));
        }

        [Fact]
        public void ASettingsFileAnotherProgramHolds_IsNotSavedOverWithDefaults()
        {
            new PluginSettings { StyleLayers = @"D:\Guide", ShowMarkers = false }.Save();
            var before = File.ReadAllBytes(PluginSettings.SettingsPath);

            PluginSettings s;
            using (new FileStream(PluginSettings.SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) s = PluginSettings.Load();
            s.LintChecks = "rules";
            var ex = Assert.ThrowsAny<IOException>(() => s.Save());

            Assert.True(s.CouldNotBeRead());   // Settings then says to open it again
            Assert.False(PluginSettings.Load().CouldNotBeRead());
            Assert.Contains("couldn't read your settings", ex.Message);
            Assert.Equal(before, File.ReadAllBytes(PluginSettings.SettingsPath));
            Assert.Equal(@"D:\Guide", PluginSettings.Load().StyleLayers);
        }

        [Fact]
        public void GoodSettings_AndNoSettings_SaveAsBefore_WithNoCopy()
        {
            var s = PluginSettings.Load();   // none yet
            s.StyleLayers = @"D:\Guide";
            s.Save();
            s = PluginSettings.Load();
            s.ShowMarkers = false;
            s.Save();

            Assert.Equal(@"D:\Guide", PluginSettings.Load().StyleLayers);
            Assert.Equal(new[] { PluginSettings.SettingsPath }, Directory.GetFiles(Paths.Root));
            Assert.DoesNotContain("Unread", File.ReadAllText(PluginSettings.SettingsPath));
        }

        private static StyleFinding Issue(string text) { return new StyleFinding { Rule = "Google.Will", Excerpt = text, Before = "" }; }

        [Theory]
        [InlineData("[\r\n  \"a.htm|Google.Will|one|\",\r\n  \"a.ht")]
        [InlineData("{}")]
        public void ADamagedIgnoredIssuesFile_IsCopiedBeforeItIsSavedOver(string damaged)
        {
            var path = Path.Combine(_root, "dismissed.json");
            File.WriteAllText(path, damaged, new UTF8Encoding(false));

            var d = Dismissals.Load(path);
            d.Dismiss(Issue("two"), "a.htm");
            d.Dismiss(Issue("three"), "a.htm");
            Assert.True(d.Restore(Issue("three"), "a.htm"));

            Assert.True(Dismissals.Load(path).IsDismissed(Issue("two"), "a.htm"));
            var copy = Directory.GetFiles(_root, "dismissed.*").Single(f => f != path);
            Assert.StartsWith("dismissed.damaged-", Path.GetFileName(copy));
            Assert.Equal(damaged, File.ReadAllText(copy));
        }

        [Fact]
        public void AnIgnoredIssuesFileAnotherProgramHolds_KeepsWhatItHeld()
        {
            var path = Path.Combine(_root, "dismissed.json");
            Dismissals.Load(path).Dismiss(Issue("one"), "a.htm");

            Dismissals d;
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                d = Dismissals.Load(path);
                d.Dismiss(Issue("two"), "a.htm");
                Assert.True(d.IsDismissed(Issue("two"), "a.htm"));   // hidden for now, though it can't be kept yet
                Assert.False(d.Restore(Issue("two"), "a.htm"));
                d.Dismiss(Issue("two"), "a.htm");
            }
            d.Dismiss(Issue("three"), "a.htm");

            var again = Dismissals.Load(path);
            foreach (var kept in new[] { "one", "two", "three" }) Assert.True(again.IsDismissed(Issue(kept), "a.htm"), kept);
            Assert.True(d.IsDismissed(Issue("one"), "a.htm"));
        }

        [Fact]
        public void AnIssueRestoredWhileTheFileWasHeld_StaysRestored()
        {
            var path = Path.Combine(_root, "dismissed.json");
            Dismissals.Load(path).Dismiss(Issue("one"), "a.htm");
            Dismissals d;
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                d = Dismissals.Load(path);
                d.Dismiss(Issue("two"), "a.htm");
                d.Restore(Issue("two"), "a.htm");
            }
            d.Dismiss(Issue("three"), "a.htm");
            Assert.False(Dismissals.Load(path).IsDismissed(Issue("two"), "a.htm"));
        }

        [Fact]
        public void TwoDamagedFilesInTheSameSecond_AreBothKept()
        {
            var path = Path.Combine(_root, "dismissed.json");
            for (var i = 0; i < 3; i++)
            {
                File.WriteAllText(path, "[\"cut off " + i);
                Dismissals.Load(path).Dismiss(Issue("one"), "a.htm");
            }
            Assert.Equal(new[] { "[\"cut off 0", "[\"cut off 1", "[\"cut off 2" }, Directory.GetFiles(_root, "dismissed.damaged-*").Select(File.ReadAllText).OrderBy(t => t));
        }

        // ---- a team feedback folder that isn't there ----

        private Team WriterWith(string feedback, string who = "pat@example.com")
        {
            var guide = Guide();
            Directory.CreateDirectory(Path.Combine(guide, "FlareAI"));
            File.WriteAllText(Path.Combine(guide, "FlareAI", "owners.txt"), "lead@example.com\n");
            return Team.Load(guide, feedback, who);
        }

        private static GuideRequest Request(Team team)
        {
            var r = GuideRequests.New(team, RequestKinds.TurnOff, "Not for us.");
            r.RuleId = "google:lists/1"; r.Setting = "off";
            return r;
        }

        [Fact]
        public void ARequest_WaitsWhenTheTeamFolderIsMissing_AndIsSentWhenItIsBack()
        {
            var feedback = Path.Combine(_root, "share", "feedback");
            var team = WriterWith(feedback);
            var r = Request(team);
            string why;

            Assert.False(GuideRequests.Send(team, r, out why));
            Assert.Contains(feedback, why);
            Assert.True(r.Unsent);
            GuideRequests.Check(team);
            Assert.False(Directory.Exists(Path.Combine(_root, "share")));
            Assert.True(GuideRequests.Load(team).Single().Unsent);

            Directory.CreateDirectory(feedback);   // the share is back
            GuideRequests.Check(team);
            Assert.True(File.Exists(Path.Combine(feedback, "requests", r.Id + ".json")));
            Assert.False(GuideRequests.Load(team).Single().Unsent);
        }

        [Fact]
        public void ARequest_IsSentToANewTeamFolder_ThatHasNoRequestsYet()
        {
            var feedback = Path.Combine(_root, "feedback");
            Directory.CreateDirectory(feedback);
            var team = WriterWith(feedback);
            string why;
            Assert.True(GuideRequests.Send(team, Request(team), out why), why);
            Assert.Single(Directory.GetFiles(Path.Combine(feedback, "requests")));
        }

        [Fact]
        public void ADecision_IsRefusedWhenTheTeamFolderIsMissing_AndNothingIsChanged()
        {
            var feedback = Path.Combine(_root, "share", "feedback");
            var team = WriterWith(feedback, "lead@example.com");
            var applied = false;
            var r = Request(team);

            var ex = Assert.Throws<GuideWriteException>(() => GuideRequests.Approve(team, r, null, (q, d) => applied = true));

            Assert.Contains(feedback, ex.Message);
            Assert.False(applied);
            Assert.True(r.IsOpen);
            Assert.False(Directory.Exists(Path.Combine(_root, "share")));
        }

        [Fact]
        public void Feedback_IsNotWrittenToATeamFolderThatIsMissing()
        {
            var feedback = Path.Combine(_root, "share", "feedback");
            Team.Current = WriterWith(feedback);

            var problem = FeedbackLog.Record(new StyleFinding { Source = "lint", Rule = "terms", Excerpt = "x" }, "a.htm", "rejected");

            Assert.NotNull(problem);   // the path it couldn't write
            Assert.False(Directory.Exists(Path.Combine(_root, "share")));
            Directory.CreateDirectory(feedback);
            Assert.Null(FeedbackLog.Record(new StyleFinding { Source = "lint", Rule = "terms", Excerpt = "x" }, "a.htm", "rejected"));
            Assert.Single(Directory.GetFiles(feedback));
        }

        [Fact]
        public void FixChoices_DontMakeATeamGuideThatIsMissing()
        {
            var guide = Path.Combine(_root, "share", "guide");
            FixMemory.Open(guide, "p").Keep(FixKind.All.First());
            Assert.False(Directory.Exists(Path.Combine(_root, "share")));
            Directory.CreateDirectory(guide);
            FixMemory.Open(guide, "p").Keep(FixKind.All.Last());
            Assert.True(Directory.Exists(Path.Combine(guide, "FlareAI")) || Directory.GetDirectories(guide).Length > 0);
        }
    }
}

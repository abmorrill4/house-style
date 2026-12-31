using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using FlareAI.TestKit.Llm;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.Guide
{
    /// <summary>
    /// A team guide made the way the docs describe: a copy of the starter project (styleguide/) without its Google folder,
    /// in a shared folder. The defaults bundled with House Style (its Rule/Setting rows) keep applying to it.
    /// </summary>
    public class TeamGuideTests
    {
        private const string ThisPage = "google:word-list/221";
        private const string Topic = "Content/help.htm";

        private sealed class Install
        {
            public string PluginDir, Bundled, TeamGuide;
            public PluginSettings Settings = new PluginSettings();
            public StyleEngine Engine;
        }

        /// <summary>The plugin installed read-only, and a team guide copied from the starter project before the shipped defaults existed.</summary>
        private static Install Installed(FakeWorkspace ws, bool emptyCopiedDefaults = true)
        {
            var i = new Install { PluginDir = Path.Combine(ws.Root, @"Plugins\FlareAI") };
            i.Bundled = PluginSettings.BundledGuide(i.PluginDir);
            CopyTree(Repo.StyleGuide, i.Bundled, null);
            ws.MakeReadOnly(i.PluginDir);
            i.TeamGuide = Path.Combine(ws.Root, @"Share\TeamGuide");
            CopyTree(Repo.StyleGuide, i.TeamGuide, @"Content\Resources\StyleGuide\Google\");
            if (emptyCopiedDefaults)
            {
                var copied = Path.Combine(i.TeamGuide, @"Content\Resources\StyleGuide\Company\Google-overrides.htm");
                var x = new XmlDocument { PreserveWhitespace = true };
                x.Load(copied);
                foreach (XmlNode row in x.SelectNodes("//*[local-name()='tr'][*[local-name()='td']]")) row.ParentNode.RemoveChild(row);
                x.Save(copied);
            }
            i.Settings.StyleLayers = i.TeamGuide;
            // As the plugin builds it (Plugin.StyleService): the bundled guide and the writer's own changes stand in.
            var pluginDir = i.PluginDir;
            i.Engine = new StyleEngine(() => i.Settings.GuideRoots(pluginDir), i.Bundled)
            {
                Fallback = () => new PluginSettings { StyleLayers = "" }.GuideRoots(pluginDir),
                PersonalGuide = PluginSettings.UserGuidePath,
                // The copy of the team guide (#246), refreshed here as it is read rather than on the thread pool.
                CopyOf = GuideCopy.ForWriter.Find,
                GuideRead = g => GuideCopy.ForWriter.Refresh(g)
            };
            return i;
        }

        private const string Utilize = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<html><head><title>Help</title></head><body><h1>Help</h1><p>We utilize this page.</p></body></html>";

        /// <summary>Lint Project over one topic that uses a starter word (utilize, from the starter Plain language rules).</summary>
        private static List<StyleFinding> LintProject(FakeWorkspace ws, Install i, out ActionRunner runner, string topic = Utilize)
        {
            ws.WriteFile(Topic, topic);
            runner = new ActionRunner(ScriptedLlmClient.NoFindings(), PromptBuilder.For(i.Engine, ws.PathOf(Topic)), 16000, i.Engine, ws.PathOf(Topic));
            return runner.LintFiles(new[] { ws.PathOf(Topic) });
        }

        [Fact]
        public void ATeamGuideCopiedFromTheStarter_IssuesSayTheGuidesName_AndNoneSayStarterRules()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                ActionRunner runner;
                var found = LintProject(ws, i, out runner, Utilize.Replace("</p>", " Send it via e-mail, e.g. today.</p>"));   // and words only Google's guide flags
                var team = found.Where(f => f.Layer == "company").ToList();
                Assert.NotEmpty(team);
                Assert.All(team, f => Assert.Equal("TeamGuide", runner.SourceName(f)));
                Assert.DoesNotContain(found, f => runner.SourceName(f) == StyleEngine.StarterRules);
                Assert.Contains(found, f => f.Layer == "google");
                Assert.All(found.Where(f => f.Layer == "google"), f => Assert.Equal("Google", runner.SourceName(f)));
                Assert.Null(runner.GuideNotice);
                // #348: the status names the guide and counts its rules, with the folder name only.
                var status = runner.GuideStatus;
                Assert.NotNull(status);
                Assert.StartsWith("Using your team style guide TeamGuide with ", status);
                Assert.Matches(@"with \d+ rules\.$", status);
                Assert.DoesNotContain(i.TeamGuide, status);
            }
        }

        [Fact]
        public void NoTeamGuide_StarterIssuesSayStarterRules()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                i.Settings.StyleLayers = "";
                ActionRunner runner;
                var found = LintProject(ws, i, out runner);
                var starter = found.Where(f => f.Layer == "company").ToList();
                Assert.NotEmpty(starter);
                Assert.All(starter, f => Assert.Equal(StyleEngine.StarterRules, runner.SourceName(f)));
                Assert.Null(runner.GuideNotice);
                Assert.Null(runner.GuideStatus);   // Google's guide plus the writer's own changes: no team line
            }
        }

        [Fact]
        public void ATeamGuideThatGoesMissing_LintsWithTheFallback_SaysSo_AndComesBack()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                var away = i.TeamGuide + "-offline";
                Directory.Move(i.TeamGuide, away);

                ActionRunner runner;
                var found = LintProject(ws, i, out runner);
                var notice = runner.GuideNotice;
                Assert.NotNull(notice);
                Assert.StartsWith(StyleEngine.UnreadableNotice, notice);
                Assert.Contains("Can't reach " + i.TeamGuide + ".", notice);
                Assert.Contains(found, f => f.Layer == "company" && runner.SourceName(f) == StyleEngine.StarterRules);
                Assert.DoesNotContain(found, f => f.RuleId == ThisPage);   // the shipped defaults still apply
                Assert.Contains("can't be reached", File.ReadAllText(ws.DiagLog));
                var missing = runner.GuideStatus;
                Assert.NotNull(missing);
                Assert.Contains("Can't reach TeamGuide.", missing);
                Assert.DoesNotContain(i.TeamGuide, missing);   // the folder name, not the path

                Directory.Move(away, i.TeamGuide);
                found = runner.LintFiles(new[] { ws.PathOf(Topic) });
                Assert.Null(runner.GuideNotice);
                Assert.Contains("TeamGuide", runner.GuideStatus);
                Assert.Contains("rules", runner.GuideStatus);
                Assert.Contains(found, f => f.Layer == "company");
                Assert.DoesNotContain(found, f => runner.SourceName(f) == StyleEngine.StarterRules);
            }
        }

        [Fact]
        public void AnEmptyTeamGuide_SaysSoAfterLint()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                var empty = Path.Combine(ws.Root, @"Share\EmptyGuide");
                Directory.CreateDirectory(Path.Combine(empty, @"Content\Resources\StyleGuide"));
                File.WriteAllText(Path.Combine(empty, "Guide.flprj"), "<CatapultProject />");
                i.Settings.StyleLayers = empty;
                ActionRunner runner;
                var found = LintProject(ws, i, out runner);
                Assert.Equal(StyleEngine.EmptyNotice + " The folder is " + empty + ".", runner.GuideNotice);
                Assert.Contains("no rules yet", runner.GuideStatus);
                Assert.Contains("EmptyGuide", runner.GuideStatus);
                Assert.DoesNotContain(found, f => f.Layer == "company");
            }
        }

        [Fact]
        public void LintProjectRuleRows_SayStarterRules_ForAStarterRule()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                i.Settings.StyleLayers = "";
                ActionRunner runner;
                var found = LintProject(ws, i, out runner);
                var rows = RuleBacklog.Group(found, runner.RuleFor, ws.PathOf(Topic), runner.SourceName);
                Assert.Contains(rows, r => r.Title.StartsWith(StyleEngine.StarterRules + " · "));
                Assert.DoesNotContain(rows, r => r.Title.StartsWith("My style guide"));
            }
        }

        [Fact]
        public void AnAiFindingCitingAStarterRule_SaysAiStarterRules()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                i.Settings.StyleLayers = "";
                ActionRunner runner;
                var starter = LintProject(ws, i, out runner).First(f => f.Layer == "company" && f.RuleId != null);
                var ai = new StyleFinding { Source = "ai", Layer = "ai", Rule = "ai", RuleId = starter.RuleId, RuleLayer = "company" };
                Assert.Equal(StyleEngine.StarterRules, runner.SourceName(ai));
                Assert.Equal("AI", runner.SourceName(new StyleFinding { Source = "ai", Layer = "ai", Rule = "clarity" }));
            }
        }

        // ---- #246: an offline team guide lints with its last copy ------------------------------------------------

        /// <summary>A rule only the team's guide has (not in the starter rules), so it fires only from the team guide or its copy.</summary>
        private static void AddTeamWord(Install i)
        {
            File.WriteAllText(Path.Combine(i.TeamGuide, @"Content\Resources\StyleGuide\Company\Team-words.htm"),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<html><head><title>Team words</title></head><body><h1>Team words</h1>" +
                "<table><tr><th>Avoid</th><th>Use</th><th>Example</th></tr><tr><td>frobnicate</td><td>adjust</td><td>We frobnicate the limit.</td></tr></table></body></html>");
        }

        private static bool IsTeamWord(StyleFinding f) { return f.Layer == "company" && f.Replacement == "adjust"; }

        private const string Frobnicate = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<html><head><title>Help</title></head><body><h1>Help</h1><p>We frobnicate this page. We utilize it.</p></body></html>";

        [Fact]
        public void ATeamGuideThatGoesOffline_LintsWithTheLastCopy_AndSaysItsDate()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                AddTeamWord(i);
                ws.WriteFile(Topic, Frobnicate);
                var runner = new ActionRunner(ScriptedLlmClient.NoFindings(), PromptBuilder.For(i.Engine, ws.PathOf(Topic)), 16000, i.Engine, ws.PathOf(Topic));
                Assert.Contains(runner.LintFiles(new[] { ws.PathOf(Topic) }), IsTeamWord);
                var copy = GuideCopy.ForWriter.Find(i.TeamGuide);
                Assert.NotNull(copy);

                var away = i.TeamGuide + "-offline";
                Directory.Move(i.TeamGuide, away);
                var found = runner.LintFiles(new[] { ws.PathOf(Topic) });
                var team = found.Where(f => f.Layer == "company").ToList();
                Assert.Contains(team, IsTeamWord);   // the team-only rule still fires
                Assert.All(team, f => Assert.Equal("TeamGuide", runner.SourceName(f)));
                Assert.DoesNotContain(found, f => runner.SourceName(f) == StyleEngine.StarterRules);
                Assert.DoesNotContain(found, f => f.RuleId == ThisPage);   // the shipped defaults still apply
                Assert.Equal(string.Format(StyleEngine.CopyNotice, i.TeamGuide, StyleEngine.CopyDate(copy.CopiedUtc, DateTime.Now)), runner.GuideNotice);
                Assert.False(Directory.Exists(i.TeamGuide));   // linting never recreates the folder

                // Back online: the real guide, no notice.
                Directory.Move(away, i.TeamGuide);
                runner.LintFiles(new[] { ws.PathOf(Topic) });
                Assert.Null(runner.GuideNotice);
            }
        }

        [Fact]
        public void NoCopyYet_FallsBackAsBefore()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                AddTeamWord(i);
                Directory.Move(i.TeamGuide, i.TeamGuide + "-offline");
                ActionRunner runner;
                ws.WriteFile(Topic, Frobnicate);
                runner = new ActionRunner(ScriptedLlmClient.NoFindings(), PromptBuilder.For(i.Engine, ws.PathOf(Topic)), 16000, i.Engine, ws.PathOf(Topic));
                var found = runner.LintFiles(new[] { ws.PathOf(Topic) });
                Assert.StartsWith(StyleEngine.UnreadableNotice, runner.GuideNotice);
                Assert.DoesNotContain(found, IsTeamWord);
                Assert.Contains(found, f => runner.SourceName(f) == StyleEngine.StarterRules);
            }
        }

        [Fact]
        public void PermissionDenied_DoesNotUseTheCopy()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                Assert.True(GuideCopy.ForWriter.Refresh(i.TeamGuide));
                ws.MakeUnreadable(i.TeamGuide);
                ws.WriteFile(Topic, Frobnicate);
                var runner = new ActionRunner(ScriptedLlmClient.NoFindings(), PromptBuilder.For(i.Engine, ws.PathOf(Topic)), 16000, i.Engine, ws.PathOf(Topic));
                var found = runner.LintFiles(new[] { ws.PathOf(Topic) });
                Assert.StartsWith(StyleEngine.UnreadableNotice, runner.GuideNotice);
                Assert.Contains("permission", runner.GuideNotice);
                Assert.Contains(found, f => runner.SourceName(f) == StyleEngine.StarterRules);
                ws.ClearReadOnly();
            }
        }
        private static void CopyTree(string from, string to, string skipRel)
        {
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = f.Substring(from.Length + 1);
                if (skipRel != null && rel.StartsWith(skipRel, StringComparison.OrdinalIgnoreCase)) continue;
                var dest = Path.Combine(to, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(f, dest);
            }
        }

        private static List<StyleFinding> Check(FakeWorkspace ws, Install i)
        {
            ws.WriteFile(Topic, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head><title>Help</title></head>" +
                                "<body><h1>Help</h1><p>Read this page for details.</p></body></html>");
            var doc = ws.Open(Topic);
            var runner = new ActionRunner(ScriptedLlmClient.NoFindings(), PromptBuilder.For(i.Engine, doc.SourcePath), 16000, i.Engine, doc.SourcePath) { VariableValue = doc.VariableValue };
            return runner.CheckStyle(doc);
        }

        [Fact]
        public void ATeamGuideCopiedFromTheStarter_GetsTheShippedDefaults()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                Assert.True(i.Settings.HasTeamGuide(i.PluginDir));

                Assert.DoesNotContain(Check(ws, i), f => f.RuleId == ThisPage);
                Assert.True(i.Engine.IsOff(null, ThisPage));
                // The catalogue says where the change comes from: House Style's defaults, not the team.
                var rule = RuleCatalog.Build(i.Engine.Compose(null)).Find(ThisPage);
                Assert.Equal(RuleState.Off, rule.State);
                Assert.True(rule.Change.IsDefault);
                // Validate doesn't charge the team's owner with the shipped rows.
                Assert.DoesNotContain(i.Engine.Validate(null).Issues, x => x.Layer == StyleEngine.DefaultsLayer);
            }
        }

        [Fact]
        public void ATeamGuideCopiedWithTheDefaults_StillWorks_AndItsOwnRowWins()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws, emptyCopiedDefaults: false);
                Assert.DoesNotContain(Check(ws, i), f => f.RuleId == ThisPage);

                // The team turns the default back on: its row is later than the defaults, so it wins.
                GuideOverrides.Set(i.TeamGuide, ThisPage, "on", "We want it.", "owner@example.com", new DateTime(2026, 10, 1));
                Assert.Contains(Check(ws, i), f => f.RuleId == ThisPage);
            }
        }

        [Fact]
        public void AnUnreadableTeamGuide_ChecksWithTheBundledGuide_AndSaysWhichFolderAndWhy()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                ws.MakeUnreadable(i.TeamGuide);
                ws.WriteFile(Topic, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<html><head><title>Help</title></head><body><h1>Help</h1><p>Utilize this page.</p></body></html>");
                var runner = new ActionRunner(ScriptedLlmClient.NoFindings(), PromptBuilder.For(i.Engine, ws.PathOf(Topic)), 16000, i.Engine, ws.PathOf(Topic));

                // The project check runs (it used to fail with "Access to the path … is denied")…
                var found = runner.LintFiles(new[] { ws.PathOf(Topic) });

                // …with Google's guide and the bundled defaults, and says plainly which folder couldn't be read and why.
                Assert.NotEmpty(found);
                Assert.DoesNotContain(found, f => f.RuleId == ThisPage);
                var notice = runner.GuideNotice;
                Assert.NotNull(notice);
                Assert.StartsWith(StyleEngine.UnreadableNotice, notice);
                Assert.Contains("Google's guide, the starter rules and your own changes", notice);
                Assert.Contains(i.TeamGuide, notice);
                Assert.Contains("permission", notice);
                Assert.Contains("can't be read", File.ReadAllText(ws.DiagLog));

                // Access comes back: the next check uses the team guide again, with no notice.
                ws.ClearReadOnly();
                Assert.Null(runner.GuideNotice);
            }
        }

        [Fact]
        public void TheGuideFolderCheck_RefusesAFolderWithGooglesGuide_AndNamesAnUnreadableOne()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = Installed(ws);
                var bundled = FlareAI.Core.Settings.GuideFolderCheck.Check(i.Bundled, "pat@example.com");
                Assert.False(bundled.Ok);
                Assert.Contains("loaded twice", bundled.Message);
                Assert.True(FlareAI.Core.Settings.GuideFolderCheck.HasGoogleLayer(i.Bundled));
                Assert.False(FlareAI.Core.Settings.GuideFolderCheck.HasGoogleLayer(i.TeamGuide));
                Assert.True(FlareAI.Core.Settings.GuideFolderCheck.Check(i.TeamGuide, "pat@example.com").Ok);

                ws.MakeUnreadable(i.TeamGuide);
                var r = FlareAI.Core.Settings.GuideFolderCheck.Check(i.TeamGuide, "pat@example.com");
                Assert.False(r.Ok);
                Assert.Contains(i.TeamGuide, r.Message);
                Assert.Contains("permission", r.Message);
            }
        }

        [Fact]
        public void APersonalGuidesOwnOverridesTopic_DoesNotHideTheBundledDefaultRows()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var i = new Install { PluginDir = Path.Combine(ws.Root, @"Plugins\FlareAI") };
                i.Bundled = PluginSettings.BundledGuide(i.PluginDir);
                CopyTree(Repo.StyleGuide, i.Bundled, null);
                ws.MakeReadOnly(i.PluginDir);
                // The writer's own guide has a topic at the bundled overrides topic's path, with a row for another rule.
                var mine = PluginSettings.UserGuidePath;
                GuideSeed.Ensure(i.Bundled, mine);
                var topic = Path.Combine(mine, @"Content\Resources\StyleGuide\Company\Google-overrides.htm");
                Directory.CreateDirectory(Path.GetDirectoryName(topic));
                File.Copy(Path.Combine(i.Bundled, @"Content\Resources\StyleGuide\Company\Google-overrides.htm"), topic);
                File.SetAttributes(topic, FileAttributes.Normal);
                var x = new XmlDocument { PreserveWhitespace = true };
                x.Load(topic);
                foreach (XmlNode row in x.SelectNodes("//*[local-name()='tr'][*[local-name()='td']]")) row.ParentNode.RemoveChild(row);
                x.Save(topic);
                GuideOverrides.Set(mine, ThisPage, "off", "We say utilize.", "pat@example.com", new DateTime(2026, 9, 1));
                i.Engine = new StyleEngine(() => i.Settings.GuideRoots(i.PluginDir), i.Bundled);

                Assert.DoesNotContain(Check(ws, i), f => f.RuleId == ThisPage);
                Assert.True(i.Engine.IsOff(null, ThisPage));
            }
        }
    }
}

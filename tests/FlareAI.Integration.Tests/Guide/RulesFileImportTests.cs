using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.Guide
{
    /// <summary>
    /// An owner brings in a filled rules template with AI off: no model and no key anywhere in the path. The rules the guide
    /// already has are left out, the rest are written into the team's guide, and they work in lint.
    /// </summary>
    public class RulesFileImportTests
    {
        private const string Lead = "lead@example.com";

        [Fact]
        public void FilledTemplate_BecomesRulesInTheGuide_WithNoAi()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var guide = Files.TeamGuide(ws.Root);
                var style = new StyleEngine(new[] { guide }, Repo.StyleGuide);
                var team = Team.Load(guide, null, Lead);
                var file = Path.Combine(ws.Root, "rules.xlsx");
                File.WriteAllBytes(file, RulesTemplate.Workbook(
                    "Type,Don't write,Write instead,Guideline,Level,Reason,Bad example,Good example,Source sentence\n" +
                    "Word,frobnicate,adjust,,Error,Plain words.,We frobnicate the limit.,We adjust the limit.,\n" +
                    "Word,utilize,use,,Warning,,Utilize it.,Use it.,\n" +
                    "Term,,DispatchHub,,Warning,Product name.,Open Dispatchhub.,Open DispatchHub.,\n" +
                    "Term,e-mail box,mailbox,,Warning,,Open the e-mail box.,Open the mailbox.,\n" +
                    "Guideline,,,Name the ticket queue before the ticket.,Warning,,Close ticket 4.,In the billing queue close ticket 4.,\n" +
                    "Pattern,\\bQ\\d{4}\\b,,,Warning,Write the quarter in words.,Due in Q2026.,Due this quarter.,\n",
                    "Instructions"));

                var result = RulesFile.TryRead(file);
                RulesFile.LeaveOutKnown(result, style, null);

                Assert.DoesNotContain(result.Rules, c => c.Avoid == "utilize");                  // Google or the starter rules have it
                Assert.Contains(result.Notes, n => n.StartsWith("Row 3 was skipped.") && n.Contains("utilize"));
                Assert.Equal(5, result.Rules.Count);

                int added;
                var topic = GuideBuilder.AddToGuide(team, result.Rules, out added);
                Assert.Equal(5, added);
                style.AssignKeys();

                Assert.DoesNotContain(style.Validate(null).Issues, i => i.Level == "error" && i.File != null && i.File.EndsWith(GuideBuilder.ContentTopic));
                var rules = style.Rules(null).Where(r => r.Source != null && r.Source.EndsWith(GuideBuilder.ContentTopic)).ToList();
                Assert.Contains(rules, r => !r.IsLint && r.Text == "Name the ticket queue before the ticket.");
                var hits = style.Lint(new List<string> { "We frobnicate it in Dispatchhub and dispatchhub before Q2026.", "E-mail box settings are in DispatchHub." }, null, null);
                Assert.Contains(hits, h => h.Match == "frobnicate" && h.Replacement == "adjust" && h.Severity == "error");
                Assert.Contains(hits, h => h.Match == "Dispatchhub" && h.Replacement == "DispatchHub");
                Assert.Contains(hits, h => h.Match == "dispatchhub");
                Assert.Contains(hits, h => h.Match == "Q2026");
                Assert.Contains(hits, h => h.Index == 1 && h.Match == "E-mail box");             // still found at the start of a sentence
                Assert.DoesNotContain(hits, h => h.Match == "DispatchHub");                       // the term as written is never flagged

                // A second import of the same file adds nothing: every rule is in the guide now.
                var again = RulesFile.TryRead(file);
                RulesFile.LeaveOutKnown(again, new StyleEngine(new[] { guide }, Repo.StyleGuide), null);
                Assert.Empty(again.Rules);
                Assert.True(File.Exists(topic));
            }
        }

        private static RulesFileResult Against(StyleEngine style, params string[] rows)
        {
            var result = RulesFile.TryReadText("Type,Don't write,Write instead\n" + string.Join("\n", rows) + "\n");
            RulesFile.LeaveOutKnown(result, style, null);
            return result;
        }

        [Fact]
        public void ARowThatDisagreesWithGoogle_IsKept_AndTheTeamsReplacementIsUsed()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var none = Directory.CreateDirectory(Path.Combine(ws.Root, "no-rules")).FullName;
                var guide = Files.TeamGuide(ws.Root, none);
                var style = new StyleEngine(new[] { guide }, Repo.StyleGuide);
                var google = style.Lint(new List<string> { ", utilize" }, null, null).Single();
                Assert.Equal("use", google.Replacement);

                Assert.Empty(Against(style, "Word,utilize,use").Rules);          // the same replacement is already covered
                Assert.Empty(Against(style, "Word,utilize,").Rules);             // and so is a row that gives none

                var result = Against(style, "Word,utilize,apply");
                var rule = result.Rules.Single();
                Assert.Equal("Google suggests \"use\". Your rule will be used instead.", rule.GuideNote);
                Assert.DoesNotContain(result.Notes, n => n.Contains("skipped"));

                int added;
                GuideBuilder.AddToGuide(Team.Load(guide, null, Lead), result.Rules, out added);
                var fresh = new StyleEngine(new[] { guide }, Repo.StyleGuide);
                Assert.Equal("apply", fresh.Lint(new List<string> { ", utilize" }, null, null).Single().Replacement);

                // Now it's the team's own rule, so the same words are a repeat whatever they suggest.
                var again = Against(fresh, "Word,utilize,employ");
                Assert.Empty(again.Rules);
                Assert.Contains(again.Notes, n => n == "Row 2 was skipped. Your guide already flags \"utilize\" and suggests \"apply\".");
            }
        }

        [Fact]
        public void ARuleTheAiRead_IsComparedTheSameWay()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var none = Directory.CreateDirectory(Path.Combine(ws.Root, "no-rules")).FullName;
                var style = new StyleEngine(new[] { Files.TeamGuide(ws.Root, none) }, Repo.StyleGuide);
                var same = new RuleCandidate { Avoid = "utilize", Use = "use" };
                var other = new RuleCandidate { Avoid = "utilize", Use = "apply" };

                var covered = RulesFile.CoveredRows(new[] { same, other }, style, null);

                Assert.Equal(new[] { same }, covered.Keys.ToArray());
                Assert.Null(same.GuideNote);
                Assert.Equal("Google suggests \"use\". Your rule will be used instead.", other.GuideNote);
            }
        }

        [Fact]
        public void AnImportedRule_IsSavedWithItsLevelReasonAndExamples()
        {
            var r = RulesFile.TryReadText("Type,Don't write,Write instead,Guideline,Level,Reason,Bad example,Good example\n" +
                                          "Word,utilize,use,,Error,Plain words.,We utilize it.,We use it.\n" +
                                          "Guideline,,,Write in the second person.,Suggestion,It reads as help.,The user saves.,You save.\n");
            using (var ws = FakeWorkspace.Empty())
            {
                var topic = Path.Combine(ws.Root, "From-our-content.htm");
                GuideBuilder.Write(topic, r.Rules, "From our content");
                var text = File.ReadAllText(topic);
                foreach (var kept in new[] { "Plain words.", "We use it.", "level-suggestion", "Why: It reads as help.", "Good: You save." })
                    Assert.Contains(kept, text);
            }
        }

        [Fact]
        public void ARequestWithABadPattern_WritesNothing()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var topic = Path.Combine(ws.Root, "From-our-content.htm");
                var bad = new RuleCandidate { Form = "pattern", Avoid = "(unclosed", Use = "" };
                Assert.Throws<System.ArgumentException>(() => GuideBuilder.Write(topic, new[] { bad }, "From our content"));
                Assert.False(File.Exists(topic));
            }
        }
    }
}

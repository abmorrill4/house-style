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

        [Fact]
        public void ARequestWithABadPattern_WritesNothing()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var topic = Path.Combine(ws.Root, "From-our-content.htm");
                var bad = new RuleCandidate { Form = "pattern", Avoid = "(unclosed", Use = "" };
                Assert.Throws<System.InvalidOperationException>(() => GuideBuilder.Write(topic, new[] { bad }, "From our content"));
                Assert.False(File.Exists(topic));
            }
        }
    }
}

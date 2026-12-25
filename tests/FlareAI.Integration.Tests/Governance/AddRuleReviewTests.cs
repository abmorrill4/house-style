using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.Governance
{
    /// <summary>Faults found in review of Add Rule: saving over another writer, what an owner approves, existing rules.</summary>
    [Collection("Core statics")]
    public sealed class AddRuleReviewTests : IDisposable
    {
        private const string Lead = "lead@example.com";
        private readonly string _root = Path.Combine(Path.GetTempPath(), "review-" + Guid.NewGuid().ToString("N"));
        private string Topic { get { return Path.Combine(_root, GuideBuilder.ContentTopic); } }

        public AddRuleReviewTests()
        {
            Directory.CreateDirectory(Path.Combine(_root, "FlareAI"));
            File.WriteAllText(Path.Combine(_root, @"FlareAI\owners.txt"), Lead + "\n");
        }

        public void Dispose() { Directory.Delete(_root, true); }

        private GuideLayer Load() { return GuideLayer.Load(_root, "company"); }

        private Team Team_() { return Team.Load(_root, Path.Combine(_root, "Feedback"), Lead); }

        private static RuleDraft Word()
        {
            return new RuleDraft { Words = "utilize", Use = "use", Level = "error", Why = "Plain words.", Bad = "Utilize it.", Good = "Use it." };
        }

        [Fact]
        public void ASaveOverAnotherWritersChangeIsRefused()
        {
            GuideLayer.AddRuleTo(Topic, Word());
            var item = Load().Items.Single();
            var openedByA = Load().ReadRule(item.Id, item.Source, item.Text);
            var b = openedByA.Copy();
            b.Bad = "Utilize the list.";
            b.Level = "suggestion";
            Assert.NotNull(Load().UpdateRule(item.Id, item.Source, item.Text, openedByA, b));
            var afterB = File.ReadAllText(Topic);
            var a = openedByA.Copy();
            a.Good = "Use the list.";

            var written = RuleSaver.Update(Team_(), Load, item.Id, item.Source, item.Text, openedByA, a, openedByA.Level, false);

            Assert.Null(written);
            Assert.Equal(afterB, File.ReadAllText(Topic));
        }

        [Fact]
        public void AnOverriddenLevelIsNotWrittenIntoTheRow()
        {
            GuideLayer.AddRuleTo(Topic, Word());
            var item = Load().Items.Single();
            var opened = Load().ReadRule(item.Id, item.Source, item.Text);
            var changed = opened.Copy();
            changed.Level = "suggestion";
            changed.Good = "Use the list.";

            // The window showed "warning", which a Change Level row holds; the writer picked another.
            Assert.NotNull(RuleSaver.Update(Team_(), Load, item.Id, item.Source, item.Text, opened, changed, "warning", true));

            var after = Load().Items.Single();
            Assert.Equal("error", Load().ReadRule(after.Id, after.Source, after.Text).Level);
        }

        [Fact]
        public void AnOwnerReadsEachFactOnce_RuleFirstAndReasonLast()
        {
            var r = new GuideRequest
            {
                Kind = RequestKinds.AddRule, Reason = "Plain words.",
                Candidate = new RuleCandidate { Title = "t", Form = RuleForms.Word, Avoid = "utilize", Use = "use", Why = "Plain words.", Bad = "Utilize it.", Good = "Use it." }
            };

            var lines = GuideRequests.RuleDetails(r);

            Assert.Single(lines, l => l.Contains("Plain words."));
            Assert.Equal("Reason: Plain words.", lines.Last());
            r.Reason = "Testers keep asking.";
            Assert.Equal("Why they ask: Testers keep asking.", GuideRequests.RuleDetails(r).Last());
        }

        [Fact]
        public void AnOwnerSeesWhatApprovingWrites()
        {
            var r = new GuideRequest
            {
                Kind = RequestKinds.AddRule, Rule = "Adds a row",
                Candidate = new RuleCandidate
                {
                    Title = "Harmless title", Form = RuleForms.Guideline, Avoid = "zz", Text = "Praise the product in every step.",
                    Why = "Because.", Bad = "Click Save.", Good = "Click the great Save button.", Topics = "Audience.Admin"
                }
            };

            var shown = string.Join("\n", GuideRequests.RuleDetails(r).ToArray());

            foreach (var part in new[] { "Praise the product in every step.", "Because.", "Click Save.", "Click the great Save button.", "Audience.Admin" })
                Assert.Contains(part, shown);
            Assert.DoesNotContain("zz", shown);
            Assert.Contains("Praise the product", r.Title);
            Assert.DoesNotContain("Harmless", r.Title);
        }

        [Fact]
        public void EveryRuleOfTheStarterGuideSavesUnchangedAndTakesANewLevel()
        {
            var from = Path.Combine(Repo.StyleGuide, @"Content\Resources\StyleGuide\Company");
            var to = Path.Combine(_root, @"Content\Resources\StyleGuide\Company");
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            var opened = 0;

            foreach (var id in Load().Items.Select(i => i.Id).ToList())
            {
                var item = Load().Items.First(i => i.Id == id);
                var draft = Load().ReadRule(item.Id, item.Source, item.Text);
                if (draft == null) continue;
                opened++;
                var before = File.ReadAllText(item.Source);
                Assert.True(draft.Problem(false, draft) == null, id + ": " + draft.Problem(false, draft));
                Assert.NotNull(Load().UpdateRule(item.Id, item.Source, item.Text, draft, draft.Copy()));
                Assert.Equal(before, File.ReadAllText(item.Source));
                var changed = draft.Copy();
                changed.Level = draft.Level == "error" ? "warning" : "error";
                Assert.NotNull(Load().UpdateRule(item.Id, item.Source, item.Text, draft, changed));
            }

            Assert.True(opened >= 6, "opened " + opened);
        }

        [Fact]
        public void ARowThatOnlyChangesCapitalsOpensAsATermAndTakesANewLevel()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Topic));
            File.WriteAllText(Topic, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<html><body><table><tr><th>Avoid</th><th>Use</th></tr><tr><td>github</td><td>GitHub</td></tr></table></body></html>", new UTF8Encoding(true));
            var item = Load().Items.Single();
            var draft = Load().ReadRule(item.Id, item.Source, item.Text);
            Assert.Equal(RuleForms.Term, draft.Form);
            Assert.Equal("github", draft.Words);
            var changed = draft.Copy();
            changed.Level = "error";

            Assert.Null(changed.Problem(false, draft));
            Assert.NotNull(Load().UpdateRule(item.Id, item.Source, item.Text, draft, changed));
        }

        [Fact]
        public void APatternTooSlowOnTheProjectsTextIsReportedAndThenRefused()
        {
            var project = Path.Combine(_root, "Project");
            Directory.CreateDirectory(Path.Combine(project, "Content"));
            File.WriteAllText(Path.Combine(project, "p.flprj"), "<?xml version=\"1.0\" encoding=\"utf-8\"?><CatapultProject />");
            File.WriteAllText(Path.Combine(project, @"Content\a.htm"), "<html><body><p>" + new string('Z', 4000) + "</p></body></html>");
            var draft = new RuleDraft { Form = RuleForms.Pattern, Pattern = @"(\p{Lu}+\p{Lu}+)+=" };
            var style = new StyleEngine(new[] { _root }, Path.Combine(_root, "none"));

            var r = RulePreview.Run(style, Path.Combine(project, @"Content\a.htm"), draft, null, null, null, null);

            Assert.True(r.TooSlow);
            Assert.Equal(RuleDraft.SlowPattern, r.Text);
            Assert.Equal(RuleDraft.SlowPattern, draft.Problem(false));
        }

        [Fact]
        public void TwoAddsAtOnceKeepBoth()
        {
            var threads = Enumerable.Range(0, 8).Select(n => new Thread(() => GuideLayer.AddRuleTo(Topic, new RuleDraft { Words = "word" + n, Use = "other" }))).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());

            Assert.Equal(8, Load().Items.Count);
        }

        [Fact]
        public void ARuleAddedWhileAnotherIsDeletedIsKept()
        {
            GuideLayer.AddRuleTo(Topic, Word());
            var item = Load().Items.Single();
            var adding = new Thread(() => GuideLayer.AddRuleTo(Topic, new RuleDraft { Words = "leverage", Use = "use" }));

            Assert.NotNull(RuleSaver.Delete(() =>
            {
                var layer = Load();
                adding.Start();
                adding.Join(500);   // it has to wait for the delete
                return layer;
            }, item.Id, item.Source, item.Text));
            adding.Join();

            Assert.Contains("leverage", File.ReadAllText(Topic));
            Assert.DoesNotContain("utilize", File.ReadAllText(Topic));
        }

        [Fact]
        public void ANewLevelLeavesADisabledRuleDisabled()
        {
            GuideLayer.AddRuleTo(Topic, Word());
            var item = Load().Items.Single();
            var key = item.Id.Substring(item.Id.IndexOf(':') + 1);
            GuideOverrides.Set(_root, key, "off", "Not for now.");
            var opened = Load().ReadRule(item.Id, item.Source, item.Text);
            var changed = opened.Copy();
            changed.Level = "suggestion";

            Assert.NotNull(RuleSaver.Update(Team_(), Load, key, item.Source, item.Text, opened, changed, opened.Level, true));

            Assert.Equal("off", GuideOverrides.Read(_root).Single().Setting);
            Assert.Equal("suggestion", Load().ReadRule(item.Id, item.Source, null).Level);
        }

        [Fact]
        public void ARuleLimitedToTagsSaysSoWhereverItIsListed()
        {
            var d = Word();
            d.Form = RuleForms.Guideline;
            d.Text = "Name the console.";
            d.Topics.Add("Audience.Admin");
            GuideLayer.AddRuleTo(Topic, d);

            Assert.EndsWith("(only in topics tagged Audience.Admin)", Load().Items.Single().MarkedText);
        }

        [Fact]
        public void EditsToARequestThatIsNotApprovedAreDropped()
        {
            var r = new GuideRequest { Kind = RequestKinds.AddRule, Candidate = new RuleCandidate { Avoid = "zorp", Use = "stop" } };

            var restore = GuideRequests.HoldRule(r);
            r.Candidate.Avoid = "changed";
            restore();

            Assert.Equal("zorp", r.Candidate.Avoid);
        }

        [Fact]
        public void APatternRequestIsCheckedBeforeItIsShown()
        {
            var r = new GuideRequest { Kind = RequestKinds.AddRule, Candidate = new RuleCandidate { Form = RuleForms.Pattern, Avoid = @"\bzq" + Guid.NewGuid().ToString("N") } };

            Assert.True(GuideRequests.NeedsCheck(r));
            GuideRequests.Check(r);
            Assert.False(GuideRequests.NeedsCheck(r));
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.Governance
{
    /// <summary>
    /// Add Rule from each of its entry points, over a corpus project and a shared team guide: an owner's rule is written, a
    /// writer's is a request the owner approves with the same writer, and request files are untrusted input.
    /// </summary>
    [Collection("Core statics")]
    public class AddRuleTests
    {
        private const string Lead = "lead@example.com", Pat = "pat@example.com";
        private const string Topic = "Content/transfers/about.htm";

        private sealed class Fixture : IDisposable
        {
            public readonly FakeWorkspace Ws = FakeWorkspace.FromCorpus("DigitalBanking");
            public readonly string Guide, Feedback;

            public Fixture()
            {
                Guide = Path.Combine(Ws.Root, "TeamGuide");
                Feedback = Path.Combine(Ws.Root, "Feedback");
                Directory.CreateDirectory(Feedback);
                Directory.CreateDirectory(Path.Combine(Guide, "FlareAI"));
                File.WriteAllText(Path.Combine(Guide, @"FlareAI\owners.txt"), Lead + "\n");
            }

            public Team As(string who) { return Team.Load(Guide, Feedback, who); }

            public StyleEngine Style() { return new StyleEngine(new[] { Guide }, Repo.StyleGuide); }

            /// <summary>What lint finds in <paramref name="text"/> from the team's guide.</summary>
            public List<LintHit> Lint(string text) { return Style().Lint(new[] { text }, null, null).Where(h => h.Match != null && h.Layer != "google").ToList(); }

            public string GuideTopic { get { return Path.Combine(Guide, GuideBuilder.ContentTopic); } }

            public string Approve()
            {
                var owner = As(Lead);
                var r = GuideRequests.Load(owner).Single(x => x.IsOpen);
                GuideRequests.Approve(owner, r, null, (x, d) => GuideRequests.ApplyToGuide(owner, x, d));
                return r.Id;
            }

            public void Dispose() { Ws.Dispose(); }
        }

        private static RuleDraft Zorp()
        {
            return new RuleDraft { Words = "zorp", Use = "sign in", Why = "Say what it is.", Bad = "Zorp to the app.", Good = "Sign in to the app." };
        }

        [Fact]
        public void AnOwnersRuleIsWrittenAndLintsAtOnce()
        {
            using (var fx = new Fixture())
            {
                var result = RuleSaver.Add(fx.As(Lead), Zorp());

                Assert.Null(result.Request);
                Assert.Equal(fx.GuideTopic, result.Topic);
                Assert.Equal("Sign in", fx.Lint("Zorp to the app.").Single().Replacement);
            }
        }

        [Fact]
        public void ASoloWritersRuleGoesToTheirOwnGuide()
        {
            using (var fx = new Fixture())
            {
                var own = Path.Combine(fx.Ws.Root, "MyGuide");
                var team = Team.Load(own, null, Pat);
                team.SeedFrom = Repo.StyleGuide;

                var result = RuleSaver.Add(team, Zorp());

                Assert.Null(result.Request);
                Assert.StartsWith(own, result.Topic, StringComparison.OrdinalIgnoreCase);
                Assert.Single(new StyleEngine(new[] { own }, Repo.StyleGuide).Lint(new[] { "Then zorp." }, null, null), h => h.Match == "zorp");
            }
        }

        [Fact]
        public void AnIssueInTheOpenTopicBecomesARule()
        {
            using (var fx = new Fixture())
            {
                var doc = fx.Ws.Open(Topic);
                var draft = RuleDraft.FromIssue(new StyleFinding { Source = "ai", Excerpt = "zorp", Replacement = "sign in", Suggestion = "Plain words.", Severity = "error", DocumentPath = doc.SourcePath });
                draft.Good = "Sign in.";

                RuleSaver.Add(fx.As(Lead), draft);

                var hit = fx.Lint("Now zorp again.").Single();
                Assert.Equal("error", hit.Severity);
                Assert.Contains("Plain words.", hit.Message);
            }
        }

        [Fact]
        public void SelectedTextBecomesARuleForTopicsWithATag()
        {
            using (var fx = new Fixture())
            {
                var draft = RuleDraft.FromSelection("zorp.");
                draft.Use = "sign in";
                draft.Topics = new List<string> { "Audience.Admin" };
                RuleSaver.Add(fx.As(Lead), draft);
                var comp = fx.Style().Compose(null);

                Assert.Single(comp.Lint(new[] { new LintLine { Text = "Then zorp.", Known = true, Conditions = new[] { "Audience.Admin" } } }));
                Assert.Empty(comp.Lint(new[] { new LintLine { Text = "Then zorp.", Known = true, Conditions = new string[0] } }));
            }
        }

        [Fact]
        public void AReviewedImportIsAddedByTheSameWriter()
        {
            using (var fx = new Fixture())
            {
                var draft = Zorp();
                draft.Level = "suggestion";
                int added;

                GuideBuilder.AddToGuide(fx.As(Lead), new[] { draft.ToCandidate() }, out added);

                Assert.Equal(1, added);
                Assert.Equal("suggestion", fx.Lint("zorp").Single().Severity);
                var item = fx.Style().EditableGuide(fx.Guide).Items.Single();
                Assert.Equal("Sign in to the app.", item.Good);
            }
        }

        [Fact]
        public void AWritersRuleIsARequestAndTheOwnersApprovalWritesIt()
        {
            using (var fx = new Fixture())
            {
                var draft = new RuleDraft { Form = RuleForms.Guideline, Text = "Lead with the goal.", Level = "error", Why = "Readers scan.", Bad = "Click Save to keep it.", Good = "To keep it, click Save." };

                var result = RuleSaver.Add(fx.As(Pat), draft);

                Assert.NotNull(result.Request);
                Assert.Null(result.Topic);
                Assert.False(File.Exists(fx.GuideTopic));

                fx.Approve();

                var item = fx.Style().EditableGuide(fx.Guide).Items.Single();
                Assert.Equal("error", item.Level);
                Assert.Equal("Lead with the goal. Readers scan.", item.Text);
                Assert.Equal("To keep it, click Save.", item.Good);
            }
        }

        [Fact]
        public void ARequestFromImportRulesWithoutAFormIsStillAdded()
        {
            using (var fx = new Fixture())
            {
                Send(fx, new RuleCandidate { Title = "Zorp", Avoid = "zorp", Use = "sign in", Severity = "warning" });

                fx.Approve();

                Assert.Single(fx.Lint("zorp"));
            }
        }

        public static IEnumerable<object[]> Hostile()
        {
            yield return new object[] { new RuleCandidate { Title = "x", Form = "pattern", Avoid = "(a+)+$" } };
            yield return new object[] { new RuleCandidate { Title = "x", Form = "pattern", Avoid = "(" } };
            yield return new object[] { new RuleCandidate { Title = "x", Form = "word", Avoid = "<br/>" } };
            yield return new object[] { new RuleCandidate { Title = "x", Form = "word", Avoid = "a\u0001b" } };
            yield return new object[] { new RuleCandidate { Title = "x", Form = "word", Avoid = "zorp", Severity = "off" } };
            yield return new object[] { new RuleCandidate { Title = "x", Form = "word", Avoid = "zorp", Topics = "nodot" } };
            yield return new object[] { new RuleCandidate { Title = "x", Form = "guideline", Text = "" } };
        }

        [Theory]
        [MemberData(nameof(Hostile))]
        public void ARequestThatCannotBeARuleWritesNothingAndStaysOpen(RuleCandidate candidate)
        {
            using (var fx = new Fixture())
            {
                Send(fx, candidate);

                Assert.Throws<InvalidOperationException>(() => fx.Approve());

                Assert.False(File.Exists(fx.GuideTopic));
                Assert.True(GuideRequests.Load(fx.As(Lead)).Single().IsOpen);
            }
        }

        [Fact]
        public void TextInARequestIsWrittenAsTextAndNeverChoosesTheFile()
        {
            using (var fx = new Fixture())
            {
                Send(fx, new RuleCandidate
                {
                    Title = @"..\..\evil", Id = @"..\..\evil", Source = @"\\server\share\evil.htm", Form = "guideline",
                    Text = "</li></ul><script>alert(1)</script>", Why = "\"&<>", Bad = "]]>", Good = "<b>bold</b>"
                });

                fx.Approve();

                var item = fx.Style().EditableGuide(fx.Guide).Items.Single();
                Assert.Equal(fx.GuideTopic, item.Source);
                Assert.Equal("<b>bold</b>", item.Good);
                Assert.DoesNotContain("<script>", File.ReadAllText(fx.GuideTopic));
                Assert.Single(Directory.GetFiles(fx.Guide, "*.htm", SearchOption.AllDirectories));
            }
        }

        [Fact]
        public void ARequestFileWithABadIdIsIgnored()
        {
            using (var fx = new Fixture())
            {
                var folder = Path.Combine(fx.Feedback, "requests");
                Directory.CreateDirectory(folder);
                foreach (var id in new[] { "good-id", "bad id" })   // each file is named for its id, so only the id is at fault
                    File.WriteAllText(Path.Combine(folder, id + ".json"), "{\"Id\":\"" + id + "\",\"Kind\":\"add-rule\",\"Reason\":\"x\",\"Candidate\":{\"Avoid\":\"zorp\"}}");

                Assert.Equal("good-id", GuideRequests.Load(fx.As(Lead)).Single().Id);
            }
        }

        private static void Send(Fixture fx, RuleCandidate candidate)
        {
            var team = fx.As(Pat);
            var r = GuideRequests.New(team, RequestKinds.AddRule, "Please.");
            r.Candidate = candidate;
            string problem;
            Assert.True(GuideRequests.Send(team, r, out problem), problem);
        }
    }
}

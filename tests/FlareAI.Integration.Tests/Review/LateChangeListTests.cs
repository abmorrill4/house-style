using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>
    /// Flare lists the words a change deleted in the topic's head some time after the write, not when the operation ends. Until
    /// then they read as text that is still there, and once they are listed they are gone. The pane took that for the writer's
    /// own edit: a second after Fix All it said "No issues found in this topic. You fixed 2 issues.", with "Click here" still there.
    /// </summary>
    public class LateChangeListTests : IDisposable
    {
        private ReviewSession _watched;

        public void Dispose() { if (_watched != null) _watched.WatchWrites(false); }

        private ReviewFixture Lint(string body)
        {
            var fx = ReviewFixture.Scratch(body);
            _watched = fx.Session;
            fx.LintOnlyCheck();
            fx.Session.WatchWrites(true);
            fx.Doc.ListsChangesLate = true;
            return fx;
        }

        private static List<StyleFinding> LiveLint(ReviewFixture fx)
        {
            var blocks = fx.Runner.PickAllBlocks(fx.Doc);
            var lint = fx.Runner.Lint(blocks);
            lint.AddRange(fx.Runner.StructureFindings(blocks));
            return lint;
        }

        private static XmlText Run(ReviewFixture fx, string text)
        {
            return TextRuns.Of(BlockSelector.BodyBlocks(BlockSelector.FindBody(fx.Doc.Document))).Last(r => r.Value.Contains(text));
        }

        public static IEnumerable<object[]> Bodies()
        {
            var bodies = new[]
            {
                new object[] { "<p>Please click here for more topics.</p>", 1 },
                new object[] { "<p>Please log in to the portal.</p>", 1 },
                new object[] { "<p>Please utilize it. Please utilize it.</p>", 2 },
                new object[] { "<p>Please utilize it.</p>", 1 },
                new object[] { "<p>Then click on Allow. Please click on Allow.</p>", 1 },
                new object[] { "<ul><li>Please click here.</li><li>Please click here.</li></ul>", 2 },
            };
            foreach (var b in bodies)
                foreach (var checkedEarly in new[] { true, false })
                    foreach (var live in new[] { true, false }) yield return new[] { b[0], b[1], checkedEarly, live };
        }

        [Theory]
        [MemberData(nameof(Bodies))]
        public void AfterFixAll_ThePaneStillSaysWhatMayBeLeft(string body, int left, bool checkedEarly, bool live)
        {
            using (var fx = Lint(body))
            {
                fx.Session.FixAll();
                var said = fx.Session.Status;
                Assert.StartsWith(left == 1 ? "1 issue may be left." : left + " issues may be left.", said);
                var made = fx.Session.Findings.Where(f => f.IsFixed).ToList();

                if (checkedEarly)
                {
                    fx.Session.AfterEdit(live ? LiveLint(fx) : null);
                    Assert.Equal(said, fx.Session.Status);
                }
                fx.Doc.ListChanges();
                fx.Session.AfterEdit(live ? LiveLint(fx) : null);

                Assert.Equal(said, fx.Session.Status);
                Assert.All(made, f => Assert.True(f.IsFixed && !f.FixedByEdit));
                Assert.DoesNotContain(fx.Session.Findings, f => f.FixedByEdit);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UndoRightAfter_BringsTheIssuesBack(bool listed)
        {
            using (var fx = Lint("<p>Please click here for more topics.</p>"))
            {
                fx.Session.FixAll();
                if (listed) fx.Doc.ListChanges();
                fx.Session.AfterEdit(null);

                fx.Doc.Undo();
                fx.Doc.ListChanges();
                fx.Session.AfterEdit(null);

                Assert.Equal(fx.Original, fx.Doc.Xml);
                Assert.False(fx.Session.Findings.Single(f => f.Excerpt == "Please c").IsFixed);
                Assert.Contains("undone", fx.Session.Status);
            }
        }

        /// <summary>An issue the change didn't touch still counts as the writer's when they fix it, before or after the words are listed.</summary>
        [Theory]
        [InlineData("<p>Please click here for more topics. We leverage it.</p>", true)]
        [InlineData("<p>Please click here for more topics. We leverage it.</p>", false)]
        [InlineData("<p>Please click here for more topics.</p><p>We leverage it.</p>", true)]
        [InlineData("<p>Please click here for more topics.</p><p>We leverage it.</p>", false)]
        public void AnotherIssueFixedByHand_StillCounts(string body, bool listed)
        {
            using (var fx = Lint(body))
            {
                var please = fx.Session.Findings.Single(f => f.Excerpt == "Please c");
                var byHand = fx.Session.Findings.Single(f => f.Excerpt == "leverage");
                fx.Session.Select(please);
                fx.Session.Accept();
                if (listed) fx.Doc.ListChanges();
                fx.Session.AfterEdit(null);
                Assert.False(byHand.IsFixed);

                var run = Run(fx, "leverage");
                run.Value = run.Value.Replace("leverage", "use");
                fx.Session.AfterEdit(null);

                Assert.True(byHand.IsFixed && byHand.FixedByEdit);
                Assert.EndsWith("You fixed 1 issue.", fx.Session.Status);
                Assert.False(fx.Session.Findings.Single(f => f.Excerpt == "click here").IsFixed);
            }
        }

        /// <summary>A change that Flare never lists, such as one left by a merge, isn't House Style's: its words count as text, as before.</summary>
        [Fact]
        public void AnIssueInAnUnlistedChangeThatIsNotOurs_StillCounts()
        {
            using (var fx = Lint("<p>Please click here for more topics. <MadCap:change MadCap:changes=\"7\">We leverage it.</MadCap:change></p>"))
            {
                var byHand = fx.Session.Findings.Single(f => f.Excerpt == "leverage");
                fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == "Please c"));
                fx.Session.Accept();
                fx.Doc.ListChanges();
                fx.Session.AfterEdit(null);

                var run = Run(fx, "leverage");
                run.Value = run.Value.Replace("leverage", "use");
                fx.Session.AfterEdit(null);

                Assert.True(byHand.IsFixed && byHand.FixedByEdit);
            }
        }

        /// <summary>A new issue in the words House Style wrote counts as the writer's once those words are listed and the writer fixes it.</summary>
        [Fact]
        public void AnIssueInTheNewWords_FixedByHand_Counts()
        {
            using (var fx = Lint("<p>We utilize it.</p>"))
            {
                fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == "utilize"));
                fx.Host.AskTextAnswer = "leverage";
                fx.Session.Edit();
                fx.Session.AfterEdit(LiveLint(fx));
                fx.Doc.ListChanges();
                fx.Session.AfterEdit(LiveLint(fx));
                var row = fx.Session.Findings.Single(f => f.Excerpt == "leverage");

                var run = Run(fx, "leverage");
                run.Value = "use";
                fx.Session.AfterEdit(LiveLint(fx));

                Assert.True(row.IsFixed && row.FixedByEdit);
            }
        }

        /// <summary>The first change's words still aren't listed when the second is made. Neither is taken for the writer's.</summary>
        [Fact]
        public void TwoChangesInARow_BothBeforeTheListing_AreNotTheWritersOwn()
        {
            using (var fx = Lint("<p>Please click here for more topics. We utilize it.</p>"))
            {
                foreach (var excerpt in new[] { "Please c", "utilize" })
                {
                    fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == excerpt));
                    fx.Session.Accept();
                }
                fx.Session.AfterEdit(null);
                fx.Doc.ListChanges();
                fx.Session.AfterEdit(null);

                Assert.DoesNotContain(fx.Session.Findings, f => f.FixedByEdit);
                Assert.StartsWith("1 issue may be left.", fx.Session.Status);
            }
        }

        /// <summary>One change after another while the first one's words aren't listed yet: the second isn't written into them. At worst it is left ("Please update").</summary>
        [Theory]
        [InlineData("<p>Please utilize it. Please utilize it.</p>", "Utilize it. Please use it.")]
        [InlineData("<p>Please utilize it. Please update it.</p>", "Utilize it. Please update it.")]
        [InlineData("<p>Then click on Allow. Please click on Allow.</p>", "Then click Allow. Click on Allow.")]
        [InlineData("<p>Please log in to the portal. Please utilize it in order to log in.</p>", "Log in to the portal. Utilize it to log in.")]
        public void OneChangeAfterAnother_LeavesNoTextGarbled(string body, string expected)
        {
            using (var fx = Lint(body))
            {
                foreach (var f in fx.Session.Findings.Where(f => f.CanFix).ToList())
                {
                    if (f.IsFixed || f.IsStale) continue;
                    fx.Session.Select(f);
                    fx.Session.Accept();
                    fx.Session.AfterEdit(null);
                }
                fx.Doc.ListChanges();
                Assert.Equal(expected, fx.AcceptedText);
            }
        }
    }
}

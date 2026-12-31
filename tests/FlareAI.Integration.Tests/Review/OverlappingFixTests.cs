using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>
    /// Fix All and Change All when two fixes share words ("Please u" to "U" and "utilize" to "use"). One is made, and the
    /// pane says that the other is left. Before, the second one was placed in words the first had just deleted, or in another sentence with the same
    /// words, so the text came out garbled and the pane said everything was fixed.
    /// </summary>
    public class OverlappingFixTests
    {
        [Theory]
        [InlineData("<p>Please utilize it. Please utilize it.</p>", "Please use it. Please use it.", 2, 2)]
        [InlineData("<p>Please utilize it.</p>", "Please use it.", 1, 1)]
        [InlineData("<p>Then click on Allow. Please click on Allow.</p>", "Then click Allow. Please click Allow.", 2, 1)]
        [InlineData("<ul><li>Please utilize it.</li><li>Please utilize it.</li></ul>", "Please use it.Please use it.", 2, 2)]
        [InlineData("<p>Please utilize <b>Allow</b>, then utilize it. Please utilize it.</p>", "Please use Allow, then use it. Please use it.", 3, 2)]
        public void FixAll_MakesOneOfTwoFixesThatShareWords_AndSaysTheOtherIsLeft(string body, string expected, int made, int left)
        {
            using (var fx = ReviewFixture.Scratch(body))
            {
                fx.LintOnlyCheck();
                var rows = fx.Session.Findings.ToList();
                Assert.Equal(made + left, rows.Count);

                fx.Session.FixAll();

                Assert.Equal(expected, fx.AcceptedText);
                Assert.Equal(made, rows.Count(f => f.IsFixed));
                Assert.Equal(left, rows.Count(f => f.LeftOut && f.IsStale));   // the row stays and says that the text changed
                Assert.StartsWith(left == 1 ? "1 issue is left. Click Lint Again to see it." : left + " issues are left. Click Lint Again to see them.", fx.Session.Status);
                Assert.Contains(left == 1 ? "1 change wasn't made because it shares words with another change." : left + " changes weren't made because they share words with other changes.", fx.Session.Status);
                Assert.Equal(1, fx.Doc.UndoCount);

                fx.LintOnlyCheck();
                Assert.Equal(left, fx.Session.Open().Count(f => f.RuleId == "company:plain-language/5"));   // and the next lint still finds it

                fx.Doc.Undo();
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Fact]
        public void AfterUndo_EveryIssueIsOpenAgain_AndTheOneLeftOutCanBeChanged()
        {
            using (var fx = ReviewFixture.Scratch("<p>Please utilize it.</p>"))
            {
                fx.LintOnlyCheck();
                fx.Session.FixAll();
                fx.Doc.Undo();
                fx.Session.RecheckApplied();
                Assert.Equal(2, fx.Session.Open().Count);

                fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == "Please u"));
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());

                Assert.Equal("Utilize it.", fx.AcceptedText);
            }
        }

        /// <summary>The words of the fix left out are then found only once, in a sentence that wasn't in the batch.</summary>
        [Fact]
        public void TheSameWordsInAnotherSentence_AreNotTakenForTheOnesLeftOut()
        {
            using (var fx = ReviewFixture.Scratch("<p>Please utilize it. Please update it.</p>"))
            {
                fx.LintOnlyCheck();
                var please = fx.Session.Findings.Where(f => f.Excerpt == "Please u").ToList();
                fx.Session.Apply(fx.Session.Findings.Where(f => f == please[0] || f.Excerpt == "utilize").ToList(), "House Style: 2 changes");

                Assert.Equal("Please use it. Please update it.", fx.AcceptedText);
                Assert.True(please[0].LeftOut && please[0].IsStale);
                Assert.Equal(new[] { please[1] }, fx.Session.Open());
            }
        }

        [Fact]
        public void FixesThatOnlyTouch_AreAllMade()
        {
            using (var fx = ReviewFixture.Scratch("<p>one two three. one two three.</p>"))
            {
                var run = TextRuns.Of(BlockSelector.BodyBlocks(BlockSelector.FindBody(fx.Doc.Document))).Single();
                var block = TextRuns.BlockOf(run);
                var fixes = new[] { new[] { 0, 4 }, new[] { 4, 4 }, new[] { 8, 5 }, new[] { 15, 4 }, new[] { 19, 4 }, new[] { 23, 5 } }
                    .Select((at, i) => FindingLocator.ForSpan(run, at[0], at[1], "<" + i + ">", block)).ToList();

                Assert.Equal(6, fx.Runner.ApplyFixes(fx.Doc, fixes, "touching"));

                Assert.Equal("<0><1><2>. <3><4><5>.", fx.AcceptedText);
                Assert.All(fixes, f => Assert.False(f.LeftOut));
            }
        }

        [Fact]
        public void ThreeInAChain_TheOuterTwoAreMade()
        {
            using (var fx = ReviewFixture.Scratch("<p>alpha beta gamma delta</p>"))
            {
                var run = TextRuns.Of(BlockSelector.BodyBlocks(BlockSelector.FindBody(fx.Doc.Document))).Single();
                var block = TextRuns.BlockOf(run);
                var fixes = new[] { new[] { 0, 7 }, new[] { 6, 6 }, new[] { 11, 5 } }.Select((at, i) => FindingLocator.ForSpan(run, at[0], at[1], "<" + i + ">", block)).ToList();

                Assert.Equal(2, fx.Runner.ApplyFixes(fx.Doc, fixes, "chain"));

                Assert.Equal("<0>eta <2> delta", fx.AcceptedText);
                Assert.Equal(new[] { false, true, false }, fixes.Select(f => f.LeftOut).ToArray());
            }
        }

        [Fact]
        public void AnIssueInAnEarlierTrackedChange_IsStillMade_WhenTheHeadDoesNotListThatChange()
        {
            using (var fx = ReviewFixture.Scratch("<p>First utilize it, <MadCap:change MadCap:changes=\"7\">then utilize that</MadCap:change> too.</p>"))
            {
                fx.LintOnlyCheck();
                fx.Session.FixAll();
                Assert.Equal("First use it, then use that too.", fx.AcceptedText);
            }
        }

        [Fact]
        public void LintProject_TheFixLeftOutInAnotherFile_IsSaid()
        {
            var ws = FakeWorkspace.Empty();
            ws.WriteFile("Content/topic.htm", string.Format(ReviewFixture.Wrapper, "<p>Fine.</p>"));
            ws.WriteFile("Content/other.htm", string.Format(ReviewFixture.Wrapper, "<p>Please utilize it. Please utilize it.</p>"));
            using (var fx = new ReviewFixture(null, "Content/topic.htm", null, true, ws))
            {
                fx.Session.Add(fx.Runner.LintFiles(ActionRunner.ProjectFiles(fx.Doc.SourcePath)));

                fx.Session.FixAll();

                Assert.Equal(2, fx.Session.Findings.Count(f => f.IsFixed));
                Assert.Equal(2, fx.Session.Findings.Count(f => f.LeftOut && f.IsStale));
                Assert.StartsWith("2 issues are left. Click Lint Again to see them.", fx.Session.Status);
                Assert.Contains("Please use it. Please use it.", Accepted(SafeXml.Load(ws.PathOf("Content/other.htm"), true)));
            }
        }

        /// <summary>
        /// What Fix All says it changed is what reads differently, in made-up sentences. The expected text is worked out here, from
        /// where each issue was before and which rows are struck through after.
        /// </summary>
        [Fact]
        public void FixAll_TheTopicReadsAsTheRowsSay()
        {
            var words = new[] { "please", "Please", "utilize", "click on", "Click on", "in order to", "simply", "the", "it", "Allow", "page", "e.g.", "leverage", "and", "select", "will" };
            var random = new Random(20261231);
            var shared = 0;
            var guide = new StyleEngine(new[] { Repo.StyleGuide }, Repo.StyleGuide);   // one for all, so this is quick
            var topics = Environment.GetEnvironmentVariable("HOUSESTYLE_FASTCHECK_LONG") == "1" ? 1000 : 60;
            for (var n = 0; n < topics; n++)
            {
                var body = "";
                for (var p = random.Next(1, 3); p > 0; p--)
                {
                    var text = "";
                    for (var s = random.Next(1, 4); s > 0; s--)
                    {
                        var sentence = Enumerable.Range(0, random.Next(3, 8)).Select(_ => words[random.Next(words.Length)]).ToArray();
                        if (random.Next(3) == 0) sentence[1] = "<b>" + sentence[1] + "</b>";
                        text += string.Join(" ", sentence) + ". ";
                        if (random.Next(3) == 0) text += string.Join(" ", sentence) + ". ";   // the same sentence twice
                    }
                    body += "<p>" + text.Trim() + "</p>";
                }
                var ws = FakeWorkspace.Empty();
                ws.WriteFile("Content/topic.htm", string.Format(ReviewFixture.Wrapper, body));
                using (var fx = new ReviewFixture(null, "Content/topic.htm", null, false, ws, () => guide)) shared += CheckFixAll(fx, body);
            }
            Assert.True(shared > 10, "only " + shared + " fixes shared words, so this shows nothing");
        }

        private static int CheckFixAll(ReviewFixture fx, string name)
        {
            fx.LintOnlyCheck();
            var before = fx.AcceptedText;
            var runs = TextRuns.Of(BlockSelector.BodyBlocks(BlockSelector.FindBody(fx.Doc.Document)));
            var places = new Dictionary<StyleFinding, int>();
            foreach (var f in fx.Session.FixAllCandidates())
            {
                XmlText run; int start;
                Assert.True(FindingLocator.TryLocate(fx.Doc.Document, f, out run, out start), name);
                places[f] = runs.TakeWhile(r => r != run).Sum(r => r.Value.Length) + start;
            }
            if (string.Concat(runs.Select(r => r.Value).ToArray()) != before) return 0;   // spaces between inline elements: no plain offsets

            fx.Session.FixAll();

            var expected = before;
            foreach (var f in places.Keys.Where(f => f.IsFixed).OrderByDescending(f => places[f]))
                expected = expected.Substring(0, places[f]) + f.Replacement + expected.Substring(places[f] + f.Excerpt.Length);
            Assert.Equal(expected, fx.AcceptedText);
            foreach (var f in places.Keys.Where(f => f.LeftOut))
            {
                Assert.True(f.IsStale && !f.IsFixed, name);
                Assert.True(places.Keys.Any(o => o.IsFixed && places[o] < places[f] + f.Excerpt.Length && places[f] < places[o] + o.Excerpt.Length), "left out for no reason: " + f.Excerpt + " in " + name);
            }
            return places.Keys.Count(f => f.LeftOut);
        }

        private static string Accepted(XmlDocument doc)
        {
            return string.Concat(AcceptedView.Of(new List<XmlNode> { BlockSelector.FindBody(doc) }).Select(n => n.InnerText).ToArray());
        }
    }
}

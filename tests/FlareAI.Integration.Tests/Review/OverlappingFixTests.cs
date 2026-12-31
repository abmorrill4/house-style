using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Llm;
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
                Assert.Equal(left, rows.Count(f => f.IsStale));   // the row stays and says that the text changed
                Assert.StartsWith(left == 1 ? "1 issue may be left. Click Lint Again to check." : left + " issues may be left. Click Lint Again to check.", fx.Session.Status);
                Assert.Contains(left == 1 ? "1 change wasn't made because it shares words with another change." : left + " changes weren't made because they share words with other changes.", fx.Session.Status);
                Assert.Equal(1, fx.Doc.UndoCount);

                fx.LintOnlyCheck();
                Assert.Equal(left, fx.Session.Open().Count(f => f.RuleId == "company:plain-language/5"));   // and the next lint still finds it
                Assert.Equal(left, fx.Session.Open().Count);

                fx.Doc.Undo();
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        /// <summary>An issue that shares words with a fix is left when it wasn't in the batch either: it has no automatic change, or another rule's.</summary>
        [Theory]
        [InlineData("<p>Please click here for more topics.</p>", "all", "Click here for more topics.", "click here")]
        [InlineData("<p>Please log in to the portal.</p>", "all", "Log in to the portal.", "log in")]
        [InlineData("<p>Please utilize the menu.</p>", "rule", "Please use the menu.", "Please u")]
        [InlineData("<p>Please utilize the menu.</p>", "one", "Please use the menu.", "Please u")]
        public void AnIssueThatWasNotInTheBatch_IsNotTakenForFixed(string body, string how, string expected, string left)
        {
            using (var fx = ReviewFixture.Scratch(body))
            {
                fx.LintOnlyCheck();
                var row = fx.Session.Findings.Single(f => f.Excerpt == left);
                if (how != "all") fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == "utilize"));
                if (how == "all") fx.Session.FixAll();
                else if (how == "rule") fx.Session.ChangeAll();
                else fx.Session.Accept();

                Assert.Equal(expected, fx.AcceptedText);
                Assert.True(row.IsStale && !row.IsFixed);
                Assert.StartsWith("1 issue may be left. Click Lint Again to check.  Made 1 tracked change.", fx.Session.Status);

                fx.Doc.Undo();
                fx.Session.RecheckApplied();
                Assert.Equal(2, fx.Session.Open().Count);
            }
        }

        [Fact]
        public void AnIssueBesideTheFix_StaysOpen()
        {
            using (var fx = ReviewFixture.Scratch("<p>Please click here to utilize it.</p>"))
            {
                fx.LintOnlyCheck();
                fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == "utilize"));
                fx.Session.Accept();
                Assert.Equal(2, fx.Session.Open().Count);
                Assert.DoesNotContain(fx.Session.Findings, f => f.IsStale);
            }
        }

        [Fact]
        public void WhenFlareCantSelectTheText_NothingIsSaidToShareWords()
        {
            using (var fx = ReviewFixture.Scratch("<p>Please utilize it.</p>"))
            {
                fx.LintOnlyCheck();
                fx.Doc.CantSelect = true;
                fx.Session.FixAll();
                Assert.Equal(fx.Original, fx.Doc.Xml);
                Assert.Contains("No changes were made. Skipped 2 changes", fx.Session.Status);
                Assert.Equal(2, fx.Session.Open().Count);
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
                Assert.DoesNotContain("wasn't made", fx.Session.Status);
            }
        }

        /// <summary>The words of the fix left out are then found only once, in a sentence that wasn't in the batch. A second Fix All still gives sentences.</summary>
        [Fact]
        public void TheSameWordsInAnotherSentence_AreNotGarbled()
        {
            using (var fx = ReviewFixture.Scratch("<p>Please utilize it. Please update it.</p>"))
            {
                fx.LintOnlyCheck();
                var please = fx.Session.Findings.Where(f => f.Excerpt == "Please u").ToList();
                fx.Session.Apply(fx.Session.Findings.Where(f => f == please[0] || f.Excerpt == "utilize").ToList(), "House Style: 2 changes");
                Assert.Equal("Please use it. Please update it.", fx.AcceptedText);

                fx.Session.FixAll();

                Assert.Equal("Please use it. Update it.", fx.AcceptedText);
                Assert.StartsWith("1 issue may be left.", fx.Session.Status);
            }
        }

        /// <summary>Edit writes a copy of the row, so the row's own words are gone before it counts as changed.</summary>
        [Theory]
        [InlineData("<p>You must utilize it.</p>", "No issues found in this topic.  Made 1 tracked change.")]
        [InlineData("<p>Please utilize it.</p>", "1 issue may be left. Click Lint Again to check.  Made 1 tracked change.")]
        public void Edit_CountsOnlyTheOtherIssue(string body, string status)
        {
            using (var fx = ReviewFixture.Scratch(body))
            {
                fx.LintOnlyCheck();
                fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == "utilize"));
                fx.Host.AskTextAnswer = "work with";
                fx.Session.Edit();
                Assert.Contains("work with it.", fx.AcceptedText);
                Assert.StartsWith(status, fx.Session.Status);
            }
        }

        /// <summary>The text before the words has changed since the lint, so they no longer have the text around them that the row remembers.</summary>
        [Fact]
        public void AnEarlierAcceptedChangeInTheParagraph_DoesNotHideWhatIsLeft()
        {
            using (var fx = ReviewFixture.Scratch("<p>Do it in order to start. Please click here for more topics.</p>"))
            {
                fx.LintOnlyCheck();
                fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == "in order to"));
                fx.Session.Accept();
                fx.Doc.AcceptAll();
                fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == "Please c"));
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());
                Assert.StartsWith("1 issue may be left.", fx.Session.Status);
            }
        }

        [Fact]
        public void AChangeInTheProjectTab_LeavesTheIssueInThisTopicToo()
        {
            var t = PaneRowStateTests.Both();
            t.Topic.Add(new[] { PaneRowStateTests.Find(t.Doc, "Please u", "U") });
            t.Project.Select(t.P);
            t.Project.Accept();
            Assert.True(t.T.IsFixed);
            Assert.StartsWith("1 issue may be left.", t.Topic.Status);
        }

        /// <summary>A row that an undo brought back is an open row like any other: a change elsewhere doesn't mark it.</summary>
        [Fact]
        public void AfterUndo_AChangeInAnotherParagraph_LeavesTheIssueOpen()
        {
            using (var fx = ReviewFixture.Scratch("<p>Do it in order to start. Please utilize the menu.</p><p>We do it in order to go.</p>"))
            {
                fx.LintOnlyCheck();
                var please = fx.Session.Findings.Single(f => f.Excerpt == "Please u");
                var inOrder = fx.Session.Findings.Where(f => f.Excerpt == "in order to").ToList();
                fx.Session.Select(fx.Session.Findings.Single(f => f.Excerpt == "utilize"));
                fx.Session.Accept();
                fx.Doc.Undo();
                fx.Session.RecheckApplied();
                foreach (var f in inOrder) { fx.Session.Select(f); fx.Session.Accept(); }

                Assert.False(please.IsStale);
                fx.Session.Select(please);
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());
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

                int leftOut;
                Assert.Equal(2, fx.Runner.ApplyFixes(fx.Doc, fixes, "chain", out leftOut));

                Assert.Equal("<0>eta <2> delta", fx.AcceptedText);
                Assert.Equal(new[] { true, false, true }, fixes.Select(f => f.IsFixed).ToArray());
                Assert.Equal(1, leftOut);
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
                Assert.Equal(2, fx.Session.Open().Count);   // still listed
                Assert.StartsWith("2 issues in 1 file.", fx.Session.Status);
                Assert.Contains("2 changes weren't made because they share words with other changes.", fx.Session.Status);
                Assert.Contains("Please use it. Please use it.", Accepted(SafeXml.Load(ws.PathOf("Content/other.htm"), true)));

                fx.Session.FixAll();   // their words are no longer in one piece, so nothing is made
                Assert.StartsWith("2 issues may be left. Click Lint Again to check.  No changes were made.", fx.Session.Status);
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
            Assert.DoesNotContain("No issues found", places.Keys.All(f => f.IsFixed) ? "" : fx.Session.Status);
            foreach (var f in places.Keys.Where(f => !f.IsFixed))
            {
                Assert.True(places.Keys.Any(o => o.IsFixed && places[o] < places[f] + f.Excerpt.Length && places[f] < places[o] + o.Excerpt.Length), "left out for no reason: " + f.Excerpt + " in " + name);
            }
            return places.Keys.Count(f => !f.IsFixed);
        }

        /// <summary>
        /// As above for fixes at any place, in text that repeats itself, with inline elements and earlier tracked changes. A search
        /// for a fix's words then easily finds them in words that another fix has just deleted.
        /// </summary>
        [Fact]
        public void FixesAtAnyPlace_AreMadeWholeOrNotAtAll()
        {
            var words = new[] { "a", "aa", "aaa", "ab", "the", "on", "&amp;", ",", "\u00a0", "click" };
            var random = new Random(20261231);
            Func<int, string> text = n => string.Join(" ", Enumerable.Range(0, n).Select(_ => words[random.Next(words.Length)]).ToArray());
            int made = 0, left = 0;
            var topics = Environment.GetEnvironmentVariable("HOUSESTYLE_FASTCHECK_LONG") == "1" ? 10000 : 1000;
            var guide = new StyleEngine(new[] { Repo.StyleGuide }, Repo.StyleGuide);
            var runner = new ActionRunner(ScriptedLlmClient.NoFindings(), PromptBuilder.For(guide, null), 16000, guide, null);
            for (var n = 0; n < topics; n++)
            {
                var body = "<p>" + text(random.Next(1, 6)) + "<i>" + text(random.Next(1, 4)) + "</i>" + text(random.Next(1, 4)) +
                           "<MadCap:change MadCap:changes=\"1\">" + text(2) + "</MadCap:change><MadCap:change MadCap:changes=\"0\">" + text(2) + "</MadCap:change> " + text(3) + "</p>";
                var doc = FlareSimDocument.FromXml(string.Format(ReviewFixture.Wrapper, body).Replace("</head>",
                    "<MadCap:changeData><MadCap:RemoveChange MadCap:id=\"0\"/><MadCap:AddChange MadCap:id=\"1\"/></MadCap:changeData></head>"));
                var original = doc.Xml;
                var runs = TextRuns.Of(BlockSelector.BodyBlocks(BlockSelector.FindBody(doc.Document)));
                var texts = runs.Select(r => r.Value).ToArray();
                var places = new Dictionary<StyleFinding, int[]>();
                for (var k = random.Next(2, 7); k > 0; k--)
                {
                    var r = random.Next(runs.Count); var start = random.Next(texts[r].Length); var length = random.Next(1, Math.Min(8, texts[r].Length - start) + 1);
                    var f = FindingLocator.FromLint(new LintHit { Start = start, Length = length, Match = texts[r].Substring(start, length), Replacement = "<" + k + ">", Rule = "r" + k, RuleId = "r" + k, Severity = "warning", Message = "m" }, runs[r]);
                    XmlText run; int at;
                    if (FindingLocator.TryLocate(doc.Document, f, out run, out at)) places[f] = new[] { runs.IndexOf(run), at };   // "aa" in "aaa" is taken for the first one
                }

                int leftOut;
                var applied = runner.ApplyFixes(doc, places.Keys, "any place", out leftOut);

                foreach (var f in places.Keys.Where(f => f.IsFixed).OrderByDescending(f => places[f][1]))
                    texts[places[f][0]] = texts[places[f][0]].Substring(0, places[f][1]) + f.Replacement + texts[places[f][0]].Substring(places[f][1] + f.Excerpt.Length);
                Assert.Equal(body + Letters(string.Concat(texts)), body + Letters(Accepted(doc.Document)));
                Assert.Equal(applied, places.Keys.Count(f => f.IsFixed));
                var shares = places.Keys.Count(f => !f.IsFixed && places.Keys.Any(o => o.IsFixed && places[o][0] == places[f][0] && places[o][1] < places[f][1] + f.Excerpt.Length && places[f][1] < places[o][1] + o.Excerpt.Length));
                Assert.True(leftOut == shares || leftOut < shares && shares < places.Count - applied, body);   // fewer only when the editor couldn't select a third one
                if (applied > 0) doc.Undo();
                Assert.Equal(original, doc.Xml);
                made += applied; left += places.Count - applied;
            }
            Assert.True(made > topics && left > topics / 4, made + " made and " + left + " left out, so this shows little");
        }

        private static string Letters(string s) { return string.Concat(s.Where(c => !char.IsWhiteSpace(c))); }

        private static string Accepted(XmlDocument doc)
        {
            return string.Concat(AcceptedView.Of(new List<XmlNode> { BlockSelector.FindBody(doc) }).Select(n => n.InnerText).ToArray());
        }
    }
}

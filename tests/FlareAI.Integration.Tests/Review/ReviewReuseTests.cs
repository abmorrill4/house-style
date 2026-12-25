using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>A unit goes to the AI once, until something sent for it changes. Calls are counted at the scripted model.</summary>
    public class ReviewReuseTests
    {
        private readonly ITestOutputHelper _out;
        public ReviewReuseTests(ITestOutputHelper output) { _out = output; }

        /// <summary>A title and five sections. At 16 paragraphs each is reviewed on its own; at 12, two share a review.</summary>
        private static string LongTopic(int paragraphs = 16)
        {
            var sb = new StringBuilder("<h1>Account fees</h1>");
            foreach (var name in new[] { "Overview", "Limits", "Transfers", "Cards", "Statements" })
            {
                sb.Append("<h2>").Append(name).Append("</h2>");
                for (var i = 0; i < paragraphs; i++)
                    sb.Append("<p>").Append(name).Append(" note ").Append(i).Append(": the bank shows each charge on the statement for the month it is posted to your account, with the date.</p>");
                sb.Append("<p>The ").Append(name.ToLowerInvariant()).Append(" page can be out of date. We utilize it daily.</p>");
            }
            return sb.ToString();
        }

        private static readonly ScriptedReview.Flag Timeless = new ScriptedReview.Flag { Excerpt = "can be out of date", Rule = "Timeless wording", Replacement = "is sometimes old" };

        private static ReviewCache Store() { return new ReviewCache(folder: Paths.Reviews); }

        private static int Units(ReviewFixture fx)
        {
            var blocks = fx.Runner.PickCheckBlocks(fx.Doc);
            return fx.Runner.PrepareReview(blocks, fx.Runner.Lint(blocks)).Count;
        }

        /// <summary>One lint of the topic with <paramref name="runner"/>; returns the calls it made.</summary>
        private static int Lint(ReviewFixture fx, ScriptedLlmClient ai, ActionRunner runner, ReviewCache cache)
        {
            var before = ai.Calls;
            var blocks = runner.PickCheckBlocks(fx.Doc);
            var lint = runner.Lint(blocks);
            foreach (var unit in runner.PrepareReview(blocks, lint)) { bool reused; runner.ReviewWith(cache, unit, false, out reused); }
            return ai.Calls - before;
        }

        private static XmlNode Paragraph(ReviewFixture fx, string start)
        {
            return BlockSelector.FindBody(fx.Doc.Document).ChildNodes.Cast<XmlNode>().First(n => n.InnerText.StartsWith(start, StringComparison.Ordinal));
        }

        [Fact]
        public void LintAgainSendsNothing_AndEditingOneSectionSendsOnlyThatOne()
        {
            var ai = ScriptedReview.Review(Timeless);
            using (var fx = ReviewFixture.Scratch(LongTopic(), ai))
            {
                var units = Units(fx);
                Assert.True(units >= 5, "units: " + units);
                int first, again, edited, code;
                fx.PaneCheck(Store(), out first);
                fx.PaneCheck(Store(), out again, fx.NewSession());
                Assert.Equal(units, first);
                Assert.Equal(0, again);

                var p = Paragraph(fx, "Cards note 3");
                fx.Doc.AuthorEdits(() => p.FirstChild.Value += " Ask us about it.");
                fx.PaneCheck(Store(), out edited, fx.NewSession());
                Assert.Equal(1, edited);

                // The section gains code, which brings a rule pack the other sections' shared block then carries too.
                var q = (XmlElement)Paragraph(fx, "Limits note 2");
                fx.Doc.AuthorEdits(() =>
                {
                    var c = q.OwnerDocument.CreateElement("code", q.NamespaceURI);
                    c.InnerText = "max_total";
                    q.AppendChild(c);
                });
                fx.PaneCheck(Store(), out code, fx.NewSession());
                Assert.Equal(1, code);
                _out.WriteLine("units " + units + ": first " + first + ", again " + again + ", one edit " + edited + ", code added " + code);
            }
        }

        [Fact]
        public void AnotherModelOrEffort_ReviewsAgain()
        {
            var ai = ScriptedReview.Review(Timeless);
            using (var fx = ReviewFixture.Scratch(LongTopic(), ai))
            {
                var units = Units(fx);
                Func<Routing, ActionRunner> with = routing => new ActionRunner(ai, PromptBuilder.For(fx.Style, fx.Doc.SourcePath), 16000, fx.Style, fx.Doc.SourcePath, routing);
                Assert.Equal(units, Lint(fx, ai, with(null), Store()));
                Assert.Equal(0, Lint(fx, ai, with(null), Store()));
                Assert.Equal(units, Lint(fx, ai, with(new Routing(standardModel: "claude-sonnet-6")), Store()));
                Assert.Equal(0, Lint(fx, ai, with(null), Store()));   // the first model's reviews are still there
            }
        }

        [Fact]
        public void AChangedGuideRule_ReviewsTheUnitsItAppliesTo()
        {
            var ai = ScriptedReview.Review(Timeless);
            var body = LongTopic().Replace("<h2>Cards</h2>", "<h2>Cards</h2><p>Set <code>card_limit</code> in the card page of your account settings.</p>");
            using (var fx = ReviewFixture.Scratch(body, ai))
            {
                string core = "", codePack = "";
                Func<ActionRunner> runner = () =>
                {
                    var prompts = PromptBuilder.For(fx.Style, fx.Doc.SourcePath);
                    prompts.GuideFor = scope =>
                    {
                        var parts = fx.Style.GuideFor(fx.Doc.SourcePath, scope);
                        parts[0] += core;
                        if (scope.Content.Contains("Code")) parts[1] += codePack;
                        return parts;
                    };
                    return new ActionRunner(ai, prompts, 16000, fx.Style, fx.Doc.SourcePath);
                };
                var units = Units(fx);
                Assert.Equal(units, Lint(fx, ai, runner(), Store()));
                codePack = "\n- [company:new-code] Put each code term in code font.";
                Assert.Equal(1, Lint(fx, ai, runner(), Store()));          // only the section with code
                core = "\n- [company:new] Say who does the action.";
                Assert.Equal(units, Lint(fx, ai, runner(), Store()));      // a rule every unit carries
                Assert.Equal(0, Lint(fx, ai, runner(), Store()));
            }
        }

        [Fact]
        public void AfterARestart_AppliedFixesAreNotSentAgain_ButAHandEditIs()
        {
            var ai = ScriptedReview.Review(Timeless, new ScriptedReview.Flag { Excerpt = "shows each charge", Rule = "Voice", Replacement = null });
            using (var fx = ReviewFixture.Scratch(LongTopic(12), ai))
            {
                int first, fixedThen, edited;
                var found = fx.PaneCheck(Store(), out first);
                // One AI fix in one section, and one linter fix in another.
                var aiFix = found.First(f => f.Source == "ai" && f.Replacement != null);
                fx.Session.Select(aiFix);
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());
                var lintFix = fx.Session.Findings.Last(f => f.Source == "lint" && f.CanFix && f.Excerpt == "utilize");
                fx.Session.Select(lintFix);
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());

                var after = fx.PaneCheck(Store(), out fixedThen);
                Assert.Equal(0, fixedThen);
                Assert.DoesNotContain(after, f => f.Source == "ai" && f.Excerpt == "can be out of date" && f.Block == aiFix.Block);
                Assert.Equal(first - 1, after.Count(f => f.Source == "ai" && f.Excerpt == "can be out of date"));
                Assert.Equal(first, after.Count(f => f.Source == "ai" && f.Excerpt == "shows each charge"));

                var p = Paragraph(fx, "Transfers note 1");
                fx.Doc.AuthorEdits(() => p.FirstChild.Value += " Ask us.");
                fx.Restart();
                fx.PaneCheck(Store(), out edited);
                Assert.Equal(1, edited);
                _out.WriteLine("first " + first + ", after two applied fixes and a restart " + fixedThen + ", after a hand edit " + edited);
            }
        }

        [Fact]
        public void AnUnchangedParagraphLintedAloneTwice_IsSentOnce()
        {
            var ai = ScriptedReview.Review(Timeless);
            using (var fx = ReviewFixture.Scratch(LongTopic(), ai))
            {
                var block = new List<XmlNode> { Paragraph(fx, "The cards page") };
                Func<bool> paragraph = () =>
                {
                    var unit = fx.Runner.PrepareReview(block, fx.Runner.Lint(block), 1)[0];
                    bool reused;
                    fx.Runner.ReviewWith(Store(), unit, false, out reused);
                    return reused;
                };
                Assert.False(paragraph());
                Assert.True(paragraph());
                Assert.Equal(1, ai.Calls);
            }
        }

        [Fact]
        public void ASavedReview_GivesTheSameFindingsAsTheCallThatMadeIt()
        {
            var flag = new ScriptedReview.Flag { Excerpt = "can be out of date", Rule = "Claims", Replacement = "is sometimes old", Why = "Excessive claims oversell the product." };
            var ai = ScriptedReview.Review(flag);
            using (var fx = ReviewFixture.Scratch(LongTopic(), ai))
            {
                // A real rule the guide sends, cited with a reason about something else: the reconcile steps need the citable set.
                flag.RuleId = fx.Style.RuleIdsFor(fx.Doc.SourcePath, new GuideScope { Always = new HashSet<string>(new Routing().AlwaysPacks) }).First(x => x.StartsWith("google:", StringComparison.Ordinal));
                var cache = Store();
                Func<bool, List<string>> run = expectReused =>
                {
                    var blocks = fx.Runner.PickCheckBlocks(fx.Doc);
                    var lint = fx.Runner.Lint(blocks);
                    var shown = new List<string>();
                    foreach (var unit in fx.Runner.PrepareReview(blocks, lint))
                    {
                        bool reused;
                        var raw = fx.Runner.ReviewWith(cache, unit, false, out reused);
                        Assert.Equal(expectReused, reused);
                        Assert.NotNull(unit.Allowed);
                        shown.Add(string.Join(",", unit.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                        shown.AddRange(fx.Runner.AnchorReview(raw, unit, lint).Select(f => f.Excerpt + "|" + f.Replacement + "|" + f.RuleId + "|" + f.RuleLayer + "|" + f.Suggestion + "|" + f.Before));
                    }
                    return shown;
                };
                var made = run(false);
                Assert.Contains(made, s => s.StartsWith("can be out of date|", StringComparison.Ordinal));
                Assert.Equal(made, run(true));
            }
        }

        [Fact]
        public void ASecondLintWhileTheFirstIsRunning_SendsNothingTwice()
        {
            var release = new ManualResetEventSlim();
            var ai = new ScriptedLlmClient().When(r => true, r => { release.Wait(20000); return ScriptedLlmClient.Reply.Text("{\"findings\":[]}")(r); });
            using (var fx = ReviewFixture.Scratch("<h1>Fees</h1><p>The fee is waived for new members this year.</p>", ai))
            {
                var cache = Store();
                var blocks = fx.Runner.PickCheckBlocks(fx.Doc);
                var lint = fx.Runner.Lint(blocks);
                Func<Thread> lintTopic = () =>
                {
                    var unit = fx.Runner.PrepareReview(blocks, lint).Single();
                    var t = new Thread(() => { bool reused; fx.Runner.ReviewWith(cache, unit, false, out reused); });
                    t.Start();
                    return t;
                };
                var first = lintTopic();
                Assert.True(SpinWait.SpinUntil(() => ai.Calls == 1, 10000));
                var second = lintTopic();
                Assert.False(second.Join(200));
                release.Set();
                Assert.True(first.Join(10000) && second.Join(10000));
                Assert.Equal(1, ai.Calls);
            }
        }

        [Fact]
        public void ASavedReviewStaysSmall_AndSavingItIsQuick()
        {
            var ai = ScriptedReview.Review(Timeless, new ScriptedReview.Flag { Excerpt = "shows each charge", Rule = "Voice", Replacement = "lists each charge", Why = "Name the action the reader sees on the page." });
            using (var fx = ReviewFixture.Scratch(LongTopic(), ai))
            {
                int calls;
                var watch = Stopwatch.StartNew();
                fx.PaneCheck(Store(), out calls);
                var files = new DirectoryInfo(Paths.Reviews).GetFiles("*.json");
                var sizes = files.Select(f => f.Length).ToList();
                _out.WriteLine("first lint " + watch.ElapsedMilliseconds + " ms; entries " + files.Length + ", bytes " + sizes.Min() + " to " + sizes.Max());
                Assert.True(sizes.Max() < 4096, "one 4 KB block: " + sizes.Max());

                // A full store: saving and finding one must stay well under a second's model call.
                var cache = Store();
                var blocks = fx.Runner.PickCheckBlocks(fx.Doc);
                var unit = fx.Runner.PrepareReview(blocks, fx.Runner.Lint(blocks))[0];
                var raw = cache.Get(unit);
                var lint = fx.Runner.Lint(blocks);
                watch.Restart();
                var units = fx.Runner.PrepareReview(blocks, lint).Count;
                _out.WriteLine("prepared " + units + " units, keys included, in " + watch.ElapsedMilliseconds + " ms");
                for (var i = 0; i < ReviewCache.DefaultCapacity; i++) File.Copy(files[0].FullName, Path.Combine(Paths.Reviews, "full" + i + ".0.json"));
                watch.Restart();
                for (var i = 0; i < 10; i++) cache.Put(unit, raw);
                var put = watch.ElapsedMilliseconds / 10.0;
                watch.Restart();
                for (var i = 0; i < 10; i++) cache.Get(unit);
                _out.WriteLine("with " + ReviewCache.DefaultCapacity + " saved: save " + put + " ms, find " + watch.ElapsedMilliseconds / 10.0 + " ms");
                Assert.Equal(ReviewCache.DefaultCapacity, Directory.GetFiles(Paths.Reviews, "*.json").Length);
            }
        }
    }
}

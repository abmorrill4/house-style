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

        [Theory]
        [InlineData("haiku")]          // the list holds Haiku only
        [InlineData("luna refused")]   // Luna is listed, and refused
        [InlineData("no list")]        // Luna is guessed, and refused
        public void TheFirstReview_BeforeTheGatewaySaidWhichModelsItAllows_IsFoundAgain(string gateway)
        {
            const string haiku = "anthropic/claude-haiku-5-5";
            using (var server = new MockLlmServer { Models = gateway == "haiku" ? new[] { haiku } : gateway == "no list" ? null : new[] { "openai/gpt-6-luna", haiku }, Default = MockReply.Ok("{\"findings\":[]}") })
            {
                if (gateway != "haiku") server.Enqueue(MockReply.ModelDenied());
                var s = new Core.Settings.PluginSettings { Provider = Core.Settings.LlmProvider.Bifrost, BaseUrl = server.BaseUrl };
                s.SetApiKey("vk-" + Guid.NewGuid().ToString("N"));
                using (var ws = FlareAI.TestKit.Workspace.FakeWorkspace.Empty())
                {
                    ws.WriteFile("Content/topic.htm", string.Format(ReviewFixture.Wrapper, LongTopic()));
                    var fx = new ReviewFixture(null, "Content/topic.htm", LlmClientFactory.Create(s), false, ws, null, s);
                    int first, second;
                    fx.PaneCheck(Store(), out first);
                    Assert.True(first > 0);
                    fx.Restart();
                    fx.PaneCheck(Store(), out second);
                    Assert.Equal(0, second);
                    Assert.Equal(gateway == "haiku" ? 0 : 1, server.Received.Count(r => r.Body.Contains("gpt-6-luna")));
                }
            }
        }

        [Fact]
        public void AfterFlareRestarts_AGatewayThatRefusesLunaAgain_CostsOneCall_NotTheWholeTopic()
        {
            using (var server = new MockLlmServer { Models = new[] { "openai/gpt-6-luna", "anthropic/claude-haiku-5-5" }, Default = MockReply.Ok("{\"findings\":[]}") })
            using (var ws = FlareAI.TestKit.Workspace.FakeWorkspace.Empty())
            {
                ws.WriteFile("Content/topic.htm", string.Format(ReviewFixture.Wrapper, LongTopic()));
                var calls = new int[2];
                for (var start = 0; start < 2; start++)
                {
                    // The default is remembered per key, so a new key stands for a new Flare session. The key isn't part of a saved review.
                    var s = new Core.Settings.PluginSettings { Provider = Core.Settings.LlmProvider.Bifrost, BaseUrl = server.BaseUrl };
                    s.SetApiKey("vk-" + Guid.NewGuid().ToString("N"));
                    server.Enqueue(MockReply.ModelDenied());
                    new ReviewFixture(null, "Content/topic.htm", LlmClientFactory.Create(s), false, ws, null, s).PaneCheck(Store(), out calls[start]);
                }
                Assert.True(calls[0] > 1);
                Assert.Equal(1, calls[1]);
            }
        }

        [Fact]
        public void Stop_EndsTheWaitForAGatewaysModelList_AndNothingIsSent()
        {
            using (var server = new MockLlmServer { ListNeverEnds = true })
            using (var ws = FlareAI.TestKit.Workspace.FakeWorkspace.Empty())
            {
                var s = new Core.Settings.PluginSettings { Provider = Core.Settings.LlmProvider.Bifrost, BaseUrl = server.BaseUrl };
                s.SetApiKey("vk-" + Guid.NewGuid().ToString("N"));
                ws.WriteFile("Content/topic.htm", string.Format(ReviewFixture.Wrapper, LongTopic()));
                var fx = new ReviewFixture(null, "Content/topic.htm", LlmClientFactory.Create(s), false, ws, null, s);
                var blocks = fx.Runner.PickCheckBlocks(fx.Doc);
                var units = fx.Runner.PrepareReview(blocks, fx.Runner.Lint(blocks));
                var clock = Stopwatch.StartNew();
                fx.Runner.ReviewUnits(Store(), units, false, true, () => clock.ElapsedMilliseconds > 500, (unit, raw, outcome) => { });
                Assert.InRange(clock.Elapsed.TotalSeconds, 0.4, 8);
                Assert.Empty(server.Received);
            }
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

                int reopened;
                fx.SaveAndReopen();
                Assert.Contains("MadCap:change", File.ReadAllText(fx.Doc.SourcePath));   // the fixes are still tracked in the saved topic
                var read = fx.PaneCheck(Store(), out reopened);
                Assert.Equal(0, reopened);
                Assert.Equal(first, read.Count(f => f.Source == "ai" && f.Excerpt == "shows each charge"));

                var p = Paragraph(fx, "Transfers note 1");
                fx.Doc.AuthorEdits(() => p.FirstChild.Value += " Ask us.");
                fx.PaneCheck(Store(), out edited, fx.NewSession());
                Assert.Equal(1, edited);
                _out.WriteLine("first " + first + ", after two applied fixes " + fixedThen + ", saved and reopened " + reopened + ", after a hand edit " + edited);
            }
        }

        // ---- the order of the calls -------------------------------------------------------------------------------------

        [Fact]
        public void TheFirstCallFinishesBeforeTheOthersStart_WhenOnlyLaterSectionsChanged()
        {
            var events = new List<string>();
            var ai = new ScriptedLlmClient().When(r => true, r =>
            {
                lock (events) events.Add("start");
                Thread.Sleep(300);
                lock (events) events.Add("end");
                return ScriptedLlmClient.Reply.Text("{\"findings\":[]}")(r);
            });
            using (var fx = ReviewFixture.Scratch(LongTopic(), ai))
            {
                int first, changed;
                fx.PaneCheck(Store(), out first);
                Assert.Equal(5, first);
                foreach (var start in new[] { "Transfers note 3", "Cards note 3", "Statements note 3" })
                {
                    var p = Paragraph(fx, start);
                    fx.Doc.AuthorEdits(() => p.FirstChild.Value += " Ask us about it.");
                }
                events.Clear();
                fx.PaneCheck(Store(), out changed, fx.NewSession());
                Assert.Equal(3, changed);
                Assert.Equal(new[] { "start", "end", "start" }, events.Take(3));
            }
        }

        // ---- Stop during Review Again with AI ---------------------------------------------------------------------------

        [Fact]
        public void StopDuringReviewAgain_StillShowsTheSavedReviewOfEachSectionNotReached()
        {
            var ai = ScriptedReview.Review(Timeless);
            using (var fx = ReviewFixture.Scratch(LongTopic(), ai))
            {
                int first;
                fx.PaneCheck(Store(), out first);
                var blocks = fx.Runner.PickCheckBlocks(fx.Doc);
                var units = fx.Runner.PrepareReview(blocks, fx.Runner.Lint(blocks));
                var got = new List<KeyValuePair<ReviewOutcome, int>>();
                var before = ai.Calls;
                fx.Runner.ReviewUnits(Store(), units, true, true, () => ai.Calls > before,   // Stop, pressed during the first call
                    (unit, raw, outcome) => { lock (got) got.Add(new KeyValuePair<ReviewOutcome, int>(outcome, raw.Count)); });
                Assert.Equal(1, ai.Calls - before);
                Assert.Equal(1, got.Count(g => g.Key == ReviewOutcome.Reviewed));
                Assert.Equal(4, got.Count(g => g.Key == ReviewOutcome.Earlier && g.Value == 1));
            }
        }

        // ---- the title and a section's heading, which other sections' prompts name --------------------------------------

        private static readonly ScriptedReview.Flag TitleFlag = new ScriptedReview.Flag { Excerpt = "Account fees", Rule = "Voice", Replacement = "Fees for your account" };

        private static XmlNode Heading(ReviewFixture fx, string name) { return BlockSelector.FindBody(fx.Doc.Document).ChildNodes.Cast<XmlNode>().First(n => n.LocalName == name); }

        /// <summary>One section long enough to be split into several units, each but the first naming it on its "Section:" line.</summary>
        private static string SplitSection(string heading)
        {
            var sb = new StringBuilder("<h1>Account fees</h1><h2>").Append(heading).Append("</h2>");
            for (var i = 0; i < 160; i++)
                sb.Append("<p>Limit note ").Append(i).Append(": the bank shows each charge on the statement for the month it is posted to your account, with the date.</p>");
            return sb.ToString();
        }

        [Fact]
        public void AFixOnTheTitle_SendsNothing_ButAHandEditOfItSendsEverySection()
        {
            var ai = ScriptedReview.Review(Timeless);
            using (var fx = ReviewFixture.Scratch(LongTopic().Replace("<h1>Account fees</h1>", "<h1>Utilize account fees</h1>"), ai))
            {
                int units, fixedThen, edited;
                fx.PaneCheck(Store(), out units);
                Assert.Equal(5, units);
                var fix = fx.Session.Findings.First(f => f.Source == "lint" && f.CanFix && f.Block == Heading(fx, "h1") && f.Excerpt.Equals("Utilize", StringComparison.OrdinalIgnoreCase));
                fx.Session.Select(fix);
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());
                fx.PaneCheck(Store(), out fixedThen, fx.NewSession());
                Assert.Equal(0, fixedThen);

                var h1 = Heading(fx, "h1");
                fx.Doc.AuthorEdits(() => h1.LastChild.Value += " and limits");
                fx.PaneCheck(Store(), out edited, fx.NewSession());
                Assert.Equal(units, edited);
                _out.WriteLine("units " + units + ": after Change on the title " + fixedThen + ", after a hand edit of it " + edited);
            }
        }

        [Fact]
        public void AnAiFixOnTheTitle_SendsNothing_EvenOnTheSecondLintAfterIt()
        {
            var ai = ScriptedReview.Review(TitleFlag);
            using (var fx = ReviewFixture.Scratch(LongTopic(), ai))
            {
                int units, fixedThen, again;
                var found = fx.PaneCheck(Store(), out units);
                fx.Session.Select(found.First(f => f.Source == "ai" && f.Replacement != null));
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());
                fx.PaneCheck(Store(), out fixedThen, fx.NewSession());
                Assert.Equal(0, fixedThen);
                fx.PaneCheck(Store(), out again, fx.NewSession());
                Assert.Equal(0, again);
            }
        }

        [Fact]
        public void AFixOnASplitSectionsHeading_SendsNothing_ButAHandEditOfItSendsItsUnits()
        {
            var ai = ScriptedReview.Review(Timeless);
            using (var fx = ReviewFixture.Scratch(SplitSection("Utilize limits"), ai))
            {
                int units, fixedThen, edited;
                fx.PaneCheck(Store(), out units);
                Assert.True(units >= 3, "units: " + units);
                var fix = fx.Session.Findings.First(f => f.Source == "lint" && f.CanFix && f.Block == Heading(fx, "h2") && f.Excerpt.Equals("Utilize", StringComparison.OrdinalIgnoreCase));
                fx.Session.Select(fix);
                Assert.Equal(AcceptOutcome.Applied, fx.Session.Accept());
                fx.PaneCheck(Store(), out fixedThen, fx.NewSession());
                Assert.Equal(0, fixedThen);

                var h2 = Heading(fx, "h2");
                fx.Doc.AuthorEdits(() => h2.LastChild.Value += " for cards");
                fx.PaneCheck(Store(), out edited, fx.NewSession());
                Assert.Equal(units, edited);
                _out.WriteLine("units " + units + ": after Change on the heading " + fixedThen + ", after a hand edit of it " + edited);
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
                var find = watch.ElapsedMilliseconds / 10.0;
                _out.WriteLine("with " + ReviewCache.DefaultCapacity + " saved: save " + put + " ms, find " + find + " ms");
                Assert.True(put < 500, "save ms: " + put);    // a model call takes seconds: several times the measured time, for a slow runner
                Assert.True(find < 500, "find ms: " + find);
                Assert.Equal(ReviewCache.DefaultCapacity, Directory.GetFiles(Paths.Reviews, "*.json").Length);
            }
        }
    }
}

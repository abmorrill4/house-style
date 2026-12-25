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
    /// What real models replied to the convert prompt (the trial-*.md fixtures, trimmed). A rule from the file is imported
    /// or listed with a reason, never dropped silently.
    /// </summary>
    public class RulesFileTrialTests
    {
        private const string Lead = "lead@example.com";
        private const string Head = "Type,Don't write,Write instead,Guideline,Bad example\n";

        private static RulesFileResult Reply(string name) { return RulesFile.TryRead(Path.Combine(Repo.Root, @"tests\fixtures\rules-files", name)); }
        private static RulesFileResult Csv(params string[] rows) { return RulesFile.TryReadText(Head + string.Join("\n", rows) + "\n"); }

        /// <summary>Writes the rules into a team guide that began as a copy of the starter rules, and lints with it.</summary>
        private static StyleEngine Guide(FakeWorkspace ws, IList<RuleCandidate> rules)
        {
            var guide = Files.TeamGuide(ws.Root);
            int added;
            GuideBuilder.AddToGuide(Team.Load(guide, null, Lead), rules, out added);
            Assert.Equal(rules.Count, added);
            return new StyleEngine(new[] { guide }, Repo.StyleGuide);
        }

        private static IList<LintHit> Lint(StyleEngine style, string text) { return style.Lint(new List<string> { text }, null, null); }

        [Fact]
        public void SymbolRules_AreNotTakenForRepeats_AndAreLeftForTheWriterToPick()
        {
            var r = Csv("Word,!,(delete),,", "Word,!!,(delete),,", "Word,&,,,", "Word,and/or,,,");
            Assert.Equal(new[] { "!", "!!", "&", "and/or" }, r.Rules.Select(c => c.Avoid).ToArray());
            Assert.All(r.Rules.Take(3), c => Assert.Contains("A Pattern row", c.Doubt));
            Assert.Null(r.Rules[3].Doubt);
            Assert.Equal(3, r.Notes.Count(n => n.Contains("only symbols")));
        }

        [Fact]
        public void AGeneralGuidelineAndItsException_AreBothKeptWithNoWarning()
        {
            var r = Reply("trial-disagreements.md");
            var pair = r.Rules.Where(c => c.Form == "guideline").ToList();
            Assert.Equal(2, pair.Count);
            Assert.All(pair, c => Assert.Null(c.Doubt));
        }

        [Fact]
        public void OppositeGuidelines_AreBothKeptAndReported()
        {
            var r = Csv("Guideline,,,Use the Oxford comma.,", "Guideline,,,Never use the Oxford comma.,");
            Assert.All(r.Rules, c => Assert.Contains("disagrees", c.Doubt));
            Assert.Contains(r.Notes, n => n.Contains("disagree. Both are in the list"));
        }

        [Fact]
        public void RowsThatReplaceTheSameWordsDifferently_AreBothKept()
        {
            var r = Csv("Word,log in,sign in,,", "Word,\"log in, login\",log on,,");
            Assert.Equal(2, r.Rules.Count);
            Assert.All(r.Rules, c => Assert.Contains("disagrees", c.Doubt));
        }

        [Fact]
        public void QuotationMarksAroundTheWords_AreLeftOut()
        {
            var r = Reply("trial-symbols-and-spaces.md");
            var rule = r.Rules.Single(c => c.Avoid == "as you know");
            Assert.Contains(r.Notes, n => n == "Line 4. The quotation marks around the words were left out.");
            Assert.Equal(new[] { "as you know" }, Csv("Word,\u201cas you know\u201d,,,").Rules.Select(c => c.Avoid).ToArray());
            using (var ws = FakeWorkspace.Empty())
                Assert.Contains(Lint(Guide(ws, new[] { rule }), "It fails, as you know."), h => h.Match == "as you know");
        }

        [Fact]
        public void SpacesInAPattern_SurviveTheGuide_AndSoDoTheExamples()
        {
            var r = RulesFile.TryReadText("| Type | Don't write | Write instead | Bad example |\n|---|---|---|---|\n| Pattern | \\.  \\S | | Save the file.  Then close it. |\n");
            var fromCsv = Csv("Pattern,\" {2,}\",,,Select  Save.");
            var rules = r.Rules.Concat(fromCsv.Rules).ToList();
            Assert.Equal(2, rules.Count);
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Guide(ws, rules);
                Assert.DoesNotContain(Lint(style, "Save the file. Then close it."), h => h.Match.StartsWith(". "));
                Assert.DoesNotContain(Lint(style, "Select Save."), h => h.Match == " ");
                Assert.Contains(Lint(style, "Save the file.  Then close it."), h => h.Match == ".  T");
                var examples = style.Compose(null).Layers.SelectMany(l => l.Rules).Select(x => x.Example).ToList();
                Assert.Contains("Save the file.  Then close it.", examples);
                Assert.Contains("Select  Save.", examples);
            }
        }

        [Fact]
        public void ALowercaseSpellingOfACapitalizedTerm_IsKept()
        {
            var r = Csv("Term,\"IOS, Ios\",iOS,,", "Term,ethernet,Ethernet,,", "Term,\"Work order, Work Order\",work order,,");
            Assert.Equal(new[] { "IOS, Ios", "ethernet", "Work Order" }, r.Rules.Select(c => c.Avoid).ToArray());
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Guide(ws, r.Rules);
                var hits = Lint(style, "Use IOS with the ethernet cable on Ethernet and iOS.");
                Assert.Contains(hits, h => h.Match == "IOS" && h.Replacement == "iOS");
                Assert.Contains(hits, h => h.Match == "ethernet" && h.Replacement == "Ethernet");
                Assert.DoesNotContain(hits, h => h.Match == "Ethernet" || h.Match == "iOS");
            }
        }

        [Theory]
        [InlineData("GitHub", "Github", "Use a GITHUB token and a git hub runner from Git Hub.", new[] { "GITHUB", "git hub", "Git Hub" })]
        [InlineData("Tidewell Pay", "Tidewell pay", "TidewellPay and tidewell pay take cards.", new[] { "TidewellPay", "tidewell pay" })]
        [InlineData("Wi-Fi", "wifi", "Join the WiFi or the Wi Fi.", new[] { "WiFi", "Wi Fi" })]
        public void ATermsUsualOtherSpellings_AreFlaggedToo(string term, string listed, string text, string[] wrong)
        {
            var r = Csv("Term," + listed + "," + term + ",,");
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Guide(ws, r.Rules);
                Assert.Equal(wrong.OrderBy(w => w), Lint(style, text).Select(h => h.Match).OrderBy(w => w));
                Assert.Empty(Lint(style, "Open " + term + " now."));
            }
        }

        [Fact]
        public void AnOrdinaryWordOrLowercaseTerm_KeepsOnlyTheSpellingsListed()
        {
            var r = Csv("Term,Ether net,Ethernet,,", "Term,signin,sign-in,,");
            Assert.Equal(new[] { "Ether net", "signin" }, r.Rules.Select(c => c.Avoid).ToArray());
        }

        [Fact]
        public void AWrongForm_DoesNotFlagAnotherRowsCorrectTerm()
        {
            var r = Csv("Term,Ledger,Northwind Ledger,,", "Term,Ledger cloud,Ledger Cloud,,");
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Guide(ws, r.Rules);
                Assert.DoesNotContain(Lint(style, "Sign in to Ledger Cloud."), h => h.Match == "Ledger");
                Assert.DoesNotContain(Lint(style, "Open Northwind Ledger."), h => h.Match == "Ledger");
                Assert.Contains(Lint(style, "Open Ledger now."), h => h.Match == "Ledger" && h.Replacement == "Northwind Ledger");
            }
        }

        [Fact]
        public void ATermAddedLater_IsNotFlaggedByARowAlreadyInTheGuide_WhenBothComeTogether()
        {
            var first = Csv("Term,Ledger cloud,Ledger Cloud,,");
            var later = Csv("Term,Ledger,Northwind Ledger,,");
            using (var ws = FakeWorkspace.Empty())
            {
                var guide = Files.TeamGuide(ws.Root);
                int added;
                GuideBuilder.AddToGuide(Team.Load(guide, null, Lead), first.Rules, out added);
                GuideBuilder.AddToGuide(Team.Load(guide, null, Lead), later.Rules, out added);
                var style = new StyleEngine(new[] { guide }, Repo.StyleGuide);
                Assert.DoesNotContain(Lint(style, "Sign in to Ledger Cloud."), h => h.Match == "Ledger");
            }
        }

        [Fact]
        public void AWordWrittenWithASentenceCapital_IsFlaggedMidSentenceToo()
        {
            var r = RulesFile.TryReadText("Type,Don't write,Write instead,Good example\n" +
                                          "Word,Navigate to,Go to,Go to Reports.\n" +
                                          "Word,Frobnicate,(delete),We fix it.\n" +
                                          "Word,Widget App,app,Open the app.\n" +
                                          "Word,Sprocket tool,Acme,We use Acme daily.\n");
            Assert.Equal(new[] { "navigate to", "frobnicate", "Widget App", "sprocket tool" }, r.Rules.Select(c => c.Avoid).ToArray());
            Assert.Equal(new[] { "go to", "(delete)", "app", "Acme" }, r.Rules.Select(c => c.Use).ToArray());
            using (var ws = FakeWorkspace.Empty())
                Assert.Equal("go to", Lint(Guide(ws, r.Rules), "Then navigate to Reports.").Single(h => h.Match == "navigate to").Replacement);
        }

        [Theory]
        [InlineData("Your one-click link expires.", false)]
        [InlineData("Then click it.", true)]
        [InlineData("A click-through rate.", true)]
        public void ASwappedWord_IsNotFlaggedAsTheEndOfACompound(string text, bool flagged)
        {
            var r = Csv("Word,Click,Select,,");
            using (var ws = FakeWorkspace.Empty())
                Assert.Equal(flagged, Lint(Guide(ws, r.Rules), text).Any(h => h.Match.ToLowerInvariant().StartsWith("click")));
        }

        [Fact]
        public void AName_IsFlaggedInAnyOtherCapitals_ButAnAcronymIsNot()
        {
            var r = Csv("Term,Postgres QL,PostgreSQL,,", "Term,Rest API,REST,,");
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Guide(ws, r.Rules);
                Assert.Equal("PostgreSQL", Lint(style, "Use PostGreSql now.").Single(h => h.Match == "PostGreSql").Replacement);
                Assert.DoesNotContain(Lint(style, "Use PostgreSQL and take a rest."), h => h.Match == "PostgreSQL" || h.Match == "rest");
                Assert.DoesNotContain(Lint(style, "See postgresql.conf."), h => h.Match == "postgresql");
            }
        }

        [Theory]
        [InlineData("It works!", true)]
        [InlineData("The formula uses != to compare values.", false)]
        public void ASymbolRule_LeavesOperatorsAlone(string text, bool flagged)
        {
            var r = Csv("Pattern,!,,,");
            using (var ws = FakeWorkspace.Empty())
                Assert.Equal(flagged, Lint(Guide(ws, r.Rules), text).Any(h => h.Match == "!"));
        }

        [Fact]
        public void AWordThatIsPartOfItsReplacement_IsATerm_SoTheReplacementPasses()
        {
            var r = Csv("Word,Ledger,Northwind Ledger,,");
            Assert.Equal("term", r.Rules.Single().Form);
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Guide(ws, r.Rules);
                Assert.DoesNotContain(Lint(style, "Open Northwind Ledger."), h => h.Match == "Ledger");
                Assert.Contains(Lint(style, "Open Ledger."), h => h.Match == "Ledger");
            }
        }

        [Fact]
        public void TheTeamsRow_BeatsAnUnchangedStarterRow()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var guide = Files.TeamGuide(ws.Root);
                var style = new StyleEngine(new[] { guide }, Repo.StyleGuide);
                var r = Csv("Word,whitelist,allow list,,");
                RulesFile.LeaveOutKnown(r, style, null);
                Assert.Equal("The starter rules suggest \"allowlist\". Your rule will be used instead.", r.Rules.Single().GuideNote);

                int added;
                GuideBuilder.AddToGuide(Team.Load(guide, null, Lead), r.Rules, out added);
                var fresh = new StyleEngine(new[] { guide }, Repo.StyleGuide);
                Assert.Equal("allow list", Lint(fresh, "Add it to the whitelist.").Single(h => h.Match == "whitelist").Replacement);
                Assert.DoesNotContain(fresh.Validate(null).Issues, i => i.Level == "error" && i.Message.Contains("whitelist"));

                var same = Csv("Word,whitelist,allowlist,,");
                RulesFile.LeaveOutKnown(same, new StyleEngine(new[] { Files.TeamGuide(Path.Combine(ws.Root, "other")) }, Repo.StyleGuide), null);
                Assert.Contains(same.Notes, n => n == "Row 2 was skipped. The starter rules already flag \"whitelist\" and suggest \"allowlist\".");
            }
        }

        [Fact]
        public void AnUnescapedPipeInAPattern_IsJoinedBackIntoThePattern()
        {
            var r = Reply("trial-luna-pipes.md");
            Assert.Equal(new[] { @"\b(?:IOS|Ios)\b", @"\b\d+(?:GB|MB)\b", @"^(?:There is|There are)\b" }, r.Rules.Select(c => c.Avoid).ToArray());
            Assert.Equal(3, r.Notes.Count(n => n.Contains("unescaped |")));

            var word = RulesFile.TryReadText("| Type | Don't write | Write instead | Level |\n|---|---|---|---|\n| Word | a|b | c | Warning |\n");
            Assert.Empty(word.Rules);
            Assert.Contains("Line 3 was skipped. It has more cells than the header. Write a | inside a cell as \\|.", word.Notes);
        }

        [Fact]
        public void APatternThatFailsItsOwnExamples_IsRepairedOrLeftForTheWriter()
        {
            var r = Reply("trial-luna-patterns.md");
            var spaces = r.Rules.Single(c => c.Bad == null && c.Example.StartsWith("The report is ready."));
            Assert.StartsWith(@"\. ", spaces.Avoid);   // one backslash before the period
            Assert.Null(spaces.Doubt);
            Assert.Contains(r.Notes, n => n.Contains("doubled backslashes"));
            Assert.Contains("doesn't match the bad example", r.Rules.Single(c => c.Avoid == @"\bethernet\b").Doubt);
            var both = RulesFile.TryReadText("Type,Don't write,Bad example,Good example\nPattern,!,Save it!!,Save it!\n");
            Assert.Contains("matches the good example", both.Rules.Single().Doubt);
        }

        [Fact]
        public void AWrongFormInsideTheRightOne_DoesNotFlagTheRightOne()
        {
            var r = Reply("trial-luna-patterns.md");
            var term = r.Rules.Single(c => c.Use == "Northwind Ledger");
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Guide(ws, new[] { term });
                Assert.DoesNotContain(Lint(style, "Open Northwind Ledger to continue."), h => h.Match == "Ledger");
                Assert.Contains(Lint(style, "Open Ledger to continue."), h => h.Match == "Ledger" && h.Replacement == "Northwind Ledger");
            }
        }

        [Fact]
        public void AReplyInACodeBlockWithProseAroundIt_Imports()
        {
            var r = Reply("trial-code-block.md");
            Assert.Equal(3, r.Rules.Count);
            var csv = RulesFile.TryReadText("Here you go.\n\n```\nType,Don't write,Write instead\nWord,frobnicate,adjust\n```\nAnything else?");
            Assert.Equal("frobnicate", csv.Rules.Single().Avoid);
        }

        [Fact]
        public void AReplyCutOffMidRow_ImportsTheCompleteRows_AndSaysSo()
        {
            var r = Reply("trial-cut-off.md");
            Assert.Equal(new[] { "click on", "tap on" }, r.Rules.Select(c => c.Avoid).ToArray());
            Assert.Contains("Line 5 was skipped. The file ends partway through a row.", r.Notes);
            var csv = RulesFile.TryReadText("```csv\nType,Don't write,Write instead\nWord,frobnicate,adjust\nWord,utili");
            Assert.Equal("frobnicate", csv.Rules.Single().Avoid);
            Assert.Contains("Row 3 was skipped. The file ends partway through a row.", csv.Notes);
        }
    }
}

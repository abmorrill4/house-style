using System;
using FlareAI.TestKit;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.Guide
{
    /// <summary>What a review of the import found: wrong flags in ordinary prose, lost rows and slow files.</summary>
    public class RulesFileReviewTests
    {
        private const string Lead = "lead@example.com";
        private const string Head = "Type,Don't write,Write instead,Guideline,Bad example\n";

        private static RulesFileResult Csv(params string[] rows) { return RulesFile.TryReadText(Head + string.Join("\n", rows) + "\n"); }

        private static StyleEngine Guide(FakeWorkspace ws, IList<RuleCandidate> rules)
        {
            var guide = Files.TeamGuide(ws.Root);
            int added;
            GuideBuilder.AddToGuide(Team.Load(guide, null, Lead), rules, out added);
            Assert.Equal(rules.Count, added);
            return new StyleEngine(new[] { guide }, Repo.StyleGuide);
        }

        private static IList<LintHit> Lint(StyleEngine style, string text) { return style.Lint(new List<string> { text }, null, null); }

        // ---- names keep their capitals -------------------------------------------------------------------------

        [Theory]
        [InlineData("Word,Office,Microsoft 365,,", "Contact your field office.", "Open Office now.", "Microsoft 365")]
        [InlineData("Word,Cellphone,Android,,", "Charge the cellphone.", "Open Cellphone now.", "Android")]
        [InlineData("Word,cellphone,iPhone,,", "Charge the phone.", "Charge the cellphone now.", "iPhone")]
        [InlineData("Word,Master,Primary,,", "Open the master page.", "Open Master now.", "Primary")]
        public void AWordRow_KeepsTheWritersCapitals(string row, string right, string wrong, string replacement)
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Guide(ws, Csv(row).Rules);
                Assert.DoesNotContain(Lint(style, right), h => h.Layer != "google");
                Assert.Contains(Lint(style, wrong), h => h.Replacement == replacement);
            }
        }

        [Fact]
        public void AWordWrittenWithACapital_IsMatchedAsWritten_AndTheWriterIsTold()
        {
            var r = Csv("Word,Navigate to,Go to,,");
            Assert.Equal("Navigate to", r.Rules.Single().Avoid);
            Assert.Equal("Go to", r.Rules.Single().Use);
            Assert.Contains(r.Notes, n => n == "Row 2. \"Navigate to\" is flagged only with that capital. Type it in small letters to flag it anywhere.");
        }

        [Theory]
        [InlineData("Term,SignIn,Sign In,,", "You can sign in with your password.")]
        [InlineData("Term,Helpdesk,Help Desk,,", "Call the help desk.")]
        [InlineData("Term,Onenote,OneNote,,", "Add just one note.")]
        [InlineData("Term,,OneNote,,", "Add just one note.")]
        [InlineData("Term,Action center,Action Center,,", "Every action center needs a phone.")]
        [InlineData("Term,Ledger,Northwind Ledger,,", "Open the general ledger.")]
        [InlineData("Word,Ledger,Northwind Ledger,,", "Open the general ledger.")]
        [InlineData("Term,Office,Microsoft 365,,", "Contact your field office.")]
        public void AName_DoesNotFlagOrdinaryWords(string row, string text)
        {
            using (var ws = FakeWorkspace.Empty())
                Assert.DoesNotContain(Lint(Guide(ws, Csv(row).Rules), text), h => h.Layer != "google");
        }

        [Theory]
        [InlineData("Sign In")]
        [InlineData("Help Desk")]
        [InlineData("Control Panel")]
        [InlineData("Windows")]
        public void ANameMadeOfOrdinaryWords_GetsNoSpellingsOfItsOwn(string term)
        {
            var r = Csv("Term,," + term + ",,");
            Assert.Empty(r.Rules);
            Assert.Contains(r.Notes, n => n.Contains("Add the other ways people write the term"));
        }

        [Fact]
        public void ACoinedName_IsFlaggedInOtherCapitals_ButNotSplit()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Guide(ws, Csv("Term,,GitHub,,").Rules);
                Assert.Equal(new[] { "github", "Github" }, Lint(style, "Use github and Github.").Select(h => h.Match).ToArray());
                Assert.Empty(Lint(style, "Open GitHub in the git hub."));
            }
        }

        [Fact]
        public void ATermRowTheGuideAlreadyHas_MatchesAsItDidBefore()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var guide = Files.TeamGuide(ws.Root);
                var written = new RuleCandidate { Kind = "notes", Form = "term", Avoid = "Postgres QL", Use = "PostgreSQL", Severity = "warning", Title = "PostgreSQL" };
                int added;
                GuideBuilder.AddToGuide(Team.Load(guide, null, Lead), new[] { written }, out added);
                var style = new StyleEngine(new[] { guide }, Repo.StyleGuide);
                Assert.DoesNotContain(Lint(style, "Use PostGreSql now."), h => h.Match == "PostGreSql");
            }
        }

        // ---- engine changes that lost real flags ---------------------------------------------------------------

        [Theory]
        [InlineData("Word,sync,synchronize,,", "Turn on auto-sync.", "sync")]
        [InlineData("Word,sync,synchronize,,", "Re-sync the device.", "sync")]
        public void AWordRule_FiresAfterAHyphen(string row, string text, string match)
        {
            using (var ws = FakeWorkspace.Empty())
                Assert.Contains(Lint(Guide(ws, Csv(row).Rules), text), h => h.Match == match);
        }

        [Theory]
        [InlineData("Wait.Web site owners agree.", "Web site", "Word,Web site,website,,")]
        [InlineData("Set the e-mail.address field.", "e-mail", null)]
        public void ARespelling_IsFlaggedNextToADot(string text, string match, string row)
        {
            using (var ws = FakeWorkspace.Empty())
                Assert.Contains(Lint(row == null ? new StyleEngine(new[] { Files.TeamGuide(ws.Root) }, Repo.StyleGuide) : Guide(ws, Csv(row).Rules), text), h => h.Match == match);
        }

        // ---- every row is accounted for ------------------------------------------------------------------------

        private static void Accounted(RulesFileResult r, int rows)
        {
            Assert.Equal(rows, r.Rows);
            Assert.Equal(r.Rows, r.Rules.Count + r.NotImported.Count);
            Assert.All(r.NotImported, x => Assert.NotEmpty(x.Value));
        }

        [Fact]
        public void ABlankLineInsideAMarkdownTable_LosesNoRows()
        {
            var r = RulesFile.TryReadText("| Type | Don't write | Write instead |\n|---|---|---|\n| Word | a1 | b |\n| Word | a2 | b |\n\n| Word | a3 | b |\n| Word | a4 | b |\n\n\n| Word | a5 | b |\n");
            Assert.Equal(5, r.Rules.Count);
            Accounted(r, 5);
        }

        [Fact]
        public void ARowAfterProse_IsListedAsNotImported()
        {
            var r = RulesFile.TryReadText("| Type | Don't write | Write instead |\n|---|---|---|\n| Word | a1 | b |\nAnd one more:\n| Word | a2 | b |\n");
            Assert.Single(r.Rules);
            Assert.Contains(r.Notes, n => n.StartsWith("Line 5 was skipped."));
            Accounted(r, 2);
        }

        [Fact]
        public void ASecondCodeBlock_IsRead()
        {
            var r = RulesFile.TryReadText("Here.\n```csv\nType,Don't write,Write instead\nWord,a1,b\n```\nMore.\n```csv\nWord,a2,b\n```\n```csv\nType,Don't write,Write instead\nWord,a3,b\n```\n");
            Assert.Equal(new[] { "a1", "a2", "a3" }, r.Rules.Select(c => c.Avoid).ToArray());
            Accounted(r, 3);
        }

        [Theory]
        [InlineData("Word,a1,b\nWord,\"a2,b\nWord,a3,b\nWord,a4,b\n", 4, 3)]
        [InlineData("Word,a1,b\nWord,\"a2,b\nWord,a3,b\nWord,\"a4\",b\n", 4, 3)]
        [InlineData("Word,a1,b\nWord,\"a2\" x,b\nWord,a3,b\n", 3, 2)]
        public void AnUnclosedQuote_CostsOnlyItsOwnRow(string rows, int total, int loaded)
        {
            var r = RulesFile.TryReadText("Type,Don't write,Write instead\n" + rows);
            Assert.Equal(loaded, r.Rules.Count);
            Assert.Contains(r.Notes, n => n.StartsWith("Row 3 was skipped.") && n.Contains("quotation mark"));
            Accounted(r, total);
        }

        [Fact]
        public void HostileRows_AreAllAccountedFor()
        {
            Accounted(Csv("Word,a,b", ",,,,", "Word,,,,", "Nonsense,a,b", "Word,=cmd(),b", "Word,a,b", "Word,a,b", "Word,x,y,,,,,,"), 7);
            var many = new StringBuilder(Head);
            for (var i = 0; i < 2300; i++) many.Append("Word,w").Append(i).Append(",b,,\n");
            var r = RulesFile.TryReadText(many.ToString());
            Accounted(r, 2300);
            Assert.Contains(r.Notes, n => n.Contains("300 rows"));
        }

        [Fact]
        public void EverySavedReply_AccountsForEveryRow()
        {
            var files = Directory.GetFiles(Path.Combine(Repo.Root, @"tests\fixtures\rules-files"))
                .Concat(new[] { "luna", "sonnet" }.SelectMany(m => Directory.GetFiles(Path.Combine(Repo.Root, @"tools\FlareAI.ConvertScore\cache", m), "*.md")))
                .ToList();
            var read = 0;
            foreach (var f in files)
            {
                var r = RulesFile.TryRead(f);
                if (r == null) continue;
                read++;
                Assert.True(r.Rows == r.Rules.Count + r.NotImported.Count, f);
                var lines = File.ReadAllLines(f);
                if (f.EndsWith(".md") && lines.Count(l => l.TrimStart().StartsWith("|")) > 2)
                {
                    var rows = lines.Select(l => l.Trim()).Where(l => l.StartsWith("|") && !Regex.IsMatch(l, @"^[|\s:-]+$")).Count();
                    Assert.True(r.Rows >= rows - 2 && r.Rows <= rows, f + " " + r.Rows + " of " + rows);
                }
            }
            Assert.True(read > 20);
        }

        /// <summary>Every line that isn't blank is a heading row, a row, or listed as not read.</summary>
        private static void EveryLine(string text, RulesFileResult r)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var written = Enumerable.Range(1, lines.Length).Where(n => lines[n - 1].Trim().Length > 0).ToList();
            var told = r.HeaderLines.Concat(r.RowLines).Concat(r.LinesNotRead).ToList();
            Assert.Equal(told.Count, told.Distinct().Count());
            Assert.Equal(written, told.Where(n => lines[n - 1].Trim().Length > 0).OrderBy(n => n).ToList());
            Assert.Equal(r.Rows, r.Rules.Count + r.NotImported.Count);
        }

        [Theory]
        // A second code block with its own headings and another delimiter.
        [InlineData("```\nType,Don't write,Write instead\nWord,aaa,b\n```\n```\nType;Don't write;Write instead\nWord;ccc;d\n```\n", 2, 2)]
        // The same without its headings. The row can't be read, and says so.
        [InlineData("```\nType,Don't write,Write instead\nWord,aaa,b\n```\n```\nWord;ccc;d\n```\n", 1, 2)]
        // A heading inside a block.
        [InlineData("```\nType,Don't write,Write instead\nWord,aaa,b\n```\n```\n# Part 2\nWord,ccc,d\n```\n", 2, 2)]
        [InlineData("```\n# My rules\nType,Don't write,Write instead\nWord,aaa,b\n# Part 2\nWord,ccc,d\n```\n", 2, 2)]
        [InlineData("Here you are.\n\n```csv\nType,Don't write,Write instead\nWord,aaa,b\n```\n\nThat's all, thanks.\n", 1, 1)]
        // Tables without edge pipes.
        [InlineData("Type | Don't write | Write instead\n--- | --- | ---\nWord | aaa | b\n\nWord | eee\n", 1, 2)]
        [InlineData("Type | Don't write | Write instead\n--- | --- | ---\nWord | aaa | b\nAnd then\nWord | eee | f\n", 1, 2)]
        [InlineData("| Type | Don't write | Write instead |\n|---|---|---|\n| Word | aaa | b |\n\n## More\n\nType;Don't write;Write instead\nWord;ccc;d\n", 1, 2)]
        public void EveryLineOfAFile_IsAccountedFor(string text, int rules, int rows)
        {
            var r = RulesFile.TryReadText(text);
            Assert.Equal(rules, r.Rules.Count);
            Assert.Equal(rows, r.Rows);
            EveryLine(text, r);
        }

        [Fact]
        public void EverySavedReply_AccountsForEveryLine()
        {
            var files = Directory.GetFiles(Path.Combine(Repo.Root, @"tests\fixtures\rules-files"))
                .Concat(new[] { "luna", "sonnet" }.SelectMany(m => Directory.GetFiles(Path.Combine(Repo.Root, @"tools\FlareAI.ConvertScore\cache", m), "*.md")));
            foreach (var f in files)
            {
                var text = File.ReadAllText(f).TrimStart('\uFEFF');
                var r = RulesFile.TryReadText(text);
                if (r != null) EveryLine(text, r);
            }
        }

        // ---- text inside a team term ----------------------------------------------------------------------------

        private static StyleEngine Existing(FakeWorkspace ws, params RuleCandidate[] rules)
        {
            var guide = Files.TeamGuide(ws.Root);
            int added;
            GuideBuilder.AddToGuide(Team.Load(guide, null, Lead), rules, out added);
            return new StyleEngine(new[] { guide }, Repo.StyleGuide);
        }

        private static RuleCandidate Row(string form, string avoid, string use)
        {
            return new RuleCandidate { Kind = "notes", Form = form, Avoid = avoid, Use = use, Severity = "warning", Title = avoid };
        }

        [Fact]
        public void APartOfATerm_IsStillFlaggedOnItsOwn()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Existing(ws, Row("term", "PowerPoint", "Microsoft PowerPoint"));
                Assert.Contains(Lint(style, "Open powerpoint now."), h => h.Match == "powerpoint");
                Assert.DoesNotContain(Lint(style, "Open Microsoft PowerPoint now."), h => h.Layer == "company");
            }
        }

        [Fact]
        public void AWordRow_StillFlagsAWrongCapitalOfATerm()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Existing(ws, Row("word", "IOS", "Apple software"), Row("term", "i OS", "iOS"));
                Assert.Contains(Lint(style, "Update IOS now."), h => h.Match == "IOS");
            }
        }

        [Theory]
        [InlineData("control panel", "Settings")]
        [InlineData("panel", "(delete)")]
        [InlineData("control", "")]
        public void TextInsideATeamTerm_GetsNoFlagFromAWordRow(string avoid, string use)
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var style = Existing(ws, Row("word", avoid, use), Row("term", "Northwind console", "Northwind Control Panel"));
                Assert.DoesNotContain(Lint(style, "Open the Northwind Control Panel."), h => h.Layer == "company");
            }
        }

        // ---- messages and disagreements ------------------------------------------------------------------------

        [Theory]
        [InlineData(",", "comma")]
        [InlineData(";", "semicolon")]
        [InlineData("\t", "tab")]
        public void ARowWithAnExtraCell_NamesTheFilesOwnSeparator(string separator, string name)
        {
            var r = RulesFile.TryReadText(string.Join(separator, "Type", "Don't write", "Write instead") + "\n" + string.Join(separator, "Word", "a", "b", "c") + "\n");
            var note = r.Notes.Single(n => n.StartsWith("Row 2"));
            Assert.Contains(name, note);
            Assert.DoesNotContain("|", note);
        }

        [Fact]
        public void ARemovedRow_TakesItsDisagreementWithIt()
        {
            using (var ws = FakeWorkspace.Empty())
            {
                var style = new StyleEngine(new[] { Files.TeamGuide(ws.Root) }, Repo.StyleGuide);
                var r = Csv("Word,whitelist,allowlist,,", "Word,whitelist,safe list,,");
                Assert.Equal(2, r.Rules.Count);
                Assert.All(r.Rules, c => Assert.NotNull(c.Doubt));
                RulesFile.LeaveOutKnown(r, style, null);
                Assert.Null(r.Rules.Single().Doubt);
                Assert.DoesNotContain(r.Notes, n => n.Contains("disagree"));
            }
        }

        [Fact]
        public void UseAndAvoidContractions_Disagree()
        {
            var r = Csv("Guideline,,,Use contractions.,", "Guideline,,,Avoid contractions.,");
            Assert.Equal(2, r.Rules.Count);
            Assert.All(r.Rules, c => Assert.Contains("disagrees", c.Doubt));
        }

        [Fact]
        public void ImportingAFile_CountsAddUp_AndListedRulesAreCompared()
        {
            var listed = Csv("Word,a1,b").Rules;
            var sources = new[]
            {
                new NoteSource { Name = "one.csv", Text = Head + "Word,a1,b\nWord,a2,b\nWord,a2,b\n" },
                new NoteSource { Name = "two.csv", Text = Head + "Word,a1,c\n" },
                new NoteSource { Name = "Pasted text", Text = "Write short sentences." },
            };
            var load = RulesFileLoad.Run(sources, listed, null, null);
            Assert.Equal(2, load.Files);
            Assert.Equal(4, load.Rules.Count + load.NotImported);
            Assert.Equal(new[] { "a2", "a1" }, load.Rules.Select(c => c.Avoid).ToArray());
            Assert.Same(listed[0], load.Disputed.Single());
            Assert.Contains("disagrees", load.Rules[1].Doubt);
            Assert.Contains(load.Notes, n => n == "one.csv. Row 2 was skipped. It's already in the list.");
            Assert.Equal("Pasted text", load.Rest.Single().Name);
        }

        // ---- speed -------------------------------------------------------------------------------------------

        [Fact]
        public void TwoThousandGuidelines_LoadQuickly()
        {
            var csv = new StringBuilder(Head);
            for (var i = 0; i < 2000; i++) csv.Append("Guideline,,,").Append(i % 2 == 0 ? "Use" : "Avoid").Append(" the widget number ").Append(i / 2).Append(" in every report.,\n");
            RulesFileResult r = null;
            TimeSpan cpu;
            using (var ws = FakeWorkspace.Empty())
                cpu = CpuTime.Of(() =>
                {
                    r = RulesFile.TryReadText(csv.ToString());
                    RulesFile.LeaveOutKnown(r, new StyleEngine(new[] { Files.TeamGuide(ws.Root) }, Repo.StyleGuide), null);
                });
            Assert.True(cpu.TotalSeconds < 20, cpu.ToString());
            Assert.Equal(2000, r.Rules.Count);
        }

        [Theory]
        [InlineData("a|b{0}\n-|-\n")]
        [InlineData("a|b\n-{0}x\n")]
        [InlineData("{0}a|b\n{0}-|-{0}x\n")]
        [InlineData("| Type | Don't write | Write instead |\n|---|---|---|\n| Word | <{0} | **{0} |\n")]
        public void ALongRunOfSpaces_DoesNotFreeze(string shape)
        {
            var text = string.Format(shape, new string(' ', 200000));
            var cpu = CpuTime.Of(() => RulesFile.TryReadText(text));
            Assert.True(cpu.TotalSeconds < 5, cpu.ToString());
        }
    }
}

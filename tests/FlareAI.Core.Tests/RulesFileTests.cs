using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using FlareAI.Core.Style;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>Rules files: the template's three forms, every rule type, forgiving headings and hostile cells.</summary>
    public class RulesFileTests
    {
        private const string Header = "Type,Don't write,Write instead,Guideline,Level,Reason,Bad example,Good example,Source sentence\n";

        private static string Templates { get { return Path.Combine(Repo.Root, @"src\FlareAI.Flare\Templates"); } }
        private static string Fixture(string name) { return Path.Combine(Repo.Root, @"tests\fixtures\rules-files", name); }

        private static RulesFileResult Csv(params string[] rows) { return RulesFile.TryReadText(Header + string.Join("\n", rows) + "\n"); }

        private static string Markdown(params string[] rows)
        {
            return "| Type | Don't write | Write instead | Guideline | Level |\n|---|---|---|---|---|\n" + string.Join("\n", rows) + "\n";
        }

        private static byte[] Xlsx(params string[] rows) { return RulesTemplate.Workbook(Header + string.Join("\n", rows) + "\n", "Instructions"); }

        private const string WordRow = "Word,utilize,use,,Error,Plain words.,Utilize it.,Use it.,";
        private const string TermRow = "Term,e-mail,email,,Warning,,Send an e-mail.,Send an email.,";
        private const string GuideRow = "Guideline,,,Write in the second person.,Suggestion,,The user saves.,You save.,";
        private const string PatternRow = @"Pattern,\b\d+GB\b,,,Warning,Add a space.,It is 5GB.,It is 5 GB.,";

        // ---- forms and rule types -----------------------------------------------------------------------------

        public static IEnumerable<object[]> Forms()
        {
            yield return new object[] { "csv" };
            yield return new object[] { "md" };
            yield return new object[] { "xlsx" };
        }

        [Theory]
        [MemberData("Forms")]
        public void EveryForm_ReadsEveryRuleType(string form)
        {
            var r = form == "csv" ? Csv(WordRow, TermRow, GuideRow, PatternRow)
                  : form == "xlsx" ? RulesFile.TryReadBytes(Xlsx(WordRow, TermRow, GuideRow, PatternRow))
                  : RulesFile.TryReadText(Markdown("| Word | utilize | use | | Error |", "| Term | e-mail | email | | |",
                                                   "| Guideline | | | Write in the second person. | Suggestion |", @"| Pattern | `\b\d+GB\b` | | | |"));
            Assert.NotNull(r);
            Assert.Equal(new[] { "word", "term", "guideline", "pattern" }, r.Rules.Select(c => c.Form).ToArray());
            var word = r.Rules[0];
            Assert.Equal("utilize", word.Avoid);
            Assert.Equal("use", word.Use);
            Assert.Equal("error", word.Severity);
            Assert.StartsWith("e-mail", r.Rules[1].Avoid);
            Assert.Equal("email", r.Rules[1].Use);
            Assert.Equal("Write in the second person.", r.Rules[2].Text);
            Assert.False(r.Rules[2].IsRow);
            Assert.Equal("suggestion", r.Rules[2].Severity);
            Assert.Equal(@"\b\d+GB\b", r.Rules[3].Avoid);
        }

        [Fact]
        public void APatternWithAPipe_IsOneCellInMarkdown()
        {
            var r = RulesFile.TryReadText(Markdown(@"| Pattern | (?:higher\|above) | | | |"));
            Assert.Equal("(?:higher|above)", r.Rules.Single().Avoid);
        }

        [Fact]
        public void TermWithNoOtherSpellings_FlagsOtherCapitals()
        {
            var r = Csv("Term,,GitHub,,,,,,");
            Assert.Equal("Github, GITHUB, github, Git Hub, git hub", r.Rules.Single().Avoid);
        }

        [Fact]
        public void Headings_AreForgiving_AndUnknownColumnsAreReported()
        {
            var r = RulesFile.TryReadText(" rule_TYPE ; Do NOT use;Prefer;SEVERITY;Owner\nreplacement;utilize;use;tip;Dana\n");
            var c = r.Rules.Single();
            Assert.Equal("utilize", c.Avoid);
            Assert.Equal("use", c.Use);
            Assert.Equal("suggestion", c.Severity);
            Assert.Contains(r.Notes, n => n.Contains("\"Owner\""));
        }

        [Fact]
        public void CsvQuotes_TabsAndFences_AreRead()
        {
            var r = RulesFile.TryReadText("```csv\n" + Header + "Word,\"a, b\",c,,,\"He said \"\"no\"\".\",,,\n```\n");
            Assert.Equal("a, b", r.Rules.Single().Avoid);
            Assert.Equal("He said \"no\".", r.Rules.Single().Why);
            var tabs = RulesFile.TryReadText("Type\tDon't write\tWrite instead\nWord\tutilize\tuse\n");
            Assert.Equal("use", tabs.Rules.Single().Use);
        }

        [Fact]
        public void TheThreeFilledExamples_ReadWithoutProblems()
        {
            var software = RulesFile.TryRead(Fixture("software-ai-reply.md"));
            Assert.Equal(7, software.Rules.Count);
            Assert.Equal("Please select Save.", software.Rules[2].Example.Replace("**", ""));
            Assert.DoesNotContain(software.Notes, n => n.Contains("skipped"));

            var health = RulesFile.TryRead(Fixture("health-team.csv"));
            Assert.Equal(new[] { "word", "term", "word", "guideline" }, health.Rules.Select(c => c.Form).ToArray());
            Assert.Equal(new[] { "The column \"Owner\" isn't one House Style knows, so it wasn't read.", "A good example on a Word, Term or Pattern row isn't saved yet." }, health.Notes.ToArray());

            var finance = RulesFile.TryRead(Fixture("finance-excel-export.csv"));
            Assert.Equal(4, finance.Rules.Count);
            Assert.All(finance.Notes, n => Assert.EndsWith("saved yet.", n));
        }

        [Fact]
        public void FieldsThatArentSavedYet_AreSaidSo()
        {
            var r = Csv(WordRow, GuideRow);
            Assert.Contains("A guideline's level and reason aren't saved yet.", r.Notes);
            Assert.Contains("A good example on a Word, Term or Pattern row isn't saved yet.", r.Notes);
            Assert.Empty(Csv("Word,utilize,use,,,,,,", "Guideline,,,Write in the second person.,Warning,,The user saves.,You save.,").Notes);
        }

        // ---- documents that aren't rules files ------------------------------------------------------------------

        [Theory]
        [InlineData("We write sign in, never log in. Keep steps short.")]
        [InlineData("Name, Email\nDana, d@example.com\n")]
        [InlineData("# Style guide\nIntro one.\nIntro two.\nIntro three.\nIntro four.\n| Avoid | Use |\n|---|---|\n| utilize | use |\n")]
        public void OrdinaryNotes_AreNotARulesFile(string text)
        {
            Assert.Null(RulesFile.TryReadText(text));
        }

        [Fact]
        public void AShortAvoidUseTable_IsARulesFile()
        {
            var r = RulesFile.TryReadText("| Avoid | Use |\n|---|---|\n| utilize | use |\n");
            Assert.Equal("word", r.Rules.Single().Form);
        }

        // ---- hostile input ----------------------------------------------------------------------------------------

        [Theory]
        [InlineData("Word,<script>alert(1)</script>,x,,,,,,")]
        [InlineData("Word,a,<img src=x onerror=alert(1)>,,,,,,")]
        [InlineData("Guideline,,,Use <b>bold</b> for buttons.,,,,,")]
        [InlineData("Word,a,b,,,,<!-- x -->,,")]
        [InlineData("Word,&nbsp;,b,,,,,,")]
        [InlineData("Word,=cmd|' /C calc'!A0,b,,,,,,")]
        [InlineData("Word,a,=HYPERLINK(\"http://x\"),,,,,,")]
        [InlineData("Word,a,@SUM(A1),,,,,,")]
        [InlineData("Word,a,+SUM(A1),,,,,,")]
        [InlineData("Word,a,-cmd|x!A0,,,,,,")]
        [InlineData("Pattern,(unclosed,,,,,,,")]
        [InlineData("Pattern,a*,,,,,,,")]
        [InlineData("Pattern,<br>,,,,,,,")]
        [InlineData("Guideline,,,Bad: not a guideline.,,,,,")]
        [InlineData("Banana,a,b,,,,,,")]
        [InlineData("Word,,b,,,,,,")]
        [InlineData("Word,same,Same,,,,,,")]
        public void ABadRow_IsSkippedWithItsRowNumber(string row)
        {
            var r = Csv(row);
            Assert.Empty(r.Rules);
            Assert.StartsWith("Row 2 was skipped.", r.Notes.Single());
        }

        [Fact]
        public void WordsThatStartWithASign_AreJustText()
        {
            Assert.Equal("-ise", Csv("Word,-ise,-ize,,,,,,").Rules.Single().Avoid);
        }

        [Fact]
        public void PathsAndLinks_AreOnlyText()
        {
            var r = Csv(@"Word,\\server\share\x,C:\Windows\win.ini,,,,,,..\..\secret.txt");
            var c = r.Rules.Single();
            Assert.Equal(@"\\server\share\x", c.Avoid);
            Assert.Equal(@"..\..\secret.txt", c.Quote);
            var link = Csv("Word,[utilize](file://server/x),use,,,,,,");
            Assert.Equal("utilize", link.Rules.Single().Avoid);
        }

        [Fact]
        public void HugeCells_AreRefusedOrCut()
        {
            var big = new string('x', 200000);
            Assert.Empty(Csv("Word," + big + ",y,,,,,,").Rules);
            Assert.Empty(Csv("Guideline,,," + big + ",,,,,").Rules);
            var reason = Csv("Word,a,b,,," + big + ",,,");
            Assert.Equal(RulesFile.MaxTextChars, reason.Rules.Single().Why.Length);
            Assert.Contains(reason.Notes, n => n.Contains("cut"));
        }

        [Fact]
        public void AHundredThousandRows_StopAtTheCapAndSaySo()
        {
            var sb = new StringBuilder(Header);
            for (var i = 0; i < 100000; i++) sb.Append("Word,w").Append(i).Append(",x\n");
            var clock = Stopwatch.StartNew();
            var r = RulesFile.TryReadText(sb.ToString());
            Assert.Equal(RulesFile.MaxRules, r.Rules.Count);
            Assert.Contains(r.Notes, n => n.Contains("Only the first 2000 rules"));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60));
        }

        [Fact]
        public void AnExcelFormula_IsRefused()
        {
            var bytes = Xlsx("Word,a,b,,,,,,");
            var text = Encoding.UTF8.GetString(bytes);
            Assert.Contains("<t xml:space=\"preserve\">b</t></is></c>", text);
            // Rewrite the workbook with a formula in the Write instead cell.
            var zipped = new MemoryStream();
            using (var source = new ZipArchive(new MemoryStream(bytes)))
            using (var target = new ZipArchive(zipped, ZipArchiveMode.Create, true))
                foreach (var e in source.Entries)
                {
                    string xml;
                    using (var reader = new StreamReader(e.Open())) xml = reader.ReadToEnd();
                    xml = xml.Replace("<is><t xml:space=\"preserve\">b</t></is></c>", "<f>1+1</f><is><t>b</t></is></c>");
                    using (var writer = new StreamWriter(target.CreateEntry(e.FullName).Open(), new UTF8Encoding(false))) writer.Write(xml);
                }
            var r = RulesFile.TryReadBytes(zipped.ToArray());
            Assert.Empty(r.Rules);
            Assert.Contains("formula", r.Notes.Single());
        }

        [Fact]
        public void DamagedOrOtherZips_AreNotARulesFile()
        {
            Assert.Null(RulesFile.TryReadBytes(new byte[] { (byte)'P', (byte)'K', 3, 4, 1, 2, 3 }));
            Assert.Null(RulesFile.TryReadBytes(Encoding.ASCII.GetBytes("%PDF-1.7 Type,Avoid,Write")));
        }

        [Fact]
        public void RepeatedRows_AreReported()
        {
            var r = Csv("Word,utilize,use,,,,,,", "Word,Utilize,use,,,,,,");
            Assert.Single(r.Rules);
            Assert.Equal("Row 3 was skipped. It repeats row 2.", r.Notes.Single());
        }

        // ---- the template -------------------------------------------------------------------------------------

        [Fact]
        public void TheSavedTemplate_IsAWorkbookExcelOpens_AndItsExampleRowsAreSkipped()
        {
            var path = Path.Combine(Path.GetTempPath(), "hs-template-" + Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                RulesTemplate.Save(Templates, path);
                using (var zip = ZipFile.OpenRead(path))
                {
                    var parts = zip.Entries.ToDictionary(e => e.FullName, e => { using (var s = e.Open()) return XDocument.Load(s); });
                    XNamespace types = "http://schemas.openxmlformats.org/package/2006/content-types";
                    XNamespace rels = "http://schemas.openxmlformats.org/package/2006/relationships";
                    foreach (var o in parts["[Content_Types].xml"].Root.Elements(types + "Override"))
                        Assert.Contains(((string)o.Attribute("PartName")).TrimStart('/'), parts.Keys);
                    foreach (var rel in parts["xl/_rels/workbook.xml.rels"].Root.Elements(rels + "Relationship"))
                        Assert.Contains("xl/" + (string)rel.Attribute("Target"), parts.Keys);
                    Assert.Contains("_rels/.rels", parts.Keys);
                    XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                    Assert.Equal(new[] { "Rules", "Instructions" }, parts["xl/workbook.xml"].Descendants(main + "sheet").Select(s => (string)s.Attribute("name")).ToArray());
                    // Excel is strict about the order of a sheet's elements.
                    Assert.Equal(new[] { "sheetViews", "cols", "sheetData", "dataValidations" }, parts["xl/worksheets/sheet1.xml"].Root.Elements().Select(e => e.Name.LocalName).ToArray());
                }
                var text = NoteText.ReadFile(path);
                Assert.Contains("Type | Don't write | Write instead", text);
                var r = RulesFile.TryRead(path);
                Assert.Empty(r.Rules);
                Assert.Equal("4 template example rows were skipped.", r.Notes.Single());
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void TheTemplatesExamples_AreValidRules()
        {
            var csv = File.ReadAllText(Path.Combine(Templates, RulesTemplate.CsvFile)).Replace(RulesFile.ExampleMarker, "");
            var r = RulesFile.TryReadText(csv);
            Assert.Equal(new[] { "word", "term", "guideline", "pattern" }, r.Rules.Select(c => c.Form).ToArray());
            Assert.All(r.Notes, n => Assert.EndsWith("saved yet.", n));
        }

        [Fact]
        public void GuidelinesWhoseExamplesSayTheOpposite_AreBothHeldForTheWriter()
        {
            var r = Csv("Guideline,,,Write headings in Title Case.,,,Set up your account,Set Up Your Account,",
                        "Guideline,,,Write headings in sentence case.,,,Set Up Your Account,Set up your account,");
            Assert.All(r.Rules, c => Assert.NotNull(c.Doubt));
            Assert.Contains("Row 2 and row 3 disagree. Both are in the list, so select the one you want.", r.Notes);
        }

        [Fact]
        public void GuidelinesAboutDifferentThings_AreNotHeld_WhenTheyShareAnExample()
        {
            var r = Csv("Guideline,,,Use contractions.,,,Do not stop.,Don't stop.,",
                        "Guideline,,,Spell out warnings in full.,,,Don't stop.,Do not stop.,");
            Assert.All(r.Rules, c => Assert.Null(c.Doubt));
        }

        [Fact]
        public void RowsThatSwapTheSameWordsBothWays_AreBothHeldForTheWriter()
        {
            var r = Csv("Word,select,click,,,,,,", "Word,click,select,,,,,,");
            Assert.All(r.Rules, c => Assert.NotNull(c.Doubt));
        }

        [Fact]
        public void TermRowsForTheSameTerm_AreNotHeld()
        {
            var r = Csv("Term,Ledger,Northwind Ledger,,,,,,", "Term,NorthWind,Northwind Ledger,,,,,,",
                        "Guideline,,,Use sentence case in headings.,,,Set Up Alerts,Set up alerts,",
                        "Guideline,,,Omit end punctuation from headings.,,,Set up alerts.,Set up alerts,");
            Assert.All(r.Rules, c => Assert.Null(c.Doubt));
        }

        [Theory]
        [InlineData("Omit the Oxford comma on marketing pages.")]
        [InlineData("Do not use the Oxford comma in UI text.")]
        [InlineData("Omit the Oxford comma except in legal notices.")]
        public void ARuleForOnePlace_DoesNotDisagreeWithTheGeneralRule(string exception)
        {
            var r = Csv("Guideline,,,Use the Oxford comma.,,,\"One, two, and three.\",\"One, two and three.\",",
                        "Guideline,,," + exception + ",,,\"One, two and three.\",\"One, two, and three.\",");
            Assert.All(r.Rules, c => Assert.Null(c.Doubt));
        }

        [Fact]
        public void ThePrompt_NamesEveryColumn_AndTheDocsPageShowsIt()
        {
            var prompt = RulesTemplate.Prompt(Templates).Replace("\r\n", "\n").Trim();
            foreach (var column in File.ReadLines(Path.Combine(Templates, RulesTemplate.CsvFile)).First().Split(','))
                Assert.Contains("| " + column + " |", prompt);
            var page = File.ReadAllText(Path.Combine(Repo.Root, @"docs-site\src\content\docs\team-style-guide\bring-in-an-existing-guide.md")).Replace("\r\n", "\n");
            Assert.Contains(prompt, page);
        }
    }
}

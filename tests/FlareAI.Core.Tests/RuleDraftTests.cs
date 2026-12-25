using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>Add Rule: every kind of rule is written into a guide topic and read back the same.</summary>
    public sealed class RuleDraftTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "rules-" + Guid.NewGuid().ToString("N"));
        private string Topic { get { return Path.Combine(_root, GuideBuilder.ContentTopic); } }

        public RuleDraftTests() { Directory.CreateDirectory(_root); }
        public void Dispose() { Directory.Delete(_root, true); }

        private static RuleDraft Word()
        {
            return new RuleDraft
            {
                Form = RuleForms.Word, Words = "utilize, utilise", Use = "use", Level = "error", Why = "Plain words.",
                Bad = "Utilize the button.", Good = "Use the button."
            };
        }

        private static RuleDraft Term()
        {
            return new RuleDraft { Form = RuleForms.Term, Words = "Share Point, share-point", Use = "SharePoint", Why = "Product name.", Bad = "Open Sharepoint.", Good = "Open SharePoint." };
        }

        private static RuleDraft Pattern()
        {
            return new RuleDraft { Form = RuleForms.Pattern, Pattern = @"\b\d+ ?x ?\d+\b", Use = "", Level = "suggestion", Why = "Use the multiplication sign.", Bad = "A 4 x 4 grid.", Good = "A 4 by 4 grid." };
        }

        private static RuleDraft Guideline()
        {
            return new RuleDraft { Form = RuleForms.Guideline, Text = "Lead each step with the goal.", Level = "error", Why = "Readers scan.", Bad = "Click Save to keep it.", Good = "To keep it, click Save." };
        }

        private GuideLayer Load() { return GuideLayer.Load(_root, "company"); }

        private GuideRule Only() { return Load().Items.Single(); }

        private RuleDraft ReadBack(GuideRule item) { return Load().ReadRule(item.Id, item.Source, item.Text); }

        private static string Shape(RuleDraft d)
        {
            return string.Join("|", d.Form, d.Words, d.Use, d.Pattern, d.Text, d.Level, d.Why, d.Bad, d.Good, string.Join(",", d.Topics.ToArray()));
        }

        public static IEnumerable<object[]> Kinds()
        {
            foreach (var d in new[] { Word(), Term(), Pattern(), Guideline() })
            {
                yield return new object[] { d.Form, false };
                yield return new object[] { d.Form, true };
            }
        }

        private static RuleDraft Of(string form, bool scoped)
        {
            var d = form == RuleForms.Term ? Term() : form == RuleForms.Pattern ? Pattern() : form == RuleForms.Guideline ? Guideline() : Word();
            if (scoped) d.Topics = new List<string> { "Audience.Admin", "Default.ScreenOnly" };
            return d;
        }

        [Theory]
        [MemberData(nameof(Kinds))]
        public void EveryKindReadsBackAsItWasWritten(string form, bool scoped)
        {
            var draft = Of(form, scoped);
            var key = GuideLayer.AddRuleTo(Topic, draft);

            var item = Only();
            Assert.EndsWith("/" + key, item.Id);
            Assert.True(item.HasKey);
            Assert.Equal(Shape(draft.Normalize()), Shape(ReadBack(item)));
            Assert.Empty(Load().Problems);
            new XmlDocument().Load(Topic);   // well-formed
        }

        [Theory]
        [MemberData(nameof(Kinds))]
        public void SavingAnUnchangedRuleChangesNothing(string form, bool scoped)
        {
            GuideLayer.AddRuleTo(Topic, Of(form, scoped));
            var before = File.ReadAllText(Topic);
            var item = Only();

            Assert.Equal(Topic, Load().UpdateRule(item.Id, item.Source, item.Text, ReadBack(item), ReadBack(item)), ignoreCase: true);

            Assert.Equal(before, File.ReadAllText(Topic));
        }

        [Theory]
        [InlineData(RuleForms.Word)]
        [InlineData(RuleForms.Term)]
        [InlineData(RuleForms.Pattern)]
        [InlineData(RuleForms.Guideline)]
        public void AnEditKeepsTheIdAndReadsBack(string form)
        {
            GuideLayer.AddRuleTo(Topic, Of(form, true));
            var item = Only();
            var changed = ReadBack(item);
            changed.Level = "suggestion";
            changed.Why = "A new reason.";
            changed.Good = "A new good example.";
            changed.Topics = new List<string>();
            if (form == RuleForms.Guideline) changed.Text = "Start each step with its goal.";

            Assert.NotNull(Load().UpdateRule(item.Id, item.Source, item.Text, ReadBack(item), changed));

            var after = Only();
            Assert.Equal(item.Id, after.Id);
            Assert.Equal(Shape(changed.Normalize()), Shape(ReadBack(after)));
        }

        [Fact]
        public void HandWrittenRowsAndBulletsStayAsTheyWereAndKeepTheirIds()
        {
            File.WriteAllText(Topic, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\">\r\n<body>\r\n<h1>Ours</h1>\r\n" +
                "<table>\r\n<tr><th>Avoid</th><th>Use</th><th>Owner notes</th></tr>\r\n<tr><td>leverage</td><td>use</td><td><b>Pat</b> asked</td></tr>\r\n</table>\r\n" +
                "<ul>\r\n<li>Keep sentences short.</li>\r\n</ul>\r\n<p>Bad: A long one.</p>\r\n</body>\r\n</html>", new UTF8Encoding(true));
            var before = Load().Items.ToDictionary(i => i.Id, i => i.Text + "|" + i.Bad);

            GuideLayer.AddRuleTo(Topic, Word());
            GuideLayer.AddRuleTo(Topic, Guideline());

            var after = Load();
            foreach (var kv in before) Assert.Equal(kv.Value, after.Items.Where(i => i.Id == kv.Key).Select(i => i.Text + "|" + i.Bad).Single());
            var text = File.ReadAllText(Topic);
            Assert.Contains("<b>Pat</b> asked", text);
            Assert.Equal(4, after.Items.Count);
            Assert.Equal(2, after.Rules.Count);
        }

        [Fact]
        public void ARuleUnderATaggedHeadingIsNotGivenItsScope()
        {
            File.WriteAllText(Topic, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><body><h1>Ours</h1>" +
                "<h2 MadCap:conditions=\"Content.Code\">Code</h2><table><tr><th>Avoid</th><th>Use</th></tr><tr><td>abort</td><td>stop</td></tr></table></body></html>");

            GuideLayer.AddRuleTo(Topic, Word());

            var added = Load().Rules.Single(r => r.Avoid.Contains("utilize"));
            Assert.Empty(added.Applies);
        }

        [Fact]
        public void ATermIsFlaggedInOtherSpellingsAndCapitalsButNotAsWritten()
        {
            GuideLayer.AddRuleTo(Topic, Term());
            var comp = new Composition(new List<GuideLayer> { Load() });

            foreach (var wrong in new[] { "Open Sharepoint.", "Open sharepoint.", "Open share-point.", "Share Point opens." })
                Assert.Equal("SharePoint", comp.Lint(new[] { wrong }, null).Single().Replacement);
            Assert.Empty(comp.Lint(new[] { "Open SharePoint." }, null));
        }

        [Fact]
        public void ALowerCaseTermMayStartASentence()
        {
            GuideLayer.AddRuleTo(Topic, new RuleDraft { Form = RuleForms.Term, Words = "e-mail", Use = "email" });
            var comp = new Composition(new List<GuideLayer> { Load() });

            Assert.Empty(comp.Lint(new[] { "Email the file." }, null));
            Assert.Equal("Email", comp.Lint(new[] { "E-mail the file." }, null).Single().Replacement);
        }

        [Fact]
        public void ARuleForChosenTagsRunsOnlyThere()
        {
            var d = Word();
            d.Topics = new List<string> { "Audience.Admin" };
            GuideLayer.AddRuleTo(Topic, d);
            var comp = new Composition(new List<GuideLayer> { Load() });
            Func<string, int> count = tag =>
            {
                var line = new LintLine { Text = "Utilize it.", Known = true, Conditions = tag == null ? new string[0] : new[] { tag } };
                return comp.Lint(new[] { line }).Count;
            };

            Assert.Equal(1, count("Audience.Admin"));
            Assert.Equal(0, count("Audience.Writer"));
            Assert.Equal(0, count(null));
        }

        [Fact]
        public void TopicAndBlockConditionsReachTheLines()
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.LoadXml("<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\" MadCap:conditions=\"Audience.Admin\"><body><p MadCap:conditions=\"Default.ScreenOnly\">Hi <b>there</b></p></body></html>");
            var line = TextLines.Of(doc.SelectNodes("//p").Cast<XmlNode>().ToList(), null).Single().ToLint();

            Assert.Contains("Audience.Admin", line.Conditions);
            Assert.Contains("Default.ScreenOnly", line.Conditions);
        }

        [Fact]
        public void AGuidelinesLevelAndReasonAreRead()
        {
            GuideLayer.AddRuleTo(Topic, Guideline());
            var item = Only();

            Assert.False(item.IsLint);
            Assert.Equal("error", item.Level);
            Assert.Equal("Readers scan.", item.Why);
            Assert.Equal("Lead each step with the goal. Readers scan.", item.Text);
            Assert.Equal("Click Save to keep it.", item.Bad);
        }

        [Theory]
        [InlineData("(a+)+$")]
        [InlineData("(unclosed")]
        [InlineData("x*")]
        [InlineData("<br/>")]
        [InlineData("two  spaces")]
        public void APatternThatCannotWorkIsRefused(string pattern)
        {
            var d = Pattern();
            d.Pattern = pattern;

            Assert.NotNull(d.Problem(false));
            Assert.Throws<ArgumentException>(() => GuideLayer.AddRuleTo(Topic, d));
            Assert.False(File.Exists(Topic));
        }

        [Fact]
        public void TheWindowAsksForAReasonAndBothExamples()
        {
            var d = new RuleDraft { Words = "utilize", Use = "use" };
            Assert.Null(d.Problem(false));
            Assert.Equal("Type a reason.", d.Problem(true));
            d.Why = "Plain.";
            Assert.Equal("Type a bad example.", d.Problem(true));
            d.Bad = "Utilize it.";
            Assert.Equal("Type a good example.", d.Problem(true));
        }

        [Fact]
        public void ACandidateCarriesEveryField()
        {
            foreach (var form in RuleForms.All)
            {
                var d = Of(form, true).Normalize();
                Assert.Equal(Shape(d), Shape(RuleDraft.FromCandidate(d.ToCandidate())));
            }
        }

        [Fact]
        public void ASuggestedRowThatOnlyChangesCapitalsBecomesATerm()
        {
            var d = RuleDraft.FromCandidate(new RuleCandidate { Avoid = "github", Use = "GitHub" });

            Assert.Equal(RuleForms.Term, d.Form);
            Assert.Null(d.Problem(false));
        }

        [Fact]
        public void AnIssueAndASelectionPrefillTheRule()
        {
            var word = RuleDraft.FromIssue(new StyleFinding { Source = "ai", Excerpt = "utilize", Replacement = "use", Suggestion = "Plain words.", Severity = "error" });
            Assert.Equal(new[] { RuleForms.Word, "utilize", "use", "error", "Plain words." }, new[] { word.Form, word.Words, word.Use, word.Level, word.Why });

            var rewrite = RuleDraft.FromIssue(new StyleFinding { Source = "ai", Excerpt = "We are pleased to announce that the feature is here.", Suggestion = "Say what the reader can do." });
            Assert.Equal(RuleForms.Guideline, rewrite.Form);
            Assert.Equal("Say what the reader can do.", rewrite.Text);

            Assert.Equal("in order to", RuleDraft.FromSelection("in order to,").Words);
            Assert.Equal(RuleForms.Guideline, RuleDraft.FromSelection("This is a whole sentence that goes on for a while.").Form);
        }

        [Fact]
        public void ThePreviewUsesTheRealLinter()
        {
            var project = Path.Combine(_root, "Project");
            Directory.CreateDirectory(Path.Combine(project, @"Content\Resources"));
            File.WriteAllText(Path.Combine(project, "p.flprj"), "<?xml version=\"1.0\" encoding=\"utf-8\"?><CatapultProject />");
            File.WriteAllText(Path.Combine(project, @"Content\a.htm"), "<html><body><p>Utilize the menu.</p><p>Utilise the list.</p></body></html>");
            File.WriteAllText(Path.Combine(project, @"Content\b.htm"), "<html><body><p>Use the menu.</p></body></html>");
            var guide = Path.Combine(_root, "Guide");
            GuideLayer.AddRuleTo(Path.Combine(guide, GuideBuilder.ContentTopic), new RuleDraft { Words = "utilize", Use = "apply" });
            var style = new StyleEngine(new[] { guide }, Path.Combine(_root, "none"));

            var r = RulePreview.Run(style, Path.Combine(project, @"Content\a.htm"), Word(), null, Path.Combine(_root, "Other"), null, null);

            Assert.Equal(2, r.Issues);
            Assert.Equal(1, r.TopicsWithIssues);
            Assert.Equal(2, r.TopicsChecked);
            Assert.True(r.BadFlagged);
            Assert.True(r.GoodClean);
            Assert.Single(r.Overlaps);
            Assert.Contains("Finds 2 issues in 1 topic.", r.Text);
            Assert.Null(RulePreview.Run(style, project, Word(), null, null, null, () => true));
            Assert.Equal("This rule is checked only when AI review is on.", RulePreview.Run(style, project, Guideline(), null, null, null, null).Text);
        }
    }
}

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
    /// <summary>Faults found in review of Add Rule: what a rule may delete, hold, match and where it applies.</summary>
    public sealed class RuleLimitsTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "limits-" + Guid.NewGuid().ToString("N"));
        private string Topic { get { return Path.Combine(_root, GuideBuilder.ContentTopic); } }

        public RuleLimitsTests() { Directory.CreateDirectory(_root); }
        public void Dispose() { Directory.Delete(_root, true); }

        private GuideLayer Load() { return GuideLayer.Load(_root, "company"); }

        private void Html(string path, string body, string html = "")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"" + html + "><body>" + body + "</body></html>", new UTF8Encoding(true));
        }

        [Fact]
        public void DeletingABulletLeavesTheParagraphAfterTheList()
        {
            Html(Topic, "<h1>Ours</h1><ul><li>Keep it short.</li></ul><p>Why: we publish to mobile.</p>");
            var item = Load().Items.Single();

            Assert.NotNull(Load().DeleteRule(item.Id, item.Source, item.Text));

            Assert.Contains("we publish to mobile", File.ReadAllText(Topic));
            Assert.DoesNotContain("Keep it short", File.ReadAllText(Topic));
        }

        [Fact]
        public void EveryFieldHasALimit()
        {
            var long_ = new string('a', 1001);
            Assert.NotNull(new RuleDraft { Words = new string('a', 501), Use = "b" }.Problem(false));
            Assert.NotNull(new RuleDraft { Words = "a", Use = new string('b', 501) }.Problem(false));
            Assert.NotNull(new RuleDraft { Form = RuleForms.Guideline, Text = long_ }.Problem(false));
            Assert.NotNull(new RuleDraft { Words = "a", Use = "b", Bad = long_ }.Problem(false));
            Assert.NotNull(new RuleDraft { Form = RuleForms.Pattern, Pattern = new string('a', 301) }.Problem(false));
            Assert.True(new RuleDraft { Words = "a", Use = "b", Why = long_ }.Normalize().Why.Length <= 1000);
        }

        [Theory]
        [InlineData("(x+x+)+y")]
        [InlineData(@"(\w+\s?)+:")]
        public void APatternThatRunsAwayIsRefused(string pattern)
        {
            Assert.NotNull(new RuleDraft { Form = RuleForms.Pattern, Pattern = pattern }.Problem(false));
        }

        [Fact]
        public void ATermLeavesWebAddressesAndFilePathsAlone()
        {
            GuideLayer.AddRuleTo(Topic, new RuleDraft { Form = RuleForms.Term, Words = "Share Point", Use = "SharePoint" });
            var style = new StyleEngine(new[] { _root }, Path.Combine(_root, "none"));
            Func<string, int> count = text => style.Lint(new[] { text }, null, null).Count(h => h.Match != null);

            Assert.Equal(0, count("Go to contoso.sharepoint.com today."));
            Assert.Equal(0, count(@"Open C:\Sites\sharepoint\a.txt now."));
            Assert.Equal(0, count("See https://example.com/sharepoint/home."));
            Assert.Equal(1, count("Open sharepoint."));
        }

        private ActionRunner Runner(FakeLlmClient llm)
        {
            var style = new StyleEngine(new[] { _root }, Path.Combine(_root, "none"));
            return new ActionRunner(llm, PromptBuilder.For(style, null), 1024, style, null);
        }

        [Fact]
        public void ARewriteSendsTheGuidelineOfATaggedStep()
        {
            GuideLayer.AddRuleTo(Topic, new RuleDraft { Form = RuleForms.Guideline, Text = "Name the admin console in full.", Topics = new List<string> { "Audience.Admin" } });
            var page = Path.Combine(_root, "Topics", "a.htm");
            Html(page, "<ul><li MadCap:conditions=\"Audience.Admin\">Open it.</li></ul>");
            var doc = new FakeDocumentAdapter(page, true);
            doc.SelectXPath("//*[local-name()='ul']");
            var llm = new FakeLlmClient(FakeLlmClient.EchoRevised);

            Runner(llm).Rewrite(doc, null);

            Assert.Contains("Name the admin console in full.", llm.Requests[0].System);
        }

        [Fact]
        public void ARewriteIsCheckedAgainstTheTopicsTaggedRules()
        {
            GuideLayer.AddRuleTo(Topic, new RuleDraft { Words = "utilize", Use = "use", Level = "error", Topics = new List<string> { "Audience.Admin" } });
            var page = Path.Combine(_root, "Topics", "b.htm");
            Html(page, "<p>Utilize the menu.</p>", " MadCap:conditions=\"Audience.Admin\"");
            var doc = new FakeDocumentAdapter(page, true);
            doc.SelectXPath("//*[local-name()='p']/text()");

            var proposal = Runner(new FakeLlmClient(FakeLlmClient.EchoRevised)).Rewrite(doc, null);

            Assert.Single(proposal.RemainingLint);
        }

        [Theory]
        [InlineData("(ab|ab)+c")]
        [InlineData("(in |in )+x")]
        public void APatternWithOverlappingChoicesIsRefused(string pattern)
        {
            Assert.Equal(RuleDraft.SlowPattern, new RuleDraft { Form = RuleForms.Pattern, Pattern = pattern }.Problem(false));
        }

        [Fact]
        public void TagsListedAnotherWayDoNotRewriteTheRule()
        {
            GuideLayer.AddRuleTo(Topic, new RuleDraft { Words = "utilize", Use = "use", Topics = new List<string> { "Default.B", "Default.A" } });
            var before = File.ReadAllText(Topic);
            var item = Load().Items.Single();
            var opened = Load().ReadRule(item.Id, item.Source, item.Text);
            var saved = opened.Copy();
            saved.Topics = new List<string> { "default.a", "default.b" };

            Assert.NotNull(Load().UpdateRule(item.Id, item.Source, item.Text, opened, saved));

            Assert.Equal(before, File.ReadAllText(Topic));
        }

        [Fact]
        public void ATermLeavesIdentifiersAloneButNotProse()
        {
            GuideLayer.AddRuleTo(Topic, new RuleDraft { Form = RuleForms.Term, Words = "Git Hub", Use = "GitHub" });
            var style = new StyleEngine(new[] { _root }, Path.Combine(_root, "none"));
            Func<string, int> count = text => style.Lint(new[] { text }, null, null).Count(h => h.Match != null);

            Assert.Equal(0, count("Open src/github now."));
            Assert.Equal(0, count("Run github-actions today."));
            Assert.Equal(0, count("The setup-github step runs."));
            Assert.Equal(1, count("Use a Github-hosted runner."));
            Assert.Equal(1, count("Choose Github/OneDrive."));
            Assert.Equal(1, count("Open github."));
        }
    }
}

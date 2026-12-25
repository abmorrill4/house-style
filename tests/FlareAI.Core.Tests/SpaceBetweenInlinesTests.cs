using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Feedback;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// A space that sits alone between two inline elements is text. A whitespace-preserving load gives it a Whitespace or
    /// SignificantWhitespace node, not a Text node. Indentation between block elements is formatting.
    /// </summary>
    public class SpaceBetweenInlinesTests : IDisposable
    {
        private readonly string _temp = Path.Combine(Path.GetTempPath(), "flareai-space-" + Guid.NewGuid().ToString("N"));

        public void Dispose() { try { if (Directory.Exists(_temp)) Directory.Delete(_temp, true); } catch (IOException) { } }

        private static string Guide
        {
            get
            {
                var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                while (d != null && !File.Exists(Path.Combine(d.FullName, "FlareAI.sln"))) d = d.Parent;
                return Path.Combine(d.FullName, "styleguide");
            }
        }

        private static StyleEngine Bundled() { return new StyleEngine(new[] { Guide }, Guide); }

        private static ActionRunner Runner() { return new ActionRunner(null, null, 4000, Bundled()); }

        private FakeDocumentAdapter Doc(string body)
        {
            Directory.CreateDirectory(_temp);
            var path = Path.Combine(_temp, Guid.NewGuid().ToString("N") + ".htm");
            File.WriteAllText(path, "<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head><title>t</title></head><body>" + body + "</body></html>");
            return new FakeDocumentAdapter(path, true);
        }

        private static List<XmlNode> Blocks(FakeDocumentAdapter doc)
        {
            return doc.Document.SelectSingleNode("//body").ChildNodes.Cast<XmlNode>().Where(n => n.NodeType == XmlNodeType.Element).ToList();
        }

        private static string Body(FakeDocumentAdapter doc) { return doc.Document.SelectSingleNode("//body").InnerXml; }

        private List<string> Lines(string body) { return TextLines.Of(Blocks(Doc(body)), null).ConvertAll(l => l.Text); }

        [Theory]
        [InlineData("<p><i>log</i> <i>in</i></p>", XmlNodeType.Whitespace)]
        [InlineData("<p xml:space=\"preserve\"><i>log</i> <i>in</i></p>", XmlNodeType.SignificantWhitespace)]
        public void AWhitespacePreservingLoad_GivesTheSpaceItsOwnKindOfNode(string body, XmlNodeType expected)
        {
            Assert.Equal(expected, Blocks(Doc(body))[0].ChildNodes[1].NodeType);
            Assert.Equal("log in", Assert.Single(Lines(body)));
        }

        [Theory]
        [InlineData("<p>Select <i>log</i> <i>in</i> now</p>", "Select log in now")]
        [InlineData("<p><span>in order</span> <span>to</span></p>", "in order to")]
        [InlineData("<p><a href=\"a.htm\">Overview</a> <a href=\"b.htm\">Setup</a></p>", "Overview Setup")]
        [InlineData("<p><b>Save</b> <b>As</b></p>", "Save As")]
        [InlineData("<p><i>log</i><span> </span>in now</p>", "log in now")]
        [InlineData("<p><i>log</i> <!-- note -->in now</p>", "log in now")]
        [InlineData("<p><i>log</i>\r\n            <i>in</i></p>", "log in")]
        [InlineData("<p><i>log</i> <!-- note --> <i>in</i></p>", "log in")]
        [InlineData("<p><code>a</code> <code>b</code></p>", "x x")]
        [InlineData("<p><MadCap:variable name=\"a.b\" /> <i>Bank</i></p>", "Acme Bank")]
        [InlineData("<ul><li><i>log</i> <i>in</i></li></ul>", "log in")]
        public void ASpaceBetweenInlineContent_IsOneSpaceOfTheLine(string body, string expected)
        {
            var line = Assert.Single(TextLines.Of(Blocks(Doc(body)), n => "Acme"));
            Assert.Equal(expected, line.Text);
        }

        [Theory]
        [InlineData("<ul>\n    <li><i>One</i></li>\n    <li><i>Two</i></li>\n</ul>")]
        [InlineData("<table>\n  <tbody>\n    <tr>\n      <td>One</td>\n      <td>Two</td>\n    </tr>\n  </tbody>\n</table>")]
        [InlineData("<div>\n    <p>One</p>\n    <p>Two</p>\n</div>")]
        [InlineData("<p>\n    <i>One</i>\n</p>\n<p> <i>Two</i> </p>")]
        public void IndentationBetweenBlocks_IsNotText(string body)
        {
            Assert.Equal(new[] { "One", "Two" }, Lines(body).ToArray());
        }

        [Fact]
        public void IndentationAroundAListInAListItem_IsNotText()
        {
            var lines = Lines("<ul>\n  <li><i>Do this</i>\n    <ul>\n      <li>One</li>\n    </ul>\n    <i>Then</i> <i>that</i>\n  </li>\n</ul>");

            Assert.Equal(new[] { "Do this", "One", "Then that" }, lines.ToArray());
        }

        [Fact]
        public void APre_IsStillOnePlaceholder()
        {
            Assert.Equal("x", Assert.Single(Lines("<pre><i>a</i> <i>b</i></pre>")));
        }

        [Theory]
        [InlineData("<p><i>a</i><br/> <i>b</i></p>")]
        [InlineData("<p><i>a</i> <br/><i>b</i></p>")]
        [InlineData("<p><i>a</i> <br/> <i>b</i></p>")]
        [InlineData("<p>a<br/> <b>b</b></p>")]
        public void ASpaceBesideABreak_AddsNothing(string body)
        {
            Assert.Equal("a\u2028b", Assert.Single(Lines(body)));
        }

        [Fact]
        public void TheStyleMiner_KeepsTheSpaceToo()
        {
            var root = Path.Combine(_temp, "project");
            Directory.CreateDirectory(Path.Combine(root, "Content"));
            var split = "<p><i>log</i> <i>in</i></p>";
            File.WriteAllText(Path.Combine(root, "Content", "a.htm"), "<html><body>" + split + split + split + "<p>sign in</p><p>sign in</p></body></html>");
            var found = Assert.Single(StyleMiner.Mine(root).Candidates, c => c.Id.StartsWith("synonym:", StringComparison.Ordinal));
            Assert.Equal(3, found.Forms.Single(f => f.Text == "log in").Count);
        }

        [Theory]
        [InlineData("<p>You can <i>log</i> <i>in</i> to the form.</p>", "log")]
        [InlineData("<p>Click Save <span>in order</span> <span>to</span> keep it.</p>", "in order")]
        public void ARule_SeesAPhraseSplitAcrossInlineElements(string body, string excerpt)
        {
            var finding = Assert.Single(Runner().Lint(Blocks(Doc(body))), f => f.Excerpt == excerpt);

            Assert.False(finding.CanFix);   // one Change can't cover two elements
        }

        [Theory]
        [InlineData("<p><i>You</i> <i>can</i> utilize <i>it</i>.</p>", "<p><i>You</i> <i>can</i> use <i>it</i>.</p>")]
        [InlineData("<p><b>Menu</b> <i>utilize</i> <b>Save</b></p>", "<p><b>Menu</b> <i>use</i> <b>Save</b></p>")]
        [InlineData("<p><i>Done.</i> <i>utilize</i> it.</p>", "<p><i>Done.</i> <i>Use</i> it.</p>")]
        public void Change_BesideASpaceNode_EditsTheWordAndNothingElse(string body, string expected)
        {
            Directory.CreateDirectory(_temp);
            var xml = "<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><body>" + body + "</body></html>";
            var sim = FlareAI.TestKit.Editor.FlareSimDocument.FromXml(xml);
            var runner = Runner();
            var finding = Assert.Single(runner.Lint(sim.Document.SelectNodes("//body/p").Cast<XmlNode>().ToList()), f => f.CanFix && f.Excerpt.Equals("utilize", StringComparison.OrdinalIgnoreCase));

            Assert.Equal(1, runner.ApplyFixes(sim, new[] { finding }, "Change"));

            var view = AcceptedView.Of(sim.Document.SelectNodes("//body/p").Cast<XmlNode>().ToList())[0];
            view.Normalize();
            Assert.Equal(expected, XhtmlFragment.Serialize(new[] { view }).TrimEnd('\n'));
        }

        private int SpacingIssues(string body)
        {
            return new ActionRunner(null, null, 4000, Bundled()).Lint(Blocks(Doc(body))).Count(f => f.RuleId == "google:periods/22");
        }

        /// <summary>The things lint leaves out of a line.</summary>
        public static IEnumerable<object[]> LeftOut()
        {
            return new[]
            {
                "<MadCap:keyword term=\"Saving\" />",
                "<MadCap:concept term=\"Saving\" />",
                "<a name=\"saving\"></a>",
                "<a name=\"saving\" />",
                "<!-- check this -->",
                "<MadCap:snippetText src=\"../Resources/Snippets/a.flsnp\" />",
                "<MadCap:variable name=\"a.b\" />",
                "<img src=\"a.png\" alt=\"A\" />",
                "<span></span>",
                "<span><MadCap:keyword term=\"Saving\" /></span>",
                "<img src=\"a.png\" alt=\"A\" /><!-- two of them -->",
            }.Select(x => new object[] { x });
        }

        [Theory]
        [MemberData(nameof(LeftOut))]
        public void OneSpaceOnEachSideOfSomethingLeftOut_IsNotTwoSpaces(string element)
        {
            Assert.Equal(0, SpacingIssues("<p>Save the file. " + element + " Then close the editor.</p>"));
            Assert.Equal(0, SpacingIssues("<p><b>Save the file. " + element + "</b> Then close the editor.</p>"));
        }

        [Theory]
        [MemberData(nameof(LeftOut))]
        public void TwoRealSpacesBesideSomethingLeftOut_AreStillFlagged(string element)
        {
            Assert.Equal(1, SpacingIssues("<p>Save the file.  " + element + "Then close the editor.</p>"));
            Assert.Equal(1, SpacingIssues("<p>Save the file." + element + "  Then close the editor.</p>"));
            Assert.Equal(1, SpacingIssues("<p>Save the file.  " + element + " Then close the editor.</p>"));
            Assert.Equal(1, SpacingIssues("<p>Save the file. " + element + "  Then close the editor.</p>"));
            Assert.Equal(1, SpacingIssues("<p>Save the file. " + element + " Then close it.  Then stop.</p>"));
        }

        [Fact]
        public void SomethingLeftOut_DoesNotMoveWhatLaterRulesReport()
        {
            var finding = Assert.Single(Runner().Lint(Blocks(Doc("<p>Save it. <img src=\"a.png\" alt=\"A\" /> You can utilize it.</p>"))), f => f.CanFix);

            Assert.Equal("utilize", finding.Excerpt);
            Assert.Equal(" You can ", finding.Before);
        }

        [Theory]
        [InlineData("<p>large <img src=\"a.png\" /> \u2014very</p>", "google:dashes/3")]
        [InlineData("<p>large\u2014 <img src=\"a.png\" /> very</p>", "google:dashes/3")]
        [InlineData("<p>large <img src=\"a.png\" /> \u2014 <!-- c --> very</p>", "google:dashes/3")]
        [InlineData("<p>Usage reached 65 <img src=\"a.png\" /> % of the quota.</p>", "google:units-of-measure/6")]
        [InlineData("<p>The plan costs $ <MadCap:keyword term=\"a\" /> 10 per month.</p>", "google:units-of-measure/7")]
        public void OtherRules_StillMatchAcrossSomethingLeftOut(string body, string rule)
        {
            Assert.Contains(Runner().Lint(Blocks(Doc(body))), f => f.RuleId == rule);
        }

        private FlaggedIn Report(string body)
        {
            var finding = Assert.Single(Runner().Lint(Blocks(Doc(body))), f => f.RuleId == "google:periods/22");
            return ReportBuilder.Flagged(finding, null);
        }

        [Theory]
        [InlineData("<p>The pump runs. Open the valve.  Then stop.</p>", "(two spaces)", "Open the valve.")]
        [InlineData("<p>Save it. <img src=\"a.png\" alt=\"A\" /> Now go on.  <b>Then</b> stop here.</p>", "(two spaces)", "Now go on.")]
        [InlineData("<p>Read this.   Then stop.</p>", "(3 spaces)", "Read this.")]
        [InlineData("<p>Read this.  <img src=\"a.png\" alt=\"A\" /> Then stop.</p>", "(two spaces, image, space)", "Read this.")]
        [InlineData("<p>Read this. <a name=\"secret\"></a><!-- secret -->  Then stop.</p>", "(space, anchor, comment, two spaces)", "Read this.")]
        [InlineData("<ul><li>First item.</li><li>Second one.  Then stop.</li></ul>", "(two spaces)", "Second one.")]
        public void AReportAboutSpaces_DescribesThem_AndHoldsTheirSentence(string body, string words, string sentence)
        {
            var report = Report(body);

            Assert.Equal(words, report.Words);
            Assert.Equal(sentence, report.Sentence);
        }

        [Fact]
        public void AReportAboutWords_SendsThemAndTheSentenceTheyAreIn()
        {
            var finding = Runner().Lint(Blocks(Doc("<p>We utilize it. Then you utilize <b>it</b> again. Stop.</p>"))).Where(f => f.Excerpt == "utilize").Last();

            var report = ReportBuilder.Flagged(finding, null);

            Assert.Equal("utilize", report.Words);
            Assert.Equal("Then you utilize it again.", report.Sentence);
        }

        [Fact]
        public void ARuleThatFlagsOneSpace_ReportsOneSentence()
        {
            var blocks = Blocks(Doc("<p>Read this first. Open the pump. Then stop.</p>"));
            var finding = new StyleFinding { Source = "lint", Excerpt = " ", Before = "Read this first. Open", Block = blocks[0] };

            var report = ReportBuilder.Flagged(finding, null);

            Assert.Equal("(space)", report.Words);
            Assert.Equal("Open the pump.", report.Sentence);
        }

        [Fact]
        public void AnIssueWhoseTextIsGone_SendsNoSentence()
        {
            var report = ReportBuilder.Flagged(new StyleFinding { Source = "lint", Excerpt = " ", Block = null }, null);

            Assert.Equal("(spaces)", report.Words);
            Assert.Null(report.Sentence);
        }

        [Fact]
        public void AWordRewrite_KeepsTheSpaceBeforeAnUnwrappedInsertion()
        {
            // As the model is given it, a tracked insertion unwraps to a text node right after the space node.
            var doc = Doc("<p><b>Save</b> <MadCap:change MadCap:changes=\"a1\">the file</MadCap:change></p>");
            var live = Blocks(doc);
            var view = AcceptedView.Of(live);
            var proposed = XhtmlFragment.ParseInto("<p><b>Save</b> the report</p>", doc.Document);
            var edits = WordDiff.Plan(view, proposed, live);

            var edit = Assert.Single(edits);
            Assert.Equal("file", edit.Excerpt);
            Assert.Equal("report", edit.Replacement);
        }
    }
}

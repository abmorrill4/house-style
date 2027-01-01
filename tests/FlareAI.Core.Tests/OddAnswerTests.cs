using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// An answer that would empty a paragraph, put in a character a topic can't hold, or change the words of inline code is
    /// refused, and the writer is told. Each has near misses that must still be made.
    /// </summary>
    public class OddAnswerTests
    {
        private const string NotMade = "House Style didn't make a suggested change to";

        private static ActionRunner Runner(FakeLlmClient llm) { return new ActionRunner(llm, new PromptBuilder(null), 1024); }

        private static FakeDocumentAdapter Topic(string block, out List<XmlNode> blocks)
        {
            var doc = new FakeDocumentAdapter("sample-topic.htm");
            var body = doc.Document.SelectSingleNode("//body");
            body.AppendChild(XhtmlFragment.ParseInto(block, doc.Document)[0]);
            blocks = new List<XmlNode> { body.LastChild };
            return doc;
        }

        /// <summary>An answer that gives each run its new text, in order; a missing or null one is left out or null in the answer.</summary>
        private static string Runs(params string[] texts)
        {
            var changes = new JArray();
            for (var i = 0; i < texts.Length; i++) changes.Add(new JObject { ["run_id"] = "r" + (i + 1), ["text"] = texts[i] });
            return new JObject { ["changes"] = changes, ["needs_restructure"] = false, ["note"] = "" }.ToString();
        }

        private static string Revised(string xml)
        {
            return new JObject { ["findings"] = new JArray(), ["changes"] = new JArray(), ["needs_restructure"] = false, ["note"] = "", ["revised"] = xml }.ToString();
        }

        // ---- a paragraph emptied of its words ----

        [Theory]
        [InlineData("<p>Set the date.</p>", null)]
        [InlineData("<p>Set the date.</p>", "")]
        [InlineData("<p>Set the date.</p>", "   ")]
        [InlineData("<ul><li>Set the date.</li></ul>", "")]
        public void ARewrite_ThatEmptiesAParagraph_IsRefused(string block, string answer)
        {
            List<XmlNode> blocks;
            var doc = Topic(block, out blocks);
            var before = blocks[0].OuterXml;
            var runner = Runner(new FakeLlmClient(r => Runs(answer)));

            var proposal = runner.Rewrite(doc, blocks, "Shorter.");

            Assert.Empty(proposal.WordPlan);
            Assert.Contains(proposal.Notes, n => n.StartsWith(NotMade));
            Assert.Equal("No wording changes to apply.", runner.Apply(doc, proposal, "x"));
            Assert.Equal(before, blocks[0].OuterXml);
        }

        [Fact]
        public void ARewrite_ThatEmptiesEveryPieceOfAParagraph_IsRefused()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Set <i>the date</i> now.</p>", out blocks);
            var runner = Runner(new FakeLlmClient(r => Runs("", "", "")));

            var proposal = runner.Rewrite(doc, blocks, "Shorter.");

            Assert.Empty(proposal.WordPlan);
            Assert.Contains(proposal.Notes, n => n.StartsWith(NotMade));
        }

        [Fact]
        public void ARewrite_ThatEmptiesOneOfTwoListItems_IsRefused()
        {
            List<XmlNode> blocks;
            var doc = Topic("<ul><li>Set the date.</li><li>Set the time.</li></ul>", out blocks);
            var runner = Runner(new FakeLlmClient(r => Runs("Set the date and time.", "")));

            var proposal = runner.Rewrite(doc, blocks, "Shorter.");

            Assert.Empty(proposal.WordPlan);
            Assert.NotEmpty(proposal.Notes);
        }

        /// <summary>The two paragraphs' words are all in the first one now. Making only that change would leave the second one's words there twice.</summary>
        [Fact]
        public void AReplyInAskAi_ThatEmptiesOneParagraph_ChangesNone()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Set the date.</p>", out blocks);
            blocks.Add(blocks[0].ParentNode.AppendChild(XhtmlFragment.ParseInto("<p>Set the time.</p>", doc.Document)[0]));
            var answer = new JObject
            {
                ["kind"] = "change", ["answer"] = "One paragraph now.", ["needs_restructure"] = false, ["note"] = "", ["rule_ids"] = new JArray(),
                ["changes"] = new JArray(new JObject { ["run_id"] = "r1", ["text"] = "Set the date and time." }, new JObject { ["run_id"] = "r2", ["text"] = "" })
            };

            var turn = Runner(new FakeLlmClient(r => answer.ToString())).Converse(doc, new Conversation(blocks), "Make it one paragraph.");

            Assert.False(turn.IsChange);
            Assert.DoesNotContain("One paragraph now.", turn.Answer);
            Assert.Contains("House Style left \"Set the date.\"", turn.Answer);
        }

        /// <summary>A change refused for another reason still leaves the other paragraph's change.</summary>
        [Fact]
        public void AReplyInAskAi_WithABadCharacterInOneParagraph_StillChangesTheOther()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Set the date.</p>", out blocks);
            blocks.Add(blocks[0].ParentNode.AppendChild(XhtmlFragment.ParseInto("<p>Set the time.</p>", doc.Document)[0]));
            var answer = new JObject
            {
                ["kind"] = "change", ["answer"] = "Done.", ["needs_restructure"] = false, ["note"] = "", ["rule_ids"] = new JArray(),
                ["changes"] = new JArray(new JObject { ["run_id"] = "r1", ["text"] = "Set the new date." }, new JObject { ["run_id"] = "r2", ["text"] = "Set the\u0001 time." })
            };

            var turn = Runner(new FakeLlmClient(r => answer.ToString())).Converse(doc, new Conversation(blocks), "Better.");

            Assert.True(turn.IsChange);
            Assert.Contains(NotMade, turn.Answer);
        }

        [Fact]
        public void AReplyInAskAi_WithAChangeThatNamesNoText_SaysNothingWasChanged()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Set the date.</p>", out blocks);
            var answer = new JObject { ["kind"] = "change", ["answer"] = "Done.", ["changes"] = new JArray(new JObject { ["text"] = "x" }) };

            var turn = Runner(new FakeLlmClient(r => answer.ToString())).Converse(doc, new Conversation(blocks), "Better.");

            Assert.StartsWith("No wording changes.", turn.Answer);
        }

        [Theory]
        [InlineData("<p>Set the date.</p>", "Set the date.", false)]
        [InlineData("<p>Set the date. Then wait.</p>", " Then wait.", true)]
        [InlineData("<p>Set the date.</p><p>Then wait.</p>", "Then wait.", false)]
        [InlineData("<p>Set the date. <b>Now.</b></p>", "Now.", true)]
        [InlineData("<p>very very</p>", "very", true)]
        public void AReviewsReplacement_MayNotEmptyAParagraph(string body, string excerpt, bool offered)
        {
            var doc = new FakeDocumentAdapter("sample-topic.htm");
            var blocks = XhtmlFragment.ParseInto(body, doc.Document);
            var map = RunMap.Of(blocks);
            var json = new JObject { ["findings"] = new JArray(new JObject { ["run_id"] = map.Ids.Last(), ["excerpt"] = excerpt, ["rule_id"] = "general", ["rule"] = "x", ["severity"] = "warning", ["replacement"] = "", ["why"] = "Leave it out." }) };
            int dropped;

            Assert.Equal(offered ? "" : null, Contracts.ReadReview(json, map, out dropped).Single().Replacement);
            json["findings"][0]["run_id"] = "r1";   // the answer names the wrong text
            Assert.Equal(offered ? "" : null, Contracts.ReadReview(json, map, out dropped).Single().Replacement);
        }

        [Fact]
        public void ARewrite_MayEmptyTheText_BesideAVideo()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Watch this <iframe src=\"https://example.com/v\"></iframe></p>", out blocks);
            Assert.Single(Runner(new FakeLlmClient(r => Runs(""))).Rewrite(doc, blocks, "Only the video.").WordPlan);
        }

        [Fact]
        public void ARewrite_MayEmptyOnePiece_WhileTheParagraphKeepsOtherWords()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Set the <b>new</b></p>", out blocks);
            var runner = Runner(new FakeLlmClient(r => Runs("Set the new date.", "")));

            var proposal = runner.Rewrite(doc, blocks, "Shorter.");

            Assert.Equal(2, proposal.WordPlan.Count);
            runner.Apply(doc, proposal, "x");
            Assert.Equal("Set the new date.", blocks[0].InnerText.Trim());
        }

        [Fact]
        public void ARewrite_MayEmptyTheText_BesideAVariable()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Use the <MadCap:variable name=\"General.ProductName\" /></p>", out blocks);
            var runner = Runner(new FakeLlmClient(r => Runs("")));

            Assert.Single(runner.Rewrite(doc, blocks, "Only the name.").WordPlan);
        }

        // ---- characters a topic can't hold ----

        /// <summary>Characters from their code units in hex: a test's name can't carry half of a pair, so the test runner changes it.</summary>
        internal static string Chars(string hex) { return new string(hex.Split(' ').Select(h => (char)System.Convert.ToInt32(h, 16)).ToArray()); }

        public static readonly IEnumerable<object[]> Unwritable = new[]
        {
            new object[] { "0001" }, new object[] { "000B" }, new object[] { "001F" }, new object[] { "FFFE" }, new object[] { "FFFF" },
            new object[] { "D83D" }, new object[] { "DE00" }, new object[] { "DE00 D83D" }
        };

        // Characters near those that a topic holds well.
        public static readonly IEnumerable<object[]> Writable = new[]
        {
            new object[] { "\uD83D\uDE00" }, new object[] { "\u00A0" }, new object[] { "\u2028" }, new object[] { "\u0085" }, new object[] { "\uFFFD" },
            new object[] { "\t" }, new object[] { "&" }, new object[] { "\u4E2D\u6587" }
        };

        [Theory]
        [MemberData(nameof(Unwritable))]
        public void ARewrite_WithACharacterATopicCantHold_IsRefused(string code)
        {
            var bad = Chars(code);
            List<XmlNode> blocks;
            var doc = Topic("<p>Set the date.</p>", out blocks);
            var runner = Runner(new FakeLlmClient(r => Runs("Set the" + bad + " new date.")));

            var proposal = runner.Rewrite(doc, blocks, "Better.");

            Assert.Empty(proposal.WordPlan);
            Assert.Contains(proposal.Notes, n => n.StartsWith(NotMade));
        }

        [Theory]
        [MemberData(nameof(Writable))]
        public void ARewrite_WithAnUnusualCharacterATopicCanHold_IsMade(string fine)
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Set the date.</p>", out blocks);
            var runner = Runner(new FakeLlmClient(r => Runs("Set the" + fine + " new date.")));

            var proposal = runner.Rewrite(doc, blocks, "Better.");
            runner.Apply(doc, proposal, "x");

            Assert.Equal("Set the" + fine + " new date.", blocks[0].InnerText);
        }

        [Fact]
        public void ARewrite_WithAnUnwritableCharacter_IsAskedForOnceMore()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Set the date.</p>", out blocks);
            var asked = 0;
            var runner = Runner(new FakeLlmClient(r => Runs(asked++ == 0 ? "Set the\u0001 new date." : "Set the new date.")));

            var proposal = runner.Rewrite(doc, blocks, "Better.");
            runner.Apply(doc, proposal, "x");

            Assert.Equal(2, asked);
            Assert.Equal("Set the new date.", blocks[0].InnerText);
        }

        [Theory]
        [MemberData(nameof(Unwritable))]
        public void AReviewsReplacement_WithACharacterATopicCantHold_IsNotOffered(string code)
        {
            var bad = Chars(code);
            List<XmlNode> blocks;
            Topic("<p>Set the date.</p>", out blocks);
            var json = new JObject { ["findings"] = new JArray(new JObject { ["run_id"] = "r1", ["excerpt"] = "date", ["rule_id"] = "general", ["rule"] = "x", ["severity"] = "warning", ["replacement"] = "day" + bad, ["why"] = "Say day." }) };
            int dropped;

            var found = Contracts.ReadReview(json, RunMap.Of(blocks), out dropped).Single();

            Assert.Null(found.Replacement);
            Assert.Equal("Say day.", found.Suggestion);
        }

        [Theory]
        [MemberData(nameof(Unwritable))]
        public void AltText_NeverKeepsACharacterATopicCantHold(string code)
        {
            var bad = Chars(code);
            var runner = Runner(new FakeLlmClient(r => new JObject { ["alt"] = "The list" + bad + " of payees", ["decorative"] = false }.ToString()));
            var alt = runner.SuggestAlt(new LlmImageFile { MediaType = "image/png", Base64 = "iVBO" }, "");
            Assert.Equal("The list of payees", alt);

            List<XmlNode> blocks;
            var doc = Topic("<p>The list. <img src=\"a.png\" /></p>", out blocks);
            Assert.Throws<System.InvalidOperationException>(() => AltText.Apply(doc, blocks[0], "a.png", "The list" + bad));
            Assert.Empty(doc.Replacements);
        }

        // ---- the words of inline code in Restructure ----

        [Theory]
        [InlineData("code")]
        [InlineData("kbd")]
        [InlineData("samp")]
        [InlineData("var")]
        public void ARestructure_ThatChangesWordsInCode_IsRefused(string element)
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Run <" + element + ">sync --all</" + element + "> once. Then wait.</p>", out blocks);
            var llm = new FakeLlmClient(r => Revised("<p>Run <" + element + ">sync --everything</" + element + "> once.</p><p>Then wait.</p>"));
            var runner = Runner(llm);

            var proposal = runner.Restructure(doc, blocks, "Split it.");

            Assert.False(proposal.Validation.IsValid);
            Assert.Equal(2, llm.Requests.Count);   // told once what to put back
            Assert.Contains("sync --all", llm.Requests[1].User.Substring(llm.Requests[0].User.Length));
            Assert.Throws<ChangeNotMadeException>(() => runner.Apply(doc, proposal, "x"));
            Assert.Empty(doc.Replacements);
        }

        [Fact]
        public void ARestructure_ThatChangesAPreformattedBlock_IsRefused()
        {
            List<XmlNode> blocks;
            var doc = Topic("<div><p>Use this. It works.</p><pre>a = 1\nb = 2</pre></div>", out blocks);
            var runner = Runner(new FakeLlmClient(r => Revised("<div><p>Use this.</p><p>It works.</p><pre>a = 1\nb = 3</pre></div>")));

            Assert.False(runner.Restructure(doc, blocks, "Split it.").Validation.IsValid);
        }

        [Fact]
        public void ARestructure_ThatJoinsLinesOfAPreformattedBlock_IsRefused()
        {
            List<XmlNode> blocks;
            var doc = Topic("<div><p>Use this. It works.</p><pre>a = 1\nb = 2</pre></div>", out blocks);
            var runner = Runner(new FakeLlmClient(r => Revised("<div><p>Use this.</p><p>It works.</p><pre>a = 1 b = 2</pre></div>")));

            Assert.False(runner.Restructure(doc, blocks, "Split it.").Validation.IsValid);
        }

        [Theory]
        [InlineData("<p></p>")]
        [InlineData("<ul><li> </li></ul>")]
        [InlineData("<table><tr><td></td></tr></table>")]
        [InlineData("<p>Set the date.</p><p></p>")]
        public void ARestructure_WithNoWords_IsRefused(string answer)
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Set the date.</p>", out blocks);
            var proposal = Runner(new FakeLlmClient(r => Revised(answer))).Restructure(doc, blocks, "Shorter.");
            Assert.False(proposal.Validation.IsValid);
        }

        [Theory]
        [InlineData("<p>Run <code>sync --all</code> once. Then wait.</p>", "<p>Run <code>sync --all</code> once.</p><p>Then wait.</p>")]
        [InlineData("<p>Run <code>sync --all</code> once. Then wait.</p>", "<p>First,</p><ul><li>run <code>sync --all</code> once</li><li>wait</li></ul>")]
        [InlineData("<p>Run <code>a</code>, then <code>b</code>.</p>", "<p>Before <code>b</code>:</p><p>Run <code>a</code>.</p>")]          // the order may change
        [InlineData("<p>Type yes and run <code>a</code>. Then wait.</p>", "<p>Type <code>yes</code> and run <code>a</code>.</p><p>Then wait.</p>")]   // more code
        [InlineData("<p>Run <code>sync\n   --all</code> once. Then wait.</p>", "<p>Run <code>sync --all</code> once.</p><p>Then wait.</p>")]   // a wrapped line
        [InlineData("<p>Select <b>Pay</b> now. Then wait.</p>", "<p>Select <b>Pay bill</b> now.</p><p>Then wait.</p>")]   // not code
        public void ARestructure_ThatKeepsTheWordsInCode_IsOffered(string was, string now)
        {
            List<XmlNode> blocks;
            var doc = Topic(was, out blocks);
            var runner = Runner(new FakeLlmClient(r => Revised(now)));

            var proposal = runner.Restructure(doc, blocks, "Split it.");

            Assert.True(proposal.Validation.IsValid, proposal.Validation.ToString());
        }
    }
}

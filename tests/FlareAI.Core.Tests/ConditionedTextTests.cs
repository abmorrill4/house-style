using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// Text under a condition can be internal, so the AI never gets the chance to move it: a rewrite leaves a block alone when
    /// only part of it has a condition, and a description is drafted without that text.
    /// </summary>
    public class ConditionedTextTests
    {
        /// <summary>What the writer reads about a block that was left alone.</summary>
        private static string Left(string opening) { return "House Style left \"" + opening + "\" as it was because not all of it has the same conditions."; }

        private static ActionRunner Runner(FakeLlmClient llm) { return new ActionRunner(llm, new PromptBuilder(null), 1024); }

        private static FakeDocumentAdapter Topic(string blocks, out List<XmlNode> added)
        {
            var doc = new FakeDocumentAdapter("sample-topic.htm");
            var body = doc.Document.SelectSingleNode("//body");
            added = new List<XmlNode>();
            foreach (var b in XhtmlFragment.ParseInto(blocks, doc.Document)) { body.AppendChild(b); added.Add(b); }
            return doc;
        }

        /// <summary>Moves the words of the second piece into the first, as the model did.</summary>
        private static string MovesTheWords(string user)
        {
            var runs = FakeLlmClient.MarkedRuns(user);
            var changes = new JArray();
            if (runs.Count > 1)
            {
                changes.Add(new JObject { ["run_id"] = runs[0].Key, ["text"] = runs[0].Value.TrimEnd() + " " + runs[1].Value.Trim() + " " });
                changes.Add(new JObject { ["run_id"] = runs[1].Key, ["text"] = "" });
            }
            return new JObject { ["changes"] = changes, ["needs_restructure"] = false, ["note"] = "" }.ToString();
        }

        [Theory]
        [InlineData("<p>Call support <span MadCap:conditions=\"Default.Internal\">or Sam on 5550199</span></p>")]
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Sam on 5550199.</li></ul>")]
        [InlineData("<table><tr><td>Support</td></tr><tr MadCap:conditions=\"Default.Internal\"><td>Sam</td></tr></table>")]
        [InlineData("<p MadCap:conditions=\"Default.Print\">Call support <span MadCap:conditions=\"Default.Internal\">or Sam</span></p>")]
        [InlineData("<p>Call <b MadCap:conditions=\"Default.Internal\">Sam</b> on <b MadCap:conditions=\"Default.Print\">5550199</b></p>")]
        [InlineData("<p>Call support or run <code MadCap:conditions=\"Default.Internal\">open-ticket --sam</code></p>")]
        [InlineData("<p MadCap:conditions=\"Default.Internal\">Run <code MadCap:conditions=\"Default.Print\">open-ticket</code> now</p>")]
        public void ARewrite_LeavesABlock_WhenPartOfItHasACondition(string block)
        {
            List<XmlNode> blocks;
            var doc = Topic(block, out blocks);
            var before = blocks[0].OuterXml;
            var llm = new FakeLlmClient(r => MovesTheWords(r.User));
            var runner = Runner(llm);

            var proposal = runner.Rewrite(doc, blocks, "Shorter.");

            Assert.Empty(llm.Requests);
            Assert.Empty(proposal.WordPlan);
            Assert.StartsWith("House Style left \"", Assert.Single(proposal.Notes));
            Assert.EndsWith("because not all of it has the same conditions.", proposal.Notes[0]);
            runner.Apply(doc, proposal, "x");
            Assert.Equal(before, blocks[0].OuterXml);
        }

        [Theory]
        [InlineData("<p MadCap:conditions=\"Default.Print\">Call support <b>now</b></p>")]                       // all of it, once
        [InlineData("<p>Call support <b>now</b></p>")]
        [InlineData("<p><span MadCap:conditions=\"Default.A,Default.B\">Call support </span><span MadCap:conditions=\"Default.B, Default.A\">now</span></p>")]   // the same two
        [InlineData("<p>Call support <b MadCap:conditions=\"\">now</b></p>")]                                     // no condition in it
        [InlineData("<p>Call support <b>now</b><img src=\"a.png\" MadCap:conditions=\"Default.Print\" /></p>")]      // a picture has no words to move
        public void ARewrite_IsStillMade_WhenEveryWordHasTheSameConditions(string block)
        {
            List<XmlNode> blocks;
            var doc = Topic(block, out blocks);
            var runner = Runner(new FakeLlmClient(r => MovesTheWords(r.User)));

            var proposal = runner.Rewrite(doc, blocks, "Shorter.");
            runner.Apply(doc, proposal, "x");

            Assert.Equal("Call support now", blocks[0].InnerText.Trim());
            Assert.DoesNotContain(proposal.Notes, n => n.Contains("conditions"));
        }

        [Fact]
        public void ARewrite_OfSeveralParagraphs_StillChangesTheOthers()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Set the date.</p><p>Call support <span MadCap:conditions=\"Default.Internal\">or Sam</span></p><p MadCap:conditions=\"Default.Internal\">Set the time.</p>", out blocks);
            var llm = new FakeLlmClient(r => FakeLlmClient.EditRuns(r, t => t.Replace("Set", "Choose").Replace("Call", "Phone")));
            var runner = Runner(llm);

            var proposal = runner.Rewrite(doc, blocks, "Better.");
            runner.Apply(doc, proposal, "x");

            Assert.Equal(new[] { "Choose the date.", "Call support or Sam", "Choose the time." }, blocks.Select(b => b.InnerText));
            Assert.DoesNotContain(llm.Requests, r => r.User.Contains("or Sam"));
            Assert.Equal(new[] { Left("Call support or Sam") }, proposal.Notes);   // and which one it was
        }

        [Fact]
        public void AReplyInAskAi_CantMoveWordsOutOfACondition()
        {
            List<XmlNode> blocks;
            var doc = Topic("<p>Call support <span MadCap:conditions=\"Default.Internal\">or Sam on 5550199</span></p>", out blocks);
            var runner = Runner(new FakeLlmClient(r => new JObject
            {
                ["kind"] = "change", ["answer"] = "Shorter now.", ["needs_restructure"] = false, ["note"] = "", ["rule_ids"] = new JArray(),
                ["changes"] = new JArray(new JObject { ["run_id"] = "r1", ["text"] = "Call support or Sam on 5550199 " }, new JObject { ["run_id"] = "r2", ["text"] = "" })
            }.ToString()));

            var turn = runner.Converse(doc, new Conversation(blocks), "Make it shorter.");

            Assert.False(turn.IsChange);
            Assert.Contains(Left("Call support or Sam on 5550199"), turn.Answer);
        }

        private static ActionRunner Answers(string revised, out FakeLlmClient llm)
        {
            llm = new FakeLlmClient(r => new JObject { ["findings"] = new JArray(), ["changes"] = new JArray(), ["needs_restructure"] = false, ["note"] = "", ["revised"] = revised }.ToString());
            return Runner(llm);
        }

        /// <summary>The marked text is still there, and its words are also where everyone sees them.</summary>
        [Theory]
        [InlineData("<p>Call support <span MadCap:conditions=\"Default.Internal\">or Sam on 5550199</span></p>", "<p>Call support or Sam on 5550199.</p><p><span MadCap:conditions=\"Default.Internal\">or Sam on 5550199</span></p>", "Sam")]
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Sam.</li></ul>", "<ul><li>Call support. Call Sam.</li><li MadCap:conditions=\"Default.Internal\">Call Sam.</li></ul>", "Sam")]
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Sam's team.</li></ul>", "<ul><li>Call support or Sam.</li><li MadCap:conditions=\"Default.Internal\">Call Sam's team.</li></ul>", "Sam")]
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Sam.</li></ul>", "<ul><li>Ask for SAM first.</li><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Sam.</li></ul>", "SAM")]
        [InlineData("<div><p MadCap:conditions=\"Default.Internal\">Call Sam.</p><p MadCap:conditions=\"Default.Print\">Call support.</p></div>", "<div><p MadCap:conditions=\"Default.Internal\">Call Sam.</p><p MadCap:conditions=\"Default.Print\">Call support.</p><p MadCap:conditions=\"Default.Print\">Sam helps.</p></div>", "Sam")]
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Don on 5550199.</li></ul>", "<ul><li>Call support, or ask Don.</li><li MadCap:conditions=\"Default.Internal\">Call Don on 5550199.</li></ul>", "Don")]   // a name, not the start of "don't"
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Won.</li></ul>", "<ul><li>Call Won or support.</li><li MadCap:conditions=\"Default.Internal\">Call Won.</li></ul>", "Won")]
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call O'Ha.</li></ul>", "<ul><li>Call Ha or support.</li><li MadCap:conditions=\"Default.Internal\">Call O'Ha.</li></ul>", "Ha")]
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Sam\u2019s team.</li></ul>", "<ul><li>Call support or Sam.</li><li MadCap:conditions=\"Default.Internal\">Call Sam\u2019s team.</li></ul>", "Sam")]
        public void ARestructure_ThatCopiesWordsOutOfACondition_IsRefused(string block, string answer, string word)
        {
            List<XmlNode> blocks;
            var doc = Topic(block, out blocks);
            FakeLlmClient llm;
            var proposal = Answers(answer, out llm).Restructure(doc, blocks, "Split it.");

            Assert.False(proposal.Validation.IsValid);
            Assert.Contains("a style class or condition", proposal.Validation.Refusal);
            Assert.Equal(2, llm.Requests.Count);   // told once which words
            Assert.Contains(word, llm.Requests[1].User.Substring(llm.Requests[0].User.Length));
        }

        [Theory]
        [InlineData("<p MadCap:conditions=\"Default.Internal\">Call Sam. Then wait.</p>", "<p MadCap:conditions=\"Default.Internal\">Call Sam.</p><p MadCap:conditions=\"Default.Internal\">Then wait.</p>")]
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Sam.</li></ul>", "<p>Do one of these:</p><ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Call Sam.</li></ul>")]
        [InlineData("<ul><li>Open the settings.</li><li MadCap:conditions=\"Default.Internal\">Don't tell Sam's team.</li></ul>", "<ul><li>If it isn't open, open the app's settings.</li><li MadCap:conditions=\"Default.Internal\">Don't tell Sam's team.</li></ul>")]   // the s of Sam's
        [InlineData("<p>Open Settings. Select Reset. <span MadCap:conditions=\"Default.Internal\">Ask Sam to do this.</span></p>", "<p>To reset this:</p><ol><li>Open Settings.</li><li>Select Reset. <span MadCap:conditions=\"Default.Internal\">Ask Sam to do this.</span></li></ol>")]   // small words say nothing
        [InlineData("<ul><li>Call support or wait.</li><li MadCap:conditions=\"Default.Internal\">Call Sam.</li></ul>", "<ul><li>Call support.</li><li>Or call and wait.</li><li MadCap:conditions=\"Default.Internal\">Call Sam.</li></ul>")]   // "call" is in both
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Check that you're ready.</li></ul>", "<ul><li>Call support after we've checked.</li><li MadCap:conditions=\"Default.Internal\">Check that you're ready.</li></ul>")]   // the ends of short forms say nothing
        [InlineData("<ul><li>Call support.</li><li MadCap:conditions=\"Default.Internal\">Check that it\u2019ll start.</li></ul>", "<ul><li>Call support and they\u2019ll help.</li><li MadCap:conditions=\"Default.Internal\">Check that it\u2019ll start.</li></ul>")]
        [InlineData("<ul><li>Open the settings.</li><li MadCap:conditions=\"Default.Internal\">It wasn't Sam.</li></ul>", "<ul><li>If it wasn't open, open the settings.</li><li MadCap:conditions=\"Default.Internal\">It wasn't Sam.</li></ul>")]
        public void ARestructure_ThatKeepsThemThere_IsOffered(string block, string answer)
        {
            List<XmlNode> blocks;
            var doc = Topic(block, out blocks);
            FakeLlmClient llm;
            var proposal = Answers(answer, out llm).Restructure(doc, blocks, "Split it.");
            Assert.True(proposal.Validation.IsValid, proposal.Validation.ToString());
        }

        /// <summary>Alt text is checked against the paragraph where it stands, under the topic's or the list item's own condition.</summary>
        [Theory]
        [InlineData("<html MadCap:conditions=\"Default.Print\" xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><body><p>Select Save. <img src=\"a.png\" /></p></body></html>")]
        [InlineData("<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><body><ul><li MadCap:conditions=\"Default.Print\"><p>Select Save. <img src=\"a.png\" /></p></li></ul></body></html>")]
        public void AltText_IsAdded_UnderACondition(string topic)
        {
            var path = Path.Combine(Path.GetTempPath(), "flareai-cond-" + Guid.NewGuid().ToString("N") + ".htm");
            File.WriteAllText(path, topic);
            try
            {
                var doc = new FakeDocumentAdapter(path, true);
                AltText.Apply(doc, doc.Document.SelectSingleNode("//p"), "a.png", "The Save button");
                Assert.Single(doc.Replacements);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void ADescription_IsDraftedWithoutTextUnderACondition()
        {
            var root = Path.Combine(Path.GetTempPath(), "flareai-cond-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "Content", "Snippets"));
            try
            {
                const string ns = " xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"";
                File.WriteAllText(Path.Combine(root, "T.flprj"), "<CatapultProject />");
                File.WriteAllText(Path.Combine(root, "Content", "Snippets", "s.flsnp"), "<html" + ns + "><body><p>Snippet words. <i MadCap:conditions=\"Default.Internal\">Hidden four.</i></p></body></html>");
                File.WriteAllText(Path.Combine(root, "Content", "Snippets", "i.flsnp"), "<html MadCap:conditions=\"Default.Internal\"" + ns + "><body><p>Hidden five.</p></body></html>");
                var topic = Path.Combine(root, "Content", "t.htm");
                File.WriteAllText(topic, "<html" + ns + "><body><h1>Pay a bill</h1><p>Pay from any account. <span MadCap:conditions=\"Default.Internal\">Hidden one.</span></p>" +
                                         "<p MadCap:conditions=\"Default.Internal\">Hidden two.</p><ul><li>Choose a payee.</li><li MadCap:conditions=\"Default.Internal\">Hidden three.</li></ul>" +
                                         "<MadCap:snippetBlock src=\"Snippets/s.flsnp\" /><MadCap:snippetBlock src=\"Snippets/i.flsnp\" /><p MadCap:conditions=\"\">Plain words.</p></body></html>");
                var doc = new FakeDocumentAdapter(topic, true);
                var runner = Runner(new FakeLlmClient(r => "{}"));

                var read = runner.ReadForAssist(runner.PickAllBlocks(doc), topic).Named;

                Assert.DoesNotContain("Hidden", read);
                foreach (var kept in new[] { "Pay a bill", "Pay from any account.", "Choose a payee.", "Snippet words.", "Plain words." }) Assert.Contains(kept, read);
                Assert.Contains("Hidden two.", doc.Document.InnerText);   // the topic itself is not touched
            }
            finally { Directory.Delete(root, true); }
        }

        /// <summary>The command says so before its window opens: an error there would offer to report a problem.</summary>
        [Theory]
        [InlineData("<p MadCap:conditions=\"Default.Internal\">Call Sam.</p>", "All of this topic's text has a condition, so House Style didn't draft from it.")]
        [InlineData("<p MadCap:conditions=\"Default.Internal\">Call Sam.</p><p> </p>", "All of this topic's text has a condition, so House Style didn't draft from it.")]
        [InlineData("<p MadCap:conditions=\"Default.Internal\">Call Sam.</p><p>Call support.</p>", null)]
        [InlineData("<p MadCap:conditions=\"Default.Internal\">Call Sam.</p><MadCap:snippetBlock src=\"s.flsnp\" />", null)]   // the snippet has words
        [InlineData("<p>Call support.</p>", null)]
        [InlineData("<MadCap:snippetBlock src=\"i.flsnp\" />", "All of this topic's text has a condition, so House Style didn't draft from it.")]
        [InlineData("<MadCap:snippetBlock src=\"s.flsnp\" />", null)]
        [InlineData("<MadCap:snippetBlock src=\"gone.flsnp\" />", null)]   // nothing was left out for its condition
        [InlineData("<MadCap:snippetBlock src=\"s.flsnp\" MadCap:conditions=\"Default.Internal\" />", "All of this topic's text has a condition, so House Style didn't draft from it.")]
        [InlineData("<p MadCap:conditions=\"Default.Internal\"><img src=\"a.png\" /></p><p> </p>", null)]
        public void ATopic_WhoseEveryWordHasACondition_SaysWhyThereIsNoDraft(string body, string refusal)
        {
            var root = Path.Combine(Path.GetTempPath(), "flareai-cond-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                const string ns = " xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"";
                var path = Path.Combine(root, "t.htm");
                File.WriteAllText(Path.Combine(root, "T.flprj"), "<CatapultProject />");
                File.WriteAllText(Path.Combine(root, "s.flsnp"), "<html" + ns + "><body><p>Snippet words.</p></body></html>");
                File.WriteAllText(Path.Combine(root, "i.flsnp"), "<html MadCap:conditions=\"Default.Internal\"" + ns + "><body><p>Hidden words.</p></body></html>");
                File.WriteAllText(path, "<html" + ns + "><body>" + body + "</body></html>");
                var llm = new FakeLlmClient(r => "{}");
                Assert.Equal(refusal, Runner(llm).AssistRefusal(new FakeDocumentAdapter(path, true)));
                Assert.Empty(llm.Requests);
            }
            finally { Directory.Delete(root, true); }
        }
    }
}

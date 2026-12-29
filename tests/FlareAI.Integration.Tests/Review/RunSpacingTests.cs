using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>The spaces at a run's two ends, whatever the model does with them (#573), for every preset on the Rewrite menu.</summary>
    public class RunSpacingTests
    {
        private const string V = "<MadCap:variable name=\"General.ProductName\" />";
        private const string N = "\u00A0";

        private static readonly string[][] Cases =
        {
            // body, the run, the model's answer, what the paragraph reads
            new[] { "<p>Click <b>OK</b>, to continue.</p>", "r3", " to continue.", "Click OK to continue." },          // punctuation removed
            new[] { "<p>Click <b>OK</b>, to continue.</p>", "r3", "to continue.", "Click OK to continue." },
            new[] { "<p>Click <b>OK</b>\u2014to continue.</p>", "r3", "to continue.", "Click OK to continue." },
            new[] { "<p>Click <b>OK</b> to continue.</p>", "r3", ", to continue.", "Click OK, to continue." },          // punctuation added
            new[] { "<p>Select (<b>File</b> menu.</p>", "r1", "Select", "Select File menu." },
            new[] { "<p>Click <b>OK</b> too continue.</p>", "r3", "to continue.", "Click OK to continue." },          // first word changed
            new[] { "<p>The <b>file</b>s is ready.</p>", "r3", "s are ready.", "The files are ready." },
            new[] { "<p>The <b>file</b>'s are ready.</p>", "r3", "s are ready.", "The files are ready." },
            new[] { "<p><b>Click</b>the button.</p>", "r2", " the button.", "Click the button." },
            new[] { "<p><b>Save</b>, <b>Close</b></p>", "r2", "", "Save Close" },                                      // run becomes empty
            new[] { "<p>Press the <b>Save</b> button.</p>", "r1", "Push the", "Push the Save button." },               // trailing space lost
            new[] { "<p>Click" + N + "<b>OK</b>" + N + "now.</p>", "r3", "now, please.", "Click" + N + "OK" + N + "now, please." },
            new[] { "<p>Press" + N + "Enter to countinue.</p>", "r1", "Press Enter to continue.", "Press" + N + "Enter to continue." },
            new[] { "<p>Open " + V + ", to begin.</p>", "r2", "to begin.", "Open  to begin." },                         // beside a variable
            new[] { "<p>Open " + V + " too begin.</p>", "r2", "to begin.", "Open  to begin." },
            new[] { "<p>See <a href=\"a.htm\">Help</a>, for more.</p>", "r3", "for more.", "See Help for more." },     // beside a link
            new[] { "<p>Open the <a href=\"a.htm\">payments page</a>and choose youre account.</p>", "r3", " and choose your account.", "Open the payments page and choose your account." },
            new[] { "<p>Open the <a href=\"a.htm\">payments page</a>and choose your account.</p>", "r3", " and choose your account.", "Open the payments page and choose your account." },
        };

        /// <summary>
        /// Cases only Fix Grammar may make: the answer changes the words finishing the sentence begun before the markup, or
        /// only adds a space (8 and 17).
        /// </summary>
        private static readonly int[] OnlyCorrections = { 0, 1, 2, 3, 5, 6, 7, 8, 11, 13, 14, 15, 16, 17 };

        /// <summary>Cases whose answer Change All leaves alone, since no check without AI says the same.</summary>
        private static readonly int[] NotCorrections = { 0, 1, 2, 3, 4, 6, 7, 8, 9, 10, 11, 13, 15, 17 };

        public static IEnumerable<object[]> Table()
        {
            foreach (var preset in new[] { RewritePresets.FixGrammar, RewritePresets.Shorten, RewritePresets.Simplify })
                for (var i = 0; i < Cases.Length; i++) yield return new object[] { preset.Id, i };
        }

        [Theory, MemberData(nameof(Table))]
        public void TheWordsStayApart(string preset, int i)
        {
            var c = Cases[i];
            var p = new[] { RewritePresets.FixGrammar, RewritePresets.Shorten, RewritePresets.Simplify }.Single(x => x.Id == preset);
            var answer = new JObject
            {
                ["changes"] = new JArray(new JObject { ["run_id"] = c[1], ["text"] = c[2] }), ["needs_restructure"] = false, ["note"] = ""
            };
            var llm = new ScriptedLlmClient().WhenTask("rewrite", answer.ToString());
            using (var fx = ReviewFixture.Scratch("<ul>" + c[0].Replace("<p>", "<li>").Replace("</p>", "</li>") + "</ul>", llm))
            {
                var blocks = new List<XmlNode> { BlockSelector.FindBody(fx.Doc.Document).FirstChild.FirstChild };
                var before = blocks[0].InnerText;
                var proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(p), true, "rewrite", p.CorrectsOnly);

                var unchanged = p.CorrectsOnly ? NotCorrections.Contains(i) : OnlyCorrections.Contains(i);
                // In 16 the spelling is certain and the missing space is not.
                var expected = i == 16 && p.CorrectsOnly ? before.Replace("youre", "your") : unchanged ? before : c[3];
                Assert.Equal(expected, proposal.ProposedBlocks[0].InnerText);
            }
        }

        /// <summary>
        /// Flare puts a paragraph inside the paragraph for a change at the start of text that follows an element, so a missing
        /// space after a link is left to the writer. A list item takes it.
        /// </summary>
        [Theory]
        [InlineData("<p>{0}</p>", "and choose your account.", "payments pageand choose your account.", "Add the space yourself.")]
        [InlineData("<p>{0}</p>", "and choose youre account.", "payments pageand choose your account.", "Add the space yourself.")]
        [InlineData("<ul><li>{0}</li></ul>", "and choose youre account.", "payments page and choose your account.", null)]
        public void AMissingSpaceAfterALink(string block, string tail, string reads, string why)
        {
            var llm = new ScriptedLlmClient().WhenTask("rewrite", "{\"changes\":[{\"run_id\":\"r3\",\"text\":\" and choose your account.\"}],\"needs_restructure\":false,\"note\":\"\"}");
            using (var fx = ReviewFixture.Scratch(string.Format(block, "Open the <a href=\"a.htm\">payments page</a>" + tail), llm))
            {
                var at = BlockSelector.FindBody(fx.Doc.Document).FirstChild;
                var blocks = new List<XmlNode> { at.LocalName == "ul" ? at.FirstChild : at };
                var proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);
                if (proposal.WordPlan.Count > 0) Assert.StartsWith("Applied as", fx.Runner.Apply(fx.Doc, proposal, "x"));   // nothing offered that Flare refuses
                foreach (var row in proposal.Suggestions.ToList()) fx.Runner.Apply(fx.Doc, proposal, row, "x");

                Assert.Contains(reads, fx.AcceptedText);
                if (why == null) Assert.Empty(proposal.Held);
                else Assert.Equal("House Style left out a change at \"and\" because Flare can't make a tracked change directly after a link. " + why, Assert.Single(proposal.Held));
            }
        }

        public static IEnumerable<object[]> PartlyWritable()
        {
            foreach (var command in new[] { "shorten", "simplify", "custom", "ask" })
            {
                yield return new object[] { command, "<p>Back up <b>data</b>, or you will lose the files when you reset</p>", "; you keep files when you reset" };
                yield return new object[] { command, "<p>Press <b>OK</b>, but do not close the window</p>", "; keep the window open" };
            }
        }

        /// <summary>Flare can't write the start of these, so none of the rewording is written: the rest alone says something else.</summary>
        [Theory]
        [MemberData(nameof(PartlyWritable))]
        public void ARewordingFlareCanOnlyWritePartOf_IsLeftOutWhole(string command, string body, string answer)
        {
            const string left = "because Flare can't make a tracked change directly after formatted text.";
            var json = new JObject
            {
                ["kind"] = "change", ["answer"] = "Done.", ["rule_ids"] = new JArray(),
                ["changes"] = new JArray(new JObject { ["run_id"] = "r3", ["text"] = answer }), ["needs_restructure"] = false, ["note"] = ""
            }.ToString();
            var llm = new ScriptedLlmClient().WhenTask(command == "ask" ? "converse" : "rewrite", json);
            using (var fx = ReviewFixture.Scratch(body, llm))
            {
                var blocks = RewriteProbe.Blocks(fx);
                var before = fx.Doc.Xml;
                if (command == "ask")
                {
                    var turn = fx.Runner.Converse(fx.Doc, new Conversation(blocks), "Change it.");
                    Assert.False(turn.IsChange);
                    Assert.Contains(left, turn.Answer);
                }
                else
                {
                    var instruction = command == "shorten" ? fx.Runner.PresetInstruction(RewritePresets.Shorten)
                                    : command == "simplify" ? fx.Runner.PresetInstruction(RewritePresets.Simplify)
                                    : "Make it friendlier.";
                    var proposal = fx.Runner.Rewrite(fx.Doc, blocks, instruction, true, "rewrite", false);
                    Assert.Empty(proposal.WordPlan);
                    Assert.Contains(left, Assert.Single(proposal.Held));
                }
                Assert.Equal(before, fx.Doc.Xml);
            }
        }

        public static IEnumerable<object[]> DroppedOpenings()
        {
            var cases = new[]
            {
                new[] { "<ul><li>Open the <b>user</b>'s file to see the data.</li></ul>", "r3", "file to view the data." },
                new[] { "<p><b>cloud</b>-based tools help teams work.</p>", "r2", "tools help teams work." },
                new[] { "<p>Click <b>Save</b> to keep the changes in the file.</p>", "r3", " the window closes." },
                new[] { "<p><b>Note</b>: do not delete the file.</p>", "r2", ": delete the file." },
                new[] { "<p><b>Note</b>: do not delete the file.</p>", "r2", ": do delete the file." },
                new[] { "<p>Open the <b>Users</b> page, then select Add.</p>", "r3", " and then select Add." },
                new[] { "<p>Open the <b>Payments</b> page to view payments.</p>", "r3", " menu to view payments." },
                new[] { "<p><b>cloud</b>-based tools help teams work.</p>", "r2", "based tools help teams work." },
                new[] { "<p>Open <b>setting</b>s before you start.</p>", "r3", " before you start." },
            };
            foreach (var c in cases)
                foreach (var command in new[] { "shorten", "simplify", "custom", "ask" })
                    yield return new object[] { command, c[0], c[1], c[2] };
        }

        /// <summary>A rewrite that drops or changes the words finishing the sentence begun before the markup is refused, and the writer is told.</summary>
        [Theory]
        [MemberData(nameof(DroppedOpenings))]
        public void ARewriteThatDropsTheSentencesOpening_IsRefused(string command, string body, string run, string answer)
        {
            const string left = "House Style didn't make a suggested change to";
            var json = new JObject
            {
                ["kind"] = "change", ["answer"] = "Fixed.", ["rule_ids"] = new JArray(),
                ["changes"] = new JArray(new JObject { ["run_id"] = run, ["text"] = answer }), ["needs_restructure"] = false, ["note"] = ""
            }.ToString();
            var llm = new ScriptedLlmClient().WhenTask(command == "ask" ? "converse" : "rewrite", json);
            using (var fx = ReviewFixture.Scratch(body, llm))
            {
                var at = BlockSelector.FindBody(fx.Doc.Document).FirstChild;
                var blocks = new List<XmlNode> { at.LocalName == "ul" ? at.FirstChild : at };
                var before = fx.Doc.Xml;
                if (command == "ask")
                {
                    var turn = fx.Runner.Converse(fx.Doc, new Conversation(blocks), "Fix it.");
                    Assert.False(turn.IsChange);
                    Assert.StartsWith("No wording changes. " + left, turn.Answer);
                    Assert.DoesNotContain("Fixed.", turn.Answer);
                }
                else
                {
                    var instruction = command == "shorten" ? fx.Runner.PresetInstruction(RewritePresets.Shorten)
                                    : command == "simplify" ? fx.Runner.PresetInstruction(RewritePresets.Simplify)
                                    : "Make it friendlier.";
                    var proposal = fx.Runner.Rewrite(fx.Doc, blocks, instruction, true, "rewrite", false);
                    Assert.Empty(proposal.WordPlan);
                    Assert.StartsWith(left, Assert.Single(proposal.LeftOut.Values));
                    Assert.Contains(left, proposal.NothingToApply(false));
                }
                Assert.Equal(before, fx.Doc.Xml);
            }
        }

        /// <summary>An answer that hands every run back as it was, or with its end spaces gone, changes nothing.</summary>
        [Fact]
        public void TheSameTextBackChangesNothing_OverTheCorpus()
        {
            var runs = 0;
            var files = Directory.GetFiles(Path.Combine(RepoRoot(), "corpus"), "*.htm", SearchOption.AllDirectories);
            foreach (var file in files)
            {
                XmlDocument doc;
                try { doc = SafeXml.Load(file, true); }
                catch (XmlException) { continue; }
                var body = BlockSelector.FindBody(doc);
                if (body == null) continue;
                foreach (var block in body.ChildNodes.OfType<XmlElement>())
                {
                    var map = RunMap.Of(new List<XmlNode> { block });
                    runs += map.Ids.Count;
                    foreach (var trimmed in new[] { false, true })
                    {
                        var json = new JObject { ["changes"] = new JArray(map.Ids.Select(id => new JObject { ["run_id"] = id, ["text"] = trimmed ? map.Texts[id].Trim() : map.Texts[id] })) };
                        var errors = new List<string>();
                        bool restructure; string note;
                        var changes = Contracts.ReadRewrite(json, map, errors, out restructure, out note);
                        Assert.True(changes.Count == 0 && errors.Count == 0, file + ": " + string.Join(" ", errors.ToArray()) + string.Join("|", changes.Values.ToArray()));
                    }
                }
            }
            Assert.True(runs > 1000, "Only " + runs + " runs read");
        }

        private static string RepoRoot()
        {
            var d = new DirectoryInfo(System.AppDomain.CurrentDomain.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "FlareAI.sln"))) d = d.Parent;
            return d.FullName;
        }
    }
}

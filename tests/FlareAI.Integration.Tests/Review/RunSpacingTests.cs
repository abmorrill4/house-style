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
            new[] { "<p>Open the <a href=\"a.htm\">payments page</a>and choose you account.</p>", "r3", " and choose your account.", "Open the payments page and choose your account." },
            new[] { "<p>Open the <a href=\"a.htm\">payments page</a>and choose your account.</p>", "r3", " and choose your account.", "Open the payments page and choose your account." },
        };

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
                var proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(p), true, "rewrite", p.CorrectsOnly);

                Assert.Equal(c[3], proposal.ProposedBlocks[0].InnerText);
            }
        }

        /// <summary>
        /// Flare puts a paragraph inside the paragraph for a change at the start of text that follows an element, so a missing
        /// space after a link is left to the writer. A list item takes it.
        /// </summary>
        [Theory]
        [InlineData("<p>{0}</p>", "and choose your account.", "payments pageand choose your account.", "Add the space yourself.")]
        [InlineData("<p>{0}</p>", "and choose you account.", "payments pageand choose your account.", "Add the space yourself.")]
        [InlineData("<ul><li>{0}</li></ul>", "and choose you account.", "payments page and choose your account.", null)]
        public void AMissingSpaceAfterALink(string block, string tail, string reads, string why)
        {
            var llm = new ScriptedLlmClient().WhenTask("rewrite", "{\"changes\":[{\"run_id\":\"r3\",\"text\":\" and choose your account.\"}],\"needs_restructure\":false,\"note\":\"\"}");
            using (var fx = ReviewFixture.Scratch(string.Format(block, "Open the <a href=\"a.htm\">payments page</a>" + tail), llm))
            {
                var at = BlockSelector.FindBody(fx.Doc.Document).FirstChild;
                var blocks = new List<XmlNode> { at.LocalName == "ul" ? at.FirstChild : at };
                var proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);
                if (proposal.WordPlan.Count > 0) Assert.StartsWith("Applied as", fx.Runner.Apply(fx.Doc, proposal, "x"));   // nothing offered that Flare refuses

                Assert.Contains(reads, fx.AcceptedText);
                if (why == null) Assert.Empty(proposal.Held);
                else Assert.Equal("House Style left out a change at \"and\" because Flare can't make a tracked change directly after a link. " + why, Assert.Single(proposal.Held));
            }
        }

        /// <summary>A rewrite that drops the words finishing the sentence begun before the markup is refused, and the writer is told.</summary>
        [Theory]
        [InlineData("<ul><li>Open the <b>user</b>'s file to see the data.</li></ul>", "r3", "file to view the data.")]
        [InlineData("<p><b>cloud</b>-based tools help teams work.</p>", "r2", "tools help teams work.")]
        [InlineData("<p>Click <b>Save</b> to keep the changes in the file.</p>", "r3", " the window closes.")]
        [InlineData("<p><b>Note</b>: do not delete the file.</p>", "r2", ": delete the file.")]
        public void ARewriteThatDropsTheSentencesOpening_IsRefused(string body, string run, string answer)
        {
            var json = new JObject { ["changes"] = new JArray(new JObject { ["run_id"] = run, ["text"] = answer }), ["needs_restructure"] = false, ["note"] = "" };
            var llm = new ScriptedLlmClient().WhenTask("rewrite", json.ToString());
            using (var fx = ReviewFixture.Scratch(body, llm))
            {
                var at = BlockSelector.FindBody(fx.Doc.Document).FirstChild;
                var blocks = new List<XmlNode> { at.LocalName == "ul" ? at.FirstChild : at };
                var proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.Simplify), true, "rewrite", false);

                Assert.Empty(proposal.WordPlan);
                Assert.StartsWith("House Style didn't make a suggested change to", Assert.Single(proposal.LeftOut.Values));
                Assert.Contains("House Style didn't make a suggested change", proposal.NothingToApply(false));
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

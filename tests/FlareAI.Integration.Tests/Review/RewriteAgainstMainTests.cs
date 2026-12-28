using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>Runs one crafted answer through a rewrite command and returns what the topic reads afterwards.</summary>
    internal static class RewriteProbe
    {
        public static List<XmlNode> Blocks(ReviewFixture fx)
        {
            var at = BlockSelector.FindBody(fx.Doc.Document).FirstChild;
            return new List<XmlNode> { at.LocalName == "ul" ? at.FirstChild : at };
        }

        /// <param name="command">"shorten" (the Rewrite menu) or "ask" (Ask AI, then Apply).</param>
        public static string Written(string command, string body, string run, string answer, out string original)
        {
            var json = new JObject
            {
                ["kind"] = "change", ["answer"] = "Done.", ["rule_ids"] = new JArray(),
                ["changes"] = new JArray(new JObject { ["run_id"] = run, ["text"] = answer }), ["needs_restructure"] = false, ["note"] = ""
            }.ToString();
            var llm = new ScriptedLlmClient().WhenTask(command == "ask" ? "converse" : "rewrite", json);
            using (var fx = ReviewFixture.Scratch(body, llm))
            {
                original = fx.AcceptedText;
                try
                {
                    if (command == "ask")
                    {
                        var conv = new Conversation(Blocks(fx));
                        var turn = fx.Runner.Converse(fx.Doc, conv, "Change it.");
                        if (turn.IsChange) fx.Runner.ApplyTurn(fx.Doc, conv, turn, "x");
                    }
                    else
                    {
                        var proposal = fx.Runner.Rewrite(fx.Doc, Blocks(fx), fx.Runner.PresetInstruction(RewritePresets.Shorten), true, "rewrite");
                        if (proposal.WordPlan.Count > 0) fx.Runner.Apply(fx.Doc, proposal, "x");
                    }
                }
                catch (InvalidOperationException) { }   // nothing written
                return fx.AcceptedText;
            }
        }
    }

    /// <summary>
    /// Every command but Fix Grammar is held to what shipped: rewrite-verdicts.json records, for crafted answers, what the
    /// release before this change wrote (null when it wrote nothing). An answer may now be refused, or written as it was
    /// then. The one thing newly accepted is text with "&gt;" or "&amp;" in it, such as "File &gt; Open".
    /// </summary>
    public class RewriteAgainstMainTests
    {
        private static JArray Verdicts()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "corpus"))) dir = dir.Parent;
            Assert.NotNull(dir);
            return JArray.Parse(File.ReadAllText(Path.Combine(dir.FullName, @"tests\FlareAI.Integration.Tests\Review\rewrite-verdicts.json")));
        }

        public static IEnumerable<object[]> Bodies() { return Verdicts().Select(v => (string)v[1]).Distinct().Select(b => new object[] { b }); }

        // One test per paragraph, so no single test runs long.
        [Theory]
        [MemberData(nameof(Bodies))]
        public void NothingIsWrittenThatTheShippedContractWouldNotHave(string paragraph)
        {
            var verdicts = Verdicts().Where(v => (string)v[1] == paragraph).ToList();
            Assert.NotEmpty(verdicts);
            var wrong = new List<string>();
            foreach (var v in verdicts)
            {
                string command = (string)v[0], body = (string)v[1], run = (string)v[2], answer = (string)v[3], shipped = (string)v[4];
                string original;
                var reads = RewriteProbe.Written(command, body, run, answer, out original);
                if (reads == original || reads == shipped) continue;
                // "&gt;" in an answer used to be written as those four characters.
                if (answer.IndexOfAny(new[] { '>', '&' }) >= 0 && (shipped == null || WebUtility.HtmlDecode(shipped) == reads)) continue;
                wrong.Add(command + " | " + body + " | " + run + " | " + answer + " | writes " + reads + " | shipped " + (shipped ?? "nothing"));
            }
            Assert.True(wrong.Count == 0, wrong.Count + " differ:\n" + string.Join("\n", wrong.Take(60).ToArray()));
        }
    }
}

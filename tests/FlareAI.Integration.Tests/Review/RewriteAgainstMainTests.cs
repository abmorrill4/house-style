using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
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

        /// <param name="command">"shorten" or "simplify" (the Rewrite menu), "custom" (typed instructions) or "ask" (Ask AI, then Apply).</param>
        /// <param name="changes">The answer's changes, each [run id, text].</param>
        public static string Written(string command, string body, JArray changes, out string original)
        {
            var json = new JObject
            {
                ["kind"] = "change", ["answer"] = "Done.", ["rule_ids"] = new JArray(),
                ["changes"] = new JArray(changes.Select(c => new JObject { ["run_id"] = c[0], ["text"] = c[1] }).ToArray()),
                ["needs_restructure"] = false, ["note"] = ""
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
                        var instruction = command == "shorten" ? fx.Runner.PresetInstruction(RewritePresets.Shorten)
                                        : command == "simplify" ? fx.Runner.PresetInstruction(RewritePresets.Simplify)
                                        : "Make it friendlier.";
                        var proposal = fx.Runner.Rewrite(fx.Doc, Blocks(fx), instruction, true, "rewrite");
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
    /// then. The one thing newly accepted is an answer with "&gt;", "&amp;" or a "&lt;" before something that isn't a letter,
    /// such as "File &gt; Open" or "x &lt; 5", and only when what gets written is the model's text, escapes read as characters.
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

        private static bool Same(string a, string b) { return a != null && b != null && Tidy(a) == Tidy(b); }

        // The one difference in spacing: punctuation a change adds takes no space before it ("page , your" was written).
        private static string Tidy(string s) { return Regex.Replace(Regex.Replace(s, @"\s+", " "), @" (?=[,;.:!?])", "").Trim(); }

        /// <summary>What the topic would read with each change written exactly as the model gave it.</summary>
        private static string AsAnswered(string body, JArray changes)
        {
            using (var fx = ReviewFixture.Scratch(body))
            {
                var map = RunMap.Of(RewriteProbe.Blocks(fx));
                foreach (var c in changes)
                {
                    XmlText run;
                    if (!map.Runs.TryGetValue((string)c[0], out run)) continue;
                    // The run's own spaces stay at its ends.
                    var old = map.Texts[(string)c[0]];
                    run.Value = old.Substring(0, old.Length - old.TrimStart().Length) + WebUtility.HtmlDecode((string)c[1]).Trim() + old.Substring(old.TrimEnd().Length);
                }
                return fx.AcceptedText;
            }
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
                string command = (string)v[0], body = (string)v[1], shipped = (string)v[3];
                var changes = (JArray)v[2];
                string original;
                var reads = RewriteProbe.Written(command, body, changes, out original);
                if (reads == original || reads == shipped || Same(reads, shipped)) continue;
                if (changes.Any(c => ((string)c[1]).IndexOfAny(new[] { '>', '&', '<' }) >= 0) && Same(reads, AsAnswered(body, changes))) continue;
                wrong.Add(command + " | " + body + " | " + changes.ToString(Newtonsoft.Json.Formatting.None) + " | writes " + reads + " | shipped " + (shipped ?? "nothing"));
            }
            Assert.True(wrong.Count == 0, wrong.Count + " differ:\n" + string.Join("\n", wrong.Take(60).ToArray()));
        }
    }
}

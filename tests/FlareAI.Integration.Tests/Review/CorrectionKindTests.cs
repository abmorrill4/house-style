using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>Whole rewrites through the plugin: what Fix Grammar writes, and that no command crashes or writes half an answer.</summary>
    public class CorrectionKindTests
    {
        private static readonly string[] Commands = { "fix", "shorten", "simplify", "custom", "ask" };

        private sealed class Result
        {
            public string Before;
            public string After;
            /// <summary>What the writer was told, empty when nothing.</summary>
            public string Said = "";
        }

        /// <summary>Runs one crafted answer through a command and applies what it offers.</summary>
        private static Result Run(string command, string body, params string[] runsAndAnswers)
        {
            var changes = new JArray();
            for (var i = 0; i < runsAndAnswers.Length; i += 2)
                changes.Add(new JObject { ["run_id"] = runsAndAnswers[i], ["text"] = runsAndAnswers[i + 1] });
            var json = new JObject
            {
                ["kind"] = "change", ["answer"] = "Done.", ["rule_ids"] = new JArray(), ["changes"] = changes, ["needs_restructure"] = false, ["note"] = ""
            }.ToString();
            var llm = new ScriptedLlmClient().WhenTask(command == "ask" ? "converse" : "rewrite", json);
            using (var fx = ReviewFixture.Scratch(body, llm))
            {
                var result = new Result { Before = fx.AcceptedText };
                if (command == "ask")
                {
                    var conv = new Conversation(RewriteProbe.Blocks(fx));
                    var turn = fx.Runner.Converse(fx.Doc, conv, "Change it.");
                    if (turn.IsChange) fx.Runner.ApplyTurn(fx.Doc, conv, turn, "x");
                    result.Said = turn.Answer;
                }
                else
                {
                    var preset = command == "fix" ? RewritePresets.FixGrammar : command == "shorten" ? RewritePresets.Shorten
                               : command == "simplify" ? RewritePresets.Simplify : null;
                    var proposal = fx.Runner.Rewrite(fx.Doc, RewriteProbe.Blocks(fx), preset == null ? "Make it friendlier." : fx.Runner.PresetInstruction(preset),
                                                     true, "rewrite", command == "fix");
                    if (proposal.WordPlan.Count > 0) fx.Runner.Apply(fx.Doc, proposal, "x");
                    result.Said = string.Join(" ", proposal.Held.Concat(proposal.LeftOut.Values).Concat(proposal.Suggestions.Select(s => s.Reason)).ToArray());
                }
                result.After = fx.AcceptedText;
                return result;
            }
        }

        public static IEnumerable<object[]> BetweenBoldWords()
        {
            foreach (var command in Commands)
                foreach (var answer in new[] { ", ", ",", " , ", "; ", ".", " then ", " or ", " ", "" })
                    foreach (var body in new[] { "<p>Select <b>A</b> and <b>B</b></p>", "<ul><li>Select <b>A</b> and <b>B</b></li></ul>" })
                        yield return new object[] { command, body, answer };
        }

        [Theory, MemberData(nameof(BetweenBoldWords))]
        public void AShortAnswerBetweenBoldWords_IsWrittenOrExplained(string command, string body, string answer)
        {
            var r = Run(command, body, "r3", answer);

            if (r.After == r.Before) return;
            var wrote = Regex.Match(r.After, "Select A(.*)B", RegexOptions.Singleline).Groups[1].Value;
            Assert.Equal(answer.Trim(), wrote.Trim());
        }

        [Theory]
        [InlineData("fix")]
        [InlineData("shorten")]
        public void RandomAnswers_NeverCrash_AndAreWrittenAsGivenOrExplained(string command)
        {
            var bits = new[] { "and", "or", "the", "then", "now", " ", " ", " ", ",", ";", ".", "-", "(", ")" };
            var random = new Random(command.Length);
            for (var i = 0; i < 40; i++)
            {
                var old = " " + bits[random.Next(5)] + (random.Next(2) == 0 ? "," : "") + " ";
                var answer = string.Concat(Enumerable.Range(0, random.Next(0, 6)).Select(n => bits[random.Next(bits.Length)]).ToArray());
                var r = Run(command, "<p>Select <b>A</b>" + old + "<b>B</b></p>", "r3", answer);

                if (r.After == r.Before) continue;
                var wrote = Regex.Match(r.After, "Select A(.*)B", RegexOptions.Singleline).Groups[1].Value;
                // Fix Grammar may make some of an answer's corrections and leave the rest, and says so.
                if (wrote.Trim() != answer.Trim()) Assert.True(command == "fix" && r.Said.Length > 0, "\"" + old + "\" answered \"" + answer + "\" wrote \"" + wrote + "\"");
            }
        }

        public static IEnumerable<object[]> HalfAnswers()
        {
            foreach (var command in Commands.Where(c => c != "fix"))
            {
                // The model moved the "not" into the second sentence, and the first can't be written as given.
                yield return new object[] { command, "<p>Do not restart the server yet.<br />Wait for the backup.</p>",
                                            "r1", "Restart the server", "r2", "Not before the backup finishes." };
                yield return new object[] { command, "<p>Open the <b>Users</b> page. Then select <b>Add</b> to create one.</p>",
                                            "r3", "screen appears.", "r5", " to add a user." };
                yield return new object[] { command, "<p>Back up your work first. <b>Note</b>: the files are removed.</p>",
                                            "r1", "Back up first. ", "r9", "Nothing else." };
            }
        }

        [Theory, MemberData(nameof(HalfAnswers))]
        public void ARewordingWithOneChangeRefused_WritesNothingInTheBlock(string command, string body, string one, string first, string two, string second)
        {
            var r = Run(command, body, one, first, two, second);

            Assert.Equal(r.Before, r.After);
            Assert.Contains("House Style", r.Said);
        }

        [Theory]
        // The first comma is right after the bold word, where Flare can't write it, so neither is added.
        [InlineData("<p>The <b>file</b> which is large is saved.</p>", "r3", ", which is large, is saved.", "The file which is large is saved.")]
        // One bracket with no partner.
        [InlineData("<p>Open the file menu.</p>", "r1", "Open the (file menu.", "Open the file menu.")]
        // A pair in one run is added whole.
        [InlineData("<p>Open the file which is large and close it.</p>", "r1", "Open the file, which is large, and close it.", "Open the file, which is large, and close it.")]
        // The words of a link or bold text are a name.
        [InlineData("<p>Select <b>Save</b> now.</p>", "r2", "Delete", "Select Save now.")]
        [InlineData("<p>Select <a href=\"a.htm\">the the report</a> now.</p>", "r2", "the report", "Select the the report now.")]
        [InlineData("<p>Select <b>save</b> now.</p>", "r2", "Save", "Select Save now.")]
        // A "not" moved from one run to another is held in both.
        [InlineData("<p>Do not restart yet. <i>Wait</i> for it.</p>", "r1", "Do restart yet. ", "Do not restart yet. Wait for it.")]
        // One change of meaning among corrections.
        [InlineData("<p>Turn teh service on.</p>", "r1", "Turn the service off.", "Turn the service on.")]
        [InlineData("<p>Turn teh service on, then wait.</p>", "r1", "Turn the service on, then wait.", "Turn the service on, then wait.")]
        public void FixGrammarWrites(string body, string run, string answer, string reads)
        {
            var r = Run("fix", body, run, answer);

            Assert.Equal(reads, Regex.Replace(r.After, @"\s+", " ").Trim());
            if (reads != answer && r.After == r.Before) Assert.NotEqual("", r.Said);
        }
    }
}

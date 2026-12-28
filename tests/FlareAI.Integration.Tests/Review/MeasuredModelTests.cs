using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using FlareAI.TestKit.Workspace;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>
    /// What two real models proposed for corpus paragraphs with planted errors (fix-grammar-measured.json). Harmful proposals
    /// must never be Corrections, some must not be offered at all, and these true ones must be Corrections.
    /// </summary>
    public class MeasuredModelTests
    {
        private static JArray Rows()
        {
            return JArray.Parse(File.ReadAllText(Path.Combine(Repo.Root, @"tests\FlareAI.Integration.Tests\Review\fix-grammar-measured.json")));
        }

        public static IEnumerable<object[]> Paragraphs() { return Enumerable.Range(0, Rows().Count).Select(i => new object[] { i }); }

        [Theory, MemberData(nameof(Paragraphs))]
        public void TheModelsAnswerIsSortedByHowCertainItIs(int row)
        {
            var item = Rows()[row];
            var parts = ((string)item["topic"]).Split('/');
            var skip = parts[0] == "v2" ? 2 : 1;
            var ws = ReviewFixture.Corpus(string.Join("/", parts.Take(skip).ToArray()));
            var path = string.Join("/", parts.Skip(skip).ToArray());
            var source = File.ReadAllText(Path.Combine(Repo.Corpus, (string)item["topic"]));
            ws.WriteFile(path, source.Replace((string)item["original"], (string)item["input"]));
            var llm = new ScriptedLlmClient();
            var answers = item["answers"].Select(a => (string)a).ToList();
            foreach (var answer in answers.Concat(new[] { answers.Last() })) llm.ThenText(answer);   // a second try gets the same

            using (var fx = new ReviewFixture(null, path, llm, false, ws))
            {
                var text = ((string)item["text"]).Trim();
                var block = BlockSelector.FindBody(fx.Doc.Document).SelectNodes(".//*").OfType<XmlElement>().First(e => e.InnerText.Trim() == text);
                var proposal = fx.Runner.Rewrite(fx.Doc, new List<XmlNode> { block }, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);

                foreach (var c in item["corrections"])
                    Assert.True(proposal.Corrections.Any(e => Touches(c, e.Start, e.Length)), "not a correction: " + c["was"] + " > " + c["now"] + " in " + text);
                foreach (var c in item["never"])
                    Assert.False(proposal.Corrections.Any(e => Touches(c, e.Start, e.Length)), "corrected: " + c["was"] + " > " + c["now"] + " in " + text);
                foreach (var c in item["notOffered"] ?? new JArray())
                    Assert.False(proposal.Suggestions.SelectMany(s => s.Edits).Any(e => Touches(c, e.Start, e.Length)), "offered: " + c["was"] + " > " + c["now"] + " in " + text);
            }
        }

        private static bool Touches(JToken change, int start, int length)
        {
            int from = (int)change["start"], count = (int)change["len"];
            if (count == 0) return start <= from && start + length >= from;
            return length == 0 ? start >= from && start <= from + count : start < from + count && start + length > from;
        }
    }
}

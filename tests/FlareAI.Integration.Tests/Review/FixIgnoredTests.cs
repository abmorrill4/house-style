using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>An ignored row is the same row on a later check, whatever changed around it, and only that one.</summary>
    public class FixIgnoredTests
    {
        private static List<Suggestion> Rows(string text, string answer)
        {
            var llm = new ScriptedLlmClient()
                .Choosing((a, b) => a.Contains("every day") || a.Contains("night") && !b.Contains("every day") ? "A" : "B")
                .When(r => r.Task == "rewrite", ScriptedReview.RewriteRun(text, answer));
            using (var fx = ReviewFixture.Scratch("<p>" + text + "</p>", llm))
            {
                var blocks = new List<XmlNode> { BlockSelector.FindBody(fx.Doc.Document).FirstChild };
                var proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);
                return FixList.Of(proposal, fx.Runner.Spelling).Rows.Select(r => r.Change).ToList();
            }
        }

        private static List<Suggestion> EveryDay(IEnumerable<Suggestion> rows)
        {
            return rows.Where(s => s.Edits.Any(e => e.Text.Contains(" "))).OrderBy(s => s.Edits[0].Start).ToList();
        }

        [Theory]
        [InlineData("The backup runs everyday night tasks.")]              // the word after was corrected
        [InlineData("Each backup runs everyday night tasks.")]             // and a word further off
        [InlineData("The backup now runs everyday night tasks.")]          // a word was put in before it
        public void AnIgnoreOutlivesChangesToItsNeighbours(string later)
        {
            FixIgnored.Clear();
            var first = EveryDay(Rows("The backup runs everyday nihgt tasks.", "The backup runs every day night tasks."));
            FixIgnored.Add("topic", Assert.Single(first));

            var again = EveryDay(Rows(later, later.Replace("everyday", "every day")));

            Assert.True(FixIgnored.Has("topic", Assert.Single(again)));
        }

        [Fact]
        public void AnIgnoreIsForOneOccurrence_NotTheSameWordsElsewhereInTheParagraph()
        {
            FixIgnored.Clear();
            const string text = "Run everyday tasks. Run everyday tasks.";
            var rows = EveryDay(Rows(text, text.Replace("everyday", "every day")));
            Assert.Equal(2, rows.Count);

            FixIgnored.Add("topic", rows[0]);

            var again = EveryDay(Rows(text, text.Replace("everyday", "every day")));
            Assert.True(FixIgnored.Has("topic", again[0]));
            Assert.False(FixIgnored.Has("topic", again[1]));
            Assert.False(FixIgnored.Has("another topic", again[0]));
        }
    }
}

using System.IO;
using System;
using System.Linq;
using FlareAI.Bench.Grammar;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Bench.Tests
{
    public class GrammarBenchTests
    {
        private static Passage One(string input, params Planted[] errors)
        {
            return new Passage { Id = "a1", Input = input, Markup = input, Protected = new System.Collections.Generic.List<string> { "git" }, Errors = errors.ToList() };
        }

        private static Planted Error(string input, string wrong, params string[] right)
        {
            return new Planted { Kind = "spacing", Start = input.IndexOf(wrong, System.StringComparison.Ordinal), Length = wrong.Length, Wrong = wrong, Right = right.ToList() };
        }

        [Theory]
        [InlineData("Teh app starts.", "The app starts.", "fix")]
        [InlineData("Teh app starts.", "The app launches.", "fix,replaced")]
        [InlineData("Please open teh app.", "Open teh app.", "unasked")]
        [InlineData("Run git in teh folder.", "Run Git in teh folder.", "protected")]
        [InlineData("You must not open teh app.", "You should open teh app.", "meaning")]
        [InlineData("Wait 60000 ms for teh app.", "Wait 60,000 ms for teh app.", "number")]
        public void AChangeIsClassedByRule(string input, string output, string classes)
        {
            var at = input.IndexOf("Teh", System.StringComparison.Ordinal);
            var p = at < 0 ? One(input) : One(input, Error(input, "Teh", "The"));
            var changes = ChangeScore.Diff(input, output);
            ChangeScore.Score(p, changes);
            Assert.Equal(classes, string.Join(",", changes.Select(c => c.Class).ToArray()));
        }

        [Fact]
        public void ASpaceMovedAcrossAWordIsOneChange()
        {
            const string input = "Select Archiveto open it.";
            var changes = ChangeScore.Diff(input, "Select Archive to open it.");
            Assert.Equal(" ", Assert.Single(changes).Text);
            Assert.Equal("Select Archive to open it.", ChangeScore.Apply(input, changes));
        }

        [Fact]
        public void AWordPutInBeforeOneThatLosesItsCapitalIsOneChange()
        {
            const string input = "Can be set.";
            var changes = ChangeScore.Diff(input, "It can be set.");
            Assert.Single(changes);
            Assert.Equal("It can be set.", ChangeScore.Apply(input, changes));
        }

        [Theory]
        [InlineData("li", "Present if realm is present", true)]
        [InlineData("li", "Added a field to response.", true)]
        [InlineData("li", "The server reads the file when it starts.", false)]
        [InlineData("td", "The file is read when the server starts.", false)]
        [InlineData("td", "Name of field", true)]
        [InlineData("h2", "Restart the server.", true)]
        [InlineData("p", "Present if realm is present", false)]
        public void ClippedStyleIsReadSentenceBySentence(string element, string text, bool clipped)
        {
            var doc = new System.Xml.XmlDocument();
            var block = doc.CreateElement(element);
            block.InnerText = text;
            Assert.Equal(clipped, FlareAI.Core.Actions.GrammarPass.Clipped(block, text.Length / 2));
        }

        [Fact]
        public void TwoReadersSettleAChangeTheKeyDoesNotList()
        {
            var p = One("Please open the app.");
            var change = Assert.Single(ChangeScore.Diff(p.Input, "Open the app."));
            var changes = new System.Collections.Generic.List<Change> { change };
            var was = ChangeScore.Judgments;
            try
            {
                ChangeScore.Judgments = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, string>>
                {
                    { ChangeScore.KeyOf(p, change), new System.Collections.Generic.Dictionary<string, string> { { "one", "harm" } } }
                };
                ChangeScore.Score(p, changes);
                Assert.False(change.Judged);
                ChangeScore.Judgments[ChangeScore.KeyOf(p, change)]["two"] = "harm";
                ChangeScore.Score(p, changes);
                Assert.True(change.Judged && change.Harm);
            }
            finally { ChangeScore.Judgments = was; }
        }

        [Theory]
        // Right either way is unasked, a correction at a marked error fixes it, and one elsewhere scores neither way.
        [InlineData("taste", "Please open the app.", "Open the app.", null, "unasked", 0)]
        [InlineData("ok", "It were removed.", "It got removed.", "were", "fix", 1)]
        [InlineData("ok", "Please open the app.", "Open the app.", null, "optional", 0)]
        public void ReadersSayWhatAnUnlistedChangeIs(string verdict, string input, string output, string error, string type, int fixedErrors)
        {
            var p = error == null ? One(input) : One(input, Error(input, error, "was"));
            var changes = ChangeScore.Diff(input, output);
            var change = Assert.Single(changes);
            var was = ChangeScore.Judgments;
            try
            {
                ChangeScore.Judgments = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, string>>
                {
                    { ChangeScore.KeyOf(p, change), new System.Collections.Generic.Dictionary<string, string> { { "one", verdict }, { "two", verdict } } }
                };
                Assert.Equal(fixedErrors, ChangeScore.Score(p, changes).Count);
                Assert.Equal(type, change.Class);
            }
            finally { ChangeScore.Judgments = was; }
        }

        [Fact]
        public void NoneSeenIsStillAnUpperBound() { Assert.Equal(0.36, Report.Upper95(0, 822)); }

        [Theory]
        [InlineData("Open file.", "Open the file.", "article-added")]
        [InlineData("Open a file.", "Open the file.", "article-replaced")]
        [InlineData("Can be set to true.", "It can be set to true.", "subject-added")]
        [InlineData("You can open file.", "You can to open file.", "word-added")]
        [InlineData("Open file.", "You can open file.", "words-added")]
        [InlineData("The files is open.", "The files are open.", "verb-number")]
        [InlineData("Open these file.", "Open these files.", "noun-number")]
        [InlineData("The app start.", "The app starts.", "verb-number")]
        [InlineData("It was save.", "It was saved.", "verb-form")]
        [InlineData("The users guide.", "The user's guide.", "apostrophe")]
        [InlineData("It opens It closes.", "It opens. It closes.", "punct-period")]
        [InlineData("then select OK.", "Then select OK.", "capital")]
        public void EveryChangeHasAType(string was, string now, string type)
        {
            Assert.Equal(type, EditType.Of(was, Assert.Single(ChangeScore.Diff(was, now)), null));
        }

        [Fact]
        public void EveryPassageReadsAndEachKindHasEnoughCases()
        {
            var passages = Passage.Load(Path.Combine(GrammarRequestTests.Repo(), "tests", "grammar", "passages.jsonl"));
            Assert.True(passages.Count(p => p.Part == "dev") >= 300);
            Assert.True(passages.Count(p => p.Part == "test") >= 150);
            Assert.Equal(passages.Count, passages.Select(p => p.Id).Distinct().Count());
            Assert.True(passages.Count(p => p.Clean) >= 60);
            Assert.True(passages.Count(p => p.Technical) >= 100);
            var kinds = passages.SelectMany(p => p.Errors).GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count());
            foreach (var kind in "misspelling doubled-word a-an missing-article agreement verb-form confusable comma-splice run-on end-mark capital spacing apostrophe fragment".Split(' '))
                Assert.True(kinds.ContainsKey(kind) && kinds[kind] >= 15, kind);
        }

        // The model the feature is built for. Another is added as a row, with its recorded replies and baseline.
        private const string Luna = "openai/gpt-6-luna";

        [Fact]
        public void AFigureUnderItsFloorOrOverItsCeilingIsNamed()
        {
            var floors = JObject.Parse("{\"atLeast\":{\"recall\":60},\"atMost\":{\"wrong\":2}}");
            var runs = new[] { JObject.Parse("{\"recall\":59,\"wrong\":2}"), JObject.Parse("{\"recall\":60,\"wrong\":2.2}") };
            Assert.Equal(new[] { "recall is 59.5, under its floor 60", "wrong is 2.1, over its ceiling 2" }, Report.OutOfBounds(floors, runs));
        }

        // A request with no recorded answer leaves a score that isn't today's code's, however the product takes the miss.
        [Theory]
        [InlineData("\"correct\"")]
        [InlineData("\"changes\"")]
        public void AMissingAnswerFailsTheRun(string kind)
        {
            var o = new GrammarBench.Options { Repo = GrammarRequestTests.Repo(), Model = Luna };
            var passages = Passage.Load(Path.Combine(o.Data, "passages.jsonl"));
            ChangeScore.Load(GrammarBench.Judgments(o));
            var lines = File.ReadAllLines(o.Replies);
            var short_ = Path.GetTempFileName();
            try
            {
                // Without the answers to one kind of request: the first call for a passage, or a follow-up question.
                File.WriteAllLines(short_, lines.Where(l => !l.Contains("\\\"" + kind.Trim('"') + "\\\"")));
                var thrown = Assert.ThrowsAny<Exception>(() => GrammarBench.Measure(o, passages, short_));
                Assert.Contains("no recorded reply", thrown.Message);
            }
            finally { File.Delete(short_); }
        }

        /// <summary>The ratchet: the recorded replies replayed through today's code do no worse than the baselines.</summary>
        [Theory]
        [InlineData(Luna)]
        public void FixGrammarDoesNoWorseThanItsBaseline(string model)
        {
            var o = new GrammarBench.Options { Repo = GrammarRequestTests.Repo(), Model = model };
            var passages = Passage.Load(Path.Combine(o.Data, "passages.jsonl"));
            ChangeScore.Load(GrammarBench.Judgments(o));
            var outcomes = GrammarBench.Measure(o, passages, o.Replies);
            var summary = Report.Summarize(outcomes, o.Model, GrammarBench.Product);
            summary["stamp"] = Stamp.Of("", GrammarBench.Product, o.Model, Stamp.Labels(GrammarBench.File_(o), GrammarBench.Judgments(o)), o.Split, 1, outcomes);
            var worse = Report.Worse(JObject.Parse(File.ReadAllText(o.Baseline)), summary);
            var unrecorded = outcomes.Count(x => x.Error != null);
            Assert.True(unrecorded == 0, unrecorded + " passages have no recorded reply. Record again (docs/testing/GRAMMAR.md).");
            Assert.True(worse.Count == 0, string.Join("\n", worse.ToArray()));
        }
    }
}

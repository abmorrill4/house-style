using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using FlareAI.Scoring;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Labeler.Tests
{
    /// <summary>A small Flare project on disk, checked with the bundled guide. No network: the judges are fakes.</summary>
    public sealed class JudgeTests : IDisposable
    {
        private const string Secret = "sk-bf-test-secret-value";
        private const string Topic = "Content/a.htm";
        private readonly string _root = Path.Combine(Path.GetTempPath(), "judge-" + Guid.NewGuid().ToString("N"));
        private readonly string _dir;
        private readonly JudgeProject _project;

        public JudgeTests()
        {
            _dir = Path.Combine(_root, "demo");
            Write("demo.flprj", "<?xml version=\"1.0\" encoding=\"utf-8\"?><CatapultProject Version=\"1\" />");
            Write("Project/VariableSets/General.flvar", "<CatapultVariableSet><Variable Name=\"CompanyName\">Acme Financial</Variable></CatapultVariableSet>");
            Write(Topic, "<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head><title>t</title></head><body>"
                + "<h1>Send a transfer</h1>"
                + "<p>Choose an account that you own.</p>"
                + "<ol><li>Select a payee, e.g. a utility.</li><li>Save the payee.</li></ol>"
                + "<p>Contact Acme Financial for help with any transfer you send.</p>"
                + "<p><img src=\"x.png\" /></p>"
                + "<p>Your history lists every transfer by date and amount for the last year.</p>"
                + "</body></html>");
            _project = JudgeProject.Open(_dir, new StyleEngine(new[] { GuideDir() }, GuideDir()));
        }

        private static string GuideDir() { return Path.GetDirectoryName(CorpusProject.FindUp(AppDomain.CurrentDomain.BaseDirectory, "styleguide/StyleGuide.flprj")); }

        public void Dispose() { Directory.Delete(_root, true); }

        private void Write(string rel, string text)
        {
            var path = Path.Combine(_dir, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        private JudgeFinding Finding(string rule, string block, string words, string replacement = null)
        {
            var text = _project.Extract(_project.Element(Topic, block)).Text;
            int at = text.IndexOf(words, StringComparison.Ordinal);
            return new JudgeFinding
            {
                Project = "demo", File = Topic, Block = block, Start = at, End = at + words.Length, Rule = rule, Origin = "lint", Excerpt = words,
                Replacement = replacement, Outcome = "Unscored"
            };
        }

        private JudgeFinding Latin() { return Finding("google:word-list/244", "/html/body/ol[1]/li[1]", "e.g.", "for example,"); }

        private JudgeItem Item(JudgeFinding f) { return JudgeItems.Build(_project, f, JudgePrompt.System); }

        private sealed class Fake : ILlmClient
        {
            public readonly List<LlmRequest> Requests = new List<LlmRequest>();
            public string Verdict = "correct";
            public Exception Throws;
            public string Wire(LlmRequest request) { return "anthropic\n" + AnthropicClient.BuildBody("", request); }
            public LlmResponse Complete(LlmRequest request)
            {
                lock (Requests) Requests.Add(request);
                if (Throws != null) throw Throws;
                int n = request.User.Split(new[] { "=== Item " }, StringSplitOptions.None).Length - 1;
                var answers = new JArray(Enumerable.Range(1, n).Select(i => new JObject { ["id"] = i.ToString(), ["reason"] = "Because.", ["category"] = "none", ["verdict"] = Verdict }));
                return new LlmResponse { Json = new JObject { ["answers"] = answers }, InputTokens = 1000, OutputTokens = 100 * n, Model = request.Model };
            }
        }

        private static Judge[] Judges(ILlmClient a, ILlmClient b)
        {
            return new[] { new Judge { Letter = "a", Model = JudgeCommand.DefaultModelA, Client = a }, new Judge { Letter = "b", Model = JudgeCommand.DefaultModelB, Client = b } };
        }

        private JudgmentStore Store() { return new JudgmentStore(new Dictionary<string, string> { { "demo", _dir } }); }

        // ---- items --------------------------------------------------------------------------------------------------------

        [Fact]
        public void An_item_shows_the_marked_span_its_context_and_the_rule()
        {
            var item = Item(Latin());
            Assert.Contains("Block with the flag: Select a payee, \u27E6e.g.\u27E7 a utility.", item.Body);
            Assert.Contains("Block before (a paragraph): Choose an account that you own.", item.Body);
            Assert.Contains("Block after (a step in a numbered procedure): Save the payee.", item.Body);
            Assert.Contains("Where the marked text is: a step in a numbered procedure", item.Body);
            Assert.Contains("Topic title: Send a transfer", item.Body);
            Assert.Contains("e.g.", _project.Rule("google:word-list/244").Text);
            Assert.Contains(_project.Rule("google:word-list/244").Text, item.Body);
            Assert.Contains("Suggested replacement: \"for example,\"", item.Body);
        }

        [Fact]
        public void A_step_inside_a_quotation_says_both()
        {
            Write("Content/q.htm", "<html><head><title>t</title></head><body><blockquote><ol><li><p>Sign, e.g. the form.</p></li></ol></blockquote></body></html>");
            var project = JudgeProject.Open(_dir, new StyleEngine(new[] { GuideDir() }, GuideDir()));
            var f = new JudgeFinding { Project = "demo", File = "Content/q.htm", Block = "/html/body/blockquote[1]/ol[1]/li[1]/p[1]", Rule = "google:word-list/244", Origin = "lint", Excerpt = "e.g.", Start = 6, End = 10 };
            Assert.Contains("Where the marked text is: a step in a numbered procedure; inside a block quotation\n", JudgeItems.Build(project, f, JudgePrompt.System).Body);
        }

        [Fact]
        public void An_item_carries_no_label_outcome_rule_id_or_layer()
        {
            var known = Latin();
            var item = Item(known);
            known.Outcome = "TruePositive";
            known.Label = "demo/V0001";
            Assert.Equal(item.Body, Item(known).Body);
            Assert.DoesNotContain("V0001", item.Body);
            Assert.DoesNotContain("google:", item.Body);
            Assert.DoesNotContain("TruePositive", item.Body);
        }

        [Fact]
        public void Variable_structure_and_whole_element_findings_are_described()
        {
            var variable = Finding("project:variables", "/html/body/p[2]", "Acme Financial");
            Assert.Contains("insert the variable General.CompanyName", Item(variable).Body);
            var image = new JudgeFinding { Project = "demo", File = Topic, Block = "/html/body/p[3]/img[1]", Rule = "structure:AltText", Origin = "structure", Excerpt = "x" };
            var item = Item(image);
            Assert.True(item.WholeElement);
            Assert.Contains("The flag is on this whole element (img): \u27E6<img src=\"x.png\" />\u27E7", item.Body);
            Assert.Contains("Headings of the topic, in order: h1 \"Send a transfer\"", item.Body);
        }

        [Fact]
        public void A_position_that_no_longer_holds_the_flagged_text_fails()
        {
            var f = Latin();
            f.Start += 2; f.End += 2;
            Assert.Throws<InvalidDataException>(() => Item(f));
        }

        // ---- answers ------------------------------------------------------------------------------------------------------

        [Fact]
        public void Answers_with_an_unknown_id_or_verdict_or_given_twice_are_left_out()
        {
            var json = JObject.Parse(@"{""answers"":[
                {""id"":""1"",""reason"":""r"",""category"":""literal"",""verdict"":""wrong""},
                {""id"":""2"",""reason"":""r"",""category"":""literal"",""verdict"":""correct""},
                {""id"":""3"",""reason"":""r"",""category"":""none"",""verdict"":""maybe""},
                {""id"":""4"",""reason"":""r"",""category"":""none"",""verdict"":""wrong""},
                {""id"":""5"",""reason"":""r"",""category"":""none"",""verdict"":""unclear""},
                {""id"":""5"",""reason"":""r"",""category"":""none"",""verdict"":""correct""},
                {""id"":""9"",""reason"":""r"",""category"":""none"",""verdict"":""correct""}]}");
            var a = JudgePrompt.Parse(json, 5);
            Assert.Equal(new[] { 1, 2, 4 }, a.Keys.OrderBy(x => x));
            Assert.Equal("literal", a[1].Category);
            Assert.Equal("none", a[2].Category);
            Assert.Equal("other", a[4].Category);
        }

        // ---- cache, cap, key ------------------------------------------------------------------------------------------------

        [Fact]
        public void Stored_answers_are_reused_and_a_dry_run_sends_nothing()
        {
            var items = new[] { Item(Latin()), Item(Finding("project:variables", "/html/body/p[2]", "Acme Financial")) };
            var a = new Fake(); var b = new Fake();
            var dry = JudgeRunner.Run(items, Judges(a, b), Store(), new JudgeOptions());
            Assert.True(dry.EstimatedUsd > 0);
            Assert.Empty(a.Requests);

            var first = JudgeRunner.Run(items, Judges(a, b), Store(), new JudgeOptions { Execute = true, MaxCostUsd = 5 });
            Assert.Equal(2, first.Calls);
            Assert.Equal(4, first.Answered);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(_dir, "judgments"), "*.json", SearchOption.AllDirectories).Length);

            var again = JudgeRunner.Run(items, Judges(a, b), Store(), new JudgeOptions { Execute = true, MaxCostUsd = 5 });
            Assert.Equal(0, again.Calls);
            Assert.Equal(4, again.Reused);
            Assert.Single(a.Requests);

            // another model's answers are not this model's
            var other = Judges(a, b);
            other[1].Model = "anthropic/claude-haiku-5-5";
            Assert.Equal(2, JudgeRunner.Run(items, other, Store(), new JudgeOptions()).ToSend);
        }

        [Fact]
        public void A_call_that_could_pass_the_cap_is_not_sent()
        {
            var items = new[] { Item(Latin()) };
            var a = new Fake(); var b = new Fake();
            var none = JudgeRunner.Run(items, Judges(a, b), Store(), new JudgeOptions { Execute = true, MaxCostUsd = 0.01 });
            Assert.True(none.Stopped);
            Assert.Empty(a.Requests);
            Assert.Empty(b.Requests);

            // one item a batch: the first batch of each judge fits, then A's next worst case (12000 output tokens of Opus, $0.25) does not
            var two = new[] { items[0], Item(Finding("project:variables", "/html/body/p[2]", "Acme Financial")) };
            var some = JudgeRunner.Run(two, Judges(a, b), Store(), new JudgeOptions { Execute = true, MaxCostUsd = 0.25, BatchSize = 1, Parallel = 1 });
            Assert.True(some.Stopped);
            Assert.Single(a.Requests);
            Assert.Single(b.Requests);
            Assert.True(some.SpentUsd <= 0.25);
        }

        [Fact]
        public void A_failed_call_that_may_be_billed_counts_its_worst_case_against_the_cap()
        {
            var a = new Fake { Throws = new LlmException("cut off", 0, null, LlmFailure.Truncated) };
            var sum = JudgeRunner.Run(new[] { Item(Latin()) }, Judges(a, new Fake()), Store(), new JudgeOptions { Execute = true, MaxCostUsd = 5, Parallel = 1 });
            Assert.False(sum.Stopped);
            Assert.True(sum.AssumedUsd > 0.2);
            Assert.Equal(1, sum.Unanswered);
        }

        [Fact]
        public void The_key_appears_in_no_message_or_file()
        {
            var a = new Fake { Throws = new LlmException("HTTP 400: bad header " + Secret) };
            var sum = JudgeRunner.Run(new[] { Item(Latin()) }, Judges(a, new Fake()), Store(), new JudgeOptions { Execute = true, MaxCostUsd = 5, Secret = Secret, Parallel = 1 });
            Assert.True(sum.Stopped);
            Assert.Contains("bad header [key]", string.Join("\n", sum.Messages));
            Assert.DoesNotContain(Secret, string.Join("\n", sum.Messages));
            foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories)) Assert.DoesNotContain(Secret, File.ReadAllText(file));
        }

        [Fact]
        public void Pricing_from_several_threads_totals_the_sum_of_the_responses()
        {
            const int threads = 8, each = 500;
            double one = JudgeRunner.Price(JudgeCommand.DefaultModelA, 1000, 100);
            var totals = new double[threads];
            var all = Enumerable.Range(0, threads).Select(t => new Thread(() =>
            {
                for (int i = 0; i < each; i++) totals[t] += JudgeRunner.Price(JudgeCommand.DefaultModelA, 1000, 100);
            })).ToList();
            all.ForEach(t => t.Start());
            all.ForEach(t => t.Join());
            Assert.Equal(one * threads * each, totals.Sum(), 6);
        }

        // ---- merge ----------------------------------------------------------------------------------------------------------

        private static RuleKinds Kinds()
        {
            return RuleKinds.Load(CorpusProject.FindUp(AppDomain.CurrentDomain.BaseDirectory, "corpus/schema/rule-kinds.yaml"));
        }

        private static Judgment J(string verdict, string category = "none") { return new Judgment { Verdict = verdict, Category = category, Reason = verdict + " reason." }; }

        private static Label Decide(Judgment a, Judgment b) { return JudgeMerge.Decide("google:word-list/244", "for example,", a, b, "m-a", "m-b", Kinds()); }

        [Fact]
        public void Both_correct_is_a_violation()
        {
            var l = Decide(J("correct"), J("correct"));
            Assert.Equal(LabelKind.Violation, l.Kind);
            Assert.Equal("latin", l.DefectKind);
            Assert.Equal("for example,", l.Fix);
            Assert.Equal(new[] { "google:word-list/244" }, l.Rules);
            Assert.Equal(new[] { "judge:m-a", "judge:m-b" }, l.By);
            Assert.Equal("verified", l.Status);
            Assert.Equal("natural", l.Origin);
        }

        [Theory]
        [InlineData("verbatim", "other", LabelKind.Exempt)]
        [InlineData("not_applicable", "name", LabelKind.Exempt)]
        [InlineData("ui_text", "literal", LabelKind.Exempt)]
        [InlineData("other_sense", "not_applicable", LabelKind.Clean)]
        public void Both_wrong_is_exempt_for_a_reason_about_context_and_clean_otherwise(string a, string b, string kind)
        {
            var l = Decide(J("wrong", a), J("wrong", b));
            Assert.Equal(kind, l.Kind);
            Assert.Null(l.DefectKind);
            Assert.Null(l.Fix);
            Assert.Contains("wrong reason.", l.Reason);
        }

        [Theory]
        [InlineData("correct", "wrong")]
        [InlineData("wrong", "unclear")]
        [InlineData("unclear", "unclear")]
        [InlineData("correct", "unclear")]
        public void Disagreement_or_unclear_is_ambiguous(string a, string b)
        {
            var l = Decide(J(a), J(b));
            Assert.Equal(LabelKind.Ambiguous, l.Kind);
            Assert.Equal("verified", l.Status);
        }

        [Fact]
        public void The_most_specific_rule_kind_wins()
        {
            var k = Kinds();
            Assert.Equal("latin", k.For("google:word-list/244"));
            Assert.Equal("word_choice", k.For("google:word-list/727"));
            Assert.Equal("guide_rule", k.For("google:slashes/8"));
            Assert.Null(k.For("company:ui-references/1"));
            var taxonomy = Taxonomy.Load(CorpusProject.FindUp(AppDomain.CurrentDomain.BaseDirectory, "corpus/schema/defects.yaml"));
            Assert.All(k.Kinds, kind => Assert.True(taxonomy.Contains(kind), kind));
            Assert.DoesNotContain(LabelPlan.Kinds(taxonomy), d => d.Id == "word_choice");
        }

        [Fact]
        public void Merged_labels_anchor_get_J_ids_pass_qa_and_leave_existing_labels_alone()
        {
            var existing = new Label
            {
                Id = "demo/V0001", File = Topic, Block = "/html/body/p[2]", Quote = "Acme Financial", Kind = LabelKind.Clean, Rules = new List<string> { "project:variables" },
                Reason = "kept", Origin = "natural", Status = "proposed", By = new List<string> { "pattern" }, Split = "dev"
            };
            var labels = new List<Label> { existing };
            var items = new[] { Item(Latin()), Item(Finding("project:variables", "/html/body/p[2]", "Acme Financial")) };
            var store = Store();
            var judges = Judges(new Fake(), new Fake());
            JudgeRunner.Run(items, judges, store, new JudgeOptions { Execute = true, MaxCostUsd = 5 });

            var res = JudgeMerge.Apply(_project.Corpus, labels, items, judges[0], judges[1], store, Kinds(), f => "test");

            var added = Assert.Single(res.Added);
            Assert.Equal("demo/J0001", added.Id);
            Assert.Equal("e.g.", added.Quote);
            Assert.Equal("test", added.Split);
            Assert.Equal(1, res.Skipped);
            Assert.Same(existing, labels[0]);
            var taxonomy = Taxonomy.Load(CorpusProject.FindUp(AppDomain.CurrentDomain.BaseDirectory, "corpus/schema/defects.yaml"));
            var qa = LabelQa.Run(_project.Corpus, labels, taxonomy, null);
            Assert.DoesNotContain(qa.Issues, i => i.Severity == "error" || i.Code == "unknown-source");

            // a second merge of the same answers adds nothing
            Assert.Empty(JudgeMerge.Apply(_project.Corpus, labels, items, judges[0], judges[1], store, Kinds(), f => "test").Added);
        }

        private JudgeMergeResult Merge(List<Label> labels, string verdict, params JudgeItem[] items)
        {
            var store = Store();
            var judges = Judges(new Fake { Verdict = verdict }, new Fake { Verdict = verdict });
            JudgeRunner.Run(items, judges, store, new JudgeOptions { Execute = true, MaxCostUsd = 5 });
            return JudgeMerge.Apply(_project.Corpus, labels, items, judges[0], judges[1], store, Kinds(), f => "test");
        }

        private JudgeItem SecondRuleOnTheLatinSpan() { return Item(Finding("project:variables", "/html/body/ol[1]/li[1]", "e.g.")); }

        [Fact]
        public void A_second_judged_rule_on_the_same_span_joins_the_label_added_before_it()
        {
            var labels = new List<Label>();
            var res = Merge(labels, "wrong", Item(Latin()), SecondRuleOnTheLatinSpan());

            var added = Assert.Single(res.Added);
            Assert.Same(added, Assert.Single(labels));
            Assert.Equal(new[] { "google:word-list/244", "project:variables" }, added.Rules);
            Assert.Equal(LabelKind.Clean, added.Kind);
            Assert.Equal(1, res.Joined);
            Assert.Equal(1, res.Clean);
            Assert.Equal(0, res.Skipped);
        }

        [Fact]
        public void A_judged_verdict_an_existing_label_gives_for_other_rules_joins_it()
        {
            var labels = new List<Label>();
            Merge(labels, "wrong", SecondRuleOnTheLatinSpan());
            var existing = Assert.Single(labels);
            existing.Id = "demo/V0001";
            existing.By = new List<string> { "hand-read" };
            existing.Reason = "kept";
            Assert.True(Calibration.IsKnownAnswer(existing));

            var res = Merge(labels, "wrong", Item(Latin()));

            Assert.Empty(res.Added);
            Assert.Equal(1, res.Joined);
            Assert.Same(existing, Assert.Single(labels));
            Assert.Equal(new[] { "project:variables", "google:word-list/244" }, existing.Rules);
            Assert.Equal(new[] { "hand-read", "judge:" + JudgeCommand.DefaultModelA, "judge:" + JudgeCommand.DefaultModelB }, existing.By);
            Assert.Equal(LabelKind.Clean, existing.Kind);
            Assert.Equal("kept", existing.Reason);
            Assert.False(Calibration.IsKnownAnswer(existing));
        }

        [Fact]
        public void Kappa_is_one_for_full_agreement_and_zero_at_chance()
        {
            Func<string, string, KeyValuePair<string, string>> p = (x, y) => new KeyValuePair<string, string>(x, y);
            Assert.Equal(1.0, Calibration.Kappa(new[] { p("correct", "correct"), p("wrong", "wrong") }).Value, 6);
            Assert.Equal(0.0, Calibration.Kappa(new[] { p("correct", "correct"), p("correct", "wrong"), p("wrong", "correct"), p("wrong", "wrong") }).Value, 6);
        }

        [Theory]
        [InlineData("demo/J0001", "generator")]
        [InlineData("demo/V0001", "hand-read,judge:m-a,judge:m-b")]
        [InlineData("demo/V0001", "judge:m-a,judge:m-b")]
        public void Calibration_takes_no_answer_the_judges_had_a_hand_in(string id, string by)
        {
            var tp = Latin(); tp.Outcome = "TruePositive"; tp.Label = id;
            var fp = Finding("project:variables", "/html/body/p[2]", "Acme Financial"); fp.Outcome = "FalsePositive"; fp.Label = id;
            foreach (var kind in new[] { LabelKind.Violation, LabelKind.Clean })
            {
                var labels = new Dictionary<string, Label> { { id, new Label { Id = id, Kind = kind, Status = "verified", By = by.Split(',').ToList() } } };
                var cases = Calibration.Build(new Dictionary<string, JudgeProject> { { "demo", _project } }, new[] { tp, fp }, labels, 10, 0, 1);
                Assert.Empty(cases);
            }
        }

        [Fact]
        public void Calibration_takes_known_answers_and_makes_decoys_the_rule_does_not_match()
        {
            var tp = Latin(); tp.Outcome = "TruePositive"; tp.Label = "demo/V0001";
            var fp = Finding("project:variables", "/html/body/p[2]", "Acme Financial"); fp.Outcome = "FalsePositive"; fp.Label = "demo/V0002";
            var labels = new Dictionary<string, Label>
            {
                { "demo/V0001", new Label { Id = "demo/V0001", Kind = LabelKind.Violation, Status = "verified" } },
                { "demo/V0002", new Label { Id = "demo/V0002", Kind = LabelKind.Exempt, Status = "verified" } }
            };
            var cases = Calibration.Build(new Dictionary<string, JudgeProject> { { "demo", _project } }, new[] { tp, fp }, labels, 10, 2, 1);
            Assert.Single(cases, c => c.Group == CalibrationCase.KnownCorrect);
            Assert.Single(cases, c => c.Group == CalibrationCase.KnownWrong);
            var decoys = cases.Where(c => c.Group == CalibrationCase.Decoy).ToList();
            Assert.Equal(2, decoys.Count);
            Assert.All(decoys, d =>
            {
                Assert.Equal("wrong", d.Expected);
                var text = _project.Extract(_project.Element(Topic, d.Item.Finding.Block)).Text;
                Assert.DoesNotContain(_project.LintRules(d.Item.Finding.Rule).SelectMany(r => r.Swaps), s => s.Key.IsMatch(text));
            });
        }
    }
}

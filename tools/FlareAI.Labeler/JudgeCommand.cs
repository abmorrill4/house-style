using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using FlareAI.Scoring;

namespace FlareAI.Labeler
{
    /// <summary>The <c>judge</c> command: two models say whether each positioned finding of a Bench run is right.</summary>
    public static class JudgeCommand
    {
        public const string Usage =
@"  judge     --run <bench out folder> [--corpus corpus] [--model-a id] [--model-b id] [--batch 18] [--parallel 4] [--effort medium]
            [--execute --max-cost <usd> --gateway <url>]
        Two judges say whether each unscored finding of the run is right. Dry by default: prices the run and sends nothing.
        --execute goes through the Bifrost gateway (virtual key from BIFROST_VK; scripts\judge-findings.ps1 sets it).
        Answers are stored under <project>/judgments/<a|b>/ and reused.
  judge     --calibrate [--known-correct 250] [--decoys 100] [--seed 1] (same options)
        Judges findings whose answer the corpus knows and reports how well the judges did (<run>/judge-calibration.md).
  judge     --merge [--write] (--run, --corpus, --model-a, --model-b)
        Turns the stored answers about unscored findings into labels. Dry by default.
";

        public const string DefaultModelA = "anthropic/claude-opus-5-5", DefaultModelB = "anthropic/claude-sonnet-5-5";

        public static int Run(Dictionary<string, List<string>> o)
        {
            Func<string, string> one = k => { List<string> v; return o.TryGetValue(k, out v) && v.Count > 0 ? v[0] : null; };
            Func<string, double, double> number = (k, d) => { var v = one(k); return v == null ? d : double.Parse(v, CultureInfo.InvariantCulture); };
            bool execute = o.ContainsKey("execute"), merge = o.ContainsKey("merge"), calibrate = o.ContainsKey("calibrate");
            if (merge && (calibrate || execute)) throw new ArgumentException("--merge sends nothing; run it on its own.");

            string run = one("run");
            if (run == null) throw new ArgumentException("Give --run <bench out folder> (FlareAI.Bench --no-ai --out <folder>).");
            string corpus = Path.GetFullPath(one("corpus") ?? "corpus");
            string schema = CorpusProject.FindUp(corpus, "corpus/schema");
            string guideProject = CorpusProject.FindUp(corpus, "styleguide/StyleGuide.flprj");
            if (schema == null || guideProject == null) throw new ArgumentException("corpus/schema or styleguide not found above " + corpus + ".");
            string guide = Path.GetDirectoryName(guideProject);

            var opt = new JudgeOptions
            {
                Execute = execute, MaxCostUsd = number("max-cost", 0), BatchSize = (int)number("batch", 18), Parallel = (int)number("parallel", 4),
                Effort = one("effort") ?? "medium"
            };
            var judges = new[] { new Judge { Letter = "a", Model = one("model-a") ?? DefaultModelA }, new Judge { Letter = "b", Model = one("model-b") ?? DefaultModelB } };
            if (string.Equals(judges[0].Model, judges[1].Model, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("The two judges must be different models.");
            if (execute)
            {
                if (opt.MaxCostUsd <= 0) throw new ArgumentException("--execute needs --max-cost <usd> (a positive cap). Without --execute this is a dry run.");
                string url = one("gateway"), key = Environment.GetEnvironmentVariable("BIFROST_VK");
                if (url == null) throw new ArgumentException("--execute needs --gateway <url> (scripts\\judge-findings.ps1 passes it).");
                if (string.IsNullOrEmpty(key)) throw new ArgumentException("BIFROST_VK is not set (run scripts\\judge-findings.ps1).");
                opt.Secret = key;
                foreach (var j in judges)
                {
                    // the client rewrites model names to the Claude 5.5 family: refuse rather than ask a different model than named
                    string sent = BifrostClient.GatewayModel(j.Model);
                    if (sent != j.Model) throw new ArgumentException("BifrostClient would send " + sent + " for " + j.Model + " (src/FlareAI.Core/Llm/BifrostClient.cs, GatewayModel).");
                    j.Client = new BifrostClient(url, key, j.Model, 600);
                }
            }

            var style = new StyleEngine(new[] { guide }, guide);
            var projects = new[] { Path.Combine(corpus, "DigitalBanking") }
                .Concat(Directory.Exists(Path.Combine(corpus, "v2")) ? Directory.GetDirectories(Path.Combine(corpus, "v2")) : new string[0])
                .Where(d => File.Exists(Path.Combine(d, "labels.jsonl")))
                .Select(d => JudgeProject.Open(d, style)).ToDictionary(p => p.Name, StringComparer.Ordinal);
            var findings = JudgeItems.ReadFindings(Path.Combine(run, "scored-findings.jsonl"));
            var missing = findings.Select(f => f.Project).Distinct().Where(p => !projects.ContainsKey(p)).ToList();
            if (missing.Count > 0) throw new ArgumentException("The run has findings of projects not under " + corpus + ": " + string.Join(", ", missing.ToArray()));
            var store = new JudgmentStore(projects.ToDictionary(p => p.Key, p => p.Value.Corpus.Root));

            if (merge) return Merge(o.ContainsKey("write"), projects, findings, judges, store, schema);

            List<CalibrationCase> cases = null;
            List<JudgeItem> items;
            if (calibrate)
            {
                var labels = projects.Values.SelectMany(p => p.Corpus.ReadLabels()).ToDictionary(l => l.Id, StringComparer.Ordinal);
                cases = Calibration.Build(projects, findings, labels, (int)number("known-correct", 250), (int)number("decoys", 100), (int)number("seed", 1));
                items = cases.Select(c => c.Item).ToList();
                Console.WriteLine("Calibration set: " + string.Join(", ", cases.GroupBy(c => c.Group).Select(g => g.Count() + " " + g.Key).ToArray()));
            }
            else items = findings.Where(f => f.Outcome == "Unscored").Select(f => JudgeItems.Build(projects[f.Project], f, JudgePrompt.System)).ToList();

            Console.WriteLine((execute ? "RUN" : "DRY RUN (nothing is sent)") + "; judge A " + judges[0].Model + ", judge B " + judges[1].Model
                + (execute ? "; cap $" + Money(opt.MaxCostUsd) : ""));
            var sum = JudgeRunner.Run(items, judges, store, opt);
            Console.WriteLine(sum.Items + " items; " + sum.ToSend + " answers to get, " + sum.Reused + " stored; estimated $" + Money(sum.EstimatedUsd));
            foreach (var j in judges)
                Console.WriteLine("  " + j.Model + ": " + (store.OutputPerItem(j.Model).HasValue
                    ? store.OutputPerItem(j.Model).Value.ToString("0", CultureInfo.InvariantCulture) + " output tokens per item, measured"
                    : JudgeRunner.DefaultOutputPerItem + " output tokens per item, assumed"));
            if (!execute) return 0;

            Console.WriteLine(sum.Calls + " calls, " + sum.Answered + " answers, " + sum.Unanswered + " left unanswered; spent $" + Money(sum.SpentUsd)
                + (sum.AssumedUsd > 0 ? " (of which $" + Money(sum.AssumedUsd) + " assumed for failed calls)" : ""));
            foreach (var m in sum.UsdByModel) Console.WriteLine("  " + m.Key + ": " + sum.InputTokens[m.Key] + " in, " + sum.OutputTokens[m.Key] + " out, $" + Money(m.Value));
            foreach (var m in sum.Messages.Take(20)) Console.WriteLine("  " + m);
            if (calibrate)
            {
                string report = Path.Combine(run, "judge-calibration.md");
                File.WriteAllText(report, Calibration.Report(cases, judges[0], judges[1], store), new UTF8Encoding(false));
                Console.WriteLine();
                Console.WriteLine(Calibration.Summary(cases, judges[0], judges[1], store));
                Console.WriteLine("Report: " + Path.GetFullPath(report));
            }
            return sum.Stopped || sum.Unanswered > 0 ? 1 : 0;
        }

        private static int Merge(bool write, Dictionary<string, JudgeProject> projects, List<JudgeFinding> findings, Judge[] judges, JudgmentStore store, string schema)
        {
            var kinds = RuleKinds.Load(Path.Combine(schema, "rule-kinds.yaml"));
            var taxonomy = Taxonomy.Load(Path.Combine(schema, "defects.yaml"));
            var unknown = kinds.Kinds.Where(k => !taxonomy.Contains(k)).ToList();
            if (unknown.Count > 0) throw new InvalidDataException("rule-kinds.yaml names kinds that defects.yaml does not have: " + string.Join(", ", unknown.ToArray()));
            int failed = 0;
            foreach (var group in findings.Where(f => f.Outcome == "Unscored").GroupBy(f => f.Project))
            {
                var project = projects[group.Key];
                var labels = project.Corpus.ReadLabels();
                var items = group.Select(f => JudgeItems.Build(project, f, JudgePrompt.System)).ToList();
                var res = JudgeMerge.Apply(project.Corpus, labels, items, judges[0], judges[1], store, kinds,
                    file => project.Corpus.TestFiles != null ? (project.Corpus.TestFiles.Contains(file) ? "test" : "dev") : V1Converter.SplitOf(file));
                Console.WriteLine(project.Name + ": " + res.Added.Count + " labels (" + res.Violations + " violation, " + res.Exempt + " exempt, " + res.Clean + " clean, "
                    + res.Ambiguous + " ambiguous); " + res.Joined + " rules joined to a label on the same span, " + res.Skipped + " skipped, " + res.Unjudged + " unjudged");
                foreach (var n in res.Notes.Take(20)) Console.WriteLine("  " + n);
                var errors = LabelValidator.Validate(res.Added, taxonomy.Ids, project.Corpus.Text);
                foreach (var e in errors.Take(20)) Console.Error.WriteLine("  " + e);
                if (errors.Count > 0) { failed++; Console.Error.WriteLine("  Not written: the new labels do not validate."); }
                else if (write && res.Added.Count > 0) LabelIO.Write(project.Corpus.LabelsPath, labels);
            }
            if (!write) Console.WriteLine("(dry: pass --write to change labels.jsonl)");
            return failed == 0 ? 0 : 1;
        }

        private static string Money(double v) { return v.ToString("0.00", CultureInfo.InvariantCulture); }
    }
}

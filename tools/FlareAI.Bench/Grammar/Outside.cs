using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The no-AI checks beside outside checkers, on the same sentences and by the same scorer. The outside tools are run
    /// apart from this repository and leave their answers in a folder, "tmp\grammar-trial\compare" above it; nothing here
    /// needs them to build or test.
    ///
    ///   FlareAI.Bench grammar-outside [repo] [folder]
    /// </summary>
    internal static class Outside
    {
        private static readonly string[] Tools = { "harper", "lt" };
        private static readonly string[] Splits = { "obvious", "obvious-fresh", "natural" };

        public static int Run(string[] args)
        {
            var repo = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
            var folder = args.Length > 1 ? args[1] : Find(repo);
            if (folder == null || !Directory.Exists(folder))
            {
                Console.WriteLine("No outside answers here (tmp\\grammar-trial\\compare above the repository), so there is nothing to compare.");
                return 0;
            }
            var data = Path.Combine(repo, "tests", "grammar");
            var verdicts = Path.GetTempFileName();
            try
            {
                File.WriteAllLines(verdicts, new[] { Path.Combine(data, "judgments.jsonl") }.Concat(Directory.GetFiles(folder, "verdicts*.jsonl"))
                    .SelectMany(File.ReadAllLines).Where(l => l.Trim().Length > 0).ToArray());
                ChangeScore.Load(verdicts);
                var spelling = new RecordedSpelling(Path.Combine(data, "spelling.json"));
                var pipeline = new Pipeline(repo, "openai/gpt-6-luna", null);
                foreach (var split in Splits)
                {
                    var passages = Passage.Load(GrammarBench.File_(new GrammarBench.Options { Repo = repo, Split = split }));
                    var ours = passages.Select(p => CheckSnapshot.Of(pipeline, spelling, p)).ToList();
                    Console.WriteLine("=== " + split + ": " + passages.Count + " passages, " + passages.Sum(p => p.Errors.Count(e => !e.Optional)) + " errors");
                    Console.WriteLine(Row("our checks", ours, 0));
                    foreach (var tool in Tools)
                    {
                        var file = Path.Combine(folder, tool + "-" + split + ".jsonl");
                        if (!File.Exists(file)) continue;
                        var lints = File.ReadAllLines(file, Encoding.UTF8).Where(l => l.Length > 0).Select(JObject.Parse).ToDictionary(o => (string)o["id"], o => (JArray)o["lints"]);
                        var stale = passages.Count(p => !lints.ContainsKey(p.Id));
                        if (stale > 0) { Console.WriteLine(tool + ": " + stale + " passages have no answer. Run the tool again."); continue; }
                        var theirs = passages.Select(p => Of(p, lints[p.Id])).ToList();
                        var missed = theirs.SelectMany((o, i) => o.FixedOffered.Where(e => !e.Optional && ours[i].FixedOffered.All(x => x.Start != e.Start))
                            .Select(e => new { o.Passage, Error = e })).ToList();
                        Console.WriteLine(Row(tool == "lt" ? "LanguageTool" : "Harper", theirs, lints.Values.Sum(l => l.Count)));
                        Console.WriteLine("  it fixes and our checks don't: " + missed.Count + "  " + string.Join(", ", missed.GroupBy(m => m.Error.Kind).OrderByDescending(g => g.Count())
                            .Select(g => g.Key + " " + g.Count()).ToArray()));
                        // The fresh sentences' failures are never listed, and the natural ones are too many to print.
                        if (split == "obvious")
                            foreach (var m in missed) Console.WriteLine("    " + m.Error.Kind + ": " + m.Passage.Input);
                    }
                }
                if (spelling.Missing > 0) { Console.WriteLine("NO SUMMARY: " + spelling.Missing + " spelling question(s) with no recorded answer."); return 1; }
                return 0;
            }
            finally { File.Delete(verdicts); }
        }

        private static string Find(string repo)
        {
            for (var d = new DirectoryInfo(repo); d != null; d = d.Parent)
            {
                var folder = Path.Combine(d.FullName, "tmp", "grammar-trial", "compare");
                if (Directory.Exists(folder)) return folder;
            }
            return null;
        }

        // The text as the tool's first suggestions would leave it, from the end so that places hold.
        private static Outcome Of(Passage p, JArray lints)
        {
            var text = p.Input;
            var upTo = int.MaxValue;
            foreach (var lint in lints.OrderByDescending(l => (int)l["span"]["char_start"]).ThenByDescending(l => (int)l["span"]["char_end"]))
            {
                var suggestion = (string)((JArray)lint["suggestions"]).FirstOrDefault();
                int start = (int)lint["span"]["char_start"], end = (int)lint["span"]["char_end"];
                if (suggestion == null || end > upTo) continue;
                var m = Regex.Match(suggestion, "^(Replace with: |Insert |Remove error)(?:\u201c(.*)\u201d)?$", RegexOptions.Singleline);
                if (!m.Success) throw new InvalidOperationException("Unknown suggestion form: " + suggestion);
                upTo = start;
                var put = m.Groups[2].Value;
                text = m.Groups[1].Value.StartsWith("Insert", StringComparison.Ordinal) ? text.Substring(0, end) + put + text.Substring(end)
                    : text.Substring(0, start) + put + text.Substring(end);
            }
            var o = new Outcome { Passage = p, Offered = ChangeScore.Diff(p.Input, text) };
            o.FixedOffered = ChangeScore.Score(p, o.Offered);
            return o;
        }

        private static string Row(string name, List<Outcome> all, int flags)
        {
            var words = (double)all.Sum(o => o.Passage.Words);
            var errors = (double)all.Sum(o => o.Passage.Errors.Count(e => !e.Optional));
            var wrong = all.SelectMany(o => o.Offered).Where(c => c.Class != "fix" && c.Class != "optional").ToList();
            return string.Format("{0,-14} fixed {1,5:0.0}% | wrong/1000 {2:0.00}, of them judged harm {3:0.00}, not judged {4:0.00}{5}",
                name, 100 * all.Sum(o => o.FixedOffered.Count(e => !e.Optional)) / errors, 1000 * wrong.Count / words,
                1000 * wrong.Count(c => c.Harm && c.Judged) / words, 1000 * wrong.Count(c => !c.Judged) / words, flags > 0 ? " | " + flags + " flags" : "");
        }
    }
}

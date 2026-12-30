using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The table Fix Grammar's confidence comes from, written where the plugin ships it from. For each kind and source of
    /// line on the list it counts how many on the open half of the large sets were right, and how many of the correct
    /// sentences written to draw such a line were left alone. A line a check also found is counted under the check.
    /// </summary>
    internal static class ConfidenceTable
    {
        // The kind of fix each check makes, so a kind is aimed at by the sentences written for its checks.
        private static readonly Dictionary<string, string[]> Kinds = new Dictionary<string, string[]>
        {
            { GrammarCheck.Spelling, new[] { "Spelling" } }, { GrammarCheck.SpellingGuess, new[] { "Spelling" } },
            { GrammarCheck.Apostrophe, new[] { "Apostrophe" } }, { GrammarCheck.Possessive, new[] { "Apostrophe" } },
            { GrammarCheck.Article, new[] { "Article" } },
            { GrammarCheck.Demonstrative, new[] { "Agreement" } },
            { GrammarCheck.SentenceVerb, new[] { "Agreement" } },
            { GrammarCheck.VerbForm, new[] { "Verb form" } }, { GrammarCheck.VerbElsewhere, new[] { "Verb form" } },
            { GrammarCheck.VerbAfterHave, new[] { "Verb form" } }, { GrammarCheck.AuxiliaryForm, new[] { "Verb form" } },
            { GrammarCheck.NounNumber, new[] { "Noun number" } }, { GrammarCheck.EndMark, new[] { "End mark" } },
            { GrammarCheck.Punctuation, new[] { "Punctuation", "Comma" } }, { GrammarCheck.Abbreviation, new[] { "Word choice", "Punctuation", "Comma" } },
            { GrammarCheck.TwoWords, new[] { "Hyphen", "Spacing" } }, { GrammarCheck.Spacing, new[] { "Spacing" } },
            { GrammarCheck.MethodSpace, new[] { "Spacing" } }, { GrammarCheck.Doubled, new[] { "Extra word" } },
            { GrammarCheck.RepeatedPhrase, new[] { "Extra word" } }, { GrammarCheck.MissingWord, new[] { "Missing word" } },
            { GrammarCheck.Confused, new[] { "Word choice" } }, { GrammarCheck.ConfusedByPlace, new[] { "Word choice" } },
            { GrammarCheck.LookAlike, new[] { "Word choice" } }, { GrammarCheck.KnownCasing, new[] { "Capital" } },
            { GrammarCheck.ProductName, new[] { "Capital" } }
        };

        /// <summary>
        /// FlareAI.Bench grammar-confidence &lt;work folder&gt; [--live]: answers the open half of the large sets as the plugin
        /// does, judges each line of the list by the readers' verdicts (score.py &lt;work&gt; key open), runs the aimed
        /// sentences, writes the table, and writes every line with its level for score.py &lt;work&gt; levels.
        /// </summary>
        public static int Run(string[] args)
        {
            var work = Path.GetFullPath(args[0]);
            var live = args.Contains("--live");
            var repo = Path.GetFullPath(".");
            var output = Path.Combine(repo, "bench-out", "grammar", "confidence");
            Directory.CreateDirectory(output);
            System.Net.ServicePointManager.DefaultConnectionLimit = 128;
            System.Threading.ThreadPool.SetMinThreads(96, 96);
            FlareAI.Core.Paths.Root = Path.Combine(output, "data");

            var verdicts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in File.ReadAllLines(Path.Combine(work, "verdicts-open.jsonl")))
            {
                var v = JObject.Parse(line);
                verdicts[(string)v["id"] + "\n" + (string)v["after"]] = (string)v["verdict"];
            }

            var real = Answered(repo, work, output, "open", Path.Combine(work, "sets", "open", "corpus"), live, null);
            var aimed = Answered(repo, work, output, "aimed", null, live, Aimed(repo));
            var obvious = Answered(repo, work, output, "obvious-open", null, live, null);
            var correct = Answered(repo, work, output, "correct-open", null, live, null);
            if (real == null || aimed == null || obvious == null || correct == null) return 1;

            int all = 0, unjudged = 0;
            foreach (var o in real)
                foreach (var f in o.FixRows.Where(r => r.Changes.Count > 0))
                {
                    all++;
                    var found = Verdict(verdicts, o.Passage, f.Changes);
                    f.Judged = found == "ok" || found == "harm" || found == "taste";
                    f.Right = found == "ok";
                    if (found == null) unjudged++;
                }
            Console.WriteLine("lines on the open half " + all + ", with no verdict " + unjudged);
            var more = More(repo, work, output, live, real, verdicts);
            if (more == null) return 1;
            var fitted = real.Concat(more).ToList();
            Write(repo, fitted, aimed);

            // The lines again, at the levels the new table gives them.
            var lines = new List<string>();
            foreach (var set in new[] { Tuple.Create("open", real), Tuple.Create("obvious-open", obvious), Tuple.Create("correct-open", correct) })
                foreach (var o in set.Item2)
                    foreach (var f in o.FixRows.Where(r => r.Changes.Count > 0))
                        lines.Add(Line(set.Item1, o, f));
            File.WriteAllLines(Path.Combine(work, "fix-lines.jsonl"), lines.ToArray());
            HeldOut(work, real, fitted, aimed);
            return 0;
        }

        // How many judged cases a thin kind is brought up to, where the text has them.
        private const int Wanted = 100;

        /// <summary>
        /// The further open-half text (sets/open-more*), for the kinds the first sample holds too few of to judge. For each,
        /// lines are drawn in a fixed order that no verdict touches, up to <see cref="Wanted"/> with the first sample's. Those
        /// with no verdict yet go to to-judge.jsonl for the readers, and their verdicts come back in verdicts-open-more.jsonl.
        /// </summary>
        private static List<Outcome> More(string repo, string work, string output, bool live, List<Outcome> real, Dictionary<string, string> verdicts)
        {
            var sets = Directory.GetDirectories(Path.Combine(work, "sets"), "open-more*").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var more = new List<Outcome>();
            foreach (var set in sets)
            {
                var answered = Answered(repo, work, output, set, Path.Combine(work, "sets", set, "corpus"), live, null);
                if (answered == null) return null;
                more.AddRange(answered);
            }
            var extra = Path.Combine(work, "verdicts-open-more.jsonl");
            if (File.Exists(extra))
                foreach (var v in File.ReadAllLines(extra).Where(l => l.Length > 0).Select(JObject.Parse))
                    verdicts[(string)v["id"] + "\n" + (string)v["after"]] = (string)v["verdict"];

            var first = real.SelectMany(o => o.FixRows).Where(f => f.Changes.Count > 0 && f.Judged)
                .SelectMany(Keys).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
            double words = real.Concat(more).Sum(o => (long)o.Passage.Words);
            var ask = new List<string>();
            var lines = more.SelectMany(o => o.FixRows.Where(r => r.Changes.Count > 0).Select(f => new { o, f, after = ChangeScore.Apply(o.Passage.Input, f.Changes) })).ToList();
            var found = lines.SelectMany(x => Keys(x.f).Select(key => new { x, key })).GroupBy(p => p.key, p => p.x).OrderBy(g => g.Key, StringComparer.Ordinal);
            Console.WriteLine("thin kind | source            first sample  further lines  drawn  judged  per 100,000 words");
            foreach (var group in found)
            {
                int had;
                first.TryGetValue(group.Key, out had);
                if (had >= FixConfidence.Thin) continue;
                var drawn = group.OrderBy(x => Stamp.Hash(x.o.Passage.Id + "\n" + x.after), StringComparer.Ordinal).Take(Wanted - had).ToList();
                var judged = 0;
                foreach (var x in drawn)
                {
                    if (Verdict(verdicts, x.o.Passage, x.f.Changes) == null)
                        ask.Add(new JObject { ["id"] = x.o.Passage.Id, ["after"] = x.after, ["element"] = x.o.Passage.Tag, ["input"] = x.o.Passage.Input }
                            .ToString(Newtonsoft.Json.Formatting.None));
                    else judged++;
                }
                var every = had + group.Count();
                Console.WriteLine("{0,-44} {1,6} {2,12} {3,6} {4,7}  {5:0.00}", group.Key, had, group.Count(), drawn.Count, judged, 100000 * every / words);
            }
            // Every line with a verdict counts for each of its sources, whichever source it was drawn for.
            foreach (var x in lines)
            {
                var verdict = Verdict(verdicts, x.o.Passage, x.f.Changes);
                x.f.Judged = verdict == "ok" || verdict == "harm" || verdict == "taste";
                x.f.Right = verdict == "ok";
            }
            ask = ask.Distinct().ToList();
            File.WriteAllLines(Path.Combine(work, "to-judge.jsonl"), ask.ToArray());
            Console.WriteLine("further words " + more.Sum(o => (long)o.Passage.Words) + ", lines to judge " + ask.Count);
            return more;
        }

        /// <summary>The sentences the aimed attack wrote for each check and the second vendor confirmed correct.</summary>
        private static List<Passage> Aimed(string repo)
        {
            var passages = new List<Passage>();
            foreach (var c in Cases.Files(repo).SelectMany(Cases.Read).OrderBy(c => c.Id, StringComparer.Ordinal))
            {
                Attack aimed;
                if (!Kinds.ContainsKey(c.Id)) throw new InvalidOperationException("No kind of fix is named for " + c.Id);
                if (!c.Attacks.TryGetValue("aimed", out aimed) || aimed.Written == null) throw new InvalidOperationException("Attack " + c.Id + " again: its sentences aren't recorded.");
                var written = new HashSet<string>(aimed.Written, StringComparer.Ordinal);
                foreach (var text in c.Silent.Concat(c.Misfires.Select(m => (JToken)m)).Select(t => Sentence.Of(t).Text))
                    if (written.Contains(Cases.Hash(text))) passages.Add(Passage.Sentence(c.Id + "#" + passages.Count, "DigitalBanking/Content/mfa/remove-a-verification-method.htm", text));
            }
            return passages;
        }

        private static List<Outcome> Answered(string repo, string work, string output, string set, string corpus, bool live, List<Passage> passages)
        {
            var o = new GrammarBench.Options { Repo = repo, Split = "natural", Corpus = corpus, Live = live, Parallel = 64 };
            // What was asked for the large sets is not asked again, and what is new is recorded outside the repository.
            var replies = Path.Combine(output, set + ".jsonl");
            var spellingFile = Path.Combine(output, set + "-spelling.json");
            var recorded = Path.Combine(work, "runs", set, "replies.jsonl");
            var checkedBefore = Path.Combine(work, "runs", set, "spelling-full.json");
            if (!File.Exists(replies) && File.Exists(recorded)) File.Copy(recorded, replies);
            if (!File.Exists(spellingFile) && File.Exists(checkedBefore)) File.Copy(checkedBefore, spellingFile);
            var spelling = new RecordedSpelling(spellingFile, live);
            var answered = GrammarBench.Answered(o, passages ?? Passage.Load(Path.Combine(work, "sets", set, "passages.jsonl")), replies, spelling);
            if (live) spelling.Save();
            var failed = answered.Item1.Count(x => x.Error != null);
            Console.WriteLine(set + ": failed " + failed + ", no reply " + answered.Item2.Missing + ", spelling not recorded " + spelling.Missing +
                              ", new calls " + answered.Item2.Added + ", spent $" + answered.Item2.Usd.ToString("0.000"));
            return failed == 0 && answered.Item2.Missing == 0 && spelling.Missing == 0 ? answered.Item1 : null;
        }

        // The verdict on the line as a whole, or on each of its changes where the readers had them one at a time.
        private static string Verdict(Dictionary<string, string> verdicts, Passage p, List<Change> changes)
        {
            string found;
            if (verdicts.TryGetValue(p.Id + "\n" + ChangeScore.Apply(p.Input, changes), out found)) return found;
            var each = new List<string>();
            foreach (var c in changes)
                if (verdicts.TryGetValue(p.Id + "\n" + ChangeScore.Apply(p.Input, new[] { c }), out found)) each.Add(found);
                else return null;
            return each.FirstOrDefault(v => v == "harm") ?? each.FirstOrDefault(v => v == "taste") ?? each.FirstOrDefault(v => v == "either") ?? "ok";
        }

        // What one line of the list is written as, at the level the table in use gives it.
        private static string Line(string set, Outcome o, FixLine f)
        {
            return new JObject
            {
                ["set"] = set, ["id"] = o.Passage.Id, ["after"] = ChangeScore.Apply(o.Passage.Input, f.Changes),
                ["parts"] = new JArray(f.Changes.Select(c => (object)ChangeScore.Apply(o.Passage.Input, new[] { c })).ToArray()),
                ["level"] = FixConfidence.Level(f.From, null, f.Kind, f.Source).ToString(),
                ["from"] = new JArray(Keys(f).Cast<object>().ToArray())
            }.ToString(Newtonsoft.Json.Formatting.None);
        }

        /// <summary>
        /// The open half again, held out: the projects are dealt into two halves, and each half's lines get their levels from
        /// a table measured on the other half alone.
        /// </summary>
        private static void HeldOut(string work, List<Outcome> real, List<Outcome> fitted, List<Outcome> aimed)
        {
            var project = Directory.GetDirectories(Path.Combine(work, "sets"), "open*").Where(d => Path.GetFileName(d) != "open-obvious")
                .SelectMany(d => File.ReadAllLines(Path.Combine(d, "inputs.jsonl"))).Where(l => l.Length > 0)
                .Select(JObject.Parse).ToDictionary(r => (string)r["id"], r => (string)r["project"], StringComparer.Ordinal);
            var names = project.Values.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
            var written = new List<string>();
            for (var half = 0; half < 2; half++)
            {
                FixConfidence.Table = Measure(fitted.Where(o => names.IndexOf(project[o.Passage.Id]) % 2 != half).ToList(), aimed);
                foreach (var o in real.Where(x => names.IndexOf(project[x.Passage.Id]) % 2 == half))
                    written.AddRange(o.FixRows.Where(r => r.Changes.Count > 0).Select(f => Line("open", o, f)));
            }
            File.WriteAllLines(Path.Combine(work, "fix-lines-heldout.jsonl"), written.ToArray());
            Console.WriteLine("held out across " + names.Count + " projects, " + written.Count + " lines");
        }

        private static List<FixMeasure> Measure(List<Outcome> real, List<Outcome> aimed)
        {
            var lines = real.SelectMany(o => o.FixRows).Where(f => f.Changes.Count > 0 && f.Judged).ToList();
            var keys = lines.Concat(aimed.SelectMany(o => o.FixRows)).SelectMany(Keys).ToList();
            // Every check and kind is measured against its aimed sentences, whether or not it showed up.
            foreach (var key in Kinds.Keys.Concat(Kinds.Values.SelectMany(k => k)))
                foreach (var route in FixConfidence.Routes)
                    keys.Add(key + "|" + route);

            var rows = new List<FixMeasure>();
            foreach (var key in keys.Distinct().OrderBy(k => k.Split('|')[1], StringComparer.Ordinal).ThenBy(k => k.Split('|')[0], StringComparer.Ordinal))
            {
                var name = key.Split('|')[0];
                var check = Kinds.ContainsKey(name);
                var at = aimed.Where(o => check ? CheckOf(o) == name : Kinds[CheckOf(o)].Contains(name)).ToList();
                var mine = lines.Where(f => Keys(f).Contains(key)).ToList();
                var row = new FixMeasure
                {
                    Kind = name, Source = key.Split('|')[1], Aimed = at.Count,
                    Left = at.Count(o => !o.FixRows.Any(f => Keys(f).Contains(key))),
                    Total = mine.Count, Right = mine.Count(f => f.Right)
                };
                if (row.Total > 0 || row.Aimed > 0) rows.Add(row);
            }
            return rows;
        }

        private static void Write(string repo, List<Outcome> real, List<Outcome> aimed)
        {
            var rows = Measure(real, aimed);
            var text = rows.Select(r => "    {\"kind\": \"" + r.Kind + "\", \"source\": \"" + r.Source + "\", \"right\": " + r.Right + ", \"total\": " + r.Total
                                        + ", \"left\": " + r.Left + ", \"aimed\": " + r.Aimed + (r.Total < FixConfidence.Thin ? ", \"thin\": true" : "") + "}");
            File.WriteAllText(Path.Combine(repo, "src", "FlareAI.Core", "Actions", "fix-confidence.json"),
                "{\n  \"from\": \"FlareAI.Bench grammar-confidence: the open half of the large real documentation set, and the aimed attacks\",\n  \"rows\": [\n"
                + string.Join(",\n", text.ToArray()) + "\n  ]\n}\n");

            FixConfidence.Table = rows;
            Console.WriteLine("kind or check                        route       right/total  low  left/aimed  shown as");
            foreach (var r in rows.Where(x => x.Total > 0))
            {
                var level = FixConfidence.Level(new[] { new FixSource { Key = r.Kind, Route = r.Source } }, null, "", "");
                Console.WriteLine("{0,-36} {1,-10} {2,4}/{3,-4}  {4,3:0}  {5,4}/{6,-4}  {7}", r.Kind, r.Source, r.Right, r.Total,
                                  100 * FixConfidence.LowerEnd(r.Right, r.Total), r.Left, r.Aimed, level + (r.Total < FixConfidence.Thin ? "  thin" : ""));
            }
        }

        // An aimed passage is named for the check its sentence was written for.
        private static string CheckOf(Outcome o) { return o.Passage.Id.Split('#')[0]; }

        // A line's sources, one "key|route" each.
        private static IEnumerable<string> Keys(FixLine f) { return f.From.Select(s => s.Key + "|" + s.Route).Distinct(); }
    }
}

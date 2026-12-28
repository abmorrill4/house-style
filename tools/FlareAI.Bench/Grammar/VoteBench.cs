using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// Fix Grammar by agreement between several answers (docs/testing/GRAMMAR-EXPERIMENTS.md).
    ///
    ///   FlareAI.Bench grammar-vote collect b:1-7,11-17 w2:1-2 [--split all] [--parallel 24]
    ///   FlareAI.Bench grammar-vote score cells.txt [--split dev|test] [--runs 3]
    ///
    /// Each sample of a prompt is kept in its own recording under --data, so every way of counting votes is scored without
    /// another call. A cell is "name|members|votes needed|answers that must change something", members as in collect.
    /// Run r of --runs takes the samples 10 * (r - 1) further on.
    /// </summary>
    internal static class VoteBench
    {
        private const string Model = "openai/gpt-6-luna";

        private sealed class Member
        {
            public VotePrompt Prompt;
            public int Sample;
            public string Name { get { return Prompt.Name + ".s" + Sample; } }
        }

        private static List<Member> Members(IEnumerable<string> specs)
        {
            var list = new List<Member>();
            VotePrompt prompt = null;
            foreach (var part in specs.SelectMany(s => s.Split(',')))
            {
                var m = Regex.Match(part, @"^(?:(\w+):)?(\d+)(?:-(\d+))?$");
                if (!m.Success) throw new ArgumentException("Not a member: " + part);
                if (m.Groups[1].Success) prompt = VotePrompt.All[m.Groups[1].Value];
                var from = int.Parse(m.Groups[2].Value);
                var to = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : from;
                for (var i = from; i <= to; i++) list.Add(new Member { Prompt = prompt, Sample = i });
            }
            return list;
        }

        public static int Run(string[] args)
        {
            var o = new GrammarBench.Options();
            string mode = args[0], split = null, data = null;
            var runs = 1;
            var kinds = false;
            var parallel = 24;
            var rest = new List<string>();
            for (var i = 1; i < args.Length; i++)
                switch (args[i])
                {
                    case "--repo": o.Repo = args[++i]; break;
                    case "--split": split = args[++i]; break;
                    case "--kinds": kinds = true; break;
                    case "--runs": runs = int.Parse(args[++i]); break;
                    case "--parallel": parallel = int.Parse(args[++i]); break;
                    case "--data": data = args[++i]; break;
                    default: rest.Add(args[i]); break;
                }
            o.Repo = Path.GetFullPath(o.Repo);
            if (data == null) data = Path.Combine(o.Repo, "bench-out", "vote");
            // One part or several, comma between. The analysis and sealed parts have files of their own.
            var passages = (split == null || split == "all" ? new[] { "dev", "test" } : split.Split(',')).SelectMany(part =>
                part == "analysis" || part == "sealed" ? Passage.Load(Path.Combine(o.Data, "passages-" + part + ".jsonl"))
                    : Passage.Load(Path.Combine(o.Data, "passages.jsonl")).Where(p => p.Part == part).ToList()).ToList();
            var spelling = new RecordedSpelling(Path.Combine(o.Data, "spelling.json"));
            var wire = new BifrostClient("http://127.0.0.1:9", "none", Model, 30);
            var recordings = new Dictionary<string, Recording>();
            Func<Member, Recording> recording = m =>
            {
                lock (recordings)
                {
                    Recording r;
                    if (!recordings.TryGetValue(m.Name, out r)) recordings[m.Name] = r = new Recording(Path.Combine(data, m.Name + ".jsonl"));
                    return r;
                }
            };
            return mode == "collect" ? Collect(o, passages, Members(rest), recording, spelling, wire, parallel)
                : Score(o, passages, rest[0], recording, spelling, wire, runs, kinds);
        }

        private static int Collect(GrammarBench.Options o, List<Passage> passages, List<Member> members, Func<Member, Recording> recording,
            RecordedSpelling spelling, ILlmClient wire, int parallel)
        {
            string url, key;
            GrammarBench.Key(o.KeyConfig, out url, out key);
            var pipeline = new Pipeline(o.Repo, Model, url);
            ServicePointManager.DefaultConnectionLimit = 128;
            ThreadPool.SetMinThreads(parallel + 8, parallel + 8);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var live = LlmClientFactory.Build(pipeline.Settings, key, pipeline.Settings.TimeoutSeconds);
            // What the runner asks with, and each paragraph's context, made once: a sample then costs only its call.
            var template = new Capture();
            pipeline.Run(passages[0], new RecordedClient(new Recording(Path.Combine(Path.GetTempPath(), "vote-unused")), null, wire), template, spelling);
            var style = new StyleEngine(new[] { Path.Combine(o.Repo, "styleguide") }, Path.Combine(o.Repo, "styleguide"));
            var contexts = new VariantContext[passages.Count];
            for (var i = 0; i < passages.Count; i++)
            {
                System.Xml.XmlElement paragraph;
                pipeline.Topic(passages[i], out paragraph);
                var path = pipeline.PathOf(passages[i]);
                var glossary = style.Glossary(path).SelectMany(g => new[] { g.Term, g.Abbr }).Where(t => !string.IsNullOrEmpty(t)).ToList();
                contexts[i] = new VariantContext
                {
                    Paragraph = paragraph, Spelling = spelling, Glossary = glossary,
                    Judge = new CorrectionContext(glossary, "", false, spelling, "en-US") { InProject = ProjectVocabulary.ElsewhereThan(path) }
                };
            }
            Console.WriteLine("contexts " + (int)watch.Elapsed.TotalSeconds + " s");
            var work = members.SelectMany(m => Enumerable.Range(0, passages.Count).Select(p => Tuple.Create(m, p))).ToList();
            int done = 0, failed = 0;
            string first = null;
            Action<Tuple<Member, int>> one = w =>
            {
                var c = contexts[w.Item2];
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        var context = new VariantContext { Paragraph = c.Paragraph, Spelling = spelling, Glossary = c.Glossary, Judge = c.Judge,
                            Model = w.Item1.Prompt.Wrap(new RecordedClient(recording(w.Item1), live, wire)) };
                        var request = new LlmRequest { Model = template.Request.Model, MaxTokens = template.Request.MaxTokens, Effort = template.Request.Effort };
                        lock (c) w.Item1.Prompt.Variant.Complete(request, context);
                        break;
                    }
                    catch (Exception ex)
                    {
                        if (attempt == 5) { Interlocked.Increment(ref failed); first = ex.Message; break; }
                        Thread.Sleep(2000 * (attempt + 1) + w.Item2 * 37 % 2000);
                    }
                }
                var n = Interlocked.Increment(ref done);
                if (n % 1000 == 0) Console.WriteLine(n + " of " + work.Count + " " + (int)watch.Elapsed.TotalSeconds + " s");
            };
            var threads = Enumerable.Range(0, parallel).Select(t => (Thread)null).ToArray();
            var next = -1;
            for (var t = 0; t < parallel; t++)
            {
                threads[t] = new Thread(() => { int i; while ((i = Interlocked.Increment(ref next)) < work.Count) one(work[i]); });
                threads[t].Start();
            }
            foreach (var t in threads) t.Join();
            spelling.Save();
            Console.WriteLine(work.Count + " answers, " + failed + " failed " + first + ", " + (int)watch.Elapsed.TotalSeconds + " s");
            return failed == 0 ? 0 : 1;
        }

        private sealed class Capture : Variant
        {
            public LlmRequest Request;
            public override LlmResponse Complete(LlmRequest request, VariantContext context)
            {
                Request = request;
                return new LlmResponse { Text = "{\"findings\":[],\"changes\":[],\"needs_restructure\":false,\"note\":\"\",\"revised\":\"\"}", StopReason = "stop" };
            }
        }

        // Many cells vote the same answer for a paragraph, and the runner and guard need judging it only once.
        private sealed class Memo
        {
            private readonly HashSet<string> _proofs;
            private readonly VoteVariant _vote;
            private readonly Passage _passage;
            private readonly Pipeline _pipeline;
            private readonly RecordedSpelling _spelling;
            private readonly ILlmClient _wire;
            private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Outcome> _seen;
            public List<VoteVariant.Voted> Kept { get { return _vote.Kept; } }

            public Memo(VoteVariant vote, Passage passage, Pipeline pipeline, RecordedSpelling spelling, ILlmClient wire,
                System.Collections.Concurrent.ConcurrentDictionary<string, Outcome> seen, HashSet<string> proofs)
            {
                _proofs = proofs;
                _vote = vote; _passage = passage; _pipeline = pipeline; _spelling = spelling; _wire = wire; _seen = seen;
            }

            public Outcome Run()
            {
                // The vote needs no runner: only the paragraph and what the checks and the mask ask of the project.
                var context = Contexts.GetOrAdd(_passage.Part + _passage.Id, id => new Lazy<VariantContext>(() =>
                {
                    System.Xml.XmlElement paragraph;
                    var path = _pipeline.PathOf(_passage);
                    _pipeline.Topic(_passage, out paragraph);
                    return new VariantContext
                    {
                        Paragraph = paragraph, Spelling = _spelling, Glossary = Glossary(path),
                        Judge = new CorrectionContext(Glossary(path), "", false, _spelling, "en-US") { InProject = ProjectVocabulary.ElsewhereThan(path) }
                    };
                })).Value;
                var answer = _vote.Complete(new LlmRequest { Model = Model, MaxTokens = _template.MaxTokens, Effort = _template.Effort }, context);
                var made = _seen.GetOrAdd(_passage.Part + _passage.Id + (_proofs == null ? "" : string.Join("+", _proofs.ToArray())) + "\n" + answer.Text, k =>
                    _pipeline.Run(_passage, new RecordedClient(new Recording(Path.Combine(Path.GetTempPath(), "vote-unused")), null, _wire), new Fixed(answer, _proofs), _spelling));
                return new Outcome
                {
                    Passage = _passage, Proposed = made.Proposed, Corrections = made.Corrections, Offered = made.Offered, FixedProposed = made.FixedProposed,
                    FixedCorrections = made.FixedCorrections, FixedOffered = made.FixedOffered, Rows = made.Rows, Held = made.Held, Error = made.Error
                };
            }
        }

        private sealed class Fixed : Variant
        {
            private readonly LlmResponse _answer;
            private readonly HashSet<string> _proofs;
            public Fixed(LlmResponse answer, HashSet<string> proofs) { _answer = answer; _proofs = proofs; }
            public override HashSet<string> Proofs { get { return _proofs; } }
            public override LlmResponse Complete(LlmRequest request, VariantContext context) { return _answer; }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<VariantContext>> Contexts = new System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<VariantContext>>();
        private static LlmRequest _template;
        private static StyleEngine _style;
        private static readonly Dictionary<string, List<string>> Terms = new Dictionary<string, List<string>>();

        private static List<string> Glossary(string path)
        {
            lock (Terms)
            {
                List<string> g;
                if (!Terms.TryGetValue(path, out g)) Terms[path] = g = _style.Glossary(path).SelectMany(x => new[] { x.Term, x.Abbr }).Where(t => !string.IsNullOrEmpty(t)).ToList();
                return g;
            }
        }

        private sealed class Scored
        {
            public List<Outcome> Outcomes;
            public List<List<VoteVariant.Voted>> Votes;
            public double UsdPerTopic;
            public int MedianMs, P90Ms;
        }

        private static int Score(GrammarBench.Options o, List<Passage> passages, string file, Func<Member, Recording> recording,
            RecordedSpelling spelling, ILlmClient wire, int runs, bool kinds)
        {
            var pipeline = new Pipeline(o.Repo, Model, null);
            var capture = new Capture();
            pipeline.Run(passages[0], new RecordedClient(new Recording(Path.Combine(Path.GetTempPath(), "vote-unused")), null, wire), capture, spelling);
            _template = capture.Request;
            _style = new StyleEngine(new[] { Path.Combine(o.Repo, "styleguide") }, Path.Combine(o.Repo, "styleguide"));
            var cells = File.ReadAllLines(file).Where(l => l.Trim().Length > 0 && !l.StartsWith("#")).Select(l => l.Split('|')).ToList();
            var memo = new System.Collections.Concurrent.ConcurrentDictionary<string, Outcome>(StringComparer.Ordinal);
            var parts = passages.Select(p => p.Part).Distinct().OrderBy(x => x).ToList();
            Console.WriteLine("cell | part | sort | harmStable | offeredFix | changeAllFix | unasked | harmful | CAharm(n) | clean | CAalone | rows | CAclasses | usd/topic | ms50 | ms90");
            foreach (var cell in cells)
            {
                var name = cell[0];
                var needs = cell[2].Split('/').Select(int.Parse).ToArray();
                var gate = cell.Length > 3 && cell[3].Length > 0 ? int.Parse(cell[3]) : 0;
                // Variant parts the runner is to apply to the voted answer: the evidence a correction needs.
                var proofs = cell.Length > 4 ? new HashSet<string>(cell[4].Split('+')) : null;
                var all = new List<Scored>();
                for (var run = 0; run < runs; run++)
                {
                    var members = Members(new[] { cell[1] });
                    foreach (var m in members) m.Sample += 10 * run;
                    var outcomes = new Outcome[passages.Count];
                    var votes = new List<VoteVariant.Voted>[passages.Count];
                    var ms = new int[passages.Count];
                    var usd = new double[passages.Count];
                    var calls = new int[passages.Count];
                    Parallel.For(0, passages.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
                    {
                        var clients = members.Select(m => Tuple.Create(m.Prompt, new RecordedClient(recording(m), null, wire) { Name = m.Name })).ToList();
                        var variant = new Memo(new VoteVariant(clients, needs[0], needs[needs.Length - 1], gate) { Passage = passages[i].Part + passages[i].Id }, passages[i], pipeline, spelling, wire, memo, proofs);
                        // A busy computer can run a pattern out of its time, which says nothing about the passage.
                        for (var attempt = 0; ; attempt++)
                        {
                            try { outcomes[i] = variant.Run(); break; }
                            catch (RegexMatchTimeoutException) when (attempt < 20) { Thread.Sleep(200); }
                            foreach (var c in clients) c.Item2.Calls.Clear();
                            variant.Kept.Clear();
                        }
                        votes[i] = variant.Kept;
                        foreach (var reply in clients.SelectMany(c => c.Item2.Calls))
                        {
                            bool priced;
                            usd[i] += Usage.Usd(Model, reply.Response(), out priced);
                            calls[i]++;
                            ms[i] = Math.Max(ms[i], reply.Ms);
                        }
                        outcomes[i].Calls = clients.SelectMany(c => c.Item2.Calls).ToList();
                        outcomes[i].Usd = usd[i];
                    });
                    var missing = outcomes.Count(x => x.Error != null);
                    if (missing > 0) throw new InvalidOperationException(name + ": " + missing + " passages have no answer. Collect them first.");
                    var sorted = ms.OrderBy(x => x).ToList();
                    all.Add(new Scored
                    {
                        Outcomes = outcomes.ToList(), Votes = votes.ToList(), UsdPerTopic = 20 * usd.Average(),
                        MedianMs = sorted[sorted.Count / 2], P90Ms = sorted[sorted.Count * 9 / 10]
                    });
                }
                var n = Members(new[] { cell[1] }).Count;
                if (kinds) PrintKinds(name, all, parts);
                if (name.StartsWith("dump")) Dump(Path.Combine(o.Repo, "bench-out", name + ".jsonl"), all[0]);
                var policies = new List<Tuple<string, bool, int>> { Tuple.Create("guard", true, 0) };
                if (n > 1)
                {
                    policies.Add(Tuple.Create("agree" + n, false, n));
                    policies.Add(Tuple.Create("both" + n, true, n));
                    if (n > 2) policies.Add(Tuple.Create("both" + (n - 1), true, n - 1));
                    policies.Add(Tuple.Create("free" + n, true, -n));
                    policies.Add(Tuple.Create("ins" + n, true, -100 - n));
                    if (n > 4) policies.Add(Tuple.Create("both" + (n - 2), true, n - 2));
                }
                foreach (var part in parts)
                    foreach (var policy in policies)
                    {
                        var harms = new List<string>();
                        var rows = all.Select(s => Sorted(s, part, policy.Item2, policy.Item3, spelling, harms)).ToList();
                        Func<string, string> f = path =>
                        {
                            var v = rows.Select(r => (double)r.SelectToken(path)).ToList();
                            return Math.Round(v.Average(), 1) + (v.Count > 1 ? " [" + v.Min() + "-" + v.Max() + "]" : "");
                        };
                        Func<Func<JObject, double>, string> g = pick =>
                        {
                            var v = rows.Select(pick).ToList();
                            return Math.Round(v.Average(), 1) + (v.Count > 1 ? " [" + Math.Round(v.Min(), 1) + "-" + Math.Round(v.Max(), 1) + "]" : "");
                        };
                        var harmed = harms.GroupBy(h => h).GroupBy(h => h.Count()).ToDictionary(h => h.Key, h => h.Count());
                        var stable = string.Join("/", Enumerable.Range(0, runs).Select(k => (harmed.ContainsKey(runs - k) ? harmed[runs - k] : 0).ToString()).ToArray());
                        Console.WriteLine(string.Join(" | ", name, part, policy.Item1, "harmedPassagesInAll/fewer=" + stable, f("recallOffered"), f("recallChangeAll"), f("proposed.unaskedPer100"),
                            f("proposed.harmfulPer100"), g(r => 100.0 * (double)r["changeAll"]["harmfulCount"] / (double)r["passages"]) + " (" + f("changeAll.harmfulCount") + ")",
                            g(r => 100.0 * (double)r["cleanUntouched"] / (double)r["cleanPassages"]), f("changeAllAlone"), f("rowsPerPassage"),
                            string.Join(" ", rows.SelectMany(r => ((JObject)r["changeAll"]["harmful"]).Properties()).GroupBy(p => p.Name).Select(q => q.Key + ":" + Math.Round(q.Sum(p => (double)p.Value) / rows.Count, 1)).ToArray()),
                            Math.Round(all.Average(s => s.UsdPerTopic), 4).ToString(), ((int)all.Average(s => s.MedianMs)).ToString(), ((int)all.Average(s => s.P90Ms)).ToString()));
                    }
            }
            return 0;
        }

        private static void PrintKinds(string name, List<Scored> all, List<string> parts)
        {
            foreach (var part in parts)
            {
                var summaries = all.Select(s => Report.Summarize(s.Outcomes.Where(x => x.Passage.Part == part).ToList(), Model, "vote")).ToList();
                Console.WriteLine(name + " " + part + " by kind: " + string.Join(", ", ((JObject)summaries[0]["byKind"]).Properties().Select(k =>
                    k.Name + " " + Math.Round(summaries.Average(s => (double)s["byKind"][k.Name]["offered"]), 1) + "/" + k.Value["planted"]).ToArray()));
            }
        }

        // Each development change with its votes, for seeing what agreement separates. The test part is never written.
        private static void Dump(string file, Scored s)
        {
            var lines = new List<string>();
            for (var i = 0; i < s.Outcomes.Count; i++)
            {
                var x = s.Outcomes[i];
                if (x.Passage.Part != "dev") continue;
                foreach (var c in x.Offered)
                {
                    var near = s.Votes[i].Where(v => v.Start <= c.End && v.End >= c.Start).ToList();
                    lines.Add(new JObject
                    {
                        ["id"] = x.Passage.Id, ["was"] = x.Passage.Input.Substring(c.Start, c.End - c.Start), ["now"] = c.Text, ["class"] = c.Class,
                        ["votes"] = near.Count == 0 ? -1 : near.Min(v => v.Votes), ["held"] = !x.Corrections.Any(k => k.Key == c.Key),
                        ["at"] = x.Passage.Input.Substring(Math.Max(0, c.Start - 40), Math.Min(c.Start, 40)), ["after"] = x.Passage.Input.Substring(c.End, Math.Min(40, x.Passage.Input.Length - c.End))
                    }.ToString(Newtonsoft.Json.Formatting.None));
                }
            }
            File.WriteAllLines(file, lines.ToArray());
        }

        private static bool Unanimous(List<VoteVariant.Voted> votes, Change c, int need)
        {
            var near = votes.Where(v => v.Start <= c.End && v.End >= c.Start).ToList();
            return near.Count > 0 && near.All(v => v.Votes >= need);
        }

        private static readonly Regex Weight = new Regex(@"\d|\b(?:must|shall|should|may|might|can|could|will|would|not|no|never|nor|none|neither|without|cannot|one|two|three|four|five|once|twice|all|any|only)\b|n['’]t\b", RegexOptions.IgnoreCase);

        // What no number of answers may free: a change to a number, a modal or a negation, and a word that stops being plural.
        internal static bool Weighty(string text, Change c)
        {
            int from = c.Start, to = c.End;
            while (from > 0 && (char.IsLetterOrDigit(text[from - 1]) || text[from - 1] == '\'' || text[from - 1] == '’')) from--;
            while (to < text.Length && (char.IsLetterOrDigit(text[to]) || text[to] == '\'' || text[to] == '’')) to++;
            var was = text.Substring(from, to - from);
            var now = text.Substring(from, c.Start - from) + c.Text + text.Substring(c.End, to - c.End);
            Func<string, string> weights = s => string.Join(" ", Weight.Matches(s).Cast<Match>().Select(m => m.Value.ToLowerInvariant()).ToArray());
            if (weights(was) != weights(now)) return true;
            var after = new HashSet<string>(Regex.Split(now.ToLowerInvariant(), @"[^\p{L}'’]+"));
            return Regex.Split(was.ToLowerInvariant(), @"[^\p{L}'’]+").Any(w => w.Length > 2 && w.EndsWith("s") && after.Contains(w.Substring(0, w.Length - 1)));
        }

        // Only puts something in (a mark or a little word), or mends a word the dictionary doesn't know.
        private static bool Adds(string text, Change c, RecordedSpelling spelling)
        {
            var was = text.Substring(c.Start, c.End - c.Start);
            if (was.Length == 0) return Regex.IsMatch(c.Text, @"^\s*([.,;:?]|a|an|the|to|of|is|are|and|as|be)?\s*$", RegexOptions.IgnoreCase);
            int from = c.Start, to = c.End;
            while (from > 0 && char.IsLetter(text[from - 1])) from--;
            while (to < text.Length && char.IsLetter(text[to])) to++;
            var word = text.Substring(from, to - from);
            return Regex.IsMatch(word, @"^\p{L}+$") && spelling.IsWord(word, "en-US") == false;
        }

        private static readonly Regex SentenceEnd = new Regex(@"[.!?][""”)]?\s+(?=[""“(]?\p{Lu})");

        // The outcomes with Change All re-sorted: the guard's corrections, or everything offered, that enough answers made.
        private static JObject Sorted(Scored s, string part, bool guard, int need, RecordedSpelling spelling, List<string> harms)
        {
            var list = new List<Outcome>();
            for (var i = 0; i < s.Outcomes.Count; i++)
            {
                var x = s.Outcomes[i];
                if (x.Passage.Part != part) continue;
                if (need == 0)
                {
                    if (x.Corrections.Any(c => c.Harm)) harms.Add(x.Passage.Id);
                    list.Add(x); continue;
                }
                var votes = s.Votes[i];
                Func<Change, bool> enough = c => votes.Where(v => v.Start <= c.End && v.End >= c.Start).All(v => v.Votes >= need);
                var y = new Outcome
                {
                    Passage = x.Passage, Proposed = x.Proposed, Offered = x.Offered, Held = x.Held, Calls = x.Calls, Usd = x.Usd,
                    FixedProposed = x.FixedProposed, FixedOffered = x.FixedOffered,
                    Corrections = (need < 0
                            // The guard's corrections, and what it held that nearly every answer made and that leaves the meaning alone.
                            ? x.Offered.Where(c => x.Corrections.Any(k => k.Key == c.Key) ||
                                Unanimous(votes, c, -need % 100) && !Weighty(x.Passage.Input, c) && (need > -100 || Adds(x.Passage.Input, c, spelling)))
                            : (guard ? x.Corrections : x.Offered).Where(enough))
                        .Select(c => new Change { Start = c.Start, End = c.End, Text = c.Text }).ToList()
                };
                y.FixedCorrections = ChangeScore.Score(x.Passage, y.Corrections);
                if (y.Corrections.Any(c => c.Harm)) harms.Add(x.Passage.Id);
                var ends = SentenceEnd.Matches(x.Passage.Input).Cast<Match>().Select(m => m.Index).ToList();
                y.Rows = x.Offered.Where(c => !y.Corrections.Any(k => k.Start == c.Start && k.End == c.End)).Select(c => ends.Count(e => e < c.Start)).Distinct().Count();
                list.Add(y);
            }
            return Report.Summarize(list, Model, "vote");
        }
    }
}

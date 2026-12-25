using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FlareAI.Core.Llm;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Labeler
{
    /// <summary>One judge: its folder letter, model and client (null on a dry run).</summary>
    public sealed class Judge
    {
        public string Letter, Model;
        public ILlmClient Client;
    }

    public sealed class JudgeOptions
    {
        public bool Execute;
        public double MaxCostUsd;
        public int BatchSize = 18;
        public int Parallel = 4;
        public int MaxTokens = 12000;
        public string Effort = "medium";
        /// <summary>Removed from every message this run returns. The gateway key.</summary>
        public string Secret;
    }

    public sealed class JudgeSummary
    {
        public int Items, Reused, ToSend, Calls, Answered, Unanswered;
        public double SpentUsd;
        /// <summary>Part of <see cref="SpentUsd"/> assumed for failed calls that may have been billed (their worst case).</summary>
        public double AssumedUsd;
        public double EstimatedUsd;
        public bool Stopped;
        public List<string> Messages = new List<string>();
        public Dictionary<string, long> InputTokens = new Dictionary<string, long>(), OutputTokens = new Dictionary<string, long>();
        public Dictionary<string, double> UsdByModel = new Dictionary<string, double>();
    }

    /// <summary>Stored answers: <c>&lt;project&gt;/judgments/&lt;a|b&gt;/&lt;model&gt;-&lt;batch&gt;.json</c>, found again by item hash and model.</summary>
    public sealed class JudgmentStore
    {
        private readonly Dictionary<string, string> _roots;
        private readonly Dictionary<string, Judgment> _answers = new Dictionary<string, Judgment>(StringComparer.Ordinal);
        private readonly Dictionary<string, long[]> _outputs = new Dictionary<string, long[]>(StringComparer.Ordinal);   // model: output tokens, answers
        private readonly object _gate = new object();

        /// <param name="roots">Project name to project folder.</param>
        public JudgmentStore(Dictionary<string, string> roots)
        {
            _roots = roots;
            foreach (var p in roots)
                foreach (var letter in new[] { "a", "b" })
                {
                    string dir = Path.Combine(p.Value, "judgments", letter);
                    if (!Directory.Exists(dir)) continue;
                    foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
                    {
                        var o = JObject.Parse(File.ReadAllText(file, Encoding.UTF8));
                        string model = (string)o["model"];
                        var answers = (JArray)o["answers"];
                        foreach (var a in answers)
                            _answers[Key(p.Key, letter, model, (string)a["item"])] = new Judgment { Verdict = (string)a["verdict"], Category = (string)a["category"], Reason = (string)a["reason"] };
                        Count(model, (long?)o.SelectToken("usage.output") ?? 0, answers.Count);
                    }
                }
        }

        private static string Key(string project, string letter, string model, string item) { return project + "|" + letter + "|" + model + "|" + item; }

        private void Count(string model, long output, int answers)
        {
            long[] t;
            if (!_outputs.TryGetValue(model, out t)) _outputs[model] = t = new long[2];
            t[0] += output; t[1] += answers;
        }

        /// <summary>Measured output tokens (reasoning included) per answered item of a model, or null before its first answer.</summary>
        public double? OutputPerItem(string model)
        {
            long[] t;
            return _outputs.TryGetValue(model, out t) && t[1] > 0 ? t[0] / (double)t[1] : (double?)null;
        }

        public Judgment Get(Judge judge, JudgeItem item)
        {
            Judgment j;
            lock (_gate) return _answers.TryGetValue(Key(item.Finding.Project, judge.Letter, judge.Model, item.Hash), out j) ? j : null;
        }

        public void Save(Judge judge, IList<JudgeItem> batch, Dictionary<int, Judgment> answers, LlmResponse response, double usd)
        {
            if (answers.Count == 0) return;
            var list = new JArray();
            foreach (var kv in answers.OrderBy(a => a.Key))
            {
                var item = batch[kv.Key - 1];
                var f = item.Finding;
                list.Add(new JObject
                {
                    ["item"] = item.Hash, ["rule"] = f.Rule, ["file"] = f.File, ["block"] = f.Block, ["start"] = f.Start, ["end"] = f.End,
                    ["verdict"] = kv.Value.Verdict, ["category"] = kv.Value.Category, ["reason"] = kv.Value.Reason
                });
            }
            var record = new JObject
            {
                ["judge"] = judge.Letter, ["model"] = judge.Model,
                ["usage"] = new JObject { ["input"] = response.InputTokens, ["output"] = response.OutputTokens, ["usd"] = Math.Round(usd, 6) },
                ["answers"] = list
            };
            string project = batch[0].Finding.Project;
            string dir = Path.Combine(_roots[project], "judgments", judge.Letter);
            string name = Safe(judge.Model) + "-" + LabelPlan.Sha(string.Join(",", batch.Select(i => i.Hash).ToArray())) + ".json";
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, name), record.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
            lock (_gate)
            {
                foreach (var kv in answers) _answers[Key(project, judge.Letter, judge.Model, batch[kv.Key - 1].Hash)] = kv.Value;
                Count(judge.Model, response.OutputTokens, answers.Count);
            }
        }

        private static string Safe(string s) { return new string(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray()); }
    }

    /// <summary>
    /// Sends the items each judge has no stored answer for, in batches of one project each. Before a call is sent, its worst case
    /// (the input with a margin and the full output ceiling) is reserved; a call that would pass the cap with the spend so far and
    /// the calls in flight is not sent. Both judges go batch by batch, so a stopped run leaves them about level.
    /// </summary>
    public static class JudgeRunner
    {
        /// <summary>Output tokens per item assumed before any answer is stored (reasoning included).</summary>
        public const double DefaultOutputPerItem = 150;

        public static double Price(string model, long input, long output)
        {
            bool priced;
            double usd = LabelPlan.Cost(PriceName(model), new LlmResponse { InputTokens = (int)input, OutputTokens = (int)output }, out priced);
            if (!priced) throw new InvalidOperationException("No list price for " + model + " (FlareAI.Core Usage), so a cost cap cannot be kept.");
            return usd;
        }

        private static string PriceName(string model) { int slash = model.IndexOf('/'); return slash < 0 ? model : model.Substring(slash + 1); }

        private sealed class Call { public Judge Judge; public List<JudgeItem> Batch; public string User; public long Input; }

        public static JudgeSummary Run(IList<JudgeItem> items, IList<Judge> judges, JudgmentStore store, JudgeOptions opt)
        {
            if (opt.BatchSize < 1) throw new ArgumentException("--batch must be at least 1.");
            var sum = new JudgeSummary { Items = items.Count };
            var unique = items.GroupBy(i => i.Finding.Project + "|" + i.Hash).Select(g => g.First())
                              .OrderBy(i => i.Finding.Project, StringComparer.Ordinal).ThenBy(i => i.Hash, StringComparer.Ordinal).ToList();
            int schema = LabelPlan.Tokens(JudgePrompt.Schema().ToString(Formatting.None).Length);
            var calls = new List<KeyValuePair<int, Call>>();
            for (int j = 0; j < judges.Count; j++)
            {
                var judge = judges[j];
                var pending = unique.Where(i => store.Get(judge, i) == null).ToList();
                sum.Reused += unique.Count - pending.Count;
                sum.ToSend += pending.Count;
                double perItem = store.OutputPerItem(judge.Model) ?? DefaultOutputPerItem;
                int n = 0;
                foreach (var project in pending.GroupBy(i => i.Finding.Project))
                {
                    var list = project.ToList();
                    for (int at = 0; at < list.Count; at += opt.BatchSize)
                    {
                        var batch = list.Skip(at).Take(opt.BatchSize).ToList();
                        string user = JudgePrompt.User(batch);
                        var call = new Call { Judge = judge, Batch = batch, User = user, Input = LabelPlan.Tokens(JudgePrompt.System.Length + user.Length) + schema };
                        sum.EstimatedUsd += Price(judge.Model, call.Input, (long)(perItem * batch.Count));
                        calls.Add(new KeyValuePair<int, Call>(n++ * judges.Count + j, call));
                    }
                }
            }
            if (!opt.Execute) return sum;
            if (opt.MaxCostUsd <= 0) throw new InvalidOperationException("Running needs --max-cost <usd> greater than 0.");

            var queue = new Queue<Call>(calls.OrderBy(c => c.Key).Select(c => c.Value));
            var gate = new object();
            double inFlight = 0;
            ThreadStart work = () =>
            {
                while (true)
                {
                    Call call; double worst;
                    lock (gate)
                    {
                        if (sum.Stopped || queue.Count == 0) return;
                        call = queue.Peek();
                        // the character estimate can run low: 30% margin on the input
                        worst = Price(call.Judge.Model, (long)(call.Input * 1.3), opt.MaxTokens);
                        if (sum.SpentUsd + inFlight + worst > opt.MaxCostUsd)
                        {
                            if (inFlight > 0) { Monitor.Wait(gate); continue; }   // a call in flight may come in under its worst case
                            sum.Stopped = true;
                            sum.Messages.Add("Stopped by the cap: spent $" + Money(sum.SpentUsd) + ", the next call could cost $" + Money(worst) + ", cap $" + Money(opt.MaxCostUsd) + ".");
                            return;
                        }
                        queue.Dequeue();
                        inFlight += worst;
                    }
                    Send(call, store, opt, sum, gate, worst);
                    lock (gate) { inFlight -= worst; Monitor.PulseAll(gate); }
                }
            };
            var threads = Enumerable.Range(0, Math.Max(1, opt.Parallel)).Select(_ => new Thread(work) { IsBackground = true }).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());
            return sum;
        }

        private static void Send(Call call, JudgmentStore store, JudgeOptions opt, JudgeSummary sum, object gate, double worst)
        {
            var model = call.Judge.Model;
            try
            {
                var response = call.Judge.Client.Complete(new LlmRequest
                {
                    Task = "judge", Model = model, System = JudgePrompt.System, User = call.User, Schema = JudgePrompt.Schema(), MaxTokens = opt.MaxTokens, Effort = opt.Effort
                });
                // Price the whole response: a cached prompt's tokens are reported apart from the input, and they still cost money.
                bool priced;
                double usd = LabelPlan.Cost(PriceName(model), response, out priced);
                if (!priced) throw new InvalidOperationException("No list price for " + model + " (FlareAI.Core Usage), so a cost cap cannot be kept.");
                var answers = JudgePrompt.Parse(response.Json ?? JObject.Parse(response.Text), call.Batch.Count);
                lock (gate)
                {
                    sum.Calls++;
                    sum.SpentUsd += usd;
                    sum.Answered += answers.Count;
                    sum.Unanswered += call.Batch.Count - answers.Count;
                    Add(sum.InputTokens, model, response.InputTokens);
                    Add(sum.OutputTokens, model, response.OutputTokens);
                    double had; sum.UsdByModel.TryGetValue(model, out had); sum.UsdByModel[model] = had + usd;
                }
                store.Save(call.Judge, call.Batch, answers, response, usd);
            }
            catch (Exception ex)
            {
                var llm = ex as LlmException;
                // a key, budget or allow-list refusal is not billed; anything else may be
                bool billed = llm == null || llm.Failure != LlmFailure.Auth && llm.Failure != LlmFailure.ModelDenied && llm.Failure != LlmFailure.Budget;
                // an answer that was cut off, refused or malformed concerns one batch; any other failure would repeat
                bool batchOnly = llm != null && (llm.Failure == LlmFailure.Truncated || llm.Failure == LlmFailure.Refusal || llm.Failure == LlmFailure.Contract);
                lock (gate)
                {
                    if (billed) { sum.SpentUsd += worst; sum.AssumedUsd += worst; }
                    sum.Unanswered += call.Batch.Count;
                    sum.Messages.Add(Scrub("judge " + call.Judge.Letter + " (" + model + "): " + (llm != null ? llm.Failure.ToString() : ex.GetType().Name) + ": " + ex.Message
                                           + (ex.InnerException != null ? " (" + ex.InnerException.Message + ")" : ""), opt.Secret));
                    if (!batchOnly) sum.Stopped = true;
                }
            }
        }

        public static string Scrub(string text, string secret)
        {
            return string.IsNullOrEmpty(secret) || text == null ? text : text.Replace(secret, "[key]");
        }

        private static void Add(Dictionary<string, long> d, string k, long v) { long had; d.TryGetValue(k, out had); d[k] = had + v; }

        private static string Money(double v) { return v.ToString("0.00", CultureInfo.InvariantCulture); }
    }
}

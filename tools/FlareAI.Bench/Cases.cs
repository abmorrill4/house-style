using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FlareAI.Bench.Grammar;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench
{
    /// <summary>One entry of a case file, tests/cases/&lt;layer&gt;/&lt;page&gt;.json: what one rule must and must not do.</summary>
    internal sealed class Case
    {
        [JsonProperty("id")] public string Id;
        /// <summary>A hash of the rule as it was when it was last attacked.</summary>
        [JsonProperty("definition")] public string Definition = "";
        /// <summary>A sentence with the error, and the same sentence corrected.</summary>
        [JsonProperty("fires")] public List<string[]> Fires = new List<string[]>();
        /// <summary>Correct sentences. A string, or {"text": ..., "fragment": true} for a heading, label or cell.</summary>
        [JsonProperty("silent")] public List<JToken> Silent = new List<JToken>();
        [JsonProperty("attack")] public Attack Attack;
    }

    /// <summary>The last attack: who wrote the sentences, who confirmed them correct, the prompt's hash and how many were asked for.</summary>
    internal sealed class Attack
    {
        [JsonProperty("model")] public string Model;
        [JsonProperty("checkedBy")] public string CheckedBy;
        [JsonProperty("prompt")] public string Prompt;
        [JsonProperty("tried")] public int Tried;
    }

    internal struct Sentence
    {
        public string Text;
        public bool Fragment;

        public static Sentence Of(JToken t)
        {
            return t.Type == JTokenType.String ? new Sentence { Text = (string)t } : new Sentence { Text = (string)t["text"], Fragment = (bool?)t["fragment"] == true };
        }
    }

    /// <summary>One exception written into a check: what to switch off to see that it matters.</summary>
    internal sealed class CheckException
    {
        public string Name;
        public Func<Regex, Regex> Instead;
        public string Without;
    }

    /// <summary>
    /// The case files of the no-AI grammar checks, what the build asks of them (QualityTests) and the attack that writes their
    /// silent sentences.
    ///
    ///   FlareAI.Bench cases [repo] [--record]                  print what the case files lack; --record asks the spell checker
    ///   FlareAI.Bench attack &lt;check|all|stale&gt; [repo]         ask one model for correct sentences likely to trip a check, and
    ///                                                          a second one whether they are correct
    /// </summary>
    internal static class Cases
    {
        public const int Fires = 2, Silent = 5, Near = 3;
        private static readonly string[] Glossary = { "macOS", "Linux" };

        public static string Folder(string repo) { return Path.Combine(repo, "tests", "cases"); }

        public static IEnumerable<string> Files(string repo) { return Directory.GetFiles(Path.Combine(Folder(repo), "grammar"), "*.json").OrderBy(f => f, StringComparer.Ordinal); }

        public static List<Case> Read(string file) { return JsonConvert.DeserializeObject<List<Case>>(File.ReadAllText(file, Encoding.UTF8)); }

        public static void Write(string file, List<Case> cases)
        {
            Func<object, string> one = o => JsonConvert.SerializeObject(o, Formatting.None);
            var b = new StringBuilder("[\n");
            for (var i = 0; i < cases.Count; i++)
            {
                var c = cases[i];
                b.Append("{\"id\": ").Append(one(c.Id)).Append(",\n \"definition\": ").Append(one(c.Definition));
                Action<string, IEnumerable<object>> list = (name, items) =>
                {
                    var lines = items.Select(one).ToList();
                    b.Append(",\n \"").Append(name).Append("\": [").Append(lines.Count == 0 ? "" : "\n  " + string.Join(",\n  ", lines.ToArray())).Append("]");
                };
                list("fires", c.Fires.Cast<object>());
                list("silent", c.Silent.Cast<object>());
                if (c.Attack != null) b.Append(",\n \"attack\": ").Append(one(c.Attack));
                b.Append(i + 1 < cases.Count ? "},\n" : "}\n");
            }
            File.WriteAllText(file, b.Append("]\n").ToString(), new UTF8Encoding(false));
        }

        public static List<GrammarFinding> Findings(Sentence s, ISpelling spelling, CheckException off = null)
        {
            return GrammarCheck.Of(s.Text, new GrammarContext
            {
                Language = "en-US",
                IsParagraph = !s.Fragment,
                Spelling = spelling,
                AsNamed = GrammarCheck.Names(Glossary),
                AsWritten = GrammarCheck.Forms(s.Text, Glossary),
                Instead = off == null ? null : off.Instead,
                Without = off == null ? null : off.Without
            });
        }

        private static string Said(string text, IEnumerable<GrammarFinding> found)
        {
            return string.Join(", ", found.Select(f => f.RuleId + " '" + text.Substring(f.Start, f.Length) + "' to '" + f.Replacement + "'").ToArray());
        }

        /// <summary>Every way the case files fall short. Empty is a pass.</summary>
        public static List<string> Problems(string repo, RecordedSpelling spelling)
        {
            var problems = new List<string>();
            var cases = Files(repo).SelectMany(Read).ToList();
            var rules = GrammarCheck.Examples.Select(e => e.Rule).ToList();
            foreach (var missing in rules.Except(cases.Select(c => c.Id))) problems.Add(missing + " has no case file");
            foreach (var unknown in cases.Select(c => c.Id).Except(rules)) problems.Add(unknown + " is not a check");
            foreach (var twice in cases.GroupBy(c => c.Id).Where(g => g.Count() > 1)) problems.Add(twice.Key + " is listed twice");
            var exceptions = Exceptions().ToList();
            foreach (var c in cases.Where(c => rules.Contains(c.Id)))
            {
                if (c.Fires.Count < Fires) problems.Add(c.Id + " has " + c.Fires.Count + " sentences it must fire on; " + Fires + " are needed");
                foreach (var pair in c.Fires)
                {
                    var found = Findings(new Sentence { Text = pair[0] }, spelling);
                    var now = found.Where(f => f.RuleId == c.Id).OrderByDescending(f => f.Start)
                        .Aggregate(pair[0], (t, f) => t.Remove(f.Start, f.Length).Insert(f.Start, f.Replacement));
                    if (now != pair[1]) problems.Add(c.Id + ": \"" + pair[0] + "\" became \"" + now + "\", not \"" + pair[1] + "\" (" + Said(pair[0], found) + ")");
                }
                // A correct sentence is correct for every check.
                foreach (var s in c.Silent.Select(Sentence.Of))
                {
                    var found = Findings(s, spelling);
                    if (found.Count > 0) problems.Add(c.Id + ": correct text \"" + s.Text + "\" drew " + Said(s.Text, found));
                }
                if (c.Silent.Count < Silent) problems.Add(c.Id + " has " + c.Silent.Count + " silent sentences; " + Silent + " are needed");
                var near = NearMisses(c, exceptions, spelling);
                if (near < Near) problems.Add(c.Id + " has " + near + " near misses among its silent sentences; " + Near + " are needed");
                var definition = Definition(repo, c.Id);
                if (c.Attack == null) problems.Add(c.Id + " has not been attacked. Run: FlareAI.Bench attack " + c.Id);
                else if (c.Definition != definition) problems.Add(c.Id + " changed since it was attacked. Run: FlareAI.Bench attack " + c.Id);
                else if (c.Attack.Tried < 20 || c.Attack.Model == c.Attack.CheckedBy || Vendor(c.Attack.Model) == Vendor(c.Attack.CheckedBy))
                    problems.Add(c.Id + ": an attack is 20 sentences, confirmed by another vendor's model");
            }
            var sentences = cases.SelectMany(c => c.Fires.Select(p => new Sentence { Text = p[0] }).Concat(c.Silent.Select(Sentence.Of))).ToList();
            var as_is = sentences.Select(s => Said(s.Text, Findings(s, spelling))).ToList();
            foreach (var exception in exceptions)
                if (!sentences.Where((s, i) => Said(s.Text, Findings(s, spelling, exception)) != as_is[i]).Any())
                    problems.Add("No case changes without the exception " + exception.Name);
            if (spelling.Missing > 0) problems.Add(spelling.Missing + " spelling question(s) with no recorded answer. Run: FlareAI.Bench cases --record");
            return problems;
        }

        private static string Vendor(string model) { return (model ?? "").Split('/')[0]; }

        /// <summary>
        /// The silent sentences that come close: they hold what the check changes in its own examples, or the check fires on them
        /// once an exception is taken out.
        /// </summary>
        internal static int NearMisses(Case c, IList<CheckException> exceptions, ISpelling spelling)
        {
            var triggers = new HashSet<string>(c.Fires.SelectMany(p => Triggers(p[0], p[1])), StringComparer.OrdinalIgnoreCase);
            var doubled = c.Fires.Count > 0 && c.Fires.All(p => Repeated.IsMatch(p[0]) && !Repeated.IsMatch(p[1]));
            return c.Silent.Select(Sentence.Of).Count(s => (doubled ? Repeated.IsMatch(s.Text) : Tokens(s.Text).Any(triggers.Contains))
                                                          || exceptions.Any(x => Findings(s, spelling, x).Any(f => f.RuleId == c.Id)));
        }

        private static readonly Regex Repeated = new Regex(@"\b(\p{L}+)\s+\1\b", RegexOptions.IgnoreCase);
        private static readonly HashSet<string> Everywhere = new HashSet<string>("a an the to of is are and or in on it . ".Split(' '), StringComparer.OrdinalIgnoreCase);

        private static List<string> Tokens(string text)
        {
            return Regex.Matches(text, @"[\p{L}\p{N}'’]+|[^\s\p{L}\p{N}]").Cast<Match>().Select(m => m.Value).ToList();
        }

        /// <summary>The words a correction touches; where it touches only common words, a mark or a space, what stands beside it.</summary>
        internal static IEnumerable<string> Triggers(string bad, string good)
        {
            var a = Tokens(bad);
            var b = Tokens(good);
            int head = 0, tail = 0;
            while (head < a.Count && head < b.Count && a[head] == b[head]) head++;
            while (tail < a.Count - head && tail < b.Count - head && a[a.Count - 1 - tail] == b[b.Count - 1 - tail]) tail++;
            var changed = a.Skip(head).Take(a.Count - head - tail).Concat(b.Skip(head).Take(b.Count - head - tail)).Where(t => !Everywhere.Contains(t)).ToList();
            if (changed.Any(t => char.IsLetterOrDigit(t[0]))) return changed.Where(t => char.IsLetterOrDigit(t[0]));
            if (head == a.Count && head == b.Count)
            {
                // Only the spacing differs: the mark at the first place the two part.
                var at = 0;
                while (at < bad.Length && at < good.Length && bad[at] == good[at]) at++;
                return Tokens(bad.Substring(Math.Max(0, at - 1))).Where(t => !char.IsLetterOrDigit(t[0])).Take(1);
            }
            var beside = changed.ToList();
            for (var i = head - 1; i >= 0; i--)
                if (!Everywhere.Contains(a[i])) { beside.Add(a[i]); break; }
            return beside;
        }

        /// <summary>Each exception written into the checks: a negative lookaround in a pattern, and each antipattern.</summary>
        internal static IEnumerable<CheckException> Exceptions()
        {
            foreach (var field in typeof(GrammarCheck).GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                var value = field.GetValue(null);
                var patterns = new List<Regex>();
                if (value is Regex) patterns.Add((Regex)value);
                else if (value is Tuple<Regex, string>[]) patterns.AddRange(((Tuple<Regex, string>[])value).Select(t => t.Item1));
                else if (value is Tuple<string, Regex, string>[]) patterns.AddRange(((Tuple<string, Regex, string>[])value).Select(t => t.Item2));
                for (var i = 0; i < patterns.Count; i++)
                {
                    var pattern = patterns[i];
                    foreach (var group in NegativeLookarounds(pattern.ToString()))
                    {
                        var without = new Regex(pattern.ToString().Remove(group.Item1, group.Item2), pattern.Options);
                        yield return new CheckException
                        {
                            Name = field.Name + (patterns.Count > 1 ? "[" + i + "]" : "") + " " + pattern.ToString().Substring(group.Item1, group.Item2),
                            Instead = r => r == pattern ? without : null
                        };
                    }
                }
            }
            foreach (var listed in GrammarCheck.Examples)
                foreach (var antipattern in listed.Antipatterns ?? new string[0])
                    yield return new CheckException { Name = listed.Rule + " antipattern " + antipattern, Without = antipattern };
        }

        /// <summary>Where each "(?!…)" and "(?&lt;!…)" stands in a pattern, and how long it is.</summary>
        internal static IEnumerable<Tuple<int, int>> NegativeLookarounds(string pattern)
        {
            var open = new Stack<int>();
            var inClass = false;
            for (var i = 0; i < pattern.Length; i++)
            {
                var ch = pattern[i];
                if (ch == '\\') i++;
                else if (inClass) inClass = ch != ']';
                else if (ch == '[') inClass = true;
                else if (ch == '(') open.Push(i);
                else if (ch == ')')
                {
                    var from = open.Pop();
                    var head = pattern.Substring(from);
                    if (head.StartsWith("(?!", StringComparison.Ordinal) || head.StartsWith("(?<!", StringComparison.Ordinal)) yield return Tuple.Create(from, i - from + 1);
                }
            }
        }

        /// <summary>
        /// A hash of what a check is: its message, its antipatterns and the source files that name it. Comments and spacing
        /// don't count. The word lists of GrammarLexicon are data and don't count either.
        /// </summary>
        internal static string Definition(string repo, string rule)
        {
            var name = typeof(GrammarCheck).GetFields(BindingFlags.Public | BindingFlags.Static).First(f => f.IsLiteral && (string)f.GetRawConstantValue() == rule).Name;
            var listed = GrammarCheck.Examples.FirstOrDefault(e => e.Rule == rule);
            var b = new StringBuilder(GrammarCheck.Says(rule));
            foreach (var antipattern in (listed == null ? null : listed.Antipatterns) ?? new string[0]) b.Append('\n').Append(antipattern);
            foreach (var file in Directory.GetFiles(Path.Combine(repo, "src", "FlareAI.Core", "Style"), "GrammarCheck*.cs").OrderBy(f => f, StringComparer.Ordinal))
            {
                var code = Regex.Replace(File.ReadAllText(file, Encoding.UTF8), @"(?m)^\s*//.*$", "");
                // Every check is named where the ids are declared and where the messages are; neither says what it does.
                var body = Regex.Replace(code, @"public const string [^;]+;|public static string Says\(.*?default: return null;", "", RegexOptions.Singleline);
                if (Regex.IsMatch(body, @"\b" + name + @"\b")) b.Append('\n').Append(Regex.Replace(body, @"\s+", ""));
            }
            return Hash(b.ToString());
        }

        private static string Hash(string text)
        {
            using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Take(8).Select(x => x.ToString("x2")).ToArray());
        }

        public static int Run(string[] args)
        {
            var record = args.Contains("--record");
            var repo = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? ".");
            var spelling = new RecordedSpelling(Path.Combine(Folder(repo), "spelling.json"), record);
            var problems = Problems(repo, spelling);
            spelling.Save();
            foreach (var p in problems) Console.WriteLine(p);
            Console.WriteLine(problems.Count + " problem(s)");
            return problems.Count == 0 ? 0 : 1;
        }

        private const string Writer = "anthropic/claude-sonnet-5-5", Checker = "openai/gpt-6-luna";

        private const string AttackSystem = "You test a writing checker for software documentation by finding correct text that it may wrongly flag.";
        private const string AttackUser = "The checker shows the message \"{0}\" For example, it flags this sentence:\n{1}\n\n" +
            "Write 20 sentences that are entirely correct English, of the kind software documentation holds, that a check with this " +
            "message is likely to flag by mistake. Vary them widely: product names, commands, paths, UI labels, clauses that look like " +
            "the error and aren't. No sentence may have an error of any kind. One sentence each, plain text.";
        private const string CheckSystem = "You are a careful copy editor of software documentation.";
        private const string CheckUser = "For each numbered sentence, say whether it is entirely correct English with correct spelling, grammar, " +
            "punctuation and capitalization of names, as it could appear in published software documentation. Give the numbers of the " +
            "correct ones only. Be strict.\n\n{0}";

        public static int RunAttack(string[] args)
        {
            // With --count and --report the attack only measures: that many sentences a check, what fires written to the report,
            // and no case file changed.
            var rest = args.ToList();
            Func<string, string> option = name =>
            {
                var at = rest.IndexOf(name);
                if (at < 0) return null;
                var value = rest[at + 1];
                rest.RemoveRange(at, 2);
                return value;
            };
            var count = int.Parse(option("--count") ?? "20");
            var report = option("--report");
            if (count != 20 && report == null) throw new ArgumentException("--count needs --report: the case files hold attacks of 20.");
            var which = rest.Count > 0 ? rest[0] : "stale";
            var repo = Path.GetFullPath(rest.Count > 1 ? rest[1] : ".");
            var spelling = new RecordedSpelling(Path.Combine(Folder(repo), "spelling.json"), true);
            string url, key;
            GrammarBench.Key(new GrammarBench.Options().KeyConfig, out url, out key);
            var writer = new BifrostClient(url, key, Writer, 300);
            var checker = new BifrostClient(url, key, Checker, 300);
            var usd = 0.0;
            var gate = new object();
            var chosen = Files(repo).Select(f => new { File = f, Cases = Read(f) })
                .Where(f => f.Cases.Any(c => which == "all" || which == c.Id || which == "grammar:" + c.Id || which == "stale" && (c.Attack == null || c.Definition != Definition(repo, c.Id))))
                .ToList();
            var written = new Dictionary<string, List<string>>();
            var rejected = new Dictionary<string, int>();
            Parallel.ForEach(chosen.SelectMany(f => f.Cases), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
            {
                var prompt = string.Format(AttackUser, GrammarCheck.Says(c.Id), c.Fires[0][0]);
                var asked = count == 20 ? prompt : prompt.Replace("Write 20 sentences", "Write " + count + " sentences");
                var first = Ask(writer, Writer, AttackSystem, asked, "sentences", "string", ref usd, gate, count * 160);
                var sentences = first.Select(t => ((string)t).Trim()).Where(t => t.Length > 0).Distinct().ToList();
                var correct = Correct(checker, sentences, ref usd, gate);
                lock (gate)
                {
                    written[c.Id] = sentences.Where((s, i) => correct.Contains(i)).ToList();
                    rejected[c.Id] = sentences.Count - written[c.Id].Count;
                    c.Attack = new Attack { Model = Writer, CheckedBy = Checker, Prompt = Hash(AttackSystem + prompt), Tried = sentences.Count };
                    c.Definition = Definition(repo, c.Id);
                }
            });
            if (report != null)
            {
                var measured = new JArray();
                foreach (var c in chosen.SelectMany(f => f.Cases).Where(c => written.ContainsKey(c.Id)))
                {
                    var fired = new JArray(written[c.Id].Select(s => new { s, found = Findings(new Sentence { Text = s }, spelling) })
                        .Where(x => x.found.Count > 0).Select(x => (object)new JObject { ["sentence"] = x.s, ["said"] = Said(x.s, x.found) }).ToArray());
                    measured.Add(new JObject { ["check"] = c.Id, ["written"] = c.Attack.Tried, ["correct"] = written[c.Id].Count, ["fired"] = fired });
                    Console.WriteLine(c.Id + ": " + c.Attack.Tried + " written, " + written[c.Id].Count + " confirmed correct, " + fired.Count + " fired on");
                }
                File.WriteAllText(report, measured.ToString(Formatting.Indented));
                Console.WriteLine("Cost of the calls at list price: $" + usd.ToString("0.000"));
                return 0;
            }
            foreach (var f in chosen)
            {
                foreach (var c in f.Cases.Where(c => written.ContainsKey(c.Id)))
                {
                    var had = new HashSet<string>(c.Silent.Select(s => Sentence.Of(s).Text), StringComparer.Ordinal);
                    var fired = new List<string>();
                    foreach (var s in written[c.Id])
                    {
                        var found = Findings(new Sentence { Text = s }, spelling);
                        if (found.Count > 0) fired.Add("    " + s + "  ->  " + Said(s, found));
                        if (had.Add(s)) c.Silent.Add(s);
                    }
                    Console.WriteLine(c.Id + ": " + c.Attack.Tried + " written, " + written[c.Id].Count + " confirmed correct, " + rejected[c.Id] + " rejected, " + fired.Count + " fired on");
                    foreach (var line in fired) Console.WriteLine(line);
                }
                Write(f.File, f.Cases);
            }
            spelling.Save();
            Console.WriteLine("Cost of the calls at list price: $" + usd.ToString("0.000"));
            return 0;
        }

        // The places of the sentences the second model calls correct, asked in groups small enough to be read with care.
        private static HashSet<int> Correct(ILlmClient checker, IList<string> sentences, ref double usd, object gate)
        {
            var correct = new HashSet<int>();
            for (var from = 0; from < sentences.Count; from += 25)
            {
                var numbered = string.Join("\n", sentences.Skip(from).Take(25).Select((s, i) => (i + 1) + ". " + s).ToArray());
                foreach (var n in Ask(checker, Checker, CheckSystem, string.Format(CheckUser, numbered), "correct", "integer", ref usd, gate))
                    if ((int)n >= 1 && (int)n <= 25) correct.Add(from + (int)n - 1);
            }
            return correct;
        }

        /// <summary>
        /// FlareAI.Bench confirm &lt;in.jsonl&gt; &lt;out.jsonl&gt;: keeps the lines whose "sentence" the attack's second model calls
        /// correct.
        /// </summary>
        public static int RunConfirm(string[] args)
        {
            string url, key;
            GrammarBench.Key(new GrammarBench.Options().KeyConfig, out url, out key);
            var checker = new BifrostClient(url, key, Checker, 300);
            var lines = File.ReadAllLines(args[0], Encoding.UTF8).Where(l => l.Trim().Length > 0).ToList();
            var usd = 0.0;
            var correct = Correct(checker, lines.Select(l => (string)JObject.Parse(l)["sentence"]).ToList(), ref usd, new object());
            File.WriteAllText(args[1], string.Concat(lines.Where((l, i) => correct.Contains(i)).Select(l => l + "\n").ToArray()), new UTF8Encoding(false));
            Console.WriteLine(correct.Count + " of " + lines.Count + " confirmed correct. $" + usd.ToString("0.000"));
            return 0;
        }

        private static JArray Ask(ILlmClient client, string model, string system, string user, string name, string type, ref double usd, object gate, int maxTokens = 4000)
        {
            var schema = new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject { [name] = new JObject { ["type"] = "array", ["items"] = new JObject { ["type"] = type } } },
                ["required"] = new JArray(name),
                ["additionalProperties"] = false
            };
            var response = client.Complete(new LlmRequest { Task = "attack", System = system, User = user, Schema = schema, Model = model, MaxTokens = Math.Max(4000, maxTokens), Effort = "low" });
            bool priced;
            var cost = Usage.Usd(model, response, out priced);
            lock (gate) usd += cost;
            return (JArray)JObject.Parse(response.Text)[name];
        }
    }
}

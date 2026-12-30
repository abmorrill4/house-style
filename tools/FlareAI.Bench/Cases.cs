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
        /// <summary>A hash of the rule and the code it shares with the others, as it was when last attacked.</summary>
        [JsonProperty("definition")] public string Definition = "";
        /// <summary>A sentence with the error, and the same sentence corrected.</summary>
        [JsonProperty("fires")] public List<string[]> Fires = new List<string[]>();
        /// <summary>Correct sentences. A string, or {"text": ..., "fragment": true} for a heading, label or cell.</summary>
        [JsonProperty("silent")] public List<JToken> Silent = new List<JToken>();
        /// <summary>Correct sentences that draw an offer, never a change under Change All.</summary>
        [JsonProperty("misfires")] public List<string> Misfires = new List<string>();
        /// <summary>The last attack of each kind: "blind" and "aimed".</summary>
        [JsonProperty("attacks")] public SortedDictionary<string, Attack> Attacks = new SortedDictionary<string, Attack>(StringComparer.Ordinal);
        /// <summary>A hash of each correct sentence there was at an attack. None of them may be taken out.</summary>
        [JsonProperty("sealed")] public List<string> Sealed = new List<string>();
    }

    /// <summary>One attack: who wrote the sentences, who confirmed them correct, the prompt's hash and how many were asked for.</summary>
    internal sealed class Attack
    {
        [JsonProperty("model")] public string Model;
        [JsonProperty("checkedBy")] public string CheckedBy;
        [JsonProperty("prompt")] public string Prompt;
        [JsonProperty("tried")] public int Tried;
        /// <summary>How many of them the second vendor confirmed, how many of those the check fired on, and a hash of each.</summary>
        [JsonProperty("correct")] public int Correct;
        [JsonProperty("fired")] public int Fired;
        [JsonProperty("sentences", NullValueHandling = NullValueHandling.Ignore)] public List<string> Written;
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
    ///   FlareAI.Bench attack &lt;check|all|stale|sort&gt; [repo]    ask one model for correct sentences likely to trip a check
    ///                                                          from its message, another to aim at its source, and a second
    ///                                                          vendor's whether they are correct; "sort" asks nothing and
    ///                                                          only places the sentences by what the checks do now
    /// </summary>
    internal static class Cases
    {
        public const int Fires = 2, Silent = 5, Near = 3, Sentences = 100;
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
                list("misfires", c.Misfires.Cast<object>());
                b.Append(",\n \"attacks\": ").Append(one(c.Attacks));
                b.Append(",\n \"sealed\": ").Append(one(c.Sealed));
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
            // Each check against its own file, and each exception against every sentence, side by side: one after another this
            // took longer than the test runner lets one test stay silent. The first call fills what the checks load once.
            Findings(new Sentence { Text = "Select the file." }, spelling);
            problems.AddRange(cases.Where(c => rules.Contains(c.Id)).AsParallel().AsOrdered().SelectMany(c =>
            {
                var own = new List<string>();
                if (c.Fires.Count < Fires) own.Add(c.Id + " has " + c.Fires.Count + " sentences it must fire on; " + Fires + " are needed");
                foreach (var pair in c.Fires)
                {
                    var found = Findings(new Sentence { Text = pair[0] }, spelling);
                    var now = found.Where(f => f.RuleId == c.Id).OrderByDescending(f => f.Start)
                        .Aggregate(pair[0], (t, f) => t.Remove(f.Start, f.Length).Insert(f.Start, f.Replacement));
                    if (now != pair[1]) own.Add(c.Id + ": \"" + pair[0] + "\" became \"" + now + "\", not \"" + pair[1] + "\" (" + Said(pair[0], found) + ")");
                }
                // A correct sentence is correct for every check.
                foreach (var s in c.Silent.Select(Sentence.Of))
                {
                    var found = Findings(s, spelling);
                    if (found.Count > 0) own.Add(c.Id + ": correct text \"" + s.Text + "\" drew " + Said(s.Text, found));
                }
                if (c.Silent.Count < Silent) own.Add(c.Id + " has " + c.Silent.Count + " silent sentences; " + Silent + " are needed");
                var near = NearMisses(c, exceptions, spelling);
                if (near < Near) own.Add(c.Id + " has " + near + " near misses among its silent sentences; " + Near + " are needed");
                foreach (var text in c.Misfires)
                {
                    var found = Findings(new Sentence { Text = text }, spelling).Where(f => !GrammarEvidence.Offered.Contains(f.RuleId)).ToList();
                    if (found.Count > 0) own.Add(c.Id + ": Change All would alter the correct text \"" + text + "\": " + Said(text, found));
                }
                var held = new HashSet<string>(Correct(c).Select(Hash), StringComparer.Ordinal);
                var gone = c.Sealed.Count(h => !held.Contains(h));
                if (gone > 0) own.Add(c.Id + ": " + gone + " correct sentence(s) recorded at an attack are gone from the case file");
                var definition = Definition(repo, c.Id);
                var missing = Kinds.Where(k => !c.Attacks.ContainsKey(k)).ToList();
                if (missing.Count > 0) own.Add(c.Id + " has not had the " + string.Join(" and ", missing.ToArray()) + " attack. Run: FlareAI.Bench attack " + c.Id);
                else if (c.Definition != definition) own.Add(c.Id + " or code it shares changed since it was attacked. Run: FlareAI.Bench attack " + c.Id);
                else if (c.Attacks.Values.Any(a => a.Tried < Sentences * 9 / 10 || Vendor(a.Model) == Vendor(a.CheckedBy)))
                    own.Add(c.Id + ": an attack is " + Sentences + " sentences, confirmed by another vendor's model");
                return own;
            }));
            var sentences = cases.SelectMany(c => c.Fires.Select(p => new Sentence { Text = p[0] }).Concat(c.Silent.Select(Sentence.Of))).ToList();
            var as_is = sentences.Select(s => Said(s.Text, Findings(s, spelling))).ToList();
            problems.AddRange(exceptions.AsParallel().AsOrdered()
                .Where(exception => !sentences.Where((s, i) => Said(s.Text, Findings(s, spelling, exception)) != as_is[i]).Any())
                .Select(exception => "No case changes without the exception " + exception.Name));
            if (spelling.Missing > 0) problems.Add(spelling.Missing + " spelling question(s) with no recorded answer. Run: FlareAI.Bench cases --record");
            return problems;
        }

        private static readonly string[] Kinds = { "aimed", "blind" };

        private static IEnumerable<string> Correct(Case c) { return c.Silent.Select(t => Sentence.Of(t).Text).Concat(c.Misfires); }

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

        // The code every check runs through: a change to any of it stales them all, since which of them it reaches can't be told.
        private static IEnumerable<string> Sources(string repo)
        {
            var core = Path.Combine(repo, "src", "FlareAI.Core");
            return Directory.GetFiles(Path.Combine(core, "Style"), "Grammar*.cs").OrderBy(f => f, StringComparer.Ordinal)
                .Concat(new[] { Path.Combine(core, "Actions", "Corrections.cs") });
        }

        private static string Code(string file) { return Regex.Replace(File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n"), @"(?m)^\s*//.*\n", ""); }

        /// <summary>A hash of a check's message, its antipatterns and all the code the checks run. Comments and spacing don't count.</summary>
        internal static string Definition(string repo, string rule)
        {
            var listed = GrammarCheck.Examples.FirstOrDefault(e => e.Rule == rule);
            var b = new StringBuilder(GrammarCheck.Says(rule));
            foreach (var antipattern in (listed == null ? null : listed.Antipatterns) ?? new string[0]) b.Append('\n').Append(antipattern);
            foreach (var file in Sources(repo)) b.Append('\n').Append(Regex.Replace(Code(file), @"\s+", ""));
            return Hash(b.ToString());
        }

        /// <summary>The source files that name a check, for the attacker that aims at its conditions.</summary>
        private static string Source(string repo, string rule)
        {
            var name = typeof(GrammarCheck).GetFields(BindingFlags.Public | BindingFlags.Static).First(f => f.IsLiteral && (string)f.GetRawConstantValue() == rule).Name;
            var b = new StringBuilder();
            foreach (var file in Directory.GetFiles(Path.Combine(repo, "src", "FlareAI.Core", "Style"), "GrammarCheck*.cs").OrderBy(f => f, StringComparer.Ordinal))
            {
                var code = Code(file);
                if (Regex.IsMatch(Regex.Replace(code, @"public const string [^;]+;|public static string Says\(.*?default: return null;", "", RegexOptions.Singleline), @"\b" + name + @"\b"))
                    b.Append("// ").Append(Path.GetFileName(file)).Append('\n').Append(code).Append('\n');
            }
            return "The check is the constant " + name + ".\n\n" + b;
        }

        internal static string Hash(string text)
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

        private const string Writer = "anthropic/claude-sonnet-5-5", Aimer = "anthropic/claude-opus-5-5", Checker = "openai/gpt-6-luna";

        private const string AttackSystem = "You test a writing checker for software documentation by finding correct text that it may wrongly flag.";
        private const string AttackUser = "The checker shows the message \"{0}\" For example, it flags this sentence:\n{1}\n\n" +
            "Write {2} sentences that are entirely correct English, of the kind software documentation holds, that a check with this " +
            "message is likely to flag by mistake. Vary them widely: product names, commands, paths, UI labels, clauses that look like " +
            "the error and aren't. No sentence may have an error of any kind. One sentence each, plain text.";
        private const string AimedUser = "Below is the source of a check. It shows the message \"{0}\" For example, it flags this sentence:\n{1}\n\n" +
            "Read its conditions, its word lists and its exceptions. Write {2} sentences that are entirely correct English, of the kind " +
            "software documentation holds, each built so that the code would flag it: meet a condition with a meaning the author did " +
            "not think of, step just outside an exception, use a listed word in its other sense. Spread them over every branch of the " +
            "check. No sentence may have an error of any kind. One sentence each, plain text.\n\n{3}";
        private const string CheckSystem = "You are a careful copy editor of software documentation.";
        private const string CheckUser = "For each numbered sentence, say whether it is entirely correct English with correct spelling, grammar, " +
            "punctuation and capitalization of names, as it could appear in published software documentation. Give the numbers of the " +
            "correct ones only. Be strict.\n\n{0}";

        /// <summary>Puts each correct sentence where what the checks do now puts it. One Change All would alter stays silent and fails.</summary>
        private static void Place(Case c, IEnumerable<string> added, ISpelling spelling)
        {
            var silent = new List<JToken>();
            var misfires = new List<string>();
            var had = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in c.Silent.Concat(c.Misfires.Concat(added).Select(x => (JToken)x)))
            {
                var s = Sentence.Of(t);
                if (!had.Add(s.Text)) continue;
                var found = Findings(s, spelling);
                if (!s.Fragment && found.Count > 0 && found.All(f => GrammarEvidence.Offered.Contains(f.RuleId))) misfires.Add(s.Text);
                else silent.Add(t);
            }
            c.Silent = silent;
            c.Misfires = misfires;
        }

        public static int RunAttack(string[] args)
        {
            var which = args.Length > 0 ? args[0] : "stale";
            var repo = Path.GetFullPath(args.Length > 1 ? args[1] : ".");
            var spelling = new RecordedSpelling(Path.Combine(Folder(repo), "spelling.json"), true);
            var files = Files(repo).Select(f => new { File = f, Cases = Read(f) }).ToList();
            var chosen = files.SelectMany(f => f.Cases).Where(c => which == "all" || which == c.Id || which == "grammar:" + c.Id
                || which == "stale" && (Kinds.Any(k => !c.Attacks.ContainsKey(k)) || c.Definition != Definition(repo, c.Id))).ToList();
            var written = new Dictionary<string, List<string>>();
            var usd = 0.0;
            var failed = 0;
            var gate = new object();
            if (chosen.Count > 0)
            {
                string url, key;
                GrammarBench.Key(new GrammarBench.Options().KeyConfig, out url, out key);
                var clients = new[] { Writer, Aimer, Checker }.ToDictionary(m => m, m => (ILlmClient)new BifrostClient(url, key, m, 600));
                var jobs = chosen.SelectMany(c => Kinds.Select(k => new { Case = c, Kind = k }));
                System.Net.ServicePointManager.DefaultConnectionLimit = 32;
                Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, job =>
                {
                    var c = job.Case;
                    var model = job.Kind == "aimed" ? Aimer : Writer;
                    var prompt = job.Kind == "aimed" ? string.Format(AimedUser, GrammarCheck.Says(c.Id), c.Fires[0][0], Sentences, Source(repo, c.Id))
                                                     : string.Format(AttackUser, GrammarCheck.Says(c.Id), c.Fires[0][0], Sentences);
                    try
                    {
                        var first = Ask(clients[model], model, AttackSystem, prompt, "sentences", "string", ref usd, gate);
                        var sentences = first.Select(t => ((string)t).Trim()).Where(t => t.Length > 0).Distinct().Take(Sentences).ToList();
                        var numbered = string.Join("\n", sentences.Select((s, i) => (i + 1) + ". " + s).ToArray());
                        var correct = new HashSet<int>(Ask(clients[Checker], Checker, CheckSystem, string.Format(CheckUser, numbered), "correct", "integer", ref usd, gate).Select(t => (int)t));
                        var confirmed = sentences.Where((s, i) => correct.Contains(i + 1)).ToList();
                        lock (gate)
                        {
                            List<string> all;
                            if (!written.TryGetValue(c.Id, out all)) written[c.Id] = all = new List<string>();
                            all.AddRange(confirmed);
                            c.Attacks[job.Kind] = new Attack { Model = model, CheckedBy = Checker, Prompt = Hash(AttackSystem + prompt), Tried = sentences.Count };
                            var fired = confirmed.Select(s => new { Text = s, Found = Findings(new Sentence { Text = s }, spelling) }).Where(x => x.Found.Count > 0).ToList();
                            c.Attacks[job.Kind].Correct = confirmed.Count;
                            c.Attacks[job.Kind].Fired = fired.Count;
                            c.Attacks[job.Kind].Written = confirmed.Select(Hash).ToList();
                            var changed = fired.Count(x => x.Found.Any(f => !GrammarEvidence.Offered.Contains(f.RuleId)));
                            Console.WriteLine(c.Id + " " + job.Kind + ": " + sentences.Count + " written, " + confirmed.Count + " confirmed correct, " + fired.Count + " fired on, " + changed + " by Change All");
                            foreach (var x in fired) Console.WriteLine("    " + x.Text + "  ->  " + Said(x.Text, x.Found));
                        }
                    }
                    catch (Exception ex) when (ex is LlmException || ex is JsonException)
                    {
                        lock (gate) { failed++; c.Attacks.Remove(job.Kind); Console.WriteLine(c.Id + " " + job.Kind + " FAILED: " + ex.Message); }
                    }
                });
            }
            foreach (var f in files)
            {
                foreach (var c in f.Cases)
                {
                    List<string> added;
                    written.TryGetValue(c.Id, out added);
                    Place(c, added ?? new List<string>(), spelling);
                    // Only an attack stamps a check, and what was sealed stays sealed.
                    if (added != null && Kinds.All(k => c.Attacks.ContainsKey(k))) c.Definition = Definition(repo, c.Id);
                    if (added != null) c.Sealed = c.Sealed.Union(Correct(c).Select(Hash)).OrderBy(h => h, StringComparer.Ordinal).ToList();
                }
                Write(f.File, f.Cases);
            }
            spelling.Save();
            Console.WriteLine("Cost of the calls at list price: $" + usd.ToString("0.000") + ", " + failed + " attack(s) failed");
            return failed == 0 ? 0 : 1;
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
            var response = client.Complete(new LlmRequest { Task = "attack", System = system, User = user, Schema = schema, Model = model, MaxTokens = Math.Max(16000, maxTokens), Effort = "low" });
            bool priced;
            var cost = Usage.Usd(model, response, out priced);
            lock (gate) usd += cost;
            return (JArray)JObject.Parse(response.Text)[name];
        }
    }
}

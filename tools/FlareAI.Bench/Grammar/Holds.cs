using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using FlareAI.Core.Actions;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// For each right fix a run offered and didn't make, what held it: the guard's rule, or the lack of evidence. Only for
    /// parts whose failures may be read.
    ///
    ///   FlareAI.Bench grammar-holds [repo] [part file] [run folder]...
    /// </summary>
    internal static class Holds
    {
        public static int Run(string[] args)
        {
            var repo = Path.GetFullPath(args[0]);
            var pipeline = new Pipeline(repo, "openai/gpt-6-luna");
            var data = Path.Combine(repo, "tests", "grammar");
            var spelling = new RecordedSpelling(Path.Combine(data, "spelling.json"));
            var passages = Passage.Load(Path.Combine(data, args[1])).Where(p => p.Part != "test" && p.Part != "validation").ToDictionary(p => p.Id);
            var found = new List<Tuple<string, string, string>>();
            var runs = 0;
            foreach (var dir in args.Skip(2))
            {
                runs++;
                foreach (var line in File.ReadAllLines(Path.Combine(dir, "passages.jsonl"), Encoding.UTF8).Where(l => l.Length > 0))
                {
                    var o = JObject.Parse(line);
                    Passage p;
                    var held = o["missedAt"].Where(m => (string)m["stage"] == "held").ToList();
                    if (held.Count == 0 || !passages.TryGetValue((string)o["id"], out p)) continue;
                    XmlElement paragraph;
                    var topic = pipeline.Topic(p, out paragraph);
                    var context = pipeline.Context(p, topic, paragraph, null, spelling);
                    foreach (var error in held)
                    {
                        int start = (int)error["start"], end = start + ((string)error["was"]).Length;
                        var near = o["offered"].Where(c => (int)c["start"] <= end && (int)c["start"] + ((string)c["was"]).Length >= start)
                            .OrderByDescending(c => (int)c["start"]).ToList();
                        var made = p.Input;
                        foreach (var c in near) made = made.Remove((int)c["start"], ((string)c["was"]).Length).Insert((int)c["start"], (string)c["now"]);
                        var reason = MeaningGuard.Check(p.Input, made, false, "", true, context.Glossary, context.Judge.For(false, true)) ?? "no evidence";
                        var shape = string.Join(" + ", near.Select(c => ((string)c["was"]).Trim() + ">" + ((string)c["now"]).Trim()).ToArray());
                        found.Add(Tuple.Create(reason.Trim(), (string)error["kind"], p.Id + " " + shape));
                    }
                }
            }
            foreach (var group in found.GroupBy(f => f.Item1).OrderByDescending(g => g.Count()))
            {
                Console.WriteLine(((double)group.Count() / runs).ToString("0.0") + " a run: " + group.Key);
                Console.WriteLine("    " + string.Join(", ", group.GroupBy(f => f.Item2).OrderByDescending(g => g.Count()).Select(g => g.Key + " " + ((double)g.Count() / runs).ToString("0.#")).ToArray()));
                foreach (var example in group.Select(f => f.Item3).Distinct().Take(6)) Console.WriteLine("      " + example);
            }
            return 0;
        }
    }
}

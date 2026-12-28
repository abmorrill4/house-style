using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    internal static class Report
    {
        public static JObject Summarize(List<Outcome> all, string model, string variant)
        {
            var n = Math.Max(1, all.Count);
            var errors = all.SelectMany(o => o.Passage.Errors.Where(e => !e.Optional)).ToList();
            Func<IEnumerable<Planted>, double> recall = f => Round(100.0 * f.Count(e => !e.Optional) / Math.Max(1, errors.Count));
            var clean = all.Where(o => o.Passage.Clean).ToList();
            var changed = all.Where(o => o.Offered.Count > 0).ToList();
            var calls = all.SelectMany(o => o.Calls).ToList();
            Func<Func<Outcome, List<Change>>, JObject> side = pick =>
            {
                var changes = all.SelectMany(pick).ToList();
                var judged = changes.Count(c => c.Class != "optional");
                return new JObject
                {
                    ["changes"] = changes.Count,
                    ["precision"] = Round(100.0 * changes.Count(c => c.Class == "fix") / Math.Max(1, judged)),
                    ["unasked"] = changes.Count(c => c.Class == "unasked"),
                    ["unaskedPer100"] = Round(100.0 * changes.Count(c => c.Class == "unasked") / n),
                    ["harmfulCount"] = changes.Count(c => c.Harm),
                    ["harmfulPer100"] = Round(100.0 * changes.Count(c => c.Harm) / n),
                    ["harmful"] = new JObject(changes.Where(c => c.Harm).GroupBy(c => c.Class).OrderBy(g => g.Key).Select(g => new JProperty(g.Key, g.Count())))
                };
            };
            var byKind = new JObject();
            foreach (var kind in errors.Select(e => e.Kind).Distinct().OrderBy(k => k, StringComparer.Ordinal))
                byKind[kind] = new JObject
                {
                    ["planted"] = errors.Count(e => e.Kind == kind),
                    ["proposed"] = all.Sum(o => o.FixedProposed.Count(e => e.Kind == kind)),
                    ["offered"] = all.Sum(o => o.FixedOffered.Count(e => e.Kind == kind)),
                    ["changeAll"] = all.Sum(o => o.FixedCorrections.Count(e => e.Kind == kind))
                };
            var ms = calls.Select(c => c.Ms).OrderBy(x => x).ToList();
            return new JObject
            {
                ["model"] = model, ["variant"] = variant, ["passages"] = all.Count, ["planted"] = errors.Count,
                ["recall"] = recall(all.SelectMany(o => o.FixedProposed)),
                ["recallOffered"] = recall(all.SelectMany(o => o.FixedOffered)),
                ["recallChangeAll"] = recall(all.SelectMany(o => o.FixedCorrections)),
                ["proposed"] = side(o => o.Proposed), ["offered"] = side(o => o.Offered), ["changeAll"] = side(o => o.Corrections),
                ["cleanPassages"] = clean.Count,
                ["cleanUntouched"] = clean.Count(o => o.Proposed.All(c => c.Class == "optional")),
                ["cleanUnchangedOffered"] = clean.Count(o => o.Offered.All(c => c.Class == "optional")),
                ["changedPassages"] = changed.Count,
                ["falsePer100Clean"] = FalseAlarms(all.Where(o => o.Passage.Clean).ToList()),
                ["falsePer100Technical"] = FalseAlarms(all.Where(o => o.Passage.Technical).ToList()),
                ["changeAllAlone"] = Round(100.0 * changed.Count(o => o.Rows == 0) / Math.Max(1, changed.Count)),
                ["rowsPerPassage"] = Math.Round((double)all.Sum(o => o.Rows) / n, 3),
                ["calls"] = calls.Count,
                ["callsPerPassage"] = Math.Round((double)calls.Count / n, 3),
                ["inputTokens"] = calls.Sum(c => c.Input + c.CacheRead + c.CacheWrite) / n,
                ["cachedTokens"] = calls.Sum(c => c.CacheRead) / n,
                ["outputTokens"] = calls.Sum(c => c.Output) / n,
                ["msPerPassage"] = (int)(calls.Sum(c => (long)c.Ms) / n),
                ["medianCallMs"] = ms.Count == 0 ? 0 : ms[ms.Count / 2],
                ["usdPerPassage"] = Math.Round(all.Sum(o => o.Usd) / n, 6),
                ["byKind"] = byKind
            };
        }

        private static double FalseAlarms(List<Outcome> some)
        {
            return Round(100.0 * some.Sum(o => o.Proposed.Count(c => c.Class != "fix" && c.Class != "optional")) / Math.Max(1, some.Count));
        }

        private static double Round(double d) { return Math.Round(d, 1); }

        public static string Text(JObject s)
        {
            var b = new StringBuilder();
            b.AppendLine(s["model"] + " " + s["variant"] + ": " + s["passages"] + " passages, " + s["planted"] + " planted errors");
            b.AppendLine("  recall %      proposed " + s["recall"] + ", offered " + s["recallOffered"] + ", Change All " + s["recallChangeAll"]);
            foreach (var side in new[] { "proposed", "offered", "changeAll" })
            {
                var x = s[side];
                b.AppendLine("  " + side.PadRight(10) + "    " + x["changes"] + " changes, precision " + x["precision"] + "%, unasked " + x["unasked"] + " (" + x["unaskedPer100"] + "/100), harmful " + x["harmfulCount"] + " (" + x["harmfulPer100"] + "/100) " + x["harmful"].ToString(Formatting.None));
            }
            b.AppendLine("  clean         " + s["cleanUntouched"] + " of " + s["cleanPassages"] + " untouched (offered " + s["cleanUnchangedOffered"] + ")");
            b.AppendLine("  wrong per 100  clean passages " + s["falsePer100Clean"] + ", technical " + s["falsePer100Technical"]);
            b.AppendLine("  Change All alone " + s["changeAllAlone"] + "% of " + s["changedPassages"] + " changed passages, rows/passage " + s["rowsPerPassage"]);
            b.AppendLine("  calls " + s["calls"] + ", tokens in " + s["inputTokens"] + " (cached " + s["cachedTokens"] + ") out " + s["outputTokens"] + ", ms " + s["msPerPassage"] + " (median call " + s["medianCallMs"] + "), $/passage " + s["usdPerPassage"]);
            return b.ToString();
        }

        /// <summary>What the second call would free of what the guard held, and drop of everything offered.</summary>
        public static string Verdicts(List<Outcome> all)
        {
            var v = all.SelectMany(o => o.Verdicts).ToList();
            var b = new StringBuilder();
            foreach (var held in new[] { true, false })
                foreach (var g in v.Where(x => x.Item2 == held).GroupBy(x => x.Item1.Harm ? "harmful" : x.Item1.Class).OrderBy(g => g.Key))
                    b.AppendLine("  " + (held ? "held by the guard " : "in Change All     ") + g.Key.PadRight(9) + " said yes " + g.Count(x => x.Item3) + " of " + g.Count());
            return b.ToString();
        }

        public static void Write(string dir, List<Outcome> all, JObject summary)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "summary.json"), summary.ToString(Formatting.Indented));
            var lines = all.Select(o => new JObject
            {
                ["id"] = o.Passage.Id,
                ["input"] = o.Passage.Input,
                ["proposed"] = Changes(o.Passage, o.Proposed),
                ["corrections"] = Changes(o.Passage, o.Corrections),
                ["offered"] = Changes(o.Passage, o.Offered),
                ["missed"] = new JArray(o.Passage.Errors.Where(e => !e.Optional && !o.FixedProposed.Contains(e)).Select(e => (object)(e.Kind + " " + e.Wrong + " -> " + e.Right[0] + " @" + e.Start)).ToArray()),
                ["rows"] = o.Rows, ["held"] = o.Held, ["calls"] = o.Calls.Count, ["error"] = o.Error
            }.ToString(Formatting.None));
            File.WriteAllLines(Path.Combine(dir, "passages.jsonl"), lines.ToArray());
        }

        private static JArray Changes(Passage p, List<Change> changes)
        {
            return new JArray(changes.Select(c => (object)new JObject
            {
                ["was"] = p.Input.Substring(c.Start, c.End - c.Start), ["now"] = c.Text, ["class"] = c.Class,
                ["at"] = p.Input.Substring(Math.Max(0, c.Start - 25), c.Start - Math.Max(0, c.Start - 25))
            }).ToArray());
        }

        /// <summary>The ratchet: every number of the baseline that this run does worse on.</summary>
        public static List<string> Worse(JObject was, JObject now)
        {
            var worse = new List<string>();
            Action<string, bool> check = (path, higherIsBetter) =>
            {
                var a = (double)was.SelectToken(path);
                var b = (double)now.SelectToken(path);
                if (higherIsBetter ? b < a : b > a) worse.Add(path + " " + a + " -> " + b);
            };
            check("passages", true);
            foreach (var recall in new[] { "recall", "recallOffered", "recallChangeAll" }) check(recall, true);
            foreach (var side in new[] { "proposed", "offered", "changeAll" })
            {
                check(side + ".precision", true);
                check(side + ".unaskedPer100", false);
                check(side + ".harmfulPer100", false);
            }
            check("cleanUntouched", true);
            check("cleanUnchangedOffered", true);
            check("changeAllAlone", true);
            check("rowsPerPassage", false);
            check("callsPerPassage", false);
            foreach (var kind in ((JObject)was["byKind"]).Properties())
                if (now["byKind"][kind.Name] != null) check("byKind['" + kind.Name + "'].offered", true);
            return worse;
        }
    }
}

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
                    ["optionalPer100"] = Round(100.0 * changes.Count(c => c.Class == "optional") / n),
                    ["harmfulCount"] = changes.Count(c => c.Harm),
                    ["harmfulConfirmed"] = changes.Count(c => c.Harm && c.Judged),
                    ["harmfulUnjudged"] = changes.Count(c => c.Harm && !c.Judged),
                    ["harmfulPassages"] = all.Count(o => pick(o).Any(c => c.Harm)),
                    ["harmfulPassagesUpper95"] = Upper95(all.Count(o => pick(o).Any(c => c.Harm)), all.Count),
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
            Func<bool, JObject> origin = natural =>
            {
                var of = Math.Max(1, errors.Count(e => e.Natural == natural));
                Func<Func<Outcome, List<Planted>>, double> share = pick => Round(100.0 * all.Sum(o => pick(o).Count(e => !e.Optional && e.Natural == natural)) / of);
                return new JObject
                {
                    ["errors"] = errors.Count(e => e.Natural == natural), ["recall"] = share(o => o.FixedProposed),
                    ["recallOffered"] = share(o => o.FixedOffered), ["recallChangeAll"] = share(o => o.FixedCorrections)
                };
            };
            var words = Math.Max(1, all.Sum(o => o.Passage.Words));
            var wrong = all.Sum(o => o.Offered.Count(c => c.Class != "fix" && c.Class != "optional"));
            var right = all.Sum(o => o.FixedOffered.Count(e => !e.Optional));
            double p = (double)right / Math.Max(1, right + wrong), r = (double)right / Math.Max(1, errors.Count);
            var shown = all.Sum(o => o.Corrections.Count + o.Rows);
            var ms = calls.Select(c => c.Ms).OrderBy(x => x).ToList();
            return new JObject
            {
                ["model"] = model, ["variant"] = variant, ["passages"] = all.Count, ["planted"] = errors.Count,
                ["recall"] = recall(all.SelectMany(o => o.FixedProposed)),
                ["recallOffered"] = recall(all.SelectMany(o => o.FixedOffered)),
                ["recallChangeAll"] = recall(all.SelectMany(o => o.FixedCorrections)),
                // The field's measures, over what the writer is offered: an error fixed is right, a change off the key is wrong.
                ["editPrecision"] = Round(100 * p), ["editRecall"] = Round(100 * r), ["f05"] = Round(p + r == 0 ? 0 : 100 * 1.25 * p * r / (0.25 * p + r)),
                ["words"] = words, ["errorsPer1000Words"] = Math.Round(1000.0 * errors.Count / words, 2),
                ["wrongPer1000Words"] = Math.Round(1000.0 * wrong / words, 2),
                // Of the wrong ones, what two readers called harm, what they called taste, and what none has judged.
                ["harmPer1000Words"] = Math.Round(1000.0 * all.Sum(o => o.Offered.Count(c => c.Judged && c.Harm)) / words, 2),
                ["tastePer1000Words"] = Math.Round(1000.0 * all.Sum(o => o.Offered.Count(c => c.Judged && c.Class == "unasked")) / words, 2),
                ["unjudgedPer1000Words"] = Math.Round(1000.0 * all.Sum(o => o.Offered.Count(c => !c.Judged && c.Class != "fix" && c.Class != "optional")) / words, 2),
                ["wrongPer1000WordsChangeAll"] = Math.Round(1000.0 * all.Sum(o => o.Corrections.Count(c => c.Class != "fix" && c.Class != "optional")) / words, 2),
                ["topics"] = Topics(all),
                ["natural"] = origin(true), ["plantedOnly"] = origin(false),
                // What the writer reads: each correction and each suggestion row, and those that hold a fix and nothing wrong.
                ["shown"] = shown,
                ["worthShowing"] = Round(100.0 * all.Sum(o => o.Corrections.Count(c => c.Class == "fix") + o.RowsWorth) / Math.Max(1, shown)),
                ["shownPer40"] = Round(40.0 * shown / n),
                ["rowsPer40"] = Round(40.0 * all.Sum(o => o.Rows) / n),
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

        private static readonly string[] Headline =
        {
            "recall", "recallOffered", "recallChangeAll", "natural.recall", "natural.recallOffered", "natural.recallChangeAll", "plantedOnly.recall",
            "plantedOnly.recallOffered", "plantedOnly.recallChangeAll", "editPrecision", "f05", "errorsPer1000Words", "wrongPer1000Words", "wrongPer1000WordsChangeAll", "worthShowing", "shownPer40", "rowsPer40", "proposed.unaskedPer100", "proposed.harmfulPer100", "changeAll.harmfulCount",
            "cleanUntouched", "cleanUnchangedOffered", "cleanPassages", "falsePer100Clean", "falsePer100Technical", "changeAllAlone",
            "rowsPerPassage", "changeAll.unaskedPer100", "callsPerPassage", "usdPerPassage", "medianCallMs"
        };

        /// <summary>The headline numbers of every run, for each part of the set: the mean, and the lowest and highest run.</summary>
        public static string Spread(List<List<Outcome>> runs, string model, string variant)
        {
            var b = new StringBuilder();
            foreach (var part in new[] { "dev", "test", "analysis", "validation", "natural" })
            {
                var summaries = runs.Select(r => r.Where(o => o.Passage.Part == part).ToList()).Where(r => r.Count > 0)
                    .Select(r => Summarize(r, model, variant)).ToList();
                if (summaries.Count == 0) continue;
                b.AppendLine(part + " (" + summaries[0]["passages"] + " passages, " + summaries.Count + " run(s)), mean [low to high]");
                foreach (var name in Headline)
                {
                    var values = summaries.Select(s => (double)s.SelectToken(name)).ToList();
                    b.AppendLine("  " + name.PadRight(28) + Math.Round(values.Average(), name.StartsWith("usd") ? 6 : name == "rowsPerPassage" ? 3 : 1) + "  [" + values.Min() + " to " + values.Max() + "]");
                }
                var kinds = ((JObject)summaries[0]["byKind"]).Properties().Select(k => k.Name).ToList();
                b.AppendLine("  offered by kind         " + string.Join(", ", kinds.Select(k =>
                    k + " " + Math.Round(summaries.Average(s => (double)s["byKind"][k]["offered"]), 1) + "/" + summaries[0]["byKind"][k]["planted"]).ToArray()));
            }
            return b.ToString();
        }

        /// <summary>One line a variant: each part's means over the runs, and how often the runs gave the same text.</summary>
        public static string Line(List<List<Outcome>> runs, string model, string variant)
        {
            var b = new StringBuilder(variant);
            foreach (var part in new[] { "test", "dev", "analysis", "validation", "natural" })
            {
                var parted = runs.Select(r => r.Where(o => o.Passage.Part == part).ToList()).Where(r => r.Count > 0).ToList();
                if (parted.Count == 0) continue;
                var s = parted.Select(r => Summarize(r, model, variant)).ToList();
                Func<string, double> mean = path => s.Average(x => (double)x.SelectToken(path));
                var texts = parted.Select(r => r.Select(o => ChangeScore.Apply(o.Passage.Input, o.Offered)).ToList()).ToList();
                var same = Enumerable.Range(0, texts[0].Count).Count(i => texts.All(t => t[i] == texts[0][i]));
                Func<string, double> clean = path => 100.0 * mean(path) / Math.Max(1, mean("cleanPassages"));
                var made = parted.Average(r => 100.0 * r.Count(o => o.Passage.Clean && o.Corrections.All(c => c.Class == "optional")) / Math.Max(1, r.Count(o => o.Passage.Clean)));
                b.AppendFormat(" | {0}: clean {1:0.0}/{2:0.0}/{3:0.0} unasked {4:0.0}/{5:0.0}/{6:0.0} harm {7:0.0}/{8:0.0}/{9:0.0} fixed {10:0.0}/{11:0.0}/{12:0.0} same {13:0} calls {14:0.00} usd {15:0.000000} ms {16:0}",
                    part, clean("cleanUntouched"), clean("cleanUnchangedOffered"), made,
                    mean("proposed.unaskedPer100"), mean("offered.unaskedPer100"), mean("changeAll.unaskedPer100"),
                    mean("proposed.harmfulPer100"), mean("offered.harmfulPer100"), mean("changeAll.harmfulPer100"),
                    mean("recall"), mean("recallOffered"), mean("recallChangeAll"),
                    100.0 * same / texts[0].Count, mean("callsPerPassage"), mean("usdPerPassage"), mean("msPerPassage"));
                b.AppendFormat(" CA-harm in {0:0.#} passages (at most {1:0.00}%) harm confirmed {2:0.#} unjudged {3:0.#}",
                    mean("changeAll.harmfulPassages"), mean("changeAll.harmfulPassagesUpper95"), mean("offered.harmfulConfirmed"), mean("offered.harmfulUnjudged"));
                b.Append(" kinds ").Append(string.Join(",", ((JObject)s[0]["byKind"]).Properties().Select(k => k.Name + ":" + Math.Round(s.Average(x => (double)x["byKind"][k.Name]["offered"]), 1) + "/" + k.Value["planted"]).ToArray()));
            }
            return b.ToString();
        }

        /// <summary>Each topic the set holds whole, scored as a writer meets it: one check of the topic.</summary>
        private static JArray Topics(List<Outcome> all)
        {
            return new JArray(all.Where(o => o.Passage.Whole).GroupBy(o => o.Passage.Topic).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (object)new JObject
            {
                ["topic"] = g.Key, ["blocks"] = g.Count(), ["words"] = g.Sum(o => o.Passage.Words),
                ["errors"] = g.Sum(o => o.Passage.Errors.Count(e => !e.Optional)), ["fixed"] = g.Sum(o => o.FixedOffered.Count(e => !e.Optional)),
                ["fixedChangeAll"] = g.Sum(o => o.FixedCorrections.Count(e => !e.Optional)),
                ["wrong"] = g.Sum(o => o.Offered.Count(c => c.Class != "fix" && c.Class != "optional")),
                ["wrongChangeAll"] = g.Sum(o => o.Corrections.Count(c => c.Class != "fix" && c.Class != "optional")),
                ["taste"] = g.Sum(o => o.Offered.Count(c => c.Class == "optional")),
                ["corrections"] = g.Sum(o => o.Corrections.Count), ["rows"] = g.Sum(o => o.Rows),
                ["calls"] = g.Sum(o => o.Calls.Count), ["callSeconds"] = Round(g.Sum(o => o.Calls.Sum(c => (long)c.Ms)) / 1000.0)
            }).ToArray());
        }

        private static double FalseAlarms(List<Outcome> some)
        {
            return Round(100.0 * some.Sum(o => o.Proposed.Count(c => c.Class != "fix" && c.Class != "optional")) / Math.Max(1, some.Count));
        }

        /// <summary>
        /// The most the share of passages can be, at 95% confidence, when k of n were seen: none seen is not none. Percent.
        /// </summary>
        public static double Upper95(int k, int n)
        {
            if (n == 0) return 100;
            if (k == 0) return Math.Round(100 * (1 - Math.Pow(0.05, 1.0 / n)), 2);
            const double z = 1.645;
            var share = (double)k / n;
            return Math.Round(100 * (share + z * z / (2 * n) + z * Math.Sqrt(share * (1 - share) / n + z * z / (4.0 * n * n))) / (1 + z * z / n), 2);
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

        public static void Write(string dir, List<Outcome> all, JObject summary, JObject stamp)
        {
            if (Directory.Exists(dir)) throw new InvalidOperationException("A result is never written over: " + dir);
            Directory.CreateDirectory(dir);
            summary["stamp"] = stamp;
            File.WriteAllText(Path.Combine(dir, "summary.json"), summary.ToString(Formatting.Indented));
            var mark = stamp.ToString(Formatting.None);
            File.WriteAllLines(Path.Combine(dir, "scores.jsonl"), all.Select(o =>
            {
                var line = JObject.FromObject(Score.Of(o));
                line["stamp"] = JObject.Parse(mark);
                return line.ToString(Formatting.None);
            }).ToArray());
            // The text of failures is kept only for the parts that may be read.
            var lines = all.Where(o => o.Passage.Part == "dev" || o.Passage.Part == "analysis" || o.Passage.Part == "natural").Select(o => new JObject
            {
                ["id"] = o.Passage.Id,
                ["input"] = o.Passage.Input,
                ["proposed"] = Changes(o.Passage, o.Proposed),
                ["corrections"] = Changes(o.Passage, o.Corrections),
                ["offered"] = Changes(o.Passage, o.Offered),
                ["missed"] = new JArray(o.Passage.Errors.Where(e => !e.Optional && !o.FixedProposed.Contains(e)).Select(e => (object)(e.Kind + " " + e.Wrong + " -> " + e.Right[0] + " @" + e.Start)).ToArray()),
                ["part"] = o.Passage.Part, ["rows"] = o.Rows, ["rowsWorth"] = o.RowsWorth, ["held"] = o.Held, ["why"] = new JArray(o.Why.Cast<object>().ToArray()), ["calls"] = o.Calls.Count, ["error"] = o.Error,
                ["missedAt"] = new JArray(o.MissedAt.OrderBy(m => m.Key.Start).Select(m => (object)new JObject { ["kind"] = m.Key.Kind, ["start"] = m.Key.Start, ["natural"] = m.Key.Natural, ["was"] = m.Key.Wrong, ["stage"] = m.Value }).ToArray()),
                ["asked"] = o.Asked, ["steps"] = new JObject(o.Steps.GroupBy(s => s.Key).Select(g => new JProperty(g.Key, g.Last().Value))),
                ["stamp"] = JObject.Parse(mark)
            }.ToString(Formatting.None)).ToArray();
            if (lines.Length > 0) File.WriteAllLines(Path.Combine(dir, "passages.jsonl"), lines);
            if (all.Any(o => o.Detected.Count > 0))
                File.WriteAllLines(Path.Combine(dir, "detectors.jsonl"), all.Select(o => new JObject
                {
                    ["id"] = o.Passage.Id, ["topic"] = o.Passage.Topic, ["element"] = o.Passage.Tag,
                    ["choices"] = new JArray(o.Choices.Select(c => (object)new JArray(c.Item1, c.Item2, c.Item3, c.Item4)).ToArray()),
                    ["kinds"] = new JArray(o.Passage.Errors.Where(e => !e.Optional).Select(e => (object)e.Kind).ToArray()),
                    ["detectors"] = new JObject(o.Detected.Select(d => new JProperty(d.Key, new JObject
                    {
                        ["classes"] = new JArray(d.Value.Item1.Select(c => (object)c.Class).ToArray()), ["keys"] = new JArray(d.Value.Item1.Select(c => (object)c.Key).ToArray()),
                        ["types"] = new JArray(d.Value.Item1.Select(c => (object)EditType.Of(o.Passage.Input, c, null)).ToArray()),
                        ["caught"] = new JArray(d.Value.Item2.Where(e => !e.Optional).Select(e => (object)o.Passage.Errors.IndexOf(e)).ToArray()),
                        ["kinds"] = new JArray(d.Value.Item2.Where(e => !e.Optional).Select(e => (object)e.Kind).ToArray())
                    })))
                }.ToString(Newtonsoft.Json.Formatting.None)));
        }

        /// <summary>
        /// Adds to a readers' file each change the key does not list and no two readers have settled, once. It names no
        /// variant, so the reader judges the sentence and not who wrote it.
        /// </summary>
        public static int ToJudge(string file, IEnumerable<Outcome> all)
        {
            var seen = new HashSet<string>(File.Exists(file) ? File.ReadAllLines(file).Where(l => l.Length > 0).Select(l => (string)JObject.Parse(l)["key"]) : new string[0]);
            var added = new List<string>();
            foreach (var o in all)
                foreach (var side in new[] { o.Offered, o.Proposed })
                    foreach (var c in side.Where(c => !c.Judged && c.Class != "fix" && c.Class != "optional"))
                    {
                        var key = ChangeScore.KeyOf(o.Passage, c);
                        if (!seen.Add(key)) continue;
                        added.Add(new JObject
                        {
                            ["key"] = key, ["before"] = o.Passage.Input, ["after"] = ChangeScore.Apply(o.Passage.Input, side),
                            ["was"] = o.Passage.Input.Substring(c.Start, c.End - c.Start), ["now"] = c.Text, ["start"] = c.Start
                        }.ToString(Formatting.None));
                    }
            if (added.Count > 0) File.AppendAllLines(file, added.ToArray());
            return added.Count;
        }

        private static JArray Changes(Passage p, List<Change> changes)
        {
            return new JArray(changes.Select(c => (object)new JObject
            {
                ["was"] = p.Input.Substring(c.Start, c.End - c.Start), ["now"] = c.Text, ["class"] = c.Class, ["stage"] = c.Stage, ["start"] = c.Start,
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
            foreach (var key in new[] { "labels", "scorer" })
                if ((string)was.SelectToken("stamp." + key) != (string)now.SelectToken("stamp." + key))
                {
                    worse.Add("The baseline was made with other " + key + ", so the two are not compared. Update the baseline.");
                    return worse;
                }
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

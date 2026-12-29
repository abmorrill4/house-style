using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The table Fix Grammar's confidence comes from, written where the plugin ships it from. For each kind and source of
    /// line on the list it counts how many on the natural set were right, averaged over the runs, and how many of the
    /// correct sentences written to draw such a line were left alone. A line a check also found is counted under the check.
    /// </summary>
    internal static class ConfidenceTable
    {
        // The kind of fix each check makes, so a kind is aimed at by the sentences written for its checks.
        private static readonly Dictionary<string, string[]> Kinds = new Dictionary<string, string[]>
        {
            { GrammarCheck.Spelling, new[] { "Spelling" } }, { GrammarCheck.SpellingGuess, new[] { "Spelling" } },
            { GrammarCheck.Apostrophe, new[] { "Apostrophe" } }, { GrammarCheck.Possessive, new[] { "Apostrophe" } },
            { GrammarCheck.Article, new[] { "Article" } },
            { "grammar:agreement-at-start", new[] { "Agreement" } }, { GrammarCheck.Demonstrative, new[] { "Agreement" } },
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

        /// <summary>The sentences the aimed attack wrote for each check and the second vendor confirmed correct.</summary>
        public static List<Passage> Aimed(string repo)
        {
            var passages = new List<Passage>();
            foreach (var c in Cases.Files(repo).SelectMany(Cases.Read).OrderBy(c => c.Id, StringComparer.Ordinal))
            {
                Attack aimed;
                if (!Kinds.ContainsKey(c.Id)) throw new InvalidOperationException("No kind of fix is named for " + c.Id);
                if (!c.Attacks.TryGetValue("aimed", out aimed) || aimed.Written == null) throw new InvalidOperationException("Attack " + c.Id + " again: its sentences aren't recorded.");
                var written = new HashSet<string>(aimed.Written, StringComparer.Ordinal);
                foreach (var text in c.Silent.Concat(c.Misfires.Select(m => (Newtonsoft.Json.Linq.JToken)m)).Select(t => Sentence.Of(t).Text))
                    if (written.Contains(Cases.Hash(text))) passages.Add(Passage.Sentence("a" + passages.Count.ToString("00000"), c.Id, text));
            }
            return passages;
        }

        public static void Write(string repo, List<List<Outcome>> natural, List<Outcome> aimed)
        {
            var lines = natural.SelectMany(r => r).SelectMany(o => o.FixRows).Where(f => f.Changes.Count > 0).ToList();
            var keys = lines.Select(f => Tuple.Create(Key(f), f.Source))
                .Concat(aimed.SelectMany(o => o.FixRows).Select(f => Tuple.Create(Key(f), f.Source))).ToList();
            // Every check and kind is measured against its aimed sentences, whether or not it showed up.
            foreach (var check in Kinds.Keys) keys.Add(Tuple.Create(check, FixConfidence.Check));
            foreach (var kind in Kinds.Values.SelectMany(k => k))
                foreach (var source in new[] { FixConfidence.Proof, FixConfidence.Chosen, FixConfidence.Split })
                    keys.Add(Tuple.Create(kind, source));

            var rows = new List<FixMeasure>();
            foreach (var key in keys.Distinct().OrderBy(k => k.Item2, StringComparer.Ordinal).ThenBy(k => k.Item1, StringComparer.Ordinal))
            {
                var check = key.Item2 == FixConfidence.Check;
                var at = aimed.Where(o => check ? o.Passage.Topic == key.Item1 : Kinds[o.Passage.Topic].Contains(key.Item1)).ToList();
                var mine = lines.Where(f => Key(f) == key.Item1 && f.Source == key.Item2).ToList();
                var row = new FixMeasure
                {
                    Kind = key.Item1, Source = key.Item2, Aimed = at.Count,
                    Left = at.Count(o => !o.FixRows.Any(f => Key(f) == key.Item1 && f.Source == key.Item2)),
                    Total = (int)Math.Round((double)mine.Count / natural.Count),
                    Right = (int)Math.Round((double)mine.Count(f => f.Right) / natural.Count)
                };
                if (row.Total > 0 || row.Aimed > 0) rows.Add(row);
            }
            var text = rows.Select(r => "    {\"kind\": \"" + r.Kind + "\", \"source\": \"" + r.Source + "\", \"right\": " + r.Right + ", \"total\": " + r.Total
                                        + ", \"left\": " + r.Left + ", \"aimed\": " + r.Aimed + "}");
            File.WriteAllText(Path.Combine(repo, "src", "FlareAI.Core", "Actions", "fix-confidence.json"),
                "{\n  \"from\": \"FlareAI.Bench grammar --split natural --runs " + natural.Count + " --confidence\",\n  \"provisional\": \"real-text counts from the natural set\",\n  \"rows\": [\n"
                + string.Join(",\n", text.ToArray()) + "\n  ]\n}\n");

            FixConfidence.Table = rows;
            Console.WriteLine("kind or check                        source  right/total  left/aimed  shown as");
            foreach (var r in rows)
            {
                var kind = r.Source == FixConfidence.Check ? Kinds[r.Kind][0] : r.Kind;
                var level = FixConfidence.Level(kind, r.Source, null, r.Source == FixConfidence.Check ? r.Kind : null);
                Console.WriteLine("{0,-36} {1,-7} {2,4}/{3,-4}   {4,4}/{5,-4}  {6}", r.Kind, r.Source, r.Right, r.Total, r.Left, r.Aimed, level);
            }
        }

        private static string Key(FixLine f) { return f.Source == FixConfidence.Check ? f.Check : f.Kind; }

        /// <summary>What High alone, and High with Medium, would do to these passages.</summary>
        public static void Levels(List<Outcome> outcomes)
        {
            foreach (var least in new[] { FixLevel.High, FixLevel.Medium })
            {
                var errors = 0;
                var fixedCount = 0;
                var wrong = 0;
                var rows = 0;
                foreach (var o in outcomes)
                {
                    var changes = o.FixRows.Where(f => f.Level >= least).SelectMany(f => f.Changes)
                        .GroupBy(c => c.Key).Select(g => g.First()).Select(c => new Change { Start = c.Start, End = c.End, Text = c.Text })
                        .OrderBy(c => c.Start).ToList();
                    rows += o.FixRows.Count(f => f.Level >= least);
                    fixedCount += ChangeScore.Score(o.Passage, changes).Count(e => !e.Optional);
                    errors += o.Passage.Errors.Count(e => !e.Optional);
                    wrong += changes.Count(c => c.Class != "fix" && c.Class != "optional");
                }
                var words = Math.Max(1, outcomes.Sum(o => o.Passage.Words));
                Console.WriteLine("level {0,-16} fixed {1} of {2} = {3:0.0}% | wrong/1000 {4:0.000} | lines {5}",
                    least == FixLevel.High ? "High" : "High and Medium", fixedCount, errors, 100.0 * fixedCount / Math.Max(1, errors), 1000.0 * wrong / words, rows);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using FlareAI.Core.Editing;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Actions
{
    /// <summary>How sure Fix Grammar is of a fix. Hidden is only for what the writer's own choices turned off.</summary>
    public enum FixLevel { Hidden, Low, Medium, High }

    /// <summary>One line of the Fix Grammar list.</summary>
    public sealed class FixRow
    {
        public Suggestion Change { get; internal set; }
        public string Kind { get { return Change.Kind; } }
        public FixLevel Level { get; internal set; }
    }

    /// <summary>What Fix Grammar found, as one list: the surest first, then the order of the topic.</summary>
    public sealed class FixList
    {
        public List<FixRow> Rows { get; private set; } = new List<FixRow>();
        public List<FixRow> Hidden { get; private set; } = new List<FixRow>();

        /// <summary>How many were found under the level the writer asked to see.</summary>
        public int Below { get; private set; }

        /// <summary>The kinds the writer's own choices took off the list, among those found this time.</summary>
        public List<string> LearnedAway { get; private set; } = new List<string>();

        public static FixList Of(RewriteProposal proposal, ISpelling spelling, FixCounts counts = null, Func<Suggestion, bool> stopped = null,
                                 FixLevel shown = FixLevel.Low)
        {
            var proven = Proven(proposal, spelling).ToList();
            proposal.Proven.Clear();
            proposal.Proven.AddRange(proven);
            var all = proposal.Suggestions.Concat(proven).ToList();
            var list = new FixList();
            foreach (var change in all.OrderBy(s => Order(proposal, s)).ThenBy(s => s.Edits[0].Start))
            {
                var level = FixConfidence.Level(change.Kind, change.Source, counts, change.Check);
                var row = new FixRow { Change = change, Level = level };
                if (stopped != null && stopped(change)) list.Hidden.Add(row);
                else if (level == FixLevel.Hidden)
                {
                    list.Hidden.Add(row);
                    if (!list.LearnedAway.Contains(change.Kind)) list.LearnedAway.Add(change.Kind);
                }
                else if (level >= shown) list.Rows.Add(row);
                else list.Below++;
            }
            list.Rows = list.Rows.OrderByDescending(r => r.Level).ToList();
            return list;
        }

        // Elements in the order the topic has them.
        private static int Order(RewriteProposal proposal, Suggestion s)
        {
            var element = s.Edits[0].Element;
            var at = 0;
            foreach (System.Xml.XmlNode n in element.OwnerDocument.GetElementsByTagName("*"))
            {
                if (n == element) return at;
                at++;
            }
            return at;
        }

        /// <summary>The corrections as rows of their own, two that stand or fall together as one.</summary>
        private static IEnumerable<Suggestion> Proven(RewriteProposal proposal, ISpelling spelling)
        {
            var offered = new HashSet<TextEdit>(proposal.Suggestions.SelectMany(s => s.Edits.Concat(s.Corrections)));
            foreach (var element in proposal.Corrections.Where(c => !offered.Contains(c) && !proposal.Made.Contains(c)).GroupBy(c => c.Element))
            {
                var group = new List<TextEdit>();
                foreach (var edit in element.OrderBy(e => e.Start))
                {
                    if (group.Count > 0 && !Together(group[group.Count - 1], edit, spelling))
                    {
                        yield return Row(proposal, group, spelling);
                        group = new List<TextEdit>();
                    }
                    group.Add(edit);
                }
                if (group.Count > 0) yield return Row(proposal, group, spelling);
            }
        }

        // Edits of one word, or two changes of number or form a word apart that were made to agree.
        private static bool Together(TextEdit a, TextEdit b, ISpelling spelling)
        {
            var between = a.Original.Substring(a.Start + a.Length, Math.Max(0, b.Start - a.Start - a.Length));
            if (between.Length == 0) return true;
            var words = between.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));
            return words <= 1 && Agreeing(FixKind.Of(a, spelling)) && Agreeing(FixKind.Of(b, spelling));
        }

        private static bool Agreeing(string kind) { return kind == FixKind.Agreement || kind == FixKind.NounNumber || kind == FixKind.VerbForm; }

        private static Suggestion Row(RewriteProposal proposal, List<TextEdit> edits, ISpelling spelling)
        {
            var row = new Suggestion
            {
                Edits = edits.ToList(), Corrections = new List<TextEdit>(), Variables = Suggestions.Variables(edits[0].Element),
                Source = FixConfidence.Proof, Kind = FixKind.Of(edits, spelling)
            };
            row.Context = Suggestions.Context(row, proposal.Made);
            return row;
        }
    }

    /// <summary>The short term a writer knows for what a fix changes.</summary>
    public static class FixKind
    {
        public const string Agreement = "Agreement", VerbForm = "Verb form", NounNumber = "Noun number";

        public static readonly string[] All =
        {
            Agreement, "Apostrophe", "Article", "Capital", "Comma", "End mark", "Extra word", "Hyphen", "Missing word",
            NounNumber, "Punctuation", "Spacing", "Spelling", VerbForm, "Word choice", "Word order"
        };

        internal static string Of(IList<TextEdit> edits, ISpelling spelling)
        {
            var kinds = edits.Select(e => Of(e, spelling)).ToList();
            return kinds.FirstOrDefault(k => k != "Capital") ?? kinds[0];
        }

        // One for "this" and "that", less one for "these" and "those", nothing for any other word.
        private static int Number(string word)
        {
            word = word.Trim().ToLowerInvariant();
            return word == "this" || word == "that" ? 1 : word == "these" || word == "those" ? -1 : 0;
        }

        internal static string Of(TextEdit edit, ISpelling spelling)
        {
            var type = GrammarEdit.TypeOf(edit.Original, new TextChange { Start = edit.Start, End = edit.Start + edit.Length, Text = edit.Text }, spelling);
            var was = edit.Original.Substring(edit.Start, edit.Length);
            if (type == "spacing" && (was + edit.Text).IndexOf('-') >= 0) return "Hyphen";
            // "This are" made "These are" is made to agree, though no noun or verb changed.
            if (Number(was) * Number(edit.Text) < 0) return Agreement;
            switch (type)
            {
                case "punct-comma": return "Comma";
                case "punct-period":
                case "punct-question":
                case "punct-exclamation": return "End mark";
                case "punct-hyphen": return "Hyphen";
                case "punct-apostrophe":
                case "apostrophe": return "Apostrophe";
                case "capital": return "Capital";
                case "spacing": return "Spacing";
                case "spelling": return "Spelling";
                case "article-added":
                case "subject-added":
                case "word-added":
                case "words-added": return "Missing word";
                case "article-removed":
                case "word-removed": return "Extra word";
                case "article-replaced": return "Article";
                case "verb-number": return Agreement;
                case "noun-number": return NounNumber;
                case "verb-form": return VerbForm;
                case "reorder": return "Word order";
                default: return type.StartsWith("punct-", StringComparison.Ordinal) ? "Punctuation" : "Word choice";
            }
        }
    }

    /// <summary>One line of the confidence table: what was measured of one kind of fix from one source.</summary>
    public sealed class FixMeasure
    {
        /// <summary>A kind, or for a change a check also found, the check's rule id.</summary>
        public string Kind, Source;
        /// <summary>How many judged changes on real text were right.</summary>
        public int Right, Total;
        /// <summary>How many correct sentences written to draw such a change were left alone.</summary>
        public int Left, Aimed;
    }

    /// <summary>
    /// How sure Fix Grammar is of a fix, from the table the bench writes (FlareAI.Bench grammar-confidence): how often
    /// such a fix was right on real text, and how often a correct sentence written to draw one was left alone. The writer's
    /// own choices are blended in.
    /// </summary>
    public static class FixConfidence
    {
        /// <summary>Why a fix is on the list: proven, picked both times by the blind choice, picked only once, or found by a check.</summary>
        public const string Proof = "proof", Chosen = "chosen", Split = "split", Check = "check";

        internal const double High = 0.95, HighAtLeast = 0.90, HighLeft = 0.98, Medium = 0.70, MediumLeft = 0.80;
        // How many judged changes of the source's own rate stand behind each kind, and how many the shipped rate weighs.
        internal const int Smoothing = 10, PriorWeight = 40, FewestChoices = 10;
        // A kind judged fewer times than this is thin: what little was seen can't take it above Low.
        public const int Thin = 30;

        private static List<FixMeasure> _table;

        /// <summary>The table shipped with the plugin, unless a test gives its own.</summary>
        internal static List<FixMeasure> Table
        {
            get
            {
                if (_table != null) return _table;
                using (var stream = typeof(FixConfidence).Assembly.GetManifestResourceStream("FlareAI.Core.Actions.fix-confidence.json"))
                using (var reader = new System.IO.StreamReader(stream))
                    return _table = JObject.Parse(reader.ReadToEnd())["rows"].Select(r => new FixMeasure
                    {
                        Kind = (string)r["kind"], Source = (string)r["source"], Right = (int)r["right"], Total = (int)r["total"],
                        Left = (int?)r["left"] ?? 0, Aimed = (int?)r["aimed"] ?? 0
                    }).ToList();
            }
            set { _table = value; }
        }

        public static FixLevel Level(string kind, string source, FixCounts counts, string check = null)
        {
            var key = source == Check && check != null ? check : kind;
            var row = Table.FirstOrDefault(r => r.Source == source && r.Kind == key);
            var same = Table.Where(r => r.Source == source).ToList();
            var all = same.Sum(r => r.Total);
            var usual = all == 0 ? 0 : (double)same.Sum(r => r.Right) / all;
            var right = row == null ? 0 : row.Right;
            var total = row == null ? 0 : row.Total;
            var rate = all == 0 ? 0 : (right + Smoothing * usual) / (total + Smoothing);
            var measured = total == 0 ? 0 : (double)right / total;
            var shipped = rate;

            int changed, ignored;
            if (counts != null && counts.Get(kind, source, out changed, out ignored) && changed + ignored >= FewestChoices)
            {
                rate = (rate * PriorWeight + changed) / (PriorWeight + changed + ignored);
                measured = (measured * PriorWeight + changed) / (PriorWeight + changed + ignored);
                right += changed;
                total += changed + ignored;
            }

            // Nothing aimed at it, so nothing says a correct sentence would be left alone.
            var left = row == null || row.Aimed == 0 ? 0 : (double)row.Left / row.Aimed;
            // The writer's choices have halved the rate the kind shipped with.
            if (rate < shipped / 2) return FixLevel.Hidden;
            if (total < Thin) return FixLevel.Low;
            if (measured >= High && LowerEnd(right, total) > HighAtLeast && left >= HighLeft) return FixLevel.High;
            return rate >= Medium && left >= MediumLeft ? FixLevel.Medium : FixLevel.Low;
        }

        /// <summary>The low end of the 95% interval of a rate (Wilson).</summary>
        internal static double LowerEnd(int right, int total)
        {
            if (total == 0) return 0;
            const double z = 1.96;
            var p = (double)right / total;
            return (p + z * z / (2 * total) - z * Math.Sqrt((p * (1 - p) + z * z / (4 * total)) / total)) / (1 + z * z / total);
        }
    }
}

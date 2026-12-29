using System;
using System.Collections.Generic;
using System.Linq;
using FlareAI.Core.Editing;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Actions
{
    /// <summary>How sure Fix Grammar is of a fix. A fix under Medium isn't shown.</summary>
    public enum FixLevel { Hidden, Medium, High }

    /// <summary>One line of the Fix Grammar list.</summary>
    public sealed class FixRow
    {
        public Suggestion Change { get; internal set; }
        public string Kind { get { return Change.Kind; } }
        public FixLevel Level { get; internal set; }
    }

    /// <summary>Everything Fix Grammar found, as one list: the surest first, then the order of the topic.</summary>
    public sealed class FixList
    {
        public List<FixRow> Rows { get; private set; } = new List<FixRow>();
        public List<FixRow> Hidden { get; private set; } = new List<FixRow>();

        /// <summary>The kinds the writer's own choices took off the list, among those found this time.</summary>
        public List<string> LearnedAway { get; private set; } = new List<string>();

        public static FixList Of(RewriteProposal proposal, ISpelling spelling, FixCounts counts = null, Func<Suggestion, bool> stopped = null)
        {
            var proven = Proven(proposal, spelling).ToList();
            proposal.Proven.Clear();
            proposal.Proven.AddRange(proven);
            var all = proposal.Suggestions.Concat(proven).ToList();
            var list = new FixList();
            foreach (var change in all.OrderBy(s => Order(proposal, s)).ThenBy(s => s.Edits[0].Start))
            {
                var level = FixConfidence.Level(change.Kind, change.Source, counts);
                var row = new FixRow { Change = change, Level = level };
                if (stopped != null && stopped(change)) list.Hidden.Add(row);
                else if (level == FixLevel.Hidden)
                {
                    list.Hidden.Add(row);
                    if (FixConfidence.Level(change.Kind, change.Source, null) != FixLevel.Hidden && !list.LearnedAway.Contains(change.Kind)) list.LearnedAway.Add(change.Kind);
                }
                else list.Rows.Add(row);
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

        internal static string Of(TextEdit edit, ISpelling spelling)
        {
            var type = GrammarEdit.TypeOf(edit.Original, new TextChange { Start = edit.Start, End = edit.Start + edit.Length, Text = edit.Text }, spelling);
            var was = edit.Original.Substring(edit.Start, edit.Length);
            if (type == "spacing" && (was + edit.Text).IndexOf('-') >= 0) return "Hyphen";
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

    /// <summary>
    /// How often fixes of a kind and source were right on the natural set, from the table the bench writes
    /// (FlareAI.Bench grammar --confidence), blended with the writer's own choices.
    /// </summary>
    public static class FixConfidence
    {
        /// <summary>Why a fix is on the list: proven, picked both times by the blind choice, picked only once, or found by a check.</summary>
        public const string Proof = "proof", Chosen = "chosen", Split = "split", Check = "check";

        internal const double High = 0.95, Medium = 0.70;
        // How many judged changes of the source's own rate stand behind each kind, and how many the shipped rate weighs.
        internal const int Smoothing = 10, PriorWeight = 40, FewestChoices = 10;

        private static List<Tuple<string, string, int, int>> _table;

        private static List<Tuple<string, string, int, int>> Table
        {
            get
            {
                if (_table != null) return _table;
                using (var stream = typeof(FixConfidence).Assembly.GetManifestResourceStream("FlareAI.Core.Actions.fix-confidence.json"))
                using (var reader = new System.IO.StreamReader(stream))
                    return _table = JObject.Parse(reader.ReadToEnd())["rows"]
                        .Select(r => Tuple.Create((string)r["kind"], (string)r["source"], (int)r["right"], (int)r["total"])).ToList();
            }
        }

        /// <summary>The share of this kind and source that was right, leaning on the source's rate where there are few.</summary>
        public static double Shipped(string kind, string source)
        {
            var same = Table.Where(r => r.Item2 == source).ToList();
            var total = same.Sum(r => r.Item4);
            var rate = total == 0 ? Medium : (double)same.Sum(r => r.Item3) / total;
            var row = same.FirstOrDefault(r => r.Item1 == kind);
            var shipped = ((row == null ? 0 : row.Item3) + Smoothing * rate) / ((row == null ? 0 : row.Item4) + Smoothing);
            return source == Proof ? Math.Max(High, shipped) : shipped;
        }

        public static FixLevel Level(string kind, string source, FixCounts counts)
        {
            var rate = Shipped(kind, source);
            int changed, ignored;
            if (counts != null && counts.Get(kind, source, out changed, out ignored) && changed + ignored >= FewestChoices)
                rate = (rate * PriorWeight + changed) / (PriorWeight + changed + ignored);
            return rate >= High ? FixLevel.High : rate >= Medium ? FixLevel.Medium : FixLevel.Hidden;
        }
    }
}

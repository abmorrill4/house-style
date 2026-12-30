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
                var level = FixConfidence.Level(change, counts);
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
            row.From = Suggestions.From(proposal, edits, row.Kind);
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

    /// <summary>One source of a change: the check that proposed it, or its kind when none did, and the route that confirmed it.</summary>
    internal sealed class FixSource
    {
        public string Key, Route;
    }

    /// <summary>One line of the confidence table: what was measured of one source.</summary>
    public sealed class FixMeasure
    {
        /// <summary>The id of the check that proposed the change, or its kind when none did, and the route that confirmed it.</summary>
        public string Kind, Source;
        /// <summary>How many judged changes on real text were right.</summary>
        public int Right, Total;
        /// <summary>How many correct sentences written to draw such a change were left alone.</summary>
        public int Left, Aimed;
    }

    /// <summary>
    /// How sure Fix Grammar is of a fix, from the table the bench writes (FlareAI.Bench grammar-confidence). Each source,
    /// the check that proposed a change together with the route that confirmed it, is judged on its own record only: how
    /// often its changes were right on real text, and how often a correct sentence written to draw one was left alone. The
    /// writer's own choices can lower or hide a fix, never raise it.
    /// </summary>
    public static class FixConfidence
    {
        /// <summary>Why a fix is on the list: proven, picked both times by the blind choice, picked only once, or found by a check.</summary>
        public const string Proof = "proof", Chosen = "chosen", Split = "split", Check = "check";

        /// <summary>How a proven change was confirmed. The other routes are <see cref="Chosen"/> and <see cref="Split"/>.</summary>
        public const string Checked = "checked", Listed = "listed", Mechanical = "mechanical", Proved = "proved";

        internal static readonly string[] Routes = { Checked, Listed, Mechanical, Proved, Chosen, Split };

        internal const double High = 0.95, HighAtLeast = 0.90, HighLeft = 0.98, Medium = 0.70, MediumLeft = 0.80;
        // How many judged changes the shipped rate weighs against the writer's choices.
        internal const int PriorWeight = 40, FewestChoices = 10;
        // A source judged fewer times than this is thin: what little was seen can't take it above Low.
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

        /// <summary>The level of a change: that of the least trusted source any part of it has.</summary>
        public static FixLevel Level(Suggestion change, FixCounts counts)
        {
            return change.From == null || change.From.Count == 0
                ? Level(change.Kind, change.Source, counts, change.Check)
                : Level(change.From, counts, change.Kind, change.Source);
        }

        internal static FixLevel Level(IEnumerable<FixSource> from, FixCounts counts, string kind, string source)
        {
            return from.Min(f => Of(f.Key, f.Route, counts, kind, source));
        }

        public static FixLevel Level(string kind, string source, FixCounts counts, string check = null)
        {
            return Of(check ?? kind, source, counts, kind, source);
        }

        private static FixLevel Of(string key, string route, FixCounts counts, string kind, string source)
        {
            var row = Table.FirstOrDefault(r => r.Source == route && r.Kind == key);
            var right = row == null ? 0 : row.Right;
            var total = row == null ? 0 : row.Total;
            var measured = total == 0 ? 0 : (double)right / total;
            // Nothing aimed at it, so nothing says a correct sentence would be left alone.
            var left = row == null || row.Aimed == 0 ? 0 : (double)row.Left / row.Aimed;
            var level = total < Thin ? FixLevel.Low
                : measured >= High && LowerEnd(right, total) > HighAtLeast && left >= HighLeft ? FixLevel.High
                : LowerEnd(right, total) >= Medium && left >= MediumLeft ? FixLevel.Medium : FixLevel.Low;

            int changed, ignored;
            if (counts == null || !counts.Get(kind, source, out changed, out ignored) || changed + ignored < FewestChoices) return level;
            var shipped = total == 0 ? 0.5 : measured;
            var now = (shipped * PriorWeight + changed) / (PriorWeight + changed + ignored);
            // The writer's choices have halved the rate the source shipped with.
            if (now < shipped / 2) return FixLevel.Hidden;
            return now < Medium ? FixLevel.Low : level;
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

    /// <summary>
    /// The rows the writer ignored since Flare was started, so that Fix Grammar run again on the same text doesn't list
    /// them. Kept in memory only.
    /// </summary>
    public static class FixIgnored
    {
        // A change and the paragraph it was ignored in, so that it can be found again after words around it change.
        private sealed class Ignored
        {
            public string Path, Paragraph, Was, Now;
            public int Start;
        }

        private sealed class Word
        {
            public int At;
            public string Text;
        }

        private static readonly List<Ignored> List = new List<Ignored>();

        public static void Add(string path, Suggestion change)
        {
            lock (List)
                List.AddRange(change.Edits.Select(e => new Ignored
                {
                    Path = path ?? "", Paragraph = e.Original, Start = e.Start, Was = e.Original.Substring(e.Start, e.Length), Now = e.Text
                }));
        }

        /// <summary>Whether every edit of the change is one the writer ignored, at the same place in its paragraph.</summary>
        public static bool Has(string path, Suggestion change)
        {
            lock (List)
                return change.Edits.All(e => List.Any(i => i.Path == (path ?? "") && i.Now == e.Text && i.Was.Length == e.Length &&
                    string.CompareOrdinal(i.Was, 0, e.Original, e.Start, e.Length) == 0 && SamePlace(i, e.Original, e.Start)));
        }

        public static void Clear() { lock (List) List.Clear(); }

        // Lines the two paragraphs up word by word and asks whether the ignored place lands on this one.
        private static bool SamePlace(Ignored ignored, string paragraph, int start)
        {
            if (ignored.Paragraph == paragraph) return ignored.Start == start;
            var was = Words(ignored.Paragraph);
            var now = Words(paragraph);
            var to = Match(was, now);
            // Another paragraph with the same change in it: most of the words are not shared.
            if (to.Count(j => j >= 0) * 2 < System.Math.Max(was.Count, now.Count)) return false;
            var end = ignored.Start + ignored.Was.Length;
            var inside = Enumerable.Range(0, was.Count).Where(i => was[i].At < end && was[i].At + was[i].Text.Length > ignored.Start).ToList();
            // A change to words is at this place when those words are the same ones.
            if (inside.Count > 0)
                return inside.All(i => to[i] >= 0) && now[to[inside[0]]].At + (ignored.Start - was[inside[0]].At) == start;
            // A change between words is when the word before it or after it is.
            var before = was.FindLastIndex(w => w.At <= ignored.Start);
            var after = was.FindIndex(w => w.At >= ignored.Start);
            return new[] { before, after }.Any(i => i >= 0 && to[i] >= 0 && now[to[i]].At + (ignored.Start - was[i].At) == start);
        }

        private static List<Word> Words(string text)
        {
            return System.Text.RegularExpressions.Regex.Matches(text, @"\w+(?:['\u2019]\w+)*|[^\w\s]")
                .Cast<System.Text.RegularExpressions.Match>().Select(m => new Word { At = m.Index, Text = m.Value }).ToList();
        }

        // For each word of one, the word of the other it is, or -1: the longest run of words the two keep in order.
        private static int[] Match(List<Word> was, List<Word> now)
        {
            var length = new int[was.Count + 1, now.Count + 1];
            for (var i = was.Count - 1; i >= 0; i--)
                for (var j = now.Count - 1; j >= 0; j--)
                    length[i, j] = was[i].Text == now[j].Text ? length[i + 1, j + 1] + 1 : System.Math.Max(length[i + 1, j], length[i, j + 1]);
            var to = Enumerable.Repeat(-1, was.Count).ToArray();
            for (int i = 0, j = 0; i < was.Count && j < now.Count;)
                if (was[i].Text == now[j].Text) to[i++] = j++;
                else if (length[i + 1, j] >= length[i, j + 1]) i++;
                else j++;
            return to;
        }
    }
}

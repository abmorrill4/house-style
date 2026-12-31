using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// One change to an element's text, placed in the text as it was when the change was proposed, so it can still be found
    /// after other changes around it are made.
    /// </summary>
    public sealed class TextEdit
    {
        /// <summary>The paragraph, list item, cell or heading.</summary>
        public XmlElement Element { get; set; }
        /// <summary>The element's text as the writer read it when the change was proposed.</summary>
        public string Original { get; set; }
        public int Start { get; set; }
        public int Length { get; set; }
        public string Text { get; set; }
    }

    /// <summary>A change Fix Grammar offers and doesn't make itself: the writer applies it or ignores it.</summary>
    public sealed class Suggestion
    {
        /// <summary>The one change, or the changes that can't be made one without the other.</summary>
        public List<TextEdit> Edits { get; set; }
        /// <summary>The corrections the suggestion can't be made without, made with it if they haven't been yet.</summary>
        internal List<TextEdit> Corrections { get; set; }
        /// <summary>The variables in the element, by their place in its text as it was.</summary>
        internal SortedDictionary<int, string> Variables { get; set; }
        /// <summary>Why it is the writer's call.</summary>
        public string Reason { get; set; }
        /// <summary>What it changes, in a term a writer knows (<see cref="FixKind"/>).</summary>
        public string Kind { get; internal set; }
        /// <summary>Why it is on the list (<see cref="FixConfidence"/>).</summary>
        public string Source { get; internal set; }
        /// <summary>The check that also found it, when <see cref="Source"/> is a check.</summary>
        public string Check { get; internal set; }
        /// <summary>Where each part of the change came from. Its level is that of the least trusted.</summary>
        internal List<FixSource> From { get; set; }
        /// <summary>The sentence as it reads now, with the changes marked.</summary>
        public List<DiffSegment> Context { get; set; }
    }

    /// <summary>Sorts what Fix Grammar's answer asked for into corrections, suggestions and changes that aren't offered.</summary>
    internal static class Suggestions
    {
        private const string Lead = "The suggestion";
        private static readonly Regex SentenceBreak = new Regex(@"[.!?][)\]""'”’]*\s+(?=[^\s\p{Ll}])", RegexOptions.Compiled);

        internal const string PairNotOffered = "House Style left out a punctuation change because its other half couldn't be made. Make both changes yourself.";

        /// <summary>A run of the answer: what the topic had, what the answer asked for and what is written as a correction.</summary>
        internal sealed class Run
        {
            public XmlText Node;
            public string Old, Asked, Final;
            public CorrectionContext Context;
            /// <summary>What the no-AI checks found in <see cref="Old"/>.</summary>
            public IList<GrammarFinding> Checks;
            /// <summary>The changes the blind choice didn't pick both times (<see cref="GrammarEvidence.Key"/>).</summary>
            public ICollection<string> Unpassed;
            /// <summary>The route that made each change of <see cref="Final"/> a correction (<see cref="GrammarEvidence.Routes"/>).</summary>
            public IDictionary<string, string> Routes;
            public string Id;
        }

        /// <summary>Where one edit of the answer came from.</summary>
        internal sealed class Origin
        {
            /// <summary>The checks that found something there.</summary>
            public List<string> Checks = new List<string>();
            /// <summary>Whether one of them proposed this very change.</summary>
            public bool Proposed;
            public string Route;
        }

        private static Origin OriginOf(Run run, int start, int length, string text, string route)
        {
            var origin = new Origin { Route = route };
            var changed = run.Old.Remove(start, length).Insert(start, text);
            foreach (var f in run.Checks ?? new List<GrammarFinding>())
            {
                var touching = length == 0 || f.Length == 0;
                if (touching ? f.Start > start + length || start > f.Start + f.Length : f.Start >= start + length || start >= f.Start + f.Length) continue;
                origin.Checks.Add(f.RuleId);
                origin.Proposed |= run.Old.Remove(f.Start, f.Length).Insert(f.Start, f.Replacement) == changed;
            }
            return origin;
        }

        /// <summary>The sources of a line that makes these edits: each check there, and the line's kind where no check proposed the edit.</summary>
        internal static List<FixSource> From(RewriteProposal proposal, IEnumerable<TextEdit> edits, string kind)
        {
            var sources = new List<FixSource>();
            foreach (var edit in edits)
            {
                Origin origin;
                if (!proposal.Origins.TryGetValue(edit, out origin)) origin = new Origin { Route = "unknown" };
                foreach (var key in origin.Checks.Concat(origin.Proposed ? new string[0] : new[] { kind }))
                    if (!sources.Any(s => s.Key == key && s.Route == origin.Route)) sources.Add(new FixSource { Key = key, Route = origin.Route });
            }
            return sources;
        }

        private sealed class Held
        {
            public Run Run;
            public int[] Chunk;                  // [oa, ob, pa, pb] in the tokens of Old and Asked
            public bool Dependent, Pair;
            public TextEdit Edit;
            public Held With;                    // the change before it that it can't be made without
        }

        /// <summary>
        /// Adds to <paramref name="proposal"/> the corrections and suggestions the runs make, and to its Held lines the
        /// changes that aren't offered.
        /// </summary>
        /// <param name="unwritable">The line saying why Flare can't write this change to the run, or null when it can.</param>
        internal static void Sort(IList<Run> runs, IList<string> terms, ISpelling spelling, RewriteProposal proposal,
                                  Func<XmlText, string, string, string> unwritable)
        {
            var held = new List<Held>();
            foreach (var run in runs)
            {
                var place = Place.Of(run.Node);
                if (place == null) continue;
                var a = WordDiff.Tokens(run.Old);
                var made = WordDiff.Tokens(run.Final);
                var b = WordDiff.Tokens(run.Asked);
                if ((long)a.Count * Math.Max(b.Count, made.Count) > WordDiff.MaxCells)
                {
                    if (run.Final != run.Asked) Say(proposal, "House Style left out a change that rewrites more than a sentence. Make that change yourself.");
                    continue;
                }
                var written = WordDiff.Chunks(a, made, true);
                foreach (var c in written)
                {
                    int start = Offset(a, c[0]), length = Offset(a, c[1]) - Offset(a, c[0]);
                    var now = Join(made, c[2], c[3]);
                    var edit = place.Edit(start, length, now);
                    proposal.Corrections.Add(edit);
                    string route;
                    if (run.Routes == null || !run.Routes.TryGetValue(GrammarEvidence.Key(run.Id, Join(made, 0, c[2]), now), out route)) route = "unknown";
                    proposal.Origins[edit] = OriginOf(run, start, length, now, route);
                }
                if (run.Final == run.Asked) continue;

                var movedWords = Corrections.Moved(run.Old, run.Asked);
                var movedMarks = Corrections.MarksMoved(run.Old, run.Asked);
                var raw = WordDiff.Chunks(a, b, true);
                // Each change is judged by itself. Changes to neighbouring words stay one, as "one minute" to "two minutes" does,
                // and so do two a correction reaches across.
                var changes = MeaningGuard.Together(a, b, raw.Select(c => (int[])c.Clone()).ToList()).SelectMany(g =>
                {
                    var parts = raw.Where(c => c[0] >= g[0] && c[1] <= g[1] && c[2] >= g[2] && c[3] <= g[3]).ToList();
                    if (parts.Any(c => Written(a, made, written, c[0], c[1]) == null)) return new List<int[]> { g };
                    var apart = new List<int[]>();
                    var words = false;
                    foreach (var c in parts)
                    {
                        var rewords = Rewords(Join(a, c[0], c[1]), Join(b, c[2], c[3]), spelling);
                        if (words && rewords) { apart[apart.Count - 1][1] = c[1]; apart[apart.Count - 1][3] = c[3]; }
                        else apart.Add((int[])c.Clone());
                        words = rewords;
                    }
                    return apart;
                }).ToList();
                Held last = null;
                foreach (var g in changes)
                {
                    var was = Join(a, g[0], g[1]);
                    var now = Join(b, g[2], g[3]);
                    var got = Written(a, made, written, g[0], g[1]);
                    if (got == now) continue;            // a correction
                    if (got != was)
                    {
                        Say(proposal, "House Style left out part of a change at \"" + was.Trim() + "\". Check that text yourself.");
                        continue;
                    }

                    var only = Join(a, 0, g[0]) + now + Join(a, g[1], a.Count);
                    var technical = Corrections.Technical(MeaningGuard.SpacedAfterMarks(run.Old, only), only, "House Style left out one change because the suggested wording");
                    if (technical != null) { Say(proposal, technical); continue; }
                    var cannot = unwritable(run.Node, run.Old, only);
                    if (cannot != null) { Say(proposal, cannot); continue; }

                    var pair = PairMarks(was) != PairMarks(now);
                    var one = new Held
                    {
                        Run = run, Chunk = g, Pair = pair, Edit = place.Edit(Offset(a, g[0]), was.Length, now),
                        Dependent = pair || movedMarks && Corrections.MarkChanges(was, now).Count > 0 ||
                                    Corrections.Tokens(was).Concat(Corrections.Tokens(now)).Any(t => movedWords.Contains(t.Key))
                    };
                    var unpassed = run.Unpassed != null && run.Unpassed.Contains(GrammarEvidence.Key(run.Id, run.Old.Substring(0, Offset(a, g[0])), now));
                    proposal.Origins[one.Edit] = OriginOf(run, Offset(a, g[0]), was.Length, now, unpassed ? FixConfidence.Split : FixConfidence.Chosen);
                    if (last != null && Tied(Join(a, last.Chunk[0], last.Chunk[1]), Join(b, last.Chunk[2], last.Chunk[3]),
                                             Join(a, last.Chunk[1], g[0]), was, now)) one.With = last;
                    held.Add(last = one);
                }
            }

            // Changes that depend on each other are one suggestion: within a run for a move, within an element for a pair.
            var groups = new List<List<Held>>();
            foreach (var h in held)
            {
                var group = groups.FirstOrDefault(x => x.Contains(h.With)) ?? (h.Dependent
                    ? groups.FirstOrDefault(x => x[0].Dependent && (x[0].Run == h.Run || h.Pair && x.Any(o => o.Pair) && x[0].Edit.Element == h.Edit.Element))
                    : null);
                if (group == null) groups.Add(new List<Held> { h });
                else group.Add(h);
            }

            var offered = new List<List<Held>>();
            foreach (var group in groups)
            {
                if (group.Any(h => h.Pair))
                {
                    var element = group[0].Edit.Element;
                    if (!Balanced(proposal.Corrections.Where(e => e.Element == element).ToList(), Edits(group)))
                    {
                        Say(proposal, PairNotOffered);
                        continue;
                    }
                    proposal.Held.Remove(PairNotOffered);
                }
                offered.Add(group);
            }

            foreach (var group in offered.OrderBy(g => g.Min(h => h.Edit.Start)).GroupBy(g => g[0].Edit.Element).SelectMany(g => g))
            {
                var edits = Edits(group);
                var suggestion = new Suggestion
                {
                    Edits = edits, Reason = Reason(group, terms, spelling), Variables = Variables(edits[0].Element),
                    Kind = FixKind.Of(edits, spelling), Source = SourceOf(group, out var check), Check = check,
                    // A pair balances only with the half that is already a correction.
                    Corrections = group.Any(h => h.Pair)
                        ? proposal.Corrections.Where(c => c.Element == edits[0].Element && PairMarks(c.Text) != PairMarks(c.Original.Substring(c.Start, c.Length))).ToList()
                        : new List<TextEdit>()
                };
                suggestion.Context = Context(suggestion, new List<TextEdit>());
                suggestion.From = From(proposal, suggestion.Edits.Concat(suggestion.Corrections), suggestion.Kind);
                proposal.Suggestions.Add(suggestion);
            }
        }

        // A check's finding outranks the choice: it is what was judged when the table was made.
        private static string SourceOf(List<Held> group, out string check)
        {
            check = null;
            var split = false;
            foreach (var h in group)
            {
                var a = WordDiff.Tokens(h.Run.Old);
                var start = Offset(a, h.Chunk[0]);
                var end = Offset(a, h.Chunk[1]);
                var found = h.Run.Checks == null ? null : h.Run.Checks.FirstOrDefault(f => f.Start <= end && start <= f.Start + f.Length);
                if (found != null)
                {
                    check = found.RuleId;
                    return FixConfidence.Check;
                }
                var now = Join(WordDiff.Tokens(h.Run.Asked), h.Chunk[2], h.Chunk[3]);
                split |= h.Run.Unpassed != null && h.Run.Unpassed.Contains(GrammarEvidence.Key(h.Run.Id, h.Run.Old.Substring(0, start), now));
            }
            return split ? FixConfidence.Split : FixConfidence.Chosen;
        }

        private static List<TextEdit> Edits(IEnumerable<Held> held) { return held.Select(h => h.Edit).OrderBy(e => e.Start).ToList(); }

        /// <summary>
        /// Whether two neighbouring changes are one fix: a mark that ends a sentence and the capital after it, or "a" turned
        /// to "an" and the word it was turned for.
        /// </summary>
        private static bool Tied(string was, string now, string between, string nextWas, string nextNow)
        {
            if (between.Any(char.IsLetterOrDigit)) return false;
            if (EndsSentence(was) != EndsSentence(now) && nextWas != nextNow && string.Equals(nextWas, nextNow, StringComparison.OrdinalIgnoreCase)) return true;
            var x = was.Trim().ToLowerInvariant();
            var y = now.Trim().ToLowerInvariant();
            return x == "a" && y == "an" || x == "an" && y == "a";
        }

        /// <summary>Whether the change is to which words there are, so that it may hang together with the word change beside it.</summary>
        private static bool Rewords(string was, string now, ISpelling spelling)
        {
            var type = GrammarEdit.TypeOf(was, now, "", spelling);
            return !type.StartsWith("punct-", StringComparison.Ordinal) && type != "capital" && type != "spacing" && type != "apostrophe" && type != "spelling";
        }

        private static bool EndsSentence(string text) { return text.IndexOfAny(new[] { '.', '!', '?' }) >= 0; }

        private static List<int> SentenceStarts(string text)
        {
            return SentenceBreak.Matches(text).Cast<Match>().Select(m => m.Index + m.Length).ToList();
        }

        /// <summary>
        /// Why the change is the writer's to decide: the warning of the meaning guard, what a no-AI check found there, or what
        /// kind of change it is.
        /// </summary>
        private static string Reason(List<Held> group, IList<string> terms, ISpelling spelling)
        {
            var run = group[0].Run;
            var a = WordDiff.Tokens(run.Old);
            var b = WordDiff.Tokens(run.Asked);
            var after = new StringBuilder();
            var at = 0;
            foreach (var g in group.Where(h => h.Run == run).Select(h => h.Chunk))
            {
                after.Append(Join(a, at, g[0])).Append(Join(b, g[2], g[3]));
                at = g[1];
            }
            after.Append(Join(a, at, a.Count));
            var why = MeaningGuard.Check(run.Old, after.ToString(), false, Lead, true, terms, run.Context);
            if (why != null) why = why.Replace(" Edit it yourself if that is meant.", "");
            if (why != null && why != Lead + " changes the punctuation." && why != Lead + " moves a word.") return why;

            if (group.Count > 1)
            {
                if (Corrections.Moved(run.Old, run.Asked).Count > 0) return Lead + " moves a word.";
                return Lead + (group.Any(h => h.With != null) && group.All(h => !h.Dependent) ? " starts a new sentence." : " changes the punctuation.");
            }
            var h1 = group[0];
            var start = Offset(a, h1.Chunk[0]);
            var end = Offset(a, h1.Chunk[1]);
            var found = run.Checks == null ? null : run.Checks.FirstOrDefault(f => f.Start <= end && start <= f.Start + f.Length);
            if (found != null) return found.Message;
            var was = Join(a, h1.Chunk[0], h1.Chunk[1]);
            var now = Join(b, h1.Chunk[2], h1.Chunk[3]);
            var type = GrammarEdit.TypeOf(run.Old, new TextChange { Start = start, End = end, Text = now }, spelling);
            var verb = Regex.Match(run.Old.Substring(end), @"^\s+(is|are|was|were|has|have)\b").Groups[1].Value;
            if (GrammarEvidence.IsDemonstrative(was.Trim()) && GrammarEvidence.IsDemonstrative(now.Trim()))
                return Lead + " changes \"" + was.Trim() + "\" to \"" + now.Trim() + "\" to agree with " + (verb.Length > 0 ? "\"" + verb + "\"." : "the noun.");
            return Lead + " " + Does(type, was, now) + ".";
        }

        // The words themselves, so that the writer sees what is wrong without comparing the two sentences.
        private static string Does(string type, string was, string now)
        {
            var from = "\"" + was.Trim() + "\"";
            var to = "\"" + now.Trim() + "\"";
            if (type.StartsWith("punct-", StringComparison.Ordinal))
            {
                var mark = type.Substring(6);
                if (mark == "exclamation" || mark == "question") mark += " mark";
                if (mark == "moved" || mark == "other") return "changes the punctuation";
                var added = now.Length > was.Length;
                if (now.Length == was.Length) return "changes the punctuation";
                return (added ? "adds " : "removes ") + (mark == "apostrophe" ? "an " : "a ") + mark;
            }
            var named = was.Trim().Length > 0 && now.Trim().Length > 0;
            switch (type)
            {
                case "capital": return "changes a capital";
                case "spacing": return "changes the spacing";
                case "apostrophe": return "changes an apostrophe";
                case "spelling": return named ? "corrects the spelling of " + from : "corrects a spelling";
                case "confused-word": return named ? "replaces " + from + " with " + to + ", which is easy to mix up" : "uses a word that is easy to mix up with this one";
                case "article-added": return "adds an article";
                case "article-removed": return "removes an article";
                case "article-replaced": return "changes an article";
                case "subject-added": return "adds a subject";
                case "word-added": return now.Trim().Length > 0 && was.Trim().Length == 0 ? "adds " + to : "adds a word";
                case "word-removed": return was.Trim().Length > 0 && now.Trim().Length == 0 ? "removes " + from : "removes a word";
                case "words-added": return "adds words";
                case "verb-number": return named ? "changes " + from + " to " + to + " to agree with the subject" : "changes whether the verb is singular or plural";
                case "noun-number": return named ? "changes " + from + " to " + to : "changes a noun between singular and plural";
                case "verb-form": return named ? "changes " + from + " to " + to : "changes the form of a word";
                case "reorder": return "moves a word";
                default: return named ? "replaces " + from + " with " + to : "replaces a word";
            }
        }

        private static bool Balanced(List<TextEdit> corrections, List<TextEdit> edits)
        {
            var original = edits[0].Original;
            var without = Corrections.Unpaired(Apply(original, corrections));
            var with = Corrections.Unpaired(Apply(original, corrections.Concat(edits)));
            return with.All(c => without.IndexOf(c) >= 0);
        }

        private static string Apply(string text, IEnumerable<TextEdit> edits)
        {
            var sb = new StringBuilder(text);
            foreach (var e in edits.OrderByDescending(e => e.Start).ThenByDescending(e => e.Length))
                sb.Remove(e.Start, e.Length).Insert(e.Start, e.Text);
            return sb.ToString();
        }

        /// <summary>The quote and bracket marks in the text, apostrophes inside words left out.</summary>
        private static string PairMarks(string text)
        {
            return string.Concat(WordDiff.Tokens(text).Where(t => t.Length == 1 && "()\"“”‘’'".IndexOf(t[0]) >= 0).ToArray());
        }

        /// <summary>What the corrections wrote over the old tokens [from, to); null when one of them reaches past either end.</summary>
        private static string Written(List<string> a, List<string> made, List<int[]> written, int from, int to)
        {
            var sb = new StringBuilder();
            var at = from;
            foreach (var c in written.Where(c => c[0] < to && c[1] > from || c[0] == c[1] && c[0] >= from && c[0] <= to))
            {
                if (c[0] < from || c[1] > to) return null;
                sb.Append(Join(a, at, c[0])).Append(Join(made, c[2], c[3]));
                at = c[1];
            }
            return sb.Append(Join(a, at, to)).ToString();
        }

        private static void Say(RewriteProposal proposal, string line)
        {
            if (!proposal.Held.Contains(line)) proposal.Held.Add(line);
        }

        private static int Offset(List<string> tokens, int index)
        {
            var o = 0;
            for (var i = 0; i < index; i++) o += tokens[i].Length;
            return o;
        }

        private static string Join(List<string> tokens, int from, int to) { return string.Concat(tokens.GetRange(from, to - from).ToArray()); }

        // ---- placing ------------------------------------------------------------------------------

        /// <summary>The element's text nodes as the writer reads them: deleted text left out.</summary>
        private static List<XmlCharacterData> Readable(XmlElement element)
        {
            var removed = TrackedChanges.RemoveIds(element.OwnerDocument);
            var nodes = new List<XmlCharacterData>();
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                {
                    // Flare keeps some spaces as CDATA, so XmlText alone loses them.
                    var text = c as XmlCharacterData;
                    if (text != null && c.NodeType != XmlNodeType.Comment) nodes.Add(text);
                    else if (c.NodeType == XmlNodeType.Element && !TrackedChanges.IsDeleted(c, removed)) walk(c);
                }
            };
            walk(element);
            return nodes;
        }

        private static string Text(List<XmlCharacterData> nodes) { return string.Concat(nodes.Select(n => n.Data).ToArray()); }

        /// <summary>A run's place in its element's text, before anything is written.</summary>
        private sealed class Place
        {
            private XmlElement _element;
            private string _original;
            private int _runAt;

            public static Place Of(XmlText run)
            {
                var element = IssuePlace.ElementOf(run);
                if (element == null) return null;
                var nodes = Readable(element);
                var at = nodes.IndexOf(run);
                if (at < 0) return null;
                return new Place { _element = element, _original = Suggestions.Text(nodes), _runAt = nodes.Take(at).Sum(n => n.Data.Length) };
            }

            public TextEdit Edit(int start, int length, string text)
            {
                return new TextEdit { Element = _element, Original = _original, Start = _runAt + start, Length = length, Text = text };
            }
        }

        /// <summary>The variables in an element by their place in its readable text.</summary>
        internal static SortedDictionary<int, string> Variables(XmlElement element)
        {
            var names = new SortedDictionary<int, string>();
            var removed = TrackedChanges.RemoveIds(element.OwnerDocument);
            var at = 0;
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                {
                    var e = c as XmlElement;
                    if (c is XmlCharacterData && c.NodeType != XmlNodeType.Comment) at += c.Value.Length;
                    else if (e == null || TrackedChanges.IsDeleted(e, removed)) continue;
                    else if (e.LocalName == "variable" && e.NamespaceURI == BlockSelector.MadCapNs)
                    {
                        string old;
                        names[at] = (names.TryGetValue(at, out old) ? old : "") + "[" + e.GetAttribute("name") + "]";
                    }
                    else walk(e);
                }
            };
            walk(element);
            return names;
        }

        /// <summary>
        /// The suggestion marked in its sentence as it reads once <paramref name="made"/> are in, a variable shown by its
        /// name. Built from what was written, not read back from the topic, which lists a tracked deletion only later.
        /// </summary>
        internal static List<DiffSegment> Context(Suggestion suggestion, ICollection<TextEdit> made)
        {
            var element = suggestion.Edits[0].Element;
            var original = suggestion.Edits[0].Original;
            var done = made.Where(m => m.Element == element).ToList();
            var marks = suggestion.Edits.Concat(suggestion.Corrections.Where(c => !made.Contains(c)))
                                  .OrderBy(e => e.Start).ThenBy(e => e.Length).ToList();
            var text = Apply(original, done);
            Func<int, int> now = at => at + done.Where(m => m.Start + m.Length <= at).Sum(m => m.Text.Length - m.Length);
            var names = suggestion.Variables.ToDictionary(kv => now(kv.Key), kv => kv.Value);

            Func<int, int, string> slice = (from, to) =>
            {
                var sb = new StringBuilder();
                var x = from;
                foreach (var kv in names.OrderBy(k => k.Key).Where(k => k.Key >= from && (k.Key < to || k.Key == text.Length && to == text.Length)))
                {
                    sb.Append(text, x, kv.Key - x).Append(kv.Value);
                    x = kv.Key;
                }
                return sb.Append(text, x, to - x).ToString();
            };

            var starts = SentenceStarts(text);
            var first = now(marks[0].Start);
            var lastTo = marks.Max(e => now(e.Start) + e.Length);
            var start = starts.LastOrDefault(x => x <= first);
            var end = starts.Any(x => x > lastTo) ? starts.First(x => x > lastTo) : text.Length;
            while (end > lastTo && char.IsWhiteSpace(text[end - 1])) end--;

            var segments = new List<DiffSegment>();
            Action<DiffKind, string> add = (kind, value) => { if (value.Length > 0) segments.Add(new DiffSegment { Kind = kind, Text = value }); };
            var at2 = start;
            foreach (var e in marks)
            {
                var from = now(e.Start);
                if (from < at2) continue;
                add(DiffKind.Same, slice(at2, from));
                add(DiffKind.Deleted, text.Substring(from, e.Length));
                add(DiffKind.Inserted, e.Text);
                at2 = from + e.Length;
            }
            add(DiffKind.Same, slice(at2, end));
            return segments;
        }

        private sealed class Located
        {
            public List<XmlCharacterData> Nodes;
            public List<int[]> Ranges;           // where each edit's [from, to) is in the text now
        }

        /// <summary>Where the edits of one element are in its text now. Null when the text one of them changes is gone.</summary>
        private static Located Locate(XmlElement element, IEnumerable<TextEdit> edits)
        {
            var nodes = Readable(element);
            var a = WordDiff.Tokens(edits.First().Original);
            var b = WordDiff.Tokens(Text(nodes));
            if ((long)a.Count * b.Count > WordDiff.MaxCells) return null;
            var map = Map(a, b, WordDiff.Chunks(a, b, true));

            var ranges = new List<int[]>();
            foreach (var e in edits)
            {
                int s = 0, offset = 0;
                while (s < a.Count && offset < e.Start) offset += a[s++].Length;
                if (offset != e.Start)
                {
                    // A space missing between a link and the words after it is added inside what reads as one word.
                    if (e.Length != 0 || map[s - 1] < 0) return null;
                    var inside = Offset(b, map[s - 1]) + a[s - 1].Length - (offset - e.Start);
                    ranges.Add(new[] { inside, inside });
                    continue;
                }
                int n = 0, length = 0;
                while (length < e.Length && s + n < a.Count) length += a[s + n++].Length;
                if (length != e.Length) return null;

                int from;
                if (n > 0)
                {
                    for (var k = 0; k < n; k++) if (map[s + k] < 0 || map[s + k] != map[s] + k) return null;
                    from = Offset(b, map[s]);
                }
                else if (s > 0 && map[s - 1] >= 0) from = Offset(b, map[s - 1] + 1);
                else if (s < a.Count && map[s] >= 0) from = Offset(b, map[s]);
                else return null;
                ranges.Add(new[] { from, n > 0 ? Offset(b, map[s] + n) : from });
            }
            return new Located { Nodes = nodes, Ranges = ranges };
        }

        /// <summary>
        /// The word-level replacements that make <paramref name="edits"/> in the topic as it is now. Null when the text one of
        /// them changes is no longer there.
        /// </summary>
        internal static List<StyleFinding> Plan(XmlDocument document, IEnumerable<TextEdit> edits)
        {
            var plan = new List<StyleFinding>();
            foreach (var element in edits.GroupBy(e => e.Element))
            {
                XmlNode root = element.Key;
                while (root.ParentNode != null) root = root.ParentNode;
                if (root != document) return null;
                var found = Locate(element.Key, element);
                if (found == null) return null;

                var targets = new List<KeyValuePair<XmlText, TextEdit>>();
                var i = 0;
                foreach (var e in element)
                {
                    int from = found.Ranges[i][0], to = found.Ranges[i++][1];
                    XmlText node = null;
                    int at = 0, inside = 0;
                    foreach (var t in found.Nodes)
                    {
                        var stop = at + t.Data.Length;
                        var text = t as XmlText;
                        if (text != null && from >= at && to <= stop && (from != to ? from < stop : true))
                        {
                            node = text;
                            inside = from - at;
                            // An insertion goes at the end of the node with the word before it, where there is one. A space goes
                            // outside a link or bold text, at the start of the words after it.
                            var space = from == to && stop == from && t.ParentNode != element.Key && e.Text.Length > 0 && char.IsWhiteSpace(e.Text[0]);
                            if ((from != to || from > at) && !space) break;
                        }
                        if (at > from) break;
                        at = stop;
                    }
                    if (node == null) return null;
                    targets.Add(new KeyValuePair<XmlText, TextEdit>(node, new TextEdit { Start = inside, Length = to - from, Text = e.Text }));
                }

                foreach (var node in targets.GroupBy(t => t.Key, t => t.Value))
                    if (!WordDiff.PlanRun(node.Key, Apply(node.Key.Data, node), TextRuns.BlockOf(node.Key), plan, true)) return null;
            }
            return plan;
        }

        /// <summary>For each old token, the token it is now, or -1 when it changed.</summary>
        private static int[] Map(List<string> a, List<string> b, List<int[]> chunks)
        {
            var map = new int[a.Count];
            int x = 0, y = 0;
            foreach (var c in chunks.Concat(new[] { new[] { a.Count, a.Count, b.Count, b.Count } }))
            {
                for (; x < c[0]; x++, y++) map[x] = y;
                for (; x < c[1]; x++) map[x] = -1;
                y = c[3];
            }
            return map;
        }
    }
}

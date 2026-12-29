using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// Places where one kind of error could be, found without a model, each put to the model as a choice between a few
    /// texts. The answer can change nothing but those places.
    ///
    ///   sa   a, an, the, or nothing before a singular noun that has no determiner
    ///   sv   the singular or plural form of a present-tense verb
    ///   sp   a plural that stands before a noun, or its possessive
    ///   vf   the form of a verb after an auxiliary
    ///   cs   the join at a comma or between two clauses with no mark
    ///   cf   words that are spelled right and mistaken for each other, and a or an
    /// </summary>
    internal sealed partial class Small
    {
        private sealed class Spot
        {
            public Piece Piece;
            public int At, Length;
            public string[] Options;
            /// <summary>The call the place is asked in.</summary>
            public string Group = "number";
        }

        private static readonly HashSet<string> Before = GrammarLexicon.Set("in on to for of from with at by into onto after before under over through during without within inside per as than");
        private static readonly HashSet<string> Takes = GrammarLexicon.Set("a an the this that these those each every any all some no its your our their his her my one two three both either neither " +
            "another other such more most less few many much several same new which what whose it them you we they he she there here");
        private static readonly HashSet<string> NotNoun = GrammarLexicon.Set("and but the not only also then when which that this with from into your their its each every any all some more most other " +
            "another same next last first new one two three both few many much several such very too just still already always never often again once twice " +
            "whether while because since until where how why what who least full free true false default general particular order addition advance fact case time " +
            "example instance progress place use need data information software hardware content access feedback support help text code output input please them " +
            "you him her our are was were has have had does did can will may must should would could might");
        private static readonly HashSet<string> Adverbs = GrammarLexicon.Set("also not only then always never now just still even first automatically already");
        private static readonly HashSet<string> Helpers = GrammarLexicon.Set("to can cannot could will would should must may might not don't doesn't didn't won't can't you we they i let and or");

        private static readonly Regex Plain = new Regex(@"(?<![\w./\\@#$_{-])[A-Za-z]+(?:['’][a-z]+)?(?![\w/\\@_}-]|\.\w)", RegexOptions.Compiled);

        private IEnumerable<Spot> Spots(RunMap map, List<Piece> editable, List<string> glossary)
        {
            foreach (var piece in editable)
            {
                // Code and labels, and the names, addresses and identifiers no correction may rewrite, are no places.
                if (MeaningGuard.InCode(map.Runs[piece.Run]) || InLabel(map.Runs[piece.Run])) continue;
                var kept = Technical.Matches(piece.Text).Cast<System.Text.RegularExpressions.Match>().Select(m => Tuple.Create(m.Index, m.Index + m.Length)).ToList();
                foreach (var term in glossary)
                    for (var at = piece.Text.IndexOf(term, StringComparison.Ordinal); at >= 0; at = piece.Text.IndexOf(term, at + term.Length, StringComparison.Ordinal))
                        kept.Add(Tuple.Create(at, at + term.Length));
                var words = Plain.Matches(piece.Text).Cast<System.Text.RegularExpressions.Match>().ToList();
                for (var i = 0; i < words.Count; i++)
                {
                    var w = words[i].Value;
                    var at = words[i].Index;
                    if (kept.Any(k => at < k.Item2 && at + w.Length > k.Item1)) continue;
                    // The word before, when only spaces part them.
                    var prev = i > 0 && piece.Text.Substring(words[i - 1].Index + words[i - 1].Length, at - words[i - 1].Index - words[i - 1].Length).Trim().Length == 0
                        ? words[i - 1].Value.ToLowerInvariant() : null;
                    var lower = w == w.ToLowerInvariant();
                    if (_parts.Contains("vf") && lower && prev != null) foreach (var spot in VerbForms(piece, w, at, prev)) yield return spot;
                    if (_parts.Contains("nn") && lower && prev != null) foreach (var spot in Nouns(piece, w, at, prev)) yield return spot;
                    if (_parts.Contains("fr") && at >= 2 && piece.Text.Substring(at - 2, 2) == ". " && Hanging.IsMatch(piece.Text.Substring(at)))
                        yield return new Spot { Piece = piece, At = at - 2, Length = 2 + w.Length, Group = "join", Options = new[] { ". " + w, ", " + w.ToLowerInvariant() } };
                    if (_parts.Contains("cf")) foreach (var spot in Confusables(piece, w, at)) yield return spot;
                    if (_parts.Contains("cs")) foreach (var spot in Joins(piece, words, i)) yield return spot;
                    var next = i + 1 < words.Count && words[i + 1].Index == at + w.Length + 1 ? words[i + 1].Value : null;

                    if (_parts.Contains("sa") && prev != null && lower && w.Length > 2 && !Takes.Contains(prev) && !NotNoun.Contains(w)
                        && (!w.EndsWith("s", StringComparison.Ordinal) || w.EndsWith("ss", StringComparison.Ordinal)) && !w.EndsWith("ly", StringComparison.Ordinal)
                        && !w.EndsWith("ing", StringComparison.Ordinal) && !(prev == "to" && GrammarLexicon.Bases.ContainsKey(w))
                        && (Before.Contains(prev) || GrammarLexicon.Bases.ContainsKey(prev) || GrammarLexicon.Thirds.ContainsKey(prev)))
                        yield return new Spot { Piece = piece, At = at, Length = 0, Group = "article", Options = new[] { "", "a ", "an ", "the " } };

                    // Three places that look like a subject's verb and aren't: after a name that ends in s ("Collectives is"), after a
                    // helper with a word between ("can also save"), and a noun that modifies the next ("the batch queue module").
                    var two = i > 1 ? words[i - 2].Value.ToLowerInvariant() : null;
                    var named = i > 0 && words[i - 1].Value.Length > 1 && char.IsUpper(words[i - 1].Value[0]) && words[i - 1].Value.EndsWith("s", StringComparison.Ordinal);
                    var helped = prev != null && Adverbs.Contains(prev) && two != null && Helpers.Contains(two);
                    var modifier = two != null && prev != null && Takes.Contains(two) && !Takes.Contains(prev) && next != null && next == next.ToLowerInvariant()
                        && !Takes.Contains(next) && !Before.Contains(next) && !Adverbs.Contains(next) && GrammarLexicon.Bases.ContainsKey(w);
                    if (_parts.Contains("sv") && !named && !helped && !modifier && lower && (prev == null || !Helpers.Contains(prev)) && !(prev != null && Takes.Contains(prev) && prev != "it" && prev != "that" && prev != "which" && prev != "there"))
                    {
                        var other = OtherNumber(w);
                        if (other != null && i > 0) yield return new Spot { Piece = piece, At = at, Length = w.Length, Options = new[] { w, other } };
                    }

                    // The first answer may have set the mark after the s, which is the wrong place for one owner.
                    var marked = at + w.Length < piece.Text.Length && (piece.Text[at + w.Length] == '\'' || piece.Text[at + w.Length] == '’');
                    if (marked && i + 1 < words.Count && words[i + 1].Index == at + w.Length + 2) next = words[i + 1].Value;
                    if (_parts.Contains("sp") && lower && w.Length > 3 && next != null && next == next.ToLowerInvariant() && w.EndsWith("s", StringComparison.Ordinal)
                        && !w.EndsWith("ss", StringComparison.Ordinal) && prev != null && Takes.Contains(prev))
                    {
                        var one = w.Substring(0, w.Length - 1) + "'s";
                        yield return new Spot { Piece = piece, At = at, Length = w.Length + (marked ? 1 : 0), Options = marked ? new[] { w + "'", one } : new[] { w, one, w + "'" } };
                    }
                }
            }
        }

        private static readonly Regex Hanging = new Regex(@"^(?:Which|Because|While|Whereas|Such as|Especially|Including|So that|Although|Unless|Rather than|Instead of|And|Or|But|If|When|For example|For instance)\b", RegexOptions.Compiled);
        private static readonly HashSet<string> Several = GrammarLexicon.Set("these those many several two three four five six seven eight nine ten multiple various both all of only some more few other");
        private static readonly HashSet<string> Single = GrammarLexicon.Set("a an one each every this another single");

        // A noun after a word that counts it, asked in the other number.
        private static IEnumerable<Spot> Nouns(Piece piece, string w, int at, string prev)
        {
            if (w.Length < 4 || NotNoun.Contains(w) || Takes.Contains(w) || Before.Contains(w) || w.EndsWith("ing", StringComparison.Ordinal) || w.EndsWith("ly", StringComparison.Ordinal)
                || w.EndsWith("ed", StringComparison.Ordinal)) yield break;
            var plural = w.EndsWith("s", StringComparison.Ordinal) && !w.EndsWith("ss", StringComparison.Ordinal);
            if (Single.Contains(prev) && plural)
                yield return new Spot { Piece = piece, At = at, Length = w.Length, Group = "word", Options = new[] { w, w.EndsWith("ies", StringComparison.Ordinal) ? w.Substring(0, w.Length - 3) + "y" : w.Substring(0, w.Length - 1) } };
            else if (Several.Contains(prev) && !plural)
                yield return new Spot { Piece = piece, At = at, Length = w.Length, Group = "word", Options = new[] { w, w + "s" } };
        }

        private static string OtherNumber(string w)
        {
            switch (w)
            {
                case "is": return "are";
                case "are": return "is";
                case "was": return "were";
                case "were": return "was";
                case "has": return "have";
                case "have": return "has";
                case "does": return "do";
                case "do": return "does";
            }
            GrammarLexicon.Verb v;
            if (GrammarLexicon.Thirds.TryGetValue(w, out v)) return v.Base;
            return GrammarLexicon.Bases.TryGetValue(w, out v) && v.Base != "be" ? v.Third : null;
        }

        private static readonly string[][] Mistaken =
        {
            new[] { "its", "it's" }, new[] { "your", "you're" }, new[] { "their", "there", "they're" }, new[] { "then", "than" }, new[] { "to", "too" },
            new[] { "whose", "who's" }, new[] { "whether", "weather" }, new[] { "affect", "effect" }, new[] { "affects", "effects" }, new[] { "lose", "loose" },
            new[] { "past", "passed" }, new[] { "from", "form" }, new[] { "of", "off" }, new[] { "let's", "lets" }, new[] { "accept", "except" },
            new[] { "are", "our" }, new[] { "a", "an" }
        };

        private static IEnumerable<Spot> Confusables(Piece piece, string w, int at)
        {
            var low = w.ToLowerInvariant().Replace('’', '\'');
            // "to", "of", "a" and "from" are everywhere, so only the places where the other word is likely are asked.
            var after = piece.Text.Substring(at + w.Length);
            if (low == "to" && !Regex.IsMatch(after, @"^\s+(?:large|small|long|short|many|much|slow|fast|big|high|low|late|early|far|[.,!?])")) yield break;
            if (low == "of" && !Regex.IsMatch(after, @"^\s*(?:[.,;]|$|\s+(?:the|when|before|after)\b)")) yield break;
            if ((low == "a" || low == "an") && !Regex.IsMatch(after, @"^\s+(?:[A-Z]{2}|[aeiouhAEIOUH]\w*)") && low == "a") yield break;
            if (low == "an" && Regex.IsMatch(after, @"^\s+[aeio]")) yield break;
            var set = Mistaken.FirstOrDefault(a => a.Contains(low));
            if (set == null) yield break;
            var options = new[] { w }.Concat(set.Where(x => x != low).Select(x => char.IsUpper(w[0]) ? char.ToUpperInvariant(x[0]) + x.Substring(1) : x)).ToArray();
            yield return new Spot { Piece = piece, At = at, Length = w.Length, Group = "word", Options = options };
        }

        private static readonly HashSet<string> Modal = GrammarLexicon.Set("to can cannot can't could will would should must may might don't doesn't didn't won't please");
        private static readonly HashSet<string> Have = GrammarLexicon.Set("has have had");
        private static readonly HashSet<string> Be = GrammarLexicon.Set("is are was were be been being get gets");

        private static IEnumerable<Spot> VerbForms(Piece piece, string w, int at, string prev)
        {
            GrammarLexicon.Verb v;
            var options = new List<string> { w };
            var plain = GrammarLexicon.Bases.TryGetValue(w, out v);
            if (Modal.Contains(prev) && !plain && (GrammarLexicon.Thirds.TryGetValue(w, out v) || GrammarLexicon.Pasts.TryGetValue(w, out v) || GrammarLexicon.Gerunds.TryGetValue(w, out v)))
                options.Add(v.Base);
            else if (Have.Contains(prev) && (plain || GrammarLexicon.Thirds.TryGetValue(w, out v) || GrammarLexicon.Pasts.TryGetValue(w, out v)))
                options.Add(v.Participle);
            else if (Be.Contains(prev) && (plain || GrammarLexicon.Thirds.TryGetValue(w, out v)))
            {
                options.Add(v.Participle);
                options.Add(v.Gerund);
            }
            options = options.Distinct().ToList();
            if (options.Count > 1) yield return new Spot { Piece = piece, At = at, Length = w.Length, Group = "word", Options = options.ToArray() };
        }

        private static readonly HashSet<string> Opener = GrammarLexicon.Set("the a an it this that these those you we they there each its your their");
        private static readonly HashSet<string> Starter = GrammarLexicon.Set("then this it you they we there the");

        // A comma that could be joining two sentences, and a word that could be opening a second one with no mark.
        private static IEnumerable<Spot> Joins(Piece piece, List<System.Text.RegularExpressions.Match> words, int i)
        {
            if (i == 0) yield break;
            var w = words[i].Value;
            var low = w.ToLowerInvariant();
            var end = words[i - 1].Index + words[i - 1].Length;
            var gap = piece.Text.Substring(end, words[i].Index - end);
            var cap = char.ToUpperInvariant(w[0]) + w.Substring(1);
            if (gap == ", " && (Opener.Contains(low) || GrammarLexicon.Bases.ContainsKey(low) || i + 1 < words.Count && GrammarLexicon.Thirds.ContainsKey(words[i + 1].Value)))
                yield return new Spot
                {
                    Piece = piece, At = end, Length = gap.Length + w.Length, Group = "join",
                    Options = new[] { ", " + w, ". " + cap, "; " + w, ", and " + w, ", so " + w, ", but " + w }
                };
            else if (gap == " " && w == low && i > 1 && (Starter.Contains(low) || GrammarLexicon.Bases.ContainsKey(low)))
            {
                var prev = words[i - 1].Value.ToLowerInvariant();
                if (Helpers.Contains(prev) || Takes.Contains(prev) || Before.Contains(prev) || Be.Contains(prev) || Have.Contains(prev) || Modal.Contains(prev)) yield break;
                if (low == "the" && (GrammarLexicon.Bases.ContainsKey(prev) || GrammarLexicon.Thirds.ContainsKey(prev) || GrammarLexicon.Pasts.ContainsKey(prev) || GrammarLexicon.Gerunds.ContainsKey(prev))) yield break;
                yield return new Spot { Piece = piece, At = end, Length = gap.Length + w.Length, Group = "join", Options = new[] { " " + w, ". " + cap, ", " + w, ", and " + w, "; " + w } };
            }
        }

        private static readonly JObject ChoiceSchema = Schema("answers", new JObject { ["place"] = Type("integer"), ["choice"] = Type("string") });

        /// <summary>Where each place asked and the choice made are written, to count wrong choices on clean text.</summary>
        internal static readonly string SpotLog = Environment.GetEnvironmentVariable("GRAMMAR_SPOTS");

        private LlmResponse Choose(LlmRequest request, VariantContext context, RunMap map, List<Piece> all, List<Piece> editable)
        {
            var found = Spots(map, editable, context.Glossary).ToList();
            var typed = Passage.Readable(context.Paragraph);
            LlmResponse last = null;
            foreach (var group in found.GroupBy(s => s.Group).ToList())
                last = Ask(request, context, all, group.ToList(), group.Key, typed);
            return last;
        }

        private LlmResponse Ask(LlmRequest request, VariantContext context, List<Piece> all, List<Spot> spots, string group, string typed)
        {
            // A choice made in an earlier call can have moved the places of this one.
            spots = spots.Where(s => s.At + s.Length <= s.Piece.Text.Length && s.Piece.Text.Substring(s.At, s.Length) == s.Options[0]).ToList();
            if (spots.Count == 0) return null;
            var user = new StringBuilder("Text:\n");
            foreach (var piece in all)
            {
                var text = piece.Text;
                foreach (var n in Enumerable.Range(0, spots.Count).Where(n => spots[n].Piece == piece).OrderByDescending(n => spots[n].At).ThenByDescending(n => n))
                    text = text.Insert(spots[n].At, "‹" + (n + 1) + "›");
                user.Append(text);
            }
            user.Append("\n\nPlaces:\n");
            for (var n = 0; n < spots.Count; n++)
                user.Append(n + 1).Append(": ").Append(string.Join(" | ", spots[n].Options.Select(o => o.Trim().Length == 0 ? "nothing" : group == "join" ? "\"" + o + "\"" : o.Trim()).ToArray())).Append('\n');
            var response = context.Model.Complete(new LlmRequest
            {
                System = group == "article" ? Prompts.ArticlePlaces : group == "join" ? Prompts.JoinPlaces : group == "word" ? Prompts.WordPlaces : _parts.Contains("each") ? Prompts.EachPlace : Prompts.Places, User = user.ToString(), Schema = ChoiceSchema, Task = "places",
                Model = request.Model, MaxTokens = request.MaxTokens, Effort = _parts.Contains("splow") ? "low" : request.Effort
            });
            var picked = new Dictionary<int, string>();
            try
            {
                foreach (var a in JObject.Parse(response.Text)["answers"] ?? new JArray())
                {
                    var n = (int)a["place"] - 1;
                    var choice = ((string)a["choice"] ?? "").Trim().Trim('"').Trim();
                    if (n < 0 || n >= spots.Count) continue;
                    var option = spots[n].Options.Skip(1).FirstOrDefault(o => o.Trim() == choice);
                    if (option != null) picked[n] = option;
                }
            }
            catch (JsonException) { }
            if (SpotLog != null)
                lock (SpotLog)
                    System.IO.File.AppendAllText(SpotLog, new JObject { ["input"] = typed, ["group"] = group, ["asked"] = spots.Count, ["changed"] = picked.Count }.ToString(Formatting.None) + "\n");
            foreach (var p in picked.OrderByDescending(p => spots[p.Key].At))
            {
                var s = spots[p.Key];
                if (s.At + s.Length > s.Piece.Text.Length) continue;
                context.Chosen.Add(Tuple.Create(s.Piece.Run, Evidence.LastWord(s.Piece.Text.Substring(0, s.At)), p.Value.Trim()));
                s.Piece.Text = s.Piece.Text.Remove(s.At, s.Length).Insert(s.At, p.Value);
            }
            return response;
        }
    }
}

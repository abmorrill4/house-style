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
    /// </summary>
    internal sealed partial class Small
    {
        private sealed class Spot
        {
            public Piece Piece;
            public int At, Length;
            public string[] Options;
        }

        private static readonly HashSet<string> Before = GrammarLexicon.Set("in on to for of from with at by into onto after before under over through during without within inside per as than");
        private static readonly HashSet<string> Takes = GrammarLexicon.Set("a an the this that these those each every any all some no its your our their his her my one two three both either neither " +
            "another other such more most less few many much several same new which what whose it them you we they he she there here");
        private static readonly HashSet<string> NotNoun = GrammarLexicon.Set("and but the not only also then when which that this with from into your their its each every any all some more most other " +
            "another same next last first new one two three both few many much several such very too just still already always never often again once twice " +
            "whether while because since until where how why what who least full free true false default general particular order addition advance fact case time " +
            "example instance progress place use need data information software hardware content access feedback support help text code output input please them " +
            "you him her our are was were has have had does did can will may must should would could might");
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
                    var next = i + 1 < words.Count && words[i + 1].Index == at + w.Length + 1 ? words[i + 1].Value : null;

                    if (_parts.Contains("sa") && prev != null && lower && w.Length > 2 && !Takes.Contains(prev) && !NotNoun.Contains(w)
                        && (!w.EndsWith("s", StringComparison.Ordinal) || w.EndsWith("ss", StringComparison.Ordinal)) && !w.EndsWith("ly", StringComparison.Ordinal)
                        && !w.EndsWith("ing", StringComparison.Ordinal) && !(prev == "to" && GrammarLexicon.Bases.ContainsKey(w))
                        && (Before.Contains(prev) || GrammarLexicon.Bases.ContainsKey(prev) || GrammarLexicon.Thirds.ContainsKey(prev)))
                        yield return new Spot { Piece = piece, At = at, Length = 0, Options = new[] { "", "a ", "an ", "the " } };

                    if (_parts.Contains("sv") && lower && (prev == null || !Helpers.Contains(prev)) && !(prev != null && Takes.Contains(prev) && prev != "it" && prev != "that" && prev != "which" && prev != "there"))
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

        private static readonly JObject ChoiceSchema = Schema("answers", new JObject { ["place"] = Type("integer"), ["choice"] = Type("string") });

        private LlmResponse Choose(LlmRequest request, VariantContext context, RunMap map, List<Piece> all, List<Piece> editable)
        {
            var spots = Spots(map, editable, context.Glossary).ToList();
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
                user.Append(n + 1).Append(": ").Append(string.Join(" | ", spots[n].Options.Select(o => o.Length == 0 ? "nothing" : o.Trim()).ToArray())).Append('\n');
            var response = context.Model.Complete(new LlmRequest
            {
                System = _parts.Contains("each") ? Prompts.EachPlace : Prompts.Places, User = user.ToString(), Schema = ChoiceSchema, Task = "places",
                Model = request.Model, MaxTokens = request.MaxTokens, Effort = _parts.Contains("splow") ? "low" : request.Effort
            });
            var picked = new Dictionary<int, string>();
            try
            {
                foreach (var a in JObject.Parse(response.Text)["answers"] ?? new JArray())
                {
                    var n = (int)a["place"] - 1;
                    var choice = ((string)a["choice"] ?? "").Trim();
                    if (n < 0 || n >= spots.Count) continue;
                    var option = spots[n].Options.Skip(1).FirstOrDefault(o => o.Trim() == choice);
                    if (option != null) picked[n] = option;
                }
            }
            catch (JsonException) { }
            foreach (var p in picked.OrderByDescending(p => spots[p.Key].At))
            {
                var s = spots[p.Key];
                context.Chosen.Add(Tuple.Create(s.Piece.Run, Evidence.LastWord(s.Piece.Text.Substring(0, s.At)), p.Value.Trim()));
                s.Piece.Text = s.Piece.Text.Remove(s.At, s.Length).Insert(s.At, p.Value);
            }
            return response;
        }
    }
}

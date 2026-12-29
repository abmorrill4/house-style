using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Nlp;
using FlareAI.Core.Style;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// Fix Grammar cut into small questions. The paragraph is split into sentences, each sentence is labelled a full
    /// sentence, clipped or a heading, and narrow detectors, one for each kind of error, read one sentence with its
    /// neighbours. Every answer is a closed one: nothing, or the words as written with the words corrected, or a word or
    /// mark for a numbered place. Code merges them.
    ///
    ///   shard    one call for each kind
    ///   shard3   three calls, each with several kinds
    ///   shard1   one call with all the kinds
    /// </summary>
    internal sealed partial class Small
    {
        internal static readonly string[] ShardParts = { "shard", "shard3", "shard1" };

        private enum Written { Full, Clipped, Heading }

        private sealed class Detector
        {
            public string Name, Job;
            /// <summary>The registers it is asked about, and which sentences have anything for it to find.</summary>
            public bool Full = true, Clipped, Heading;
            public Func<string, bool> Applies = s => true;
            /// <summary>"article" or "comma" lists numbered places; null asks for the words and their correction.</summary>
            public string Places;
        }

        private static bool Has(string sentence, string pattern) { return Regex.IsMatch(sentence, pattern, RegexOptions.IgnoreCase); }

        // In the order that settles two answers about the same words.
        private static readonly Detector[] Detectors =
        {
            new Detector
            {
                Name = "word", Clipped = true, Heading = true,
                Job = "Find a misspelled word, a word typed in place of another that sounds or looks like it (\"form\" for \"from\", \"loose\" for \"lose\"), " +
                      "or the wrong form of a word (\"a secure way\" typed as \"a securely way\"). A word that is correct but that you would not have " +
                      "chosen is not an error. Names, commands and terms you don't know are not errors."
            },
            new Detector
            {
                Name = "verb", Clipped = true, Heading = true,
                Job = "Find a verb that does not agree with its subject (\"the files is\"), or that has the wrong form or tense for its place (\"can be use\", " +
                      "\"will returns\", \"has ran\"). Change only the verb. A verb with no subject, as in \"Returns the list\", is not an error."
            },
            new Detector
            {
                Name = "noun-number", Clipped = true, Heading = true,
                Job = "Find a noun that must be plural and is singular, or must be singular and is plural (\"one of the file\", \"each pages\", " +
                      "\"two option\"). Change only the noun. A singular noun that only lacks an article is not this error."
            },
            new Detector { Name = "article", Places = "article" },
            new Detector
            {
                Name = "preposition", Clipped = true, Heading = true,
                Applies = s => Has(s, @"\b(of|to|in|on|at|for|from|with|by|into|onto|about|as|than|over|under|between|through)\b"),
                Job = "Find a preposition that is wrong for the words around it (\"depends of\", \"on the list box\" for \"in the list box\"), or a " +
                      "preposition the sentence cannot do without (\"listen port 80\"). If more than one preposition is acceptable, it is not an error."
            },
            new Detector
            {
                Name = "missing-word",
                Job = "Find a place where a word other than a, an or the was left out, so that the sentence is broken (\"allows you configure\", \"the value " +
                      "set to zero by default\"). Add only the missing word. A sentence that reads as a grammatical sentence has nothing missing."
            },
            new Detector
            {
                Name = "extra-word", Clipped = true, Heading = true,
                Job = "Find a word that was left in by mistake and must be deleted (\"can to see\", \"the the\", \"is allows\"). Never delete a word only " +
                      "because the sentence reads well without it."
            },
            new Detector { Name = "comma-splice", Places = "comma", Applies = s => s.IndexOf(',') >= 0 },
            new Detector
            {
                Name = "end-mark",
                Job = "Find a full sentence that lacks its end mark, or two full sentences run together with no mark between them. Add only the missing " +
                      "mark (and the capital that follows it). Labels, headings and fragments take no end mark."
            },
            new Detector
            {
                Name = "pronoun",
                Applies = s => Has(s, @"\b(it|its|they|them|their|theirs|he|she|him|her|his|we|us|our|you|your|who|whom|whose|which|that|this|these|those|itself|themselves|yourself)\b"),
                Job = "Find a wrong pronoun: one that does not agree with what it stands for, the wrong case (\"between you and I\"), or \"who\", \"which\" " +
                      "and \"that\" used wrongly."
            },
            new Detector
            {
                Name = "apostrophe", Clipped = true, Heading = true,
                Applies = s => Has(s, @"['’]|[a-z]s\b"),
                Job = "Find a missing or wrong apostrophe: a possessive without one (\"the users name\"), a plural with one (\"the API's are\"), \"it's\" " +
                      "for \"its\", or \"dont\" for \"don't\"."
            },
        };

        private static readonly string[][] Three =
        {
            new[] { "word", "noun-number", "apostrophe" },
            new[] { "verb", "pronoun", "preposition", "comma-splice", "end-mark" },
            new[] { "article", "missing-word", "extra-word" },
        };

        private const string Proof = "You proofread one sentence of US English technical documentation. ";

        private const string Keep_ =
            " Text such as {{1}} stands for code or a variable: it counts as a noun, and you never change it. The sentences before and after are " +
            "there to read, and you correct nothing in them. Most sentences have no error: then answer with an empty list.";

        private const string Spans =
            "\nFor each error give \"find\", the exact words copied from the sentence with enough around the error to occur only once, and " +
            "\"replace\", the same words corrected. Change nothing else in them.";

        private const string ArticlePlaces =
            "The sentence is shown with numbered places, such as [3], before the words where an article can stand. Report only a place where the " +
            "article is wrong: \"a\", \"an\" or \"the\" when that word is missing there or stands there in place of the right one, and \"none\" when " +
            "the article there must be removed. No article is needed before a name, a plural or uncountable noun meant in general, or after a " +
            "word such as this, each, its or a number. If you are not sure that the sentence is wrong without the change, leave the place alone.";

        private const string CommaPlaces =
            "The sentence is shown with numbered places after some of its commas. Report only a comma that joins two complete sentences, each with " +
            "its own subject and verb and no word such as and, but, or, so joining them: answer \".\" or \";\". A comma after an opening phrase, in " +
            "a list, or before a clause that cannot stand alone is correct.";

        private static readonly JObject SpanSchema = Schema("fixes", new JObject { ["find"] = Type("string"), ["replace"] = Type("string") });

        private static JObject Choice(params string[] values) { return new JObject { ["type"] = "string", ["enum"] = new JArray(values.Cast<object>().ToArray()) }; }

        private static readonly JObject ArticleSchema = Schema("fixes", new JObject { ["place"] = Type("integer"), ["word"] = Choice("a", "an", "the", "none") });

        private static readonly JObject CommaSchema = Schema("fixes", new JObject { ["place"] = Type("integer"), ["mark"] = Choice(".", ";") });

        /// <summary>One correction: where it is in the paragraph's readable text, what goes there, and which detector said so.</summary>
        private sealed class Fix
        {
            public int Start, End, Order;
            public string Text, From;
        }

        private sealed class Sentence
        {
            public int Start;
            public string Raw, Shown;
            public Written Register;
            /// <summary>Each masked stretch: where its marker is in what is shown, and the marker's and the text's length.</summary>
            public List<Tuple<int, int, int>> Masks = new List<Tuple<int, int, int>>();

            /// <summary>A place in what is shown as a place in the paragraph, or -1 inside a marker.</summary>
            public int Real(int shown)
            {
                var shift = 0;
                foreach (var m in Masks)
                {
                    if (shown >= m.Item1 + m.Item2) shift += m.Item3 - m.Item2;
                    else if (shown > m.Item1) return -1;
                }
                return Start + shown + shift;
            }
        }

        private static List<Sentence> Cut(VariantContext context, string all, List<bool> closed)
        {
            var sentences = new List<Sentence>();
            var text = new GrammarText(all, null);
            var tag = context.Paragraph.LocalName;
            var heading = tag == "th" || tag == "dt" || tag.Length == 2 && tag[0] == 'h' && char.IsDigit(tag[1]);
            foreach (var span in text.Sentences().ToList())
            {
                var start = text.Tokens[span.Item1].At;
                var end = text.Tokens[span.Item2 - 1].End;
                var s = new Sentence { Start = start, Raw = all.Substring(start, end - start) };
                // Code, names with marks in them and what the dictionary doesn't know but the project writes are masked.
                var masked = new bool[s.Raw.Length];
                for (var i = 0; i < masked.Length; i++) masked[i] = closed[start + i];
                foreach (Match m in Technical.Matches(s.Raw))
                    for (var i = m.Index; i < m.Index + m.Length; i++) masked[i] = true;
                foreach (Match m in Regex.Matches(s.Raw, @"(?<![\w{])\p{L}[\p{L}\p{N}]+(?![\w}])"))
                {
                    var w = m.Value;
                    var known = context.Spelling == null ? null : context.Spelling.IsWord(w, "en-US");
                    if (context.Glossary.Contains(w, StringComparer.Ordinal) || known == false && context.Judge.InProject != null && context.Judge.InProject(w))
                        for (var i = m.Index; i < m.Index + m.Length; i++) masked[i] = true;
                }
                var shown = new StringBuilder();
                var words = 0;
                for (var i = 0; i < s.Raw.Length;)
                {
                    if (!masked[i]) { shown.Append(s.Raw[i++]); continue; }
                    var j = i;
                    while (j < s.Raw.Length && masked[j]) j++;
                    var marker = "{{" + (s.Masks.Count + 1) + "}}";
                    s.Masks.Add(Tuple.Create(shown.Length, marker.Length, j - i));
                    shown.Append(marker);
                    i = j;
                }
                s.Shown = shown.ToString();
                words = Regex.Matches(Regex.Replace(s.Shown, @"\{\{\d+\}\}", " "), @"\p{L}{2,}").Count;
                if (words < 2) continue;
                s.Register = heading ? Written.Heading : Clipped(context.Paragraph, start) ? Written.Clipped : Written.Full;
                sentences.Add(s);
            }
            return sentences;
        }

        private static readonly Regex Piece_ = new Regex(@"\{\{\d+\}\}|\p{L}+(?:['’\-]\p{L}+)*|\d+(?:[.,:]\d+)*|\S");

        /// <summary>The places an article can stand: before one that is there, and before each noun phrase that has none.</summary>
        private static List<Tuple<int, int>> ArticleGaps(string shown)
        {
            var tokens = Piece_.Matches(shown).Cast<System.Text.RegularExpressions.Match>().ToList();
            var tagged = tokens.Select(m => new Tagged { Raw = m.Value, Low = m.Value.ToLowerInvariant(), Opaque = m.Value.StartsWith("{{", StringComparison.Ordinal) }).ToList();
            Tagger.Tag(tagged);
            var places = new List<Tuple<int, int>>();
            var inside = false;
            for (var i = 0; i < tagged.Count; i++)
            {
                var w = tagged[i];
                if (w.Low == "a" || w.Low == "an" || w.Low == "the")
                {
                    var length = i + 1 < tokens.Count ? tokens[i + 1].Index - tokens[i].Index : w.Raw.Length;
                    places.Add(Tuple.Create(tokens[i].Index, length));
                    inside = true;
                    continue;
                }
                var nominal = w.Opaque || (w.Can & (Pos.NN | Pos.NNS | Pos.JJ)) != 0 && (w.Tag & (Pos.MD | Pos.PRP | Pos.DT | Pos.IN | Pos.TO | Pos.CC | Pos.WH | Pos.EX | Pos.PRPS)) == 0 && w.Raw.Any(char.IsLetter);
                var determined = (w.Tag & (Pos.DT | Pos.PRPS | Pos.NUM)) != 0 || w.Low.EndsWith("'s", StringComparison.Ordinal);
                if (nominal && !inside) places.Add(Tuple.Create(tokens[i].Index, 0));
                inside = nominal || determined;
            }
            return places;
        }

        private static string Numbered(string shown, IEnumerable<int> at)
        {
            var sb = new StringBuilder(shown);
            var list = at.ToList();
            for (var i = list.Count - 1; i >= 0; i--) sb.Insert(list[i], "[" + (i + 1) + "]");
            return sb.ToString();
        }

        private static string Around(List<Sentence> all, int i, string shown)
        {
            var sb = new StringBuilder();
            if (i > 0) sb.Append("Before: ").Append(all[i - 1].Shown).Append('\n');
            sb.Append("Sentence: ").Append(shown);
            if (i + 1 < all.Count) sb.Append("\nAfter: ").Append(all[i + 1].Shown);
            return sb.ToString();
        }

        private static JArray Answer(LlmRequest like, VariantContext context, string system, string user, JObject schema)
        {
            var response = context.Model.Complete(new LlmRequest
            {
                Task = like.Task, System = system, User = user, Schema = schema, Model = like.Model, MaxTokens = like.MaxTokens, Effort = like.Effort
            });
            try { return JObject.Parse(response.Text)["fixes"] as JArray ?? new JArray(); }
            catch (Newtonsoft.Json.JsonException) { return new JArray(); }
        }

        // The words as written and as corrected, as the changes between them.
        private static IEnumerable<Fix> Of(Sentence s, string find, string replace)
        {
            if (string.IsNullOrEmpty(find) || replace == null || find == replace) yield break;
            var at = s.Shown.IndexOf(find, StringComparison.Ordinal);
            if (at < 0) yield break;
            foreach (var c in ChangeScore.Diff(find, replace))
            {
                var start = s.Real(at + c.Start);
                var end = s.Real(at + c.End);
                if (start < 0 || end < start || c.Text.Contains("{{")) continue;
                yield return new Fix { Start = start, End = end, Text = c.Text };
            }
        }

        private static IEnumerable<Fix> Articles(Sentence s, List<Tuple<int, int>> places, JArray answers)
        {
            var fixes = new List<Fix>();
            foreach (var f in answers)
                {
                    var n = ((int?)f["place"] ?? 0) - 1;
                    var word = (string)f["word"];
                    if (n < 0 || n >= places.Count || word == null || word == "as written") continue;
                    var at = places[n].Item1;
                    var rest = s.Shown.Substring(at);
                    var old = Regex.Match(rest, @"^(a|an|the)\b(\s*)", RegexOptions.IgnoreCase);
                    var start = s.Real(at);
                    if (start < 0) continue;
                    if (old.Success)
                    {
                        if (string.Equals(old.Groups[1].Value, word, StringComparison.OrdinalIgnoreCase)) continue;
                        if (word == "none") fixes.Add(new Fix { Start = start, End = start + old.Length, Text = "" });
                        else fixes.Add(new Fix { Start = start, End = start + old.Groups[1].Length, Text = char.IsUpper(rest[0]) ? char.ToUpperInvariant(word[0]) + word.Substring(1) : word });
                    }
                    else if (word != "none")
                    {
                        // A sentence's first word passes its capital to the article.
                        if (at == 0 && rest.Length > 1 && char.IsUpper(rest[0]) && char.IsLower(rest[1]))
                            fixes.Add(new Fix { Start = start, End = start + 1, Text = char.ToUpperInvariant(word[0]) + word.Substring(1) + " " + char.ToLowerInvariant(rest[0]) });
                        else fixes.Add(new Fix { Start = start, End = start, Text = word + " " });
                    }
                }
            return fixes;
        }

        private static IEnumerable<Fix> Ask(Detector d, LlmRequest like, VariantContext context, List<Sentence> all, int i)
        {
            var s = all[i];
            var fixes = new List<Fix>();
            if (d.Places == "article")
            {
                var places = ArticleGaps(s.Shown);
                if (places.Count == 0) return fixes;
                return Articles(s, places, Answer(like, context, Proof + ArticlePlaces + Keep_, Around(all, i, Numbered(s.Shown, places.Select(p => p.Item1))), ArticleSchema));
            }
            if (d.Places == "comma")
            {
                var commas = Regex.Matches(s.Shown, @",(?=\s)").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Index).ToList();
                if (commas.Count == 0) return fixes;
                foreach (var f in Answer(like, context, Proof + CommaPlaces + Keep_, Around(all, i, Numbered(s.Shown, commas.Select(c => c + 1))), CommaSchema))
                {
                    var n = ((int?)f["place"] ?? 0) - 1;
                    var mark = (string)f["mark"];
                    if (n < 0 || n >= commas.Count || mark != "." && mark != ";") continue;
                    var comma = commas[n];
                    var start = s.Real(comma);
                    if (start < 0) continue;
                    fixes.Add(new Fix { Start = start, End = start + 1, Text = mark });
                    var next = comma + 1;
                    while (next < s.Shown.Length && s.Shown[next] == ' ') next++;
                    var after = next < s.Shown.Length ? s.Real(next) : -1;
                    if (mark == "." && after >= 0 && char.IsLower(s.Shown[next])) fixes.Add(new Fix { Start = after, End = after + 1, Text = char.ToUpperInvariant(s.Shown[next]).ToString() });
                }
                return fixes;
            }
            foreach (var f in Answer(like, context, Proof + d.Job + Keep_ + Spans, Around(all, i, s.Shown), SpanSchema))
                fixes.AddRange(Of(s, (string)f["find"], (string)f["replace"]));
            return fixes;
        }

        // Several kinds in one call: the words and their correction, with the kind named.
        private static IEnumerable<Tuple<string, Fix>> AskGroup(List<Detector> group, LlmRequest like, VariantContext context, List<Sentence> all, int i)
        {
            var system = new StringBuilder(Proof + "Look only for these kinds of error.\n");
            foreach (var d in group)
                system.Append("\n").Append(d.Name).Append(": ").Append(d.Places == "article"
                    ? "Find a, an or the that is missing, wrong or must be removed. No article is needed before a name, or a plural or uncountable noun meant in general."
                    : d.Places == "comma" ? "Find a comma that joins two complete sentences with no joining word, and make it a period or a semicolon." : d.Job);
            system.Append("\n\n").Append(Keep_.Trim()).Append(Spans);
            var schema = Schema("fixes", new JObject { ["kind"] = Choice(group.Select(d => d.Name).ToArray()), ["find"] = Type("string"), ["replace"] = Type("string") });
            foreach (var f in Answer(like, context, system.ToString(), Around(all, i, all[i].Shown), schema))
                foreach (var fix in Of(all[i], (string)f["find"], (string)f["replace"]))
                    yield return Tuple.Create((string)f["kind"], fix);
        }

        private const string Blind =
            "You are shown two versions of the same text from US English technical documentation. Say which is written in correct standard " +
            "English: \"A\", \"B\", \"both\" when a careful proofreader would accept either, or \"neither\". Headings, labels, list items and " +
            "table cells may leave out articles and subjects.";

        private static readonly JObject BlindSchema = Obj(new JObject { ["correct"] = Choice("A", "B", "both", "neither") });

        private static string Picked(LlmRequest like, VariantContext context, string system, string a, string b)
        {
            var response = context.Model.Complete(new LlmRequest
            {
                Task = like.Task, System = system, User = "A: " + a + "\nB: " + b, Schema = BlindSchema, Model = like.Model, MaxTokens = like.MaxTokens, Effort = like.Effort
            });
            try { return (string)JObject.Parse(response.Text)["correct"]; }
            catch (Newtonsoft.Json.JsonException) { return null; }
        }

        private const string Different =
            "You are shown a text from US English technical documentation as written, and a changed version of it. Say whether the text as " +
            "written is incorrect, or only different from the changed version: \"incorrect\" when a proofreader must change it, \"different\" " +
            "when it is acceptable as written. Headings, labels, list items and table cells may leave out articles and subjects.";

        private static readonly JObject DifferentSchema = Obj(new JObject { ["written"] = Choice("incorrect", "different") });

        private static string Differs(LlmRequest like, VariantContext context, string system, string was, string now)
        {
            var at = system.IndexOf(" This text is", StringComparison.Ordinal);
            var response = context.Model.Complete(new LlmRequest
            {
                Task = like.Task, System = Different + (at < 0 ? "" : system.Substring(at)), User = "As written: " + was + "\nChanged: " + now,
                Schema = DifferentSchema, Model = like.Model, MaxTokens = like.MaxTokens, Effort = like.Effort
            });
            try { return (string)JObject.Parse(response.Text)["written"]; }
            catch (Newtonsoft.Json.JsonException) { return null; }
        }

        /// <summary>
        /// The second stage: each change stands only if the model picks the changed version over the text as written, asked
        /// twice with the order swapped. What the no-AI checks made is not asked about.
        /// </summary>
        private void Choose(LlmRequest request, VariantContext context, RunMap map, Dictionary<string, string> text)
        {
            context.Detected["stage1"] = Stages.Text(context.Paragraph, map, text);
            var checks = _parts.Contains("det") ? Findings(context, map) : new List<Tuple<string, GrammarFinding>>();
            var asMade = new Dictionary<string, string>(text);
            var asTyped = Stages.Text(context.Paragraph, map, map.Texts);
            var tag = context.Paragraph.LocalName;
            var system = Blind + (tag == "li" ? " This text is a list item." : tag == "td" || tag == "th" ? " This text is a table cell."
                : tag.Length == 2 && tag[0] == 'h' ? " This text is a heading." : "");
            foreach (var id in map.Ids.ToList())
            {
                var old = map.Texts[id];
                if (text[id] == old) continue;
                var kept = new List<Change>();
                var offered = new List<Change>();
                var all = ChangeScore.Diff(old, asMade[id]);
                foreach (var c in all)
                {
                    if (checks.Any(f => f.Item1 == id && f.Item2.Start < c.End + 1 && c.Start < f.Item2.Start + f.Item2.Length + 1)) { kept.Add(c); offered.Add(c); continue; }
                    // Both versions carry every other change, so that a second error nearby can't make both read wrong.
                    var without = new Dictionary<string, string>(asMade) { [id] = ChangeScore.Apply(old, all.Where(x => x.Key != c.Key)) };
                    var before = Stages.Text(context.Paragraph, map, without);
                    var after = Stages.Text(context.Paragraph, map, asMade);
                    // The sentence the change stands in, found in the text as written.
                    var at = 0;
                    while (at < before.Length && at < after.Length && before[at] == after[at]) at++;
                    int start = 0, end = before.Length;
                    foreach (System.Text.RegularExpressions.Match m in SentenceEnd.Matches(before))
                        if (m.Index + m.Length <= at) start = m.Index + m.Length;
                        else if (m.Index > at + (c.End - c.Start)) { end = m.Index; break; }
                    var was = before.Substring(start, end - start).Trim();
                    var now = after.Substring(start, Math.Max(0, Math.Min(after.Length, end + after.Length - before.Length) - start)).Trim();
                    if (was == now) { kept.Add(c); offered.Add(c); continue; }
                    var first = Picked(request, context, system, was, now);
                    var second = Picked(request, context, system, now, was);
                    var alone = new Dictionary<string, string>(map.Texts.ToDictionary(t => t.Key, t => t.Value)) { [id] = ChangeScore.Apply(old, new[] { c }) };
                    // Recorded only, to see whether it tells a fix from a change of taste.
                    var third = _parts.Contains("third") ? Differs(request, context, system, was, now) : "";
                    foreach (var whole in ChangeScore.Diff(asTyped, Stages.Text(context.Paragraph, map, alone))) context.Verdicts.Add(Tuple.Create(whole.Key, first, second, third));
                    if (first == "B" && second == "A")
                    {
                        kept.Add(c);
                        // Sorting: a passed change of a type judged right often enough is a correction. No type is yet.
                        if ((_parts.Contains("release") || _parts.Contains("route")) && !_parts.Contains("norelease") && EditType.Of(old, c, context.Spelling) == "article-added")
                            context.Released.Add(id + "|" + Evidence.LastWord(old.Substring(0, c.Start)) + "|" + c.Text.Trim());
                    }
                    // The original picked in both orders leaves the change out. Anything between is a suggestion.
                    if (!(first == "A" && second == "B")) offered.Add(c);
                    if (_parts.Contains("passca") && !(first == "B" && second == "A")) context.Released.Add("not|" + id + "|" + Evidence.LastWord(old.Substring(0, c.Start)) + "|" + c.Text.Trim());
                }
                text[id] = ChangeScore.Apply(old, offered);
                context.Detected["offer"] = Stages.Text(context.Paragraph, map, text);
                text[id] = ChangeScore.Apply(old, _parts.Contains("sort") ? offered : kept);
            }
            context.Detected["stage2"] = Stages.Text(context.Paragraph, map, text);
        }

        // Puts the fixes of the given detectors into the runs: of two about the same words, the first detector's.
        private static Dictionary<string, string> Put(RunMap map, List<Tuple<string, int, int>> spans, IEnumerable<Fix> fixes)
        {
            var taken = new List<Fix>();
            var placed = new List<Tuple<string, int, Fix>>();
            foreach (var f in fixes.OrderBy(f => f.Order).ThenBy(f => f.Start))
            {
                var span = spans.FirstOrDefault(s => f.Start >= s.Item2 && f.End <= s.Item2 + s.Item3);
                if (span == null || taken.Any(t => f.Start <= t.End && t.Start <= f.End)) continue;
                taken.Add(f);
                placed.Add(Tuple.Create(span.Item1, f.Start - span.Item2, f));
            }
            var text = map.Ids.ToDictionary(id => id, id => map.Texts[id]);
            foreach (var p in placed.OrderByDescending(p => p.Item2))
                text[p.Item1] = text[p.Item1].Remove(p.Item2, p.Item3.End - p.Item3.Start).Insert(p.Item2, p.Item3.Text);
            return text;
        }

        // The paragraph's text as the checks see it, where each run stands in it, and which characters nothing may change.
        private static string Readable(VariantContext context, RunMap map, List<Tuple<string, int, int>> spans, List<bool> closed)
        {
            var readable = new StringBuilder();
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                    if (c is XmlCharacterData)
                    {
                        if (c.NodeType == XmlNodeType.Comment) continue;
                        var id = map.Ids.FirstOrDefault(i => map.Runs[i] == c);
                        var shut = id == null || MeaningGuard.InCode(map.Runs[id]);
                        if (id != null) spans.Add(Tuple.Create(id, readable.Length, c.Value.Length));
                        readable.Append(c.Value);
                        closed.AddRange(Enumerable.Repeat(shut, c.Value.Length));
                    }
                    else if (c.NodeType == XmlNodeType.Element)
                    {
                        if (GrammarCheck.StandsForSomething((XmlElement)c)) { readable.Append('\uFFFC'); closed.Add(true); }
                        else walk(c);
                    }
            };
            walk(context.Paragraph);
            return readable.ToString();
        }

        private const string PlacesAsk = " Answer for every numbered place, and answer \"as written\" wherever the text is correct.";

        private static readonly JObject ArticleAsk = Schema("fixes", new JObject { ["place"] = Type("integer"), ["word"] = Choice("as written", "a", "an", "the", "none") });
        private static readonly JObject CommaAsk = Schema("fixes", new JObject { ["place"] = Type("integer"), ["mark"] = Choice("as written", ".", ";") });
        private static readonly JObject VerbAsk = Schema("fixes", new JObject { ["place"] = Type("integer"), ["form"] = Type("string") });

        /// <summary>
        /// Code lists the places in a sentence something already flagged, and the model chooses what stands at each, "as
        /// written" among the choices: articles before noun phrases in full sentences, commas, and verbs after a subject.
        /// What it chooses is added where stage one changed nothing.
        /// </summary>
        private void Listed(LlmRequest request, VariantContext context, RunMap map, Dictionary<string, string> text)
        {
            var spans = new List<Tuple<string, int, int>>();
            var closed = new List<bool>();
            var all = Readable(context, map, spans, closed);
            var made = new List<Fix>();
            foreach (var id in map.Ids)
            {
                var span = spans.First(x => x.Item1 == id);
                made.AddRange(ChangeScore.Diff(map.Texts[id], text[id]).Select(c => new Fix { Start = span.Item2 + c.Start, End = span.Item2 + c.End, Text = c.Text, Order = 0 }));
            }
            if (made.Count == 0) return;
            var sentences = Cut(context, all, closed);
            var added = new List<Fix>();
            for (var i = 0; i < sentences.Count; i++)
            {
                var s = sentences[i];
                var end = i + 1 < sentences.Count ? sentences[i + 1].Start : all.Length + 1;
                if (!made.Any(m => m.Start >= s.Start && m.Start < end)) continue;
                if (s.Register == Written.Full) added.AddRange(ListedArticles(request, context, sentences, i));
                if (s.Shown.IndexOf(',') >= 0 && s.Register != Written.Heading) added.AddRange(Ask(Detectors.First(d => d.Name == "comma-splice"), request, context, sentences, i));
                added.AddRange(ListedVerbs(request, context, sentences, i));
            }
            foreach (var a in added) a.Order = 1;
            var merged = Put(map, spans, made.Concat(added));
            foreach (var id in map.Ids) text[id] = merged[id];
        }

        private static IEnumerable<Fix> ListedArticles(LlmRequest like, VariantContext context, List<Sentence> all, int i)
        {
            var s = all[i];
            var places = ArticleGaps(s.Shown);
            if (places.Count == 0) return new Fix[0];
            var answers = Answer(like, context, Proof + "The sentence is shown with numbered places, such as [3], before the words where an article can stand. " +
                "For each, say what belongs there: \"a\", \"an\", \"the\", \"none\" for no article, or \"as written\"." + PlacesAsk + Keep_.Replace(" Most sentences have no error: then answer with an empty list.", ""),
                Around(all, i, Numbered(s.Shown, places.Select(p => p.Item1))), ArticleAsk);
            return Articles(s, places, answers);
        }

        private static IEnumerable<Fix> ListedVerbs(LlmRequest like, VariantContext context, List<Sentence> all, int i)
        {
            var s = all[i];
            var tokens = Piece_.Matches(s.Shown).Cast<System.Text.RegularExpressions.Match>().ToList();
            var tagged = tokens.Select(m => new Tagged { Raw = m.Value, Low = m.Value.ToLowerInvariant(), Opaque = m.Value.StartsWith("{{", StringComparison.Ordinal) }).ToList();
            Tagger.Tag(tagged);
            var places = new List<Tuple<System.Text.RegularExpressions.Match, List<string>>>();
            var subject = false;
            for (var n = 0; n < tagged.Count; n++)
            {
                var w = tagged[n];
                var verb = w.Opaque ? null : Lexicon.VerbOf(w.Low);
                if (verb != null && subject && (w.Tag & (Pos.VB | Pos.VBZ | Pos.VBD | Pos.VBN | Pos.VBG)) != 0)
                {
                    var forms = new[] { verb.Base, verb.Third, verb.Past, verb.Participle, verb.Gerund }.Where(f => !string.IsNullOrEmpty(f) && f != w.Low).Distinct().ToList();
                    if (forms.Count > 0) places.Add(Tuple.Create(tokens[n], forms));
                }
                if (w.Opaque || (w.Tag & (Pos.NN | Pos.NNS | Pos.PRP | Pos.EX)) != 0) subject = true;
            }
            var fixes = new List<Fix>();
            if (places.Count == 0) return fixes;
            var list = string.Join("\n", places.Select((p, k) => "[" + (k + 1) + "] " + p.Item1.Value + ": as written, " + string.Join(", ", p.Item2.ToArray())).ToArray());
            var answers = Answer(like, context, Proof + "The sentence is shown with numbered verbs. For each, choose the form that belongs there from its list." + PlacesAsk +
                Keep_.Replace(" Most sentences have no error: then answer with an empty list.", ""),
                Around(all, i, Numbered(s.Shown, places.Select(p => p.Item1.Index))) + "\n" + list, VerbAsk);
            foreach (var f in answers)
            {
                var n = ((int?)f["place"] ?? 0) - 1;
                var form = (string)f["form"];
                if (n < 0 || n >= places.Count || form == null || !places[n].Item2.Contains(form.ToLowerInvariant())) continue;
                var m = places[n].Item1;
                var start = s.Real(m.Index);
                if (start < 0) continue;
                fixes.Add(new Fix { Start = start, End = start + m.Length, Text = char.IsUpper(m.Value[0]) ? char.ToUpperInvariant(form[0]) + form.Substring(1) : form.ToLowerInvariant() });
            }
            return fixes;
        }

        /// <summary>Runs the detectors over the paragraph and leaves what they agree on in <paramref name="text"/>.</summary>
        private void Shard(LlmRequest request, VariantContext context, RunMap map, Dictionary<string, string> text)
        {
            var spans = new List<Tuple<string, int, int>>();
            var closed = new List<bool>();
            var all = Readable(context, map, spans, closed);
            var fixes = new List<Fix>();
            // The no-AI checks are one more detector, and come first.
            if (_parts.Contains("det"))
                foreach (var found in Findings(context, map))
                {
                    var span = spans.First(s => s.Item1 == found.Item1);
                    fixes.Add(new Fix { Start = span.Item2 + found.Item2.Start, End = span.Item2 + found.Item2.Start + found.Item2.Length, Text = found.Item2.Replacement, From = "checks", Order = -1 });
                }
            var sentences = Cut(context, all, closed);
            for (var i = 0; i < sentences.Count; i++)
            {
                var s = sentences[i];
                var routed = Detectors.Where(d => (s.Register == Written.Full ? d.Full : s.Register == Written.Clipped ? d.Clipped : d.Heading) && d.Applies(s.Shown)).ToList();
                if (_parts.Contains("shard"))
                    foreach (var d in routed)
                        foreach (var f in Ask(d, request, context, sentences, i))
                        {
                            f.From = d.Name;
                            f.Order = Array.IndexOf(Detectors, d);
                            fixes.Add(f);
                        }
                else
                    foreach (var group in _parts.Contains("shard1") ? new List<List<Detector>> { routed } : Three.Select(g => routed.Where(d => g.Contains(d.Name)).ToList()).ToList())
                    {
                        if (group.Count == 0) continue;
                        foreach (var answer in AskGroup(group, request, context, sentences, i))
                        {
                            var d = group.FirstOrDefault(x => x.Name == answer.Item1);
                            if (d == null) continue;
                            answer.Item2.From = d.Name;
                            answer.Item2.Order = Array.IndexOf(Detectors, d);
                            fixes.Add(answer.Item2);
                        }
                    }
            }
            foreach (var from in fixes.GroupBy(f => f.From))
                context.Detected[from.Key] = Stages.Text(context.Paragraph, map, Put(map, spans, from));
            var merged = Put(map, spans, fixes);
            foreach (var id in map.Ids) text[id] = merged[id];
        }
    }
}

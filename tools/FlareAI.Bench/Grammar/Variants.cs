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
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The experiments, named by their parts joined with '+'. "product" is the plugin's request. Every other variant starts
    /// from "e0", a small request with no style guide, and the plugin's own runner and guard still judge what comes back.
    ///
    ///   w1 w2 w3   errors-only wordings          mask   names, code and numbers sent as markers
    ///   sent       one sentence a call           edits  typed edits, each checked against its kind
    ///   det        the no-AI checks first        none   no model at all (with det)
    ///   temp0      temperature 0                 low    low effort
    ///   keep       takes back a dropped comma and a capital changed inside a sentence
    ///   typed      an addition of two words or more is refused, and an added article is never more than a suggestion
    ///   places     where something was already changed, code lists the places for articles, commas and verbs and the model
    ///              chooses at each, "as written" among the choices
    ///   blind      each change is kept only if the model picks it over the text as written, asked in both orders
    ///   sort       the same two questions, used to sort: a change the model picked in both orders is offered as before and,
    ///              for an added article with release, made; one where it picked the original both times is left out
    ///   route      by type: an added article the choice passed is made, and a comma or a hyphen changed is shown only
    ///              where code backs it
    ///   third      a third question for each change asked about, recorded only: incorrect as written, or only different
    ///   keep-gram  keep lets a comma go where the sentence's grammar says it is wrong
    ///   clip       a block written in clipped style gets no article and no subject put in
    ///   regca      an article or subject put into a sentence that is certainly written in full is a correction
    ///   side       the checks and the model both read the text as typed, and their changes are merged; where they differ
    ///              the model's stands
    ///   kinds      the prompt names run-ons, comma splices, missing articles and possessives, with an example each
    ///   split      a second question for a sentence the answer split and the guard held
    /// </summary>
    internal static class Variants
    {
        private static readonly string[] Parts = { "e0", "w1", "w2", "w3", "mask", "sent", "edits", "det", "none", "temp0", "low", "keep", "kinds", "split", "ev-a", "ev-b", "ev-c", "ev-v", "ev-d", "ev-nosp", "ev-nostem", "ev-s", "typed", "side", "clip", "regca", "keep-gram", "blind", "places", "sort", "release", "third", "route", "nocap", "oldcap", "names", "upcase", "down", "norelease", "passca" };

        public static Variant Named(string name)
        {
            if (name == "product") return Variant.Product;
            var parts = new HashSet<string>(name.Split('+'));
            var precise = new HashSet<string>(parts.Where(p => Precise.Parts.Contains(p)));
            parts.ExceptWith(precise);
            var unknown = parts.FirstOrDefault(p => !Parts.Contains(p) && !Small.RecallParts.Contains(p) && !Small.ShardParts.Contains(p));
            if (unknown != null) throw new ArgumentException("No variant part named " + unknown + ".");
            return precise.Count == 0 ? (Variant)new Small(parts) : new Precise(new Small(parts), precise);
        }
    }

    internal sealed partial class Small : Variant
    {
        private readonly HashSet<string> _parts;
        public Small(HashSet<string> parts) { _parts = parts; }

        private const string Base =
            "You correct errors in US English technical documentation. The text is one paragraph of a topic, as XHTML. The pieces you may edit " +
            "are marked ⟦r1⟧like this⟦/r1⟧. The markup and everything outside the markers stays as it is.\n\n" +
            "Correct the errors in grammar, spelling, and punctuation, and change nothing else. A space missing between markup and the words next " +
            "to it is an error: put it at the start or end of the piece's text. Do not rephrase, shorten, reorder, or change the tone, and keep a " +
            "word that is already correct even if another would read better. Keep product names, terms, code, and numbers exactly as written. " +
            "Keep the meaning and every fact.";

        private static readonly Dictionary<string, string> Wordings = new Dictionary<string, string>
        {
            // The job as errors only, with what to leave alone named.
            { "w1", "\n\nAn error is something a spelling or grammar checker would underline. Anything a careful writer could have meant stays exactly " +
                    "as written. In particular, leave alone:\n- politeness words such as please\n- words such as simply, just, very, now, and also\n" +
                    "- exclamation marks and the writer's tone\n- commas that are optional\n- the capitals of product, tool, and command names, " +
                    "including names written all in lowercase, even at the start of a sentence\n- how numbers and units are written" },
            // Counter-examples.
            { "w2", "\n\nFix only mistakes. These are not mistakes, so they stay:\n" +
                    "- \"Please don't restart the server.\" Do not remove please or expand don't.\n" +
                    "- \"Just select Finish and you're done!\" Do not remove just or replace the exclamation mark.\n" +
                    "- \"Install ripgrep, then wait 45000 ms.\" Do not capitalize ripgrep or add a separator to 45000." },
            // A test each change has to pass.
            { "w3", "\n\nYou are a proofreader, not an editor. Before each change, name to yourself the rule of English that the original breaks. " +
                    "If the original breaks no rule, do not make the change: a preference, a clearer word, a different tone, a capital on an " +
                    "unfamiliar name, or a number format is not a rule. Make the smallest change that removes the mistake. Most paragraphs need " +
                    "one or two changes, and many need none." },
        };

        private static readonly string[] Kinds =
        {
            "spelling", "doubled-word", "article", "agreement", "verb-form", "confused-word", "apostrophe", "missing-word", "capital", "end-mark",
            "introduction-comma", "comma-splice", "run-on", "fragment", "spacing"
        };

        private static readonly JObject ChangesSchema = Schema("changes", new JObject { ["run_id"] = Type("string"), ["text"] = Type("string") });
        private static readonly JObject EditsSchema = Schema("edits", new JObject
        {
            ["run_id"] = Type("string"),
            ["kind"] = new JObject { ["type"] = "string", ["enum"] = new JArray(Kinds.Cast<object>().ToArray()) },
            ["original"] = Type("string"),
            ["replacement"] = Type("string")
        });

        private static JObject Type(string t) { return new JObject { ["type"] = t }; }

        private static JObject Obj(JObject properties)
        {
            return new JObject { ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false, ["required"] = new JArray(properties.Properties().Select(p => (object)p.Name).ToArray()) };
        }

        private static JObject Schema(string list, JObject item)
        {
            return Obj(new JObject { [list] = new JObject { ["type"] = "array", ["items"] = Obj(item) } });
        }

        /// <summary>A stretch of a run inside the marked paragraph: what a call may edit.</summary>
        private sealed class Piece
        {
            public string Run, Text;
            /// <summary>What the model answered for it, before any answer is refused.</summary>
            public string Said;
            public int Sentence;
        }

        public override bool Splits { get { return _parts.Contains("split"); } }
        public override HashSet<string> Proofs { get { return _parts; } }

        private const string Missed =
            "\n\nLook in particular for these, which are easy to read past:\n" +
            "- two sentences run together with no mark: \"Turn off the light the door locks.\" needs a period after \"light\"\n" +
            "- two sentences joined by only a comma: \"The report is ready, we sent it.\" needs \"The report is ready. We sent it.\"\n" +
            "- a missing article: \"Plug in cable.\" needs \"Plug in the cable.\"\n" +
            "- a missing possessive apostrophe: \"the drivers seat\" needs \"the driver's seat\"";

        public override LlmResponse Complete(LlmRequest request, VariantContext context)
        {
            // The yes or no question about a split sentence goes as it is.
            if (request.Schema != null && request.Schema["properties"]["both_complete"] != null) return context.Model.Complete(request);
            var map = RunMap.Of(new List<XmlNode> { context.Paragraph });
            var text = map.Ids.ToDictionary(id => id, id => map.Texts[id]);
            var done = new List<string>();
            var side = _parts.Contains("side");
            if (_parts.Contains("det") && !ShardParts.Any(_parts.Contains)) Check(context, map, text, done);
            var found = side ? new Dictionary<string, string>(text) : null;
            if (side)
            {
                // The model is shown the text as typed and told of nothing.
                context.Steps.Clear();
                context.Step(Stages.Checks, map, found);
                text = map.Ids.ToDictionary(id => id, id => map.Texts[id]);
                done.Clear();
            }
            // The runner asks again when a correction brings in a style issue, and the last round is the one judged.
            if (!side)
            {
                context.Steps.Clear();
                context.Step(Stages.Checks, map, text);
            }
            var answered = new LlmResponse { StopReason = "stop" };
            if (ShardParts.Any(_parts.Contains))
            {
                Shard(request, context, map, text);
                context.Step(Stages.Model, map, text);
                context.Step(Stages.Markers, map, text);
            }
            else if (!_parts.Contains("none"))
            {
                var pieces = Pieces(map, text, _parts.Contains("sent"));
                foreach (var p in pieces) p.Said = p.Text;
                foreach (var sentence in pieces.Where(p => p.Text.Trim().Length > 0).Select(p => p.Sentence).Distinct().OrderBy(s => s).ToList())
                {
                    var editable = pieces.Where(p => p.Sentence == sentence && p.Text.Trim().Length > 0).ToList();
                    answered = Ask(request, context, map, pieces, editable, done, First(request, context, map, pieces, editable));
                    answered = After(request, context, map, pieces, editable, done) ?? answered;
                }
                context.Step(Stages.Model, map, map.Ids.ToDictionary(id => id, id => string.Concat(pieces.Where(p => p.Run == id).Select(p => p.Said).ToArray())));
                foreach (var id in map.Ids) text[id] = string.Concat(pieces.Where(p => p.Run == id).Select(p => p.Text).ToArray());
                context.Step(Stages.Markers, map, text);
            }
            if (side)
            {
                context.Step(Stages.Alone, map, text);
                Merge(map, text, found);
            }
            if (_parts.Contains("keep")) Keep(map, text, _parts.Contains("keep-gram"), _parts.Contains("nocap") ? null : _parts.Contains("oldcap") ? new HashSet<string>() : Forms(context), _parts.Contains("upcase"), _parts.Contains("down"));
            if (_parts.Contains("typed")) NoAdditions(map, text, context);
            if (_parts.Contains("clip")) NoFillers(map, text, context);
            if (_parts.Contains("places")) Listed(request, context, map, text);
            if (_parts.Contains("blind") || _parts.Contains("sort")) Choose(request, context, map, text);
            if (_parts.Contains("route")) Route(map, text, context);
            if (_parts.Contains("names")) Named(map, text, context);
            context.Step(Stages.Kept, map, text);
            var changes = new JArray(map.Ids.Where(id => text[id] != map.Texts[id]).Select(id => (object)new JObject { ["run_id"] = id, ["text"] = text[id] }).ToArray());
            return new LlmResponse
            {
                Text = new JObject { ["findings"] = new JArray(), ["changes"] = changes, ["needs_restructure"] = false, ["note"] = "", ["revised"] = "" }.ToString(Newtonsoft.Json.Formatting.None),
                StopReason = answered.StopReason, Model = answered.Model
            };
        }

        private static readonly Regex Entry = new Regex(@"^\W*(fix|fixed|add|added|change|changed|remove|removed|improve|improved|update|updated|deprecate|deprecated|bump|bumped)\b", RegexOptions.IgnoreCase);

        /// <summary>
        /// Whether the sentence at a place leaves articles and subjects out on purpose. A paragraph is written in full and a
        /// heading is not. A list item or a table cell is judged sentence by sentence: full where the sentence ends in a
        /// mark and has its subject and verb or gives an instruction. A changelog line is not.
        /// </summary>
        internal static bool Clipped(XmlElement block, int at)
        {
            var text = Passage.Readable(block);
            var tag = block.LocalName;
            for (var up = block.ParentNode as XmlElement; tag == "p" && up != null; up = up.ParentNode as XmlElement)
                if (up.LocalName == "li" || up.LocalName == "td" || up.LocalName == "th") tag = up.LocalName;
            if (tag == "th" || tag == "dt" || tag.Length == 2 && tag[0] == 'h' && char.IsDigit(tag[1])) return true;
            if (tag != "li" && tag != "td") return false;
            int start = 0, end = text.Length;
            foreach (System.Text.RegularExpressions.Match m in SentenceEnd.Matches(text))
                if (m.Index + m.Length <= at) start = m.Index + m.Length;
                else { end = m.Index; break; }
            var sentence = text.Substring(start, end - start).Trim().TrimEnd('"', '\u201D', ')');
            if (sentence.Length == 0 || ".?!".IndexOf(sentence[sentence.Length - 1]) < 0) return true;
            if (tag == "li" && Entry.IsMatch(text)) return true;
            return Register.IsClipped(text, Math.Min(at, text.Length), tag);
        }

        private static void NoFillers(RunMap map, Dictionary<string, string> text, VariantContext context)
        {
            foreach (var id in map.Ids)
            {
                var old = map.Texts[id];
                var changes = ChangeScore.Diff(old, text[id]);
                var offset = map.Ids.TakeWhile(i => i != id).Sum(i => map.Texts[i].Length);
                var kept = changes.Where(c =>
                {
                    var type = EditType.Of(old, c, context.Spelling);
                    return type != "article-added" && type != "subject-added" || !Clipped(context.Paragraph, offset + c.Start);
                }).ToList();
                if (kept.Count < changes.Count) text[id] = ChangeScore.Apply(old, kept);
            }
        }

        // The checks' changes beside the model's: one where the model made no change goes in.
        private static void Merge(RunMap map, Dictionary<string, string> text, Dictionary<string, string> found)
        {
            foreach (var id in map.Ids)
            {
                var old = map.Texts[id];
                var model = ChangeScore.Diff(old, text[id]);
                var added = ChangeScore.Diff(old, found[id]).Where(c => !model.Any(m => m.Start <= c.End && m.End >= c.Start)).ToList();
                if (added.Count > 0) text[id] = ChangeScore.Apply(old, model.Concat(added));
            }
        }

        // A comma or a hyphen changed is shown only where code backs it: a comma dropped where the grammar says it is
        // wrong, or a place the no-AI checks found. Alone, the model is right about one such change in eight.
        private void Route(RunMap map, Dictionary<string, string> text, VariantContext context)
        {
            var checks = Findings(context, map);
            foreach (var id in map.Ids)
            {
                var old = map.Texts[id];
                var changes = ChangeScore.Diff(old, text[id]);
                var kept = changes.Where(c =>
                {
                    var type = EditType.Of(old, c, context.Spelling);
                    if (type != "punct-comma" && type != "punct-hyphen") return true;
                    if (old.Substring(c.Start, c.End - c.Start) == "," && c.Text.Length == 0 && CommaError(old, c.Start)) return true;
                    return checks.Any(f => f.Item1 == id && f.Item2.Start < c.End + 1 && c.Start < f.Item2.Start + f.Item2.Length + 1);
                }).ToList();
                if (kept.Count < changes.Count) text[id] = ChangeScore.Apply(old, kept);
            }
        }

        // Two words or more put in at one place were never a correction often enough to offer.
        private static void NoAdditions(RunMap map, Dictionary<string, string> text, VariantContext context)
        {
            foreach (var id in map.Ids)
            {
                var old = map.Texts[id];
                var changes = ChangeScore.Diff(old, text[id]);
                var kept = changes.Where(c => EditType.Of(old, c, context.Spelling) != "words-added").ToList();
                if (kept.Count < changes.Count) text[id] = ChangeScore.Apply(old, kept);
            }
        }

        // How the guide's glossary and the project's variables write their names: a word put in one of these forms is a fix.
        private static HashSet<string> Forms(VariantContext context)
        {
            var forms = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in (context.Glossary ?? new List<string>()).Concat(context.Names))
                foreach (var word in (name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    if (word.Any(char.IsUpper)) forms.Add(word);
            return forms;
        }

        private static readonly Regex Name = new Regex(@"(?<![\p{L}\d_/\\.@#$<{-])\p{L}[\p{L}\d]*(?![\p{L}\d_/\\@>}-]|\.[\p{L}\d])");

        // A name the guide or a variable writes its own way, put that way with no call. A form that only takes a first
        // capital is left alone where the lower-case word is a word of its own, as "windows" and "stop" are.
        private static void Named(RunMap map, Dictionary<string, string> text, VariantContext context)
        {
            var forms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in (context.Glossary ?? new List<string>()).Concat(context.Names))
                if (name != null && name.Length > 1 && name.Any(char.IsUpper) && name.All(char.IsLetterOrDigit)) forms[name] = name;
            if (forms.Count == 0) return;
            foreach (var id in map.Ids)
                text[id] = Name.Replace(text[id], m =>
                {
                    string form;
                    if (!forms.TryGetValue(m.Value, out form) || form == m.Value) return m.Value;
                    var lower = m.Value.ToLowerInvariant();
                    var plain = context.Spelling == null || context.Spelling.IsWord(lower, "en-US") != false;
                    return form.Skip(1).Any(char.IsUpper) || !plain ? form : m.Value;
                });
        }

        // Two changes a writer didn't ask for and no error needs: a comma dropped, and a word recapitalized mid-sentence.
        private static void Keep(RunMap map, Dictionary<string, string> text, bool byGrammar, HashSet<string> forms, bool addedOnly, bool loweredOnly)
        {
            foreach (var id in map.Ids)
            {
                var old = map.Texts[id];
                var changes = ChangeScore.Diff(old, text[id]);
                var kept = changes.Where(c =>
                {
                    var was = old.Substring(c.Start, c.End - c.Start);
                    if (was == "," && c.Text.Length == 0) return addedOnly || byGrammar && CommaError(old, c.Start);
                    if (was.Length == 0 || was == c.Text || !string.Equals(was, c.Text, StringComparison.OrdinalIgnoreCase)) return true;
                    if (forms == null || addedOnly && c.Text.Count(char.IsUpper) <= was.Count(char.IsUpper) || loweredOnly && c.Text.Count(char.IsUpper) >= was.Count(char.IsUpper)) return true;
                    if (forms.Contains(c.Text.Trim().Trim('.', ',', ';', ':', ')', '(', '"'))) return true;
                    // A sentence that starts here before or after the fix: a run-on gains its period, a fragment loses it.
                    var before = ChangeScore.Apply(old, changes.Where(x => x != c && x.End <= c.Start), 0, c.Start).TrimEnd();
                    // At a run's start the sentence may have begun before the markup.
                    return Starts(before, map.Before[id]) || Starts(old.Substring(0, c.Start).TrimEnd(), map.Before[id]);
                }).ToList();
                if (kept.Count < changes.Count) text[id] = ChangeScore.Apply(old, kept);
            }
        }

        private static readonly Regex That = new Regex(@"^,\s*that\s+(?!said\b|is,)");
        private static readonly Regex Predicate = new Regex(@"^,\s*(?:(?:also|then|now|only)\s+)?(?:is|are|was|were|will|can|cannot|has|have|does|do|must|may|should|could|would|exists?)\b");
        private static readonly Regex Second = new Regex(@"^,\s*(?:and|or|but)\s+(?:(?:also|then)\s+)?(?:to|is|are|was|were|will|can|cannot|has|have|does|must|may|should|could|would)\b");
        private static readonly Regex Introduces = new Regex(@"^\W*(?:if|when|whenever|while|after|before|once|unless|until|because|since|although|though|as|for|in|on|at|to|with|without|by|from|during|however|also|then|first|next|finally|otherwise|instead|so|but|and|or)\b", RegexOptions.IgnoreCase);
        private static readonly Regex Leaves = new Regex(@"\b(?:a|an|the|to|of|for|with)\s*$", RegexOptions.IgnoreCase);

        // Whether the comma at this place is wrong by the sentence's grammar: before "that", or cutting a subject from its
        // verb or one predicate from the next, or left after a word that needs what follows. A list's comma and one after
        // an opening phrase are the writer's to choose.
        private static bool CommaError(string text, int at)
        {
            var from = text.Substring(at);
            var before = text.Substring(0, at);
            var clause = before.Substring(before.LastIndexOfAny(new[] { '.', '!', '?', ':', ';' }) + 1);
            if (Leaves.IsMatch(before)) return true;
            // With another comma in the sentence this one may be half of a pair, or one of a list.
            if (clause.IndexOf(',') >= 0) return false;
            if (That.IsMatch(from)) return true;
            return !Introduces.IsMatch(clause) && (Predicate.IsMatch(from) || Second.IsMatch(from));
        }

        private static bool Starts(string before, char beforeRun)
        {
            return before.Length == 0 ? beforeRun == '\0' || ".!?:".IndexOf(beforeRun) >= 0 : ".!?:".IndexOf(before[before.Length - 1]) >= 0;
        }

        private static readonly Regex SentenceEnd = new Regex(@"(?<=[.!?][""”)]?)\s+(?=[""“(]?\p{Lu})");

        // Each run as one piece, or cut where the paragraph's sentences end.
        private static List<Piece> Pieces(RunMap map, Dictionary<string, string> text, bool bySentence)
        {
            var readable = new StringBuilder();
            var starts = new Dictionary<string, int>();
            foreach (var id in map.Ids)
            {
                starts[id] = readable.Length;
                readable.Append(text[id]);
            }
            var cuts = bySentence ? SentenceEnd.Matches(readable.ToString()).Cast<System.Text.RegularExpressions.Match>().Select(m => m.Index + m.Length).ToList() : new List<int>();
            var pieces = new List<Piece>();
            foreach (var id in map.Ids)
            {
                var from = 0;
                foreach (var cut in cuts.Select(c => c - starts[id]).Where(c => c > 0 && c < text[id].Length).Concat(new[] { text[id].Length }))
                {
                    pieces.Add(new Piece { Run = id, Text = text[id].Substring(from, cut - from), Sentence = cuts.Count(c => c <= starts[id] + from) });
                    from = cut;
                }
            }
            return pieces;
        }

        private static string Xml(string s) { return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"); }

        // The paragraph with markers around the pieces this call may edit, the rest of its text as context.
        private static string Marked(RunMap map, List<Piece> all, List<Piece> editable, Func<Piece, string> show)
        {
            var marked = Regex.Replace(map.Marked, @"⟦(r\d+)⟧(.*?)⟦/\1⟧", m =>
                string.Concat(all.Where(p => p.Run == m.Groups[1].Value).Select(p =>
                {
                    var n = editable.IndexOf(p);
                    return n < 0 ? Xml(p.Text) : "⟦r" + (n + 1) + "⟧" + Xml(show(p)) + "⟦/r" + (n + 1) + "⟧";
                }).ToArray()), RegexOptions.Singleline);
            return Regex.Replace(marked, @" xmlns(?::\w+)?=""[^""]*""", "");
        }

        private LlmResponse Ask(LlmRequest request, VariantContext context, RunMap map, List<Piece> all, List<Piece> editable, List<string> done, Job job)
        {
            var masks = new List<string>();
            var shown = editable.ToDictionary(p => p, p => _parts.Contains("mask") ? Mask(p, map, context, masks) : p.Text);
            var system = new StringBuilder(job.Narrow ?? Base);
            if (job.Narrow == null)
            {
                foreach (var w in Wordings.Where(w => _parts.Contains(w.Key))) system.Append(w.Value);
                if (_parts.Contains("kinds")) system.Append(Missed);
            }
            system.Append(job.System);
            var edits = _parts.Contains("edits");
            system.Append(edits
                ? "\n\nAnswer with one edit for each mistake: the piece's id, the kind of mistake, the original words copied exactly from the piece, " +
                  "with a neighboring word or two so they appear only once, and the words that replace them. If nothing is wrong, answer with no edits."
                : "\n\nAnswer with each piece you changed: its id and its complete new text, as plain text with no markup and no markers. If nothing " +
                  "is wrong, answer with no changes.");
            var user = new StringBuilder();
            var terms = context.Glossary.Where(t => editable.Any(p => p.Text.IndexOf(t, StringComparison.Ordinal) >= 0)).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
            if (terms.Count > 0) user.Append("Spell these terms exactly this way: " + string.Join(", ", terms.ToArray()) + ".\n");
            if (masks.Count > 0) user.Append("Keep each marker such as {{1}} exactly where its word belongs. It stands for a name, a number, or code.\n");
            if (done.Count > 0) user.Append("These are already corrected, so leave them: " + string.Join("; ", done.ToArray()) + ".\n");
            if (_parts.Contains("sent") && editable.Count < all.Count(p => p.Text.Trim().Length > 0)) user.Append("Only the marked sentence is yours to correct. The rest is there to read.\n");
            else if (masks.Count == 0 && done.Count == 0 && map.Ids.Count > 1) { var heads = Contracts.DescribeContinuations(map); if (heads.Length > 0) user.Append(heads + "\n"); }
            user.Append(job.User);
            var marked = Marked(map, all, editable, p => shown[p]);
            // Without tags the sentence reads as the writer sees it.
            if (_parts.Contains("plain")) marked = Regex.Replace(marked, "<[^>]*>", "");
            user.Append("Text:\n" + marked);

            if (job.Narrow == null) context.Asked = string.Join(" ", editable.Select(p => shown[p]).ToArray());
            var asked = new LlmRequest
            {
                System = system.ToString(), User = user.ToString(), Schema = edits ? EditsSchema : job.Schema ?? ChangesSchema, Task = "rewrite",
                Model = request.Model, MaxTokens = request.MaxTokens, Effort = job.Effort ?? (_parts.Contains("low") ? "low" : request.Effort),
                Temperature = _parts.Contains("temp0") ? 0 : (double?)null
            };
            var response = context.Model.Complete(asked);
            var partial = _parts.Contains("sent") && editable.Count < all.Count(p => p.Text.Trim().Length > 0);
            var made = Read(response, job, edits, editable, shown, masks, partial);
            // Stage attribution is told what the first answer said.
            var said = editable.ToDictionary(p => p, p => p.Said);
            foreach (var p in editable) { p.Text = made[p]; p.Said = said[p]; }
            return response;
        }

        // Each piece as one answer leaves it.
        private Dictionary<Piece, string> Read(LlmResponse response, Job job, bool edits, List<Piece> editable, Dictionary<Piece, string> shown, List<string> masks, bool partial)
        {
            var result = editable.ToDictionary(p => p, p => p.Text);
            JObject json;
            try { json = JObject.Parse(response.Text); }
            catch (JsonException) { return result; }

            var after = editable.ToDictionary(p => p, p => shown[p]);
            Func<JToken, Piece> piece = t =>
            {
                int n;
                var id = (string)t["run_id"] ?? "";
                return id.StartsWith("r") && int.TryParse(id.Substring(1), out n) && n >= 1 && n <= editable.Count ? editable[n - 1] : null;
            };
            if (edits)
                foreach (var e in json["edits"] ?? new JArray())
                {
                    var p = piece(e);
                    string original = (string)e["original"] ?? "", replacement = (string)e["replacement"] ?? "";
                    if (p == null || original.Length == 0 || original == replacement) continue;
                    var at = after[p].IndexOf(original, StringComparison.Ordinal);
                    // A span that isn't there, or is there twice, can't be placed; a change its kind doesn't cover isn't made.
                    if (at < 0 || after[p].IndexOf(original, at + 1, StringComparison.Ordinal) >= 0 || !Fits((string)e["kind"], original, replacement)) continue;
                    after[p] = after[p].Remove(at, original.Length).Insert(at, replacement);
                }
            else
                foreach (var c in json["changes"] ?? new JArray())
                {
                    var p = piece(c);
                    if (p == null) continue;
                    var now = RunText.Unescape((string)c["text"] ?? "", shown[p]);
                    p.Said = Unmask(now, masks);
                    if (now.Trim().Length == 0 || RunText.AddsMarkup(now, shown[p])) continue;
                    after[p] = job.Allow == null ? now : Allowed(shown[p], now, job.Allow);
                }
            foreach (var p in editable)
            {
                var now = after[p];
                if (now == shown[p]) continue;
                // A marker lost, doubled or invented leaves the piece as it was.
                if (masks.Count > 0)
                {
                    var wrong = false;
                    for (var i = 0; i < masks.Count; i++)
                        wrong |= Count(now, "{{" + (i + 1) + "}}") != Count(shown[p], "{{" + (i + 1) + "}}");
                    if (wrong) continue;
                    now = Unmask(now, masks);
                }
                // A piece that ended in a space before the next sentence keeps it.
                if (partial && p.Text.Length > p.Text.TrimEnd().Length) now = now.TrimEnd() + p.Text.Substring(p.Text.TrimEnd().Length);
                result[p] = now;
            }
            return result;
        }

        private static string Unmask(string s, List<string> masks)
        {
            return Regex.Replace(s, @"\{\{(\d+)\}\}", m => { var i = int.Parse(m.Groups[1].Value) - 1; return i >= 0 && i < masks.Count ? masks[i] : m.Value; });
        }

        private static int Count(string s, string part)
        {
            var n = 0;
            for (var at = s.IndexOf(part, StringComparison.Ordinal); at >= 0; at = s.IndexOf(part, at + part.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        // What no correction may rewrite: addresses, paths, options, file names, identifiers, and numbers with their units.
        private static readonly Regex Technical = new Regex(
            @"https?://[^\s<>""]+[^\s<>"".,;:!?)]|[\w.+-]+@[\w-]+(?:\.[\w-]+)+|(?<![\w-])--?[A-Za-z][\w-]*|(?:~|\.{0,2})/[\w./-]*\w|\b[\w-]+(?:\.[\w-]+)*\.(?:md|json|yaml|yml|toml|xml|htm|html|txt|conf|ini|js|ts|py|sh|exe|dll|log|lock)\b" +
            @"|\b[A-Za-z]+(?:_[A-Za-z0-9]+)+\b|\b[a-z]+[A-Z]\w*\b|\b[A-Z][a-z0-9]+[A-Z]\w*\b|\b\w+\(\)|\b[A-Z]{2,}(?:-?\d+)?\b|\b\d+(?:[.,:]\d+)*(?:\s?(?:ms|s|KB|MB|GB|TB|kB|px|pt|Hz|kHz|MHz|GHz|V|mA|A|W|mm|cm|%)(?![\w]))?",
            RegexOptions.Compiled);

        private static string Mask(Piece piece, RunMap map, VariantContext context, List<string> masks)
        {
            Func<string, string> put = token => { masks.Add(token); return "{{" + masks.Count + "}}"; };
            if (MeaningGuard.InCode(map.Runs[piece.Run])) return put(piece.Text);
            var s = Technical.Replace(piece.Text, m => put(m.Value));
            return Regex.Replace(s, @"(?<![\w{])\p{L}[\p{L}\p{N}]+(?![\w}])", m =>
            {
                var w = m.Value;
                if (Corrections.IsTechnicalName(w.ToLowerInvariant()) || context.Glossary.Contains(w, StringComparer.Ordinal)) return put(w);
                // A word the dictionary doesn't know and the project writes elsewhere is a name of this project.
                var known = context.Spelling == null ? null : context.Spelling.IsWord(w, "en-US");
                return known == false && context.Judge.InProject != null && context.Judge.InProject(w) ? put(w) : w;
            });
        }

        // The no-AI checks over the paragraph, put into its runs.
        private static void Check(VariantContext context, RunMap map, Dictionary<string, string> text, List<string> done)
        {
            foreach (var found in Findings(context, map))
            {
                var old = text[found.Item1];
                var f = found.Item2;
                text[found.Item1] = old.Remove(f.Start, f.Length).Insert(f.Start, f.Replacement);
                if (f.Length > 0 && f.Replacement.Length > 0) done.Add(old.Substring(f.Start, f.Length) + " to " + f.Replacement);
            }
        }

        /// <summary>What the no-AI checks find in the paragraph: the run, and the finding placed within it, last first.</summary>
        internal static List<Tuple<string, GrammarFinding>> Findings(VariantContext context, RunMap map)
        {
            var spans = new List<Tuple<string, int, int>>();
            var readable = new StringBuilder();
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                    if (c is XmlCharacterData)
                    {
                        if (c.NodeType == XmlNodeType.Comment) continue;
                        var id = map.Ids.FirstOrDefault(i => map.Runs[i] == c);
                        if (id != null) spans.Add(Tuple.Create(id, readable.Length, c.Value.Length));
                        readable.Append(c.Value);
                    }
                    else if (c.NodeType == XmlNodeType.Element)
                    {
                        // A variable or an image shows as something the checks can't read: a place no correction touches.
                        if (GrammarCheck.StandsForSomething((XmlElement)c)) readable.Append('\uFFFC');
                        else walk(c);
                    }
            };
            walk(context.Paragraph);
            var all = readable.ToString();
            var found = GrammarCheck.Of(all, new GrammarContext
            {
                Spelling = context.Spelling, Language = "en-US", IsParagraph = GrammarCheck.IsRunningText(context.Paragraph),
                AsWritten = GrammarCheck.Forms(context.Paragraph.OwnerDocument.DocumentElement.InnerText, context.Glossary),
                IsName = w => context.Glossary.Contains(w, StringComparer.OrdinalIgnoreCase) || context.Judge.InProject != null && context.Judge.InProject(w),
                // Code, labels and variables: whatever isn't in a run a correction may write to.
                IsProtected = i => !spans.Any(s => i >= s.Item2 && i < s.Item2 + s.Item3 && !MeaningGuard.InCode(map.Runs[s.Item1]) && !InLabel(map.Runs[s.Item1])),
                IsBoundary = i => i > 0 && i < all.Length && spans.Any(s => s.Item2 == i || s.Item2 + s.Item3 == i)
            });
            var placed = new List<Tuple<string, GrammarFinding>>();
            // Judged right too rarely on natural text to be shown at all (capital 3 of 32, agreement 10 of 40).
            foreach (var f in found.Where(f => f.RuleId != GrammarCheck.Capital && f.RuleId != GrammarCheck.Agreement).OrderByDescending(f => f.Start))
            {
                var span = spans.FirstOrDefault(s => f.Start >= s.Item2 && f.Start + f.Length <= s.Item2 + s.Item3);
                if (span != null) placed.Add(Tuple.Create(span.Item1, new GrammarFinding { RuleId = f.RuleId, Start = f.Start - span.Item2, Length = f.Length, Replacement = f.Replacement }));
            }
            return placed;
        }

        internal static bool InLabel(XmlNode run)
        {
            for (var n = run.ParentNode; n != null; n = n.ParentNode)
                if (n.LocalName == "b" || n.Attributes != null && n.Attributes["class"] != null && n.Attributes["class"].Value.IndexOf("uicontrol", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static readonly Regex Token = new Regex(@"\p{L}+(?:['’]\p{L}+)*|\d+(?:[.,:]\d+)*|[^\s]");
        private static readonly HashSet<string> Function = new HashSet<string>("a an the to of and as is are be been was were has have had it in on for that if you can will do does did by with from at or".Split(' '));
        private static readonly HashSet<string> Kept = new HashSet<string>("must shall should may might can could will would not no never".Split(' '));

        private static List<string> Words(string s) { return Token.Matches(s).Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).ToList(); }

        /// <summary>Whether a change is of the kind it says it is.</summary>
        internal static bool Fits(string kind, string original, string replacement)
        {
            var a = Words(original);
            var b = Words(replacement);
            var lower = a.Select(w => w.ToLowerInvariant()).ToList();
            var next = b.Select(w => w.ToLowerInvariant()).ToList();
            if (kind != "doubled-word" && Kept.Any(w => next.Count(x => x == w) < lower.Count(x => x == w))) return false;
            Func<Func<string, bool>, bool> sameWithout = drop => string.Join(" ", lower.Where(w => !drop(w)).ToArray()) == string.Join(" ", next.Where(w => !drop(w)).ToArray());
            Func<string, string> squeeze = s => Regex.Replace(s, @"\s", "");
            var gone = a.ToList();
            var come = b.ToList();
            foreach (var w in b) gone.Remove(w);
            foreach (var w in a) come.Remove(w);
            var small = gone.Count <= 2 && come.Count <= 2;
            var alike = Alike(string.Concat(gone.ToArray()), string.Concat(come.ToArray()));
            switch (kind)
            {
                case "spelling": return small && alike;
                case "doubled-word": return b.Count < a.Count && come.Count == 0 && gone.All(w => lower.Count(x => x == w.ToLowerInvariant()) > 1);
                case "article": return sameWithout(w => w == "a" || w == "an" || w == "the");
                case "agreement":
                case "verb-form": return small && come.All(w => Function.Contains(w.ToLowerInvariant()) || gone.Any(g => Alike(g, w)));
                case "confused-word": return small && gone.Count > 0 && alike;
                case "apostrophe": return Regex.Replace(original, "['’]", "") == Regex.Replace(replacement, "['’]", "");
                case "missing-word": return gone.Count == 0 && come.Count <= 2;
                case "capital": return string.Equals(original, replacement, StringComparison.OrdinalIgnoreCase) && !a.Zip(b, (x, y) => x != y && Corrections.IsTechnicalName(x)).Any(x => x);
                case "end-mark": return squeeze(original).TrimEnd('.', '!', '?', ':') == squeeze(replacement).TrimEnd('.', '!', '?', ':');
                case "introduction-comma": return squeeze(original).Replace(",", "") == squeeze(replacement).Replace(",", "");
                case "comma-splice":
                case "run-on":
                case "fragment": return sameWithout(w => w.All(c => !char.IsLetterOrDigit(c)) || w == "and" || w == "so" || w == "but");
                case "spacing": return squeeze(original) == squeeze(replacement);
                default: return false;
            }
        }

        // One word in another form: at least half of its letters in the same order.
        internal static bool Alike(string a, string b)
        {
            a = a.ToLowerInvariant();
            b = b.ToLowerInvariant();
            var d = new int[a.Length + 1, b.Length + 1];
            for (var i = 1; i <= a.Length; i++)
                for (var j = 1; j <= b.Length; j++)
                    d[i, j] = a[i - 1] == b[j - 1] ? d[i - 1, j - 1] + 1 : Math.Max(d[i - 1, j], d[i, j - 1]);
            return d[a.Length, b.Length] * 2 >= Math.Max(a.Length, b.Length);
        }
    }
}

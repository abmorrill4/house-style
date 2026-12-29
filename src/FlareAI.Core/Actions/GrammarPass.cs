using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// Fix Grammar over one paragraph. One call proposes corrections, the changes no correction needs are taken out by rule,
    /// and each change left is shown to the model beside the text as written, in both orders, so that only what it reads as
    /// wrong both times is dropped (docs/testing/GRAMMAR.md).
    /// </summary>
    internal sealed class GrammarPass
    {
        /// <summary>One request's answer as JSON, or null when it isn't in the format asked for.</summary>
        public Func<LlmRequest, JObject> Ask;
        public string Model, Effort;
        public int MaxTokens, Parallelism = 1;
        /// <summary>The guide's glossary terms and abbreviations, and the values of its variables.</summary>
        public IList<string> Glossary, Names;
        public ISpelling Spelling;
        public string Language = "en-US";
        /// <summary>The no-AI checks know English only.</summary>
        public bool English { get { return string.IsNullOrEmpty(Language) || Language.StartsWith("en", StringComparison.OrdinalIgnoreCase); } }
        /// <summary>Whether another file of the project writes a word; null outside a project.</summary>
        public Func<string, bool> InProject;
        /// <summary>Told the paragraph's text after each step. The grammar bench reads it.</summary>
        public Action<string, RunMap, IDictionary<string, string>> Trace;

        internal sealed class Result
        {
            /// <summary>The changed runs, in the form of a rewrite's answer.</summary>
            public JObject Answer;
            /// <summary>Changes offered that didn't pass in both orders: never made without asking (<see cref="GrammarEvidence"/>).</summary>
            public readonly HashSet<string> Unpassed = new HashSet<string>(StringComparer.Ordinal);
            /// <summary>What to tell the writer about each change left out: the text as written was chosen both times, or the answer
            /// couldn't be used.</summary>
            public readonly List<string> Refused = new List<string>();
            /// <summary>What the no-AI checks found in the text as written, by run.</summary>
            public List<Tuple<string, GrammarFinding>> Checks;
        }

        private static readonly JObject ChangesSchema = Object(new JObject
        {
            ["changes"] = new JObject { ["type"] = "array", ["items"] = Object(new JObject { ["run_id"] = Text(), ["text"] = Text() }) }
        });
        private static readonly JObject ChooseSchema = Object(new JObject
        {
            ["correct"] = new JObject { ["type"] = "string", ["enum"] = new JArray("A", "B", "both", "neither") }
        });

        private static JObject Text() { return new JObject { ["type"] = "string" }; }

        private static JObject Object(JObject properties)
        {
            return new JObject { ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false, ["required"] = new JArray(properties.Properties().Select(p => (object)p.Name).ToArray()) };
        }

        private string Prompt(string name)
        {
            return PromptBuilder.BuiltIn(name).Replace("\r\n", "\n").TrimEnd()
                .Replace("{language}", Named(Language, false)).Replace("{tongue}", Named(Language, true));
        }

        // The topic's language as the model is told it: with its country for the text, without for the standard judged by.
        private static string Named(string code, bool tongue)
        {
            if (string.IsNullOrEmpty(code) || string.Equals(code, "en-US", StringComparison.OrdinalIgnoreCase)) return tongue ? "English" : "US English";
            try
            {
                var culture = CultureInfo.GetCultureInfo(code);
                while (tongue && !culture.IsNeutralCulture && culture.Parent.Name.Length > 0) culture = culture.Parent;
                return culture.EnglishName;
            }
            catch (ArgumentException) { return code; }
        }

        public Result Run(XmlElement paragraph)
        {
            var map = RunMap.Of(new List<XmlNode> { paragraph });
            var text = map.Ids.ToDictionary(id => id, id => map.Texts[id]);
            var done = new List<string>();
            var result = new Result { Checks = Findings(paragraph, map) };
            Check(map, text, result.Checks, done);
            Step("checks", map, text);
            Propose(paragraph, map, text, done, result);
            Step("model", map, text);
            KeepWriters(map, text);
            NoAdditions(map, text);
            NoFillers(paragraph, map, text);
            Choose(paragraph, map, text, result);
            Route(paragraph, map, text);
            UseNames(map, text);
            Step("kept", map, text);
            var changes = new JArray(map.Ids.Where(id => text[id] != map.Texts[id]).Select(id => (object)new JObject { ["run_id"] = id, ["text"] = text[id] }).ToArray());
            result.Answer = new JObject { ["findings"] = new JArray(), ["changes"] = changes, ["needs_restructure"] = false, ["note"] = "", ["revised"] = "" };
            return result;
        }

        private void Step(string name, RunMap map, IDictionary<string, string> text) { Trace?.Invoke(name, map, text); }

        private LlmRequest Request(string system, string user, JObject schema)
        {
            return new LlmRequest { Task = "rewrite", System = system, User = user, Schema = schema, Model = Model, MaxTokens = MaxTokens, Effort = Effort };
        }

        // ---- The call that proposes ----

        private void Propose(XmlElement paragraph, RunMap map, Dictionary<string, string> text, List<string> done, Result result)
        {
            var editable = map.Ids.Where(id => text[id].Trim().Length > 0).ToList();
            if (editable.Count == 0) return;
            var masks = new List<string>();
            var shown = editable.ToDictionary(id => id, id => Mask(id, text[id], map, masks));
            var user = new StringBuilder();
            var terms = Glossary.Where(t => editable.Any(id => text[id].IndexOf(t, StringComparison.Ordinal) >= 0)).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
            if (terms.Count > 0) user.Append("Spell these terms exactly this way: " + string.Join(", ", terms.ToArray()) + ".\n");
            if (masks.Count > 0) user.Append("Keep each marker such as {{1}} exactly where its word belongs. It stands for a name, a number, or code.\n");
            if (done.Count > 0) user.Append("These are already corrected, so leave them: " + string.Join("; ", done.ToArray()) + ".\n");
            if (masks.Count == 0 && done.Count == 0 && map.Ids.Count > 1) { var heads = Contracts.DescribeContinuations(map); if (heads.Length > 0) user.Append(heads + "\n"); }
            user.Append("Text:\n" + Marked(map, editable, text, shown));

            var after = Answered(user.ToString(), editable, shown, masks);
            if (after == null)
            {
                result.Refused.Add("House Style couldn't check \"" + Short(paragraph.InnerText) + "\" because the AI's answer wasn't complete. Run Fix Grammar again.");
                return;
            }
            // An answer that empties a run or loses a marker is asked for once more, and only those runs are taken from it.
            var lost = editable.Where(run => after[run] != shown[run] && !Usable(after[run], shown[run], masks)).ToList();
            if (lost.Count > 0)
            {
                user.Append("\nYour last answer lost a marker, removed all of a run's text, or answered under the wrong run_id. Keep every marker, and give each text under its own run_id.");
                var again = Answered(user.ToString(), editable, shown, masks);
                foreach (var run in lost)
                {
                    if (again != null && again[run] != shown[run] && Usable(again[run], shown[run], masks)) after[run] = again[run];
                    else
                    {
                        result.Refused.Add(NotOffered(text[run], after[run].Trim().Length == 0));
                        after[run] = shown[run];
                    }
                }
            }
            foreach (var run in editable)
                if (after[run] != shown[run]) text[run] = masks.Count > 0 ? Unmask(after[run], masks) : after[run];
        }

        // One answer's text for each run, the runs it says nothing about as shown; null when the answer can't be read.
        private Dictionary<string, string> Answered(string user, List<string> editable, Dictionary<string, string> shown, List<string> masks)
        {
            var json = Ask(Request(Prompt("action-fix-grammar.md"), user, ChangesSchema));
            if (json == null || !(json["changes"] is JArray)) return null;
            var after = new Dictionary<string, string>(shown);
            foreach (var c in (JArray)json["changes"])
            {
                int n;
                var id = (string)c["run_id"] ?? "";
                if (!id.StartsWith("r", StringComparison.Ordinal) || !int.TryParse(id.Substring(1), out n) || n < 1 || n > editable.Count) continue;
                var run = editable[n - 1];
                var now = RunText.Unescape((string)c["text"] ?? "", shown[run]);
                // A brace of a marker dropped beside a bracket or a period is put back.
                if (masks.Count > 0) now = HalfMarker.Replace(now, "{{$1}}");
                after[run] = now;
            }
            return after;
        }

        private static readonly Regex HalfMarker = new Regex(@"\{\{(\d+)\}(?!\})|(?<!\{)\{(\d+)\}\}");

        private static bool Usable(string now, string shown, List<string> masks)
        {
            return now.Trim().Length > 0 && !RunText.AddsMarkup(now, shown) &&
                   Enumerable.Range(1, masks.Count).All(i => Count(now, "{{" + i + "}}") == Count(shown, "{{" + i + "}}"));
        }

        // A run the answer emptied is often a stray mark between two links, which only the writer can take out.
        private static string NotOffered(string text, bool removed)
        {
            var quote = Short(text);
            return removed
                ? "The AI suggested removing \"" + quote + "\" next to a link or formatted text. House Style can't offer that, so check it yourself."
                : "House Style left \"" + quote + "\" as it was. The AI's correction changed a name, number, or code in it.";
        }

        // The start of a text, as a line to the writer quotes it.
        private static string Short(string text)
        {
            var quote = text.Trim();
            if (quote.Length <= 40) return quote;
            var cut = quote.LastIndexOf(' ', 40);
            return quote.Substring(0, cut > 0 ? cut : 40) + "…";
        }

        // The paragraph with markers around the runs the call may edit, the rest of its text as context.
        private static string Marked(RunMap map, List<string> editable, Dictionary<string, string> text, Dictionary<string, string> shown)
        {
            var marked = Regex.Replace(map.Marked, @"⟦(r\d+)⟧(.*?)⟦/\1⟧", m =>
            {
                var id = m.Groups[1].Value;
                var n = editable.IndexOf(id);
                return n < 0 ? Xml(text[id]) : "⟦r" + (n + 1) + "⟧" + Xml(shown[id]) + "⟦/r" + (n + 1) + "⟧";
            }, RegexOptions.Singleline);
            return Regex.Replace(marked, @" xmlns(?::\w+)?=""[^""]*""", "");
        }

        private static string Xml(string s) { return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"); }

        // What no correction may rewrite: addresses, paths, options, file names, identifiers, and numbers with their units.
        private static readonly Regex Technical = new Regex(
            @"https?://[^\s<>""]+[^\s<>"".,;:!?)]|[\w.+-]+@[\w-]+(?:\.[\w-]+)+|(?<![\w-])--?[A-Za-z][\w-]*|(?:~|\.{0,2})/[\w./-]*\w|\b[\w-]+(?:\.[\w-]+)*\.(?:md|json|yaml|yml|toml|xml|htm|html|txt|conf|ini|js|ts|py|sh|exe|dll|log|lock)\b" +
            @"|\b[A-Za-z]+(?:_[A-Za-z0-9]+)+\b|\b[a-z]+[A-Z]\w*\b|\b[A-Z][a-z0-9]+[A-Z]\w*\b|\b\w+\(\)|\b[A-Z]{2,}(?:-?\d+)?\b|\b\d+(?:[.,:]\d+)*(?:\s?(?:ms|s|KB|MB|GB|TB|kB|px|pt|Hz|kHz|MHz|GHz|V|mA|A|W|mm|cm|%)(?![\w]))?",
            RegexOptions.Compiled);

        // The model never sees what it mustn't change: each such word is a marker.
        private string Mask(string id, string text, RunMap map, List<string> masks)
        {
            Func<string, string> put = token => { masks.Add(token); return "{{" + masks.Count + "}}"; };
            if (MeaningGuard.InCode(map.Runs[id])) return put(text);
            var s = Technical.Replace(text, m => put(m.Value));
            return Regex.Replace(s, @"(?<![\w{])\p{L}[\p{L}\p{N}]+(?![\w}])", m =>
            {
                var w = m.Value;
                if (Corrections.IsTechnicalName(w.ToLowerInvariant()) || Glossary.Contains(w, StringComparer.Ordinal)) return put(w);
                // A word the dictionary doesn't know and the project writes elsewhere is a name of this project.
                var known = Spelling == null ? null : Spelling.IsWord(w, Language);
                return known == false && InProject != null && InProject(w) ? put(w) : w;
            });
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

        // ---- The checks that need no AI ----

        private static void Check(RunMap map, Dictionary<string, string> text, List<Tuple<string, GrammarFinding>> findings, List<string> done)
        {
            foreach (var found in findings)
            {
                var old = text[found.Item1];
                var f = found.Item2;
                text[found.Item1] = old.Remove(f.Start, f.Length).Insert(f.Start, f.Replacement);
                if (f.Length > 0 && f.Replacement.Length > 0) done.Add(old.Substring(f.Start, f.Length) + " to " + f.Replacement);
            }
        }

        /// <summary>What the no-AI checks find in the paragraph: the run, and the finding placed within it, last first.</summary>
        internal List<Tuple<string, GrammarFinding>> Findings(XmlElement paragraph, RunMap map)
        {
            var spans = new List<Tuple<string, int, int>>();
            var readable = new StringBuilder();
            var removed = TrackedChanges.RemoveIds(paragraph.OwnerDocument);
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
                    else if (c.NodeType == XmlNodeType.Element && !TrackedChanges.IsDeleted(c, removed))
                    {
                        // A variable or an image shows as something the checks can't read: a place no correction touches.
                        if (GrammarCheck.StandsForSomething((XmlElement)c)) readable.Append('\uFFFC');
                        else walk(c);
                    }
            };
            walk(paragraph);
            var all = readable.ToString();
            if (!English) return new List<Tuple<string, GrammarFinding>>();
            var found = GrammarCheck.Of(all, new GrammarContext
            {
                Spelling = Spelling, Language = Language, IsParagraph = GrammarCheck.IsRunningText(paragraph),
                AsWritten = GrammarCheck.Forms(paragraph.OwnerDocument.DocumentElement.InnerText, Glossary),
                AsNamed = GrammarCheck.Names(Glossary),
                IsName = w => Glossary.Contains(w, StringComparer.OrdinalIgnoreCase) || InProject != null && InProject(w),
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

        // ---- What is taken out by rule ----

        // Keeps of a run's changes only those the test passes.
        private static void Only(RunMap map, Dictionary<string, string> text, Func<string, string, List<TextChange>, TextChange, bool> keep)
        {
            foreach (var id in map.Ids)
            {
                var old = map.Texts[id];
                var changes = TextChanges.Diff(old, text[id]);
                var kept = changes.Where(c => keep(id, old, changes, c)).ToList();
                if (kept.Count < changes.Count) text[id] = TextChanges.Apply(old, kept);
            }
        }

        // Two changes a writer didn't ask for and no error needs: a comma dropped where the grammar allows it, and a
        // capital taken from a word in the middle of a sentence.
        private void KeepWriters(RunMap map, Dictionary<string, string> text)
        {
            var forms = new HashSet<string>(Glossary.Concat(Names).SelectMany(n => (n ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                                                    .Where(w => w.Any(char.IsUpper)), StringComparer.Ordinal);
            Only(map, text, (id, old, changes, c) =>
            {
                var was = old.Substring(c.Start, c.End - c.Start);
                if (was == "," && c.Text.Length == 0) return CommaError(old, c.Start);
                if (was.Length == 0 || was == c.Text || !string.Equals(was, c.Text, StringComparison.OrdinalIgnoreCase)) return true;
                if (c.Text.Count(char.IsUpper) >= was.Count(char.IsUpper)) return true;
                if (forms.Contains(c.Text.Trim().Trim('.', ',', ';', ':', ')', '(', '"'))) return true;
                // A sentence that starts here before or after the fix: a run-on gains its period, a fragment loses it.
                var before = TextChanges.Apply(old, changes.Where(x => x != c && x.End <= c.Start), 0, c.Start).TrimEnd();
                // At a run's start the sentence may have begun before the markup.
                return Starts(before, map.Before[id]) || Starts(old.Substring(0, c.Start).TrimEnd(), map.Before[id]);
            });
        }

        private static bool Starts(string before, char beforeRun)
        {
            return before.Length == 0 ? beforeRun == '\0' || ".!?:".IndexOf(beforeRun) >= 0 : ".!?:".IndexOf(before[before.Length - 1]) >= 0;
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

        // Two words or more put in at one place were never a correction often enough to offer.
        private void NoAdditions(RunMap map, Dictionary<string, string> text)
        {
            Only(map, text, (id, old, changes, c) => GrammarEdit.TypeOf(old, c, Spelling) != "words-added");
        }

        // An article or a subject isn't missing where the text leaves them out on purpose.
        private void NoFillers(XmlElement paragraph, RunMap map, Dictionary<string, string> text)
        {
            Only(map, text, (id, old, changes, c) =>
            {
                var type = GrammarEdit.TypeOf(old, c, Spelling);
                return type != "article-added" && type != "subject-added" || !Clipped(paragraph, map.Ids.TakeWhile(i => i != id).Sum(i => map.Texts[i].Length) + c.Start);
            });
        }

        private static readonly Regex SentenceEnd = new Regex(@"(?<=[.!?][""”)]?)\s+(?=[""“(]?\p{Lu})");
        private static readonly Regex Entry = new Regex(@"^\W*(fix|fixed|add|added|change|changed|remove|removed|improve|improved|update|updated|deprecate|deprecated|bump|bumped)\b", RegexOptions.IgnoreCase);

        /// <summary>
        /// Whether the sentence at a place leaves articles and subjects out on purpose. A paragraph is written in full and a
        /// heading is not. A list item or a table cell is judged sentence by sentence: full where the sentence ends in a
        /// mark and has its subject and verb or gives an instruction. A changelog line is not.
        /// </summary>
        internal static bool Clipped(XmlElement block, int at)
        {
            var text = Readable(block);
            var tag = block.LocalName;
            for (var up = block.ParentNode as XmlElement; tag == "p" && up != null; up = up.ParentNode as XmlElement)
                if (up.LocalName == "li" || up.LocalName == "td" || up.LocalName == "th") tag = up.LocalName;
            if (tag == "th" || tag == "dt" || tag.Length == 2 && tag[0] == 'h' && char.IsDigit(tag[1])) return true;
            if (tag != "li" && tag != "td") return false;
            int start = 0, end = text.Length;
            foreach (Match m in SentenceEnd.Matches(text))
                if (m.Index + m.Length <= at) start = m.Index + m.Length;
                else { end = m.Index; break; }
            var sentence = text.Substring(start, end - start).Trim().TrimEnd('"', '\u201D', ')');
            if (sentence.Length == 0 || ".?!".IndexOf(sentence[sentence.Length - 1]) < 0) return true;
            if (tag == "li" && Entry.IsMatch(text)) return true;
            return Nlp.Register.IsClipped(text, Math.Min(at, text.Length), tag);
        }

        // The element's text nodes joined, comments left out.
        private static string Readable(XmlNode element) { return Text(element, null, null); }

        // The same, with some of the runs changed.
        private static string Text(XmlNode element, RunMap map, IDictionary<string, string> changes)
        {
            var sb = new StringBuilder();
            var removed = TrackedChanges.RemoveIds(element.OwnerDocument);
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                    if (c is XmlCharacterData)
                    {
                        if (c.NodeType == XmlNodeType.Comment) continue;
                        var id = map == null ? null : map.Ids.FirstOrDefault(i => map.Runs[i] == c);
                        string changed;
                        sb.Append(id != null && changes.TryGetValue(id, out changed) ? changed : c.Value);
                    }
                    else if (c.NodeType == XmlNodeType.Element && !TrackedChanges.IsDeleted(c, removed)) walk(c);
            };
            walk(element);
            return sb.ToString();
        }

        // ---- Each change against the text as written ----

        private sealed class Choice
        {
            public string Id, Was, Now, First, Second;
            public TextChange Change;
        }

        /// <summary>
        /// Each change is shown beside the text without it, in both orders. The text as written chosen both times leaves the
        /// change out; the changed text chosen both times passes it; anything between is offered. What a check made is asked about
        /// too, unless the check is one that changes text without asking.
        /// </summary>
        private void Choose(XmlElement paragraph, RunMap map, Dictionary<string, string> text, Result result)
        {
            var trusted = Findings(paragraph, map).Where(f => !GrammarEvidence.Offered.Contains(f.Item2.RuleId)).ToList();
            var asMade = new Dictionary<string, string>(text);
            var choices = new List<Choice>();
            foreach (var id in map.Ids)
            {
                var old = map.Texts[id];
                if (text[id] == old) continue;
                var all = TextChanges.Diff(old, asMade[id]);
                var sure = trusted.Where(f => f.Item1 == id).Select(f => f.Item2).ToList();
                // The run as each of those findings, and each pair of them, would leave it.
                var made = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < sure.Count; i++)
                    for (var j = i; j < sure.Count; j++)
                        made.Add(TextChanges.Apply(old, (i == j ? new[] { sure[i] } : new[] { sure[j], sure[i] }).OrderBy(f => f.Start).Select(Change)));
                foreach (var c in all)
                {
                    if (made.Contains(TextChanges.Apply(old, new[] { c }))) continue;
                    // Both versions carry every other change, so that a second error nearby can't make both read wrong.
                    var without = new Dictionary<string, string>(asMade) { [id] = Without(old, all, new[] { c.Key }, sure) };
                    var before = Text(paragraph, map, without);
                    var after = Text(paragraph, map, asMade);
                    // The sentence the change stands in, found in the text as written.
                    var at = 0;
                    while (at < before.Length && at < after.Length && before[at] == after[at]) at++;
                    int start = 0, end = before.Length;
                    foreach (Match m in SentenceEnd.Matches(before))
                        if (m.Index + m.Length <= at) start = m.Index + m.Length;
                        else if (m.Index > at + (c.End - c.Start)) { end = m.Index; break; }
                    var was = before.Substring(start, end - start).Trim();
                    var now = after.Substring(start, Math.Max(0, Math.Min(after.Length, end + after.Length - before.Length) - start)).Trim();
                    if (was != now) choices.Add(new Choice { Id = id, Change = c, Was = was, Now = now });
                }
            }
            if (choices.Count == 0) return;
            var tag = paragraph.LocalName;
            var system = Prompt("action-fix-grammar-choose.md") + (tag == "li" ? " This text is a list item." : tag == "td" || tag == "th" ? " This text is a table cell."
                : tag.Length == 2 && tag[0] == 'h' ? " This text is a heading." : "");
            ActionRunner.WarmThenParallel(choices.Count * 2, Parallelism, i =>
            {
                var choice = choices[i / 2];
                if (i % 2 == 0) choice.First = Picked(system, choice.Was, choice.Now);
                else choice.Second = Picked(system, choice.Now, choice.Was);
            });
            var refused = new List<Choice>();
            foreach (var choice in choices)
            {
                if (choice.First == "B" && choice.Second == "A") continue;
                var old = map.Texts[choice.Id];
                var c = choice.Change;
                if (choice.First == "A" && choice.Second == "B") { refused.Add(choice); continue; }
                result.Unpassed.Add(GrammarEvidence.Key(choice.Id, old.Substring(0, c.Start), c.Text));
            }
            foreach (var id in refused.Select(r => r.Id).Distinct().ToList())
            {
                var old = map.Texts[id];
                text[id] = Without(old, TextChanges.Diff(old, asMade[id]), refused.Where(r => r.Id == id).Select(r => r.Change.Key),
                                   trusted.Where(f => f.Item1 == id).Select(f => f.Item2).ToList());
            }
            foreach (var r in refused) result.Refused.Add(LeftAs(map.Texts[r.Id], r.Change));
        }

        private static TextChange Change(GrammarFinding f) { return new TextChange { Start = f.Start, End = f.Start + f.Length, Text = f.Replacement }; }

        // The run with every change but those dropped. A check's own correction that a dropped change had written over stays.
        private static string Without(string old, List<TextChange> all, IEnumerable<string> dropped, List<GrammarFinding> sure)
        {
            var drop = new HashSet<string>(dropped, StringComparer.Ordinal);
            var kept = all.Where(c => !drop.Contains(c.Key)).ToList();
            var gone = all.Where(c => drop.Contains(c.Key)).ToList();
            foreach (var f in sure.Select(Change))
                if (gone.Any(c => f.Start <= c.End && c.Start <= f.End) && !kept.Any(c => f.Start <= c.End && c.Start <= f.End)) kept.Add(f);
            return TextChanges.Apply(old, kept.OrderBy(c => c.Start));
        }

        private string Picked(string system, string a, string b)
        {
            var json = Ask(Request(system, "A: " + a + "\nB: " + b, ChooseSchema));
            return json == null ? null : (string)json["correct"];
        }

        // The words around a change the writer is told was not made.
        private static string LeftAs(string text, TextChange c)
        {
            int from = c.Start, to = c.End;
            for (var words = 0; from > 0 && words < 3; from--) if (char.IsWhiteSpace(text[from - 1])) words++;
            for (var words = 0; to < text.Length && words < 3; to++) if (char.IsWhiteSpace(text[to])) words++;
            return "House Style left \"" + text.Substring(from, to - from).Trim() + "\" as it was. A second check read it as correct.";
        }

        // ---- Last ----

        // A comma or a hyphen changed is shown only where code backs it: a comma dropped where the grammar says it is
        // wrong, or a place the no-AI checks found. Alone, the model is right about one such change in eight.
        private void Route(XmlElement paragraph, RunMap map, Dictionary<string, string> text)
        {
            var checks = Findings(paragraph, map);
            Only(map, text, (id, old, changes, c) =>
            {
                var type = GrammarEdit.TypeOf(old, c, Spelling);
                if (type != "punct-comma" && type != "punct-hyphen") return true;
                if (old.Substring(c.Start, c.End - c.Start) == "," && c.Text.Length == 0 && CommaError(old, c.Start)) return true;
                return checks.Any(f => f.Item1 == id && f.Item2.Start < c.End + 1 && c.Start < f.Item2.Start + f.Item2.Length + 1);
            });
        }

        private static readonly Regex Name = new Regex(@"(?<![\p{L}\d_/\\.@#$<{-])\p{L}[\p{L}\d]*(?![\p{L}\d_/\\@>}-]|\.[\p{L}\d])");

        // A name the guide's glossary or a variable writes its own way, put that way with no call. A form that only takes a
        // first capital is left alone where the lower-case word is a word of its own, as "windows" and "stop" are.
        private void UseNames(RunMap map, Dictionary<string, string> text)
        {
            var forms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in Glossary.Concat(Names))
                if (name != null && name.Length > 1 && name.Any(char.IsUpper) && name.All(char.IsLetterOrDigit)) forms[name] = name;
            if (forms.Count == 0) return;
            foreach (var id in map.Ids)
            {
                if (MeaningGuard.InCode(map.Runs[id])) continue;
                text[id] = Name.Replace(text[id], m =>
                {
                    string form;
                    if (!forms.TryGetValue(m.Value, out form) || form == m.Value) return m.Value;
                    var plain = Spelling == null || Spelling.IsWord(m.Value.ToLowerInvariant(), Language) != false;
                    return form.Skip(1).Any(char.IsUpper) || !plain ? form : m.Value;
                });
            }
        }
    }
}

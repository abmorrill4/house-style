using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The precision experiments. Each stands between a small variant and the model: it may ask first whether there is
    /// anything to correct, add to the correction call's instructions or schema, and take changes back from its answer.
    ///
    ///   gate    a yes or no call first, "no" only when certain        gatel   the same, answering with the errors found
    ///   frame   what the text is, at the end of the instructions      front   the same at the start
    ///   ex      counter-examples of tempting non-errors               noerr   the answer says first whether there is an error
    ///   listed  the errors found, before the changes; a change no listed error covers is dropped
    ///   fsyn    drops a swap between two unrelated, correctly spelled words
    ///   fdel    drops the removal of a word that isn't an article or a repeat
    ///   fpunct  drops a swap between two acceptable marks             fname   drops a capital put on an unknown word
    /// </summary>
    ///   fcomma  drops a comma put in                                 fins    drops two or more words put in
    ///   agree   a second correction call; a change is kept only when both make it (strict: the second asked as strictly)
    ///   conf    a second call rules on each change: error or preference
    ///   conf2   the same, told which kinds are errors                 confany drops only what both wordings reject
    ///   confq   the check is asked whether the original is wrong      conf3   two of three wordings must reject
    ///   confx   rules only on changes no rule can vouch for           conflow the check at low effort
    ///   confdem a rejected one-word agreement, verb, article or apostrophe change is offered as a suggestion
    ///   confs   sentence breaks are not ruled on                      confk   nor are swaps between listed confusable words
    ///   confi   nor is one small word put in: an article, "to" or "be"
    ///   elem    both calls are told when the text is a list item, table cell, or heading (elemc: the ruling call only)
    ///   elemd   in those, no mark is added at the end and no sentence is split or joined (elemw: nor a word put in)
    ///   seen    both calls are shown the paragraph as a reader sees it, where it holds markers or variables (seenc: the ruling)
    ///   conft   an article or comma put in, or one word swapped, needs a second, narrower ruling to agree
    ///   confo   the ruling is told that optional articles, commas, and word forms are not errors
    ///   reg     the main call is told the block's register, full sentences or clipped notes (regc: the ruling call too)
    ///   regd    in clipped notes no article or subject is put in
    ///   union   a second correction call; the changes of both, for the check to sort
    internal sealed class Precise : Variant
    {
        internal static readonly string[] Parts = { "gate", "gatel", "frame", "front", "ex", "noerr", "listed", "fsyn", "fdel", "fpunct", "fname", "fcomma", "fins", "agree", "conf", "double", "conf2", "confx", "confany", "union", "conflow", "confdem", "confq", "conf3", "confs", "confk", "confi", "elem", "elemc", "elemd", "elemw", "seen", "seenc", "conft", "confo", "reg", "regc", "regd" };

        private readonly Variant _inner;
        private readonly HashSet<string> _parts;

        public Precise(Variant inner, HashSet<string> parts) { _inner = inner; _parts = parts; }

        public override bool Splits { get { return _inner.Splits; } }

        public override HashSet<string> Proofs { get { return _inner.Proofs; } }

        // A demoted change stays in the answer, so the runner offers what it is told not to make.
        public override Func<RunMap, XmlNode, string, string, string, string> Prover(VariantContext context)
        {
            if (!_parts.Contains("confdem")) return null;
            return (map, block, id, old, made) =>
                ChangeScore.Apply(old, ChangeScore.Diff(old, made).Where(c => !context.Demoted.Contains(Pair(old, c))).ToList());
        }

        // The words a change touches, before and after.
        private static string Pair(string was, Change c)
        {
            int from = c.Start, to = c.End;
            while (from > 0 && InWord(was[from - 1])) from--;
            while (to < was.Length && InWord(was[to])) to++;
            return was.Substring(from, to - from).Trim() + ">" + (was.Substring(from, c.Start - from) + c.Text + was.Substring(c.End, to - c.End)).Trim();
        }

        public override LlmResponse Complete(LlmRequest request, VariantContext context)
        {
            return _inner.Complete(request, new VariantContext
            {
                Model = new Between(this, context), Demoted = context.Demoted, Chosen = context.Chosen, Steps = context.Steps, Paragraph = context.Paragraph, Spelling = context.Spelling, Glossary = context.Glossary, Judge = context.Judge, Value = context.Value
            });
        }

        private const string Frame =
            "\n\nThe text is published technical documentation. A separate tool already checks it against the company's house style, so style, " +
            "tone, and word choice are not your job. A sentence with no error of grammar, spelling, or punctuation must be returned exactly as " +
            "it is, and most sentences have none.";

        private const string Examples =
            "\n\nThese are correct, so they stay exactly as written:\n" +
            "- \"Please simply restart the service.\"\n" +
            "- \"You're all set!\"\n" +
            "- \"kubectl reads the file and waits 30000 ms.\"";

        private const string GateSystem =
            "You check one paragraph of US English technical documentation, given as XHTML. Only the pieces marked ⟦r1⟧like this⟦/r1⟧ are checked. " +
            "Decide whether they contain an error of grammar, spelling, or punctuation: a misspelling, a wrong or missing word such as an article, " +
            "agreement, a verb form, a confused word, an apostrophe, a doubled word, a missing capital or end mark, a comma splice, a run-on, a " +
            "fragment, or bad spacing. Style, tone, word choice, optional commas, the capitals of product and tool names, and how numbers are " +
            "written are not errors.";

        internal sealed class Between : ILlmClient
        {
            private readonly Precise _v;
            private readonly VariantContext _context;
            public Between(Precise v, VariantContext context) { _v = v; _context = context; }

            public string Wire(LlmRequest request) { return _context.Model.Wire(request); }

            public LlmResponse Complete(LlmRequest request)
            {
                var parts = _v._parts;
                if (request.Schema == null || request.Schema["properties"]["changes"] == null) return _context.Model.Complete(request);
                if ((parts.Contains("gate") || parts.Contains("gatel")) && !HasError(request, parts.Contains("gatel")))
                    return new LlmResponse { Text = "{\"changes\":[]}", StopReason = "stop", Model = request.Model };

                var system = request.System;
                if (parts.Contains("front")) system = Frame.TrimStart() + "\n\n" + system;
                if (parts.Contains("frame")) system += Frame;
                if (parts.Contains("ex")) system += Examples;
                var user = request.User;
                var note = "";
                if (parts.Contains("elem") && Element != null)
                    note += "The text is " + Element + ". List items, table cells, and headings are often phrases or labels rather than sentences, " +
                            "so add no end mark, join nothing, and add no words unless a sentence in it is plainly broken without them.\n";
                if (parts.Contains("seen") && Hidden(user)) note += Seen();
                if (parts.Contains("reg") || parts.Contains("regc")) note += Register();
                if (note.Length > 0) user = user.Insert(user.IndexOf("Text:\n", StringComparison.Ordinal), note);
                var schema = request.Schema;
                if (parts.Contains("noerr"))
                {
                    system += "\n\nFirst answer has_error: whether any marked piece has an error. When it is false, give no changes.";
                    schema = Before(schema, new JProperty("has_error", new JObject { ["type"] = "boolean" }));
                }
                if (parts.Contains("listed"))
                {
                    system += "\n\nFirst list every error you find in errors: its kind, the words as they are now, copied exactly, and the words " +
                              "corrected. Then give the changes that make those corrections and nothing else. No errors means two empty lists.";
                    var item = new JObject
                    {
                        ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JArray("kind", "now", "fixed"),
                        ["properties"] = new JObject
                        {
                            ["kind"] = new JObject { ["type"] = "string", ["enum"] = new JArray("spelling", "grammar", "punctuation", "missing-word", "doubled-word", "capital", "spacing") },
                            ["now"] = new JObject { ["type"] = "string" }, ["fixed"] = new JObject { ["type"] = "string" }
                        }
                    };
                    schema = Before(schema, new JProperty("errors", new JObject { ["type"] = "array", ["items"] = item }));
                }
                var asked = new LlmRequest
                {
                    System = system, User = user, Schema = schema, Task = request.Task, Model = request.Model, MaxTokens = request.MaxTokens,
                    Effort = request.Effort, Temperature = request.Temperature
                };
                var response = _context.Model.Complete(asked);
                JObject second = null;
                if (parts.Contains("agree") || parts.Contains("double") || parts.Contains("union"))
                {
                    // The same question asked so that it isn't the same request: what only one answer changes was a matter of taste.
                    var again = new LlmRequest
                    {
                        System = asked.System + "\n\nReturn a piece only when a proofreader would have to change it.", User = asked.User, Schema = asked.Schema,
                        Task = asked.Task, Model = asked.Model, MaxTokens = asked.MaxTokens, Effort = asked.Effort, Temperature = asked.Temperature
                    };
                    try { second = JObject.Parse(_context.Model.Complete(again).Text); }
                    catch (JsonException) { }
                }
                JObject json;
                try { json = JObject.Parse(response.Text); }
                catch (JsonException) { return response; }

                var shown = Shown(request.User);
                // A piece only the second answer touched starts from the text as shown.
                if (parts.Contains("union") && second != null && json["changes"] is JArray)
                    foreach (var other in (second["changes"] ?? new JArray()).ToList())
                        if (!json["changes"].Any(c => (string)c["run_id"] == (string)other["run_id"]) && shown.ContainsKey((string)other["run_id"] ?? ""))
                            ((JArray)json["changes"]).Add(new JObject { ["run_id"] = other["run_id"], ["text"] = shown[(string)other["run_id"]] });
                var changes = new JArray();
                if (!(parts.Contains("noerr") && (bool?)json["has_error"] == false))
                    foreach (var c in json["changes"] ?? new JArray())
                    {
                        string was;
                        var id = (string)c["run_id"] ?? "";
                        if (!shown.TryGetValue(id, out was)) { changes.Add(c); continue; }
                        var now = RunText.Unescape((string)c["text"] ?? "", was);
                        var all = ChangeScore.Diff(was, now);
                        var kept = all.Where(x => !Drop(was, x, json)).ToList();
                        if (parts.Contains("elemd") && Element != null)
                        {
                            var ends = Enumerable.Range(0, kept.Count).Where(i => Break(was, kept, i) || kept[i].Text.Trim() == "." && was.Substring(kept[i].End).Trim().Length == 0).ToList();
                            kept = kept.Where((x, i) => !ends.Contains(i)).ToList();
                        }
                        if (parts.Contains("regd") && Clipped(Read(), _context.Paragraph.LocalName))
                            kept = kept.Where(x => !(x.Start == x.End && Subjects.Contains(x.Text.Trim().ToLowerInvariant()))).ToList();
                        if (parts.Contains("elemw") && Element != null) kept = kept.Where(x => !(x.Start == x.End && x.Text.Any(char.IsLetter))).ToList();
                        if (second != null && !parts.Contains("union"))
                        {
                            var other = (second["changes"] ?? new JArray()).FirstOrDefault(o => (string)o["run_id"] == id);
                            var theirs = other == null ? new List<Change>() : ChangeScore.Diff(was, RunText.Unescape((string)other["text"] ?? "", was));
                            // agree: what both make; double: what both make, or what only one makes that isn't a comma or a new word.
                            kept = kept.Where(x => theirs.Any(t => t.Key == x.Key) || parts.Contains("double") && x.Text != "," && !(x.Start == x.End && x.Text.Any(char.IsLetter))).ToList();
                        }
                        if (kept.Count < all.Count) now = ChangeScore.Apply(was, kept);
                        if (parts.Contains("union") && second != null)
                        {
                            var other = (second["changes"] ?? new JArray()).FirstOrDefault(o => (string)o["run_id"] == id);
                            var theirs = other == null ? new List<Change>() : ChangeScore.Diff(was, RunText.Unescape((string)other["text"] ?? "", was));
                            // Where the two differ over the same words the first answer stands.
                            now = ChangeScore.Apply(was, kept.Concat(theirs.Where(t => !Drop(was, t, json) && !kept.Any(k => t.Start <= k.End && k.Start <= t.End))));
                        }
                        if (parts.Any(p => p.StartsWith("conf", StringComparison.Ordinal)) && now != was) now = Confirm(request, was, ChangeScore.Diff(was, now));
                        if (now != was) changes.Add(new JObject { ["run_id"] = id, ["text"] = now });
                    }
                return new LlmResponse
                {
                    Text = new JObject { ["changes"] = changes }.ToString(Newtonsoft.Json.Formatting.None), StopReason = response.StopReason, Model = response.Model
                };
            }

            private const string Ruling =
                "You check changes a proofreader proposes to US English technical documentation. For each, answer was_wrong true when the " +
                "original breaks a rule of spelling, grammar, or punctuation and the change mends it without altering the meaning. Answer " +
                "false when the original is acceptable as written and the change is a preference of wording, style, or punctuation.";

            private const string RulingByKind =
                "You check changes a proofreader proposes to US English technical documentation. For each, answer was_wrong false only when the " +
                "original is correct as written, so that a careful proofreader would leave it, or when the change alters the meaning. A missing " +
                "article or word, a wrong verb form or agreement, a confused word, a missing apostrophe, a comma splice, a run-on, a fragment, " +
                "bad spacing, and a missing comma or mark that a sentence needs are errors. Wording, tone, the capitals of product and tool " +
                "names, number formats, and optional punctuation are not.";

            private const string RulingOnOriginal =
                "You check US English technical documentation. Each item shows a place in the paragraph and one way of rewriting it. Answer only " +
                "whether the original is wrong there: was_wrong true when the original, as written, has an error of spelling, grammar, or " +
                "punctuation at that place, and false when it is acceptable as it stands.";

            private string Register()
            {
                return Clipped(Read(), _context.Paragraph.LocalName)
                    ? "This block is written as clipped notes: articles and subjects are left out on purpose, so put in no \"a\", \"an\", \"the\", or subject.\n"
                    : "This block is written in full sentences.\n";
            }

            private string Read()
            {
                return string.Join(" ", TextLines.Of(new List<XmlNode> { _context.Paragraph }, _context.Value).Select(l => l.Text).ToArray()).Trim();
            }

            // Changelog lines, cells, option descriptions, and list fragments: a table cell or heading, a block with no end
            // mark, or one that opens on a verb or adjective with no subject.
            internal static bool Clipped(string text, string element)
            {
                if (element == "td" || element == "th" || Regex.IsMatch(element, "^h[1-6]$")) return true;
                if (!Regex.IsMatch(text, @"[.?!][""'”’)\]]*$")) return !text.EndsWith(":", StringComparison.Ordinal) || text.Split(' ').Length < 6;
                return Regex.IsMatch(text, @"^(Added|Fixed|Changed|Removed|Updated|Improved|Deprecated|Renamed|Introduced|Can|Will|Present|Returns|Specifies|Indicates|Determines|Defines|Contains|Represents|Used|Optional|Required|Defaults|Allows|Enables|Supports)\b");
            }

            // What the paragraph is, where that isn't a plain paragraph.
            private string Element
            {
                get
                {
                    var name = _context.Paragraph.LocalName;
                    return name == "li" ? "a list item" : name == "td" || name == "th" ? "a table cell"
                        : Regex.IsMatch(name, "^h[1-6]$") ? "a heading" : null;
                }
            }

            private static bool Hidden(string user) { return Regex.IsMatch(user, @"\{\{\d+\}\}|<MadCap:|<img"); }

            private string Seen()
            {
                var read = TextLines.Of(new List<XmlNode> { _context.Paragraph }, _context.Value).Select(l => l.Text).ToArray();
                return "A marker such as {{1}} or a variable hides words that are there. As a reader sees it, for reference only, the text is: \"" +
                       string.Join(" ", read) + "\"\n";
            }

            // One call rules on every change at once: was the text wrong as it stood?
            private string Confirm(LlmRequest request, string was, List<Change> changes)
            {
                var parts = _v._parts;
                var asked = Enumerable.Range(0, changes.Count).Where(i => !(parts.Contains("confx") && Vouched(was, changes[i]) || parts.Contains("confs") && Break(was, changes, i)
                                                               || parts.Contains("confk") && Confused(was, changes[i])
                                                               || parts.Contains("confi") && changes[i].Start == changes[i].End && Small.Contains(changes[i].Text.Trim()))).ToList();
                if (asked.Count == 0) return ChangeScore.Apply(was, changes);
                var user = new StringBuilder();
                if ((parts.Contains("elem") || parts.Contains("elemc")) && Element != null) user.Append("The paragraph is " + Element + ", which may be a phrase or label rather than a sentence.\n");
                if ((parts.Contains("seen") || parts.Contains("seenc")) && Hidden(request.User)) user.Append(Seen());
                if (parts.Contains("regc")) user.Append(Register());
                user.Append("Paragraph:\n" + was + "\n\nProposed changes:\n");
                foreach (var i in asked)
                {
                    int from = Math.Max(0, changes[i].Start - 30), to = Math.Min(was.Length, changes[i].End + 30);
                    user.Append(i + 1).Append(". \"").Append(was.Substring(from, to - from)).Append("\" becomes \"")
                        .Append(was.Substring(from, changes[i].Start - from)).Append(changes[i].Text).Append(was.Substring(changes[i].End, to - changes[i].End)).Append("\"\n");
                }
                var first = parts.Contains("conf2") ? RulingByKind : parts.Contains("confq") ? RulingOnOriginal : Ruling;
                if (parts.Contains("confo"))
                    first += " An article or comma that careful writers leave out as often as they put it in, one acceptable word or word form " +
                             "exchanged for another, and a British spelling changed to American are preferences, so answer false for them.";
                var no = Rejected(request, user.ToString(), first);
                if (parts.Contains("conft"))
                {
                    var taste = new HashSet<int>(asked.Where(i => Optional(was, changes[i])).Select(i => i + 1));
                    if (taste.Any(n => !no.Contains(n))) no.UnionWith(Rejected(request, user.ToString(), RulingOnOriginal).Where(taste.Contains));
                }
                if (parts.Contains("confany") && no.Count > 0) no.IntersectWith(Rejected(request, user.ToString(), RulingByKind));
                if (parts.Contains("conf3"))
                {
                    var votes = new[]
                    {
                        no, Rejected(request, user.ToString(), first + " Judge each change on its own."),
                        Rejected(request, user.ToString(), first + " Read the whole paragraph before you judge.")
                    };
                    no = new HashSet<int>(votes.SelectMany(v => v).GroupBy(n => n).Where(g => g.Count() >= 2).Select(g => g.Key));
                }
                if (parts.Contains("confdem"))
                    foreach (var i in asked.Where(i => no.Contains(i + 1) && Demotable(was, changes[i])).ToList())
                    {
                        _context.Demoted.Add(Pair(was, changes[i]));
                        no.Remove(i + 1);
                    }
                return ChangeScore.Apply(was, changes.Where((c, i) => !no.Contains(i + 1)));
            }

            private HashSet<int> Rejected(LlmRequest request, string user, string system)
            {
                var item = new JObject
                {
                    ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JArray("n", "was_wrong"),
                    ["properties"] = new JObject { ["n"] = new JObject { ["type"] = "integer" }, ["was_wrong"] = new JObject { ["type"] = "boolean" } }
                };
                var response = _context.Model.Complete(new LlmRequest
                {
                    System = system, User = user, Task = "verify", Model = request.Model, MaxTokens = request.MaxTokens,
                    Effort = _v._parts.Contains("conflow") ? "low" : request.Effort,
                    Schema = new JObject
                    {
                        ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JArray("verdicts"),
                        ["properties"] = new JObject { ["verdicts"] = new JObject { ["type"] = "array", ["items"] = item } }
                    }
                });
                try { return new HashSet<int>(JObject.Parse(response.Text)["verdicts"].Where(v => (bool?)v["was_wrong"] == false).Select(v => (int)v["n"])); }
                catch (Exception ex) when (ex is JsonException || ex is ArgumentException || ex is NullReferenceException) { return new HashSet<int>(); }
            }

            // A sentence ended where two ran together or a comma joined them, or a fragment joined back to its sentence, with the
            // capital that changes with it.
            internal static bool Break(string was, List<Change> changes, int i)
            {
                var c = changes[i];
                Func<Change, bool> ends = e =>
                {
                    var x = was.Substring(e.Start, e.End - e.Start).Trim();
                    var y = e.Text.Trim();
                    if (was.Substring(e.End).Trim().Length == 0) return false;
                    return (y == "." || y == ";") && (x.Length == 0 || x == ",") || x == "." && (y == "," || y.Length == 0);
                };
                if (ends(c)) return true;
                var old = was.Substring(c.Start, c.End - c.Start);
                return old.Length > 0 && c.Text != old && string.Equals(c.Text, old, StringComparison.OrdinalIgnoreCase)
                       && changes.Any(e => e != c && ends(e) && e.End <= c.Start && was.Substring(e.End, c.Start - e.End).Trim().Length == 0);
            }

            private static bool Confused(string was, Change c)
            {
                var pair = Pair(was, c).Split('>');
                return pair.Length == 2 && Corrections.IsConfusablePair(pair[0], pair[1]);
            }

            // The kinds of change that are most often a preference: an article or comma put in, one word for another.
            private static bool Optional(string was, Change c)
            {
                var old = was.Substring(c.Start, c.End - c.Start).Trim();
                var now = c.Text.Trim();
                if (old.Length == 0) return now == "," || Articles.Contains(now.ToLowerInvariant());
                var pair = Pair(was, c).Split('>');
                return pair.Length == 2 && Words(pair[0]).Count == 1 && Words(pair[1]).Count == 1 && Words(pair[0])[0] != Words(pair[1])[0];
            }

            // One word's agreement, verb form, article or apostrophe.
            private static bool Demotable(string was, Change c)
            {
                var pair = Pair(was, c).Split('>');
                List<string> a = Words(pair[0]), b = Words(pair[pair.Length - 1]);
                var gone = Minus(a, b);
                var come = Minus(b, a);
                if (gone.Count > 1 || come.Count > 1 || gone.Count + come.Count == 0) return false;
                if (gone.Concat(come).All(w => Articles.Contains(w.ToLowerInvariant()))) return true;
                return gone.Count == 1 && come.Count == 1 && Related(gone[0], come[0]);
            }

            // A change a rule can vouch for without asking: a non-word made a word, a doubled word, an apostrophe, spacing, a or
            // an, the mark the paragraph ends without, the capital that starts it.
            private bool Vouched(string was, Change c)
            {
                var pair = Pair(was, c).Split('>');
                string old = pair[0], now = pair[pair.Length - 1];
                string x = was.Substring(c.Start, c.End - c.Start), y = c.Text;
                if (Regex.Replace(x, @"\s", "") == Regex.Replace(y, @"\s", "")) return true;
                if (old != now && Regex.Replace(old, @"['’]", "") == Regex.Replace(now, @"['’]", "")) return true;
                if ((old == "a" && now == "an") || (old == "an" && now == "a") || (old == "A" && now == "An") || (old == "An" && now == "A")) return true;
                if (x.Length == 0 && (y == "." || y == "?") && was.Substring(c.End).Trim().Length == 0 && was.TrimEnd().Length > 0) return true;
                if (c.Start == 0 && x.Length > 0 && y.Length > 0 && x != y && y == char.ToUpperInvariant(x[0]) + x.Substring(1)) return true;
                List<string> a = Words(old), b = Words(now);
                var spelling = _context.Spelling;
                if (spelling != null && a.Count == 1 && b.Count == 1 && a[0].All(char.IsLower) && spelling.IsWord(a[0], "en-US") == false
                    && spelling.IsWord(b[0], "en-US") == true && Related(a[0], b[0])) return true;
                var gone = Minus(a, b);
                return b.Count < a.Count && Minus(b, a).Count == 0
                    && gone.All(w => Regex.IsMatch(was, @"\b" + Regex.Escape(w) + @"\s+" + Regex.Escape(w) + @"\b", RegexOptions.IgnoreCase));
            }

            // The pieces the request marks, as the text they were shown as.
            private static Dictionary<string, string> Shown(string user)
            {
                var pieces = new Dictionary<string, string>(StringComparer.Ordinal);
                var at = user.IndexOf("Text:\n", StringComparison.Ordinal);
                foreach (Match m in Regex.Matches(at < 0 ? user : user.Substring(at), @"⟦(r\d+)⟧(.*?)⟦/\1⟧", RegexOptions.Singleline))
                    pieces[m.Groups[1].Value] = m.Groups[2].Value.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
                return pieces;
            }

            private bool HasError(LlmRequest request, bool list)
            {
                var item = new JObject
                {
                    ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JArray("words", "problem"),
                    ["properties"] = new JObject { ["words"] = new JObject { ["type"] = "string" }, ["problem"] = new JObject { ["type"] = "string" } }
                };
                var property = list ? new JProperty("errors", new JObject { ["type"] = "array", ["items"] = item }) : new JProperty("has_error", new JObject { ["type"] = "boolean" });
                var response = _context.Model.Complete(new LlmRequest
                {
                    System = GateSystem + (list
                        ? " List each error: the words as they are and what is wrong with them. If in any doubt, list it."
                        : " Answer has_error false only when you are certain there is none. If in any doubt, answer true."),
                    User = request.User, Task = "verify", Model = request.Model, MaxTokens = request.MaxTokens, Effort = request.Effort,
                    Schema = new JObject { ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JArray(property.Name), ["properties"] = new JObject { property } }
                });
                try
                {
                    var json = JObject.Parse(response.Text);
                    return list ? ((JArray)json["errors"]).Count > 0 : (bool?)json["has_error"] != false;
                }
                catch (JsonException) { return true; }
            }

            private bool Drop(string was, Change c, JObject answer)
            {
                var parts = _v._parts;
                if (parts.Contains("listed") && !Listed(was, c, answer)) return true;
                int from = c.Start, to = c.End;
                while (from > 0 && InWord(was[from - 1])) from--;
                while (to < was.Length && InWord(was[to])) to++;
                var before = was.Substring(from, to - from);
                var after = was.Substring(from, c.Start - from) + c.Text + was.Substring(c.End, to - c.End);
                var old = Words(before);
                var now = Words(after);
                if (parts.Contains("fpunct") && PunctuationSwap(was.Substring(c.Start, c.End - c.Start).Trim(), c.Text.Trim())) return true;
                var gone = Minus(old, now);
                var come = Minus(now, old);
                if (parts.Contains("fcomma") && c.Start == c.End && c.Text.Trim() == ",") return true;
                if (parts.Contains("fins") && c.Start == c.End && Words(c.Text).Count >= 2) return true;
                if (parts.Contains("fname") && old.Count == 1 && now.Count == 1 && old[0] != now[0] && string.Equals(old[0], now[0], StringComparison.OrdinalIgnoreCase)
                    && char.IsUpper(now[0][0]) && _context.Spelling != null && _context.Spelling.IsWord(old[0], "en-US") == false) return true;
                // A word written another way is spelled anew, not swapped or lost.
                if (string.Concat(old.ToArray()).ToLowerInvariant() == string.Concat(now.ToArray()).ToLowerInvariant()) return false;
                foreach (var w in gone.ToList())
                {
                    var like = come.FirstOrDefault(n => Related(w, n));
                    if (like != null) { gone.Remove(w); come.Remove(like); }
                }
                if (parts.Contains("fsyn") && gone.Count > 0 && come.Count > 0 && _context.Spelling != null && gone.All(w => _context.Spelling.IsWord(w, "en-US") == true)) return true;
                if (parts.Contains("fdel") && gone.Count > 0 && come.Count == 0
                    && !gone.All(w => Articles.Contains(w.ToLowerInvariant()) || Regex.IsMatch(was, @"\b" + Regex.Escape(w) + @"\s+" + Regex.Escape(w) + @"\b", RegexOptions.IgnoreCase))) return true;
                return false;
            }
        }

        // What clipped notes leave out on purpose: an article, a subject, or a subject with its verb.
        private static readonly HashSet<string> Subjects = new HashSet<string>(new[] { "a", "an", "the", "it", "this", "you", "it is", "this is", "you can", "it can", "there is" });

        private static readonly HashSet<string> Small = new HashSet<string>(new[] { "a", "an", "the", "to", "be" });

        private static readonly HashSet<string> Articles = new HashSet<string>(new[] { "a", "an", "the" });

        private static bool InWord(char c) { return char.IsLetterOrDigit(c) || c == '\'' || c == '’'; }

        private static List<string> Words(string s) { return Regex.Matches(s, @"[\p{L}\p{N}]+(?:['’][\p{L}\p{N}]+)*").Cast<Match>().Select(m => m.Value).ToList(); }

        private static List<string> Minus(List<string> a, List<string> b)
        {
            var left = a.ToList();
            foreach (var w in b)
            {
                var at = left.FindIndex(x => string.Equals(x, w, StringComparison.OrdinalIgnoreCase));
                if (at >= 0) left.RemoveAt(at);
            }
            return left;
        }

        // Pairs a correction may swap however unlike they look: the plugin's confusable words, and the forms of small words.
        private static readonly List<HashSet<string>> Groups = LoadGroups();

        private static List<HashSet<string>> LoadGroups()
        {
            var assembly = typeof(Corrections).Assembly;
            JObject table;
            using (var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().First(n => n.EndsWith("correction-words.json", StringComparison.Ordinal))))
            using (var reader = new StreamReader(stream))
                table = JObject.Parse(reader.ReadToEnd());
            var groups = table.Properties().Where(p => p.Value.Type == JTokenType.Array)
                .SelectMany(p => p.Value.Select(pair => new HashSet<string>(pair.SelectMany(w => ((string)w).Split(' ')), StringComparer.OrdinalIgnoreCase))).ToList();
            groups.AddRange(new[] { "a an the", "is are was were be been being am", "has have had", "do does did done", "this these", "that those which who whom", "it its they them their", "he she they", "in on at to for of into onto", "fewer less", "much many" }
                .Select(f => new HashSet<string>(f.Split(' '), StringComparer.OrdinalIgnoreCase)));
            return groups;
        }

        // One word in another form, or a pair that is commonly confused.
        internal static bool Related(string a, string b)
        {
            a = a.ToLowerInvariant().Replace("’", "'");
            b = b.ToLowerInvariant().Replace("’", "'");
            if (Groups.Any(g => g.Contains(a) && g.Contains(b))) return true;
            a = a.Replace("'", "");
            b = b.Replace("'", "");
            var prefix = 0;
            while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix]) prefix++;
            if (prefix >= Math.Min(3, Math.Min(a.Length, b.Length)) && prefix * 2 >= Math.Min(a.Length, b.Length)) return true;
            var d = new int[a.Length + 1, b.Length + 1];
            for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (var j = 0; j <= b.Length; j++) d[0, j] = j;
            for (var i = 1; i <= a.Length; i++)
                for (var j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length] <= Math.Max(1, Math.Max(a.Length, b.Length) / 3);
        }

        // Two marks either of which is right where the other is. A comma to a period or a semicolon mends a splice, so those stay.
        private static readonly HashSet<string> Swaps = new HashSet<string>(
            "!>. !> ;>. .>; :>— —>: —>, ,>— –>— —>– ->– ->— \">“ \">” “>\" ”>\" '>’ ’>' …>... ...>… ;>— —>; .>! ?>. :>. .>:".Split(' '));

        internal static bool PunctuationSwap(string was, string now) { return Swaps.Contains(was + ">" + now); }

        private static bool Listed(string was, Change c, JObject answer)
        {
            foreach (var e in answer["errors"] ?? new JArray())
            {
                var words = (string)e["now"] ?? "";
                // A missing word or mark is listed with its neighbors, and a change may sit at their edge.
                for (var at = words.Length == 0 ? -1 : was.IndexOf(words, StringComparison.Ordinal); at >= 0; at = was.IndexOf(words, at + 1, StringComparison.Ordinal))
                    if (c.Start <= at + words.Length + 1 && c.End >= at - 1) return true;
            }
            return false;
        }

        private static JObject Before(JObject schema, JProperty first)
        {
            var properties = new JObject { first };
            foreach (var p in ((JObject)schema["properties"]).Properties()) properties.Add(p.Name, p.Value.DeepClone());
            var copy = (JObject)schema.DeepClone();
            copy["properties"] = properties;
            copy["required"] = new JArray(properties.Properties().Select(p => (object)p.Name).ToArray());
            return copy;
        }
    }
}

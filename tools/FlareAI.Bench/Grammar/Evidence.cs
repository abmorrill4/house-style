using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The rule turned around: a change the guard let through stays a correction only with positive evidence that it
    /// is one, and is a suggestion otherwise. The variant parts name the evidence.
    ///
    ///   ev-a   the no-AI checks propose the same change
    ///   ev-b   the old word isn't a word and the new one is, or the pair is in the bundled lists
    ///   ev-c   a closed mechanical kind: doubled word, a/an, spacing, end mark, sentence capital, contraction
    ///   ev-v   a yes or no question agrees; with ev-a, ev-b or ev-c, both are needed
    ///   ev-d   a one-word change of a closed kind (article, apostrophe, another form of the same verb or noun) that
    ///          the yes or no question also agrees with; on its own, without the other families' say
    ///   ev-nosp  no change of spacing is ever proven
    ///   ev-nostem  ev-d without "another form of the same word", which lets a wrong verb form through
    ///   typed  an added article or subject is never proven
    ///   ev-s   a period or semicolon the second question about a split sentence confirmed
    /// Agreement and verb forms otherwise pass only through ev-a.
    /// </summary>
    internal sealed class Evidence
    {
        private readonly HashSet<string> _parts;
        private readonly VariantContext _context;
        private readonly Func<LlmRequest, LlmResponse> _ask;
        private readonly string _model;
        private readonly int _maxTokens;

        public Evidence(HashSet<string> parts, VariantContext context, Func<LlmRequest, LlmResponse> ask, string model, int maxTokens)
        {
            _parts = parts;
            _context = context;
            _ask = ask;
            _model = model;
            _maxTokens = maxTokens;
        }

        public static bool Wanted(HashSet<string> parts) { return parts.Any(p => p.StartsWith("ev-", StringComparison.Ordinal)); }

        /// <summary>The run with only the proven changes of <paramref name="made"/>.</summary>
        public string Keep(RunMap map, XmlNode block, string id, string old, string made)
        {
            var a = WordDiff.Tokens(old);
            var b = WordDiff.Tokens(made);
            if ((long)a.Count * b.Count > WordDiff.MaxCells) return old;
            var checks = _parts.Contains("ev-a") ? Checks(map, block, id) : null;
            var result = new StringBuilder();
            var at = 0;
            foreach (var c in WordDiff.Chunks(a, b, true))
            {
                result.Append(Join(a, at, c[0]));
                var was = Join(a, c[0], c[1]);
                var now = Join(b, c[2], c[3]);
                var before = Join(a, 0, c[0]);
                var after = Join(a, c[1], a.Count);
                // A capital starts a sentence after a period only when that period was itself proven.
                result.Append(Proven(map, id, checks, before, result.ToString(), was, now, after) ? now : was);
                at = c[1];
            }
            return result.Append(Join(a, at, a.Count)).ToString();
        }

        private bool Proven(RunMap map, string id, List<string> checks, string before, string made, string was, string now, string after)
        {
            var only = before + now + after;
            if (_context.Released.Contains("not|" + id + "|" + LastWord(before) + "|" + now.Trim())) return false;
            if (_context.Released.Contains(id + "|" + LastWord(before) + "|" + now.Trim())) return true;
            if (_parts.Contains("typed"))
            {
                var type = EditType.Of(was, now, "", _context.Spelling);
                if (type == "article-added" || type == "subject-added") return _parts.Contains("regca") && Full(map, id, before.Length);
            }
            // A choice the model made between a few texts at a place found without it is offered and never made: nothing
            // tells its wrong choices from its right ones.
            if (_context.Chosen.Any(c => c.Item1 == id && c.Item3 == now.Trim() && c.Item2 == LastWord(before))) return false;
            if (_parts.Contains("ev-nosp") && was != now && Squeeze(was) == Squeeze(now)) return false;
            if (_parts.Contains("ev-d") && !(checks != null && checks.Contains(only) || _parts.Contains("ev-b") && Lists(was, now) || _parts.Contains("ev-c") && Mechanical(map, id, made, was, now, after)))
                return Closed(was, now, !_parts.Contains("ev-nostem")) && Agrees(before + was + after, only) || Split(was, now);
            var families = _parts.Contains("ev-a") || _parts.Contains("ev-b") || _parts.Contains("ev-c");
            var found = checks != null && checks.Contains(only)
                        || _parts.Contains("ev-b") && Lists(was, now)
                        || _parts.Contains("ev-c") && Mechanical(map, id, made, was, now, after);
            if (Split(was, now)) return true;
            if (families && !found) return false;
            return !_parts.Contains("ev-v") || Agrees(before + was + after, only);
        }

        // Written in full by both judges: the block's shape and the sentence's words. Either one saying clipped is enough not
        // to change the text without asking.
        private bool Full(RunMap map, string id, int at)
        {
            var offset = map.Ids.TakeWhile(i => i != id).Sum(i => map.Texts[i].Length) + at;
            return !Small.Clipped(_context.Paragraph, offset) && !FlareAI.Core.Nlp.Register.IsClipped(Passage.Readable(_context.Paragraph), offset, _context.Paragraph.LocalName);
        }

        // The checks that did harm on the analysis or validation part (grammar-checks), and those not judged right often
        // enough on natural text to change anything without asking. What they find is offered.
        private static readonly HashSet<string> Offered = new HashSet<string>
        {
            GrammarCheck.SpellingGuess, GrammarCheck.ConfusedByPlace, GrammarCheck.Possessive, GrammarCheck.VerbAfterHave,
            GrammarCheck.Abbreviation, GrammarCheck.Punctuation, GrammarCheck.KnownCasing, GrammarCheck.Capital, GrammarCheck.Agreement, GrammarCheck.Spacing
        };

        // The run as each finding of the checks, and each pair of them, would leave it.
        private List<string> Checks(RunMap map, XmlNode block, string id)
        {
            var removed = TrackedChanges.RemoveIds(block.OwnerDocument);
            var readable = new StringBuilder();
            var spans = new List<Tuple<XmlNode, int, int>>();
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                    if (c is XmlCharacterData)
                    {
                        if (c.NodeType == XmlNodeType.Comment) continue;
                        spans.Add(Tuple.Create(c, readable.Length, c.Value.Length));
                        readable.Append(c.Value);
                    }
                    else if (c.NodeType == XmlNodeType.Element && !TrackedChanges.IsDeleted(c, removed))
                    {
                        // As the checks see a variable or an image: something no correction touches.
                        if (GrammarCheck.StandsForSomething((XmlElement)c)) readable.Append('\uFFFC');
                        else walk(c);
                    }
            };
            walk(block);
            var run = map.Runs[id];
            var span = spans.FirstOrDefault(s => s.Item1 == run);
            var old = map.Texts[id];
            var made = new List<string>();
            if (span == null) return made;
            var found = GrammarCheck.Of(readable.ToString(), new GrammarContext
            {
                Spelling = _context.Spelling, Language = "en-US", IsParagraph = block is XmlElement && GrammarCheck.IsRunningText((XmlElement)block),
                AsWritten = GrammarCheck.Forms(block.OwnerDocument.DocumentElement.InnerText, _context.Glossary),
                IsName = w => _context.Glossary.Contains(w, StringComparer.OrdinalIgnoreCase) || _context.Judge.InProject != null && _context.Judge.InProject(w),
                IsProtected = i => spans.Any(s => i >= s.Item2 && i < s.Item2 + s.Item3 && MeaningGuard.InCode((XmlText)(s.Item1 as XmlText ?? run)))
            }).Where(f => !Offered.Contains(f.RuleId) && f.Start >= span.Item2 && f.Start + f.Length <= span.Item2 + span.Item3).OrderByDescending(f => f.Start).ToList();
            for (var i = 0; i < found.Count; i++)
                for (var j = i; j < found.Count; j++)
                {
                    var text = old;
                    foreach (var f in (i == j ? new[] { found[i] } : new[] { found[i], found[j] }))
                        if (f.Start - span.Item2 + f.Length <= text.Length) text = text.Remove(f.Start - span.Item2, f.Length).Insert(f.Start - span.Item2, f.Replacement);
                    made.Add(text);
                }
            return made;
        }

        private static readonly Regex OneWord = new Regex(@"^\p{L}+(?:['’]\p{L}+)*$");

        private bool Lists(string was, string now)
        {
            was = was.Trim();
            now = now.Trim();
            if (!OneWord.IsMatch(was) || !OneWord.IsMatch(now)) return false;
            if (Corrections.IsListedMisspelling(was.ToLowerInvariant(), now.ToLowerInvariant()) || Corrections.IsConfusablePair(was, now)) return true;
            return _context.Spelling.IsWord(was, "en-US") == false && _context.Spelling.IsWord(now, "en-US") == true;
        }

        private static bool Mechanical(RunMap map, string id, string before, string was, string now, string after)
        {
            var x = was.Trim();
            var y = now.Trim();
            // Spacing only.
            if (was != now && Squeeze(was) == Squeeze(now)) return true;
            // A word typed twice.
            if (y.Length == 0 && x.Length > 0 && x.All(char.IsLetter) && (Regex.IsMatch(before, @"(?<![\p{L}])" + x + @"\s*$", RegexOptions.IgnoreCase) || Regex.IsMatch(after, @"^\s*" + x + @"(?![\p{L}])", RegexOptions.IgnoreCase))) return true;
            var a = x.ToLowerInvariant();
            var b = y.ToLowerInvariant();
            if (a == "a" && b == "an" || a == "an" && b == "a") return true;
            // The mark at the end of a block that has none.
            if (x.Length == 0 && (y == "." || y == "?" || y == ":") && after.Trim().Length == 0 && map.After[id] == '\0') return true;
            // The capital that starts a sentence.
            if (x.Length > 0 && x != y && y == char.ToUpperInvariant(x[0]) + x.Substring(1))
            {
                var lead = before.TrimEnd();
                if (lead.Length == 0 ? map.Before[id] == '\0' || ".!?".IndexOf(map.Before[id]) >= 0 : ".!?".IndexOf(lead[lead.Length - 1]) >= 0) return true;
            }
            var contraction = Corrections.Contraction(x);
            return contraction != null && string.Equals(contraction, y.Replace('’', '\''), StringComparison.OrdinalIgnoreCase);
        }

        private static readonly string[] Articles = { "a", "an", "the" };
        private static readonly string[] Forms = { "am is are was were be been being", "has have had", "do does did done", "this these", "that those" };

        // One word put in, taken out or changed, of a kind with few possible answers.
        private bool Split(string was, string now) { return _parts.Contains("ev-s") && was.Length == 0 && (now == "." || now == ";"); }

        private static bool Closed(string was, string now, bool stems)
        {
            var x = was.Trim();
            var y = now.Trim();
            var a = x.ToLowerInvariant();
            var b = y.ToLowerInvariant();
            if (x.Length == 0) return Articles.Contains(b);
            if (y.Length == 0) return Articles.Contains(a);
            if (!OneWord.IsMatch(x) || !OneWord.IsMatch(y)) return false;
            if (Articles.Contains(a) && Articles.Contains(b)) return true;
            var bare = Regex.Replace(a, "['’]", "");
            if (bare == Regex.Replace(b, "['’]", "")) return a != b;
            if (Forms.Any(f => f.Split(' ').Contains(a) && f.Split(' ').Contains(b))) return true;
            // Another form of the same word: the same start, and endings of at most three letters.
            var same = 0;
            while (same < a.Length && same < b.Length && a[same] == b[same]) same++;
            return stems && same >= 3 && a.Length - same <= 3 && b.Length - same <= 3;
        }

        public static string LastWord(string s) { return Regex.Match(s, @"[\p{L}\p{N}'’]*(?=[^\p{L}\p{N}]*$)").Value; }

        private static string Squeeze(string s) { return Regex.Replace(s, @"\s+", ""); }

        private static string Join(List<string> tokens, int from, int to) { return string.Concat(tokens.GetRange(from, to - from).ToArray()); }

        private static readonly JObject Schema = JObject.Parse(
            "{\"type\":\"object\",\"properties\":{\"only_a_correction\":{\"type\":\"boolean\"}},\"additionalProperties\":false,\"required\":[\"only_a_correction\"]}");

        private bool Agrees(string before, string after)
        {
            var response = _ask(new LlmRequest
            {
                System = "You check one change that a proofreader made to technical documentation. Answer true only when the change fixes an error " +
                         "in spelling, grammar, or punctuation and the meaning is the same. Answer false for a change of wording, tone, or style, for a " +
                         "change to a product name, a command, code, or a number, and when the original was already correct.",
                User = "Original:\n" + before + "\n\nChanged:\n" + after, Schema = Schema, Task = "verify",
                Model = _model, MaxTokens = _maxTokens, Effort = "low"
            });
            try { return (bool?)JObject.Parse(response.Text)["only_a_correction"] == true; }
            catch (Newtonsoft.Json.JsonException) { return false; }
        }
    }
}

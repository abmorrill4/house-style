using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The experiments on finding the errors the model misses, as parts of a variant's name. Their words are in
    /// RecallPrompts.cs.
    ///
    ///   examples   the missed kinds of error, each with one example
    ///   walk       a list of kinds the model checks in turn
    ///   list       the answer lists the errors first, then the corrected pieces
    ///   find       a first call finds the errors, the correction call is given them
    ///   again      the correction call once more on its own result
    ///   recheck    a call that sees both texts names what is left, and a second correction when it names any
    ///   bound art  one more call for sentence boundaries, or for articles and possessives, that may change only that
    ///   gate       bound and art only where a cheap sign says so
    ///   high med   effort of the correction call
    ///   ctx        the blocks before and after, to read
    /// </summary>
    internal sealed partial class Small
    {
        private static readonly System.Text.RegularExpressions.Regex Sentences = new System.Text.RegularExpressions.Regex(@"[.?!][""')]?\s*$");

        internal static readonly string[] RecallParts = { "examples", "walk", "list", "find", "again", "recheck", "bound", "art", "gate", "high", "med", "ctx", "w4", "w5", "plain", "sa", "sv", "sp", "splow", "each", "vf", "cs", "cf", "nn", "fr", "w6", "find2", "w7", "find3", "find4", "fulls" };

        /// <summary>What one call adds to the small request.</summary>
        private sealed class Job
        {
            /// <summary>A system prompt in place of the small one.</summary>
            public string Narrow;
            public string System = "", User = "", Effort;
            public JObject Schema;
            /// <summary>Whether a change of the piece is one this call may make.</summary>
            public Func<string, string, bool> Allow;
        }

        private Job First(LlmRequest request, VariantContext context, RunMap map, List<Piece> all, List<Piece> editable)
        {
            var job = new Job();
            if (_parts.Contains("examples")) job.System += Prompts.Kinds;
            if (_parts.Contains("w4")) job.System += Prompts.Proofreader;
            if (_parts.Contains("w5")) job.System += Prompts.Underline;
            if (_parts.Contains("w6")) job.System += Prompts.CopyEditor;
            if (_parts.Contains("w7")) job.System += Prompts.CopyEditor + Prompts.Clipped;
            // A finding call with one of three lists to make; "fulls" makes it only where the text is whole sentences.
            var finder = _parts.Contains("find3") ? Prompts.FindCertain : _parts.Contains("find4") ? Prompts.FindWords : null;
            if (finder != null && (!_parts.Contains("fulls") || Sentences.IsMatch(string.Concat(all.Select(p => p.Text).ToArray()))))
            {
                var found = Find(request, context, map, all, editable, finder, Marked(map, all, editable, p => p.Text));
                if (found.Count > 0) job.User += Prompts.Found + string.Join("\n", found.ToArray()) + "\n";
            }
            if (_parts.Contains("find2"))
            {
                var found = Find(request, context, map, all, editable, Prompts.FindAsEditor, Marked(map, all, editable, p => p.Text));
                if (found.Count > 0) job.User += Prompts.Found + string.Join("\n", found.ToArray()) + "\n";
            }
            if (_parts.Contains("walk")) job.System += Prompts.Walk;
            if (_parts.Contains("list")) { job.System += Prompts.List; job.Schema = ListSchema; }
            if (_parts.Contains("high")) job.Effort = "high";
            if (_parts.Contains("med")) job.Effort = "medium";
            if (_parts.Contains("ctx")) job.User += Around(context);
            if (_parts.Contains("find"))
            {
                var found = Find(request, context, map, all, editable, Prompts.Find, Marked(map, all, editable, p => p.Text));
                if (found.Count > 0) job.User += Prompts.Found + string.Join("\n", found.ToArray()) + "\n";
            }
            return job;
        }

        private LlmResponse After(LlmRequest request, VariantContext context, RunMap map, List<Piece> all, List<Piece> editable, List<string> done)
        {
            LlmResponse last = null;
            if (_parts.Contains("again")) last = Ask(request, context, map, all, editable, done, First(request, context, map, all, editable));
            if (_parts.Contains("recheck"))
            {
                var original = Marked(map, all, editable, p => Original(map, all, p));
                var found = Find(request, context, map, all, editable, Prompts.Recheck,
                    "Original:\n" + original + "\n\nCorrected:\n" + Marked(map, all, editable, p => p.Text));
                if (found.Count > 0) last = Ask(request, context, map, all, editable, done, new Job { User = Prompts.Found + string.Join("\n", found.ToArray()) + "\n" });
            }
            if (new[] { "sa", "sv", "sp", "vf", "cs", "cf", "nn", "fr" }.Any(_parts.Contains)) last = Choose(request, context, map, all, editable) ?? last;
            var text = string.Concat(editable.Select(p => p.Text).ToArray());
            if (_parts.Contains("bound") && (!_parts.Contains("gate") || MayRunOn(text)))
                last = Ask(request, context, map, all, editable, done, new Job { Narrow = Prompts.Boundaries, Allow = OnlyBoundaries });
            if (_parts.Contains("art") && (!_parts.Contains("gate") || MayLack(text)))
                last = Ask(request, context, map, all, editable, done, new Job { Narrow = Prompts.Articles, Allow = OnlyArticles });
            return last;
        }

        // The piece as typed: a run cut in pieces isn't used by these variants, so a piece is its run.
        private static string Original(RunMap map, List<Piece> all, Piece p) { return all.Count(x => x.Run == p.Run) == 1 ? map.Texts[p.Run] : p.Text; }

        private static readonly JObject FoundSchema = Schema("errors", new JObject { ["words"] = Type("string"), ["problem"] = Type("string") });

        private static readonly JObject ListSchema = Obj(new JObject
        {
            ["errors"] = new JObject { ["type"] = "array", ["items"] = Obj(new JObject { ["words"] = Type("string"), ["problem"] = Type("string") }) },
            ["changes"] = new JObject { ["type"] = "array", ["items"] = Obj(new JObject { ["run_id"] = Type("string"), ["text"] = Type("string") }) }
        });

        private List<string> Find(LlmRequest request, VariantContext context, RunMap map, List<Piece> all, List<Piece> editable, string system, string text)
        {
            var response = context.Model.Complete(new LlmRequest
            {
                System = system, User = "Text:\n" + text, Schema = FoundSchema, Task = "find",
                Model = request.Model, MaxTokens = request.MaxTokens, Effort = request.Effort
            });
            var found = new List<string>();
            try
            {
                foreach (var e in JObject.Parse(response.Text)["errors"] ?? new JArray())
                    found.Add("- \"" + (string)e["words"] + "\": " + (string)e["problem"]);
            }
            catch (JsonException) { }
            return found;
        }

        private static string Around(VariantContext context)
        {
            var b = new StringBuilder();
            foreach (var before in new[] { true, false })
            {
                var n = before ? context.Paragraph.PreviousSibling : context.Paragraph.NextSibling;
                while (n != null && !(n is XmlElement)) n = before ? n.PreviousSibling : n.NextSibling;
                if (n == null) continue;
                var text = Regex.Replace(Passage.Readable(n), @"\s+", " ").Trim();
                if (text.Length > 300) text = before ? text.Substring(text.Length - 300) : text.Substring(0, 300);
                if (text.Length > 0) b.Append((before ? "The block before, to read only: " : "The block after, to read only: ") + text + "\n");
            }
            return b.ToString();
        }

        // The changes of a piece that the call may make, the rest undone.
        private static string Allowed(string was, string now, Func<string, string, bool> allow)
        {
            var changes = ChangeScore.Diff(was, now);
            var kept = changes.Where(c =>
            {
                // Judged with the words around it, so that a letter or a mark reads as part of them.
                int from = c.Start, to = c.End;
                for (var words = 0; words < 2 && from > 0; words++) { while (from > 0 && was[from - 1] == ' ') from--; while (from > 0 && was[from - 1] != ' ') from--; }
                for (var words = 0; words < 2 && to < was.Length; words++) { while (to < was.Length && was[to] == ' ') to++; while (to < was.Length && was[to] != ' ') to++; }
                return allow(was.Substring(from, to - from), was.Substring(from, c.Start - from) + c.Text + was.Substring(c.End, to - c.End));
            }).ToList();
            return kept.Count == changes.Count ? now : ChangeScore.Apply(was, kept);
        }

        private static string Bare(string s, string drop)
        {
            return string.Join(" ", Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\p{N}]+(?:['’]\p{L}+)*").Cast<System.Text.RegularExpressions.Match>()
                .Select(m => m.Value).Where(w => !Regex.IsMatch(w, "^(?:" + drop + ")$")).ToArray());
        }

        // Punctuation, capitals and a joining word, with every other word as it was.
        private static bool OnlyBoundaries(string was, string now)
        {
            const string join = "and|but|so|because|which|then|or";
            return Bare(was, join) == Bare(now, join);
        }

        // An article or a possessive mark, with every other word as it was.
        private static bool OnlyArticles(string was, string now)
        {
            Func<string, string> bare = s => Regex.Replace(Bare(Regex.Replace(s, @"['’]s?(?![\p{L}])|(?<=\p{L})['’](?=s\b)", ""), "a|an|the"), @"s\b", "");
            return bare(was) == bare(now);
        }

        private static bool MayRunOn(string text)
        {
            return Regex.IsMatch(text, @",\s+(?:it|this|that|these|those|you|we|they|there|the|a|an|each|its)\b", RegexOptions.IgnoreCase)
                || Regex.Split(text, @"(?<=[.!?:])\s+").Any(s => s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length >= 14 || Regex.IsMatch(s, @"^(?:Which|Because|When|If|Although|While|So that)\b"));
        }

        private static bool MayLack(string text)
        {
            return Regex.IsMatch(text, @"\b(?:in|on|to|for|of|from|with|at|by|is|open|select|click|enter|choose|create|add|use|set)\s+[a-z]{3,}\b(?!\s*s\b)", RegexOptions.IgnoreCase)
                || Regex.IsMatch(text, @"\b\p{L}+s\s+\p{Ll}{3,}");
        }
    }
}

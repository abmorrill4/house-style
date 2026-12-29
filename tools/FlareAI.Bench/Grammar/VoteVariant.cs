using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>One way of wording the request: the parts of <see cref="Small"/> and a sentence added to its instructions.</summary>
    internal sealed class VotePrompt
    {
        public string Name, Parts, Focus;

        private const string Only = "\n\nThis reading looks for one group of errors. Correct only these and leave everything else as written: ";

        private static VotePrompt P(string name, string parts, string focus = null) { return new VotePrompt { Name = name, Parts = parts, Focus = focus }; }

        public static readonly Dictionary<string, VotePrompt> All = new[]
        {
            P("b", "e0+w1+det+mask+keep"),
            P("k", "e0+w1+det+mask+keep+kinds"),
            P("w2", "e0+w2+det+mask+keep"),
            P("w3", "e0+w3+det+mask+keep"),
            P("nm", "e0+w1+det+keep"),
            P("fb", "e0+w1+det+mask+keep", Only + "where sentences begin and end. Look for run-on sentences, two sentences joined by only a comma, " +
              "fragments, a missing period, question mark or colon, a missing comma after an introduction, and the capital that starts a sentence."),
            P("fa", "e0+w1+det+mask+keep", Only + "missing, wrong or extra articles (a, an, the), possessive apostrophes, and small words such as " +
              "prepositions or auxiliary verbs that are missing from the sentence."),
            P("fv", "e0+w1+det+mask+keep", Only + "subject and verb agreement, verb forms and tense, singular and plural, pronouns, and words " +
              "confused with a similar word such as its and it's or then and than."),
            P("fs", "e0+w1+det+mask+keep", Only + "spelling, doubled words, capital letters, apostrophes, punctuation, and spaces that are missing or extra."),
        }.ToDictionary(p => p.Name);

        private Variant _variant;
        public Variant Variant { get { return _variant ?? (_variant = new Small(new HashSet<string>(Parts.Split('+')))); } }

        /// <summary>A client that adds this prompt's sentence to every request.</summary>
        public ILlmClient Wrap(ILlmClient client) { return Focus == null ? client : new Added(client, Focus); }

        private sealed class Added : ILlmClient
        {
            private readonly ILlmClient _inner;
            private readonly string _text;
            public Added(ILlmClient inner, string text) { _inner = inner; _text = text; }
            public string Wire(LlmRequest request) { return _inner.Wire(request); }
            public LlmResponse Complete(LlmRequest request) { request.System += _text; return _inner.Complete(request); }
        }
    }

    /// <summary>
    /// Several answers for one paragraph, and only the changes that enough of them make identically. The plugin's runner and
    /// guard judge the voted answer as they would a single one.
    /// </summary>
    internal sealed class VoteVariant : Variant
    {
        /// <summary>A change that was kept, in places of the paragraph's readable text, and how many answers made it.</summary>
        internal sealed class Voted { public int Start, End, Votes; }

        private readonly List<Tuple<VotePrompt, RecordedClient>> _members;
        private readonly int _need, _risky, _gate;
        public readonly List<Voted> Kept = new List<Voted>();

        public VoteVariant(List<Tuple<VotePrompt, RecordedClient>> members, int need, int risky, int gate)
        {
            _members = members; _need = need; _risky = risky; _gate = gate;
        }

        private static Dictionary<string, string> Texts(RunMap map, LlmResponse response)
        {
            var text = map.Ids.ToDictionary(id => id, id => map.Texts[id]);
            foreach (var c in JObject.Parse(response.Text)["changes"]) text[(string)c["run_id"]] = (string)c["text"];
            return text;
        }

        private static VariantContext With(VariantContext c, ILlmClient model)
        {
            return new VariantContext { Model = model, Paragraph = c.Paragraph, Spelling = c.Spelling, Glossary = c.Glossary, Judge = c.Judge };
        }

        // A sample's answer is the same in every cell, so it is read once.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Tuple<Dictionary<string, string>, Reply[]>> Read =
            new System.Collections.Concurrent.ConcurrentDictionary<string, Tuple<Dictionary<string, string>, Reply[]>>();

        private Dictionary<string, string> Answer(LlmRequest request, VariantContext context, RunMap map, VotePrompt prompt, RecordedClient client)
        {
            var key = Passage + "|" + client.Name;
            Tuple<Dictionary<string, string>, Reply[]> seen;
            if (Read.TryGetValue(key, out seen)) { client.Calls.AddRange(seen.Item2); return seen.Item1; }
            var text = Texts(map, prompt.Variant.Complete(request, With(context, prompt.Wrap(client))));
            Read[key] = Tuple.Create(text, client.Calls.ToArray());
            return text;
        }

        public string Passage;

        public override LlmResponse Complete(LlmRequest request, VariantContext context)
        {
            var map = RunMap.Of(new List<XmlNode> { context.Paragraph });
            var answers = _members.Select(m => Answer(request, context, map, m.Item1, m.Item2)).ToList();
            // What the no-AI checks alone make of the paragraph, for telling an answer that found nothing of its own.
            var checks = Texts(map, new Small(new HashSet<string>(new[] { "det", "none", "keep" })).Complete(request, With(context, null)));
            var spoke = answers.Count(a => map.Ids.Any(id => a[id] != checks[id]));
            var offsets = Offsets(context.Paragraph, map);
            var result = new JArray();
            foreach (var id in map.Ids)
            {
                var old = map.Texts[id];
                var votes = new Dictionary<string, Tuple<Change, int>>(StringComparer.Ordinal);
                var order = new List<string>();
                foreach (var answer in answers)
                    foreach (var change in ChangeScore.Diff(old, answer[id]).GroupBy(c => c.Key).Select(g => g.First()))
                    {
                        Tuple<Change, int> seen;
                        if (!votes.TryGetValue(change.Key, out seen)) order.Add(change.Key);
                        votes[change.Key] = Tuple.Create(change, seen == null ? 1 : seen.Item2 + 1);
                    }
                var checkKeys = new HashSet<string>(ChangeScore.Diff(old, checks[id]).Select(c => c.Key));
                var kept = new List<Change>();
                foreach (var v in order.Select(k => votes[k]).OrderByDescending(v => v.Item2))
                {
                    var c = v.Item1;
                    var fromChecks = checkKeys.Contains(c.Key);
                    if (!fromChecks && (v.Item2 < (Risky(old, c) ? _risky : _need) || spoke < _gate)) continue;
                    if (kept.Any(k => k.Start < c.End && c.Start < k.End || k.Start == c.Start)) continue;
                    kept.Add(c);
                    int at;
                    if (offsets.TryGetValue(id, out at))
                        Kept.Add(new Voted { Start = at + c.Start, End = at + c.End, Votes = fromChecks ? _members.Count : v.Item2 });
                }
                var now = ChangeScore.Apply(old, kept);
                if (now != old) result.Add(new JObject { ["run_id"] = id, ["text"] = now });
            }
            return new LlmResponse
            {
                Text = new JObject { ["findings"] = new JArray(), ["changes"] = result, ["needs_restructure"] = false, ["note"] = "", ["revised"] = "" }.ToString(Newtonsoft.Json.Formatting.None),
                StopReason = "stop"
            };
        }

        // A change that loses a word or puts another in its place asks for more agreement than one that adds or mends.
        private static bool Risky(string old, Change c)
        {
            var was = Words(old.Substring(c.Start, c.End - c.Start));
            var now = Words(c.Text);
            if (was.Count == 0) return now.Any(w => !Small.Alike(w, "a") && !Small.Alike(w, "the") && !Small.Alike(w, "an"));
            return was.Count != now.Count || was.Zip(now, (a, b) => !Small.Alike(a, b)).Any(x => x);
        }

        private static List<string> Words(string s)
        {
            return Regex.Matches(s, @"[\p{L}\p{N}]+(?:['’][\p{L}]+)*").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).ToList();
        }

        private static Dictionary<string, int> Offsets(XmlNode paragraph, RunMap map)
        {
            var offsets = new Dictionary<string, int>();
            var at = 0;
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                    if (c is XmlCharacterData)
                    {
                        if (c.NodeType == XmlNodeType.Comment) continue;
                        var id = map.Ids.FirstOrDefault(i => map.Runs[i] == c);
                        if (id != null) offsets[id] = at;
                        at += c.Value.Length;
                    }
                    else if (c.NodeType == XmlNodeType.Element) walk(c);
            };
            walk(paragraph);
            return offsets;
        }
    }
}

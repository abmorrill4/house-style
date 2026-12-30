using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using FlareAI.Scoring;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>One line of the writer's list, and whether all it changes is right.</summary>
    internal sealed class FixLine
    {
        public string Kind, Source, Check;
        public List<FlareAI.Core.Actions.FixSource> From;
        public FlareAI.Core.Actions.FixLevel Level;
        public List<Change> Changes;
        public bool Right, Judged;
    }

    /// <summary>What the feature made of one passage.</summary>
    internal sealed class Outcome
    {
        public Passage Passage;
        /// <summary>The changes every answer asked for, those made as corrections, and those with the suggestions too.</summary>
        public List<Change> Proposed = new List<Change>(), Corrections = new List<Change>(), Offered = new List<Change>();
        public List<Planted> FixedProposed = new List<Planted>(), FixedCorrections = new List<Planted>(), FixedOffered = new List<Planted>();
        public int Rows, Held;
        /// <summary>The writer's list: each line's kind, source and changes, and whether it was judged right.</summary>
        public List<FixLine> FixRows = new List<FixLine>();
        /// <summary>What the guard said of each change it held or left out, and what the runner could not use.</summary>
        public List<string> Why = new List<string>();
        /// <summary>The suggestion rows with a fix in them and nothing unasked or harmful.</summary>
        public int RowsWorth;
        /// <summary>Each row's edits, as the changes they make.</summary>
        public List<List<Change>> RowChanges = new List<List<Change>>();
        public string Error, Asked;
        /// <summary>The text after each step, and which step each missed error and each bad change comes from.</summary>
        public List<KeyValuePair<string, string>> Steps = new List<KeyValuePair<string, string>>();
        public Dictionary<Planted, string> MissedAt = new Dictionary<Planted, string>();
        public List<Reply> Calls = new List<Reply>();
        public double Usd;
        /// <summary>The changes counted by type and source (<see cref="EditType.Count"/>).</summary>
        public Dictionary<string, int[]> Types = new Dictionary<string, int[]>();
        /// <summary>With --verify, what the second call said of each offered change, and whether the guard had held it.</summary>
        public List<Tuple<Change, bool, bool>> Verdicts = new List<Tuple<Change, bool, bool>>();
    }

    /// <summary>
    /// Runs Fix Grammar as the plugin does: the paragraph in its topic and project, the bundled style guide, the plugin's
    /// settings for a gateway connection and its ActionRunner, which holds Fix Grammar itself.
    /// </summary>
    internal sealed class Pipeline
    {
        private readonly string _root, _corpus;
        private readonly StyleEngine _style;
        private readonly PluginSettings _settings;
        private readonly Dictionary<string, Dictionary<string, string>> _variables = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        /// <param name="corpus">Where the passages' topics are, the repository's corpus folder unless given.</param>
        public Pipeline(string repo, string model, string gatewayUrl = null, string corpus = null)
        {
            // Without it a request quietly loses the effort and the name of the limit field, and measures another product.
            if (Providers.Find("openai") == null) throw new InvalidOperationException("providers.json isn't beside FlareAI.Core.dll. Build the bench again.");
            _root = repo;
            _corpus = corpus ?? Path.Combine(repo, "corpus");
            var guide = Path.Combine(repo, "styleguide");
            _style = new StyleEngine(new[] { guide }, guide);
            _settings = new PluginSettings { Provider = LlmProvider.Bifrost, Model = model, FastModel = model, DeepModel = model, BaseUrl = gatewayUrl };
        }

        public PluginSettings Settings { get { return _settings; } }

        public string PathOf(Passage p) { return Path.Combine(_corpus, p.Topic.Replace('/', '\\')); }

        /// <summary>The passage's topic with the paragraph as typed in it.</summary>
        public XmlDocument Topic(Passage p, out XmlElement paragraph)
        {
            var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            doc.Load(PathOf(p));
            var body = BlockSelector.FindBody(doc);
            var source = (XmlElement)doc.ImportNode(Passage.Element(p.InputMarkup), true);
            paragraph = doc.CreateElement(p.Tag, body.NamespaceURI);
            while (source.HasChildNodes) paragraph.AppendChild(source.FirstChild);
            // Where the topic has the sentence, the passage takes its place, so the topic's words are those of the real one.
            var expected = Flat(p.Expected);
            var at = body.SelectNodes(".//*[local-name()='" + p.Tag + "']").Cast<XmlElement>().FirstOrDefault(e => Flat(Passage.Readable(e)) == expected);
            if (at != null) at.ParentNode.ReplaceChild(paragraph, at);
            else
            {
                XmlNode parent = body;
                foreach (var name in p.Tag == "li" ? new[] { "ul" } : p.Tag == "td" ? new[] { "table", "tr" } : new string[0])
                    parent = parent.AppendChild(doc.CreateElement(name, body.NamespaceURI));
                parent.AppendChild(paragraph);
            }
            return doc;
        }

        private static string Flat(string s) { return Regex.Replace(s, @"\s+", " ").Trim(); }

        private Dictionary<string, string> Variables(string topic)
        {
            var dir = Path.GetDirectoryName(topic);
            while (dir != null && Directory.GetFiles(dir, "*.flprj").Length == 0) dir = Path.GetDirectoryName(dir);
            if (dir == null) return new Dictionary<string, string>();
            lock (_variables)
            {
                Dictionary<string, string> v;
                if (!_variables.TryGetValue(dir, out v)) _variables[dir] = v = FlareVariables.Load(dir);
                return v;
            }
        }

        /// <summary>The runner over a topic, with <paramref name="llm"/> as its model.</summary>
        public ActionRunner Runner(ILlmClient llm, string path, ISpelling spelling)
        {
            var runner = new ActionRunner(llm, PromptBuilder.For(_style, path), _settings.MaxTokens, _style, path, _settings.Routing(Path.Combine(_root, "styleguide"))) { Parallelism = 1 };
            var variables = Variables(path);
            runner.VariableValue = n => { string v; return n != null && variables.TryGetValue(n, out v) ? v : null; };
            if (spelling != null) runner.Spelling = spelling;
            return runner;
        }

        /// <summary>Fix Grammar on the paragraph, as the plugin's command calls it.</summary>
        public RewriteProposal FixGrammar(ActionRunner runner, string path, XmlDocument topic, XmlElement paragraph)
        {
            var doc = new FileDoc(path, Variables(path), topic);
            return runner.Rewrite(doc, new List<XmlNode> { paragraph }, runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);
        }

        /// <summary>Fix Grammar's pass over a passage, with what the runner would give it. For measuring the no-AI checks.</summary>
        public GrammarPass Pass(Passage p, XmlDocument topic, ISpelling spelling)
        {
            var path = PathOf(p);
            var glossary = _style.Glossary(path).SelectMany(g => new[] { g.Term, g.Abbr }).Where(t => !string.IsNullOrEmpty(t)).ToList();
            return new GrammarPass { Spelling = spelling, Glossary = glossary, Names = Variables(path).Values.ToList(), InProject = ProjectVocabulary.ElsewhereThan(path) };
        }

        public Outcome Run(Passage p, RecordedClient model, ISpelling spelling, bool verify = false)
        {
            var o = new Outcome { Passage = p };
            try
            {
                XmlElement paragraph;
                var topic = Topic(p, out paragraph);
                var path = PathOf(p);
                var before = Passage.Readable(paragraph);
                var client = new Watched(model);
                var runner = Runner(client, path, spelling);
                runner.GrammarTrace = (step, map, text) => o.Steps.Add(new KeyValuePair<string, string>(step, Stages.Text(paragraph, map, text)));
                var proposal = FixGrammar(runner, path, topic, paragraph);

                var answered = o.Steps.LastOrDefault(x => x.Key == Stages.Read).Value ?? before;
                o.Proposed.AddRange(ChangeScore.Diff(before, answered));
                o.Asked = client.First;
                var corrections = proposal.Corrections.Where(e => e.Element == paragraph).ToList();
                var offered = corrections.Concat(proposal.Suggestions.SelectMany(s => s.Edits).Where(e => e.Element == paragraph)).ToList();
                o.Corrections = ChangeScore.Diff(before, Edited(before, corrections));
                o.Offered = ChangeScore.Diff(before, Edited(before, offered));
                o.Steps.Add(new KeyValuePair<string, string>(Stages.Offered, Edited(before, offered)));
                o.Steps.Add(new KeyValuePair<string, string>(Stages.ChangeAll, Edited(before, corrections)));
                o.Rows = proposal.Suggestions.Count;
                var list = FixList.Of(proposal, spelling);
                foreach (var row in list.Rows.Concat(list.Hidden))
                    o.FixRows.Add(new FixLine
                    {
                        Kind = row.Kind, Source = row.Change.Source, Check = row.Change.Check, Level = row.Level, From = row.Change.From,
                        Changes = ChangeScore.Diff(before, Edited(before, row.Change.Edits.Where(e => e.Element == paragraph).ToList()))
                    });
                foreach (var s in proposal.Suggestions)o.RowChanges.Add(ChangeScore.Diff(before, Edited(before, s.Edits.Where(e => e.Element == paragraph).ToList())));
                o.Held = proposal.Held.Count + proposal.LeftOut.Count;
                o.Why.AddRange(proposal.Held.Concat(proposal.LeftOut.Values));
            }
            catch (LlmException ex) { o.Error = ex.Message; }
            o.FixedProposed = ChangeScore.Score(p, o.Proposed);
            o.FixedCorrections = ChangeScore.Score(p, o.Corrections);
            o.FixedOffered = ChangeScore.Score(p, o.Offered);
            // A row is judged with the corrections made, since a fix can take both.
            foreach (var row in o.RowChanges)
            {
                ChangeScore.Score(p, o.Corrections.Select(c => new Change { Start = c.Start, End = c.End, Text = c.Text }).Where(c => row.All(r => r.Key != c.Key)).Concat(row).OrderBy(c => c.Start).ToList());
                if (row.Any(c => c.Class == "fix") && row.All(c => c.Class == "fix" || c.Class == "optional")) o.RowsWorth++;
            }
            // Each line of the writer's list, judged the same way: it is right when all it changes is.
            foreach (var row in o.FixRows.Where(r => r.Changes.Count > 0))
            {
                var changes = row.Changes;
                ChangeScore.Score(p, o.Corrections.Select(c => new Change { Start = c.Start, End = c.End, Text = c.Text }).Where(c => changes.All(r => r.Key != c.Key)).Concat(changes).OrderBy(c => c.Start).ToList());
                row.Right = changes.All(c => c.Class == "fix" || c.Class == "optional");
            }
            Stages.Attribute(o);
            if (o.Error == null) o.Types = EditType.Count(o, spelling);
            if (verify)
                foreach (var change in o.Offered)
                {
                    var held = !o.Corrections.Any(c => c.Key == change.Key);
                    o.Verdicts.Add(Tuple.Create(change, held, Verify(model, p.Input, ChangeScore.Apply(p.Input, new[] { change }))));
                }
            o.Calls = model.Calls.ToList();
            foreach (var call in o.Calls) { bool priced; o.Usd += Usage.Usd(_settings.Model, call.Response(), out priced); }
            return o;
        }

        private static readonly JObject VerdictSchema = JObject.Parse(
            "{\"type\":\"object\",\"properties\":{\"only_a_correction\":{\"type\":\"boolean\"}},\"additionalProperties\":false,\"required\":[\"only_a_correction\"]}");

        // E6: one narrow question about one change.
        private bool Verify(ILlmClient model, string before, string after)
        {
            var response = model.Complete(new LlmRequest
            {
                System = "You check one change that a proofreader made to technical documentation. Answer true only when the change fixes an error " +
                         "in spelling, grammar, or punctuation and the meaning is the same. Answer false for a change of wording, tone, or style, for a " +
                         "change to a product name, a command, code, or a number, and when the original was already correct.",
                User = "Original:\n" + before + "\n\nChanged:\n" + after, Schema = VerdictSchema, Task = "verify",
                Model = _settings.Model, MaxTokens = _settings.MaxTokens, Effort = "low"
            });
            try { return (bool?)JObject.Parse(response.Text)["only_a_correction"] == true; }
            catch (Newtonsoft.Json.JsonException) { return false; }
        }

        private static string Edited(string text, IEnumerable<TextEdit> edits)
        {
            var sb = new StringBuilder(text);
            foreach (var e in edits.OrderByDescending(e => e.Start).ThenByDescending(e => e.Length)) sb.Remove(e.Start, e.Length).Insert(e.Start, e.Text);
            return sb.ToString();
        }

        private sealed class Watched : ILlmClient
        {
            private readonly ILlmClient _wire;
            /// <summary>The text of the first request, after the lines that tell the model about it.</summary>
            public string First;
            public Watched(ILlmClient wire) { _wire = wire; }
            public string Wire(LlmRequest request) { return _wire.Wire(request); }

            public LlmResponse Complete(LlmRequest request)
            {
                var at = request.User.IndexOf("Text:\n", StringComparison.Ordinal);
                if (First == null && at >= 0) First = request.User.Substring(at + 6);
                return _wire.Complete(request);
            }
        }
    }
}

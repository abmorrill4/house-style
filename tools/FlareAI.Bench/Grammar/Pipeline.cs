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
    /// <summary>What the feature made of one passage.</summary>
    internal sealed class Outcome
    {
        public Passage Passage;
        /// <summary>The changes every answer asked for, those made as corrections, and those with the suggestions too.</summary>
        public List<Change> Proposed = new List<Change>(), Corrections = new List<Change>(), Offered = new List<Change>();
        public List<Planted> FixedProposed = new List<Planted>(), FixedCorrections = new List<Planted>(), FixedOffered = new List<Planted>();
        public int Rows, Held;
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
        public List<Tuple<string, string, string, string>> Choices = new List<Tuple<string, string, string, string>>();
        /// <summary>Each detector's own changes to the text as typed, and the errors they fix.</summary>
        public Dictionary<string, Tuple<List<Change>, List<Planted>>> Detected = new Dictionary<string, Tuple<List<Change>, List<Planted>>>();
        /// <summary>The changes counted by type and source (<see cref="EditType.Count"/>).</summary>
        public Dictionary<string, int[]> Types = new Dictionary<string, int[]>();
        /// <summary>With --verify, what the second call said of each offered change, and whether the guard had held it.</summary>
        public List<Tuple<Change, bool, bool>> Verdicts = new List<Tuple<Change, bool, bool>>();
    }

    /// <summary>One way of putting Fix Grammar's request to the model. The plugin's own is <see cref="Variant.Product"/>.</summary>
    internal abstract class Variant
    {
        public static readonly Variant Product = new AsBuilt();

        /// <summary>Answers one request of the runner, calling the context's model as often as it needs.</summary>
        public abstract LlmResponse Complete(LlmRequest request, VariantContext context);

        /// <summary>Whether the runner asks its second question about split sentences.</summary>
        public virtual bool Splits { get { return false; } }

        /// <summary>What the runner asks, run by run, to leave only the changes that stay corrections; null to leave it be.</summary>
        public virtual Func<RunMap, XmlNode, string, string, string, string> Prover(VariantContext context) { return null; }

        /// <summary>The variant's parts, among them the evidence a correction needs.</summary>
        public virtual HashSet<string> Proofs { get { return null; } }

        private sealed class AsBuilt : Variant
        {
            public override LlmResponse Complete(LlmRequest request, VariantContext context) { return context.Model.Complete(request); }
        }
    }

    /// <summary>The passage a request is about, and the model the request goes to.</summary>
    internal sealed class VariantContext
    {
        public ILlmClient Model;
        public XmlElement Paragraph;
        public ISpelling Spelling;
        public List<string> Glossary;
        /// <summary>The values of the project's variables.</summary>
        public List<string> Names = new List<string>();
        public CorrectionContext Judge;
        /// <summary>What a variable shows, by name.</summary>
        public Func<string, string> Value;
        /// <summary>The text the model was shown, with its markers.</summary>
        public string Asked;
        /// <summary>The changes choices at marked places made: the run, the word before, and the new word.</summary>
        public List<Tuple<string, string, string>> Chosen = new List<Tuple<string, string, string>>();
        /// <summary>The paragraph's text with one detector's corrections alone, by detector (<see cref="Small.ShardParts"/>).</summary>
        public Dictionary<string, string> Detected = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>For each change the blind choice asked about: its key and the answer in each order.</summary>
        public List<Tuple<string, string, string, string>> Verdicts = new List<Tuple<string, string, string, string>>();
        /// <summary>Changes released as corrections: the run, the word before, and the new word.</summary>
        public HashSet<string> Released = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Words a change may be offered for and not made: "was>now".</summary>
        public HashSet<string> Demoted = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The paragraph's text after each step the variant took, in order (<see cref="Stages"/>).</summary>
        public List<KeyValuePair<string, string>> Steps = new List<KeyValuePair<string, string>>();
        public void Step(string name, RunMap map, IDictionary<string, string> text) { Steps.Add(new KeyValuePair<string, string>(name, Stages.Text(Paragraph, map, text))); }
    }

    /// <summary>
    /// Runs Fix Grammar as the plugin does: the paragraph in its topic and project, the bundled style guide, the plugin's
    /// settings for a gateway connection and its ActionRunner. A variant stands between the runner and the model.
    /// </summary>
    internal sealed class Pipeline
    {
        private readonly string _root;
        private readonly StyleEngine _style;
        private readonly PluginSettings _settings;
        private readonly Dictionary<string, Dictionary<string, string>> _variables = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        public Pipeline(string repo, string model, string gatewayUrl = null)
        {
            // Without it a request quietly loses the effort and the name of the limit field, and measures another product.
            if (Providers.Find("openai") == null) throw new InvalidOperationException("providers.json isn't beside FlareAI.Core.dll. Build the bench again.");
            _root = repo;
            var guide = Path.Combine(repo, "styleguide");
            _style = new StyleEngine(new[] { guide }, guide);
            _settings = new PluginSettings { Provider = LlmProvider.Bifrost, Model = model, FastModel = model, DeepModel = model, BaseUrl = gatewayUrl };
        }

        public PluginSettings Settings { get { return _settings; } }

        public string PathOf(Passage p) { return Path.Combine(_root, "corpus", p.Topic.Replace('/', '\\')); }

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

        /// <summary>What a variant is told of a passage.</summary>
        public VariantContext Context(Passage p, XmlDocument topic, XmlElement paragraph, ILlmClient model, ISpelling spelling)
        {
            var path = PathOf(p);
            var context = new VariantContext { Model = model, Paragraph = paragraph, Spelling = spelling };
            context.Glossary = _style.Glossary(path).SelectMany(g => new[] { g.Term, g.Abbr }).Where(t => !string.IsNullOrEmpty(t)).ToList();
            var variables = Variables(path);
            context.Names = variables.Values.ToList();
            Func<string, string> value = n => { string v; return n != null && variables.TryGetValue(n, out v) ? v : null; };
            var text = string.Join("\u2029", TextLines.Of(new List<XmlNode> { BlockSelector.FindBody(topic) }, value).Select(l => l.Text).ToArray());
            context.Judge = new CorrectionContext(context.Glossary, text, false, spelling, "en-US") { InProject = ProjectVocabulary.ElsewhereThan(path) };
            context.Value = value;
            return context;
        }

        public Outcome Run(Passage p, RecordedClient model, Variant variant, ISpelling spelling, bool verify = false)
        {
            var o = new Outcome { Passage = p };
            try
            {
                XmlElement paragraph;
                var topic = Topic(p, out paragraph);
                var path = PathOf(p);
                var before = Passage.Readable(paragraph);
                var context = Context(p, topic, paragraph, model, spelling);
                var variables = Variables(path);

                var client = new Watched(r => variant.Complete(r, context), model);
                var runner = Runner(client, path, spelling);
                runner.SplitSentences = variant.Splits;
                if (variant.Proofs != null && Evidence.Wanted(variant.Proofs))
                    runner.Prove = new Evidence(variant.Proofs, context, model.Complete, _settings.Model, _settings.MaxTokens).Keep;
                var prover = variant.Prover(context);
                if (prover != null)
                {
                    // What the second call demoted is no correction, whatever evidence there is for the rest.
                    var evidence = runner.Prove;
                    runner.Prove = evidence == null ? prover : (m, block, id, old, made) => prover(m, block, id, old, evidence(m, block, id, old, made));
                }
                var proposal = FixGrammar(runner, path, topic, paragraph);

                var seen = new HashSet<string>();
                foreach (var answer in client.Answers)
                    foreach (var c in ChangeScore.Diff(before, Asked(paragraph, answer)))
                        if (seen.Add(c.Key)) o.Proposed.Add(c);
                var corrections = proposal.Corrections.Where(e => e.Element == paragraph).ToList();
                var offered = corrections.Concat(proposal.Suggestions.SelectMany(s => s.Edits).Where(e => e.Element == paragraph)).ToList();
                o.Corrections = ChangeScore.Diff(before, Edited(before, corrections));
                o.Offered = ChangeScore.Diff(before, Edited(before, offered));
                o.Asked = context.Asked;
                o.Choices = context.Verdicts.ToList();
                foreach (var d in context.Detected)
                {
                    var changes = ChangeScore.Diff(before, d.Value);
                    o.Detected[d.Key] = Tuple.Create(changes, ChangeScore.Score(p, changes));
                }
                o.Steps.AddRange(context.Steps);
                o.Steps.Add(new KeyValuePair<string, string>(Stages.Read, client.Answers.Any(a => a["changes"] != null) ? Asked(paragraph, client.Answers.Last(a => a["changes"] != null)) : before));
                o.Steps.Add(new KeyValuePair<string, string>(Stages.Offered, Edited(before, offered)));
                o.Steps.Add(new KeyValuePair<string, string>(Stages.ChangeAll, Edited(before, corrections)));
                o.Rows = proposal.Suggestions.Count;
                foreach (var s in proposal.Suggestions) o.RowChanges.Add(ChangeScore.Diff(before, Edited(before, s.Edits.Where(e => e.Element == paragraph).ToList())));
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

        // The paragraph's text with every run an answer asked to change, before any guard.
        private static string Asked(XmlElement paragraph, JObject answer)
        {
            var map = RunMap.Of(new List<XmlNode> { paragraph });
            bool restructure;
            string note;
            var changes = Contracts.ReadRewrite(answer, map, new List<string>(), out restructure, out note, null, true);
            return Stages.Text(paragraph, map, changes);
        }

        private sealed class Watched : ILlmClient
        {
            private readonly Func<LlmRequest, LlmResponse> _answer;
            private readonly ILlmClient _wire;
            public readonly List<JObject> Answers = new List<JObject>();
            public Watched(Func<LlmRequest, LlmResponse> answer, ILlmClient wire) { _answer = answer; _wire = wire; }
            public string Wire(LlmRequest request) { return _wire.Wire(request); }

            public LlmResponse Complete(LlmRequest request)
            {
                var response = _answer(request);
                try { Answers.Add(response.Json ?? JObject.Parse(response.Text)); }
                catch (Newtonsoft.Json.JsonException) { }
                return response;
            }
        }
    }
}

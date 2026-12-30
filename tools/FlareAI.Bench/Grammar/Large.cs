using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The large sets: documentation imported outside the repository, with no answer key of its own. The blocks become
    /// passages, each system's proposals are written as the text they would leave, and the key is made by pooling them
    /// (docs/testing/GRAMMAR.md, "Large sets").
    ///
    ///   FlareAI.Bench grammar-blocks &lt;projects folder&gt; &lt;passages.jsonl&gt; &lt;inputs.jsonl&gt; [--words 16000]
    ///   FlareAI.Bench grammar-propose &lt;passages.jsonl&gt; &lt;projects folder&gt; &lt;checks|full&gt; &lt;out.jsonl&gt; [--replies f] [--spelling f] [--live]
    /// </summary>
    internal static class Large
    {
        private static readonly HashSet<string> Blocked = new HashSet<string>("p li td th h1 h2 h3 h4 h5 h6 dd caption".Split(' '), StringComparer.Ordinal);
        private static readonly HashSet<string> Inline = new HashSet<string>("a b i em strong code kbd span br img sub sup xref variable".Split(' '), StringComparer.Ordinal);
        // What a conversion left of the source's own markup. Such a block is no one's sentence.
        private static readonly Regex Residue = new Regex(@"\]\(|\]\[|\[\[|\]\]|\{\{|\}\}|\{%|::|</|/>|<[a-z]+[ >]|:[a-z]+:`|`|\*\*|__|^\s*\.\. |^\s*[|>#]|&[a-z]+;|\$\{|\|\s*\|");
        private static readonly Regex Url = new Regex(@"\b(?:https?://|www\.)\S+[^\s.,;:)]|\b[\w.+-]+@[\w-]+\.\w+");
        private static readonly Regex Token = new Regex(@"[\p{L}']+");
        private static readonly HashSet<string> Common = new HashSet<string>("the a an to of and is in for you that this with be are on or it if can your not by as from use when will".Split(' '), StringComparer.OrdinalIgnoreCase);
        private static readonly Regex Spaces = new Regex(@"\s+");
        private static readonly Regex Namespaces = new Regex(@"\s+xmlns(:\w+)?=""[^""]*""");

        public static int Blocks(string[] args)
        {
            var root = Path.GetFullPath(args[0]);
            var words = args.Length > 4 && args[3] == "--words" ? int.Parse(args[4]) : 16000;
            var lines = new List<string>();
            foreach (var project in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(project);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                int count = 0, taken = 0;
                foreach (var file in Directory.GetFiles(project, "*.htm", SearchOption.AllDirectories)
                    .OrderBy(f => Stamp.Hash(name + "/" + Path.GetFileName(f)), StringComparer.Ordinal))
                {
                    if (count >= words) break;
                    var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
                    try { doc.Load(file); }
                    catch (XmlException) { continue; }
                    var topic = 0;
                    var body = doc.GetElementsByTagName("body").Cast<XmlElement>().FirstOrDefault();
                    if (body == null) continue;
                    foreach (var e in body.SelectNodes(".//*").Cast<XmlElement>())
                    {
                        // One very long page may not be a fifth of its project.
                        if (topic >= 3000 || count >= words) break;
                        if (!Blocked.Contains(e.Name) || e.SelectNodes(".//*").Cast<XmlElement>().Any(c => !Inline.Contains(c.LocalName))) continue;
                        var text = Passage.Readable(e);
                        var flat = Spaces.Replace(text, " ").Trim();
                        // The import marks a page with no title, whose heading it would make from the file name.
                        if (flat == "zz-no-title" || flat.Length == 0 || flat.Length > 2000 || !seen.Add(flat)) continue;
                        var prose = new StringBuilder();
                        Prose(e, prose);
                        if (Residue.IsMatch(prose.ToString()) || !English(prose.ToString())) continue;
                        var protect = e.SelectNodes(".//*[local-name()='code' or local-name()='kbd']").Cast<XmlElement>().Select(c => c.InnerText)
                            .Concat(Url.Matches(text).Cast<Match>().Select(m => m.Value)).Where(t => t.Trim().Length > 0).Distinct().ToList();
                        var passage = new JObject
                        {
                            ["id"] = name + "-" + taken,
                            ["topic"] = name + file.Substring(project.Length).Replace('\\', '/'),
                            ["element"] = e.Name,
                            ["text"] = Namespaces.Replace(e.InnerXml, ""),
                            ["protected"] = new JArray(protect),
                            ["part"] = "natural",
                            ["whole"] = true
                        };
                        if (passage["text"].ToString().Contains("[[")) continue;
                        lines.Add(passage.ToString(Newtonsoft.Json.Formatting.None));
                        var n = flat.Split(' ').Length;
                        count += n;
                        topic += n;
                        taken++;
                    }
                }
                Console.WriteLine(name + "\t" + taken + " blocks\t" + count + " words");
            }
            File.WriteAllText(args[1], string.Concat(lines.Select(l => l + "\n").ToArray()), new UTF8Encoding(false));
            var inputs = Passage.Load(args[1]).Select(p => new JObject
            {
                ["id"] = p.Id, ["project"] = p.Topic.Substring(0, p.Topic.IndexOf('/')), ["element"] = p.Tag, ["input"] = p.Input,
                ["words"] = p.Words, ["protected"] = new JArray(p.Protected)
            }.ToString(Newtonsoft.Json.Formatting.None) + "\n");
            File.WriteAllText(args[2], string.Concat(inputs.ToArray()), new UTF8Encoding(false));
            return 0;
        }

        // The block's text without what is code.
        private static void Prose(XmlNode n, StringBuilder into)
        {
            foreach (XmlNode c in n.ChildNodes)
                if (c is XmlCharacterData) { if (c.NodeType != XmlNodeType.Comment) into.Append(c.Value); }
                else if (c.LocalName == "code" || c.LocalName == "kbd") into.Append(" code ");
                else Prose(c, into);
        }

        private static bool English(string text)
        {
            var letters = text.Where(char.IsLetter).ToList();
            if (letters.Count == 0 || letters.Count(c => c > '\u024F') > letters.Count / 50) return false;
            var all = Token.Matches(text).Cast<Match>().Select(m => m.Value).ToList();
            return all.Count < 9 || all.Count(Common.Contains) * 10 >= all.Count;
        }

        public static int Propose(string[] args)
        {
            var o = new GrammarBench.Options { Split = "natural", Corpus = Path.GetFullPath(args[1]) };
            var system = args[2];
            string replies = null, spellingFile = null;
            for (var i = 4; i < args.Length; i++)
                if (args[i] == "--replies") replies = args[++i];
                else if (args[i] == "--spelling") spellingFile = args[++i];
                else if (args[i] == "--live") o.Live = true;
                else throw new ArgumentException("Unknown option " + args[i]);
            // As the grammar bench does: by default .NET lets two calls at a time reach one host.
            System.Net.ServicePointManager.DefaultConnectionLimit = 128;
            System.Threading.ThreadPool.SetMinThreads(96, 96);
            o.Parallel = 64;
            var passages = Passage.Load(args[0]);
            var output = Path.GetFullPath(args[3]);
            FlareAI.Core.Paths.Root = Path.Combine(Path.GetDirectoryName(output), "data");
            var lines = system == "checks" ? Checks(o, passages, spellingFile) : Full(o, passages, replies, spellingFile);
            if (lines == null) return 1;
            File.WriteAllText(output, string.Concat(lines.Select(l => l.ToString(Newtonsoft.Json.Formatting.None) + "\n").ToArray()), new UTF8Encoding(false));
            return 0;
        }

        private static JObject Line(Passage p, IEnumerable<Tuple<string, bool>> proposals)
        {
            return new JObject
            {
                ["id"] = p.Id,
                ["proposals"] = new JArray(proposals.Where(x => x.Item1 != p.Input).Select(x => (object)new JObject { ["after"] = x.Item1, ["auto"] = x.Item2 }).ToArray())
            };
        }

        // Each finding on its own, as the writer would see it. Change All takes those that are corrections.
        private static List<JObject> Checks(GrammarBench.Options o, List<Passage> passages, string spellingFile)
        {
            var pipeline = new Pipeline(o.Repo, o.Model, null, o.Corpus);
            var spelling = new RecordedSpelling(spellingFile);
            var lines = new List<JObject>();
            foreach (var p in passages)
            {
                XmlElement paragraph;
                var topic = pipeline.Topic(p, out paragraph);
                var pass = pipeline.Pass(p, topic, spelling);
                var map = RunMap.Of(new List<XmlNode> { paragraph });
                lines.Add(Line(p, pass.Findings(paragraph, map).Select(found =>
                {
                    var f = found.Item2;
                    var made = map.Texts[found.Item1].Remove(f.Start, f.Length).Insert(f.Start, f.Replacement);
                    return Tuple.Create(Stages.Text(paragraph, map, new Dictionary<string, string> { { found.Item1, made } }), !GrammarEvidence.Offered.Contains(f.RuleId));
                }).ToList()));
                if (lines.Count % 2000 == 0) Console.WriteLine(lines.Count + " of " + passages.Count);
            }
            spelling.Save();
            return lines;
        }

        // The plugin's own pipeline: each correction on its own, and each suggestion row as the one change a writer makes.
        private static List<JObject> Full(GrammarBench.Options o, List<Passage> passages, string replies, string spellingFile)
        {
            o.Shared = replies;
            var spelling = new RecordedSpelling(spellingFile, o.Live);
            var recorded = GrammarBench.Answered(o, passages, replies, spelling);
            var outcomes = recorded.Item1;
            if (o.Live) spelling.Save();
            var failed = outcomes.Count(x => x.Error != null);
            Console.WriteLine("passages failed " + failed + ", requests with no reply " + recorded.Item2.Missing + ", calls tried again " + recorded.Item2.Retries +
                              ", new calls " + recorded.Item2.Added + ", spent $" + recorded.Item2.Usd.ToString("0.000") +
                              ", all answers at list price $" + outcomes.Sum(x => x.Usd).ToString("0.000"));
            if (failed > 0 || recorded.Item2.Missing > 0) return null;
            return outcomes.Select(x => Line(x.Passage,
                x.Corrections.Select(c => Tuple.Create(ChangeScore.Apply(x.Passage.Input, new[] { c }), true))
                    .Concat(x.RowChanges.Where(r => r.Count > 0).Select(r => Tuple.Create(ChangeScore.Apply(x.Passage.Input, r), false))))).ToList();
        }
    }
}

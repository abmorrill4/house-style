using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.ConvertScore
{
    /// <summary>
    /// FlareAI.ConvertScore styleguide jobs.json out.json. Each job is a reply and the gold sentences. The reply goes
    /// through the importer and into a team guide as Import Rules writes it, and the real linter reads the sentences.
    /// </summary>
    internal static class Program
    {
        private static string _bundled;

        private static int Main(string[] args)
        {
            _bundled = Path.GetFullPath(args[0]);
            var jobs = JArray.Parse(File.ReadAllText(args[1], Encoding.UTF8));
            var output = new JObject();
            var baselines = new Dictionary<string, List<LintHit>>();
            foreach (JObject job in jobs)
            {
                var sentences = job["sentences"].Select(s => (string)s).ToList();
                var key = (string)job["guide"];
                List<LintHit> before;
                if (!baselines.TryGetValue(key, out before))
                {
                    var bare = NewGuide();
                    before = Lint(bare, sentences);
                    Delete(bare);
                    baselines[key] = before;
                }
                output[(string)job["id"]] = Score(job, sentences, before);
            }
            File.WriteAllText(args[2], output.ToString(Formatting.None), new UTF8Encoding(false));
            return 0;
        }

        private static JObject Score(JObject job, List<string> sentences, List<LintHit> before)
        {
            var o = new JObject();
            // As a writer pastes it into the notes box.
            var text = File.ReadAllText((string)job["reply"], Encoding.UTF8).TrimStart('\uFEFF');
            var result = RulesFile.TryReadText(text);
            o["read"] = result != null;
            var notes = result == null ? new List<string>() : result.Notes.ToList();
            var guide = NewGuide();
            var rules = new JArray();
            var after = before;
            if (result != null)
            {
                var style = new StyleEngine(new[] { guide }, _bundled);
                try { RulesFile.LeaveOutKnown(result, style, null); }
                catch (Exception ex) { o["compareError"] = ex.Message; }
                notes = result.Notes.ToList();
                foreach (var c in result.Rules)
                    rules.Add(new JObject { ["where"] = result.Where(c), ["form"] = c.Form, ["avoid"] = c.IsRow ? c.Avoid : null, ["use"] = c.Use, ["text"] = c.Text, ["doubt"] = c.Doubt });
                try
                {
                    int added;
                    // The writer selects every rule that carries no warning. A doubted one waits for their decision.
                    var picked = result.Rules.Where(c => c.Doubt == null).ToList();
                    if (picked.Count > 0) GuideBuilder.AddToGuide(Team.Load(guide, null, "lead@example.com"), picked, out added);
                    after = Lint(guide, sentences);
                }
                catch (Exception ex) { o["addError"] = ex.Message; }
            }
            Delete(guide);
            o["rules"] = rules;
            o["notes"] = new JArray(notes);
            var old = new HashSet<string>(before.Select(Key));
            o["hits"] = new JArray(after.Select(h => new JObject
            {
                ["s"] = h.Index, ["start"] = h.Start, ["len"] = h.Length, ["rule"] = h.RuleId,
                ["use"] = h.Replacement, ["imported"] = !old.Contains(Key(h))
            }));
            o["baseline"] = new JArray(before.Select(h => new JObject { ["s"] = h.Index, ["start"] = h.Start, ["len"] = h.Length, ["use"] = h.Replacement }));
            return o;
        }

        private static string Key(LintHit h) { return h.Index + ":" + h.Start + ":" + h.Length + ":" + h.RuleId + ":" + h.Replacement; }

        private static List<LintHit> Lint(string guide, List<string> sentences)
        {
            return new StyleEngine(new[] { guide }, _bundled).Lint(sentences, new List<int>(), null).ToList();
        }

        /// <summary>A team guide with the starter rules, as a new team has.</summary>
        private static string NewGuide()
        {
            var g = Path.Combine(Path.GetTempPath(), "hs-convert-" + Guid.NewGuid().ToString("N"), "TeamGuide");
            Directory.CreateDirectory(Path.Combine(g, "FlareAI"));
            File.WriteAllText(Path.Combine(g, "TeamGuide.flprj"), "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<CatapultProject />");
            var from = Path.Combine(_bundled, @"Content\Resources\StyleGuide\Company");
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(g, @"Content\Resources\StyleGuide\Company") + f.Substring(from.Length);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(f, to, true);
            }
            File.WriteAllText(Path.Combine(g, @"FlareAI\layer.txt"), "company\n");
            File.WriteAllText(Path.Combine(g, @"FlareAI\owners.txt"), "lead@example.com\n");
            return g;
        }

        private static void Delete(string guide)
        {
            try { Directory.Delete(Path.GetDirectoryName(guide), true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

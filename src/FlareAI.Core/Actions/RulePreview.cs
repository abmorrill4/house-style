using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;

namespace FlareAI.Core.Actions
{
    /// <summary>One issue the rule would find in the open project.</summary>
    public sealed class PreviewIssue
    {
        public string File { get; internal set; }
        public string Line { get; internal set; }
        public string Words { get; internal set; }
    }

    /// <summary>A rule already in the guide that flags the same words.</summary>
    public sealed class PreviewOverlap
    {
        /// <summary>Where it comes from, as the Issues pane names it (Google, Our rules, …).</summary>
        public string Source { get; internal set; }
        public string Rule { get; internal set; }
        /// <summary>True when the new rule would be the one used, false when the other one would, null when both are the team's own.</summary>
        public bool? NewRuleUsed { get; internal set; }
    }

    public sealed class RulePreviewResult
    {
        /// <summary>Only the AI review checks this kind of rule, so there is nothing to count.</summary>
        public bool AiOnly { get; internal set; }
        public bool ProjectOpen { get; internal set; }
        public int Issues { get; internal set; }
        public int TopicsWithIssues { get; internal set; }
        public int TopicsChecked { get; internal set; }
        public List<PreviewIssue> First { get; internal set; } = new List<PreviewIssue>();
        /// <summary>Null when there is no bad example to check.</summary>
        public bool? BadFlagged { get; internal set; }
        /// <summary>Null when there is no good example to check.</summary>
        public bool? GoodClean { get; internal set; }
        public List<PreviewOverlap> Overlaps { get; internal set; } = new List<PreviewOverlap>();
        /// <summary>The pattern ran too long on the project's text or an example: it can't be saved.</summary>
        public bool TooSlow { get; internal set; }

        /// <summary>The preview in the window's words.</summary>
        public string Text
        {
            get
            {
                if (AiOnly) return "This rule is checked only when AI review is on.";
                if (TooSlow) return RuleDraft.SlowPattern;
                var lines = new List<string>();
                if (!ProjectOpen) lines.Add("Open a topic in a project to see what this rule finds.");
                else if (Issues == 0) lines.Add("Finds no issues in " + Plural.Of(TopicsChecked, "topic") + ".");
                else
                {
                    lines.Add("Finds " + Plural.Of(Issues, "issue") + " in " + Plural.Of(TopicsWithIssues, "topic") + ".");
                    foreach (var i in First) lines.Add("    " + i.File + "  " + i.Line);
                }
                if (BadFlagged != null) lines.Add(BadFlagged.Value ? "The bad example is flagged." : "The bad example isn't flagged.");
                if (GoodClean != null) lines.Add(GoodClean.Value ? "The good example isn't flagged." : "The good example is flagged.");
                foreach (var o in Overlaps)
                    lines.Add((o.NewRuleUsed == null ? "Your team already has a rule for these words." : o.Source + " already has a rule for these words." +
                              (o.NewRuleUsed.Value ? " Yours is used instead." : " That rule is used instead of yours.")) + "  " + o.Rule);
                return string.Join(Environment.NewLine, lines.ToArray());
            }
        }
    }

    /// <summary>What a rule would do before it is saved, found by the real linter with the rule added in memory.</summary>
    public static class RulePreview
    {
        private const int Listed = 5;
        private const string LayerName = "preview";

        /// <summary>The condition tags ("Set.Tag") of the project that holds <paramref name="projectPath"/>.</summary>
        public static IList<string> ConditionTags(string projectPath)
        {
            var tags = new List<string>();
            var root = StyleEngine.FlareProjectRoot(projectPath);
            var folder = root == null ? null : Path.Combine(root, @"Project\ConditionTagSets");
            if (folder == null || !Directory.Exists(folder)) return tags;
            foreach (var file in Directory.GetFiles(folder, "*.flcts").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                try
                {
                    foreach (XmlElement t in SafeXml.Load(file).GetElementsByTagName("ConditionTag"))
                        if (t.GetAttribute("Name").Length > 0) tags.Add(Path.GetFileNameWithoutExtension(file) + "." + t.GetAttribute("Name"));
                }
                catch (Exception ex) when (ex is XmlException || ex is IOException || ex is UnauthorizedAccessException) { Diagnostics.Log("condition tags: " + Diagnostics.Path(file), ex); }
            return tags;
        }

        /// <summary>
        /// Runs off the UI thread. Returns null when <paramref name="cancelled"/> turned true.
        /// </summary>
        /// <param name="originalId">The rule being edited, left out of the comparison; null for a new one.</param>
        /// <param name="teamGuide">The guide the rule would be written to, or null.</param>
        /// <param name="variableValue">The open topic's variable values, as lint resolves them.</param>
        /// <param name="projectLayer">The writer's setting for the project's own rules, as lint follows it.</param>
        public static RulePreviewResult Run(StyleEngine style, string projectPath, RuleDraft draft, string originalId, string teamGuide,
                                            Func<string, string> variableValue, Func<bool> cancelled, bool projectLayer = true)
        {
            var d = draft.Normalize();
            var problem = d.Problem(false);
            if (problem != null) throw new ArgumentException(problem);
            var result = new RulePreviewResult { AiOnly = RuleForms.NeedsAi(d.Form) };
            if (result.AiOnly) return result;

            var layer = Candidate(d);
            var alone = new Composition(new List<GuideLayer> { layer });
            // Lint skips a rule that times out without a word, so the pattern is tried here first.
            var pattern = d.Form == RuleForms.Pattern ? RuleDraft.Limited(d.Pattern, RegexLimit.Timeout) : null;
            Func<IEnumerable<string>, bool> tooSlow = texts =>
            {
                if (pattern == null) return false;
                try { foreach (var t in texts) pattern.IsMatch(t); }
                catch (TimeoutException)
                {
                    RuleDraft.MarkSlow(d.Pattern);
                    result.TooSlow = true;
                }
                return result.TooSlow;
            };
            if (tooSlow(new[] { d.Bad, d.Good })) return result;

            var root = StyleEngine.FlareProjectRoot(projectPath);
            result.ProjectOpen = root != null;
            foreach (var path in root == null ? new List<string>() : ActionRunner.ProjectFiles(Path.Combine(root, "Content")))
            {
                if (cancelled != null && cancelled()) return null;
                try
                {
                    var body = BlockSelector.FindBody(SafeXml.Load(path, true));
                    if (body == null) continue;
                    var blocks = body.ChildNodes.Cast<XmlNode>().Where(c => c.NodeType == XmlNodeType.Element).ToList();
                    var lines = TextLines.Of(blocks, variableValue);
                    result.TopicsChecked++;
                    if (tooSlow(lines.Select(l => l.Text))) return result;
                    var hits = alone.Lint(lines.Select(l => l.ToLint()).ToList());
                    if (hits.Count == 0) continue;
                    result.TopicsWithIssues++;
                    result.Issues += hits.Count;
                    foreach (var h in hits.Take(Listed - result.First.Count))
                        result.First.Add(new PreviewIssue { File = Path.GetFileName(path), Words = h.Match, Line = ReviewSession.Shorten(lines[h.Index].Text, 90) });
                }
                catch (Exception ex) when (ex is XmlException || ex is IOException || ex is UnauthorizedAccessException) { Diagnostics.Log("preview: " + Diagnostics.Path(path), ex); }
            }

            if (d.Bad.Length > 0) result.BadFlagged = alone.Lint(new[] { d.Bad }, null).Count > 0;
            if (d.Good.Length > 0) result.GoodClean = alone.Lint(new[] { d.Good }, null).Count == 0;
            if (cancelled != null && cancelled()) return null;
            Overlaps(style, projectLayer ? projectPath : null, d, originalId, teamGuide, layer, alone, result);
            return result;
        }

        /// <summary>The rule as a guide layer, written and read back the way a saved one is.</summary>
        private static GuideLayer Candidate(RuleDraft d)
        {
            var folder = Path.Combine(Path.GetTempPath(), "HouseStyle-preview-" + Guid.NewGuid().ToString("N"));
            try
            {
                GuideLayer.AddRuleTo(Path.Combine(folder, GuideBuilder.ContentTopic), d);
                return GuideLayer.Load(folder, LayerName);
            }
            finally
            {
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Diagnostics.Log("preview folder", ex); }
            }
        }

        private static void Overlaps(StyleEngine style, string projectPath, RuleDraft d, string originalId, string teamGuide,
                                     GuideLayer layer, Composition alone, RulePreviewResult result)
        {
            var probes = d.Form == RuleForms.Pattern ? new List<string>() : d.AvoidList();
            if (d.Bad.Length > 0) probes.Add(d.Bad);
            if (probes.Count == 0) return;
            var existing = style.Compose(projectPath);
            var mine = alone.Lint(probes, null);
            var others = existing.Lint(probes, null, true).Where(h => originalId == null || !string.Equals(h.RuleId, originalId, StringComparison.OrdinalIgnoreCase)).ToList();

            var layers = new List<GuideLayer>(existing.Layers);
            layers.Insert(existing.ProjectRoot == null ? layers.Count : layers.Count - 1, layer);
            if (originalId != null) layer.Overrides.Add(new KeyValuePair<string, string>(originalId, "off"));
            var combined = new Composition(layers).Lint(probes, null);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in mine)
                foreach (var o in others.Where(o => o.Index == m.Index && o.Start < m.Start + m.Length && m.Start < o.Start + o.Length))
                {
                    if (!seen.Add(o.RuleId ?? o.Rule)) continue;
                    var used = combined.FirstOrDefault(h => h.Index == m.Index && h.Start < m.Start + m.Length && m.Start < h.Start + h.Length);
                    var from = existing.Layers.FirstOrDefault(l => l.Name == o.Layer);
                    var own = from != null && from.Path != null && teamGuide != null && SamePath(from.Path, teamGuide);
                    var item = existing.Items.FirstOrDefault(i => i.Id == o.RuleId);
                    result.Overlaps.Add(new PreviewOverlap
                    {
                        Source = style.SourceName(existing, o.Layer, o.RuleId),
                        Rule = item != null ? ReviewSession.Shorten(item.Display, 100) : o.Message,
                        NewRuleUsed = own ? (bool?)null : used != null && used.Layer == LayerName
                    });
                }
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
    }
}

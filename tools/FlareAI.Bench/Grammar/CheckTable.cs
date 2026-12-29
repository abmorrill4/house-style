using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// What each no-AI check did by itself, by rule id: the changes it made, the planted errors they fixed, and those that
    /// did harm or changed what nobody asked. It asks no model. Only totals are printed, so it may run on the validation part.
    /// </summary>
    internal static class CheckTable
    {
        private sealed class Row { public int Made, Fixes, Harmful, Unasked; }

        public static string Text(string repo, List<Passage> passages, ISpelling spelling, Pipeline pipeline)
        {
            var guide = Path.Combine(repo, "styleguide");
            var style = new StyleEngine(new[] { guide }, guide);
            var rows = new SortedDictionary<string, Row>(StringComparer.Ordinal);
            foreach (var p in passages)
            {
                var path = Path.Combine(repo, "corpus", p.Topic.Replace('/', Path.DirectorySeparatorChar));
                XmlElement paragraph;
                pipeline.Topic(p, out paragraph);
                var readable = new StringBuilder();
                var places = new List<int>();   // where each character of the checked text is in the passage's own
                var open = new List<bool>();
                var bounds = new HashSet<int>();
                var plain = 0;
                Action<XmlNode> walk = null;
                walk = n =>
                {
                    foreach (XmlNode c in n.ChildNodes)
                        if (c is XmlCharacterData)
                        {
                            if (c.NodeType == XmlNodeType.Comment) continue;
                            var writable = c is XmlText && !MeaningGuard.InCode((XmlText)c) && !GrammarPass.InLabel(c);
                            bounds.Add(readable.Length);
                            foreach (var ch in c.Value) { readable.Append(ch); places.Add(plain++); open.Add(writable); }
                            bounds.Add(readable.Length);
                        }
                        else if (c.NodeType == XmlNodeType.Element)
                        {
                            if (GrammarCheck.StandsForSomething((XmlElement)c)) { readable.Append('\uFFFC'); places.Add(plain); open.Add(false); }
                            else walk(c);
                        }
                };
                walk(paragraph);
                places.Add(plain);
                var all = readable.ToString();
                var glossary = style.Glossary(path).SelectMany(g => new[] { g.Term, g.Abbr }).Where(t => !string.IsNullOrEmpty(t)).ToList();
                var elsewhere = ProjectVocabulary.ElsewhereThan(path);
                var found = GrammarCheck.Of(all, new GrammarContext
                {
                    Spelling = spelling, Language = "en-US", IsParagraph = GrammarCheck.IsRunningText(paragraph),
                    AsWritten = GrammarCheck.Forms(paragraph.OwnerDocument.DocumentElement.InnerText, glossary),
                    IsName = w => glossary.Contains(w, StringComparer.OrdinalIgnoreCase) || elsewhere != null && elsewhere(w),
                    IsProtected = i => !open[i],
                    IsBoundary = i => i > 0 && i < all.Length && bounds.Contains(i)
                }).Where(f => f.Replacement != null).ToList();
                if (found.Count == 0) continue;

                Func<IEnumerable<GrammarFinding>, string> apply = some => some.OrderByDescending(f => f.Start)
                    .Aggregate(p.Input, (text, f) => text.Substring(0, places[f.Start]) + f.Replacement + text.Substring(places[f.Start + f.Length]));
                // Judged with every check's changes made, since one fix can take two of them.
                var together = ChangeScore.Diff(p.Input, apply(found));
                ChangeScore.Score(p, together);
                foreach (var f in found)
                {
                    var keys = ChangeScore.Diff(p.Input, apply(new[] { f })).Select(c => c.Key).ToList();
                    var classes = together.Where(c => keys.Contains(c.Key)).Select(c => c.Class).ToList();
                    Row row;
                    if (!rows.TryGetValue(f.RuleId, out row)) rows[f.RuleId] = row = new Row();
                    row.Made++;
                    if (classes.Any(c => c != "fix" && c != "optional" && c != "unasked")) row.Harmful++;
                    else if (classes.Contains("unasked")) row.Unasked++;
                    else if (classes.Contains("fix")) row.Fixes++;
                }
            }
            var table = new StringBuilder("No-AI checks by themselves, " + passages.Count + " passages" + Environment.NewLine
                + "  rule                      changes  fixes  harmful  unasked" + Environment.NewLine);
            foreach (var r in rows)
                table.AppendLine(string.Format("  {0,-24}{1,9}{2,7}{3,9}{4,9}", r.Key, r.Value.Made, r.Value.Fixes, r.Value.Harmful, r.Value.Unasked));
            return table.ToString();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;
using FlareAI.Core.Actions;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// Says which one step of the pipeline each missed error and each bad change comes from, from the paragraph's text after
    /// every step. A variant that records no steps (the plugin's own request) is judged from the answer on.
    ///
    ///   missed    no-check      nothing fixed it, and its kind is one a rule can settle with no model
    ///             not-proposed  the model left it as typed
    ///             other-fix     the model changed it into something the passage doesn't accept
    ///             lost-markers, lost-kept, lost-spacing   the model fixed it and that step undid it
    ///             left-out      the guard left the change out
    ///             held          the guard made it a suggestion, so Change All misses it
    ///   bad       checks        a no-AI check made it
    ///             model         the model asked for it
    ///             markers, kept, spacing, guard   that step made it out of something else
    /// </summary>
    internal static class Stages
    {
        public const string Checks = "checks", Alone = "alone", Model = "model", Markers = "markers", Kept = "kept", Read = "spacing", Offered = "guard", ChangeAll = "change-all";
        // The kinds with a test on the letters or the marks alone.
        private static readonly HashSet<string> Mechanical = new HashSet<string> { "a-an", "doubled-word", "misspelling", "spacing", "capital", "end-mark" };

        /// <summary>The paragraph's readable text with some of its runs changed.</summary>
        public static string Text(XmlElement paragraph, RunMap map, IDictionary<string, string> changes)
        {
            var sb = new StringBuilder();
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                    if (c is XmlCharacterData)
                    {
                        if (c.NodeType == XmlNodeType.Comment) continue;
                        var id = map.Ids.FirstOrDefault(i => map.Runs[i] == c);
                        string text;
                        sb.Append(id != null && changes.TryGetValue(id, out text) ? text : c.Value);
                    }
                    else if (c.NodeType == XmlNodeType.Element) walk(c);
            };
            walk(paragraph);
            return sb.ToString();
        }

        public static void Attribute(Outcome o)
        {
            if (o.Error != null) return;
            var p = o.Passage;
            var steps = o.Steps.Select(s =>
            {
                var changes = ChangeScore.Diff(p.Input, s.Value);
                return new { Name = s.Key, Changes = changes, Fixed = ChangeScore.Score(p, changes) };
            }).ToList();

            foreach (var error in p.Errors.Where(e => !e.Optional && !o.FixedCorrections.Contains(e)))
            {
                var at = steps.FindIndex(s => s.Name == Model);
                if (at < 0) at = steps.FindIndex(s => s.Name == Read);
                if (at < 0) continue;
                // A check's fix the model undid is the model's doing, so the walk starts at its answer.
                if (!steps[at].Fixed.Contains(error))
                {
                    var touched = steps[at].Changes.Any(c => c.Class != "fix" && c.Start <= error.Start + error.Length && c.End >= error.Start);
                    o.MissedAt[error] = touched ? "other-fix" : Mechanical.Contains(error.Kind) ? "no-check" : "not-proposed";
                    // A later step can still have made the fix, and then it is a suggestion.
                    if (o.FixedOffered.Contains(error)) o.MissedAt[error] = "held";
                    continue;
                }
                var lost = steps.Skip(at + 1).FirstOrDefault(s => !s.Fixed.Contains(error));
                o.MissedAt[error] = lost == null ? "held" : lost.Name == Offered ? "left-out" : lost.Name == ChangeAll ? "held" : "lost-" + lost.Name;
            }

            foreach (var change in o.Proposed.Concat(o.Offered).Concat(o.Corrections).Where(c => c.Class != "fix" && c.Class != "optional"))
            {
                var first = steps.FirstOrDefault(s => s.Changes.Any(c => c.Key == change.Key));
                change.Stage = first == null ? "guard" : first.Name;
            }
        }
    }
}

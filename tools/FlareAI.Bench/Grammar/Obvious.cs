using System;
using System.Collections.Generic;
using System.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>
    /// The obvious-errors gate (tests/grammar/passages-obvious.jsonl). A case passes when Change All alone puts the text
    /// right and makes no other change.
    /// </summary>
    internal static class Obvious
    {
        private const double Bar = 0.95;

        public static bool Gate(List<Outcome> outcomes, bool listFailures)
        {
            var failed = outcomes.Where(o => !Passes(o)).ToList();
            Console.WriteLine("obvious errors, fixed by Change All: " + (outcomes.Count - failed.Count) + " of " + outcomes.Count);
            foreach (var kind in outcomes.GroupBy(Kind))
                Console.WriteLine("  " + kind.Key.PadRight(16) + kind.Count(Passes) + " of " + kind.Count());
            foreach (var o in listFailures ? failed : new List<Outcome>())
            {
                var missed = o.Passage.Errors.Where(e => !e.Optional && !o.FixedCorrections.Contains(e)).Select(e =>
                {
                    string stage;
                    return o.MissedAt.TryGetValue(e, out stage) ? stage : "missed";
                });
                var bad = o.Corrections.Where(c => c.Class != "fix" && c.Class != "optional").Select(c => "bad " + c.Stage);
                Console.WriteLine("  FAIL " + o.Passage.Id + " " + Kind(o) + " [" + string.Join(", ", missed.Concat(bad).ToArray()) + "] " +
                                  o.Passage.Input + " => " + string.Join(" / ", o.Steps.Select(s => s.Key + ": " + s.Value).Where(v => !v.EndsWith(": " + o.Passage.Input, StringComparison.Ordinal)).ToArray()) + (o.Why.Count == 0 ? "" : " | " + string.Join(" | ", o.Why.ToArray())));
            }
            return outcomes.Count - failed.Count >= Bar * outcomes.Count;
        }

        private static string Kind(Outcome o) { return o.Passage.Errors[0].Kind; }

        // A missing period is offered and never made without asking, because a line with none is often a command or a label.
        private static bool Passes(Outcome o)
        {
            return o.Error == null && o.Passage.Errors.All(e => e.Optional || o.FixedCorrections.Contains(e) || e.Kind == "end-mark" && o.FixedOffered.Contains(e)) &&
                   o.Corrections.All(c => c.Class == "fix" || c.Class == "optional");
        }
    }
}

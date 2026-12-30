using System;
using System.Linq;

namespace FlareAI.TestKit
{
    /// <summary>
    /// How much longer work takes when its input grows: the CPU time at <c>size * factor</c> over the CPU time at
    /// <c>size</c>. A ratio is the same on a fast machine and a slow or busy one, which a limit in seconds is not.
    /// Work that keeps pace with its input gives about <c>factor</c>. Work that compares every part with every other
    /// part gives about <c>factor</c> squared.
    /// </summary>
    public static class Scaling
    {
        /// <param name="prepare">Builds the input of a size and returns the work to time. Building is not timed.</param>
        public static Measured Of(Func<int, Action> prepare, int size, int factor = 4)
        {
            var small = prepare(size);
            small();   // loads the code and fills caches, so neither run pays for them
            // Windows counts a thread's CPU time in steps of about 16 ms, so the smaller input is repeated until it
            // takes long enough to measure, and the larger input is repeated as often.
            var repeats = 1;
            while (CpuTime.Of(() => Repeat(small, repeats)) < Floor && repeats < 1 << 20) repeats *= 2;
            // Work that takes no time at all did nothing, perhaps because its input was refused. That is not keeping pace.
            if (repeats >= 1 << 20) throw new InvalidOperationException("The work at size " + size + " takes no measurable time, so it can't be compared.");
            var large = prepare(size * factor);
            // The larger run is long enough that one measurement is exact to a few percent.
            return new Measured { Small = Best(() => Repeat(small, repeats)), Large = CpuTime.Of(() => Repeat(large, repeats)), Factor = factor, Repeats = repeats };
        }

        private static readonly TimeSpan Floor = TimeSpan.FromMilliseconds(200);

        private static void Repeat(Action work, int times) { for (var i = 0; i < times; i++) work(); }

        // The quicker of two runs: a pause for the garbage collector makes a run slower, never quicker.
        private static TimeSpan Best(Action work)
        {
            return Enumerable.Range(0, 2).Select(i => CpuTime.Of(work)).Min();
        }

        public sealed class Measured
        {
            public TimeSpan Small, Large;
            public int Factor, Repeats;

            public double Ratio { get { return Large.TotalMilliseconds / Math.Max(Small.TotalMilliseconds, 0.001); } }

            /// <summary>
            /// The limit sits halfway, in multiples, between keeping pace (<c>factor</c>) and every part against every
            /// other (<c>factor</c> squared): 8 for a factor of 4. Sorting-like work (about 4.6) passes with room.
            /// </summary>
            public double Limit { get { return Math.Pow(Factor, 1.5); } }

            public bool KeepsPace { get { return Ratio <= Limit; } }

            /// <summary>Well under the limit, for saying that work known to fall behind has been fixed.</summary>
            public bool ClearlyKeepsPace { get { return Ratio <= Limit * 0.75; } }

            public override string ToString()
            {
                return (Small.TotalMilliseconds / Repeats).ToString("0.##") + " ms, then " + (Large.TotalMilliseconds / Repeats).ToString("0.##") + " ms for " + Factor + " times the input ("
                    + Ratio.ToString("0.0") + " times as long, limit " + Limit.ToString("0.0") + ")";
            }
        }
    }
}

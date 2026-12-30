using System;
using System.Diagnostics;
using System.IO;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Bench.Tests
{
    /// <summary>
    /// Fix Grammar replayed from the answers in tests/grammar/replies, with no call made and no spell checker asked. A change
    /// to the pipeline that asks something new fails here until it is recorded (docs/testing/GRAMMAR.md).
    /// </summary>
    public class GrammarReplayTests
    {
        private readonly ITestOutputHelper _output;

        public GrammarReplayTests(ITestOutputHelper output) { _output = output; }

        // Everyday errors: fails under 95% fixed by Change All.
        [Fact]
        public void ObviousErrorsAreFixed() { Replay("--split obvious --check"); }

        // Written after the fixes and only counted, so that nothing is tuned on them. It fails when an answer is missing.
        [Fact]
        public void FreshSentencesRun() { Replay("--split obvious-fresh"); }

        // Real documentation at its own rate of errors, three runs, held to tests/baselines/grammar-natural-floor.json.
        [Fact]
        public void TheNaturalSetKeepsItsFloors() { Replay("--split natural --runs 3 --check"); }

        // The open halves of the large comparison's written sets (docs/testing/GRAMMAR.md, "Large sets"): errors to fix, and
        // correct sentences to leave alone. The sealed halves are never replayed here.
        [Fact]
        public void TheWrittenErrorsKeepTheirFloors() { Replay("--split heldout-obvious-open --check"); }

        [Fact]
        public void TheCorrectSentencesKeepTheirCeilings() { Replay("--split heldout-correct-open --check"); }

        // The checks alone. Every match they gain or lose on the natural and development sets is in checks-snapshot.txt.
        [Fact]
        public void TheChecksMatchTheirSnapshot() { Replay("--checks --check"); }

        // In a process of its own: the bench keeps the readers' verdicts and the console to itself.
        private void Replay(string arguments)
        {
            var built = AppDomain.CurrentDomain.BaseDirectory;
            var repo = built.TrimEnd(Path.DirectorySeparatorChar);
            while (repo != null && !File.Exists(Path.Combine(repo, "FlareAI.sln"))) repo = Path.GetDirectoryName(repo);
            Assert.NotNull(repo);
            var results = Path.Combine(Path.GetTempPath(), "grammar-replay-" + Guid.NewGuid().ToString("N"));
            var start = new ProcessStartInfo(Path.Combine(built, "FlareAI.Bench.exe"),
                "grammar " + arguments + " --repo \"" + repo + "\" --out \"" + results + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            try
            {
                using (var bench = Process.Start(start))
                {
                    var errors = bench.StandardError.ReadToEndAsync();
                    var said = bench.StandardOutput.ReadToEnd();
                    bench.WaitForExit();
                    said += errors.Result;
                    _output.WriteLine(said);
                    Assert.True(bench.ExitCode == 0, said);
                }
            }
            finally
            {
                if (Directory.Exists(results)) Directory.Delete(results, true);
            }
        }
    }
}

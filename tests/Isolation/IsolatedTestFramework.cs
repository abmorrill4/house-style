using System;
using System.IO;
using FlareAI.Core;
using FlareAI.Core.Settings;
using FlareAI.Core.Update;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace FlareAI.TestIsolation
{
    /// <summary>
    /// Shared by every test project (linked in; each adds <c>[assembly: TestFramework("FlareAI.TestIsolation.IsolatedTestFramework", "&lt;its assembly&gt;")]</c>).
    /// Before any test runs, moves every folder of the writer's (AppData, local AppData, Documents) under a temp folder, so
    /// no test can write to the real ones, whatever it forgets to redirect itself.
    /// </summary>
    public sealed class IsolatedTestFramework : XunitTestFramework
    {
        public IsolatedTestFramework(IMessageSink sink) : base(sink)
        {
            var root = Path.Combine(Path.GetTempPath(), "flareai-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(root);
            Environment.SetEnvironmentVariable(Paths.TestProfileVariable, root);   // app domains and child processes too
            Paths.Root = Path.Combine(root, "data");
            DisposalTracker.Add(new Cleanup(root));
            AppDomain.CurrentDomain.ProcessExit += (o, e) => new Cleanup(root).Dispose();   // the runner may not dispose the framework
        }

        private sealed class Cleanup : IDisposable
        {
            private readonly string _root;
            public Cleanup(string root) { _root = root; }
            public void Dispose() { try { Paths.Root = null; Directory.Delete(_root, true); } catch (Exception) { } }
        }
    }

    /// <summary>
    /// Fails when the run's folders are not redirected. It reads only this process's own settings: other test runs and
    /// Flare itself write the real folders at any time, so what is on disk there says nothing about this run.
    /// </summary>
    public class RealDataGuard
    {
        [Fact]
        public void TestRun_DoesNotTouchTheRealDataFolder()
        {
            var profile = Environment.GetEnvironmentVariable(Paths.TestProfileVariable);
            Assert.False(string.IsNullOrEmpty(profile), "the writer's folders are not redirected");
            Assert.True(Paths.IsRedirected, "Paths.Root is not redirected to a temp folder");
            foreach (var folder in new[] { Paths.Root, Paths.DefaultRoot, Paths.DefaultReviews, Paths.Changes, PracticeProject.DefaultFolder, UpdateLayout.Default.Root })
                Assert.StartsWith(Path.GetTempPath(), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase);
        }
    }
}

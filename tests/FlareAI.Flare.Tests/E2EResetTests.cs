using System;
using System.IO;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>The hook's reset for a runner that keeps Flare open across tests.</summary>
    public class E2EResetTests
    {
        /// <summary>Also fails when a field it names is renamed or removed.</summary>
        [Fact]
        public void TheResetForgetsWhatTheLeakCheckNames()
        {
            SelfSaves.Mark(Path.Combine(Path.GetTempPath(), "e2e-reset.htm"));
            Assert.Contains("SelfSaves.Marked", E2EHook.Leftovers());
            E2EHook.ForgetPluginMemory();
            Assert.Empty(E2EHook.Leftovers());
        }
    }
}

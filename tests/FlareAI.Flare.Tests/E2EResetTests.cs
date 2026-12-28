using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>The hook's reset for a runner that keeps Flare open across tests.</summary>
    public class E2EResetTests
    {
        /// <summary>Fails when a field it sets by name is renamed or removed.</summary>
        [Fact]
        public void ResettingThePanesMemoryFindsEveryField()
        {
            E2EHook.ResetPaneMemory();
        }
    }
}

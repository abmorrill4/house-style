using System;
using FlareAI.Core.Actions;
using Xunit;

namespace FlareAI.Integration.Tests
{
    public class WindowsSpellingTests
    {
        [Fact]
        public void TheWindowsSpellCheckerKnowsAWordFromAMisspelling()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            var checker = WindowsSpelling.Instance;
            Assert.True(checker.IsWord("receive", "en-US"));
            Assert.True(checker.IsWord("trail", "en-US"));
            Assert.False(checker.IsWord("recieve", "en-US"));
            Assert.Null(checker.IsWord("receive", "qq-QQ"));
            Assert.Equal("receive", checker.Suggest("recieve", "en-US")[0]);
        }
    }
}

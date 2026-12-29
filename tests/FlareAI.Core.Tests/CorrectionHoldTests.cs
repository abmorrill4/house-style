using System.Collections.Generic;
using FlareAI.Core.Actions;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class CorrectionHoldTests
    {
        private static string Check(string before, string after, string topic = null)
        {
            return Corrections.Check(before, after, "House Style didn't apply this change because it", new CorrectionContext(null, topic, false, WindowsSpelling.Instance, "en-US"));
        }

        [Theory]
        [InlineData("Close all views.The list updates.", "Close all views. The list updates.")]
        [InlineData("Run the status command)", "Run the status command).")]
        [InlineData("Upgrade to version 3.5.0", "Upgrade to version 3.5.0.")]
        [InlineData("Install the third part library.", "Install the third-party library.")]
        [InlineData("Check the first requests latency.", "Check the first-request latency.")]
        [InlineData("Open the queue. Whereas logistics/inventory updates run nightly.", "Open the queue. Logistics/inventory updates run nightly.")]
        [InlineData("Updates show in real time.", "Updates show in real-time.")]
        [InlineData("Open the command-line tool.", "Open the command line tool.")]
        [InlineData("Versions 3 - 6 are affected.", "Versions 3—6 are affected.")]
        [InlineData("Core v1.1, Eg. the first one.", "Core v1.1, E.g. the first one.")]
        [InlineData("Trust those CA's now.", "Trust those CAs now.")]
        public void ASentenceMarkOrAHyphenIsNoChangeToAName(string before, string after)
        {
            Assert.Null(Corrections.Technical(MeaningGuard.SpacedAfterMarks(before, after), after, "x"));
        }

        [Theory]
        [InlineData("Open app.Config in the folder.", "Open app. Config in the folder.", false)]
        [InlineData("Edit settings.json to change it.", "Edit settings. Json to change it.", true)]
        [InlineData("Upgrade to version 3.5.0.", "Upgrade to version 3.6.0.", true)]
        [InlineData("Install the third-party library.", "Install the second-party library.", true)]
        [InlineData("Run apt-get to install it.", "Run apt get to install it.", true)]
        public void ARealChangeToANameIsStillHeld(string before, string after, bool held)
        {
            Assert.Equal(held, Corrections.Technical(MeaningGuard.SpacedAfterMarks(before, after), after, "x") != null);
        }

        [Fact]
        public void BothCopiesOfADoubledWordAreNotRemoved()
        {
            Assert.NotNull(Check("Finish the switch and and confirm the version.", "Finish the switch, confirm the version."));
            Assert.Null(Check("Finish the switch and and confirm the version.", "Finish the switch and confirm the version."));
            // Taken out one at a time, neither copy may be the last one standing.
            List<string> reasons;
            var kept = MeaningGuard.WithoutHeld("Finish the switch and and confirm version.", "Finish the switch confirm the version.", "House Style didn't apply this change because it",
                                                null, out reasons, new CorrectionContext(null, null, false, WindowsSpelling.Instance, "en-US"));
            Assert.Contains("switch and", kept);
        }

        [Fact]
        public void APluralBeforeAnotherWordKeepsItsS()
        {
            Assert.NotNull(Check("The contacts details are hidden.", "The contact details are hidden."));
            // The next word can be in markup, so the run ends right after the plural.
            Assert.NotNull(Check("The packages ", "The package "));
            Assert.Null(Check("Select a files in the list.", "Select a file in the list."));
        }

        [Fact]
        public void AnArticleTakesNoCapitalInsideASentence()
        {
            Assert.NotNull(Check("Post each operation the amount updates.", "Post each operation The amount updates.", "See The Guide"));
            Assert.Null(Check("Post each operation. the amount updates.", "Post each operation. The amount updates."));
        }
    }
}

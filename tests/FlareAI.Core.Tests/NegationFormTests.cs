using FlareAI.Core.Actions;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class NegationFormTests
    {
        [Theory]
        [InlineData("You mustn\u2019t delete it.", "You must delete it.")]
        [InlineData("You mustnt delete it.", "You must delete it.")]
        [InlineData("You shan't delete it.", "You shall delete it.")]
        [InlineData("You shan\u2019t delete it.", "You shall delete it.")]
        [InlineData("You shant delete it.", "You shall delete it.")]
        [InlineData("You shouldn\u2019t delete it.", "You should delete it.")]
        public void ARewordingCantTurnAProhibitionIntoADuty(string before, string after)
        {
            Assert.NotNull(MeaningGuard.Check(before, after));
            Assert.NotNull(MeaningGuard.Check(before, after, false, "x", true));
        }

        [Theory]
        [InlineData("It won't start.", "It will start.")]
        [InlineData("It won\u2019t start.", "It will start.")]
        [InlineData("It wont start.", "It will start.")]
        [InlineData("You can't undo it.", "You can undo it.")]
        [InlineData("You can\u2018t undo it.", "You can undo it.")]
        [InlineData("You cant undo it.", "You can undo it.")]
        [InlineData("You cannot undo it.", "You can undo it.")]
        [InlineData("It ain't ready.", "It is ready.")]
        [InlineData("It aint ready.", "It is ready.")]
        public void ACorrectionCantDropANegative(string before, string after)
        {
            Assert.NotNull(MeaningGuard.Check(before, after, false, "x", true));
        }
    }
}

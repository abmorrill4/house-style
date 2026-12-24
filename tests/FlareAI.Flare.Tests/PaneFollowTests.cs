using FlareAI.Flare.UI;
using Xunit;

namespace FlareAI.Flare.Tests
{
    public class PaneFollowTests
    {
        private const string A = @"C:\p\Content\billpay\faq.htm";
        private const string B = @"C:\p\Content\cards\faq.htm";

        [Fact]
        public void SwitchingTopics_Follows_EvenToTheSameFileName()
        {
            Assert.Equal(PaneStep.Follow, PaneFollow.Decide(true, true, false, false, A, A, B));
        }

        [Fact]
        public void TheTopicThePaneShows_IsRecorded()
        {
            Assert.Equal(PaneStep.InStep, PaneFollow.Decide(true, true, false, false, null, A, A.ToUpperInvariant()));
        }

        [Fact]
        public void AClosedPane_Waits_AndFollowsOnceReopened()
        {
            Assert.Equal(PaneStep.Wait, PaneFollow.Decide(false, true, false, false, A, A, B));
            Assert.Equal(PaneStep.Follow, PaneFollow.Decide(true, true, false, false, A, A, B));   // nothing was recorded while closed
        }

        [Fact]
        public void APanePointedElsewhere_StaysWhileTheWriterHasNotMoved()
        {
            Assert.Equal(PaneStep.Wait, PaneFollow.Decide(true, true, false, false, B, A, B));
        }

        [Fact]
        public void ADialog_PostponesTheFollow()
        {
            Assert.Equal(PaneStep.Wait, PaneFollow.Decide(true, true, false, true, A, A, B));
        }

        [Fact]
        public void ARunningReview_PostponesTheFollow_UntilItFinishes()
        {
            Assert.Equal(PaneStep.Wait, PaneFollow.Decide(true, true, true, false, A, A, B));
            Assert.Equal(PaneStep.Follow, PaneFollow.Decide(true, true, false, false, A, A, B));
        }

        [Fact]
        public void UnderTheProjectTab_TheTopicPanelIsLeftAlone()
        {
            Assert.Equal(PaneStep.Wait, PaneFollow.Decide(true, false, false, false, A, A, B));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(@"C:\p\Content\Resources\Snippets\note.flsnp")]
        [InlineData(@"C:\p\Content\Resources\StyleGuide\words.htm")]
        public void NothingToFollow(string active)
        {
            Assert.Equal(PaneStep.Wait, PaneFollow.Decide(true, true, false, false, A, A, active));
        }
    }
}

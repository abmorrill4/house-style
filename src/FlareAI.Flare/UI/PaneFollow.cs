using System;

namespace FlareAI.Flare.UI
{
    public enum PaneStep
    {
        /// <summary>Leave the pane and the record alone.</summary>
        Wait,
        /// <summary>The pane already shows the active topic: record it.</summary>
        InStep,
        /// <summary>Move the pane to the active topic.</summary>
        Follow
    }

    /// <summary>
    /// Whether the open Issues pane should move to the writer's active topic. <c>followed</c> is the topic the pane was
    /// last moved to, or last seen showing while it was the active one. It isn't recorded while the pane is closed, so a
    /// pane reopened on the topic left behind moves to the one the writer is on now.
    /// </summary>
    public static class PaneFollow
    {
        public static PaneStep Decide(bool paneOpen, bool modalOpen, string followed, string paneTopic, string activeTopic)
        {
            if (!paneOpen || string.IsNullOrEmpty(activeTopic)) return PaneStep.Wait;
            if (Same(activeTopic, paneTopic)) return PaneStep.InStep;
            // The writer hasn't moved since the last follow: the pane was pointed elsewhere on purpose.
            if (Same(activeTopic, followed) || modalOpen) return PaneStep.Wait;
            // Snippet tabs opened by our own fixes don't count, and style-guide topics list the very words they ban.
            if (activeTopic.EndsWith(".flsnp", StringComparison.OrdinalIgnoreCase)) return PaneStep.Wait;
            if (activeTopic.IndexOf(@"\Resources\StyleGuide\", StringComparison.OrdinalIgnoreCase) >= 0) return PaneStep.Wait;
            return PaneStep.Follow;
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }
}

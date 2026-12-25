using System;
using System.IO;
using FlareAI.Core.Style;

namespace FlareAI.Core.Actions
{
    /// <summary>Where a saved rule went.</summary>
    public sealed class RuleSaveResult
    {
        /// <summary>The guide topic written, or null when the rule was sent to the owners instead.</summary>
        public string Topic { get; internal set; }
        /// <summary>The request sent to the owners, or null when the rule was written.</summary>
        public GuideRequest Request { get; internal set; }
        /// <summary>Why the request hasn't reached the requests folder yet, or null.</summary>
        public string Problem { get; internal set; }
    }

    /// <summary>Saves a rule from the Add Rule window: into the team's guide (or the writer's own), or as a request where owners approve changes.</summary>
    public static class RuleSaver
    {
        /// <summary>The topic of the guide <see cref="Add"/> writes to.</summary>
        public static string TopicOf(Team team)
        {
            return Path.Combine(GuideOverrides.StyleFolder(team.WritableGuide()), GuideBuilder.ContentTopic);
        }

        public static RuleSaveResult Add(Team team, RuleDraft draft)
        {
            if (team == null) throw new ArgumentNullException("team");
            if (draft == null) throw new ArgumentNullException("draft");
            var problem = draft.Problem(false);
            if (problem != null) throw new ArgumentException(problem);
            if (RuleChanges.NeedsRequest(team))
            {
                var d = draft.Normalize();
                if (d.Why.Length == 0) throw new ArgumentException("The owners need a reason to decide.");
                var r = GuideRequests.New(team, RequestKinds.AddRule, d.Why);
                r.Candidate = d.ToCandidate();
                r.Rule = r.Candidate.Title;
                string unsent;
                GuideRequests.Send(team, r, out unsent);
                return new RuleSaveResult { Request = r, Problem = unsent };
            }
            GuideOverrides.RefuseUnreachable(team);
            team.EnsureOwner();
            var topic = TopicOf(team);
            GuideLayer.AddRuleTo(topic, draft);
            return new RuleSaveResult { Topic = topic };
        }
    }
}

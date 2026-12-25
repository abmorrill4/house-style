using System;
using System.Linq;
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

        /// <summary>
        /// Saves an edit of the rule in topic <paramref name="file"/>. <paramref name="opened"/> is the rule as
        /// <see cref="GuideLayer.ReadRule"/> gave it when the window opened, and <paramref name="levelShown"/> the level the
        /// window started with. A level the team set with Change Level stays in its own row, never in the rule's. Returns the
        /// topic, or null when someone else changed the rule meanwhile.
        /// </summary>
        /// <param name="load">Loads the guide; it runs while the topic is held, so what is compared is what is written over.</param>
        public static string Update(Team team, Func<GuideLayer> load, string id, string file, string text, RuleDraft opened, RuleDraft changed,
                                    string levelShown, bool overridden)
        {
            var d = changed.Copy();
            // A disabled rule stays disabled: its new level goes into the rule, and the row that disables it is left alone.
            if (overridden && team != null && Disabled(team, id)) overridden = false;
            var levelChanged = d.Level != levelShown;
            if (overridden || !levelChanged) d.Level = opened.Level;
            using (GuideLayer.LockTopic(file))
            {
                var layer = load();
                var written = layer == null ? null : layer.UpdateRule(id, file, text, opened, d);
                if (written != null && overridden && levelChanged) GuideOverrides.Set(team, id, changed.Level, null);
                return written;
            }
        }

        private static bool Disabled(Team team, string id)
        {
            if (string.IsNullOrEmpty(team.GuideRoot)) return false;
            var last = GuideOverrides.Read(team.GuideRoot).LastOrDefault(o => string.Equals(StructureCheck.IdOf(o.RuleId), StructureCheck.IdOf(id), StringComparison.OrdinalIgnoreCase));
            return last != null && last.Setting == "off";
        }

        /// <summary>Delete Rule: loads the guide and removes the rule while the topic is held, so an add alongside isn't lost.</summary>
        public static string Delete(Func<GuideLayer> load, string id, string file, string text)
        {
            using (GuideLayer.LockTopic(file))
            {
                var layer = load();
                return layer == null ? null : layer.DeleteRule(id, file, text);
            }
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

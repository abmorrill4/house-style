using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// Every way into the Add Rule window: the ribbon, Rules, an issue's row menu, selected text, and the review of a
    /// suggested rule. The plugin says once where the guide and the open topic are.
    /// </summary>
    internal static class AddRuleFlow
    {
        /// <summary>The checker over the configured guides; set by the plugin.</summary>
        public static Func<StyleEngine> Style;
        /// <summary>The open topic, or the open project's file when no topic is open; null without either. Set by the plugin.</summary>
        public static Func<string> OpenTopic;
        /// <summary>The open topic's variable lookup, or null; set by the plugin.</summary>
        public static Func<Func<string, string>> Variables;
        /// <summary>The writer's setting for the project's own rules; set by the plugin.</summary>
        public static Func<bool> ProjectLayer;

        private const string Title = "Add Rule";
        /// <summary>The window and its messages when the writer can only ask for the rule.</summary>
        private const string RequestTitle = "Request a Rule";

        /// <summary>Add Rule, starting from <paramref name="start"/>. True when the rule was added or sent.</summary>
        public static bool Add(IWin32Window owner, RuleDraft start = null)
        {
            try
            {
                var team = Team.Current;
                if (team == null || team.GuideRoot == null) { Notify.Info(owner, "No style guide is set up. Choose one in Settings.", Title); return false; }
                var asking = RuleChanges.NeedsRequest(team);
                var notice = !asking ? null : "This goes to the style guide owners (" + team.OwnerNames + "). You see their answer the next time you lint.";
                using (var form = new AddRuleForm(asking ? RequestTitle : Title, asking ? "Send Request" : Title, notice, start ?? new RuleDraft(), RuleForms.All, true,
                                                  RulePreview.ConditionTags(Topic()), Preview(null), d => Save(owner, team, d)))
                    return form.ShowDialog(owner) == DialogResult.OK;
            }
            catch (Exception ex)
            {
                Diagnostics.Log(Title, ex);
                Notify.Failed(owner, "add the rule", ex, Title);
                return false;
            }
        }

        /// <summary>Reviews a suggested rule before it is added: the window's answers replace the suggestion's.</summary>
        public static bool Review(IWin32Window owner, RuleCandidate c)
        {
            using (var form = new AddRuleForm("Review Rule", "Save", null, RuleDraft.FromCandidate(c), RuleForms.All, false,
                                              RulePreview.ConditionTags(Topic()), Preview(null), d =>
                                              {
                                                  var r = d.ToCandidate();
                                                  c.Title = r.Title;
                                                  c.Form = r.Form; c.Avoid = r.Avoid; c.Use = r.Use; c.Severity = r.Severity; c.Why = r.Why; c.Example = r.Example;
                                                  c.Text = r.Text; c.Bad = r.Bad; c.Good = r.Good; c.Topics = r.Topics;
                                                  c.Doubt = null; c.GuideNote = null;   // the words may have changed
                                                  c.Prefer = null; c.Forms.Clear();   // hand-edited: the preferred-form picker no longer applies
                                                  return true;
                                              }))
                return form.ShowDialog(owner) == DialogResult.OK;
        }

        public static string Topic() { return OpenTopic == null ? null : OpenTopic(); }

        /// <summary>The preview of the window; <paramref name="originalId"/> is the rule being edited.</summary>
        public static Func<RuleDraft, Func<bool>, RulePreviewResult> Preview(string originalId)
        {
            var style = Style == null ? null : Style();
            if (style == null) return null;
            var topic = Topic();   // read on the UI thread; the preview runs off it
            var team = Team.Current;
            var guide = team == null || team.IsPersonal ? null : team.GuideRoot;
            var layer = ProjectLayer == null || ProjectLayer();
            var values = Values();
            return (d, cancelled) => RulePreview.Run(style, topic, d, originalId, guide, values, cancelled, layer);
        }

        /// <summary>The variables as lint resolves them: Flare's document answers on its own thread only.</summary>
        private static Func<string, string> Values()
        {
            var lookup = Variables == null ? null : Variables();
            if (lookup == null) return null;
            var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            return name =>
            {
                string value;
                lock (seen)
                    if (seen.TryGetValue(name, out value)) return value;
                ui.Send(_ => value = lookup(name), null);
                lock (seen) seen[name] = value;
                return value;
            };
        }

        private static bool Save(IWin32Window owner, Team team, RuleDraft draft)
        {
            try
            {
                var result = RuleSaver.Add(team, draft);
                if (result.Request != null)
                {
                    Diagnostics.Log("Add Rule: sent " + result.Request.Id);
                    Notify.Info(owner, result.Problem == null ? "Your rule was sent to the style guide owners (" + team.OwnerNames + ")."
                                       : "Your rule is kept and sent later, because " + result.Problem + ".", RequestTitle);
                }
                else
                {
                    var style = Style == null ? null : Style();
                    if (style != null) style.Invalidate();
                    Diagnostics.Log("Add Rule: added to " + result.Topic);
                    Notify.Info(owner, "The rule was added to your style guide." + Team.CommitHint(team.GuideRoot) + " It applies the next time you lint.", Title);
                }
                return true;
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Add Rule: save", ex);
                var asking = RuleChanges.NeedsRequest(team);
                Notify.Failed(owner, asking ? "send your request" : "save the rule", ex, asking ? RequestTitle : Title);
                return false;
            }
        }
    }
}

using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// Keeps <see cref="Team.Status"/> current. Called when a team loads and at each lint: a pull is noticed from the
    /// clone's files straight away, and the server is asked again in the background when the branch has moved or
    /// <see cref="Interval"/> has passed.
    /// </summary>
    public static class GuideUpdates
    {
        public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

        private sealed class State
        {
            public bool Running;
            public DateTime Asked = DateTime.MinValue;
            public string Head;
        }

        private static readonly ConditionalWeakTable<Team, State> States = new ConditionalWeakTable<Team, State>();

        /// <summary>Reads files, so call it off the UI thread. Never throws.</summary>
        public static void Refresh(Team team, Func<string, int, GitResult> git = null, Action<Action> background = null, Func<DateTime> now = null)
        {
            try
            {
                if (team == null || team.IsPersonal || team.GuideRoot == null) return;
                var state = States.GetValue(team, _ => new State());
                var clone = GuideClone.Read(team.GuideRoot);
                var head = clone == null ? null : clone.Head;
                lock (state)
                {
                    var status = team.Status;
                    if (status != null && status.Changed && head != null && !clone.IsBehind(status.ServerHead))
                        team.Status = new GuideStatus { Name = status.Name, Commit = head.Substring(0, 7), ServerHead = status.ServerHead };
                    var time = (now ?? (() => DateTime.UtcNow))();
                    if (state.Running || (head == state.Head && time - state.Asked < Interval)) return;
                    state.Running = true;
                    state.Asked = time;
                    state.Head = head;
                }
                (background ?? (work => ThreadPool.QueueUserWorkItem(_ => work())))(() => Check(team, state, git));
            }
            catch (Exception ex) { Diagnostics.Log("guide status", ex); }
        }

        private static void Check(Team team, State state, Func<string, int, GitResult> git)
        {
            try
            {
                var status = GuideUpdateCheck.Run(team.GuideRoot, git);
                lock (state)
                {
                    var before = team.Status == null ? null : team.Status.ToString();
                    team.Status = status;
                    if (status != null && status.ToString() != before) Diagnostics.Log(status.ToString());
                }
            }
            catch (Exception ex) { Diagnostics.Log("guide status", ex); }
            finally { lock (state) state.Running = false; }
        }
    }
}

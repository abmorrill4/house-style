using System;
using System.IO;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Actions
{
    /// <summary>A guide server address House Style is willing to contact: an ordinary https address.</summary>
    public static class GuideAddress
    {
        private static readonly Regex Https = new Regex(
            "^https://(?<user>[^/@?#]*@)?(?<host>[A-Za-z0-9](?:[A-Za-z0-9.-]*[A-Za-z0-9])?)(?<port>:[0-9]{1,5})?(?<path>/[A-Za-z0-9._~%+/-]*)\\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// The address to pass to git, or null with why not. A bare user name (Azure DevOps and Bitbucket put one in
        /// their clone addresses) is left out; an address holding a password is refused.
        /// </summary>
        public static string Validate(string url, out GuideCheckProblem problem)
        {
            problem = GuideCheckProblem.None;
            url = url ?? "";
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { problem = GuideCheckProblem.NotHttps; return null; }
            var m = url.Length > 2048 ? null : Https.Match(url);
            if (m == null || !m.Success) { problem = GuideCheckProblem.BadAddress; return null; }
            if (m.Groups["user"].Value.IndexOf(':') >= 0) { problem = GuideCheckProblem.AddressHasPassword; return null; }
            return "https://" + m.Groups["host"].Value + m.Groups["port"].Value + m.Groups["path"].Value;
        }
    }

    /// <summary>What the last check of a guide kept in git found.</summary>
    public sealed class GuideStatus
    {
        public string Name { get; set; }
        /// <summary>The short commit id of the writer's copy, or null when it couldn't be read.</summary>
        public string Commit { get; set; }
        /// <summary>The server has a version of the guide this copy doesn't.</summary>
        public bool Changed { get; set; }
        /// <summary>The server's head commit, when it answered.</summary>
        public string ServerHead { get; set; }
        /// <summary>Why the check couldn't be made, or <see cref="GuideCheckProblem.None"/>.</summary>
        public GuideCheckProblem Problem { get; set; }

        /// <summary>What the writer should know, or null when the copy is current.</summary>
        public string Note
        {
            get
            {
                if (Changed) return "The team style guide " + Name + " has changed. Pull it to get the latest rules.";
                if (Problem == GuideCheckProblem.None) return null;
                return "Couldn't check " + Name + " for updates because " + Reason(Problem);
            }
        }

        private static string Reason(GuideCheckProblem problem)
        {
            switch (problem)
            {
                case GuideCheckProblem.LinkedCheckout: return "the folder is a linked Git checkout. Use an ordinary clone.";
                case GuideCheckProblem.Unreadable: return "House Style couldn't read its Git files.";
                case GuideCheckProblem.NotOnBranch: return "the clone isn't on a branch.";
                case GuideCheckProblem.NoUpstream: return "its branch isn't linked to a branch on a server.";
                case GuideCheckProblem.NotHttps: return "its Git address doesn't start with https.";
                case GuideCheckProblem.AddressHasPassword: return "its Git address contains a password.";
                case GuideCheckProblem.BadAddress: return "its Git address isn't one House Style can use.";
                case GuideCheckProblem.NoGit: return "Git isn't installed on this computer.";
                case GuideCheckProblem.SignIn: return "you aren't signed in to Git. Pull the guide once to sign in.";
                case GuideCheckProblem.Unreachable: return "the Git server couldn't be reached.";
                case GuideCheckProblem.NotFound: return "the server didn't find it, or you don't have access.";
                case GuideCheckProblem.BranchGone: return "its branch is no longer on the server.";
                case GuideCheckProblem.TimedOut: return "the Git server took too long to answer.";
                default: return "Git reported an error.";
            }
        }

        public override string ToString()
        {
            var note = Note;
            return "Style guide " + Name + (Commit == null ? "" : " @ " + Commit) + (note == null ? "" : ". " + note);
        }
    }

    /// <summary>
    /// Whether a guide kept in git has changed on its server. The clone is read as files (<see cref="GuideClone"/>), and
    /// git is only asked for the server's branch head, from outside any repository (<see cref="GitProcess"/>). Nothing
    /// is fetched or written. Uses the network: run it on a background thread.
    /// </summary>
    public static class GuideUpdateCheck
    {
        public const int TimeoutMs = 20000;

        /// <summary>The git arguments for a validated address and ref name.</summary>
        public static string Arguments(string url, string branchRef)
        {
            return "-c protocol.allow=never -c protocol.https.allow=always -c core.askPass= -c http.allowNTLMAuth=false -c http.emptyAuth=false " +
                   "-c credential.allowWindowsAuth=false -c http.lowSpeedLimit=1 -c http.lowSpeedTime=15 ls-remote --exit-code -- \"" + url + "\" \"" + branchRef + "\"";
        }

        /// <summary>Null when the guide isn't kept in git.</summary>
        public static GuideStatus Run(string guideRoot, Func<string, int, GitResult> git = null)
        {
            var clone = GuideClone.Read(guideRoot);
            if (clone == null) return null;
            var status = new GuideStatus
            {
                Name = Path.GetFileName(guideRoot.TrimEnd('\\', '/')),
                Commit = clone.Head == null ? null : clone.Head.Substring(0, 7),
                Problem = clone.Problem
            };
            if (status.Problem != GuideCheckProblem.None) return status;

            GuideCheckProblem problem;
            var url = GuideAddress.Validate(clone.Url, out problem);
            if (url == null) { status.Problem = problem; return status; }

            var result = (git ?? GitProcess.Run)(Arguments(url, clone.Upstream), TimeoutMs);
            var remote = result.Started && !result.TimedOut && result.ExitCode == 0 ? HeadOf(result.Output, clone.Upstream) : null;
            if (remote == null)
            {
                status.Problem = Classify(result);
                Diagnostics.Log("Guide update check failed: " + status.Problem + " (git exit " + result.ExitCode + ")");
                return status;
            }
            status.ServerHead = remote;
            status.Changed = clone.IsBehind(remote);
            return status;
        }

        private static string HeadOf(string output, string branchRef)
        {
            foreach (var line in (output ?? "").Split('\n'))
            {
                var parts = line.Trim().Split('\t');
                if (parts.Length == 2 && parts[1] == branchRef && (parts[0].Length == 40 || parts[0].Length == 64)) return parts[0];
            }
            return null;
        }

        /// <summary>Why a run gave no head. git's own message is read here and never logged.</summary>
        private static GuideCheckProblem Classify(GitResult r)
        {
            if (!r.Started) return GuideCheckProblem.NoGit;
            if (r.TimedOut) return GuideCheckProblem.TimedOut;
            if (r.ExitCode == 0 || r.ExitCode == 2) return GuideCheckProblem.BranchGone;
            var e = (r.Error ?? "").ToLowerInvariant();
            Func<string[], bool> has = words => Array.Exists(words, w => e.Contains(w));
            if (has(new[] { "could not read username", "could not read password", "terminal prompts disabled", "authentication failed",
                            "interactivity has been disabled", "returned error: 401", "returned error: 403" })) return GuideCheckProblem.SignIn;
            if (has(new[] { "repository not found", "returned error: 404", "' not found" })) return GuideCheckProblem.NotFound;
            if (has(new[] { "could not resolve", "failed to connect", "couldn't connect", "unable to access", "timed out" })) return GuideCheckProblem.Unreachable;
            return GuideCheckProblem.GitError;
        }
    }
}

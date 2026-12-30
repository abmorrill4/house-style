using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using FlareAI.Core.Actions;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>The guide folder is shared: its update check reads files and never runs git inside it.</summary>
    public class GuideGitTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "hs-git-" + Guid.NewGuid().ToString("N"));
        private const string A = "1111111111111111111111111111111111111111";
        private const string B = "2222222222222222222222222222222222222222";

        public GuideGitTests() { Directory.CreateDirectory(_root); }

        public void Dispose()
        {
            try
            {
                foreach (var f in Directory.GetFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(_root, true);
            }
            catch (Exception) { }
        }

        private void Put(string relative, string text)
        {
            var path = Path.Combine(_root, relative.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        private static string Config(string url)
        {
            return "[remote \"origin\"]\n\turl = " + url + "\n[branch \"main\"]\n\tremote = origin\n\tmerge = refs/heads/main\n";
        }

        private void Clone(string url = "https://example.com/team/guide.git")
        {
            Put(".git/HEAD", "ref: refs/heads/main\n");
            Put(".git/refs/heads/main", A + "\n");
            Put(".git/config", Config(url));
        }

        private static Func<string, int, GitResult> Answer(int exit, string output = "", string error = "")
        {
            return (args, timeout) => new GitResult { Started = true, ExitCode = exit, Output = output, Error = error };
        }

        private static Func<string, int, GitResult> Never
        {
            get { return (args, timeout) => { throw new InvalidOperationException("git must not run"); }; }
        }

        [Fact]
        public void LooseRefsAreRead()
        {
            Clone();
            var c = GuideClone.Read(_root);
            Assert.Equal(GuideCheckProblem.None, c.Problem);
            Assert.Equal(A, c.Head);
            Assert.Equal("refs/heads/main", c.Upstream);
            Assert.Equal("https://example.com/team/guide.git", c.Url);
        }

        [Fact]
        public void PackedRefsAreRead_FromASubfolderOfTheClone()
        {
            Clone();
            File.Delete(Path.Combine(_root, @".git\refs\heads\main"));
            Put(".git/packed-refs", "# pack-refs with: peeled\n" + B + " refs/heads/other\n" + A + " refs/heads/main\r\n^" + B + "\n");
            var sub = Path.Combine(_root, "guide");
            Directory.CreateDirectory(sub);
            Assert.Equal(A, GuideClone.Read(sub).Head);
        }

        [Fact]
        public void OnlyTheThreeValuesAreRead_IncludesAndOtherKeysAreIgnored()
        {
            string remote, merge, url;
            GuideClone.ParseConfig(
                "﻿[include]\n  path = \\\\\\\\host\\\\share\\\\x\n[includeIf \"gitdir:**\"]\n  path = ../../evil\n" +
                "  [ Remote \"origin\" ]   \r\n\t URL=\"https://example.com/g.git\"  # comment\n\turl = https://second.example/g.git\n" +
                "[core]\n\tpager = x \\\n[remote \"origin\"] url = https://continued.example/\n" +
                "[url \"https://evil.example/\"]\n\tinsteadOf = https://example.com/\n" +
                "[branch \"main\"]\n remote=origin ; note\n merge =   refs/heads/main   \n[branch \"Main\"]\n remote = other\n",
                "main", out remote, out merge, out url);
            Assert.Equal("origin", remote);
            Assert.Equal("refs/heads/main", merge);
            Assert.Equal("https://example.com/g.git", url);
        }

        [Fact]
        public void ACloneWithNoCommitYet_HasNothingToCheck()
        {
            Put(".git/HEAD", "ref: refs/heads/main\n");
            Put(".git/config", Config("https://example.com/g.git"));
            Assert.Null(GuideUpdateCheck.Run(_root, Never));

            Put(".git/refs/heads/main", "not a commit");
            Assert.Equal(GuideCheckProblem.Unreadable, GuideUpdateCheck.Run(_root, Never).Problem);
        }

        [Fact]
        public void StatesThatCannotBeChecked_SayWhy_AndRunNothing()
        {
            Clone();
            Put(".git/HEAD", A + "\n");
            Assert.Equal(GuideCheckProblem.NotOnBranch, GuideUpdateCheck.Run(_root, Never).Problem);

            Put(".git/HEAD", "ref: refs/heads/../../../outside\n");
            Assert.Equal(GuideCheckProblem.Unreadable, GuideUpdateCheck.Run(_root, Never).Problem);

            Put(".git/HEAD", "ref: refs/heads/main\n");
            Put(".git/config", "[core]\n\tbare = false\n");
            Assert.Equal(GuideCheckProblem.NoUpstream, GuideUpdateCheck.Run(_root, Never).Problem);

            Put(".git/config", Config("https://example.com/g.git") + new string('#', 300 * 1024));
            Assert.Equal(GuideCheckProblem.Unreadable, GuideUpdateCheck.Run(_root, Never).Problem);

            Put(".git/config", Config("https://example.com/g.git"));
            Put(".git/HEAD", "ref: refs/heads/main" + new string(' ', 5000));
            Assert.Equal(GuideCheckProblem.Unreadable, GuideUpdateCheck.Run(_root, Never).Problem);
        }

        [Fact]
        public void AGitFile_IsRefusedAndNotFollowed()
        {
            Put(".git", "gitdir: \\\\host\\share\\repo\n");
            var status = GuideUpdateCheck.Run(_root, Never);
            Assert.Equal(GuideCheckProblem.LinkedCheckout, status.Problem);
            Assert.False(status.Changed);
        }

        [Fact]
        public void AFolderOutsideGit_HasNoStatus()
        {
            Assert.Null(GuideUpdateCheck.Run(Path.Combine(_root, "missing"), Never));
        }

        [Theory]
        [InlineData("git@example.com:team/guide.git", GuideCheckProblem.NotHttps)]
        [InlineData("ssh://example.com/g.git", GuideCheckProblem.NotHttps)]
        [InlineData("http://example.com/g.git", GuideCheckProblem.NotHttps)]
        [InlineData("file:///c:/repo", GuideCheckProblem.NotHttps)]
        [InlineData("ext::cmd /c calc", GuideCheckProblem.NotHttps)]
        [InlineData(@"C:\repos\guide", GuideCheckProblem.NotHttps)]
        [InlineData("//host/share/guide", GuideCheckProblem.NotHttps)]
        [InlineData("../guide", GuideCheckProblem.NotHttps)]
        [InlineData("https://user:secret@example.com/g.git", GuideCheckProblem.AddressHasPassword)]
        [InlineData("https://-oProxy/g.git", GuideCheckProblem.BadAddress)]
        [InlineData("https://example.com/g.git?x=1", GuideCheckProblem.BadAddress)]
        [InlineData("https://exa mple.com/g.git", GuideCheckProblem.BadAddress)]
        [InlineData("https://example.com/g\" --upload-pack=x", GuideCheckProblem.BadAddress)]
        [InlineData("https://a@b@example.com/g.git", GuideCheckProblem.BadAddress)]
        [InlineData("https:///g.git", GuideCheckProblem.BadAddress)]
        public void OtherAddresses_AreRefused(string url, GuideCheckProblem expected)
        {
            GuideCheckProblem problem;
            Assert.Null(GuideAddress.Validate(url, out problem));
            Assert.Equal(expected, problem);
        }

        [Fact]
        public void ABareUserName_IsLeftOutOfTheAddress()
        {
            GuideCheckProblem problem;
            Assert.Equal("https://dev.azure.com/org/p%20q/_git/guide", GuideAddress.Validate("https://org@dev.azure.com/org/p%20q/_git/guide", out problem));
        }

        [Theory]
        [InlineData("refs/heads/main", true)]
        [InlineData("refs/heads/team/style-2", true)]
        [InlineData("refs/tags/v1", false)]
        [InlineData("refs/heads/", false)]
        [InlineData("refs/heads/a..b", false)]
        [InlineData("refs/heads/a b", false)]
        [InlineData("refs/heads/.hidden", false)]
        [InlineData("refs/heads/x.lock", false)]
        [InlineData("refs/heads/a@{1}", false)]
        [InlineData("refs/heads/a\\b", false)]
        [InlineData("refs/heads/a\"b", false)]
        [InlineData("refs/heads/a:b", false)]
        [InlineData("--upload-pack=x", false)]
        public void RefNames(string name, bool ok) { Assert.Equal(ok, GuideClone.IsBranchRef(name)); }

        [Fact]
        public void GitGetsOnlyTheValidatedAddressAndRef()
        {
            Clone("https://someone@example.com/team/guide.git");
            var calls = new List<string>();
            var status = GuideUpdateCheck.Run(_root, (args, timeout) => { calls.Add(args); return new GitResult { Started = true, Output = B + "\trefs/heads/main\n" }; });
            Assert.True(status.Changed);
            Assert.Equal("The team style guide " + Path.GetFileName(_root) + " has changed. Pull it to get the latest rules.", status.Note);
            Assert.Equal("-c protocol.allow=never -c protocol.https.allow=always -c core.askPass= -c http.allowNTLMAuth=false -c http.emptyAuth=false " +
                         "-c credential.allowWindowsAuth=false -c http.lowSpeedLimit=1 -c http.lowSpeedTime=15 ls-remote --exit-code -- \"https://example.com/team/guide.git\" \"refs/heads/main\"", Assert.Single(calls));

            var folder = Path.Combine(_root, "empty");
            var psi = GitProcess.StartInfo("git.exe", calls[0], folder);
            Assert.Equal(folder, psi.WorkingDirectory);
            Assert.Equal(Path.Combine(folder, "none"), psi.EnvironmentVariables["GIT_DIR"]);
            Assert.Equal("never", psi.EnvironmentVariables["GCM_INTERACTIVE"]);
            Assert.Equal("0", psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"]);
        }

        [Fact]
        public void TheSameHead_IsCurrent()
        {
            Clone();
            var status = GuideUpdateCheck.Run(_root, Answer(0, A + "\trefs/heads/main\n"));
            Assert.False(status.Changed);
            Assert.Null(status.Note);
        }

        [Theory]
        [InlineData(128, "fatal: could not read Username for 'https://example.com': terminal prompts disabled", GuideCheckProblem.SignIn)]
        [InlineData(128, "fatal: Cannot prompt because user interactivity has been disabled.", GuideCheckProblem.SignIn)]
        [InlineData(128, "fatal: unable to access 'https://example.com/': Could not resolve host: example.com", GuideCheckProblem.Unreachable)]
        [InlineData(128, "remote: Repository not found.", GuideCheckProblem.NotFound)]
        [InlineData(2, "", GuideCheckProblem.BranchGone)]
        [InlineData(1, "something else", GuideCheckProblem.GitError)]
        public void AFailedCheck_SaysWhy(int exit, string error, GuideCheckProblem expected)
        {
            Clone();
            var status = GuideUpdateCheck.Run(_root, Answer(exit, "", error));
            Assert.Equal(expected, status.Problem);
            Assert.False(status.Changed);
            Assert.StartsWith("Couldn't check " + Path.GetFileName(_root) + " for updates because ", status.Note);
        }

        [Fact]
        public void TimeoutAndMissingGit_SayWhy()
        {
            Clone();
            Assert.Equal(GuideCheckProblem.TimedOut, GuideUpdateCheck.Run(_root, (a, t) => new GitResult { Started = true, TimedOut = true }).Problem);
            Assert.Equal(GuideCheckProblem.NoGit, GuideUpdateCheck.Run(_root, (a, t) => new GitResult()).Problem);
        }

        /// <summary>git run by the test itself, to build repositories.</summary>
        private string Git(string args)
        {
            var exe = GitProcess.Find();
            var psi = new ProcessStartInfo(exe, "-C \"" + _root + "\" -c user.email=t@example.com -c user.name=t " + args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                p.ErrorDataReceived += (s, e) => { };
                p.BeginErrorReadLine();
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(30000);
                return output.Trim();
            }
        }

        private bool Changed(string serverHead)
        {
            return GuideUpdateCheck.Run(_root, Answer(0, serverHead + "\trefs/heads/main\n")).Changed;
        }

        private void Commits(params string[] names)
        {
            foreach (var n in names) Git("commit -q --allow-empty -m " + n);
        }

        private void Follow()
        {
            Put(".git/config", File.ReadAllText(Path.Combine(_root, @".git\config")) + "\n" + Config("https://example.com/g.git"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACloneAheadOfTheServer_IsNotBehind(bool packed)
        {
            Assert.NotNull(GitProcess.Find());   // these tests need git
            Git("init -q -b main");
            Commits("one");
            var server = Git("rev-parse HEAD");
            Git("update-ref refs/remotes/origin/main " + server);
            Commits("two", "three");
            Follow();
            if (packed)
            {
                Git("gc -q");
                Assert.False(File.Exists(Path.Combine(_root, ".git", "objects", server.Substring(0, 2), server.Substring(2))));
            }
            Assert.False(Changed(server));
            Assert.True(Changed(B));   // a commit this clone doesn't have
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACommitFetchedButNotPulled_IsBehindUntilPulled(bool packed)
        {
            Assert.NotNull(GitProcess.Find());   // these tests need git
            Git("init -q -b main");
            Commits("one");
            var server = Git("commit-tree HEAD^{tree} -p HEAD -m server");
            Git("update-ref refs/remotes/origin/main " + server);
            Follow();
            if (packed) Git("gc -q");
            Assert.True(Changed(server));
            Git("merge -q --ff-only " + server);
            Assert.False(Changed(server));
        }

        [Fact]
        public void ALintNoticesAPull_AndAsksTheServerAgainOnlyWhenDue()
        {
            Clone();
            var team = Team.Load(_root, null, "pat@example.com");
            var asked = 0;
            var now = new DateTime(2026, 1, 1);
            Func<string, int, GitResult> git = (a, t) => { asked++; return new GitResult { Started = true, Output = B + "\trefs/heads/main\n" }; };
            Action lint = () => GuideUpdates.Refresh(team, git, work => work(), () => now);

            lint();
            Assert.True(team.Status.Changed);
            lint();
            Assert.Equal(1, asked);
            now += GuideUpdates.Interval;
            lint();
            Assert.Equal(2, asked);

            // Pulled: the next lint clears the notice without waiting for the interval.
            Put(".git/refs/heads/main", B + "\n");
            lint();
            Assert.False(team.Status.Changed);
            Assert.Null(team.Status.Note);
        }

        [Fact]
        public void TheGitEmailIsAskedForOnce()
        {
            var asked = 0;
            Team.WriterGit = (a, t) => { asked++; return new GitResult { Started = true, Output = "pat@example.com\n" }; };
            try
            {
                Assert.Equal("pat@example.com", Team.Load(null, null).Writer);
                Assert.Equal("pat@example.com", Team.Load(null, null).Writer);
                Assert.Equal(1, asked);
            }
            finally { Team.WriterGit = null; }
        }

        private static TcpListener Listen()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            return l;
        }

        /// <summary>A real check uses none of the clone's own git settings and contacts only the address it names.</summary>
        [Fact]
        public void ARealCheck_AppliesNoSettingFromTheGuide()
        {
            Assert.NotNull(GitProcess.Find());   // these tests need git
            var remote = Listen();
            var elsewhere = Listen();
            var contacted = 0;
            AsyncCallback accept = null;
            accept = ar =>
            {
                try
                {
                    var client = remote.EndAcceptTcpClient(ar);
                    Interlocked.Increment(ref contacted);   // counted before the hang-up: git can exit as soon as it sees it
                    client.Close();   // hang up: the check reports it can't reach the server
                    remote.BeginAcceptTcpClient(accept, null);
                }
                catch (Exception) { }
            };
            remote.BeginAcceptTcpClient(accept, null);
            try
            {
                var url = "https://127.0.0.1:" + ((IPEndPoint)remote.LocalEndpoint).Port + "/guide.git";
                var other = "http://127.0.0.1:" + ((IPEndPoint)elsewhere.LocalEndpoint).Port + "/";
                var marker = Path.Combine(_root, "ran.txt").Replace('\\', '/');
                var run = "\"cmd //c echo x > '" + marker + "'\"";
                Git("init -q -b main");
                Commits("one");
                var config = "[core]\n\tfsmonitor = " + run + "\n\tsshCommand = " + run + "\n" +
                             "[credential]\n\thelper = " + run.Insert(1, "!") + "\n" +
                             "[http]\n\tproxy = " + other + "\n" +
                             "[url \"" + other + "\"]\n\tinsteadOf = https://127.0.0.1\n" + Config(url);
                Put(".git/config", File.ReadAllText(Path.Combine(_root, @".git\config")) + config);

                var status = GuideUpdateCheck.Run(_root);

                Assert.Equal(GuideCheckProblem.Unreachable, status.Problem);
                Assert.False(File.Exists(marker));
                Assert.True(contacted > 0);
                Assert.False(elsewhere.Pending());
            }
            finally
            {
                remote.Stop();
                elsewhere.Stop();
            }
        }
    }
}

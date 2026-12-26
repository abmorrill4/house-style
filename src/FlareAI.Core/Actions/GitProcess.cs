using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace FlareAI.Core.Actions
{
    /// <summary>What one git run gave back. <see cref="Started"/> is false when git isn't installed.</summary>
    public sealed class GitResult
    {
        public bool Started { get; set; }
        public bool TimedOut { get; set; }
        public int ExitCode { get; set; }
        public string Output { get; set; }
        public string Error { get; set; }
    }

    /// <summary>
    /// The only way House Style starts git. It always runs in a new, empty folder that belongs to no repository, so the
    /// only git settings that apply are the writer's own (global and system). There is deliberately no way to pass a
    /// working folder: House Style never runs git inside a guide folder.
    /// </summary>
    public static class GitProcess
    {
        /// <summary>The command for <paramref name="args"/>, ready to start in <paramref name="emptyFolder"/>.</summary>
        public static ProcessStartInfo StartInfo(string exe, string args, string emptyFolder)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                WorkingDirectory = emptyFolder
            };
            var env = psi.EnvironmentVariables;
            foreach (var name in new[] { "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_ASKPASS", "SSH_ASKPASS" }) env.Remove(name);
            // No repository at all, even when the temp folder sits inside one (a home folder kept in git).
            env["GIT_DIR"] = Path.Combine(emptyFolder, "none");
            env["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(emptyFolder);
            env["GIT_ALLOW_PROTOCOL"] = "https";
            // A background check never asks for anything: saved sign-ins are used, and no window opens.
            env["GIT_TERMINAL_PROMPT"] = "0";
            env["GCM_INTERACTIVE"] = "never";
            return psi;
        }

        public static GitResult Run(string args, int timeoutMs)
        {
            var result = new GitResult { ExitCode = -1, Output = "", Error = "" };
            string folder = null;
            try
            {
                var exe = Find();
                if (exe == null) return result;
                folder = Path.Combine(Path.GetTempPath(), "housestyle-git-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                using (var p = Process.Start(StartInfo(exe, args, folder)))
                {
                    result.Started = true;
                    var output = ReadInBackground(p.StandardOutput);
                    var error = ReadInBackground(p.StandardError);
                    if (!p.WaitForExit(timeoutMs))
                    {
                        result.TimedOut = true;
                        Stop(p);
                        return result;
                    }
                    result.ExitCode = p.ExitCode;
                    result.Output = output() ?? "";
                    result.Error = error() ?? "";
                }
            }
            catch (Exception ex) { Diagnostics.Log("git", ex); }
            finally
            {
                try { if (folder != null) Directory.Delete(folder, true); } catch (Exception) { }
            }
            return result;
        }

        /// <summary>Stops the git we started and the helpers it started (they hold the connection).</summary>
        private static void Stop(Process p)
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/T /F /PID " + p.Id)
                { UseShellExecute = false, CreateNoWindow = true };
                using (var kill = Process.Start(psi)) kill.WaitForExit(5000);
                if (!p.HasExited) p.Kill();
                p.WaitForExit(2000);
            }
            catch (Exception) { }
        }

        /// <summary>git.exe from an absolute PATH entry: never the current or Flare's own folder, where anyone could drop one.</summary>
        public static string Find()
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    var d = dir.Trim().Trim('"');
                    if (d.Length == 0 || !Path.IsPathRooted(d) || d.StartsWith(@"\\")) continue;
                    var exe = Path.Combine(d, "git.exe");
                    if (File.Exists(exe)) return exe;
                }
                catch (Exception) { }   // a malformed PATH entry
            }
            return null;
        }

        // net40 has no ReadToEndAsync on StreamReader: read on a thread so a full pipe can't stall git.
        private static Func<string> ReadInBackground(StreamReader reader)
        {
            var text = new StringBuilder();
            var thread = new Thread(() =>
            {
                try
                {
                    var buffer = new char[4096];
                    int n;
                    while ((n = reader.Read(buffer, 0, buffer.Length)) > 0)
                        lock (text) if (text.Length < 65536) text.Append(buffer, 0, n);
                }
                catch (Exception) { }
            }) { IsBackground = true };
            thread.Start();
            return () => { thread.Join(5000); lock (text) return text.ToString(); };
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Actions
{
    /// <summary>Why a guide clone can't be checked for updates.</summary>
    public enum GuideCheckProblem
    {
        None, LinkedCheckout, Unreadable, NotOnBranch, NoUpstream, NotHttps, AddressHasPassword, BadAddress,
        NoGit, SignIn, Unreachable, NotFound, BranchGone, TimedOut, GitError
    }

    /// <summary>
    /// The state of a guide folder kept in git, read from its files without running git. The folder is shared, so
    /// everything in it is someone else's: only HEAD, the branch's commit, the upstream and the remote address are read,
    /// nothing those files name is followed outside the clone's own .git folder, and every file has a size limit.
    /// </summary>
    public sealed class GuideClone
    {
        /// <summary>The local branch's commit id.</summary>
        public string Head { get; private set; }
        /// <summary>The branch on the server this one follows ("refs/heads/main").</summary>
        public string Upstream { get; private set; }
        /// <summary>The server's address, as written in the clone (check it with <see cref="GuideAddress"/> before use).</summary>
        public string Url { get; private set; }
        /// <summary>Why the clone can't be checked, or <see cref="GuideCheckProblem.None"/>.</summary>
        public GuideCheckProblem Problem { get; private set; }

        private string _git, _branch, _remote;
        private bool _noCommits;

        private const int SmallFile = 4096;
        private const int ConfigLimit = 256 * 1024;
        private const int PackedRefsLimit = 8 * 1024 * 1024;
        private const long IndexLimit = 512L * 1024 * 1024;

        private static readonly Regex CommitId = new Regex("^(?:[0-9a-f]{40}|[0-9a-f]{64})$");

        /// <summary>
        /// Null when the folder (and every folder above it) isn't a git checkout, or its branch has no commit yet (a new
        /// clone of an empty repository), so there is nothing to compare with the server.
        /// </summary>
        public static GuideClone Read(string guideRoot)
        {
            if (string.IsNullOrEmpty(guideRoot)) return null;
            string git = null;
            try
            {
                for (var d = new DirectoryInfo(guideRoot); d != null && git == null; d = d.Parent)
                {
                    if (!d.Exists) return null;
                    var candidate = Path.Combine(d.FullName, ".git");
                    // A .git file points somewhere else (a worktree or submodule). It is never followed.
                    if (File.Exists(candidate)) return new GuideClone { Problem = GuideCheckProblem.LinkedCheckout };
                    if (Directory.Exists(candidate)) git = candidate;
                }
            }
            catch (Exception ex) { Diagnostics.Log("guide clone", ex); return null; }
            if (git == null) return null;

            var clone = new GuideClone { _git = git };
            try { clone.Problem = clone.ReadState(); }
            catch (Exception ex)
            {
                Diagnostics.Log("guide clone", ex);
                clone.Problem = GuideCheckProblem.Unreadable;
            }
            return clone._noCommits ? null : clone;
        }

        private GuideCheckProblem ReadState()
        {
            if (IsLink(_git)) return GuideCheckProblem.LinkedCheckout;
            var head = (ReadText("HEAD", SmallFile) ?? "").Trim();
            if (CommitId.IsMatch(head)) { Head = head; return GuideCheckProblem.NotOnBranch; }
            if (!head.StartsWith("ref:", StringComparison.Ordinal)) return GuideCheckProblem.Unreadable;
            var branchRef = head.Substring(4).Trim();
            if (!IsBranchRef(branchRef)) return GuideCheckProblem.Unreadable;

            Head = ReadRef(branchRef);
            if (Head == null)
            {
                _noCommits = !HasRef(branchRef);
                return GuideCheckProblem.Unreadable;
            }

            var config = ReadText("config", ConfigLimit);
            if (config == null) return GuideCheckProblem.Unreadable;
            string remote, merge, url;
            ParseConfig(config, branchRef.Substring("refs/heads/".Length), out remote, out merge, out url);
            if (string.IsNullOrEmpty(remote) || remote == "." || string.IsNullOrEmpty(merge) || !IsBranchRef(merge))
                return GuideCheckProblem.NoUpstream;
            if (string.IsNullOrEmpty(url)) return GuideCheckProblem.NoUpstream;
            Upstream = merge;
            _branch = branchRef;
            _remote = remote;
            Url = url;
            return GuideCheckProblem.None;
        }

        private string ReadRef(string name)
        {
            var loose = ReadText(name.Replace('/', Path.DirectorySeparatorChar), SmallFile);
            if (loose != null)
            {
                var id = loose.Trim();
                return CommitId.IsMatch(id) ? id : null;
            }
            var packed = ReadText("packed-refs", PackedRefsLimit);
            if (packed == null) return null;
            foreach (var raw in packed.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == '^') continue;
                var space = line.IndexOf(' ');
                if (space < 0 || !string.Equals(line.Substring(space + 1).Trim(), name, StringComparison.Ordinal)) continue;
                var id = line.Substring(0, space);
                return CommitId.IsMatch(id) ? id : null;
            }
            return null;
        }

        private bool HasRef(string name)
        {
            if (ReadText(name.Replace('/', Path.DirectorySeparatorChar), SmallFile) != null) return true;
            var packed = ReadText("packed-refs", PackedRefsLimit);
            return packed != null && packed.Split('\n').Any(l => l.TrimEnd().EndsWith(" " + name, StringComparison.Ordinal));
        }

        /// <summary>A branch ref that passes git's rules for ref names (and can be a Windows file name).</summary>
        public static bool IsBranchRef(string name)
        {
            const string prefix = "refs/heads/";
            if (string.IsNullOrEmpty(name) || name.Length > 250 || !name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length) return false;
            if (name.EndsWith("/", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal) ||
                name.Contains("..") || name.Contains("//") || name.Contains("@{")) return false;
            foreach (var c in name)
                if (c <= ' ' || c == 127 || "~^:?*[\\\"<>|".IndexOf(c) >= 0) return false;
            foreach (var part in name.Split('/'))
                if (part.StartsWith(".", StringComparison.Ordinal) || part.EndsWith(".", StringComparison.Ordinal) ||
                    part.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private static readonly Regex Section = new Regex("^\\[\\s*([A-Za-z0-9.-]+)(?:\\s+\"((?:[^\"\\\\]|\\\\.)*)\")?\\s*\\](.*)$");

        /// <summary>
        /// Reads three values and nothing else: the branch's remote and merge ref, and that remote's address. Includes
        /// and every other setting are ignored.
        /// </summary>
        public static void ParseConfig(string text, string branch, out string remote, out string merge, out string url)
        {
            remote = merge = url = null;
            var urls = new Dictionary<string, string>(StringComparer.Ordinal);
            string section = null, sub = null;
            var continued = false;
            foreach (var raw in (text ?? "").TrimStart('﻿').Split('\n'))
            {
                var line = raw.Trim();
                var skip = continued;
                var slashes = 0;
                while (slashes < line.Length && line[line.Length - 1 - slashes] == '\\') slashes++;
                continued = slashes % 2 == 1;
                if (skip || line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                if (line[0] == '[')
                {
                    var m = Section.Match(line);
                    if (!m.Success) { section = sub = null; continue; }
                    section = m.Groups[1].Value.ToLowerInvariant();
                    sub = m.Groups[2].Success ? Regex.Replace(m.Groups[2].Value, "\\\\(.)", "$1") : null;
                    line = m.Groups[3].Value.Trim();
                }
                if (sub == null || (section != "remote" && section != "branch")) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0 || continued) continue;
                var key = line.Substring(0, eq).Trim().ToLowerInvariant();
                var value = Value(line.Substring(eq + 1));
                if (value == null) continue;
                if (section == "remote" && key == "url" && !urls.ContainsKey(sub)) urls[sub] = value;
                else if (section == "branch" && sub == branch && key == "remote") remote = value;
                else if (section == "branch" && sub == branch && key == "merge" && merge == null) merge = value;
            }
            if (remote != null) urls.TryGetValue(remote, out url);
        }

        /// <summary>A plain or wholly quoted value. Anything with escapes or stray quotes is refused (null).</summary>
        private static string Value(string raw)
        {
            var v = raw.Trim();
            if (v.StartsWith("\"", StringComparison.Ordinal))
            {
                var end = v.IndexOf('"', 1);
                if (end < 0) return null;
                var rest = v.Substring(end + 1).Trim();
                if (rest.Length > 0 && rest[0] != '#' && rest[0] != ';') return null;
                v = v.Substring(1, end - 1);
            }
            else
            {
                var comment = v.IndexOfAny(new[] { '#', ';' });
                if (comment >= 0) v = v.Substring(0, comment).Trim();
                if (v.IndexOf('"') >= 0) return null;
            }
            return v.IndexOf('\\') >= 0 || v.Length > 2048 ? null : v;
        }

        /// <summary>
        /// True when the server's head commit isn't part of the writer's branch: the clone doesn't have it, or it was
        /// fetched and the branch has never had it. A clone that is ahead of the server isn't behind.
        /// </summary>
        public bool IsBehind(string serverHead)
        {
            if (serverHead == null || Head == null || !CommitId.IsMatch(serverHead) || serverHead == Head) return false;
            try
            {
                if (!Has(serverHead)) return true;
                var tracking = "refs/remotes/" + _remote + _branch.Substring("refs/heads".Length);
                if (!IsBranchRef("refs/heads/" + _remote) || ReadRef(tracking) != serverHead) return false;
                var log = ReadText(Path.Combine("logs", _branch.Replace('/', Path.DirectorySeparatorChar)), PackedRefsLimit);
                if (log == null) return false;
                foreach (var line in log.Split('\n'))
                {
                    var ids = line.Split(new[] { ' ' }, 3);
                    if (ids.Length > 1 && (ids[0] == serverHead || ids[1] == serverHead)) return false;
                }
                return !LooseHistoryReaches(serverHead);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("guide clone history", ex);
                return false;
            }
        }

        /// <summary>True when the clone holds the commit, loose or in one of its own packs.</summary>
        private bool Has(string commit)
        {
            var objects = Path.Combine(_git, "objects");
            if (!Directory.Exists(objects) || IsLink(objects)) return false;
            var folder = Path.Combine(objects, commit.Substring(0, 2));
            if (Directory.Exists(folder) && !IsLink(folder) && File.Exists(Path.Combine(folder, commit.Substring(2)))) return true;
            var packs = Path.Combine(objects, "pack");
            if (!Directory.Exists(packs) || IsLink(packs)) return false;
            var id = new byte[commit.Length / 2];
            for (var i = 0; i < id.Length; i++) id[i] = Convert.ToByte(commit.Substring(i * 2, 2), 16);
            var seen = 0;
            foreach (var index in Directory.GetFiles(packs, "pack-*.idx"))
            {
                if (++seen > 500) break;
                try { if (!IsLink(index) && IndexHas(index, id)) return true; }
                catch (Exception ex) { Diagnostics.Log("guide clone pack", ex); }
            }
            return false;
        }

        /// <summary>
        /// Looks an id up in a version 2 pack index: an 8 byte header, 256 running counts by first byte, then the ids in
        /// order. Only the parts needed are read.
        /// </summary>
        private static bool IndexHas(string path, byte[] id)
        {
            const int header = 8, fanout = 256 * 4;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length < header + fanout || stream.Length > IndexLimit) return false;
                var head = ReadAt(stream, 0, header + fanout);
                if (head[0] != 0xff || head[1] != (byte)'t' || head[2] != (byte)'O' || head[3] != (byte)'c' || BigEndian(head, 4) != 2) return false;
                long low = id[0] == 0 ? 0 : BigEndian(head, header + (id[0] - 1) * 4);
                long high = BigEndian(head, header + id[0] * 4);
                long count = BigEndian(head, header + 255 * 4);
                if (low > high || high > count || header + fanout + count * id.Length > stream.Length) return false;
                while (low < high)
                {
                    var middle = low + (high - low) / 2;
                    var other = ReadAt(stream, header + fanout + middle * id.Length, id.Length);
                    var order = 0;
                    for (var i = 0; i < id.Length && order == 0; i++) order = id[i].CompareTo(other[i]);
                    if (order == 0) return true;
                    if (order < 0) high = middle; else low = middle + 1;
                }
                return false;
            }
        }

        private static byte[] ReadAt(Stream stream, long offset, int length)
        {
            var data = new byte[length];
            stream.Position = offset;
            var read = 0;
            int n;
            while (read < length && (n = stream.Read(data, read, length - read)) > 0) read += n;
            if (read < length) throw new IOException("A pack index in the guide's .git folder is cut short.");
            return data;
        }

        private static uint BigEndian(byte[] b, int i) { return (uint)b[i] << 24 | (uint)b[i + 1] << 16 | (uint)b[i + 2] << 8 | b[i + 3]; }

        /// <summary>
        /// True when loose commits lead from the branch back to <paramref name="commit"/> (a merge or rebase made here and
        /// not yet pushed). Anything it can't show is false.
        /// </summary>
        private bool LooseHistoryReaches(string commit)
        {
            var queue = new Queue<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            queue.Enqueue(Head);
            while (queue.Count > 0 && seen.Count < 500)
            {
                var id = queue.Dequeue();
                if (id == commit) return true;
                if (!seen.Add(id)) continue;
                try { foreach (var parent in Parents(id)) queue.Enqueue(parent); }
                catch (Exception ex) { Diagnostics.Log("guide clone history", ex); }
            }
            return false;
        }

        private IList<string> Parents(string id)
        {
            var parents = new List<string>();
            var data = ReadBytes(Path.Combine("objects", Path.Combine(id.Substring(0, 2), id.Substring(2))), 64 * 1024);
            if (data == null || data.Length < 3) return parents;
            var buffer = new byte[16 * 1024];
            var length = 0;
            // A git object is zlib: two header bytes, then deflate.
            using (var z = new DeflateStream(new MemoryStream(data, 2, data.Length - 2), CompressionMode.Decompress))
            {
                int n;
                while (length < buffer.Length && (n = z.Read(buffer, length, buffer.Length - length)) > 0) length += n;
            }
            var text = Encoding.UTF8.GetString(buffer, 0, length);
            var nul = text.IndexOf('\0');
            if (nul < 0 || !text.StartsWith("commit ", StringComparison.Ordinal)) return parents;
            foreach (var line in text.Substring(nul + 1).Split('\n'))
            {
                if (line.Length == 0) break;   // the message follows
                if (!line.StartsWith("parent ", StringComparison.Ordinal)) continue;
                var parent = line.Substring(7).Trim();
                if (CommitId.IsMatch(parent)) parents.Add(parent);
            }
            return parents;
        }

        private string ReadText(string relative, int limit)
        {
            var data = ReadBytes(relative, limit);
            return data == null ? null : Encoding.UTF8.GetString(data).TrimStart('﻿');
        }

        /// <summary>A file inside .git, or null when there is none. Throws for a link or a file over the limit.</summary>
        private byte[] ReadBytes(string relative, int limit)
        {
            var path = _git;
            foreach (var part in relative.Split(Path.DirectorySeparatorChar))
            {
                path = Path.Combine(path, part);
                if (!File.Exists(path) && !Directory.Exists(path)) return null;
                if (IsLink(path)) throw new IOException("A file in the guide's .git folder is a link.");
            }
            if (!File.Exists(path)) return null;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length > limit) throw new IOException("A file in the guide's .git folder is too large.");
                var data = new byte[(int)stream.Length];
                var read = 0;
                int n;
                while (read < data.Length && (n = stream.Read(data, read, data.Length - read)) > 0) read += n;
                return data;
            }
        }

        private static bool IsLink(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
    }
}

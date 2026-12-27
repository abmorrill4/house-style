using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Editing
{
    public enum FileChangeKind { Changed, Created, Deleted }

    /// <summary>One file of a <see cref="ProjectChange"/>.</summary>
    public sealed class ProjectFileChange
    {
        public string Path { get; internal set; }
        public FileChangeKind Kind { get; internal set; }
        internal byte[] Before, After;   // null where the file doesn't exist
    }

    /// <summary>A change that wasn't made or undone, with the files that stopped it. The message is for the writer.</summary>
    public sealed class ProjectChangeException : InvalidOperationException
    {
        public ProjectChangeException(string message, IList<string> files) : base(message) { Files = files; }
        public IList<string> Files { get; private set; }
    }

    /// <summary>
    /// Several project files changed as one step: every file is checked first, each is written through a temporary file, and
    /// if one fails the others are put back. Copies from before and after are kept on this computer, so
    /// <see cref="Undo"/> works after Flare restarts. Only the latest change of each project is kept.
    /// </summary>
    public sealed class ProjectChange
    {
        public const string ReadOnly = "These files are read-only. Check them out or clear the read-only setting, and then try again.";
        public const string Stale = "These files changed while House Style was working, so nothing was changed. Try again.";
        public const string NameTaken = "These files already exist, so nothing was changed.";
        public const string Failed = "House Style couldn't write these files, so nothing was changed.";
        public const string HalfDone = "House Style couldn't write these files and couldn't put them all back. Select Undo to restore them.";
        public const string Edited = "These files have changed since, so nothing was undone.";
        public const string Locked = "House Style couldn't open these files. Close the programs that are using them, and then try again.";
        public const string Unfinished = "House Style didn't finish an earlier change to this project. Undo that change first.";

        private readonly ProjectFolder _folder;
        private readonly List<ProjectFileChange> _files = new List<ProjectFileChange>();
        private readonly List<string> _folders = new List<string>();   // made by this change
        private string _id;

        public ProjectChange(ProjectFolder folder, string title)
        {
            _folder = folder;
            Title = title;
        }

        /// <summary>True for a change from <see cref="Last"/> that stopped part way.</summary>
        public bool Interrupted { get; private set; }

        /// <summary>What the change was, for the report.</summary>
        public string Title { get; private set; }
        public IList<ProjectFileChange> Files { get { return _files.AsReadOnly(); } }

        public void Create(string path, byte[] content) { Add(path, FileChangeKind.Created, null, content); }

        /// <summary><paramref name="before"/> is what the caller read, so a file edited since is not overwritten.</summary>
        public void Modify(string path, byte[] before, byte[] after)
        {
            if (!before.SequenceEqual(after)) Add(path, FileChangeKind.Changed, before, after);
        }

        public void Delete(string path, byte[] before) { Add(path, FileChangeKind.Deleted, before, null); }

        private void Add(string path, FileChangeKind kind, byte[] before, byte[] after)
        {
            if (_id != null) throw new InvalidOperationException("The change has been made.");
            var full = _folder.Require(path);
            if (_files.Any(f => string.Equals(f.Path, full, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("A file is in the change twice.");
            _files.Add(new ProjectFileChange { Path = full, Kind = kind, Before = before, After = after });
        }

        /// <summary>Writes every file, or none.</summary>
        public void Apply()
        {
            if (_id != null) throw new InvalidOperationException("The change has been made.");
            if (_files.Count == 0) return;
            foreach (var f in _files) _folder.Require(f.Path);
            Settle();
            RequireReadable(_files);
            Refuse(_files.Where(f => f.Before != null && IsReadOnly(f.Path)), ReadOnly);
            Refuse(_files.Where(f => f.Before == null && (File.Exists(f.Path) || Directory.Exists(f.Path))), NameTaken);
            Refuse(_files.Where(f => f.Before != null && !Holds(f.Path, f.Before)), Stale);

            var store = Store(_folder);
            var pending = System.IO.Path.Combine(store, "pending");
            _id = Guid.NewGuid().ToString("N");
            var done = new List<ProjectFileChange>();
            ProjectFileChange current = _files[0];
            try
            {
                // Saved first: if Flare stops half way, Undo still has the copies.
                foreach (var f in _files.Where(f => f.Before == null)) NoteFolders(f.Path);
                Save(pending);
                foreach (var f in _files)
                {
                    current = f;
                    Write(f, f.Before, f.After);
                    done.Add(f);
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Log("project change", ex);
                var stuck = PutBack(done, f => f.Before, f => f.After);
                RemoveFolders();
                if (stuck.Count > 0) throw new ProjectChangeException(HalfDone, stuck);
                Remove(pending);
                _id = null;
                _folders.Clear();
                throw new ProjectChangeException(Failed, new[] { current.Path });
            }
            // The change is made and its copies are saved; Last looks in both places.
            Move(pending, System.IO.Path.Combine(store, "last"));
        }

        /// <summary>
        /// Leaves the files as they are and stops asking for an interrupted change to be undone. The copies stay on this
        /// computer.
        /// </summary>
        public void KeepFiles()
        {
            var store = Store(_folder);
            var pending = System.IO.Path.Combine(store, "pending");
            if (IdOf(pending) != _id) return;
            RemoveTemps();
            Directory.Move(pending, System.IO.Path.Combine(store, "set-aside-" + _id));
            Interrupted = false;
        }

        // An interrupted change holds the only copies of what was there, so it is finished with before another starts: kept
        // as the latest when every file was written, dropped when every file is as it was, and otherwise left alone.
        private void Settle()
        {
            var store = Store(_folder);
            var pending = System.IO.Path.Combine(store, "pending");
            if (!Directory.Exists(pending)) return;
            // Without the manifest, which is written before any file is, nothing in the project was touched.
            if (!File.Exists(System.IO.Path.Combine(pending, "change.json"))) Remove(pending);
            else
            {
                var earlier = Load(_folder, pending);
                if (earlier == null) throw new ProjectChangeException(Unfinished, new string[0]);
                earlier.RemoveTemps();
                earlier.RequireReadable(earlier._files);
                if (earlier._files.All(f => Holds(f.Path, f.Before)))
                {
                    earlier.RemoveFolders();
                    Remove(pending);
                }
                else if (earlier._files.All(f => Holds(f.Path, f.After))) Move(pending, System.IO.Path.Combine(store, "last"));
                else throw new ProjectChangeException(Unfinished, earlier._files.Select(f => f.Path).ToList());
            }
            if (Directory.Exists(pending)) throw new ProjectChangeException(Unfinished, new string[0]);
        }

        // Replaces what is at "to".
        private static bool Move(string from, string to)
        {
            try
            {
                Remove(to);
                Directory.Move(from, to);
                return true;
            }
            catch (IOException ex) { Diagnostics.Log("project change: keep", ex); }
            catch (UnauthorizedAccessException ex) { Diagnostics.Log("project change: keep", ex); }
            return false;
        }

        /// <summary>
        /// Restores every file. Nothing is restored when the writer has changed one of them since: the exception names them.
        /// </summary>
        public void Undo()
        {
            if (_id == null) throw new InvalidOperationException("The change hasn't been made.");
            foreach (var f in _files) _folder.Require(f.Path);
            var store = Store(_folder);
            var pending = System.IO.Path.Combine(store, "pending");
            var last = System.IO.Path.Combine(store, "last");
            if (Directory.Exists(pending) && IdOf(pending) != _id) throw new ProjectChangeException(Unfinished, new string[0]);
            RemoveTemps();
            RequireReadable(_files);
            // A file that is already as it was needs nothing, after a change that stopped half way for instance.
            var todo = _files.Where(f => !Holds(f.Path, f.Before)).ToList();
            Refuse(todo.Where(f => !Holds(f.Path, f.After)), Edited);
            Refuse(todo.Where(f => f.After != null && IsReadOnly(f.Path)), ReadOnly);

            // While files are being put back, the record counts as interrupted, so nothing replaces it.
            var fromLast = IdOf(pending) == null && IdOf(last) == _id;
            if (fromLast) Move(last, pending);
            else if (IdOf(pending) == null) Save(pending);
            var done = new List<ProjectFileChange>();
            ProjectFileChange current = null;
            try
            {
                foreach (var f in todo)
                {
                    current = f;
                    Write(f, f.After, f.Before);
                    done.Add(f);
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Log("project change: undo", ex);
                var stuck = PutBack(done, f => f.After, f => f.Before);
                if (stuck.Count > 0) throw new ProjectChangeException(HalfDone, stuck);
                if (fromLast) Move(pending, last);
                throw new ProjectChangeException(Failed, new[] { current.Path });
            }
            RemoveFolders();
            foreach (var dir in new[] { pending, last })
                if (IdOf(dir) == _id) Remove(dir);
            Interrupted = false;
        }

        /// <summary>The project's latest change that can still be undone, or null.</summary>
        public static ProjectChange Last(ProjectFolder folder)
        {
            var store = Store(folder);
            // "pending" is a change that was interrupted.
            var pending = Load(folder, System.IO.Path.Combine(store, "pending"));
            if (pending == null) return Load(folder, System.IO.Path.Combine(store, "last"));
            pending.RemoveTemps();
            pending.Interrupted = true;
            return pending;
        }

        // ---- writing -----------------------------------------------------------------------------

        private static void Refuse(IEnumerable<ProjectFileChange> files, string message)
        {
            var list = files.Select(f => f.Path).ToList();
            if (list.Count > 0) throw new ProjectChangeException(message, list);
        }

        // A file another program holds with no sharing can't even be compared.
        private void RequireReadable(IEnumerable<ProjectFileChange> files)
        {
            var closed = new List<string>();
            foreach (var f in files.Where(f => File.Exists(f.Path)))
                try { File.ReadAllBytes(f.Path); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Diagnostics.Log("project change: open " + ex.GetType().Name);
                    closed.Add(f.Path);
                }
            if (closed.Count > 0)
                throw new ProjectChangeException(Locked + Environment.NewLine + string.Join(Environment.NewLine, closed.Select(_folder.Relative).ToArray()), closed);
        }

        private static bool IsReadOnly(string path)
        {
            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
        }

        // Null content means the file isn't there.
        private static bool Holds(string path, byte[] content)
        {
            if (!File.Exists(path)) return content == null;
            return content != null && File.ReadAllBytes(path).SequenceEqual(content);
        }

        // The name is the change's own, so a copy left by a kill can be found and removed.
        private string Temp(ProjectFileChange f)
        {
            return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(f.Path), "~hs" + _id.Substring(0, 8) + "-" + _files.IndexOf(f) + ".tmp");
        }

        private void RemoveTemps()
        {
            foreach (var f in _files) DeleteTemp(Temp(f));
        }

        private void DeleteTemp(string temp)
        {
            try { if (_folder.FileExists(temp)) File.Delete(temp); }
            catch (IOException ex) { Diagnostics.Log("project change temp", ex); }
            catch (UnauthorizedAccessException ex) { Diagnostics.Log("project change temp", ex); }
        }

        private void Write(ProjectFileChange f, byte[] from, byte[] to)
        {
            if (to == null) { File.Delete(f.Path); return; }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(f.Path));
            var temp = Temp(f);
            try
            {
                WriteThrough(temp, to);
                if (from == null) File.Move(temp, f.Path);   // never replaces a file
                else File.Replace(temp, f.Path, null);
            }
            finally { DeleteTemp(temp); }
        }

        // On the disk before anything that depends on it.
        private static void WriteThrough(string path, byte[] content)
        {
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(content, 0, content.Length);
                stream.Flush(true);
            }
        }

        // Returns the files that could not be put back.
        private List<string> PutBack(List<ProjectFileChange> done, Func<ProjectFileChange, byte[]> to, Func<ProjectFileChange, byte[]> from)
        {
            var stuck = new List<string>();
            for (var i = done.Count - 1; i >= 0; i--)
            {
                var f = done[i];
                try
                {
                    if (!Holds(f.Path, to(f))) Write(f, File.Exists(f.Path) ? from(f) : null, to(f));
                }
                catch (Exception ex)
                {
                    Diagnostics.Log("project change: put back", ex);
                    stuck.Add(f.Path);
                }
            }
            return stuck;
        }

        private void NoteFolders(string path)
        {
            for (var d = System.IO.Path.GetDirectoryName(path); _folder.Holds(d) && !Directory.Exists(d); d = System.IO.Path.GetDirectoryName(d))
                if (!_folders.Contains(d, StringComparer.OrdinalIgnoreCase)) _folders.Add(d);
        }

        private void RemoveFolders()
        {
            foreach (var folder in _folders.OrderByDescending(f => f.Length))
            {
                try
                {
                    if (_folder.TryRequire(folder) != null && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                        Directory.Delete(folder);
                }
                catch (IOException ex) { Diagnostics.Log("project change folder", ex); }
                catch (UnauthorizedAccessException ex) { Diagnostics.Log("project change folder", ex); }
            }
        }

        // ---- the kept copies ---------------------------------------------------------------------

        private static string Store(ProjectFolder folder)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(folder.Root.ToLowerInvariant()));
                return System.IO.Path.Combine(Paths.Changes, BitConverter.ToString(hash, 0, 8).Replace("-", ""));
            }
        }

        private void Save(string dir)
        {
            if (Directory.Exists(dir)) throw new IOException("A change record is already there.");
            Directory.CreateDirectory(dir);
            var files = new JArray();
            for (var i = 0; i < _files.Count; i++)
            {
                var f = _files[i];
                if (f.Before != null) WriteThrough(System.IO.Path.Combine(dir, i + ".before"), f.Before);
                if (f.After != null) WriteThrough(System.IO.Path.Combine(dir, i + ".after"), f.After);
                files.Add(new JObject { { "path", _folder.Relative(f.Path) }, { "kind", f.Kind.ToString() } });
            }
            var manifest = new JObject
            {
                { "id", _id }, { "title", Title }, { "files", files },
                { "folders", new JArray(_folders.Select(_folder.Relative).ToArray()) }
            };
            // Written last: a folder without it is not a change.
            var json = System.IO.Path.Combine(dir, "change.json");
            WriteThrough(json + ".new", Encoding.UTF8.GetBytes(manifest.ToString()));
            File.Move(json + ".new", json);
        }

        private static ProjectChange Load(ProjectFolder folder, string dir)
        {
            try
            {
                var manifest = System.IO.Path.Combine(dir, "change.json");
                if (!File.Exists(manifest)) return null;
                var json = JObject.Parse(File.ReadAllText(manifest));
                var change = new ProjectChange(folder, (string)json["title"]) { _id = (string)json["id"] };
                var i = 0;
                foreach (var f in json["files"])
                {
                    var kind = (FileChangeKind)Enum.Parse(typeof(FileChangeKind), (string)f["kind"]);
                    change._files.Add(new ProjectFileChange
                    {
                        Path = folder.Require(System.IO.Path.Combine(folder.Root, (string)f["path"])),
                        Kind = kind,
                        Before = kind == FileChangeKind.Created ? null : File.ReadAllBytes(System.IO.Path.Combine(dir, i + ".before")),
                        After = kind == FileChangeKind.Deleted ? null : File.ReadAllBytes(System.IO.Path.Combine(dir, i + ".after"))
                    });
                    i++;
                }
                foreach (var d in json["folders"]) change._folders.Add(folder.Require(System.IO.Path.Combine(folder.Root, (string)d)));
                return change;
            }
            catch (Exception ex)
            {
                Diagnostics.Log("project change: load", ex);
                return null;
            }
        }

        private static string IdOf(string dir)
        {
            try
            {
                var manifest = System.IO.Path.Combine(dir, "change.json");
                return File.Exists(manifest) ? (string)JObject.Parse(File.ReadAllText(manifest))["id"] : null;
            }
            catch (Exception ex) { Diagnostics.Log("project change: id", ex); return null; }
        }

        private static void Remove(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            catch (IOException ex) { Diagnostics.Log("project change: remove", ex); }
            catch (UnauthorizedAccessException ex) { Diagnostics.Log("project change: remove", ex); }
        }
    }
}

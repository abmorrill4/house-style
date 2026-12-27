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

        private readonly ProjectFolder _folder;
        private readonly List<ProjectFileChange> _files = new List<ProjectFileChange>();
        private readonly List<string> _folders = new List<string>();   // made by this change
        private string _id;

        public ProjectChange(ProjectFolder folder, string title)
        {
            _folder = folder;
            Title = title;
        }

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
                    Write(f.Path, f.Before, f.After);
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
            var last = System.IO.Path.Combine(store, "last");
            try
            {
                Remove(last);
                Directory.Move(pending, last);
            }
            // The change is made and its copies are saved; Last looks in both places.
            catch (IOException ex) { Diagnostics.Log("project change: keep", ex); }
            catch (UnauthorizedAccessException ex) { Diagnostics.Log("project change: keep", ex); }
        }

        /// <summary>
        /// Restores every file. Nothing is restored when the writer has changed one of them since: the exception names them.
        /// </summary>
        public void Undo()
        {
            if (_id == null) throw new InvalidOperationException("The change hasn't been made.");
            foreach (var f in _files) _folder.Require(f.Path);
            // A file that is already as it was needs nothing, after a change that stopped half way for instance.
            var todo = _files.Where(f => !Holds(f.Path, f.Before)).ToList();
            Refuse(todo.Where(f => !Holds(f.Path, f.After)), Edited);
            Refuse(todo.Where(f => f.After != null && IsReadOnly(f.Path)), ReadOnly);
            var done = new List<ProjectFileChange>();
            ProjectFileChange current = null;
            try
            {
                foreach (var f in todo)
                {
                    current = f;
                    Write(f.Path, f.After, f.Before);
                    done.Add(f);
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Log("project change: undo", ex);
                var stuck = PutBack(done, f => f.After, f => f.Before);
                if (stuck.Count > 0) throw new ProjectChangeException(HalfDone, stuck);
                throw new ProjectChangeException(Failed, new[] { current.Path });
            }
            RemoveFolders();
            var store = Store(_folder);
            foreach (var name in new[] { "pending", "last" })
            {
                var dir = System.IO.Path.Combine(store, name);
                if (IdOf(dir) == _id) Remove(dir);
            }
        }

        /// <summary>The project's latest change that can still be undone, or null.</summary>
        public static ProjectChange Last(ProjectFolder folder)
        {
            var store = Store(folder);
            // "pending" is a change that was interrupted.
            return Load(folder, System.IO.Path.Combine(store, "pending")) ?? Load(folder, System.IO.Path.Combine(store, "last"));
        }

        // ---- writing -----------------------------------------------------------------------------

        private static void Refuse(IEnumerable<ProjectFileChange> files, string message)
        {
            var list = files.Select(f => f.Path).ToList();
            if (list.Count > 0) throw new ProjectChangeException(message, list);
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

        private static void Write(string path, byte[] from, byte[] to)
        {
            if (to == null) { File.Delete(path); return; }
            var folder = System.IO.Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            var temp = System.IO.Path.Combine(folder, System.IO.Path.GetRandomFileName() + ".tmp");
            try
            {
                File.WriteAllBytes(temp, to);
                if (from == null) File.Move(temp, path);   // never replaces a file
                else File.Replace(temp, path, null);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException ex) { Diagnostics.Log("project change temp", ex); }
                catch (UnauthorizedAccessException ex) { Diagnostics.Log("project change temp", ex); }
            }
        }

        // Returns the files that could not be put back.
        private static List<string> PutBack(List<ProjectFileChange> done, Func<ProjectFileChange, byte[]> to, Func<ProjectFileChange, byte[]> from)
        {
            var stuck = new List<string>();
            for (var i = done.Count - 1; i >= 0; i--)
            {
                var f = done[i];
                try
                {
                    if (!Holds(f.Path, to(f))) Write(f.Path, File.Exists(f.Path) ? from(f) : null, to(f));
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
            Remove(dir);
            Directory.CreateDirectory(dir);
            var files = new JArray();
            for (var i = 0; i < _files.Count; i++)
            {
                var f = _files[i];
                if (f.Before != null) File.WriteAllBytes(System.IO.Path.Combine(dir, i + ".before"), f.Before);
                if (f.After != null) File.WriteAllBytes(System.IO.Path.Combine(dir, i + ".after"), f.After);
                files.Add(new JObject { { "path", _folder.Relative(f.Path) }, { "kind", f.Kind.ToString() } });
            }
            var manifest = new JObject
            {
                { "id", _id }, { "title", Title }, { "files", files },
                { "folders", new JArray(_folders.Select(_folder.Relative).ToArray()) }
            };
            // Written last: a folder without it is not a change.
            File.WriteAllText(System.IO.Path.Combine(dir, "change.json"), manifest.ToString());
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

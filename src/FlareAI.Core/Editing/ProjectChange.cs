using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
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
        // What the file held and is to hold, as the record has it; null where it doesn't exist.
        internal string BeforeHash, AfterHash;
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
    /// <see cref="Undo"/> works after Flare restarts. Only the latest change of each project can be undone. One window
    /// at a time changes a project (<see cref="ChangeStore.Lock"/>), and what a kill leaves is settled on the next run.
    /// </summary>
    public sealed class ProjectChange
    {
        public const string ReadOnly = "These files are read-only. Check them out or clear the read-only setting, and then try again.";
        public const string Stale = "These files changed while House Style was working, so nothing was changed. Try again.";
        public const string NameTaken = "These files already exist, so nothing was changed.";
        public const string Failed = "House Style couldn't write these files, so nothing was changed.";
        public const string HalfDone = "House Style couldn't write these files and couldn't put them all back. Select Undo to restore them.";
        public const string EditedHalfDone = "House Style couldn't finish and can't undo this, because these files were edited while it worked. Check them, and then select Keep Files.";
        public const string Edited = "These files have changed since, so nothing was undone.";
        public const string Locked = "House Style couldn't open these files. Close the programs that are using them, and then try again.";
        public const string Unfinished = "House Style didn't finish an earlier change to this project. Undo it or keep the files as they are, and then try again.";
        public const string Busy = "House Style is changing this project in another Flare window. Try again when it has finished.";
        public const string NoPermission = "House Style doesn't have permission to keep the security settings of these files, so it left them as they were. Ask whoever manages the folder for full control of them.";
        public const string Superseded = "A later change was made to this project, so this one can't be undone.";
        public const string Damaged = "House Style's saved copies of these files are missing or damaged, so nothing was undone.";
        public const string RecordLocked = "House Style couldn't open its record of an earlier change. Close the programs that are using it, and then try again.";

        /// <summary>Puts a new file in place of one that is there. Replaced by tests to fail as the disk could.</summary>
        internal static Action<string, string> Swap = MoveOver;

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
            _files.Add(new ProjectFileChange { Path = full, Kind = kind, Before = before, After = after, BeforeHash = Hash(before), AfterHash = Hash(after) });
        }

        /// <summary>Writes every file, or none.</summary>
        public void Apply()
        {
            if (_id != null) throw new InvalidOperationException("The change has been made.");
            if (_files.Count == 0) return;
            foreach (var f in _files) _folder.Require(f.Path);
            var store = ChangeStore.For(_folder);
            using (Hold(store, _files))
            {
                var earlier = Recover(_folder, store);
                if (earlier != null && earlier.Interrupted)
                    throw new ProjectChangeException(Unfinished, earlier._files.Select(f => f.Path).ToList());
                RequireReadable(_files);
                Refuse(_files.Where(f => f.Before != null && IsReadOnly(f.Path)), ReadOnly);
                Refuse(_files.Where(f => f.Before == null && (File.Exists(f.Path) || Directory.Exists(f.Path))), NameTaken);
                Refuse(_files.Where(f => f.Before != null && !Holds(f.Path, f.BeforeHash)), Stale);
                Write(store);
            }
        }

        private void Write(string store)
        {
            _id = Guid.NewGuid().ToString("N");
            var done = new List<ProjectFileChange>();
            ProjectFileChange current = _files[0];
            ChangeRecord record = null;
            try
            {
                // Saved first: if Flare stops half way, Undo still has the copies.
                foreach (var f in _files.Where(f => f.Before == null)) NoteFolders(f.Path);
                record = Save(store);
                foreach (var f in _files)
                {
                    current = f;
                    Write(f, f.Before, f.After);
                    done.Add(f);
                    ChangeStore.Step("file written");
                }
                // "Applied" is only said of files seen to hold the change.
                foreach (var f in _files)
                {
                    current = f;
                    var holds = false;
                    WhileHeld(() => holds = Holds(f.Path, f.AfterHash));
                    if (!holds) throw new IOException("A written file holds something else.");
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Log("project change", ex);
                // With no record yet, no project file has been touched.
                if (record != null)
                {
                    // A file found edited just before it was to be written is the writer's, and nothing here touched it.
                    var edited = ex is EditedMeanwhile ? current : null;
                    var written = new List<ProjectFileChange>(done);
                    if (edited == null && !done.Contains(current)) written.Add(current);
                    List<string> locked;
                    var stuck = PutBack(written, f => f.Before, edited, out locked);
                    // The record and its copies stay until every file is seen to hold what it did.
                    if (stuck.Count > 0) throw Stuck(stuck, locked);
                    ChangeStore.Move(record, ChangeState.Dropped);
                }
                RemoveFolders();
                ChangeStore.Clean(store);
                _id = null;
                _folders.Clear();
                throw new ProjectChangeException(ex is EditedMeanwhile ? Stale : ex is SettingsNotKept ? NoPermission : IsHeld(ex) ? Locked : Failed, new[] { current.Path });
            }
            // A record that can't be renamed now is found complete next time.
            ChangeStore.Move(record, ChangeState.Applied);
            ChangeStore.Clean(store);
        }

        /// <summary>
        /// Leaves the files as they are and stops asking for an interrupted change to be undone. The copies stay on this
        /// computer.
        /// </summary>
        public void KeepFiles()
        {
            var store = ChangeStore.For(_folder);
            using (Hold(store, _files))
            {
                var record = ChangeStore.Records(store).FirstOrDefault(r => r.Id == _id);
                if (record == null || record.State != ChangeState.Applying && record.State != ChangeState.Undoing) return;
                RemoveTemps();
                if (!ChangeStore.Move(record, ChangeState.Kept)) throw new ProjectChangeException(Locked, FilePaths(_files));
                ChangeStore.Clean(store);
                Interrupted = false;
            }
        }

        /// <summary>
        /// Restores every file. Nothing is restored when the writer has changed one of them since: the exception names them.
        /// </summary>
        public void Undo()
        {
            if (_id == null) throw new InvalidOperationException("The change hasn't been made.");
            foreach (var f in _files) _folder.Require(f.Path);
            var store = ChangeStore.For(_folder);
            using (Hold(store, _files))
            {
                var records = ChangeStore.Records(store);
                var record = records.FirstOrDefault(r => r.Id == _id);
                var latest = ChangeStore.Latest(records);
                if (record != null) RemoveTemps();
                RequireReadable(_files);
                // A file that is already as it was needs nothing, after a change that stopped half way for instance.
                var todo = _files.Where(f => !Holds(f.Path, f.BeforeHash)).ToList();
                if (record == null || latest != null && latest.Number > record.Number
                    || record.State == ChangeState.Done || record.State == ChangeState.Dropped || record.State == ChangeState.Kept)
                {
                    if (todo.Count == 0) return;
                    throw new ProjectChangeException(latest != null && latest.Id != _id ? Superseded : Edited, FilePaths(_files));
                }
                // In a change that finished, a file that has gone is the writer's doing. In one that didn't, it is put back.
                var finished = record.State == ChangeState.Applied;
                Refuse(todo.Where(f => !Holds(f.Path, f.AfterHash) && (finished || File.Exists(f.Path))), Edited);
                Refuse(todo.Where(f => f.After != null && IsReadOnly(f.Path)), ReadOnly);
                // Every copy is read and checked now, before any file is touched: one may have gone or come back since the
                // change was loaded.
                var damaged = new List<ProjectFileChange>();
                for (var i = 0; i < _files.Count; i++)
                {
                    var f = _files[i];
                    var sound = ReadCopy(record, i + ".before", f.BeforeHash, out f.Before);
                    if (!ReadCopy(record, i + ".after", f.AfterHash, out f.After) || !sound) damaged.Add(f);
                }
                Refuse(damaged, Damaged);

                var was = record.State;
                var start = todo.ToDictionary(f => f, f => File.Exists(f.Path) ? File.ReadAllBytes(f.Path) : null);
                if (!ChangeStore.Move(record, ChangeState.Undoing)) throw new ProjectChangeException(Locked, FilePaths(_files));
                var written = new List<ProjectFileChange>();
                ProjectFileChange current = null;
                try
                {
                    foreach (var f in todo)
                    {
                        current = f;
                        written.Add(f);
                        Write(f, start[f], f.Before);
                        ChangeStore.Step("file restored");
                    }
                }
                catch (Exception ex)
                {
                    Diagnostics.Log("project change: undo", ex);
                    // A file that was missing is left restored.
                    var edited = ex is EditedMeanwhile ? current : null;
                    if (edited != null) written.Remove(edited);
                    List<string> locked;
                    var stuck = PutBack(written.Where(f => start[f] != null || f.After == null).ToList(), f => start[f], edited, out locked);
                    if (stuck.Count > 0) throw Stuck(stuck, locked);
                    if (_files.All(f => f == edited || Holds(f.Path, f.BeforeHash) || Holds(f.Path, f.AfterHash))) ChangeStore.Move(record, was);
                    throw new ProjectChangeException(edited != null ? Edited : ex is SettingsNotKept ? NoPermission : IsHeld(ex) ? Locked : Failed, new[] { current.Path });
                }
                var left = _files.Where(f => !Holds(f.Path, f.BeforeHash)).Select(f => f.Path).ToList();
                if (left.Count > 0) throw Stuck(left, new string[0]);
                RemoveFolders();
                ChangeStore.Move(record, ChangeState.Done);
                ChangeStore.Clean(store);
                Interrupted = false;
            }
        }

        /// <summary>
        /// The project's latest change that can still be undone, or null. Null too while another window is changing the
        /// project.
        /// </summary>
        public static ProjectChange Last(ProjectFolder folder)
        {
            var store = ChangeStore.For(folder);
            if (!Directory.Exists(store)) return null;
            using (var held = ChangeStore.Lock(store))
            {
                if (held == null) return null;
                try { return Recover(folder, store); }
                catch (ProjectChangeException ex)
                {
                    Diagnostics.Log("project change: last " + ex.GetType().Name);
                    return null;
                }
            }
        }

        private static IList<string> FilePaths(IEnumerable<ProjectFileChange> files) { return files.Select(f => f.Path).ToList(); }

        private static FileStream Hold(string store, IEnumerable<ProjectFileChange> files)
        {
            var held = ChangeStore.Lock(store);
            if (held == null) throw new ProjectChangeException(Busy, FilePaths(files));
            return held;
        }

        // Brings the records up to date with the project, whatever a kill left, and returns the latest change. Called with
        // the lock held. Throws when a file is held, which passes.
        private static ProjectChange Recover(ProjectFolder folder, string store)
        {
            var records = ChangeStore.Records(store);
            while (true)
            {
                var record = ChangeStore.Latest(records);
                if (record == null || record.State == ChangeState.Done || record.State == ChangeState.Kept)
                {
                    ChangeStore.Clean(store);
                    return null;
                }
                var change = Load(folder, record);
                if (change == null)
                {
                    // A record that will never be readable is set aside with its copies.
                    if (!ChangeStore.Move(record, ChangeState.Kept)) throw new ProjectChangeException(RecordLocked, new string[0]);
                    continue;
                }
                if (record.State == ChangeState.Applying || record.State == ChangeState.Undoing)
                {
                    change.RemoveTemps();
                    change.RequireReadable(change._files);
                    if (change._files.All(f => Holds(f.Path, f.BeforeHash)))
                    {
                        change.RemoveFolders();
                        var gone = record.State == ChangeState.Applying ? ChangeState.Dropped : ChangeState.Done;
                        // When the rename fails, this run goes by what the project says.
                        if (!ChangeStore.Move(record, gone)) record.State = gone;
                        continue;
                    }
                    if (change._files.All(f => Holds(f.Path, f.AfterHash))) ChangeStore.Move(record, ChangeState.Applied);
                    else change.Interrupted = true;
                }
                ChangeStore.Clean(store);
                return change;
            }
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
            if (closed.Count > 0) throw new ProjectChangeException(Locked, closed);
        }

        private static bool IsReadOnly(string path)
        {
            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
        }

        private static string Hash(byte[] content)
        {
            if (content == null) return null;
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(content));
        }

        // A null hash means the file isn't there.
        private static bool Holds(string path, string hash)
        {
            if (!File.Exists(path)) return hash == null;
            return hash != null && Hash(File.ReadAllBytes(path)) == hash;
        }

        private static byte[] ReadCopy(string path)
        {
            try { return File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return null; }
        }

        // False when the copy is missing, held or not what was saved.
        private static bool ReadCopy(ChangeRecord record, string copy, string hash, out byte[] content)
        {
            content = null;
            if (hash == null) return true;
            try { content = ReadCopy(Path.Combine(record.Folder, copy)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Diagnostics.Log("project change: copy " + ex.GetType().Name);
            }
            return Hash(content) == hash;
        }

        // The name is the change's own, so a copy left by a kill can be found and removed.
        private string Temp(ProjectFileChange f)
        {
            return Path.Combine(Path.GetDirectoryName(f.Path), "~hs" + _id.Substring(0, 8) + "-" + _files.IndexOf(f) + ".tmp");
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

        // A file found, just before writing it, to hold something other than what was read.
        private sealed class EditedMeanwhile : IOException { }

        // The new file couldn't be given the old one's attributes and permissions.
        private sealed class SettingsNotKept : Exception { }

        // "from" is what the file has to hold, null when it mustn't be there.
        private void Write(ProjectFileChange f, byte[] from, byte[] to)
        {
            if (to == null)
            {
                WhileHeld(() => { Unchanged(f.Path, from); File.Delete(f.Path); });
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(f.Path));
            var temp = Temp(f);
            try
            {
                WriteThrough(temp, to);
                ChangeStore.Step("temp written");
                if (from == null) File.Move(temp, f.Path);   // never replaces a file
                else
                {
                    // Not tried again: a permission that is missing doesn't come back.
                    try { KeepSettings(f.Path, temp); }
                    catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException
                                               || ex is System.Security.AccessControl.PrivilegeNotHeldException || ex is InvalidOperationException)
                    {
                        Diagnostics.Log("project change: permissions " + ex.GetType().Name);
                        throw new SettingsNotKept();
                    }
                    WhileHeld(() => { Unchanged(f.Path, from); Swap(temp, f.Path); });
                }
            }
            finally { DeleteTemp(temp); }
        }

        private static void Unchanged(string path, byte[] content)
        {
            if (!Holds(path, Hash(content))) throw new EditedMeanwhile();
        }

        // A scanner or indexer opens a file for a moment after it is read or written, and Windows won't rename over it or
        // delete it until it is closed. Tried again for as long as a record file is.
        private static void WhileHeld(Action attempt)
        {
            for (var tried = 0; ; tried++)
            {
                try
                {
                    attempt();
                    return;
                }
                catch (Exception ex) when (tried < ChangeStore.Retries && IsHeld(ex))
                {
                    Thread.Sleep(50);
                }
            }
        }

        // Access denied, a sharing or lock violation, or a mapped file: what an open handle gives.
        private static bool IsHeld(Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) return false;
            var code = Marshal.GetHRForException(ex) & 0xFFFF;
            return code == 5 || code == 32 || code == 33 || code == 1224;
        }

        // The new file takes the old one's name, so it is given the old one's attributes (hidden, say) and any permissions
        // set on the file itself. Other named streams are not carried over: Flare's own files have none, git keeps only a
        // file's content (https://git-scm.com/book/en/v2/Git-Internals-Git-Objects), and the common one, Zone.Identifier,
        // only marks a download.
        private static void KeepSettings(string from, string to)
        {
            var security = File.GetAccessControl(from, AccessControlSections.Access);
            if (security.AreAccessRulesProtected
                || security.GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier)).Count > 0)
            {
                var copy = new FileSecurity();
                copy.SetSecurityDescriptorSddlForm(security.GetSecurityDescriptorSddlForm(AccessControlSections.Access), AccessControlSections.Access);
                File.SetAccessControl(to, copy);
            }
            File.SetAttributes(to, File.GetAttributes(from));
        }

        // One rename over the old file, so a failure leaves the old file under its name and the new one beside it.
        // File.Replace (ReplaceFileW) can't promise that: with no backup name, its error 1176 means "the replaced file no
        // longer exists and the replacement file exists under its original name".
        // https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-replacefilew#return-value
        private static void MoveOver(string from, string to)
        {
            if (!MoveFileEx(from, to, 1 /* replace existing */ | 8 /* write through */))
            {
                var error = Marshal.GetLastWin32Error();
                throw new IOException(new System.ComponentModel.Win32Exception(error).Message, unchecked((int)0x80070000) | error);
            }
        }

        [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string replacement, int flags);

        // On the disk before anything that depends on it.
        private static void WriteThrough(string path, byte[] content)
        {
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(content, 0, content.Length);
                stream.Flush(true);
            }
        }

        // Gives each file written its earlier content again, then looks at every file of the change. Returns those that
        // don't hold what they should, and in "locked" the ones another program keeps closed. A file that holds neither
        // of the change's contents has been edited by someone else and is not written over. "skip" is one this change
        // found edited before touching it.
        private List<string> PutBack(List<ProjectFileChange> written, Func<ProjectFileChange, byte[]> to, ProjectFileChange skip, out List<string> locked)
        {
            for (var i = written.Count - 1; i >= 0; i--)
            {
                var f = written[i];
                try
                {
                    var exists = File.Exists(f.Path);
                    if (Holds(f.Path, Hash(to(f)))) continue;
                    if (exists && !Holds(f.Path, f.BeforeHash) && !Holds(f.Path, f.AfterHash)) continue;
                    Write(f, exists ? File.ReadAllBytes(f.Path) : null, to(f));
                }
                catch (Exception ex) { Diagnostics.Log("project change: put back", ex); }
            }
            var stuck = new List<string>();
            locked = new List<string>();
            foreach (var f in _files.Where(f => f != skip))
            {
                try
                {
                    var wanted = written.Contains(f) ? Holds(f.Path, Hash(to(f))) : Holds(f.Path, f.BeforeHash) || Holds(f.Path, f.AfterHash);
                    if (!wanted) stuck.Add(f.Path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Diagnostics.Log("project change: check " + ex.GetType().Name);
                    stuck.Add(f.Path);
                    locked.Add(f.Path);
                }
            }
            return stuck;
        }

        // What to say when a change stopped with files not as they were: only Undo's own rules decide whether to offer it.
        private ProjectChangeException Stuck(IList<string> stuck, IList<string> locked)
        {
            if (stuck.Count == locked.Count) return new ProjectChangeException(Locked, stuck);
            var edited = _files.Where(f => stuck.Contains(f.Path) && !locked.Contains(f.Path) && File.Exists(f.Path)
                                           && !Holds(f.Path, f.BeforeHash) && !Holds(f.Path, f.AfterHash)).Select(f => f.Path).ToList();
            return edited.Count > 0 ? new ProjectChangeException(EditedHalfDone, edited) : new ProjectChangeException(HalfDone, stuck);
        }

        private void NoteFolders(string path)
        {
            for (var d = Path.GetDirectoryName(path); _folder.Holds(d) && !Directory.Exists(d); d = Path.GetDirectoryName(d))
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

        private ChangeRecord Save(string store)
        {
            var record = ChangeStore.Create(store, _id);
            ChangeStore.Step("record folder");
            var files = new JArray();
            for (var i = 0; i < _files.Count; i++)
            {
                var f = _files[i];
                if (f.Before != null) WriteThrough(Path.Combine(record.Folder, i + ".before"), f.Before);
                if (f.After != null) WriteThrough(Path.Combine(record.Folder, i + ".after"), f.After);
                files.Add(new JObject { { "path", _folder.Relative(f.Path) }, { "kind", f.Kind.ToString() }, { "before", f.BeforeHash }, { "after", f.AfterHash } });
                ChangeStore.Step("copy saved");
            }
            var manifest = new JObject
            {
                { "title", Title }, { "files", files },
                { "folders", new JArray(_folders.Select(_folder.Relative).ToArray()) }
            };
            // The record appears whole or not at all, and before any project file is touched.
            var temp = Path.Combine(record.Folder, "record.tmp");
            WriteThrough(temp, Encoding.UTF8.GetBytes(manifest.ToString()));
            ChangeStore.Step("record written");
            File.Move(temp, record.File(ChangeState.Applying));
            record.State = ChangeState.Applying;
            ChangeStore.Step("record Applying");
            return record;
        }

        // Null for a record that can't ever be read. Throws when it is only held.
        private static ProjectChange Load(ProjectFolder folder, ChangeRecord record)
        {
            try
            {
                var json = JObject.Parse(File.ReadAllText(record.File(record.State)));
                var change = new ProjectChange(folder, (string)json["title"]) { _id = record.Id };
                foreach (var f in json["files"])
                {
                    var kind = (FileChangeKind)Enum.Parse(typeof(FileChangeKind), (string)f["kind"]);
                    change._files.Add(new ProjectFileChange
                    {
                        Path = folder.Require(Path.Combine(folder.Root, (string)f["path"])),
                        Kind = kind,
                        // Undo reads the copies, and checks each against these.
                        BeforeHash = (string)f["before"],
                        AfterHash = (string)f["after"]
                    });
                }
                foreach (var d in json["folders"]) change._folders.Add(folder.Require(Path.Combine(folder.Root, (string)d)));
                return change;
            }
            catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && !(ex is FileNotFoundException))
            {
                Diagnostics.Log("project change: load " + ex.GetType().Name);
                throw new ProjectChangeException(RecordLocked, new string[0]);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("project change: load", ex);
                return null;
            }
        }
    }
}

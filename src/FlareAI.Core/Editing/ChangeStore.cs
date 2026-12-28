using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// Where a change's record is in its life. The record file is named after it, so a change of state is one rename.
    /// </summary>
    internal enum ChangeState
    {
        /// <summary>Copies are being saved and there is no record file yet. The project hasn't been touched.</summary>
        Preparing,
        Applying,
        Applied,
        Undoing,
        /// <summary>Undone. There is nothing left to restore.</summary>
        Done,
        /// <summary>Never happened, or replaced by a later change.</summary>
        Dropped,
        /// <summary>The writer kept the files as an interrupted change left them. The copies are never deleted.</summary>
        Kept
    }

    /// <summary>One change's folder: its record file and the copies from before and after.</summary>
    internal sealed class ChangeRecord
    {
        public string Folder;
        public long Number;
        public string Id;
        public ChangeState State;

        public string File(ChangeState state) { return Path.Combine(Folder, state.ToString().ToLowerInvariant() + ".json"); }
    }

    /// <summary>
    /// The records of one project's changes, on this computer. Saved copies are deleted only when a record says they aren't
    /// needed (done or dropped), or when there is no record yet, and the record goes last.
    /// </summary>
    internal static class ChangeStore
    {
        /// <summary>Called at each step of a change, so a test can copy the disk as a kill there would leave it.</summary>
        internal static Action<string> AtStep;

        /// <summary>How often a held record file is tried again, 50 ms apart.</summary>
        internal static int Retries = 20;

        internal static void Step(string name) { var at = AtStep; if (at != null) at(name); }

        public static string For(ProjectFolder folder)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(folder.Root.ToLowerInvariant()));
                return Path.Combine(Paths.Changes, BitConverter.ToString(hash, 0, 8).Replace("-", ""));
            }
        }

        /// <summary>
        /// The project's lock, or null while another window holds it. The file names its holder. Windows lets go of it when
        /// that process ends, however it ends.
        /// </summary>
        public static FileStream Lock(string store)
        {
            Directory.CreateDirectory(store);
            var path = Path.Combine(store, "lock");
            try
            {
                var held = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                var owner = Process.GetCurrentProcess();
                var bytes = Encoding.UTF8.GetBytes(owner.ProcessName + " " + owner.Id.ToString(CultureInfo.InvariantCulture)
                                                   + " since " + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                held.SetLength(0);
                held.Write(bytes, 0, bytes.Length);
                held.Flush();
                return held;
            }
            catch (IOException ex)
            {
                Diagnostics.Log("project change: lock held, " + ex.GetType().Name);
                return null;
            }
        }

        /// <summary>Every record, oldest first.</summary>
        public static List<ChangeRecord> Records(string store)
        {
            var records = new List<ChangeRecord>();
            if (!Directory.Exists(store)) return records;
            foreach (var folder in Directory.GetDirectories(store))
            {
                var name = Path.GetFileName(folder).Split('-');
                long number;
                if (name.Length != 2 || !Regex.IsMatch(name[1], "^[0-9a-f]{32}$") || !long.TryParse(name[0], NumberStyles.None, CultureInfo.InvariantCulture, out number)) continue;
                var record = new ChangeRecord { Folder = folder, Number = number, Id = name[1], State = ChangeState.Preparing };
                foreach (ChangeState state in Enum.GetValues(typeof(ChangeState)))
                    if (System.IO.File.Exists(record.File(state))) record.State = state;
                records.Add(record);
            }
            return records.OrderBy(r => r.Number).ToList();
        }

        /// <summary>A record for a new change, with its folder. It is <see cref="ChangeState.Preparing"/>.</summary>
        public static ChangeRecord Create(string store, string id)
        {
            var records = Records(store);
            var number = records.Count == 0 ? 1 : records[records.Count - 1].Number + 1;
            var record = new ChangeRecord
            {
                Folder = Path.Combine(store, number.ToString(CultureInfo.InvariantCulture) + "-" + id),
                Number = number, Id = id, State = ChangeState.Preparing
            };
            Directory.CreateDirectory(record.Folder);
            return record;
        }

        /// <summary>
        /// The newest change that happened. One the writer kept, or set aside as unreadable, counts: nothing older can be
        /// undone over it.
        /// </summary>
        public static ChangeRecord Latest(IEnumerable<ChangeRecord> records)
        {
            return records.LastOrDefault(r => r.State != ChangeState.Preparing && r.State != ChangeState.Dropped);
        }

        /// <summary>
        /// One rename. A scanner or indexer can hold the file for a moment, so it is tried for about a second. False when it
        /// is still held; the record then says what it said.
        /// </summary>
        public static bool Move(ChangeRecord record, ChangeState to)
        {
            if (record.State == to) return true;
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    System.IO.File.Move(record.File(record.State), record.File(to));
                    record.State = to;
                    Step("record " + to);
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    if (attempt >= Retries)
                    {
                        Diagnostics.Log("project change: record " + to + " " + ex.GetType().Name);
                        return false;
                    }
                    Thread.Sleep(50);
                }
            }
        }

        /// <summary>
        /// Removes what is no longer needed. What can't be removed now is left for next time and stands in nothing's way.
        /// Call it with the lock held.
        /// </summary>
        public static void Clean(string store)
        {
            var records = Records(store);
            var latest = Latest(records);
            // While the newest change is still being made it can fail, and the one before it is then the latest again.
            if (latest != null && latest.State != ChangeState.Applying)
                foreach (var older in records.Where(r => r.Number < latest.Number && r.State != ChangeState.Kept && r.State != ChangeState.Preparing))
                    if (older.State != ChangeState.Dropped) Move(older, ChangeState.Dropped);

            foreach (var record in records)
            {
                if (record.State == ChangeState.Dropped || record.State == ChangeState.Preparing) Delete(record);
                // An undone change stays while an older one could be taken for the latest in its place.
                else if (record == latest && record.State == ChangeState.Done
                         && !records.Any(r => r.Number < record.Number && r.State != ChangeState.Kept && r.State != ChangeState.Dropped
                                              && r.State != ChangeState.Preparing && Directory.Exists(r.Folder)))
                    Delete(record);
            }
        }

        // The copies first, the record last, so a record that is still there still says they may go.
        private static void Delete(ChangeRecord record)
        {
            try
            {
                var state = record.State == ChangeState.Preparing ? null : record.File(record.State);
                foreach (var file in Directory.GetFiles(record.Folder))
                {
                    if (string.Equals(file, state, StringComparison.OrdinalIgnoreCase)) continue;
                    System.IO.File.Delete(file);
                    Step("copy deleted");
                }
                if (state != null) System.IO.File.Delete(state);
                Step("record deleted");
                Directory.Delete(record.Folder);
            }
            catch (IOException ex) { Diagnostics.Log("project change: remove", ex); }
            catch (UnauthorizedAccessException ex) { Diagnostics.Log("project change: remove", ex); }
        }
    }
}

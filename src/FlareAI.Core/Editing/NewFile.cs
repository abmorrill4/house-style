using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// A file House Style creates. It never overwrites one, and <see cref="Undo"/> removes it only while it is still exactly
    /// what was written, with the folders that were made for it.
    /// </summary>
    public sealed class NewFile
    {
        /// <summary>The full path of the created file.</summary>
        public string Path { get; private set; }
        private byte[] _written;
        private readonly List<string> _folders = new List<string>();   // made for this file, deepest last

        /// <summary>Writes <paramref name="text"/> as UTF-8 with a byte order mark, as Flare writes its topics.</summary>
        public static NewFile Create(string path, string text)
        {
            var full = System.IO.Path.GetFullPath(path);
            if (File.Exists(full) || Directory.Exists(full)) throw new InvalidOperationException(TopicFile.NameTaken);
            var made = new NewFile { Path = full, _written = new UTF8Encoding(true).GetPreamble().Concat(new UTF8Encoding(false).GetBytes(text)).ToArray() };
            var folder = System.IO.Path.GetDirectoryName(full);
            for (var d = folder; d != null && !Directory.Exists(d); d = System.IO.Path.GetDirectoryName(d)) made._folders.Insert(0, d);
            Directory.CreateDirectory(folder);
            // Written beside the target, then moved: a failed write leaves no half a topic, and the move never replaces a file.
            var temp = System.IO.Path.Combine(folder, System.IO.Path.GetRandomFileName() + ".tmp");
            try
            {
                File.WriteAllBytes(temp, made._written);
                try { File.Move(temp, full); }
                catch (IOException) when (File.Exists(full)) { throw new InvalidOperationException(TopicFile.NameTaken); }
            }
            catch (Exception)
            {
                Delete(temp);
                made.RemoveFolders();
                throw;
            }
            return made;
        }

        /// <summary>True when the file is gone or no longer holds what was written.</summary>
        public bool Changed()
        {
            return !File.Exists(Path) || !File.ReadAllBytes(Path).SequenceEqual(_written);
        }

        /// <summary>Removes the file and the folders made for it. False, and nothing removed, when it has changed since.</summary>
        public bool Undo()
        {
            if (Changed()) return false;
            File.Delete(Path);
            RemoveFolders();
            return true;
        }

        /// <summary>
        /// <see cref="Undo()"/> for a file that is open: <paramref name="close"/> runs first, and the file stays when it has
        /// unsaved changes or closing it changed it.
        /// </summary>
        public bool Undo(bool unsaved, Action close)
        {
            if (unsaved || Changed()) return false;
            close();
            return Undo();
        }

        private void RemoveFolders()
        {
            for (var i = _folders.Count - 1; i >= 0; i--)
            {
                try { if (Directory.Exists(_folders[i]) && !Directory.EnumerateFileSystemEntries(_folders[i]).Any()) Directory.Delete(_folders[i]); }
                catch (IOException ex) { Diagnostics.Log("new file folder", ex); }
                catch (UnauthorizedAccessException ex) { Diagnostics.Log("new file folder", ex); }
            }
        }

        private static void Delete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException ex) { Diagnostics.Log("new file temp", ex); }
            catch (UnauthorizedAccessException ex) { Diagnostics.Log("new file temp", ex); }
        }
    }
}

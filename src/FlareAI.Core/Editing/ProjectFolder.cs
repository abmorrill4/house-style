using System;
using System.Collections.Generic;
using System.IO;
using FlareAI.Core.Update;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// A Flare project's folder, and the one check every path read or written for a project change goes through: it must
    /// be inside the folder by name and on disk (<see cref="SafePath.IsInside"/>), and no part of it may be a device name.
    /// </summary>
    /// <remarks>
    /// The network rule: the root is wherever the writer's open project is, a share included. A path that comes from file
    /// content may never name another host or leave the root, and it is refused by name before anything looks at it,
    /// because looking at a UNC path makes Windows sign in to its host.
    /// </remarks>
    public sealed class ProjectFolder
    {
        public const string Outside = "House Style only changes files inside the project folder.";

        // Flare's own folders of generated and per-user files. A folder of the same name under Content is the writer's.
        private static readonly string[] Skipped = { "Output", "Analyzer", "Reports", "Users", @"Project\Users", @"Project\Reports" };

        public ProjectFolder(string root)
        {
            Root = Path.GetFullPath(root).TrimEnd('\\');
        }

        /// <summary>The folder that holds the .flprj, without a trailing backslash.</summary>
        public string Root { get; private set; }

        /// <summary>The project of any path inside it, or null.</summary>
        public static ProjectFolder For(string pathInProject)
        {
            var project = ProjectAdapter.For(pathInProject);
            return project == null ? null : new ProjectFolder(Path.GetDirectoryName(project.SourcePath));
        }

        /// <summary>True when the path, as written, is below the folder. It never touches the disk.</summary>
        public bool Holds(string fullPath)
        {
            return fullPath != null && fullPath.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The path below the folder, with backslashes.</summary>
        public string Relative(string fullPath)
        {
            return Holds(fullPath) ? fullPath.Substring(Root.Length + 1) : fullPath;
        }

        /// <summary>The full path, or a <see cref="ChangeNotMadeException"/> when House Style may not touch it.</summary>
        public string Require(string path)
        {
            var full = TryRequire(path);
            if (full == null) throw new ChangeNotMadeException(Outside);
            return full;
        }

        /// <summary><see cref="Require"/>, with null in place of the exception.</summary>
        public string TryRequire(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return null;
                // Another host is refused before GetFullPath, which can look at the disk.
                if (SafePath.IsNetworkPath(path) && !Holds(path.Replace('/', '\\'))) return null;
                var full = Path.GetFullPath(path);
                if (!Holds(full)) return null;
                foreach (var part in full.Substring(Root.Length + 1).Split('\\'))
                    if (part.Length == 0 || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.EndsWith(".") || part.EndsWith(" ")
                        || SafePath.IsReservedName(part))
                        return null;
                return SafePath.IsInside(full, Root) ? full : null;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (IOException) { return null; }
        }

        /// <summary>True for a file that is there and may be touched.</summary>
        public bool FileExists(string path)
        {
            var full = TryRequire(path);
            return full != null && File.Exists(full);
        }

        /// <summary>
        /// Every file of the project that can hold XML or a link: topics, snippets, style sheets and Flare's own files. A
        /// folder or file that can't be opened or leads out of the project is added to <paramref name="skipped"/>.
        /// </summary>
        public List<string> XmlFiles(IList<string> skipped = null)
        {
            return Files(Root, IsProjectFile, skipped, null);
        }

        internal static bool IsProjectFile(string file)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            return ext == ".htm" || ext == ".html" || ext == ".xml" || ext == ".css"
                   || ext.StartsWith(".fl", StringComparison.Ordinal) || ext.StartsWith(".mc", StringComparison.Ordinal);
        }

        // Files that can name a topic but aren't read as XML or a style sheet. A link found in one is only reported.
        internal static bool IsOtherTextFile(string file)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            return ext == ".js" || ext == ".json" || ext == ".txt" || ext == ".props" || ext == ".csv" || ext == ".md" || ext == ".xhtml";
        }

        /// <summary>The wanted files below <paramref name="start"/>, sorted. <paramref name="cancelled"/> stops the walk.</summary>
        internal List<string> Files(string start, Func<string, bool> wanted, IList<string> skipped, Func<bool> cancelled)
        {
            var files = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders = new Stack<string>();
            folders.Push(start);
            while (folders.Count > 0)
            {
                if (cancelled != null && cancelled()) throw new OperationCanceledException();
                var folder = folders.Pop();
                if (!seen.Add((Junction.RealPath(folder) ?? folder).TrimEnd('\\'))) continue;   // a junction back into the project
                string[] subfolders, names;
                try
                {
                    subfolders = Directory.GetDirectories(folder);
                    names = Directory.GetFiles(folder);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Diagnostics.Log("project folder: " + ex.GetType().Name);
                    if (skipped != null) skipped.Add(folder);
                    continue;
                }
                foreach (var sub in subfolders)
                {
                    var relative = Relative(sub);
                    if (Path.GetFileName(sub).StartsWith(".") || Array.Exists(Skipped, s => s.Equals(relative, StringComparison.OrdinalIgnoreCase))) continue;
                    if (TryRequire(sub) != null) folders.Push(sub);
                    else if (skipped != null) skipped.Add(sub);
                }
                foreach (var file in names)
                {
                    if (!wanted(file)) continue;
                    if (TryRequire(file) != null) files.Add(file);
                    else if (skipped != null) skipped.Add(file);
                }
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }
    }
}

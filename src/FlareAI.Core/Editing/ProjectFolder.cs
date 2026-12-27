using System;
using System.Collections.Generic;
using System.IO;
using FlareAI.Core.Update;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// A Flare project's folder, and the one check every path read or written for a project change goes through: it must
    /// be inside the folder where it really is, so no junction or link leads out, and no part of it may be a device name.
    /// </summary>
    public sealed class ProjectFolder
    {
        public const string Outside = "House Style only changes files inside the project folder.";

        // Flare's own folders of generated and per-user files. A folder of the same name under Content is the writer's.
        private static readonly string[] Skipped = { "Output", "Analyzer", "Reports", "Users", @"Project\Users", @"Project\Reports" };

        private readonly string _real;

        public ProjectFolder(string root)
        {
            Root = Path.GetFullPath(root).TrimEnd('\\');
            _real = (Junction.FinalPath(Root) ?? Root).TrimEnd('\\');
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
                // A UNC path is looked at only when the writer's own project is on that share.
                if (SafePath.IsNetworkPath(path) && !SafePath.IsNetworkPath(Root)) return null;
                var full = Path.GetFullPath(path);
                if (!Holds(full)) return null;
                foreach (var part in full.Substring(Root.Length + 1).Split('\\'))
                    if (part.Length == 0 || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.EndsWith(".") || part.EndsWith(" ")
                        || SafePath.IsReservedName(part))
                        return null;
                return ReallyInside(full) ? full : null;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (IOException) { return null; }
        }

        // The deepest part that exists says where the whole path really is.
        private bool ReallyInside(string full)
        {
            var existing = full;
            while (existing != null && !File.Exists(existing) && !Directory.Exists(existing)) existing = Path.GetDirectoryName(existing);
            if (existing == null) return false;
            var real = Junction.FinalPath(existing);
            return real != null && (real.TrimEnd('\\') + "\\").StartsWith(_real + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Every file of the project that can hold XML: topics, snippets and Flare's own files. A folder that leads out of
        /// the project is not entered, and is added to <paramref name="skipped"/>.
        /// </summary>
        public List<string> XmlFiles(IList<string> skipped = null)
        {
            var files = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders = new Stack<string>();
            folders.Push(Root);
            while (folders.Count > 0)
            {
                var folder = folders.Pop();
                if (!seen.Add((Junction.FinalPath(folder) ?? folder).TrimEnd('\\'))) continue;   // a junction back into the project
                foreach (var sub in Directory.GetDirectories(folder))
                {
                    var relative = Relative(sub);
                    if (Path.GetFileName(sub).StartsWith(".") || Array.Exists(Skipped, s => s.Equals(relative, StringComparison.OrdinalIgnoreCase))) continue;
                    if (TryRequire(sub) != null) folders.Push(sub);
                    else if (skipped != null) skipped.Add(sub);
                }
                foreach (var file in Directory.GetFiles(folder))
                {
                    var ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".htm" && ext != ".html" && ext != ".xml" && !ext.StartsWith(".fl", StringComparison.Ordinal)) continue;
                    if (TryRequire(file) != null) files.Add(file);
                    else if (skipped != null) skipped.Add(file);
                }
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }
    }
}

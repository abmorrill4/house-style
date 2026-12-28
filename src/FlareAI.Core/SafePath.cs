using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using FlareAI.Core.Style;
using FlareAI.Core.Update;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.Core.Tests")]

namespace FlareAI.Core
{
    /// <summary>
    /// The one check for an id, a path segment or a reference that came from outside (a shared folder, a file, a message)
    /// before it becomes part of a file name. The id, segment and network checks never touch the disk.
    /// </summary>
    public static class SafePath
    {
        private static readonly Regex IdPattern = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$", RegexOptions.CultureInvariant);

        /// <summary>
        /// An id that is safe as a file name: letters, digits, dots, dashes and underscores, starting with a letter or
        /// digit, at most 100 characters, with no "..". No separator, drive or UNC prefix can pass.
        /// </summary>
        public static bool IsValidId(string id) { return id != null && IdPattern.IsMatch(id) && !id.Contains(".."); }

        /// <summary>
        /// One path segment (a file or folder name): not empty, at most 255 characters, no separator, no drive colon,
        /// no control or other character Windows refuses in a name, no "..", and no trailing dot or space.
        /// </summary>
        public static bool IsSafeSegment(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 255) return false;
            if (name == "." || name.Contains("..")) return false;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;   // \ / : * ? " < > | and control characters
            var last = name[name.Length - 1];
            return last != '.' && last != ' ';
        }

        private static readonly Regex ReservedPattern = new Regex(@"^(con|prn|aux|nul|com[0-9]|lpt[0-9]|conin\$|conout\$)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>A name Windows treats as a device (CON, NUL, COM1), with or without an extension.</summary>
        public static bool IsReservedName(string name)
        {
            return name != null && ReservedPattern.IsMatch(name.Split('.')[0].TrimEnd(' '));
        }

        /// <summary>The folder a topic's references stay in: its Flare project, or its own folder outside a project.</summary>
        public static string ProjectRoot(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            return StyleEngine.FlareProjectRoot(file) ?? Path.GetDirectoryName(Path.GetFullPath(file));
        }

        /// <summary>
        /// The full path of a file a topic or snippet refers to, or null when the reference is not read: it must be a
        /// relative path (no UNC, device, rooted or drive form, and no URL) that stays inside <paramref name="projectRoot"/>.
        /// A refused reference is never looked at on disk.
        /// </summary>
        /// <param name="baseFolder">The folder of the file that holds the reference.</param>
        public static string Resolve(string projectRoot, string baseFolder, string reference)
        {
            return Resolve(projectRoot, baseFolder, reference, IsInside);
        }

        /// <param name="onDisk">The only step that touches the disk: given a path already known to be under the root by name.</param>
        internal static string Resolve(string projectRoot, string baseFolder, string reference, Func<string, string, bool> onDisk)
        {
            if (string.IsNullOrEmpty(projectRoot) || baseFolder == null || string.IsNullOrEmpty(reference)) return null;
            var relative = reference.Replace('/', '\\');
            if (relative[0] == '\\' || relative.IndexOfAny(new[] { ':', '?', '*' }) >= 0 || relative.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            try
            {
                var full = Path.GetFullPath(Path.Combine(baseFolder, relative));
                return Under(full, Path.GetFullPath(projectRoot)) && onDisk(full, projectRoot) ? full : null;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return null; }
        }

        /// <summary>
        /// True when <paramref name="path"/> is <paramref name="folder"/> or lies in it, by name and on disk: a junction on
        /// the way must lead back into the folder, and a symbolic link is not followed. The path need not exist.
        /// </summary>
        public static bool IsInside(string path, string folder)
        {
            var full = Path.GetFullPath(path).TrimEnd('\\');
            var root = Path.GetFullPath(folder).TrimEnd('\\');
            if (!Under(full, root)) return false;
            if (full.Length <= root.Length) return true;
            string realRoot = null;
            var current = root;
            foreach (var part in full.Substring(root.Length + 1).Split('\\'))
            {
                current += "\\" + part;
                FindData data;
                var find = FindFirstFile(current, out data);
                if (find == new IntPtr(-1))
                {
                    var error = Marshal.GetLastWin32Error();
                    return error == 2 /* file not found */ || error == 3 /* path not found */;
                }
                FindClose(find);
                if ((data.Attributes & FileAttributes.ReparsePoint) == 0) continue;
                if (data.ReparseTag == 0xA000000C /* symbolic link: it can name a network path, so it is not opened */) return false;
                if (data.ReparseTag != 0xA0000003 /* junction */) continue;   // cloud placeholders and the like stay where they are
                realRoot = realRoot ?? Junction.RealPath(folder);
                var real = Junction.RealPath(current);
                if (realRoot == null || real == null || !Under(real, realRoot)) return false;
            }
            return true;
        }

        /// <summary>A folder that is a junction or symbolic link. A cloud placeholder folder isn't one.</summary>
        internal static bool IsLinkedFolder(string folder)
        {
            FindData data;
            var find = FindFirstFile(folder, out data);
            if (find == new IntPtr(-1)) return false;
            FindClose(find);
            return (data.Attributes & FileAttributes.ReparsePoint) != 0
                   && (data.ReparseTag == 0xA000000C /* symbolic link */ || data.ReparseTag == 0xA0000003 /* junction */);
        }

        // Separator-aware and case-insensitive: "C:\Project" holds "c:\project\a" and not "C:\ProjectOther\a".
        private static bool Under(string path, string folder)
        {
            return (path.TrimEnd('\\') + "\\").StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FindData
        {
            public FileAttributes Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            public uint SizeHigh, SizeLow, ReparseTag, Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
        }

        [DllImport("kernel32.dll", EntryPoint = "FindFirstFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFile(string name, out FindData data);

        [DllImport("kernel32.dll")]
        private static extern bool FindClose(IntPtr find);

        /// <summary>A UNC path (<c>\\host\share</c>): looking at it makes Windows sign in to that host.</summary>
        public static bool IsNetworkPath(string path)
        {
            return !string.IsNullOrEmpty(path) && (path.StartsWith(@"\\") || path.StartsWith("//") || path.StartsWith(@"\/") || path.StartsWith(@"/\"));
        }
    }
}

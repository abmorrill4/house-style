using System;
using System.IO;

namespace FlareAI.Core.Settings
{
    /// <summary>Why one of the writer's own files couldn't be used when it was read.</summary>
    internal enum KeptFile
    {
        /// <summary>It was used, or there was none.</summary>
        None,
        /// <summary>Its content makes no sense, such as a file cut off when the PC lost power.</summary>
        Damaged,
        /// <summary>It couldn't be opened, such as while another program holds it. What it says isn't known.</summary>
        NotRead
    }

    /// <summary>
    /// A file that couldn't be read stands for something the writer chose, so it isn't written over: a damaged one is copied
    /// first, and one that couldn't be opened is left alone.
    /// </summary>
    internal static class KeptFiles
    {
        public static KeptFile Why(Exception reading)
        {
            return reading is IOException || reading is UnauthorizedAccessException ? KeptFile.NotRead : KeptFile.Damaged;
        }

        /// <summary>Copies the damaged file beside itself, named for the time, so that saving over it loses nothing.</summary>
        public static void SetAside(string path)
        {
            if (!File.Exists(path)) return;
            var name = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var copy = name + Path.GetExtension(path);
            for (var i = 2; File.Exists(copy); i++) copy = name + "-" + i + Path.GetExtension(path);
            File.Copy(path, copy);
        }
    }
}

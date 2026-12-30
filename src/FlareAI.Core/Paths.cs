using System;
using System.IO;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.Bench")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.Bench.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.Core.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.CorpusKit.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.Flare.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.GuideCompiler.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.Integration.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.Labeler.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FlareAI.RuleFixtures.Tests")]

namespace FlareAI.Core
{
    /// <summary>
    /// The writer's own data folders (settings, logs, dismissals, saved reviews, writer id). One place, so tests and
    /// harnesses can redirect it to a temp folder instead of the real <c>%APPDATA%\FlareAI</c>.
    /// </summary>
    public static class Paths
    {
        private static string _root;

        /// <summary>
        /// The test projects' folder. Only they can set it (see InternalsVisibleTo above): nothing the writer's computer
        /// holds, such as an environment variable or a file, moves these folders.
        /// </summary>
        internal static string TestProfile;

        /// <summary>
        /// One of Windows' folders for the writer (AppData, Documents). Ask here, never
        /// <see cref="Environment.GetFolderPath(Environment.SpecialFolder)"/>, for a folder anything is written to.
        /// </summary>
        public static string Folder(Environment.SpecialFolder folder)
        {
            return TestProfile == null ? Environment.GetFolderPath(folder) : Path.Combine(TestProfile, folder.ToString());
        }

        /// <summary>The default root: <c>%APPDATA%\FlareAI</c>.</summary>
        public static string DefaultRoot
        {
            get { return Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "FlareAI"); }
        }

        /// <summary>The root in effect. Setting null (or empty) restores <see cref="DefaultRoot"/>.</summary>
        public static string Root
        {
            get { return string.IsNullOrEmpty(_root) ? DefaultRoot : _root; }
            set { _root = value; }
        }

        /// <summary>True when <see cref="Root"/> has been redirected away from the default.</summary>
        public static bool IsRedirected { get { return !string.IsNullOrEmpty(_root); } }

        /// <summary>A file or folder under <see cref="Root"/>.</summary>
        public static string In(string name) { return Path.Combine(Root, name); }

        public static string Settings { get { return In("settings.json"); } }
        public static string DiagLog { get { return In("diag.log"); } }
        /// <summary>The log of document text (Diagnostics command, AI contract breaches); never sent with a report.</summary>
        public static string DiagContentLog { get { return In("diag-content.log"); } }
        public static string Feedback { get { return In("feedback.jsonl"); } }
        public static string Dismissed { get { return In("dismissed.json"); } }
        /// <summary>
        /// The folder of saved AI reviews (<see cref="Actions.ReviewCache"/>). It holds words from topics, so it stays on this
        /// computer (<c>%LOCALAPPDATA%\FlareAI\reviews</c>) and never roams with the profile. A redirected <see cref="Root"/>
        /// takes it along.
        /// </summary>
        public static string Reviews { get { return IsRedirected ? In("reviews") : DefaultReviews; } }

        /// <summary>Where saved reviews are kept when <see cref="Root"/> isn't redirected.</summary>
        public static string DefaultReviews
        {
            get { return Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "FlareAI", "reviews"); }
        }
        /// <summary>
        /// The copies <see cref="Editing.ProjectChange"/> keeps so a change to several project files can be undone. They
        /// hold topic text, so like <see cref="Reviews"/> they stay on this computer.
        /// </summary>
        public static string Changes
        {
            get { return IsRedirected ? In("changes") : Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "FlareAI", "changes"); }
        }
        public static string WriterId { get { return In("writer-id.txt"); } }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// The words a project's topics and snippets write, so that a name of the project's isn't taken for a misspelling.
    /// Read from disk once per project and kept while Flare runs.
    /// </summary>
    internal static class ProjectVocabulary
    {
        // Each word with the one file that writes it, or "" when several do.
        private static readonly Dictionary<string, Dictionary<string, string>> Read =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether a file of the project other than <paramref name="path"/> writes the word; null outside a project.</summary>
        public static Func<string, bool> ElsewhereThan(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                var root = Style.StyleEngine.FlareProjectRoot(path);
                if (root == null) return null;
                var current = Path.GetFullPath(path);
                Dictionary<string, string> words;
                lock (Read)
                    if (!Read.TryGetValue(root, out words)) Read[root] = words = Of(path);
                return word =>
                {
                    string file;
                    return words.TryGetValue(word, out file) && !string.Equals(file, current, StringComparison.OrdinalIgnoreCase);
                };
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Diagnostics.Log("project words: " + ex.GetType().Name);
                return null;
            }
        }

        private static Dictionary<string, string> Of(string path)
        {
            var words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in ActionRunner.ProjectFiles(path, true))
            {
                var text = System.Net.WebUtility.HtmlDecode(Regex.Replace(File.ReadAllText(file), "<[^>]+>", " "));
                var full = Path.GetFullPath(file);
                foreach (Match m in Regex.Matches(text, @"\p{L}+(?:['’]\p{L}+)*"))
                {
                    string known;
                    if (!words.TryGetValue(m.Value, out known)) words[m.Value] = full;
                    else if (known != full) words[m.Value] = "";
                }
            }
            return words;
        }
    }
}

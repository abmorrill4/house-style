using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FlareAI.Core.Editing
{
    /// <summary>The topic templates in Flare's template folders: the factory ones and those added in Template Manager.</summary>
    public static class TemplateFolders
    {
        private const int Most = 200;

        /// <summary>
        /// Each template as the name to show ("Factory Templates\NewTopic") and its file, grouped by folder in Flare's
        /// order. A folder keeps topic templates in its Content folder; one without it keeps them at the top.
        /// </summary>
        /// <param name="folders">Each folder's name and path.</param>
        public static List<KeyValuePair<string, string>> Topics(IEnumerable<KeyValuePair<string, string>> folders)
        {
            var found = new List<KeyValuePair<string, string>>();
            foreach (var folder in folders ?? Enumerable.Empty<KeyValuePair<string, string>>())
            {
                try
                {
                    var root = Path.Combine(folder.Value, "Content");
                    var option = SearchOption.AllDirectories;
                    if (!Directory.Exists(root)) { root = folder.Value; option = SearchOption.TopDirectoryOnly; }
                    if (!Directory.Exists(root)) continue;
                    root = root.TrimEnd('\\');
                    foreach (var file in Directory.GetFiles(root, "*.htm*", option).Where(f => SafePath.IsInside(f, root))
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(Most))
                    {
                        var relative = file.Substring(root.Length + 1);
                        var name = folder.Key + "\\" + relative.Substring(0, relative.Length - Path.GetExtension(relative).Length);
                        found.Add(new KeyValuePair<string, string>(name, file));
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    Diagnostics.Log("template folder: " + ex.GetType().Name);
                }
            }
            return found;
        }
    }
}

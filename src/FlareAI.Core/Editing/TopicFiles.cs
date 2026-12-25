using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// The topics of a folder, each once. Two searches for *.htm and *.html don't give that: on .NET Framework a
    /// three-letter pattern such as *.htm also matches .html.
    /// </summary>
    internal static class TopicFiles
    {
        /// <summary>Every .htm and .html file under <paramref name="folder"/>, and every .flsnp when <paramref name="snippets"/>.</summary>
        public static IEnumerable<string> Under(string folder, bool snippets = false)
        {
            return Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f =>
            {
                var ext = Path.GetExtension(f);
                return ext.Equals(".htm", StringComparison.OrdinalIgnoreCase) || ext.Equals(".html", StringComparison.OrdinalIgnoreCase)
                       || (snippets && ext.Equals(".flsnp", StringComparison.OrdinalIgnoreCase));
            });
        }
    }
}

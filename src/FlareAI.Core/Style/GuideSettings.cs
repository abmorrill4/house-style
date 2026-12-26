using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FlareAI.Core.Style
{
    /// <summary>
    /// A style guide's own settings, in FlareAI\guide.txt ("name = …", "google = off"): the name writers see, and whether
    /// Google's rules apply too. The file is in a shared folder, so it is untrusted: the name is cleaned and limited, and
    /// only the exact value "off" turns Google's rules off. Nothing in it is used as a path or a command.
    /// Who can change the guide is FlareAI\owners.txt, as before.
    /// </summary>
    public sealed class GuideSettings
    {
        public const string FileRelative = @"FlareAI\guide.txt";
        public const int MaxNameLength = 60;
        private const int MaxBytes = 16 * 1024;

        /// <summary>What the writer's own guide is called.</summary>
        public const string PersonalName = "My style guide";

        /// <summary>The name the guide gives itself (cleaned), or null when it gives none.</summary>
        public string Name { get; set; }
        /// <summary>False uses the guide alone, false only when the file says so; null when the file says nothing.</summary>
        public bool? UseGoogle { get; set; }

        // Labels House Style uses for other places: a guide can't pass itself off as one of them.
        private static readonly string[] Reserved = { "Google", "My style guide", "Starter rules", "This project", "Built-in checks", "AI", "Default" };

        /// <summary>True for a name House Style uses for something else, or one made to look like it.</summary>
        public static bool IsReserved(string name)
        {
            var clean = Clean(name);
            if (clean == null) return false;
            var key = Skeleton(clean);
            if (Reserved.Any(r => Skeleton(r) == key)) return true;
            // "Google's guide", "Google style guide" and the like read as Google's own rules.
            var words = key.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.EndsWith("'s") || w.EndsWith("\u2019s") ? w.Substring(0, w.Length - 2) : w)
                .Where(w => w != "the" && w != "style" && w != "guide" && w != "rules").ToList();
            return words.Count == 1 && words[0] == "google";
        }

        /// <summary>The name as it looks: lower case, without accents, with Cyrillic and Greek look-alikes as Latin letters.</summary>
        private static string Skeleton(string s)
        {
            const string from = "\u0430\u0435\u043E\u0440\u0441\u0443\u0445\u0456\u0455\u0458\u0501\u051B\u0261\u0581\u03BF\u03B9\u03B1\u03BD\u0131";
            const string to = "aeopcyxisjdqggoiavi";
            var sb = new StringBuilder();
            try { s = s.Normalize(NormalizationForm.FormKD); }
            catch (ArgumentException) { }   // a broken surrogate pair: compare as written
            foreach (var c in s)
            {
                if (char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                var lower = char.ToLowerInvariant(c);
                var i = from.IndexOf(lower);
                sb.Append(i < 0 ? lower : to[i]);
            }
            return sb.ToString();
        }

        /// <summary>One line of printable text, trimmed and limited; null when nothing usable is left.</summary>
        public static string CleanName(string name)
        {
            return IsReserved(name) ? null : Clean(name);
        }

        private static string Clean(string name)
        {
            if (name == null) return null;
            var sb = new StringBuilder();
            foreach (var c in name)
            {
                var k = char.GetUnicodeCategory(c);
                if (k == UnicodeCategory.Format || k == UnicodeCategory.OtherNotAssigned || k == UnicodeCategory.PrivateUse) continue;
                sb.Append(char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c);
            }
            var s = string.Join(" ", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            if (s.Length > MaxNameLength) s = s.Substring(0, char.IsHighSurrogate(s[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength).TrimEnd();
            return s.Length == 0 ? null : s;
        }

        /// <summary>The settings of the guide at <paramref name="root"/>. Never throws: a missing or unreadable file says nothing.</summary>
        public static GuideSettings Read(string root)
        {
            var s = new GuideSettings();
            if (string.IsNullOrEmpty(root)) return s;
            try
            {
                var file = new FileInfo(Path.Combine(root, FileRelative));
                if (!file.Exists || file.Length > MaxBytes) return s;
                foreach (var raw in File.ReadAllLines(file.FullName, Encoding.UTF8))
                {
                    var line = raw.Trim().TrimStart('\uFEFF');
                    var eq = line.IndexOf('=');
                    if (line.StartsWith("#") || eq <= 0) continue;
                    var key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    var value = line.Substring(eq + 1).Trim();
                    if (key == "name") s.Name = CleanName(value);
                    else if (key == "google") s.UseGoogle = !value.Equals("off", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex) { Diagnostics.Log("style guide settings", ex); }
            return s;
        }

        /// <summary>Writes FlareAI\guide.txt. Throws <see cref="GuideWriteException"/> naming the file when it can't be written.</summary>
        public void Save(string root)
        {
            var file = Path.Combine(root, FileRelative);
            var lines = new List<string> { "# Change these in House Style > Style Guide Settings." };
            var name = CleanName(Name);
            if (name != null) lines.Add("name = " + name);
            if (UseGoogle.HasValue) lines.Add("google = " + (UseGoogle.Value ? "on" : "off"));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
            {
                throw new GuideWriteException(file, ex);
            }
        }

        /// <summary>
        /// What writers see for a team guide: the name in its settings, else the name it gives its layer (FlareAI\layer.txt,
        /// unless that is the starter guide's "company"), else its folder's name.
        /// </summary>
        /// <param name="folder">The configured folder, when <paramref name="root"/> is a saved copy of it.</param>
        public static string DisplayName(string root, string folder = null)
        {
            var name = Read(root).Name;
            if (name != null) return name;
            try
            {
                var layer = Path.Combine(root, @"FlareAI\layer.txt");
                if (File.Exists(layer))
                {
                    var declared = CleanName(File.ReadAllLines(layer).Select(l => l.Split('#')[0].Trim()).FirstOrDefault(l => l.Length > 0));
                    if (declared != null && !declared.Equals("company", StringComparison.OrdinalIgnoreCase)) return declared;
                }
            }
            catch (Exception ex) { Diagnostics.Log("style guide name", ex); }
            try { return Path.GetFileName((folder ?? root ?? "").Trim().TrimEnd('\\', '/')); }
            catch (Exception) { return ""; }
        }
    }
}

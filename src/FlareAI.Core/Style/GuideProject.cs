using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;

namespace FlareAI.Core.Style
{
    /// <summary>Creating a team's style guide project: New Style Guide, Share with My Team and Style Guide Settings.</summary>
    public static class GuideProject
    {
        /// <summary>The template's folder name in the plugin folder.</summary>
        public const string TemplateFolder = "GuideTemplate";

        private static readonly string StyleRel = Path.Combine(Path.Combine("Content", "Resources"), "StyleGuide");

        public static string Template(string pluginDir) { return Path.Combine(pluginDir, TemplateFolder); }

        /// <summary>Why a guide can't be created with this name in this folder, or null.</summary>
        public static string Problem(string name, string folder, params string[] notInside)
        {
            if (GuideSettings.CleanName(name) == null) return "Enter a name for your style guide.";
            folder = (folder ?? "").Trim();
            if (folder.Length == 0) return "Choose a folder for your style guide.";
            try
            {
                if (!Path.IsPathRooted(folder) || Path.GetPathRoot(folder).Length < 3) return "Enter the folder's full path.";
                var full = Path.GetFullPath(folder).TrimEnd('\\');
                foreach (var other in notInside ?? new string[0])
                    if (!string.IsNullOrEmpty(other) && Settings.PluginSettings.IsUnder(full, other)) return "Choose a folder outside House Style's own folders.";
                if (File.Exists(full)) return "Choose a folder, not a file.";
                if (Directory.Exists(full) && Directory.GetFileSystemEntries(full).Any(e => !Path.GetFileName(e).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                    return "Choose an empty folder.";
            }
            catch (Exception ex)
            {
                Diagnostics.Log("new style guide folder", ex);
                return "House Style can't use this folder. Choose another one.";
            }
            return null;
        }

        /// <summary>
        /// Creates an empty style guide project in <paramref name="folder"/> from the template shipped with House Style:
        /// no rules and no glossary terms. Throws <see cref="GuideWriteException"/> when the folder can't be written.
        /// </summary>
        public static void Create(string templateDir, string folder, string name, bool useGoogle = true)
        {
            var problem = Problem(name, folder);
            if (problem != null) throw new InvalidOperationException(problem);
            if (!Directory.Exists(templateDir)) throw new DirectoryNotFoundException("House Style's style guide template is missing. Reinstall House Style.");
            var target = Path.GetFullPath(folder.Trim()).TrimEnd('\\');
            try
            {
                var projects = new List<string>();
                foreach (var file in Directory.GetFiles(templateDir, "*", SearchOption.AllDirectories))
                {
                    var rel = file.Substring(Path.GetFullPath(templateDir).TrimEnd('\\').Length + 1);
                    if (rel.EndsWith(".flprj", StringComparison.OrdinalIgnoreCase)) projects.Add(rel);
                    else Copy(file, Path.Combine(target, rel));
                }
                new GuideSettings { Name = name, UseGoogle = useGoogle }.Save(target);
                foreach (var rel in projects) Copy(Path.Combine(templateDir, rel), Path.Combine(target, rel));   // last: a half-made guide isn't a project
            }
            catch (GuideWriteException) { throw; }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
            {
                throw new GuideWriteException(target, ex);
            }
        }

        /// <summary>
        /// Share with My Team: a new guide in <paramref name="folder"/> holding what the writer lints with today, which is
        /// the starter rules that come with House Style and, over them, the writer's own rules and changes.
        /// </summary>
        public static void Share(string templateDir, string bundledGuide, string personalGuide, string folder, string name)
        {
            var useGoogle = GuideSettings.Read(personalGuide).UseGoogle != false;
            Create(templateDir, folder, name, useGoogle);
            var target = Path.GetFullPath(folder.Trim()).TrimEnd('\\');
            try
            {
                var starter = Path.Combine(bundledGuide, Path.Combine(StyleRel, "Company"));
                if (Directory.Exists(starter))
                    foreach (var file in Directory.GetFiles(starter, "*", SearchOption.AllDirectories))
                        if (!Path.GetFileName(file).Equals("About.htm", StringComparison.OrdinalIgnoreCase))
                            Copy(file, Path.Combine(target, Path.Combine(Path.Combine(StyleRel, "Company"), file.Substring(starter.Length + 1))));
                if (!GuideSeed.IsSeeded(personalGuide)) return;
                var mine = Path.GetFullPath(personalGuide).TrimEnd('\\');
                var google = Path.Combine(StyleRel, "Google") + "\\";
                foreach (var sub in new[] { StyleRel, @"Project\VariableSets", @"Project\Glossaries" })
                {
                    var dir = Path.Combine(mine, sub);
                    if (!Directory.Exists(dir)) continue;
                    foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        var rel = file.Substring(mine.Length + 1);
                        if (!rel.StartsWith(google, StringComparison.OrdinalIgnoreCase)) Copy(file, Path.Combine(target, rel));
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
            {
                throw new GuideWriteException(target, ex);
            }
        }

        /// <summary>
        /// After sharing, the writer's changes are in the team's guide, so their own guide is set aside (kept as a backup):
        /// otherwise it would keep overriding what the team decides. Returns the backup folder, or null when there was none.
        /// </summary>
        public static string SetAside(string personalGuide)
        {
            if (!GuideSeed.IsSeeded(personalGuide)) return null;
            var root = Path.GetFullPath(personalGuide).TrimEnd('\\');
            var backup = root + ".backup-" + DateTime.Now.ToString("yyyy-MM-dd");
            for (var i = 2; Directory.Exists(backup); i++) backup = root + ".backup-" + DateTime.Now.ToString("yyyy-MM-dd") + "-" + i;
            try { Directory.Move(root, backup); }
            catch (Exception ex) { Diagnostics.Log("share style guide: set your own guide aside", ex); return null; }
            Diagnostics.Log("Your style guide was shared; your own copy is kept at " + backup);
            return backup;
        }

        private static void Copy(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to, true);
            File.SetAttributes(to, FileAttributes.Normal);   // the plugin folder may hand out read-only copies
        }

        // ---- Style Guide Settings --------------------------------------------------------------------------------

        /// <summary>Owner ids as typed, one per line: trimmed, comments and repeats dropped.</summary>
        public static List<string> ParseOwners(string text)
        {
            return (text ?? "").Split(new[] { '\r', '\n', ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => new string(l.Split('#')[0].Where(c => !char.IsControl(c)).ToArray()).Trim())
                .Where(l => l.Length > 0 && l.Length <= 200)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Why these owners can't be saved, or null. An empty list is fine when anyone can change the guide.</summary>
        public static string OwnersProblem(Team team, bool ownersApprove, IList<string> owners)
        {
            if (!ownersApprove) return null;
            if (owners == null || owners.Count == 0) return "Add at least one owner.";
            if (!owners.Any(o => o.Equals(team.Writer, StringComparison.OrdinalIgnoreCase) || o.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)))
                return "Add yourself to the owners (" + team.Writer + "), or you can't change these settings again.";
            return null;
        }

        /// <summary>
        /// Saves the guide in use: FlareAI\guide.txt, and for a team guide FlareAI\owners.txt (deleted when anyone can
        /// change the guide). Follows the owner rules: only an owner of a guide with owners may save.
        /// </summary>
        /// <param name="owners">The owners when they approve changes; null or empty lets anyone on the team change the guide.</param>
        public static void SaveSettings(Team team, string name, bool useGoogle, IList<string> owners)
        {
            if (team == null || team.GuideRoot == null) throw new InvalidOperationException("No style guide is set up. Choose one in Settings.");
            GuideOverrides.RefuseUnreachable(team);
            team.Recheck();
            team.EnsureOwner();
            var approve = owners != null && owners.Count > 0;
            var problem = team.IsPersonal ? null : OwnersProblem(team, approve, owners);
            if (problem != null) throw new InvalidOperationException(problem);
            var root = team.WritableGuide();
            new GuideSettings { Name = team.IsPersonal ? null : name, UseGoogle = useGoogle }.Save(root);
            if (team.IsPersonal) return;
            var file = Path.Combine(root, @"FlareAI\owners.txt");
            try
            {
                if (!approve) { if (File.Exists(file)) File.Delete(file); }
                else File.WriteAllLines(file, new[] { "# Style guide owners, one email or Windows user name per line." }.Concat(owners).ToArray());
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
            {
                throw new GuideWriteException(file, ex);
            }
            team.Recheck();
        }
    }
}

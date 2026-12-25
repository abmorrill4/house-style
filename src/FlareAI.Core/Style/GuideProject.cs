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

        /// <summary>The folder's full path without a trailing separator, except for a drive root ("D:\" stays a root).</summary>
        public static string FullFolder(string folder)
        {
            var full = Path.GetFullPath((folder ?? "").Trim());
            return string.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase) && full.Length <= 3 ? full : full.TrimEnd('\\');
        }

        /// <summary>Why this can't be a guide's name, or null.</summary>
        public static string NameProblem(string name)
        {
            if (GuideSettings.IsReserved(name)) return "That name is already used by House Style. Enter a different name.";
            return GuideSettings.CleanName(name) == null ? "Enter a name for your style guide." : null;
        }

        /// <summary>Why a guide can't be created with this name in this folder, or null.</summary>
        public static string Problem(string name, string folder, params string[] notInside)
        {
            var named = NameProblem(name);
            if (named != null) return named;
            folder = (folder ?? "").Trim();
            if (folder.Length == 0) return "Choose a folder for your style guide.";
            try
            {
                if (!Path.IsPathRooted(folder) || Path.GetPathRoot(folder).Length < 3) return "Enter the folder's full path.";
                var full = FullFolder(folder);
                foreach (var other in notInside ?? new string[0])
                    if (!string.IsNullOrEmpty(other) && Settings.PluginSettings.IsUnder(full, other)) return "Choose a folder outside House Style's own folders.";
                if (File.Exists(full)) return "Choose a folder, not a file.";
                if (InProjectContent(full)) return "Choose a folder outside your Flare project's Content folder.";
                if (Directory.Exists(full) && Directory.GetFileSystemEntries(full).Any(e => !Keep(e)))
                    return "Choose an empty folder.";
            }
            catch (Exception ex)
            {
                Diagnostics.Log("new style guide folder", ex);
                return "House Style can't use this folder. Choose another one.";
            }
            return null;
        }

        /// <summary>What an "empty" folder may already hold, and what cleaning up never removes: a fresh clone's .git.</summary>
        private static bool Keep(string entry)
        {
            var name = Path.GetFileName(entry);
            return name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || (name.Equals(".git", StringComparison.OrdinalIgnoreCase) && Directory.Exists(entry));
        }

        private static bool InProjectContent(string full)
        {
            for (var d = new DirectoryInfo(full); d != null && d.Parent != null; d = d.Parent)
                if (d.Name.Equals("Content", StringComparison.OrdinalIgnoreCase) && d.Parent.Exists && d.Parent.GetFiles("*.flprj").Length > 0)
                    return true;
            return false;
        }

        /// <summary>Takes back what was written into a folder that was empty (or not there) before.</summary>
        private static void Undo(string target, bool existed)
        {
            try
            {
                if (!Directory.Exists(target)) return;
                foreach (var e in Directory.GetFileSystemEntries(target))
                {
                    if (Keep(e)) continue;
                    if (Directory.Exists(e)) Directory.Delete(e, true);
                    else File.Delete(e);
                }
                if (!existed) Directory.Delete(target);
            }
            catch (Exception ex) { Diagnostics.Log("new style guide cleanup", ex); }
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
            var target = FullFolder(folder);
            var existed = Directory.Exists(target);
            var made = false;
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
                made = true;
            }
            catch (GuideWriteException) { throw; }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
            {
                throw new GuideWriteException(target, ex);
            }
            finally { if (!made) Undo(target, existed); }
        }

        /// <summary>
        /// Share with My Team: a new guide in <paramref name="folder"/> holding what the writer lints with today, which is
        /// the starter rules that come with House Style and, over them, the writer's own rules and changes. The writer's
        /// rule changes go into the team's own changes topic, so the owners' later changes replace them. Their own guide is
        /// then set aside; when anything fails, the folder is left as it was. Returns the backup folder, or null.
        /// Copied: the writer's StyleGuide topics and files, variables, glossaries, condition tag sets, FlareAI\prompts,
        /// models.json and attribution.txt. Not copied: owners (chosen in Style Guide Settings) and the writer's own markers.
        /// </summary>
        public static string Share(string templateDir, string bundledGuide, string personalGuide, string folder, string name)
        {
            var useGoogle = GuideSettings.Read(personalGuide).UseGoogle != false;
            var target = FullFolder(folder);
            var existed = Directory.Exists(target);
            Create(templateDir, folder, name, useGoogle);
            var shared = false;
            try
            {
                var starter = Path.Combine(bundledGuide, Path.Combine(StyleRel, "Company"));
                if (Directory.Exists(starter))
                    foreach (var file in Directory.GetFiles(starter, "*", SearchOption.AllDirectories))
                        if (!Path.GetFileName(file).Equals("About.htm", StringComparison.OrdinalIgnoreCase))
                            Copy(file, Path.Combine(target, Path.Combine(Path.Combine(StyleRel, "Company"), file.Substring(starter.Length + 1))));
                string backup = null;
                if (GuideSeed.IsSeeded(personalGuide))
                {
                    CopyOwn(Path.GetFullPath(personalGuide).TrimEnd('\\'), target);
                    backup = SetAside(personalGuide);
                }
                shared = true;
                return backup;
            }
            catch (GuideWriteException) { throw; }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
            {
                throw new GuideWriteException(target, ex);
            }
            finally { if (!shared) Undo(target, existed); }
        }

        private static void CopyOwn(string mine, string target)
        {
            var changes = GuideOverrides.Read(mine);
            var google = Path.Combine(StyleRel, "Google") + "\\";
            var copied = new List<string>();
            foreach (var sub in new[] { StyleRel, @"Project\VariableSets", @"Project\Glossaries", @"Project\ConditionTagSets", @"FlareAI\prompts" })
            {
                var dir = Path.Combine(mine, sub);
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    var rel = file.Substring(mine.Length + 1);
                    if (rel.StartsWith(google, StringComparison.OrdinalIgnoreCase)) continue;
                    Copy(file, Path.Combine(target, rel));
                    copied.Add(Path.Combine(target, rel));
                }
            }
            foreach (var rel in new[] { @"FlareAI\models.json", @"FlareAI\attribution.txt" })
                if (File.Exists(Path.Combine(mine, rel))) Copy(Path.Combine(mine, rel), Path.Combine(target, rel));
            MergeChanges(changes, target, copied);
        }

        /// <summary>
        /// Puts the writer's rule changes where the team's changes are written, and nowhere else, so that a change an owner
        /// makes later replaces them.
        /// </summary>
        private static void MergeChanges(List<RuleOverride> changes, string target, List<string> copied)
        {
            if (changes.Count == 0) return;
            var ids = changes.Select(c => c.RuleId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var file in GuideOverrides.Read(target).Select(o => o.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
                foreach (var id in ids) GuideOverrides.Remove(file, id);
            var own = copied.FirstOrDefault(f => Path.GetFileName(f).Equals(GuideSeed.PersonalTopic, StringComparison.OrdinalIgnoreCase));
            if (own != null && File.Exists(own) && GuideOverrides.ReadTopic(own).Count == 0 && !File.ReadAllText(own).Contains("<li"))
                File.Delete(own);
            foreach (var c in changes) GuideOverrides.Carry(target, c);
        }

        /// <summary>
        /// After sharing, the writer's changes are in the team's guide, so their own guide is set aside (kept as a backup):
        /// otherwise it would keep overriding what the team decides. Returns the backup folder, or null when there was none.
        /// Throws <see cref="InvalidOperationException"/> when it can't be moved.
        /// </summary>
        public static string SetAside(string personalGuide)
        {
            if (!GuideSeed.IsSeeded(personalGuide)) return null;
            var root = Path.GetFullPath(personalGuide).TrimEnd('\\');
            var backup = root + ".backup-" + DateTime.Now.ToString("yyyy-MM-dd");
            for (var i = 2; Directory.Exists(backup); i++) backup = root + ".backup-" + DateTime.Now.ToString("yyyy-MM-dd") + "-" + i;
            try { Directory.Move(root, backup); }
            catch (Exception ex)
            {
                Diagnostics.Log("share style guide: set your own guide aside", ex);
                throw new InvalidOperationException("House Style couldn't move your own style guide, so nothing was shared. Close any files from it, then try again.", ex);
            }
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

        /// <summary>Why this writer can't change the settings of the guide in use, or null.</summary>
        public static string Locked(Team team)
        {
            var personal = team.IsPersonal;
            if (!personal && !Directory.Exists(team.GuideRoot)) return GuideWriteException.UnreachableMessage;
            var cantWrite = team.Recheck();
            if (!personal && team.OwnersProblem != null) return "House Style can't read the owners list, so you can't change these settings.";
            if (!team.IsOwner) return "Only the owners (" + team.OwnerNames + ") can change these settings.";
            if (!personal && cantWrite != null) return "You can't save files in this guide's folder, so you can't change these settings.";
            return null;
        }

        /// <summary>FlareAI\owners.txt as it is now, or null when there is none: Style Guide Settings keeps it from when it opened.</summary>
        public static string OwnersText(Team team)
        {
            try
            {
                var file = team == null || team.GuideRoot == null ? null : Path.Combine(team.GuideRoot, @"FlareAI\owners.txt");
                return file != null && File.Exists(file) ? File.ReadAllText(file) : null;
            }
            catch (Exception ex) { Diagnostics.Log("owners list", ex); return null; }
        }

        private const string OwnersHeader = "# Style guide owners, one email or Windows user name per line.";

        /// <summary>The owners file with these owners, keeping its comments; null when there is nothing to keep.</summary>
        private static string[] OwnersLines(string before, IList<string> owners)
        {
            var lines = new List<string>();
            var left = owners.ToList();
            foreach (var line in (before ?? "").Replace("\r\n", "\n").TrimEnd('\n').Split('\n'))
            {
                var id = line.Split('#')[0].Trim();
                if (id.Length == 0) { if (line.Trim().Length > 0) lines.Add(line); continue; }
                var i = left.FindIndex(o => o.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (i < 0) continue;
                lines.Add(line);
                left.RemoveAt(i);
            }
            if (owners.Count == 0) return lines.Any(l => l.Trim() != OwnersHeader) ? lines.ToArray() : null;
            if (lines.Count == 0) lines.Add(OwnersHeader);
            lines.AddRange(left);
            return lines.ToArray();
        }

        /// <summary>Why these owners can't be saved, or null. An empty list is fine when anyone can change the guide.</summary>
        public static string OwnersProblem(Team team, bool ownersApprove, IList<string> owners)
        {
            if (!ownersApprove) return null;
            if (owners == null || owners.Count == 0) return "Add at least one owner.";
            if (!owners.Any(o => o.Equals(team.Writer, StringComparison.OrdinalIgnoreCase) || o.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)))
                return "Add yourself (" + team.Writer + ") to the owners so you can still change these settings.";
            return null;
        }

        /// <summary>
        /// Saves the guide in use: FlareAI\guide.txt, and for a team guide FlareAI\owners.txt (deleted when anyone can
        /// change the guide). Follows the owner rules: only an owner of a guide with owners may save.
        /// </summary>
        /// <param name="owners">The owners when they approve changes; null or empty lets anyone on the team change the guide.</param>
        /// <param name="ownersAtOpen">What <see cref="OwnersText"/> gave when the writer started: a list someone else has
        /// changed since is never written over.</param>
        public static void SaveSettings(Team team, string name, bool useGoogle, IList<string> owners, string ownersAtOpen)
        {
            if (team == null || team.GuideRoot == null) throw new InvalidOperationException("No style guide is set up. Choose one in Settings.");
            GuideOverrides.RefuseUnreachable(team);
            team.Recheck();
            team.EnsureOwner();
            var approve = owners != null && owners.Count > 0;
            var problem = team.IsPersonal ? null : OwnersProblem(team, approve, owners);
            if (problem != null) throw new InvalidOperationException(problem);
            var root = team.WritableGuide();
            if (!team.IsPersonal && !string.Equals(OwnersText(team), ownersAtOpen, StringComparison.Ordinal))
                throw new InvalidOperationException("Someone else changed the owners list while you were working. Close this window, open it again, and make your change.");
            new GuideSettings { Name = team.IsPersonal ? null : name, UseGoogle = useGoogle }.Save(root);
            if (team.IsPersonal) return;
            var file = Path.Combine(root, @"FlareAI\owners.txt");
            try
            {
                var lines = OwnersLines(ownersAtOpen, approve ? owners : new List<string>());
                if (lines != null) File.WriteAllLines(file, lines);
                else if (File.Exists(file)) File.Delete(file);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
            {
                throw new GuideWriteException(file, ex);
            }
            team.Recheck();
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Actions
{
    /// <summary>How often fixes of each kind and source were made and ignored. No topic text.</summary>
    public sealed class FixCounts
    {
        private readonly Dictionary<string, int[]> _counts = new Dictionary<string, int[]>(StringComparer.Ordinal);
        /// <summary>Kinds the writer asked to keep seeing: the counts don't change their level.</summary>
        internal HashSet<string> Kept = new HashSet<string>(StringComparer.Ordinal);

        private static string Key(string kind, string source) { return kind + "|" + source; }

        public bool Get(string kind, string source, out int changed, out int ignored)
        {
            int[] c;
            var found = _counts.TryGetValue(Key(kind, source), out c) && !Kept.Contains(kind);
            changed = found ? c[0] : 0;
            ignored = found ? c[1] : 0;
            return found;
        }

        public void Add(string kind, string source, int changed, int ignored)
        {
            int[] c;
            if (!_counts.TryGetValue(Key(kind, source), out c)) _counts[Key(kind, source)] = c = new int[2];
            c[0] += changed;
            c[1] += ignored;
        }

        internal JObject ToJson()
        {
            var o = new JObject();
            foreach (var kv in _counts) o[kv.Key] = new JArray(kv.Value[0], kv.Value[1]);
            return o;
        }

        /// <summary>Adds what a file says, taking only known kinds and sources and numbers within <paramref name="most"/>.</summary>
        internal void Read(JToken counts, int most)
        {
            var o = counts as JObject;
            if (o == null) return;
            foreach (var p in o.Properties())
            {
                var parts = p.Name.Split('|');
                var pair = p.Value as JArray;
                if (parts.Length != 2 || !FixKind.All.Contains(parts[0]) || !FixMemory.Sources.Contains(parts[1]) || pair == null || pair.Count != 2 ||
                    pair[0].Type != JTokenType.Integer || pair[1].Type != JTokenType.Integer) continue;
                var a = pair[0].ToString();
                var b = pair[1].ToString();
                int changed, ignored;
                if (!int.TryParse(a, out changed) || !int.TryParse(b, out ignored) || changed < 0 || ignored < 0) continue;
                Add(parts[0], parts[1], Math.Min(changed, most), Math.Min(ignored, most));
            }
        }
    }

    /// <summary>
    /// What Fix Grammar learns from Change and Ignore. The writer's counts stay in %APPDATA%\FlareAI\fix-choices.json;
    /// with a team, each writer also has a file in the team guide's FlareAI\fix-choices folder. That folder is shared, so
    /// only bounded numbers for known kinds are read from it and nothing in it names a path.
    /// </summary>
    public sealed class FixMemory
    {
        internal static readonly string[] Sources = { FixConfidence.Proof, FixConfidence.Chosen, FixConfidence.Split, FixConfidence.Check };
        internal const int IgnoresToStop = 3;
        private const int MaxBytes = 64 * 1024, MaxTeamFiles = 200, MostPerTeamWriter = 100, MaxStopped = 2000;

        private readonly string _file, _teamGuide, _teamFolder, _project;
        private readonly FixCounts _own = new FixCounts();
        private readonly Dictionary<string, int> _stopped = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> _kept = new HashSet<string>(StringComparer.Ordinal);
        private string _writer;

        private FixMemory(string file, string teamGuide, string project)
        {
            _file = file;
            _teamGuide = teamGuide;
            _teamFolder = teamGuide == null ? null : Path.Combine(teamGuide, @"FlareAI\fix-choices");
            _project = project ?? "";
        }

        /// <param name="teamGuide">The team guide's folder to share counts in, or null to keep them on this computer.</param>
        /// <param name="project">The open project's folder, which ignored replacements are remembered for.</param>
        public static FixMemory Open(string teamGuide, string project)
        {
            var memory = new FixMemory(Path.Combine(Paths.Root, "fix-choices.json"), string.IsNullOrEmpty(teamGuide) ? null : teamGuide, project);
            memory.Load();
            return memory;
        }

        private void Load()
        {
            var o = ReadJson(_file);
            if (o != null)
            {
                _writer = o.Value<string>("writer");
                _own.Read(o["counts"], int.MaxValue / 4);
                var stopped = o["stopped"] as JObject;
                if (stopped != null) foreach (var p in stopped.Properties()) if (p.Value.Type == JTokenType.Integer) _stopped[p.Name] = (int)p.Value;
                var kept = o["kept"] as JArray;
                if (kept != null) foreach (var k in kept) if (FixKind.All.Contains((string)k)) _kept.Add((string)k);
            }
            Guid id;
            if (!Guid.TryParse(_writer, out id)) _writer = Guid.NewGuid().ToString("N");
        }

        private static JObject ReadJson(string file)
        {
            try
            {
                var info = new FileInfo(file);
                return info.Exists && info.Length <= MaxBytes ? JObject.Parse(File.ReadAllText(file, Encoding.UTF8)) : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Newtonsoft.Json.JsonException)
            {
                Diagnostics.Log("fix choices not read: " + ex.GetType().Name);
                return null;
            }
        }

        /// <summary>The counts in effect: the writer's own, with the rest of the team's when they are shared.</summary>
        public FixCounts Counts()
        {
            var all = new FixCounts();
            all.Read(_own.ToJson(), int.MaxValue / 4);
            foreach (var file in TeamFiles())
            {
                var o = ReadJson(file);
                if (o != null) all.Read(o["counts"], MostPerTeamWriter);
            }
            all.Kept = _kept;
            return all;
        }

        // The other writers' files. A name that isn't one House Style writes is passed over.
        private IEnumerable<string> TeamFiles()
        {
            if (_teamFolder == null) return new string[0];
            try
            {
                if (!Directory.Exists(_teamFolder)) return new string[0];
                Guid id;
                return Directory.EnumerateFiles(_teamFolder, "*.json")
                    .Where(f => Guid.TryParseExact(Path.GetFileNameWithoutExtension(f), "N", out id) && Path.GetFileNameWithoutExtension(f) != _writer)
                    .Take(MaxTeamFiles).ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Diagnostics.Log("team fix choices not read: " + ex.GetType().Name);
                return new string[0];
            }
        }

        /// <summary>A replacement's mark in this project. A hash, so the file holds none of the topic's words.</summary>
        private string Mark(Suggestion change)
        {
            var text = new StringBuilder(_project.ToLowerInvariant());
            foreach (var e in change.Edits) text.Append('\n').Append(e.Original.Substring(e.Start, e.Length)).Append('\t').Append(e.Text);
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())), 0, 16).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Whether the writer has ignored this very replacement often enough in this project.</summary>
        public bool Stopped(Suggestion change)
        {
            int n;
            return _stopped.TryGetValue(Mark(change), out n) && n >= IgnoresToStop;
        }

        /// <summary>Counts a fix the writer made or ignored, and saves.</summary>
        public void Record(Suggestion change, bool made)
        {
            _own.Add(change.Kind, change.Source, made ? 1 : 0, made ? 0 : 1);
            var mark = Mark(change);
            int n;
            _stopped.TryGetValue(mark, out n);
            if (made) _stopped.Remove(mark);
            else if (_stopped.Count < MaxStopped || n > 0) _stopped[mark] = n + 1;
            Save();
        }

        /// <summary>Keeps showing a kind the choices had taken off the list.</summary>
        public void Keep(string kind)
        {
            if (!FixKind.All.Contains(kind)) return;
            _kept.Add(kind);
            Save();
        }

        private void Save()
        {
            var counts = _own.ToJson();
            Write(_file, new JObject
            {
                ["writer"] = _writer, ["counts"] = counts,
                ["stopped"] = JObject.FromObject(_stopped), ["kept"] = new JArray(_kept.OrderBy(k => k, StringComparer.Ordinal).Cast<object>().ToArray())
            });
            // A team guide that isn't there (offline, renamed) is never made again on this PC.
            if (_teamFolder != null && Directory.Exists(_teamGuide)) Write(Path.Combine(_teamFolder, _writer + ".json"), new JObject { ["counts"] = counts });
        }

        // Losing a count is no reason to stop the writer.
        private static void Write(string file, JObject content)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, content.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Diagnostics.Log("fix choices not saved: " + ex.GetType().Name);
            }
        }
    }
}

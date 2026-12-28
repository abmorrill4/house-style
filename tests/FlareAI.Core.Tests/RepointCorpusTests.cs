using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FlareAI.Core.Editing;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// Link moving over every corpus project. References are found here by a scan of its own, of every attribute value and
    /// every url(), not by <see cref="TopicLinks"/>, so a link form that the code ignores fails.
    /// </summary>
    [Collection("Core statics")]
    public class RepointCorpusTests
    {
        private readonly ITestOutputHelper _out;

        public RepointCorpusTests(ITestOutputHelper output) { _out = output; }

        private static IEnumerable<string> Projects()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "corpus"))) dir = dir.Parent;
            Assert.NotNull(dir);
            return Directory.GetFiles(Path.Combine(dir.FullName, "corpus"), "*.flprj", SearchOption.AllDirectories).Select(Path.GetDirectoryName);
        }

        [Fact]
        public void RepointingEveryTopicAndBack_LeavesEveryProjectByteForByte()
        {
            int topics = 0, links = 0, files = 0, projects = 0;
            // Each project is its own folder and its own sources, so they are done side by side.
            Parallel.ForEach(Projects(), root =>
            {
                Interlocked.Increment(ref projects);
                var folder = new ProjectFolder(root);
                var sources = new ProjectSources(folder);
                var all = sources.All().ToList();
                var original = all.ToDictionary(s => s.Path, s => s.Original);
                Interlocked.Add(ref files, all.Count);
                foreach (var topic in all.Select(s => s.Path).Where(p => p.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".flsnp", StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    var moved = Path.Combine(folder.Root, @"Content\Moved here\Renamed " + Path.GetFileName(topic));
                    var there = TopicLinks.Repoint(sources, new[] { new LinkMove(topic, moved) });
                    foreach (var s in sources.Edited) s.Accept();
                    var back = TopicLinks.Repoint(sources, new[] { new LinkMove(moved, topic) });
                    foreach (var s in sources.Edited) s.Accept();
                    Assert.True(there.Changed.Count == back.Changed.Count, "Links lost when moving " + topic + ": " + there.Changed.Count + " then " + back.Changed.Count);
                    Interlocked.Increment(ref topics);
                    Interlocked.Add(ref links, there.Changed.Count);
                }
                var different = all.Where(s => !s.Original.SequenceEqual(original[s.Path])).Select(s => s.Path).ToList();
                Assert.Empty(different);
                Assert.Empty(sources.Unreadable);
            });
            _out.WriteLine(projects + " projects, " + files + " XML files and style sheets, " + topics + " topics and snippets moved and moved back, " + links + " links.");
            Report("round", projects + " projects, " + files + " files, " + topics + " topics and snippets, " + links + " links");
            Assert.True(topics > 1200 && links > 4000, topics + " topics, " + links + " links");
        }

        // ---- the independent scan -----------------------------------------------------------------

        private static readonly Regex Text = new Regex(@"\.(htm|html|xml|css|js|json|txt|md|xhtml|fl[a-z]+|mc[a-z]+)$", RegexOptions.IgnoreCase);
        private static readonly Regex Values = new Regex("(?<n>[\\w:.\\-]+)\\s*=\\s*(?:\"(?<v>[^\"<]*)\"|'(?<v>[^'<]*)')");
        private static readonly Regex Urls = new Regex("url\\(\\s*(?:\"(?<v>[^\"]*)\"|'(?<v>[^']*)'|(?<v>[^)\"'&]+))\\s*\\)|@import\\s+[\"'](?<v>[^\"']*)", RegexOptions.IgnoreCase);

        /// <summary>
        /// Every value of the file in order: attributes, each half of "a||b" and each file of a srcset on its own, then
        /// url() and @import. It cannot see a link in element text, in a script, in Markdown or other plain text, one built
        /// from a variable or relative to anything but its own file, the project or Content, or one in a comment.
        /// </summary>
        private static List<string> Scan(string file)
        {
            var text = File.ReadAllText(file);
            var found = new List<string>();
            if (!file.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
                foreach (Match m in Values.Matches(text))
                {
                    var value = m.Groups["v"].Value;
                    if (m.Groups["n"].Value == "srcset")
                        found.AddRange(value.Split(',').Select(c => c.Trim().Split(' ')[0]));
                    else found.AddRange(value.Split('|'));
                }
            found.AddRange(Urls.Matches(text).Cast<Match>().Select(m => m.Groups["v"].Value));
            return found;
        }

        // The file a value leads to, when it is one that exists in the project: from the file's folder or, failing that,
        // from the project or its Content folder.
        private static string Leads(string root, string from, string value)
        {
            var path = value.Split('#', '?')[0].Replace("&amp;", "&");
            if (path.Length == 0 || path.Contains(":") || path.StartsWith("//")) return null;
            foreach (var folder in new[] { Path.GetDirectoryName(from), root, Path.Combine(root, "Content") })
                foreach (var candidate in new[] { path, Uri.UnescapeDataString(path) })
                {
                    if (candidate.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || candidate.IndexOfAny(new[] { '*', '?' }) >= 0) continue;
                    var local = candidate.Replace('/', '\\');
                    var full = Path.GetFullPath(local.StartsWith("\\") ? Path.Combine(root, local.TrimStart('\\')) : Path.Combine(folder, local));
                    if (full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(full)) return full;
                }
            return null;
        }

        private static void Copy(string from, string to)
        {
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = to + file.Substring(from.Length);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
        }

        [Fact]
        public void MovingEveryReferencedFile_KeepsEveryReferenceResolving()
        {
            int references = 0, moved = 0, notHandled = 0, mentions = 0;
            var broken = new List<string>();
            var temp = Path.Combine(Path.GetTempPath(), "flareai-corpus-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Parallel.ForEach(Projects().ToList(), (project, state, number) =>
                {
                    var root = Path.Combine(temp, number.ToString());
                    Copy(Path.GetFullPath(project), root);
                    var folder = new ProjectFolder(root);

                    // Before: what each file refers to.
                    var before = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(f => Text.IsMatch(f)))
                        before[file] = Scan(file).Select(v => Leads(folder.Root, file, v)).ToList();
                    var targets = before.Values.SelectMany(v => v).Where(t => t != null && !t.EndsWith(".flprj", StringComparison.OrdinalIgnoreCase))
                        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();

                    // Every one gets a new name, with a space, in a folder at another depth.
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < targets.Count; i++)
                    {
                        var relative = folder.Relative(targets[i]);
                        var top = relative.Split('\\')[0];
                        var depth = i % 3 == 0 ? "" : i % 3 == 1 ? @"deeper\" : @"deeper\still\";
                        map[targets[i]] = Path.Combine(folder.Root, top, "moved", depth + Path.GetDirectoryName(relative.Substring(top.Length + 1)), "r " + Path.GetFileName(relative));
                    }

                    var sources = new ProjectSources(folder);
                    var result = TopicLinks.Repoint(sources, map.Select(m => new LinkMove(m.Key, m.Value)).ToList());
                    // The corpus keeps its own answer and note files (.json, .md) in its projects. They name topics, so they are reported.
                    Interlocked.Add(ref notHandled, result.NotHandled.Count(l => !AnswerFile(l.File)));
                    Interlocked.Add(ref mentions, result.NotHandled.Where(l => AnswerFile(l.File)).Select(l => l.File).Distinct().Count());
                    foreach (var s in sources.Edited) File.WriteAllBytes(s.Path, s.ToBytes());
                    foreach (var pair in map)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(pair.Value));
                        if (!Text.IsMatch(pair.Key) || pair.Key.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || AnswerFile(pair.Key)) { File.Copy(pair.Key, pair.Value); continue; }
                        var bytes = File.ReadAllBytes(pair.Key);
                        var source = pair.Key.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ? XmlSource.ParseText(bytes, pair.Value) : XmlSource.Parse(bytes, pair.Value);
                        Interlocked.Add(ref notHandled, TopicLinks.Rebase(folder, source, pair.Key).NotHandled.Count);
                        File.WriteAllBytes(pair.Value, source.ToBytes());
                    }
                    foreach (var old in map.Keys) File.Delete(old);
                    Interlocked.Add(ref moved, map.Count);

                    foreach (var pair in before)
                    {
                        string now;
                        if (!map.TryGetValue(pair.Key, out now)) now = pair.Key;
                        var after = Scan(now);
                        Assert.Equal(pair.Value.Count, after.Count);
                        for (var i = 0; i < after.Count; i++)
                        {
                            var was = pair.Value[i];
                            if (was == null) continue;
                            Interlocked.Increment(ref references);
                            string expected;
                            if (!map.TryGetValue(was, out expected)) expected = was;
                            var leads = Leads(folder.Root, now, after[i]);
                            if (!string.Equals(expected, leads, StringComparison.OrdinalIgnoreCase))
                                lock (broken) broken.Add(folder.Relative(now) + ": " + after[i] + " should lead to " + folder.Relative(expected));
                        }
                    }
                });
            }
            finally
            {
                try { Directory.Delete(temp, true); }
                catch (IOException) { }
            }
            var line = references + " references, " + moved + " files moved, " + broken.Count + " broken, " + notHandled + " links reported as not handled, " + mentions + " .json and .md files reported as naming a moved file";
            _out.WriteLine(line);
            Report("independent", line + "\r\n" + string.Join("\r\n", broken.Take(40).ToArray()));
            Assert.True(broken.Count == 0, line + "\r\n" + string.Join("\r\n", broken.Take(40).ToArray()));
            Assert.Equal(0, notHandled);
            Assert.True(references > 5000, line);
        }

        private static bool AnswerFile(string file)
        {
            return file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        }

        private static void Report(string name, string text)
        {
            var at = Environment.GetEnvironmentVariable("HS_LINK_REPORT");
            if (at != null) File.WriteAllText(at + "." + name, text);
        }
    }
}

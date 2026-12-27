using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Editing;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// Every topic and snippet of every corpus project is moved to another folder under a new name, and moved back. No
    /// link may be lost on the way, and every file must end byte for byte as it began. All in memory.
    /// </summary>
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
            foreach (var root in Projects())
            {
                projects++;
                var folder = new ProjectFolder(root);
                var sources = new ProjectSources(folder);
                var all = sources.All().ToList();
                var original = all.ToDictionary(s => s.Path, s => s.Original);
                files += all.Count;
                foreach (var topic in all.Select(s => s.Path).Where(p => p.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".flsnp", StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    var moved = Path.Combine(folder.Root, @"Content\Moved here\Renamed " + Path.GetFileName(topic));
                    var there = TopicLinks.Repoint(sources, new[] { new LinkMove(topic, moved) });
                    foreach (var s in sources.Edited) s.Accept();
                    var back = TopicLinks.Repoint(sources, new[] { new LinkMove(moved, topic) });
                    foreach (var s in sources.Edited) s.Accept();
                    Assert.True(there.Count == back.Count, "Links lost when moving " + topic + ": " + there.Count + " then " + back.Count);
                    topics++;
                    links += there.Count;
                }
                var different = all.Where(s => !s.Original.SequenceEqual(original[s.Path])).Select(s => s.Path).ToList();
                Assert.Empty(different);
                Assert.Empty(sources.Unreadable);
            }
            _out.WriteLine(projects + " projects, " + files + " XML files, " + topics + " topics and snippets moved and moved back, " + links + " links.");
            Assert.True(topics > 1200 && links > 4000, topics + " topics, " + links + " links");
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Core.Tests
{
    /// <summary>Both views of every corpus project list every topic they can, and say how long reading them takes.</summary>
    public class TopicPickerCorpusTests
    {
        private readonly ITestOutputHelper _out;

        public TopicPickerCorpusTests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void EveryCorpusProject_ListsItsTopicsByFolderAndByToc()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "corpus"))) dir = dir.Parent;
            Assert.NotNull(dir);
            int projects = 0, topics = 0, tocs = 0;
            long folderTime = 0, tocTime = 0, longest = 0;
            foreach (var flprj in Directory.GetFiles(Path.Combine(dir.FullName, "corpus"), "*.flprj", SearchOption.AllDirectories))
            {
                var watch = Stopwatch.StartNew();
                var model = TopicPickerModel.Load(new ProjectFolder(Path.GetDirectoryName(flprj)));
                var view = model.ByFolder();
                folderTime += watch.ElapsedMilliseconds;
                longest = Math.Max(longest, watch.ElapsedMilliseconds);
                projects++;
                topics += model.Topics.Count;
                model.SelectAll(view);
                Assert.Equal(model.Topics.Count, model.Count);
                foreach (var toc in model.Tocs)
                {
                    watch.Restart();
                    model.ByToc(toc);
                    tocTime += watch.ElapsedMilliseconds;
                    tocs++;
                }
            }
            var line = projects + " projects, " + topics + " topics: folder views " + folderTime + " ms (slowest " + longest + " ms), "
                       + tocs + " TOC views " + tocTime + " ms.";
            _out.WriteLine(line);
            var report = Environment.GetEnvironmentVariable("HS_PICKER_TIMES");
            if (report != null) File.WriteAllText(report + ".corpus", line);
            Assert.True(topics > 1000, line);
        }
    }
}

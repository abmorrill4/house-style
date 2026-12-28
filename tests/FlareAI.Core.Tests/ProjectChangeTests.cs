using System;
using System.IO;
using System.Linq;
using FlareAI.Core.Editing;
using FlareAI.Core.Update;
using Xunit;

namespace FlareAI.Core.Tests
{
    [Collection("Core statics")]
    public class ProjectChangeTests : ProjectFilesFixture
    {
        private byte[] Bytes(string relative) { return File.ReadAllBytes(Full(relative)); }

        private static byte[] New(string text) { return Utf8Bom.GetBytes(text); }

        /// <summary>One file changed, one created in a new folder, one deleted.</summary>
        private ProjectChange Mixed()
        {
            Write("Content/one.htm", "<p>1</p>");
            Write("Content/two.htm", "<p>2</p>");
            var change = new ProjectChange(Project, "Split");
            change.Modify(Full("Content/one.htm"), Bytes("Content/one.htm"), New("<p>one</p>"));
            change.Create(Full("Content/new/deep/three.htm"), New("<p>three</p>"));
            change.Delete(Full("Content/two.htm"), Bytes("Content/two.htm"));
            return change;
        }

        [Fact]
        public void ApplyAndUndo_RestoreEveryFile()
        {
            var change = Mixed();
            var before = Snapshot();
            change.Apply();
            Assert.Equal(New("<p>one</p>"), Bytes("Content/one.htm"));
            Assert.True(File.Exists(Full("Content/new/deep/three.htm")));
            Assert.False(File.Exists(Full("Content/two.htm")));
            change.Undo();
            Assert.Equal(before, Snapshot());
            Assert.False(Directory.Exists(Full("Content/new")));
            Assert.Null(ProjectChange.Last(Project));
        }

        [Fact]
        public void UndoWorksAfterARestart_AndOnlyTheLatestChangeIsKept()
        {
            Write("Content/old.htm", "<p>a</p>");
            var first = new ProjectChange(Project, "First");
            first.Modify(Full("Content/old.htm"), Bytes("Content/old.htm"), New("<p>b</p>"));
            first.Apply();
            var change = Mixed();
            var before = Snapshot();
            change.Apply();

            var kept = ProjectChange.Last(new ProjectFolder(Root));
            Assert.Equal("Split", kept.Title);
            Assert.Equal(new[] { FileChangeKind.Changed, FileChangeKind.Created, FileChangeKind.Deleted }, kept.Files.Select(f => f.Kind).ToArray());
            kept.Undo();
            Assert.Equal(before, Snapshot());
            Assert.Single(Directory.GetDirectories(Paths.Changes));
        }

        [Theory]
        [InlineData("Content/one.htm")]
        [InlineData("Content/new/deep/three.htm")]
        [InlineData("Content/two.htm")]
        public void UndoRefuses_AFileTheWriterHasChangedSince(string edited)
        {
            var change = Mixed();
            change.Apply();
            Write(edited, "<p>the writer's words</p>");
            var now = Snapshot();
            var ex = Assert.Throws<ProjectChangeException>(() => change.Undo());
            Assert.Equal(ProjectChange.Edited, ex.Message);
            Assert.Equal(new[] { Full(edited) }, ex.Files.ToArray());
            Assert.Equal(now, Snapshot());
            Assert.NotNull(ProjectChange.Last(Project));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void AWriteThatFails_LeavesEveryFileAsItWas(int locked)
        {
            var names = new[] { "Content/a.htm", "Content/b.htm", "Content/c.htm" };
            var change = new ProjectChange(Project, "test");
            change.Create(Full("Content/made/n.htm"), New("<p>n</p>"));
            foreach (var n in names)
            {
                Write(n, "<p>before</p>");
                change.Modify(Full(n), Bytes(n), New("<p>after</p>"));
            }
            var before = Snapshot();
            // Readable, but it can't be replaced.
            using (new FileStream(Full(names[locked]), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var ex = Assert.Throws<ProjectChangeException>(() => change.Apply());
                Assert.Equal(ProjectChange.Locked, ex.Message);
                Assert.Equal(new[] { Full(names[locked]) }, ex.Files.ToArray());
            }
            Assert.Equal(before, Snapshot());
            Assert.False(Directory.Exists(Full("Content/made")));
            Assert.Null(ProjectChange.Last(Project));
        }

        [Fact]
        public void ACreateOrDeleteThatFails_LeavesEveryFileAsItWas()
        {
            Write("Content/a.htm", "<p>a</p>");
            Write("Content/z.htm", "<p>z</p>");
            var create = new ProjectChange(Project, "test");
            create.Delete(Full("Content/a.htm"), Bytes("Content/a.htm"));
            create.Create(Full("Content/x"), New("a file where a folder is needed next"));
            create.Create(Full("Content/x/y.htm"), New("<p/>"));
            var before = Snapshot();
            Assert.Throws<ProjectChangeException>(() => create.Apply());
            Assert.Equal(before, Snapshot());

            var delete = new ProjectChange(Project, "test");
            delete.Delete(Full("Content/a.htm"), Bytes("Content/a.htm"));
            delete.Delete(Full("Content/z.htm"), Bytes("Content/z.htm"));
            using (new FileStream(Full("Content/z.htm"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Throws<ProjectChangeException>(() => delete.Apply());
            Assert.Equal(before, Snapshot());
        }

        [Fact]
        public void AFailedUndo_KeepsTheChange()
        {
            var change = Mixed();
            var before = Snapshot();
            change.Apply();
            var applied = Snapshot();
            using (new FileStream(Full("Content/new/deep/three.htm"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Throws<ProjectChangeException>(() => change.Undo());
            Assert.Equal(applied, Snapshot());
            ProjectChange.Last(Project).Undo();
            Assert.Equal(before, Snapshot());
        }

        private static string[] Records(string state)
        {
            return Directory.GetFiles(Paths.Changes, state + ".json", SearchOption.AllDirectories);
        }

        // A change as a kill would leave it: written in part, its record still marked as under way.
        private ProjectChange Interrupted(params string[] notWritten)
        {
            var change = Mixed();
            var original = Snapshot();
            change.Apply();
            var record = Records("applied").Single();
            File.Move(record, Path.Combine(Path.GetDirectoryName(record), "applying.json"));
            foreach (var n in notWritten)
            {
                var path = Full(n);
                string before;
                if (original.TryGetValue(n.Replace('/', '\\'), out before)) File.WriteAllBytes(path, Convert.FromBase64String(before));
                else File.Delete(path);
            }
            return change;
        }

        private ProjectChange Another()
        {
            Write("Content/other.htm", "<p>o</p>");
            var change = new ProjectChange(Project, "Another");
            change.Modify(Full("Content/other.htm"), Bytes("Content/other.htm"), New("<p>p</p>"));
            return change;
        }

        [Fact]
        public void AnInterruptedChange_IsNeverReplaced_AndUndoRestoresIt()
        {
            var clean = Mixed();
            var original = Snapshot();
            Interrupted("Content/two.htm");
            var next = Another();
            var now = Snapshot();

            var ex = Assert.Throws<ProjectChangeException>(() => next.Apply());

            Assert.Equal(ProjectChange.Unfinished, ex.Message);
            Assert.Equal(now, Snapshot());
            var kept = ProjectChange.Last(new ProjectFolder(Root));
            Assert.True(kept.Interrupted);
            Assert.Equal("Split", kept.Title);
            kept.Undo();
            File.Delete(Full("Content/other.htm"));
            Assert.Equal(original, Snapshot());
        }

        [Fact]
        public void AnInterruptedChangeThatWroteEverything_IsKeptAsTheLatest()
        {
            Interrupted();
            var next = Another();
            using (new FileStream(Full("Content/other.htm"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Throws<ProjectChangeException>(() => next.Apply());
            var kept = ProjectChange.Last(Project);
            Assert.False(kept.Interrupted);
            Assert.Equal("Split", kept.Title);
        }

        [Fact]
        public void AnInterruptedChangeThatWroteNothing_DoesNotStandInTheWay()
        {
            Interrupted("Content/one.htm", "Content/two.htm", "Content/new/deep/three.htm");
            Another().Apply();
            Assert.Equal("Another", ProjectChange.Last(Project).Title);
        }

        [Fact]
        public void TheWritersFilesCanBeKept_AndTheCopiesStay()
        {
            Interrupted("Content/two.htm");
            Write("Content/one.htm", "<p>the writer's words</p>");
            var kept = ProjectChange.Last(Project);
            Assert.Throws<ProjectChangeException>(() => kept.Undo());
            var now = Snapshot();

            kept.KeepFiles();

            Assert.Equal(now, Snapshot());
            Assert.Null(ProjectChange.Last(Project));
            var aside = Path.GetDirectoryName(Records("kept").Single());
            Assert.True(File.Exists(Path.Combine(aside, "0.before")));
            Another().Apply();
            Assert.True(File.Exists(Path.Combine(aside, "0.before")));
        }

        [Fact]
        public void TemporaryFilesLeftByAKill_AreRemovedNextTime()
        {
            Interrupted("Content/two.htm");
            var id = Path.GetFileName(Path.GetDirectoryName(Records("applying").Single())).Split('-')[1];
            var temp = Write("Content/~hs" + id.Substring(0, 8) + "-0.tmp", "left behind");
            ProjectChange.Last(Project);
            Assert.False(File.Exists(temp));
        }

        [Fact]
        public void AFileHeldWithNoSharing_IsNamed()
        {
            var change = Mixed();
            var before = Snapshot();
            using (new FileStream(Full("Content/one.htm"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var ex = Assert.Throws<ProjectChangeException>(() => change.Apply());
                Assert.StartsWith(ProjectChange.Locked, ex.Message);
                Assert.Equal(Full("Content/one.htm"), Assert.Single(ex.Files));
                Assert.Contains("Content\\one.htm", Assert.Throws<ChangeNotMadeException>(() => Sources().Get(Full("Content/one.htm"))).Message);
            }
            Assert.Equal(before, Snapshot());
            change.Apply();
            using (new FileStream(Full("Content/one.htm"), FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.StartsWith(ProjectChange.Locked, Assert.Throws<ProjectChangeException>(() => change.Undo()).Message);
        }

        [Fact]
        public void ReadOnlyFiles_AreAllNamed_AndNothingIsWritten()
        {
            var change = Mixed();
            File.SetAttributes(Full("Content/one.htm"), FileAttributes.ReadOnly);
            File.SetAttributes(Full("Content/two.htm"), FileAttributes.ReadOnly);
            var before = Snapshot();
            var ex = Assert.Throws<ProjectChangeException>(() => change.Apply());
            Assert.Equal(ProjectChange.ReadOnly, ex.Message);
            Assert.Equal(2, ex.Files.Count);
            Assert.Equal(before, Snapshot());
        }

        [Fact]
        public void AFileChangedSinceItWasRead_IsNotOverwritten()
        {
            var change = Mixed();
            Write("Content/one.htm", "<p>newer</p>");
            var before = Snapshot();
            Assert.Equal(ProjectChange.Stale, Assert.Throws<ProjectChangeException>(() => change.Apply()).Message);
            Assert.Equal(before, Snapshot());
        }

        [Fact]
        public void AnExistingFile_IsNeverCreatedOver()
        {
            Write("Content/a.htm", "<p>a</p>");
            var change = new ProjectChange(Project, "test");
            change.Create(Full("Content/a.htm"), New("<p>b</p>"));
            Assert.Equal(ProjectChange.NameTaken, Assert.Throws<ProjectChangeException>(() => change.Apply()).Message);
        }

        [Theory]
        [InlineData(@"..\outside.htm")]
        [InlineData(@"Content\..\..\outside.htm")]
        [InlineData(@"Content\CON.htm")]
        [InlineData(@"Content\nul")]
        [InlineData(@"Content\a.htm:stream")]
        [InlineData(@"\\server\share\a.htm")]
        [InlineData(@"C:\Windows\a.htm")]
        public void PathsOutsideTheProject_AreRefused(string path)
        {
            var change = new ProjectChange(Project, "test");
            var full = path.StartsWith(@"\\") || path.Contains(@"C:\") ? path : Root + "\\" + path;
            Assert.Throws<ChangeNotMadeException>(() => change.Create(full, New("x")));
            Assert.Null(Project.TryRequire(full));
        }

        [Fact]
        public void AJunctionOutOfTheProject_IsNeitherReadNorWritten()
        {
            var outside = Path.Combine(Temp, "outside");
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(outside, "secret.htm"), "<html><body><a href=\"x.htm\">x</a></body></html>");
            Directory.CreateDirectory(Full("Content"));
            Junction.Create(Full("Content/link"), outside);
            try
            {
                var change = new ProjectChange(Project, "test");
                Assert.Throws<ChangeNotMadeException>(() => change.Create(Full("Content/link/new.htm"), New("x")));
                Assert.Throws<ChangeNotMadeException>(() => Sources().Get(Full("Content/link/secret.htm")));
                var sources = Sources();
                Assert.DoesNotContain(sources.All(), s => s.Path.EndsWith("secret.htm"));
                Assert.Equal(Full("Content/link"), sources.Unreadable.Single());
            }
            finally { Junction.Remove(Full("Content/link")); }
        }
    }
}

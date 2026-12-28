using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// A kill, or another program holding a record file, at every step of a change, its undo and their cleanup. A kill is
    /// a copy of the disk taken at the step and put back afterwards.
    /// </summary>
    [Collection("Core statics")]
    public class ProjectChangeRecoveryTests : ProjectFilesFixture
    {
        private byte[] Bytes(string relative) { return File.ReadAllBytes(Full(relative)); }
        private static byte[] New(string text) { return Utf8Bom.GetBytes(text); }

        private Dictionary<string, string> _old, _new;

        // An earlier change that is done with, then one that changes, creates and deletes.
        private ProjectChange Arrange()
        {
            ChangeStore.AtStep = null;
            if (Directory.Exists(Temp)) Restore(new Dictionary<string, byte[]> { { Full("Demo.flprj"), Bytes("Demo.flprj") } });
            Write("Content/earlier.htm", "<p>e0</p>");
            var earlier = new ProjectChange(Project, "Earlier");
            earlier.Modify(Full("Content/earlier.htm"), Bytes("Content/earlier.htm"), New("<p>e1</p>"));
            earlier.Apply();
            Write("Content/one.htm", "<p>1</p>");
            Write("Content/two.htm", "<p>2</p>");
            var change = new ProjectChange(Project, "Split");
            change.Modify(Full("Content/one.htm"), Bytes("Content/one.htm"), New("<p>one</p>"));
            change.Create(Full("Content/new/deep/three.htm"), New("<p>three</p>"));
            change.Delete(Full("Content/two.htm"), Bytes("Content/two.htm"));
            _old = Snapshot();
            _new = new Dictionary<string, string>(_old);
            _new[@"Content\one.htm"] = Convert.ToBase64String(New("<p>one</p>"));
            _new[@"Content\new\deep\three.htm"] = Convert.ToBase64String(New("<p>three</p>"));
            _new.Remove(@"Content\two.htm");
            return change;
        }

        private Dictionary<string, byte[]> Disk()
        {
            var disk = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(Temp, "*", SearchOption.AllDirectories))
            {
                // The lock goes when the process that holds it ends.
                if (Path.GetFileName(file) == "lock" || Path.GetExtension(file) == ".log") continue;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var memory = new MemoryStream();
                    stream.CopyTo(memory);
                    disk[file] = memory.ToArray();
                }
            }
            return disk;
        }

        private void Restore(Dictionary<string, byte[]> disk)
        {
            Directory.Delete(Temp, true);
            foreach (var pair in disk)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(pair.Key));
                File.WriteAllBytes(pair.Key, pair.Value);
            }
        }

        private bool Is(Dictionary<string, string> state)
        {
            var now = Snapshot();
            return now.Count == state.Count && state.All(p => now.ContainsKey(p.Key) && now[p.Key] == p.Value);
        }

        // Whatever happened, the project is old or new or can be put back, and the next change goes through.
        private void Recovers(string at)
        {
            var last = ProjectChange.Last(Project);
            if (!Is(_old) && !Is(_new))
            {
                Assert.True(last != null && last.Interrupted && last.Title == "Split", at + ": neither old nor new, and nothing offers to restore it");
                last.Undo();
                Assert.True(Is(_old), at + ": undo of the interrupted change");
            }
            else if (Is(_new))
            {
                Assert.True(last != null && last.Title == "Split", at + ": new, without its undo");
                last.Undo();
                Assert.True(Is(_old), at + ": undo of the finished change");
            }
            else if (last != null && last.Title == "Earlier") { last.Undo(); }
            else Assert.True(last == null, at + ": old, and " + (last == null ? "" : last.Title) + " is offered");

            Assert.Empty(Directory.GetFiles(Root, "*.tmp", SearchOption.AllDirectories));
            Write("Content/next.htm", "<p>n0</p>");
            var next = new ProjectChange(Project, "Next");
            next.Modify(Full("Content/next.htm"), Bytes("Content/next.htm"), New("<p>n1</p>"));
            var error = Record.Exception(() => next.Apply());
            Assert.True(error == null, at + ": the next change was refused, " + (error == null ? "" : error.Message));
            ProjectChange.Last(Project).Undo();
            Assert.Null(ProjectChange.Last(Project));
        }

        private static List<string> StepsOf(Action action, Action<int, string> atEach)
        {
            var steps = new List<string>();
            ChangeStore.AtStep = name => { atEach(steps.Count, name); steps.Add(name); };
            try { action(); }
            finally { ChangeStore.AtStep = null; }
            return steps;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AKillAtAnyStep_Recovers(bool undoing)
        {
            var change = Arrange();
            if (undoing) change.Apply();
            var kills = new List<KeyValuePair<string, Dictionary<string, byte[]>>>();
            StepsOf(() => { if (undoing) change.Undo(); else change.Apply(); },
                    (i, name) => kills.Add(new KeyValuePair<string, Dictionary<string, byte[]>>(i + " " + name, Disk())));

            var names = kills.Select(k => k.Key.Substring(k.Key.IndexOf(' ') + 1)).ToList();
            Assert.Contains("temp written", names);
            Assert.Contains("copy deleted", names);
            Assert.Contains("record deleted", names);
            Assert.Contains(undoing ? "record Done" : "record Applied", names);
            foreach (var kill in kills)
            {
                Restore(kill.Value);
                Recovers((undoing ? "undo, " : "apply, ") + kill.Key);
            }
        }

        [Theory]
        [InlineData(false, FileShare.Read)]
        [InlineData(true, FileShare.Read)]
        [InlineData(false, FileShare.None)]
        [InlineData(true, FileShare.None)]
        public void ARecordFileHeldFromAnyStep_Recovers(bool undoing, FileShare share)
        {
            var retries = ChangeStore.Retries;
            ChangeStore.Retries = 1;
            try
            {
                var steps = 1;
                var all = new List<string>();
                for (var hold = 0; hold < steps; hold++)
                {
                    var change = Arrange();
                    if (undoing) change.Apply();
                    var held = new List<FileStream>();
                    string at = null;
                    var seen = StepsOf(
                        () =>
                        {
                            try { if (undoing) change.Undo(); else change.Apply(); }
                            catch (ProjectChangeException ex) { at = ex.Message; }
                        },
                        (i, name) =>
                        {
                            if (i != hold) return;
                            foreach (var record in Directory.GetFiles(Paths.Changes, "*.json", SearchOption.AllDirectories))
                                held.Add(new FileStream(record, FileMode.Open, FileAccess.Read, share));
                        });
                    if (seen.Count > steps) { steps = seen.Count; all = seen; }
                    // Held, the files must still be old or new or restorable, and nothing may be lost.
                    ProjectChange.Last(Project);
                    foreach (var stream in held) stream.Dispose();
                    Recovers((undoing ? "undo" : "apply") + " held from step " + hold + " " + (at ?? ""));
                }
                Assert.True(steps > (share == FileShare.Read ? 3 : 0), steps + " steps " + string.Join(",", all));
            }
            finally { ChangeStore.Retries = retries; }
        }

        // How File.Replace can fail: the old file gone with the new one left beside it, both gone, or both still there.
        private static void Failing(bool targetGone, bool tempGone, Action<string> then = null)
        {
            ChangeStore.AtStep = null;
            ProjectChange.Swap = (temp, path) =>
            {
                if (targetGone) File.Delete(path);
                if (tempGone) File.Delete(temp);
                if (then != null) then(path);
                throw new IOException("The replacement file could not be renamed.");
            };
        }

        private static string[] SavedCopies() { return Directory.GetFiles(Paths.Changes, "*.before", SearchOption.AllDirectories); }

        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void AFailedSwap_LosesNothing(bool targetGone, bool tempGone)
        {
            var swap = ProjectChange.Swap;
            try
            {
                var change = Arrange();
                Failing(targetGone, tempGone);
                Assert.Equal(ProjectChange.Failed, Assert.Throws<ProjectChangeException>(() => change.Apply()).Message);
                Assert.True(Is(_old), "apply");
                ProjectChange.Swap = swap;
                change.Apply();
                Failing(targetGone, tempGone);
                Assert.Equal(ProjectChange.Failed, Assert.Throws<ProjectChangeException>(() => change.Undo()).Message);
                Assert.True(Is(_new), "undo");
                ProjectChange.Swap = swap;
                change.Undo();
                Assert.True(Is(_old));
            }
            finally { ProjectChange.Swap = swap; }
        }

        [Fact]
        public void AFileThatCantBeRestoredYet_KeepsTheRecordAndItsCopies()
        {
            var swap = ProjectChange.Swap;
            try
            {
                var change = Arrange();
                // Something else takes the name, so the copy can't be put back.
                Failing(true, true, path => Directory.CreateDirectory(path));
                var ex = Assert.Throws<ProjectChangeException>(() => change.Apply());
                Assert.Equal(ProjectChange.HalfDone, ex.Message);
                Assert.Equal(Full("Content/one.htm"), Assert.Single(ex.Files));
                Assert.NotEmpty(SavedCopies());
                ProjectChange.Swap = swap;
                Directory.Delete(Full("Content/one.htm"));
                var last = ProjectChange.Last(Project);
                Assert.True(last.Interrupted);
                last.Undo();
                Assert.True(Is(_old));
            }
            finally { ProjectChange.Swap = swap; }
        }

        [Fact]
        public void ALockedFileAfterAFailure_IsReportedAsLocked()
        {
            var change = Arrange();
            FileStream held = null;
            ChangeStore.AtStep = name =>
            {
                if (name != "file written" || held != null) return;
                held = new FileStream(Full("Content/one.htm"), FileMode.Open, FileAccess.Read, FileShare.None);
                throw new IOException("stop");
            };
            try { Assert.Equal(ProjectChange.Locked, Assert.Throws<ProjectChangeException>(() => change.Apply()).Message); }
            finally { ChangeStore.AtStep = null; if (held != null) held.Dispose(); }
            change.Undo();
            Assert.True(Is(_old));
        }

        [Fact]
        public void AnEditMadeWhileAChangeFails_IsNotWrittenOver()
        {
            var swap = ProjectChange.Swap;
            try
            {
                var change = Arrange();
                Failing(false, false, path => Write("Content/two.htm", "<p>someone's</p>"));
                Assert.Equal(ProjectChange.EditedHalfDone, Assert.Throws<ProjectChangeException>(() => change.Apply()).Message);
                Assert.Equal("<p>someone's</p>", File.ReadAllText(Full("Content/two.htm")));
                Assert.NotEmpty(SavedCopies());
            }
            finally { ProjectChange.Swap = swap; }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void UndoRefusesASavedCopyThatIsMissingOrWrong(bool missing, bool restarted)
        {
            var change = Arrange();
            change.Apply();
            var copy = SavedCopies().Single(f => File.ReadAllText(f).Contains("<p>2</p>"));
            if (missing) File.Delete(copy);
            else File.WriteAllText(copy, "<p>rot</p>");
            var last = restarted ? ProjectChange.Last(Project) : change;

            var ex = Assert.Throws<ProjectChangeException>(() => last.Undo());

            Assert.Equal(ProjectChange.Damaged, ex.Message);
            Assert.Equal(Full("Content/two.htm"), Assert.Single(ex.Files));
            Assert.True(Is(_new));
            Assert.NotNull(ProjectChange.Last(Project));
        }

        [Fact]
        public void KeepingAnInterruptedChange_DoesNotOfferTheOneBeforeIt()
        {
            ProjectChange earlier = null, change = Arrange();
            earlier = ProjectChange.Last(Project);
            change.Apply();
            var record = Directory.GetFiles(Paths.Changes, "applied.json", SearchOption.AllDirectories).Single();
            File.Move(record, Path.Combine(Path.GetDirectoryName(record), "applying.json"));
            File.Delete(Full("Content/new/deep/three.htm"));

            ProjectChange.Last(Project).KeepFiles();

            Assert.Null(ProjectChange.Last(Project));
            Assert.Equal(ProjectChange.Superseded, Assert.Throws<ProjectChangeException>(() => earlier.Undo()).Message);
            Assert.Equal("<p>e1</p>", File.ReadAllText(Full("Content/earlier.htm")));
        }

        [Fact]
        public void AFolderThatIsNotARecord_IsIgnored()
        {
            var change = Arrange();
            var other = Path.Combine(ChangeStore.For(Project), "9-old");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "applying.json"), "{\"title\":\"x\",\"files\":[],\"folders\":[]}");
            Assert.Equal("Earlier", ProjectChange.Last(Project).Title);
            change.Apply();
            Assert.Equal("Split", ProjectChange.Last(Project).Title);
        }

        [Fact]
        public void ACopyThatComesBack_IsReadWhenUndoRuns()
        {
            var change = Arrange();
            change.Apply();
            var copy = SavedCopies().Single(f => File.ReadAllText(f).Contains("<p>1</p>"));
            File.Move(copy, copy + ".away");
            var last = ProjectChange.Last(Project);
            Assert.Equal(ProjectChange.Damaged, Assert.Throws<ProjectChangeException>(() => last.Undo()).Message);
            File.Move(copy + ".away", copy);
            last.Undo();
            Assert.True(Is(_old));
        }

        // Another program opens the file just before it is replaced, sharing everything, and may let go.
        private ProjectChange HeldAtTheRename(string relative, int? milliseconds, out List<FileStream> held)
        {
            var change = Arrange();
            var streams = held = new List<FileStream>();
            ChangeStore.AtStep = name =>
            {
                if (name != "temp written" || streams.Count > 0) return;
                var stream = new FileStream(Full(relative), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                streams.Add(stream);
                if (milliseconds != null)
                    new System.Threading.Thread(() => { System.Threading.Thread.Sleep(milliseconds.Value); stream.Dispose(); }).Start();
            };
            return change;
        }

        [Fact]
        public void AFileHeldForAMoment_IsStillWritten()
        {
            List<FileStream> held;
            var change = HeldAtTheRename("Content/one.htm", 200, out held);
            try { change.Apply(); }
            finally { ChangeStore.AtStep = null; }
            Assert.True(Is(_new));
        }

        [Fact]
        public void AFileThatStaysHeld_IsReportedAsLocked()
        {
            List<FileStream> held;
            var change = HeldAtTheRename("Content/one.htm", null, out held);
            try
            {
                var ex = Assert.Throws<ProjectChangeException>(() => change.Apply());
                Assert.Equal(ProjectChange.Locked, ex.Message);
                Assert.Equal(Full("Content/one.htm"), Assert.Single(ex.Files));
            }
            finally { ChangeStore.AtStep = null; foreach (var s in held) s.Dispose(); }
            Assert.True(Is(_old));
        }

        [Fact]
        public void AReplacedFileKeepsItsAttributesAndPermissions()
        {
            var change = Arrange();
            var path = Full("Content/one.htm");
            var everyone = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null);
            var security = File.GetAccessControl(path);
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(everyone,
                System.Security.AccessControl.FileSystemRights.Read, System.Security.AccessControl.AccessControlType.Allow));
            File.SetAccessControl(path, security);
            File.SetAttributes(path, FileAttributes.Hidden);
            change.Apply();
            Assert.True((File.GetAttributes(path) & FileAttributes.Hidden) != 0);
            Assert.Single(File.GetAccessControl(path).GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier))
                .Cast<System.Security.AccessControl.FileSystemAccessRule>().Where(r => r.IdentityReference.Equals(everyone)));
            File.SetAttributes(path, FileAttributes.Normal);
        }

        [Fact]
        public void PermissionsThatCantBeCopied_AreSaidToBeTheCause()
        {
            var change = Arrange();
            var path = Full("Content/one.htm");
            var read = System.Security.AccessControl.FileSystemRights.Read;
            var allow = System.Security.AccessControl.AccessControlType.Allow;
            var security = File.GetAccessControl(path);
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null), read, allow));
            File.SetAccessControl(path, security);
            // A new file in the folder can then be written but its permissions not set, even by its owner.
            var folder = Directory.GetAccessControl(Full("Content"));
            folder.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                new System.Security.Principal.SecurityIdentifier("S-1-3-4"), System.Security.AccessControl.FileSystemRights.Modify,
                System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.InheritOnly, allow));
            folder.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null),
                System.Security.AccessControl.FileSystemRights.ChangePermissions,
                System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.InheritOnly,
                System.Security.AccessControl.AccessControlType.Deny));
            Directory.SetAccessControl(Full("Content"), folder);

            var ex = Assert.Throws<ProjectChangeException>(() => change.Apply());

            Assert.Equal(ProjectChange.NoPermission, ex.Message);
            Assert.Equal(path, Assert.Single(ex.Files));
            Assert.True(Is(_old));
        }

        [Fact]
        public void AnEditMadeJustBeforeAFileIsWritten_StopsTheChange()
        {
            var change = Arrange();
            ChangeStore.AtStep = name => { if (name == "temp written") Write("Content/one.htm", "<p>mine</p>"); };
            ProjectChangeException ex;
            try { ex = Assert.Throws<ProjectChangeException>(() => change.Apply()); }
            finally { ChangeStore.AtStep = null; }
            Assert.Equal(ProjectChange.Stale, ex.Message);
            Assert.Equal(Full("Content/one.htm"), Assert.Single(ex.Files));
            Assert.Equal("<p>mine</p>", File.ReadAllText(Full("Content/one.htm")));
            Assert.True(File.Exists(Full("Content/two.htm")));
            Assert.False(File.Exists(Full("Content/new/deep/three.htm")));
            Assert.Equal("Earlier", ProjectChange.Last(Project).Title);
        }

        [Fact]
        public void AnEditMadeJustBeforeAFileIsRestored_StopsTheUndo()
        {
            var change = Arrange();
            change.Apply();
            ChangeStore.AtStep = name => { if (name == "temp written") Write("Content/one.htm", "<p>mine</p>"); };
            try { Assert.Equal(ProjectChange.Edited, Assert.Throws<ProjectChangeException>(() => change.Undo()).Message); }
            finally { ChangeStore.AtStep = null; }
            Assert.Equal("<p>mine</p>", File.ReadAllText(Full("Content/one.htm")));
        }

        // The first file is edited once it has been written, before the change has finished.
        [Fact]
        public void AWrittenFileEditedBeforeTheEnd_IsFoundAndNamed()
        {
            var change = Arrange();
            var written = 0;
            ChangeStore.AtStep = name => { if (name == "file written" && ++written == 3) Write("Content/one.htm", "<p>mine</p>"); };
            ProjectChangeException ex;
            try { ex = Assert.Throws<ProjectChangeException>(() => change.Apply()); }
            finally { ChangeStore.AtStep = null; }
            Assert.Equal(ProjectChange.EditedHalfDone, ex.Message);
            Assert.Equal(Full("Content/one.htm"), Assert.Single(ex.Files));
            Assert.Equal("<p>mine</p>", File.ReadAllText(Full("Content/one.htm")));
            Assert.True(File.Exists(Full("Content/two.htm")));
            var last = ProjectChange.Last(Project);
            Assert.True(last.Interrupted);
            last.KeepFiles();
            Assert.Null(ProjectChange.Last(Project));
        }

        [Fact]
        public void ASecondWindow_IsRefused_AndTouchesNothing()
        {
            var change = Arrange();
            change.Apply();
            var temp = Write("Content/~hs00000000-0.tmp", "another window's");
            var disk = Disk();
            using (ChangeStore.Lock(ChangeStore.For(Project)))
            {
                Write("Content/next.htm", "<p>n0</p>");
                var next = new ProjectChange(Project, "Next");
                next.Modify(Full("Content/next.htm"), Bytes("Content/next.htm"), New("<p>n1</p>"));
                Assert.Equal(ProjectChange.Busy, Assert.Throws<ProjectChangeException>(() => next.Apply()).Message);
                Assert.Equal(ProjectChange.Busy, Assert.Throws<ProjectChangeException>(() => change.Undo()).Message);
                Assert.Equal(ProjectChange.Busy, Assert.Throws<ProjectChangeException>(() => change.KeepFiles()).Message);
                Assert.Null(ProjectChange.Last(Project));
                File.Delete(Full("Content/next.htm"));
                Assert.Equal("", string.Join("; ", disk.Keys.Except(Disk().Keys).Select(k => "-" + k).Concat(Disk().Keys.Except(disk.Keys).Select(k => "+" + k))));
                using (var reader = new StreamReader(new FileStream(Path.Combine(ChangeStore.For(Project), "lock"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                    Assert.Contains(" " + System.Diagnostics.Process.GetCurrentProcess().Id + " since ", reader.ReadToEnd());
            }
            Assert.True(File.Exists(temp));
            change.Undo();
        }

        [Fact]
        public void AnOlderChange_CantBeUndoneOverALaterOne()
        {
            var change = Arrange();
            change.Apply();
            var next = new ProjectChange(Project, "Next");
            next.Modify(Full("Content/earlier.htm"), Bytes("Content/earlier.htm"), New("<p>e2</p>"));
            next.Apply();
            var now = Snapshot();
            Assert.Equal(ProjectChange.Superseded, Assert.Throws<ProjectChangeException>(() => change.Undo()).Message);
            Assert.Equal(now, Snapshot());
        }
    }
}

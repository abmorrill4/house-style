using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Editing;
using FlareAI.Flare.UI;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>The report of a change across the project: the files it lists, opening one, and Undo.</summary>
    [Collection("Panes")]
    public class ChangeReportFormTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "hs-change-" + Guid.NewGuid().ToString("N"));
        private readonly string _prevRoot = FlareAI.Core.Paths.Root;

        public ChangeReportFormTests()
        {
            Directory.CreateDirectory(Path.Combine(_dir, @"Demo\Content"));
            FlareAI.Core.Paths.Root = Path.Combine(_dir, "data");
        }

        public void Dispose()
        {
            FlareAI.Core.Paths.Root = _prevRoot;
            try { Directory.Delete(_dir, true); } catch (Exception) { }
        }

        private static IEnumerable<Control> All(Control c) { return c.Controls.Cast<Control>().SelectMany(k => new[] { k }.Concat(All(k))); }

        [Fact]
        public void AnInterruptedChange_CanBeKeptAsItIs()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    UiThread.Enter();
                    var project = new ProjectFolder(Path.Combine(_dir, "Demo"));
                    var one = Path.Combine(_dir, @"Demo\Content\one.htm");
                    var two = Path.Combine(_dir, @"Demo\Content\two.htm");
                    File.WriteAllText(one, "<p>1</p>");
                    var change = new ProjectChange(project, "Split Topic");
                    change.Modify(one, File.ReadAllBytes(one), Encoding.UTF8.GetBytes("<p>one</p>"));
                    change.Create(two, Encoding.UTF8.GetBytes("<p>2</p>"));
                    change.Apply();
                    // As a kill part way would leave it.
                    var record = Directory.GetFiles(FlareAI.Core.Paths.Changes, "applied.json", SearchOption.AllDirectories).Single();
                    File.Move(record, Path.Combine(Path.GetDirectoryName(record), "applying.json"));
                    File.Delete(two);
                    var last = ProjectChange.Last(project);

                    using (var form = new ChangeReportForm(last, project, "An earlier change didn't finish.", p => { }, last.Undo))
                    {
                        form.Show();
                        var buttons = All(form).OfType<Button>().ToDictionary(b => b.Text);
                        buttons["Undo"].PerformClick();
                        Assert.False(buttons["Undo"].Enabled);
                        Assert.False(buttons["Keep Files"].Enabled);
                        form.Close();
                    }
                    Assert.Null(ProjectChange.Last(project));
                }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
        }

        [Fact]
        public void AMessageAboutFilesListsThem()
        {
            var project = new ProjectFolder(Path.Combine(_dir, "Demo"));
            var file = Path.Combine(project.Root, @"Content\one.htm");
            Assert.Equal(ProjectChange.Busy + "\n\nContent\\one.htm",
                ChangeReportForm.Message(new ProjectChangeException(ProjectChange.Busy, new[] { file }), project));
        }

        [Fact]
        public void ItListsTheFiles_OpensOne_AndUndoes()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    UiThread.Enter();
                    var project = new ProjectFolder(Path.Combine(_dir, "Demo"));
                    var one = Path.Combine(_dir, @"Demo\Content\one.htm");
                    var two = Path.Combine(_dir, @"Demo\Content\two.htm");
                    File.WriteAllText(one, "<p>1</p>");
                    var change = new ProjectChange(project, "Split Topic");
                    change.Modify(one, File.ReadAllBytes(one), Encoding.UTF8.GetBytes("<p>one</p>"));
                    change.Create(two, Encoding.UTF8.GetBytes("<p>2</p>"));
                    change.Apply();

                    var opened = new List<string>();
                    using (var form = new ChangeReportForm(change, project, "Split one.htm into 2 topics.", opened.Add, change.Undo))
                    {
                        form.Show();
                        var list = All(form).OfType<ListView>().Single();
                        Assert.Equal(new[] { @"Content\one.htm Changed", @"Content\two.htm New" },
                            list.Items.Cast<ListViewItem>().Select(i => i.Text + " " + i.SubItems[1].Text).ToArray());
                        var buttons = All(form).OfType<Button>().ToDictionary(b => b.Text);
                        buttons["Open"].PerformClick();
                        Assert.Equal(one, opened.Single());
                        buttons["Undo"].PerformClick();
                        Assert.False(File.Exists(two));
                        Assert.Equal("<p>1</p>", File.ReadAllText(one));
                        Assert.False(buttons["Undo"].Enabled);
                        Assert.Contains(All(form).OfType<Label>(), l => l.Text == "Undone. The files are as they were.");
                        form.Close();
                    }
                }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
        }
    }
}

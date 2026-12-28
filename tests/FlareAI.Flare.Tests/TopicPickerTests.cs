using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Editing;
using FlareAI.Flare.UI;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Flare.Tests
{
    /// <summary>The topic picker window: it reads the project off the UI thread, ticks by keyboard and stays quick on a large project.</summary>
    [Collection("Panes")]
    public class TopicPickerTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "hs-picker-" + Guid.NewGuid().ToString("N"));

        public TopicPickerTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
            File.WriteAllText(Path.Combine(_dir, "Demo.flprj"), "<CatapultProject />");
        }

        public void Dispose() { try { Directory.Delete(_dir, true); } catch (Exception) { } }

        private void Project(int topics)
        {
            var toc = new StringBuilder("<CatapultToc Version=\"1\">\r\n");
            for (var folder = 0; folder * 50 < topics; folder++)
            {
                Directory.CreateDirectory(Path.Combine(_dir, @"Content\area" + folder.ToString("000")));
                toc.Append("<TocEntry Title=\"Area " + folder + "\">\r\n");
                for (var i = folder * 50; i < Math.Min(topics, folder * 50 + 50); i++)
                {
                    var name = "area" + folder.ToString("000") + "/topic" + i.ToString("0000") + ".htm";
                    File.WriteAllText(Path.Combine(_dir, "Content", name), "<html><head><title>Topic " + i + "</title></head><body><h1>Topic " + i + "</h1><p>Text.</p></body></html>");
                    toc.Append("<TocEntry Title=\"[%=System.LinkedTitle%]\" Link=\"/Content/" + name + "\" />\r\n");
                }
                toc.Append("</TocEntry>\r\n");
            }
            Directory.CreateDirectory(Path.Combine(_dir, @"Project\TOCs"));
            File.WriteAllText(Path.Combine(_dir, @"Project\TOCs\Main.fltoc"), toc.Append("</CatapultToc>").ToString());
        }

        private static void OnUiThread(Action test)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { UiThread.Enter(); test(); }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.True(failure == null, failure == null ? "" : failure.ToString());
        }

        private static void Pump(Func<bool> done)
        {
            var watch = Stopwatch.StartNew();
            while (!done())
            {
                Assert.True(watch.Elapsed.TotalSeconds < 60, "The list did not finish loading.");
                Application.DoEvents();
                Thread.Sleep(5);
            }
        }

        private static IEnumerable<Control> All(Control c) { return c.Controls.Cast<Control>().SelectMany(k => new[] { k }.Concat(All(k))); }

        // What the Space key does: the box changes and the tree says the keyboard did it.
        private static void Tick(TreeView tree, TreeNode node)
        {
            node.Checked = !node.Checked;
            typeof(TreeView).GetMethod("OnAfterCheck", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(tree, new object[] { new TreeViewEventArgs(node, TreeViewAction.ByKeyboard) });
            Application.DoEvents();
        }

        [Fact]
        public void TopicsCanBeTickedFilteredAndReturned()
        {
            Project(120);
            OnUiThread(() =>
            {
                using (var form = new TopicPickerForm(new ProjectFolder(_dir), "Merge Topics", "Compare", new[] { Path.Combine(_dir, @"Content\area000\topic0001.htm") }))
                {
                    form.Show();
                    var picker = All(form).OfType<TopicPicker>().Single();
                    var tree = All(form).OfType<TreeView>().Single();
                    var ok = All(form).OfType<Button>().Single(b => b.Text == "Compare");
                    Pump(() => picker.Ready);
                    Assert.True(ok.Enabled);
                    Assert.Equal(new[] { "area000 (1 of 50 selected)", "area001", "area002" }, tree.Nodes.Cast<TreeNode>().Select(n => n.Text).ToArray());

                    Tick(tree, tree.Nodes[2]);
                    Assert.Equal(21, picker.Selected.Count);
                    Assert.Contains(All(form).OfType<Label>(), l => l.Text == "21 of 120 selected");

                    All(form).OfType<TextBox>().Single().Text = "topic0007";
                    picker.ApplyFilter();
                    Assert.Single(tree.Nodes);
                    Assert.Equal("topic0007.htm", tree.Nodes[0].Nodes[0].Text);   // the match is opened
                    All(form).OfType<Button>().Single(b => b.Text == "Select All").PerformClick();
                    Assert.Equal(22, picker.Selected.Count);
                    Assert.True(tree.Nodes[0].Checked);
                    All(form).OfType<TextBox>().Single().Text = "";
                    picker.ApplyFilter();

                    All(form).OfType<RadioButton>().Single(r => r.Text == "TOC").Checked = true;
                    Pump(() => picker.Ready);
                    Assert.Equal("Area 0 (2 of 50 selected)", tree.Nodes[0].Text);
                    tree.Nodes[0].Expand();
                    Assert.Equal("Topic 7", tree.Nodes[0].Nodes[7].Text);
                    Assert.True(tree.Nodes[0].Nodes[7].Checked);
                    Assert.True(tree.Nodes[2].Checked);

                    ok.PerformClick();
                    Assert.Equal(22, form.Selected.Count);
                }
            });
        }

        // What Flare's message loop does with a key press, as far as the dialog's OK is concerned.
        private static void PressEnter(Control at)
        {
            var message = Message.Create(at.Handle, 0x100 /* WM_KEYDOWN */, (IntPtr)(int)Keys.Enter, IntPtr.Zero);
            if (at.PreProcessControlMessage(ref message) != PreProcessControlState.MessageProcessed)
                typeof(Control).GetMethod("WndProc", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(at, new object[] { message });
            Application.DoEvents();
        }

        [Fact]
        public void EnterInTheFilter_AppliesItAndLeavesTheWindowOpen()
        {
            Project(60);
            OnUiThread(() =>
            {
                using (var form = new TopicPickerForm(new ProjectFolder(_dir), "Merge Topics", "Compare", new[] { Path.Combine(_dir, @"Content\area000\topic0001.htm") }))
                {
                    form.Show();
                    var picker = All(form).OfType<TopicPicker>().Single();
                    Pump(() => picker.Ready);
                    var filter = All(form).OfType<TextBox>().Single();
                    filter.Focus();
                    filter.Text = "topic0007";

                    PressEnter(filter);

                    Assert.Equal(DialogResult.None, form.DialogResult);
                    Assert.Single(All(form).OfType<TreeView>().Single().Nodes);
                }
            });
        }

        [Fact]
        public void ATocThatCantBeRead_FailsAlone_AndTheFoldersComeBack()
        {
            Project(60);
            Directory.CreateDirectory(Path.Combine(_dir, @"Project\TOCs\Print"));
            File.WriteAllText(Path.Combine(_dir, @"Project\TOCs\Print\Main.fltoc"), "<CatapultToc><broken>");
            OnUiThread(() =>
            {
                using (var form = new TopicPickerForm(new ProjectFolder(_dir), "Merge Topics", "Compare", new[] { Path.Combine(_dir, @"Content\area000\topic0001.htm") }))
                {
                    form.Show();
                    var picker = All(form).OfType<TopicPicker>().Single();
                    var tree = All(form).OfType<TreeView>().Single();
                    var ok = All(form).OfType<Button>().Single(b => b.Text == "Compare");
                    var folders = All(form).OfType<RadioButton>().Single(r => r.Text == "Folders");
                    var tocs = All(form).OfType<RadioButton>().Single(r => r.Text == "TOC");
                    Pump(() => picker.Ready);
                    var names = All(form).OfType<ComboBox>().Single();
                    Assert.Equal(new[] { @"Main (Project\TOCs)", @"Main (Project\TOCs\Print)" }, names.Items.Cast<string>().ToArray());

                    names.SelectedIndex = 1;
                    tocs.Checked = true;
                    Pump(() => All(form).OfType<Label>().Any(l => l.Text == "House Style couldn't read this TOC."));
                    Assert.Empty(tree.Nodes);
                    Assert.False(ok.Enabled);

                    folders.Checked = true;
                    Pump(() => picker.Ready);
                    Assert.Equal(2, tree.Nodes.Count);
                    Assert.True(ok.Enabled);
                }
            });
        }

        [Fact]
        public void ClosingTheWindow_StopsTheRead()
        {
            Project(2000);
            OnUiThread(() =>
            {
                var ended = new ManualResetEventSlim();
                var form = new TopicPickerForm(new ProjectFolder(_dir), "Merge Topics", "Compare");
                var picker = All(form).OfType<TopicPicker>().Single();
                picker.ReadEnded = () => ended.Set();
                var watch = Stopwatch.StartNew();
                form.Show();
                form.Dispose();
                Assert.True(ended.Wait(TimeSpan.FromSeconds(30)), "The read went on.");
                _out.WriteLine("stopped after " + watch.ElapsedMilliseconds + " ms");
                Assert.False(picker.Ready);
            });
        }

        [Fact]
        public void ALargeProject_OpensWithoutHoldingTheWindow()
        {
            Project(5000);
            OnUiThread(() =>
            {
                using (var form = new TopicPickerForm(new ProjectFolder(_dir), "Rewrite Topics", "Start"))
                {
                    var watch = Stopwatch.StartNew();
                    form.Show();
                    var shown = watch.ElapsedMilliseconds;
                    var picker = All(form).OfType<TopicPicker>().Single();
                    var tree = All(form).OfType<TreeView>().Single();
                    Pump(() => picker.Ready);
                    var folders = watch.ElapsedMilliseconds;

                    watch.Restart();
                    All(form).OfType<TextBox>().Single().Text = "topic";
                    picker.ApplyFilter();
                    var all = watch.ElapsedMilliseconds;

                    watch.Restart();
                    All(form).OfType<Button>().Single(b => b.Text == "Select All").PerformClick();
                    var selectAll = watch.ElapsedMilliseconds;
                    Assert.Equal(5000, picker.Selected.Count);

                    All(form).OfType<TextBox>().Single().Text = "";
                    picker.ApplyFilter();
                    watch.Restart();
                    All(form).OfType<RadioButton>().Single(r => r.Text == "TOC").Checked = true;
                    Pump(() => picker.Ready);
                    var toc = watch.ElapsedMilliseconds;

                    var line = "5,000 topics: window " + shown + " ms, folder list " + folders + " ms, filter keeping all " + all
                               + " ms, Select All " + selectAll + " ms, TOC view " + toc + " ms.";
                    _out.WriteLine(line);
                    var report = Environment.GetEnvironmentVariable("HS_PICKER_TIMES");
                    if (report != null) File.WriteAllText(report, line);
                    Assert.Equal(100, tree.Nodes.Count);
                }
            });
        }
    }
}

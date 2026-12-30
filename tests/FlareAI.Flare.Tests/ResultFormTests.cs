using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Settings;
using FlareAI.Flare.UI;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>Fix Grammar's list: every fix in one place, Change All, Change, Ignore and what isn't shown.</summary>
    [Collection("Panes")]
    public class ResultFormTests
    {
        private const string Sentence = "You can see and recieve a balance. The list is empty. Select Save in 5 minutes.";
        private const string Answer = "You must see and receive a balance. The list was empty. Select Save within {{1}} minutes.";   // {{1}} is how the model is shown the number

        private static IEnumerable<Control> All(Control root)
        {
            return root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(All(c)));
        }

        private static Button Named(Form f, string name) { return All(f).OfType<Button>().Single(b => b.AccessibleName == name); }

        private static void Click(Button b)
        {
            typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(b, new object[] { EventArgs.Empty });
        }

        /// <summary>The body runs in a method of its own, so no control type is loaded before the thread is on the tests' desktop.</summary>
        private static void Sta(Action body)
        {
            Exception error = null;
            FixIgnored.Clear();
            var t = new Thread(() => { UiThread.Enter(); try { body(); } catch (Exception ex) { error = ex; } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (error != null) throw new Exception(error.ToString(), error);
        }

        private static void Open(bool highOnly, Action<ResultForm, FlareSimDocument> body) { Open(new PluginSettings { FixLearning = "off", FixChangeAll = highOnly ? "high" : "all" }, body); }

        // A table of its own: spelling is High and everything the model picked is Medium, but for a kind named as thin.
        private static void Measured(string thin = null)
        {
            var rows = new List<FixMeasure>();
            foreach (var kind in FixKind.All)
                foreach (var source in new[] { FixConfidence.Chosen, FixConfidence.Split })
                    rows.Add(new FixMeasure { Kind = kind, Source = source, Right = 80, Total = 100, Left = 100, Aimed = 100 });
            // "is" to "was" is the thin one: too few judged to be above Low.
            if (thin != null)
                foreach (var row in rows.Where(r => r.Kind == "Word choice" || r.Kind == FixKind.VerbForm || r.Kind == FixKind.Agreement)) { row.Right = 8; row.Total = 10; }
            foreach (var key in new[] { "Spelling", "grammar:spelling" })
                foreach (var route in new[] { FixConfidence.Checked, FixConfidence.Listed, FixConfidence.Proved })
                    rows.Add(new FixMeasure { Kind = key, Source = route, Right = 200, Total = 200, Left = 100, Aimed = 100 });
            FixConfidence.Table = rows;
        }

        private static void Open(PluginSettings settings, Action<ResultForm, FlareSimDocument> body, string thin = null)
        {
            Measured(thin);
            var llm = new ScriptedLlmClient().WhenTask("rewrite",
                "{\"changes\":[{\"run_id\":\"r1\",\"text\":\"" + Answer + "\"}],\"needs_restructure\":false,\"note\":\"\"}")
                // Asked which of two is right, the model takes "must" and "was" and refuses "within".
                .Choosing((a, b) => a.Contains("within") ? "B" : b.Contains("within") ? "A"
                                    : a.Contains("must") || a.Contains("was") ? "A" : "B");
            var doc = FlareSimDocument.FromXml("<html><body><p>" + Sentence + "</p></body></html>");
            var runner = new ActionRunner(llm, new PromptBuilder(null), 1024);
            var blocks = new List<XmlNode> { doc.Document.SelectSingleNode("//p") };
            using (var form = new ResultForm("Fix Grammar", runner, doc, ActionKind.Rewrite, runner.PresetInstruction(RewritePresets.FixGrammar), blocks)
                { CorrectsOnly = true, FixSettings = settings })
            {
                form.Show();
                var clock = Stopwatch.StartNew();
                while (!All(form).OfType<Button>().Any(b => b.Text == "Ignore"))
                {
                    Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), "no list");
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                Application.DoEvents();
                body(form, doc);
            }
        }

        private static int Rows(Form f) { return All(f).OfType<Button>().Count(b => b.Text == "Ignore"); }

        [Fact]
        public void EveryFixIsOneRow_AndFitsAtAnyWidth() { Sta(() => Open(false, Listed)); }

        private static void Listed(ResultForm form, FlareSimDocument doc)
        {
            Assert.Equal(3, Rows(form));
            // Nothing is waiting to be cancelled once the list is up.
            Assert.Equal("Close", ((Button)form.CancelButton).Text);
            Assert.Contains(All(form).OfType<LinkLabel>(), l => l.Text.StartsWith("Not shown (", StringComparison.Ordinal));
            Assert.DoesNotContain(All(form).OfType<Label>(), l => l.Text == "Corrections" || l.Text == "Suggestions" || l.Text == "Left out");
            var first = Named(form, "Change, 1 of 3");
            var row = first.Parent.Parent;
            foreach (var width in new[] { form.Width, form.MinimumSize.Width })
            {
                form.Width = width;
                Application.DoEvents();
                var sentence = row.Controls.OfType<RichTextBox>().Single();
                Assert.True(first.Parent.Left >= sentence.Right, "buttons are not beside the text at " + width);
                Assert.All(row.Controls.OfType<Label>(), l => Assert.True(l.Bounds.Right <= first.Parent.Left, l.Text + " runs under the buttons at " + width));
                Assert.Equal(2, row.Controls.OfType<Label>().Count());
            }
        }

        [Fact]
        public void ChangeAllChangesEveryRow_AndOneUndoTakesThemBack() { Sta(() => Open(false, ChangesAll)); }

        private static void ChangesAll(ResultForm form, FlareSimDocument doc)
        {
            var before = doc.Document.OuterXml;
            Click(Named(form, "Change All"));
            Assert.False(form.Visible);
            Assert.Equal(DialogResult.OK, form.DialogResult);
            var text = doc.Document.SelectSingleNode("//p").InnerText;
            Assert.Contains("must", text);
            Assert.Contains("receive", text);
            Assert.Contains("was", text);
            doc.Undo();
            Assert.Equal(before, doc.Document.OuterXml);
        }

        [Fact]
        public void HighOnly_ChangeAllLeavesTheMediumRows() { Sta(() => Open(true, HighOnly)); }

        private static void HighOnly(ResultForm form, FlareSimDocument doc)
        {
            Click(Named(form, "Change All"));
            Assert.True(form.Visible);
            Assert.Equal(2, Rows(form));
            Assert.False(Named(form, "Change All").Enabled);
            Click(Named(form, "Ignore, 1 of 2"));
            Click(Named(form, "Ignore, 1 of 1"));
            Assert.True(form.Visible);
            Assert.Same(Named(form, "Close"), form.ActiveControl);
        }

        [Fact]
        public void ByDefault_ChangeAllTakesMediumAndHigh_AndLeavesLow() { Sta(() => Open(new PluginSettings { FixLearning = "off" }, Default, "was")); }

        private static void Default(ResultForm form, FlareSimDocument doc)
        {
            Click(Named(form, "Change All"));
            var text = doc.Document.SelectSingleNode("//p").InnerText;
            Assert.Contains("receive", text);
            Assert.True(form.Visible);
            Assert.Contains(All(form).OfType<Label>(), l => l.Text == "Low");
            Assert.False(Named(form, "Change All").Enabled);
        }

        // The first row is the spelling, a correction no choice was asked about.
        [Fact]
        public void AnIgnoredRowStaysIgnored_ThroughAResortAndANewRun() { Sta(() => { Open(false, IgnoreThenSort); Open(false, NotBack); }); }

        private static void IgnoreThenSort(ResultForm form, FlareSimDocument doc)
        {
            Click(Named(form, "Ignore, 1 of 3"));
            foreach (var name in new[] { "Sort", "Refill" })
                typeof(ResultForm).GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(form, null);
            Assert.Equal(2, Rows(form));
            Click(Named(form, "Change All"));
            Assert.Contains("recieve", doc.Document.SelectSingleNode("//p").InnerText);
        }

        private static void NotBack(ResultForm form, FlareSimDocument doc)
        {
            Assert.Equal(2, Rows(form));
            Click(Named(form, "Change All"));
            Assert.Contains("recieve", doc.Document.SelectSingleNode("//p").InnerText);
        }

        [Fact]
        public void ShowHighOnly_ListsOnlyHigh() { Sta(() => Open(new PluginSettings { FixLearning = "off", FixShow = "high" }, ShownHigh)); }

        private static void ShownHigh(ResultForm form, FlareSimDocument doc) { Assert.Equal(1, Rows(form)); }

        [Fact]
        public void ARowChangesOnlyItself() { Sta(() => Open(false, OneRow)); }

        private static void OneRow(ResultForm form, FlareSimDocument doc)
        {
            Click(Named(form, "Change, 1 of 3"));   // the High row, the spelling
            var text = doc.Document.SelectSingleNode("//p").InnerText;
            Assert.DoesNotContain("must", text);
            Assert.Equal(2, Rows(form));
            Assert.True(form.Visible);
        }

        [Fact]
        public void AKindIgnoredOftenIsNoLongerShown_AndUndoShowsItAgain()
        {
            var was = FlareAI.Core.Paths.Root;
            var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fix-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            try
            {
                FlareAI.Core.Paths.Root = root;
                var memory = FixMemory.Open(null, null);
                var other = new XmlDocument();
                other.LoadXml("<p>a b</p>");
                var ignored = new Suggestion
                {
                    Kind = "Word choice", Source = FixConfidence.Chosen, Corrections = new List<TextEdit>(),
                    Edits = new List<TextEdit> { new TextEdit { Element = other.DocumentElement, Original = "a b", Start = 2, Length = 1, Text = "c" } }
                };
                for (var i = 0; i < 45; i++) memory.Record(ignored, false);
                Sta(() => Open(new PluginSettings { FixLearning = "local" }, Told));
            }
            finally { FlareAI.Core.Paths.Root = was; }
        }

        private static void Told(ResultForm form, FlareSimDocument doc)
        {
            Assert.Contains(All(form).OfType<Label>(), l => l.Visible && l.Text == "Word choice fixes are no longer shown.");
            var shown = Rows(form);
            var undo = All(form).OfType<LinkLabel>().Single(l => l.Text == "Undo");
            typeof(LinkLabel).GetMethod("OnLinkClicked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(undo, new object[] { new LinkLabelLinkClickedEventArgs(undo.Links[0]) });
            Assert.True(Rows(form) > shown, "the kind did not come back");
        }
    }
}

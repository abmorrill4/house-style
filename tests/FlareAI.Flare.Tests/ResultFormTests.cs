using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Flare.UI;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>Fix Grammar's result window, from the answer to the last suggestion.</summary>
    [Collection("Panes")]
    public class ResultFormTests
    {
        private const string Sentence = "You can see and recieve a balance. The list is empty. Select Save in 5 minutes.";
        private const string Answer = "You must see and receive a balance. The list was empty. Select Save within {{1}} minutes.";   // {{1}} is how the model is shown the number

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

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

        private static bool Shows(Form f, string label) { return All(f).OfType<Label>().Any(l => l.Visible && l.Text == label); }

        /// <summary>The body runs in a method of its own, so no control type is loaded before the thread is on the tests' desktop.</summary>
        private static void Sta(Action body)
        {
            Exception error = null;
            var t = new Thread(() => { UiThread.Enter(); try { body(); } catch (Exception ex) { error = ex; } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (error != null) throw new Exception(error.ToString(), error);
        }

        private static void Open(Action<ResultForm> body)
        {
            var llm = new ScriptedLlmClient().WhenTask("rewrite",
                "{\"changes\":[{\"run_id\":\"r1\",\"text\":\"" + Answer + "\"}],\"needs_restructure\":false,\"note\":\"\"}")
                // Asked which of two is right, the model takes "must" and "was" and refuses "within".
                .Choosing((a, b) => a.Contains("within") ? "B" : b.Contains("within") ? "A"
                                    : a.Contains("must") || a.Contains("was") ? "A" : "B");
            var doc = FlareSimDocument.FromXml("<html><body><p>" + Sentence + "</p></body></html>");
            var runner = new ActionRunner(llm, new PromptBuilder(null), 1024);
            var blocks = new List<XmlNode> { doc.Document.SelectSingleNode("//p") };
            using (var form = new ResultForm("Fix Grammar", runner, doc, ActionKind.Rewrite, runner.PresetInstruction(RewritePresets.FixGrammar), blocks) { CorrectsOnly = true })
            {
                form.Show();
                var clock = Stopwatch.StartNew();
                while (!All(form).OfType<Button>().Any(b => b.Text == "Ignore"))
                {
                    Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), "no suggestions");
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                Application.DoEvents();
                body(form);
            }
        }

        [Fact]
        public void TheWindowStaysForWhatWasLeftOut() { Sta(() => Open(LeftOutStays)); }

        private static void LeftOutStays(ResultForm form)
        {
            var corrections = All(form).OfType<RichTextBox>().First(b => b.Parent == form);
            var first = Named(form, "Change, suggestion 1 of 2");
            var row = first.Parent.Parent;
            // As opened, then as narrow as the window goes.
            foreach (var width in new[] { form.Width, form.MinimumSize.Width })
            {
                form.Width = width;
                Application.DoEvents();
                Assert.Equal(0, GetWindowLong(corrections.Handle, -16) & 0x00200000 /* WS_VSCROLL: text that fits has no scroll bar */);
                // Two lines a row, with Change and Ignore to the right of them.
                var sentence = row.Controls.OfType<RichTextBox>().Single();
                var reason = row.Controls.OfType<Label>().Single();
                Assert.True(first.Parent.Left >= sentence.Right && first.Parent.Left >= reason.Right, "buttons are not beside the text at " + width);
                Assert.True(row.Height <= sentence.Height + reason.Height + form.Font.Height / 2, "a row is " + row.Height + " high at " + width);
            }

            // A row makes its own change only, and Change All still has the correction.
            Click(first);
            Assert.False(Shows(form, "Corrections made"));
            Click(Named(form, "Change All"));
            Assert.True(Shows(form, "Corrections made"));
            Click(Named(form, "Change, suggestion 1 of 1"));
            Assert.True(form.Visible);
            Assert.True(Shows(form, "Left out"));
            var close = Named(form, "Close");
            Assert.Equal("Close", close.Text);
            Assert.Same(close, form.ActiveControl);
        }

        [Fact]
        public void ChangeAll_RenamesItsButtons_AndTheLastIgnoreLeavesTheWindow() { Sta(() => Open(ChangeAll)); }

        private static void ChangeAll(ResultForm form)
        {
            Click(Named(form, "Change All"));
            Assert.True(Shows(form, "Corrections made"));
            Assert.Equal("Close", Named(form, "Close").Text);
            Click(Named(form, "Ignore, suggestion 1 of 2"));
            Click(Named(form, "Ignore, suggestion 1 of 1"));
            Assert.True(form.Visible);
            Assert.Same(Named(form, "Close"), form.ActiveControl);
        }
    }
}

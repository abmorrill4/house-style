using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Flare.UI;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Flare.Tests
{
    [Collection("Panes")]
    public class NewTopicFormTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "hs-newtopic-" + Guid.NewGuid().ToString("N"));
        private readonly string _prevRoot = FlareAI.Core.Paths.Root;
        public NewTopicFormTests() { Directory.CreateDirectory(Path.Combine(_root, "Content")); FlareAI.Core.Paths.Root = _root; }
        public void Dispose() { FlareAI.Core.Paths.Root = _prevRoot; try { Directory.Delete(_root, true); } catch (Exception) { } }

        private static string Answer(string title, string text)
        {
            return "{\"title\":\"" + title + "\",\"blocks\":[{\"type\":\"p\",\"text\":\"" + text + "\",\"items\":[],\"rows\":[],\"sources\":[1]}],\"note\":\"\"}";
        }

        private sealed class Window
        {
            public NewTopicForm Form;
            public readonly ScriptedLlmClient Llm = new ScriptedLlmClient();
            public int Asked;
            public bool Close = false;

            public T Find<T>(string name) where T : Control
            {
                return All(Form).OfType<T>().First(c => c.AccessibleName == name || c.Text == name);
            }

            private static IEnumerable<Control> All(Control root)
            {
                foreach (Control c in root.Controls)
                {
                    yield return c;
                    foreach (var child in All(c)) yield return child;
                }
            }

            public void Click(string text) { Find<Button>(text).PerformClick(); Application.DoEvents(); }

            public void Draft(string button = "Draft")
            {
                Click(button);
                Wait(() => Find<Button>("Create Topic").Enabled && Find<Button>("Create Topic").Visible);
            }
        }

        public static void Wait(Func<bool> done)
        {
            var until = DateTime.UtcNow.AddSeconds(20);
            while (!done())
            {
                if (DateTime.UtcNow > until) throw new TimeoutException("The window didn't get there in 20 s.");
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }

        private void Run(Action<Window> body)
        {
            Exception error = null;
            var t = new Thread(() =>
            {
                UiThread.Enter();
                var w = new Window();
                try
                {
                    var runner = new ActionRunner(w.Llm, new PromptBuilder(null), 1024);
                    w.Form = new NewTopicForm(runner, Path.Combine(_root, "Content"), "", "anthropic", n => n) { Opacity = 0, ShowInTaskbar = false };
                    w.Form.ConfirmClose = () => { w.Asked++; return w.Close; };
                    w.Form.Show();
                    w.Find<TextBox>("Paste your notes or a transcript").Text = "Turn on alerts.";
                    body(w);
                }
                catch (Exception ex) { error = ex; }
                finally { if (w.Form != null) { w.Close = true; w.Form.Dispose(); } }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            if (!t.Join(60000)) throw new TimeoutException("The New Topic test didn't finish in 60 s.");
            if (error != null) throw new Exception(error.Message, error);
        }

        [DesktopFact]
        public void CancelAsksBeforeLosingADraft()
        {
            Run(w =>
            {
                w.Llm.ThenText(Answer("Alerts", "Turn on alerts."));
                w.Draft();
                w.Click("Cancel");   // Esc clicks the same button
                Assert.Equal(1, w.Asked);
                Assert.True(w.Form.Visible);
                w.Form.Close();      // the title bar
                Assert.Equal(2, w.Asked);
                w.Close = true;
                w.Click("Cancel");
                Assert.Equal(3, w.Asked);
                Assert.False(w.Form.Visible);
            });
        }

        [DesktopFact]
        public void DraftAfterBackLeavesOutTheOldChanges_AndDraftAgainKeepsWhatWasTyped()
        {
            Run(w =>
            {
                w.Llm.ThenText(Answer("Alerts", "Turn on alerts."));
                w.Llm.ThenText(Answer("Alerts again", "Turn on alerts now."));
                w.Llm.ThenText(Answer("Third", "Turn on alerts."));
                w.Draft();
                w.Find<TextBox>("Title").Text = "My title";
                w.Find<TextBox>("Change the draft").Text = "make it shorter";
                w.Draft("Draft Again");
                Wait(() => w.Llm.Calls == 2 && w.Find<Button>("Create Topic").Enabled);
                Assert.Equal("My title", w.Find<TextBox>("Title").Text);
                Assert.Equal("My-title.htm", w.Find<TextBox>("File name").Text);
                w.Click("Back");
                w.Draft();
                Wait(() => w.Llm.Calls == 3 && w.Find<Button>("Create Topic").Enabled);
                Assert.Contains("make it shorter", w.Llm.Requests[1].User);
                Assert.DoesNotContain("make it shorter", w.Llm.Requests[2].User);
            });
        }

        private const string TableAnswer = "{\"title\":\"Alerts\",\"blocks\":[{\"type\":\"table\",\"text\":\"\",\"items\":[],\"rows\":[[{\"text\":\"Channel\",\"gap\":false},{\"text\":\"Arrival time\",\"gap\":false},{\"text\":\"Cost\",\"gap\":false}],[{\"text\":\"Email\",\"gap\":false},{\"text\":\"Within 15 minutes of the change to the balance of the account, and again the next morning when the balance is still under the amount that you set for the alert on that account\",\"gap\":false},{\"text\":\"Free\",\"gap\":false}]],\"sources\":[1]},{\"type\":\"p\",\"text\":\"Select Save.\",\"items\":[],\"rows\":[],\"sources\":[1]},{\"type\":\"gap\",\"text\":\"\",\"items\":[],\"rows\":[],\"sources\":[1]}],\"note\":\"\"}";

        private static int TableRight(Window w)
        {
            return System.Text.RegularExpressions.Regex.Matches(w.Find<RichTextBox>("Draft").Rtf, @"\\cellx(\d+)").Cast<System.Text.RegularExpressions.Match>().Max(m => int.Parse(m.Groups[1].Value));
        }

        private static int Room(Window w)
        {
            var preview = w.Find<RichTextBox>("Draft");
            using (var g = preview.CreateGraphics()) return (int)(preview.ClientSize.Width * 1440 / g.DpiX);
        }

        [DesktopFact]
        public void ATableFitsThePreviewFromTheFirstDraftAndAfterAResize()
        {
            Run(w =>
            {
                w.Llm.ThenText(TableAnswer);
                w.Draft();
                var first = TableRight(w);
                Assert.InRange(first, Room(w) / 2, Room(w));
                w.Form.Width += 200;
                Application.DoEvents();
                Assert.True(TableRight(w) > first, "the table kept its old width");
                w.Form.Width = w.Form.MinimumSize.Width;
                Application.DoEvents();
                Assert.True(TableRight(w) <= Room(w), "the table runs off the edge");
            });
        }

        [DesktopFact]
        public void APlaceToFillInIsSelectedAfterATable()
        {
            Run(w =>
            {
                w.Llm.ThenText(TableAnswer);
                w.Draft();
                w.Form.Open(new CheckItem { Find = "Add details here" });
                Assert.Equal("Add details here", w.Find<RichTextBox>("Draft").SelectedText);
            });
        }

        [DesktopFact]
        public void EachStepKeepsItsOwnSmallestSize()
        {
            Run(w =>
            {
                w.Llm.ThenText(Answer("Alerts", "Turn on alerts."));
                var ask = w.Form.MinimumSize;
                w.Draft();
                var review = w.Form.MinimumSize;
                Assert.True(review.Width > ask.Width && review.Height > ask.Height);
                w.Form.Size = new System.Drawing.Size(100, 100);
                Assert.Equal(review, w.Form.Size);
                w.Click("Back");
                Assert.False(w.Form.MinimumSize.IsEmpty);
                w.Form.Size = new System.Drawing.Size(100, 100);
                Assert.Equal(w.Form.MinimumSize, w.Form.Size);
            });
        }

        [DesktopFact]
        public void TheTemplateTheWriterPickedStaysWhenWriteChanges()
        {
            Directory.CreateDirectory(Path.Combine(_root, @"Content\t"));
            File.WriteAllText(Path.Combine(_root, @"Content\t\one.htm"), "<html><head /><body><h1>One</h1></body></html>");
            Run(w =>
            {
                var based = w.Find<ComboBox>("Based on");
                var write = w.Find<ComboBox>("Write");
                write.SelectedIndex = 1;
                Assert.Equal("Blank topic", based.Text);
                based.SelectedIndex = based.FindStringExact(@"t\one.htm");
                write.SelectedIndex = 2;
                Assert.Equal(@"t\one.htm", based.Text);
            });
        }

        [DesktopFact]
        public void TheTitleBoxHeadsThePreview()
        {
            Run(w =>
            {
                w.Llm.ThenText(Answer("Alerts", "Turn on alerts."));
                w.Draft();
                w.Find<TextBox>("Title").Text = "My own title";
                Assert.StartsWith("My own title", w.Find<RichTextBox>("Draft").Text);
            });
        }

        [DesktopFact]
        public void AddFilesStartsInTheProjectAndThenWhereTheLastFileCameFrom()
        {
            Run(w =>
            {
                Assert.Equal(_root, w.Form.StartFolder());
                FlareAI.Core.Settings.TopicChoices.RememberSourceFolder(Path.Combine(_root, "Content"), Path.GetTempPath());
                Assert.Equal(Path.GetTempPath(), w.Form.StartFolder());
            });
        }

        [DesktopFact]
        public void ATitleTheSourceDoesNotCoverHasToBeTypedBeforeTheTopicIsCreated()
        {
            Run(w =>
            {
                w.Llm.ThenText(Answer("Set up {{GAP}}", "Turn on alerts."));
                w.Llm.ThenText(Answer("Set up {{GAP}}", "Turn on alerts."));
                w.Click("Draft");
                Wait(() => w.Find<Button>("Create Topic").Visible);
                Assert.Equal("", w.Find<TextBox>("Title").Text);
                Assert.False(w.Find<Button>("Create Topic").Enabled);
                w.Find<TextBox>("Title").Text = "Set up alerts";
                Assert.True(w.Find<Button>("Create Topic").Enabled);
            });
        }

        [DesktopFact]
        public void ATypedTitleGoesWithItsSourceOnly()
        {
            Run(w =>
            {
                w.Llm.ThenText(Answer("Alerts", "Turn on alerts."));
                w.Llm.ThenText(Answer("Alerts again", "Turn on alerts."));
                w.Llm.ThenText(Answer("Payees", "Change a payee."));
                w.Draft();
                w.Find<TextBox>("Title").Text = "My title";
                w.Find<TextBox>("File name").Text = "mine.htm";
                w.Click("Back");
                w.Draft();
                Wait(() => w.Llm.Calls == 2 && w.Find<Button>("Create Topic").Enabled);
                Assert.Equal("My title", w.Find<TextBox>("Title").Text);
                w.Click("Back");
                w.Find<TextBox>("Paste your notes or a transcript").Text = "Change a payee.";
                w.Draft();
                Wait(() => w.Llm.Calls == 3 && w.Find<Button>("Create Topic").Enabled);
                Assert.Equal("Payees", w.Find<TextBox>("Title").Text);
                Assert.Equal("Payees.htm", w.Find<TextBox>("File name").Text);
            });
        }

        [Fact]
        public void UndoSaysWhetherTheTopicWasRemoved()
        {
            var file = FlareAI.Core.Editing.NewFile.Create(Path.Combine(_root, @"Content\a.htm"), "<html />");
            string message;
            Assert.False(NewTopicUndo.Run(file, true, () => { }, out message));
            Assert.Equal("a.htm has changed since it was created, so it wasn't removed. Delete it in Content Explorer.", message);
            Assert.True(NewTopicUndo.Run(file, false, () => { }, out message));
            Assert.Equal("Removed a.htm.", message);
            Assert.False(File.Exists(file.Path));
        }

        [Fact]
        public void UndoWithTheFileLockedLeavesItAndSaysWhy()
        {
            var file = FlareAI.Core.Editing.NewFile.Create(Path.Combine(_root, @"Content\locked.htm"), "<html />");
            string message;
            using (new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.ThrowsAny<IOException>(() => NewTopicUndo.Run(file, false, () => { }, out message));
            Assert.True(File.Exists(file.Path));
        }

        [DesktopFact]
        public void ClosingAsksWhenThereAreNotesAndNotWithoutThem()
        {
            Run(w =>
            {
                w.Click("Cancel");
                Assert.Equal(1, w.Asked);
                Assert.True(w.Form.Visible);
                w.Find<TextBox>("Paste your notes or a transcript").Text = " ";
                w.Click("Cancel");
                Assert.Equal(1, w.Asked);
                Assert.False(w.Form.Visible);
            });
        }

        [DesktopFact]
        public void ClosingAsksWhenThereAreOnlyAddedFiles()
        {
            Run(w =>
            {
                w.Find<TextBox>("Paste your notes or a transcript").Text = "";
                var notes = Path.Combine(_root, "notes.txt");
                File.WriteAllText(notes, "Turn on alerts.");
                var add = typeof(NewTopicForm).GetMethod("AddFiles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                add.Invoke(w.Form, new object[] { new[] { notes } });
                Wait(() => w.Find<ListBox>("Files added").Items.Count == 1);
                w.Click("Cancel");
                Assert.Equal(1, w.Asked);
                Assert.True(w.Form.Visible);
            });
        }

        [DesktopTheory]
        [InlineData(FlareAI.Core.Llm.LlmFailure.Auth, "rejected the key")]
        [InlineData(FlareAI.Core.Llm.LlmFailure.Refusal, "")]
        [InlineData(FlareAI.Core.Llm.LlmFailure.Network, "Network error")]
        public void AnAiErrorIsShownAndTheNotesStay(FlareAI.Core.Llm.LlmFailure failure, string expected)
        {
            Run(w =>
            {
                string shown = null;
                w.Form.Warn = m => shown = m;
                w.Llm.ThenFail(failure);
                w.Click("Draft");
                Wait(() => shown != null);
                Assert.Contains(expected, shown);
                Assert.Equal("Turn on alerts.", w.Find<TextBox>("Paste your notes or a transcript").Text);
                Assert.True(w.Find<Button>("Draft").Enabled);
            });
        }

        [DesktopFact]
        public void TheSecondPassIsShownWhileItRuns()
        {
            Run(w =>
            {
                var seen = new ManualResetEventSlim();
                w.Llm.ThenText(Answer("Alerts", "Turn on {{GAP}} alerts."));
                w.Llm.Then(r => { seen.Wait(10000); return ScriptedLlmClient.Reply.Text(Answer("Alerts", "Turn on alerts."))(r); });
                w.Click("Draft");
                try { Wait(() => w.Form.Controls.Find("status", true).Single().Text == ActionRunner.RewritingStage); }
                finally { seen.Set(); }
                Wait(() => w.Find<Button>("Create Topic").Visible);
            });
        }

        [DesktopFact]
        public void CancelWhileDraftingAbortsTheRequest()
        {
            Run(w =>
            {
                var aborted = new ManualResetEventSlim();
                var started = new ManualResetEventSlim();
                w.Llm.Then(r =>
                {
                    started.Set();
                    if (r.Cancel.WaitHandle != null && r.Cancel.CanBeCanceled && r.Cancel.WaitHandle.WaitOne(10000)) aborted.Set();
                    throw new OperationCanceledException();
                });
                w.Click("Draft");
                Assert.True(started.Wait(10000));
                w.Click("Cancel");
                Assert.Equal(1, w.Asked);   // the notes would be lost
                Assert.False(aborted.IsSet);
                w.Close = true;
                w.Click("Cancel");
                Assert.True(aborted.Wait(10000), "the request was not canceled");
            });
        }
    }
}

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
                Assert.True(aborted.Wait(10000), "the request was not canceled");
            });
        }
    }
}

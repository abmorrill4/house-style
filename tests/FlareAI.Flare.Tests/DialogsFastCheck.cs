using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Feedback;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using FlareAI.Flare.UI;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Feedback;
using FlareAI.TestKit.Llm;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Flare.Tests
{
    /// <summary>Alone: these tests listen to every thread in the process and watch the thread pool.</summary>
    [CollectionDefinition("DialogsFastCheck", DisableParallelization = true)]
    public class DialogsFastCheckCollection { }

    /// <summary>
    /// Every window that does work in the background, against two faults that reviewers and flaky builds kept finding:
    /// the window stands still while the work runs (issues 536 and 537), and closing it while the work runs goes wrong
    /// when the work comes back (issues 295 and 494).
    /// <para>
    /// Each window gets one run against a slow fake: the heartbeat is watched for 900 ms and the window is then closed
    /// while the fake is still waiting. After that it is closed three more times with a fake let go at once, which is
    /// enough to catch a callback that arrives late or something left behind by each close.
    /// </para>
    /// <para>
    /// Set <c>HOUSESTYLE_FASTCHECK_LONG=1</c> for the full-length run. Compared with it, the default run watches a fake
    /// for 900 ms instead of 2000 ms, so a stall that begins later than that is not seen; closes each window 3 more
    /// times instead of 20, so a fault that happens once in many closes is more likely to be missed; and counts USER and
    /// GDI objects over 2 closes instead of 17, so something left behind on fewer than every close can pass. The two
    /// cases with a real slow pattern take the engine's own two seconds in both runs.
    /// </para>
    /// <para>
    /// A second, idle UI thread beats beside the window's. A gap over the bound is a stall only when that control thread
    /// kept beating. When it stopped too, the computer was too busy and the window is opened and watched again, up to
    /// three times, after which the case fails. A gap under the bound passes whatever the control thread did.
    /// </para>
    /// </summary>
    [Collection("DialogsFastCheck")]
    public class DialogsFastCheck : IDisposable
    {
        /// <summary>
        /// The longest the window may stand still while its work runs. Over 100 healthy gaps measured with a build running
        /// beside the test, the longest was 306 ms, and work on the UI thread stands still for at least <see cref="HoldMs"/>. A window
        /// that goes over this has a fault: don't raise it.
        /// </summary>
        private const int BoundMs = 500;
        private static readonly bool Long = Environment.GetEnvironmentVariable("HOUSESTYLE_FASTCHECK_LONG") == "1";
        /// <summary>A control gap over this means the computer was too busy for a try to show anything.</summary>
        private const int ControlBoundMs = BoundMs / 2;
        private const int Tries = 3;
        /// <summary>How long the heartbeat watches the work. The slow fake waits at least this long.</summary>
        private static readonly int HoldMs = Long ? 2000 : 900;
        /// <summary>
        /// How much longer the fake waits before letting itself go, which only matters when the UI thread is the one
        /// waiting on it. A healthy window is closed and the fake let go long before.
        /// </summary>
        private const int LetGoMs = 1000;
        /// <summary>Closes after the first, each with a fake let go at once.</summary>
        private static readonly int Closes = Long ? 20 : 3;
        /// <summary>Closes before the USER and GDI objects are first counted, while first-use caches fill.</summary>
        private static readonly int WarmUp = Long ? 3 : 1;

        private readonly ITestOutputHelper _out;
        private readonly string _root = Path.Combine(Path.GetTempPath(), "hs-fast-" + Guid.NewGuid().ToString("N"));
        private readonly string _prevRoot = Paths.Root;
        private readonly string _prevUrl = Environment.GetEnvironmentVariable(PluginSettings.FeedbackUrlEnvVar);

        public DialogsFastCheck(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_root);
            Paths.Root = _root;
            FeedbackForm.SaveFolder = Path.Combine(_root, "reports");
            GuidedTour.Stop();
            FlareAI.TestKit.PoolFloor.Raise();
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable(PluginSettings.FeedbackUrlEnvVar, _prevUrl);
            FeedbackForm.SaveFolder = null;
            Paths.Root = _prevRoot;
            try { Directory.Delete(_root, true); } catch (Exception) { }
        }

        // ---- the windows ------------------------------------------------------------------------------------------

        /// <summary>One window with one piece of background work.</summary>
        private sealed class Subject
        {
            public Form Form;
            /// <summary>What the writer does to start the work. Null when opening the window starts it.</summary>
            public Action Start;
            /// <summary>The window shows the work's result.</summary>
            public Func<bool> Done;
            /// <summary>The work is under way. Null means the slow fake was reached.</summary>
            public Func<bool> Running;
            /// <summary>Work the test can't hold has ended.</summary>
            public Func<bool> Finished;
            /// <summary>The window refuses its close button while the work runs, so only the program can take it away.</summary>
            public bool RefusesClose;
            public readonly List<IDisposable> Extras = new List<IDisposable>();

            public void Drop()
            {
                Form.Dispose();
                foreach (var x in Extras) x.Dispose();
            }
        }

        /// <summary>
        /// <see cref="Gated"/> work lasts until the test lets it go. Work that is slow by itself (a pattern that runs into
        /// the engine's two second limit) can't be held, so the test waits for it.
        /// </summary>
        private sealed class Dialog
        {
            public Func<DialogsFastCheck, SlowWork, Subject> Open;
            public bool Gated = true;
        }

        private static readonly Dictionary<string, Dialog> Dialogs = new Dictionary<string, Dialog>
        {
            { "Topic metadata", new Dialog { Open = (t, slow) => t.Assist(slow) } },
            { "Ask AI", new Dialog { Open = (t, slow) => t.Conversation(slow) } },
            { "Insert", new Dialog { Open = (t, slow) => t.Insert(slow) } },
            { "Fix Grammar", new Dialog { Open = (t, slow) => t.FixGrammar(slow) } },
            { "New Topic draft", new Dialog { Open = (t, slow) => t.NewTopic(slow) } },
            { "Add Rule preview", new Dialog { Open = (t, slow) => t.AddRulePreview(slow) } },
            { "Add Rule save", new Dialog { Open = (t, slow) => t.AddRuleSave(slow) } },
            { "Add Rule slow pattern", new Dialog { Open = (t, slow) => t.AddRuleSlowPattern(), Gated = false } },
            { "Rule Decisions reading", new Dialog { Open = (t, slow) => t.RuleDecisions(slow) } },
            { "Rule Decisions slow pattern", new Dialog { Open = (t, slow) => t.RuleDecisionsSlowPattern(), Gated = false } },
            { "Test Rules tables", new Dialog { Open = (t, slow) => t.TestRules(slow) } },
            { "Test Rules with AI", new Dialog { Open = (t, slow) => t.TestRulesWithAi(slow) } },
            { "Rules", new Dialog { Open = (t, slow) => t.Rules(slow) } },
            { "Import Rules mine", new Dialog { Open = (t, slow) => t.ImportMine(slow) } },
            { "Import Rules rules file", new Dialog { Open = (t, slow) => t.ImportRulesFile(slow) } },
            { "Import Rules notes", new Dialog { Open = (t, slow) => t.ImportNotes(slow) } },
            { "Topic picker", new Dialog { Open = (t, slow) => t.Picker(slow) } },
            { "Report a Problem", new Dialog { Open = (t, slow) => t.ReportProblem(slow) } },
            { "Report False Positive", new Dialog { Open = (t, slow) => t.FalsePositive(slow) } },
            { "Error report", new Dialog { Open = (t, slow) => t.ErrorReport(slow) } },
            { "Settings test connection", new Dialog { Open = (t, slow) => t.SettingsTest(slow) } },
            { "Settings load models", new Dialog { Open = (t, slow) => t.SettingsModels(slow) } },
            { "Setup test connection", new Dialog { Open = (t, slow) => t.SetupTest(slow) } },
        };

        public static IEnumerable<object[]> Names() { return Dialogs.Keys.Select(k => new object[] { k }); }

        // ---- the two checks ---------------------------------------------------------------------------------------

        [Theory]
        [MemberData(nameof(Names))]
        public void TheWindowStaysResponsiveAndClosesSafely(string dialog)
        {
            if (!Long) _out.WriteLine("Short run. For the full-length run set HOUSESTYLE_FASTCHECK_LONG=1.");
            UiThread.Run(() => Check(Dialogs[dialog], dialog), Long ? 180000 : 60000);
        }

        private void Check(Dialog d, string name)
        {
            // The heartbeat beats on this thread, so this thread alone goes ahead of other programs' work: a busy PC
            // waiting to schedule it is not the window standing still.
            var priority = Thread.CurrentThread.Priority;
            Thread.CurrentThread.Priority = ThreadPriority.Highest;
            try
            {
                using (var faults = new Faults())
                {
                    var baseline = UiProcess.PoolBusy();
                    Measure(name, attempt => WatchAndClose(d, name, attempt, faults, baseline));
                    CloseAgainAndAgain(d, faults, baseline);
                }
            }
            finally { Thread.CurrentThread.Priority = priority; }
        }

        /// <summary>One try's longest gaps: the window's thread, and the control thread over the same time.</summary>
        private struct Gaps
        {
            public int Window, Control;
            public bool TooBusy { get { return Window > BoundMs && Control > ControlBoundMs; } }
        }

        /// <summary>Tries until one shows something. A stall fails at once, and so do three tries on a computer too busy to tell.</summary>
        private void Measure(string name, Func<int, Gaps> watch)
        {
            var busy = new List<string>();
            for (var attempt = 1; attempt <= Tries; attempt++)
            {
                var gaps = watch(attempt);
                if (!gaps.TooBusy) return;
                busy.Add("window " + gaps.Window + " ms, control " + gaps.Control + " ms");
            }
            Assert.True(false, name + ": this computer was too busy to measure, three times in a row (" + string.Join("; ", busy.ToArray()) + "; the window's bound is "
                + BoundMs + " ms and the control's is " + ControlBoundMs + " ms)");
        }

        /// <summary>Reads both heartbeats, prints them, and fails when the window stood still while the control kept beating.</summary>
        private Gaps Read(string name, int attempt, UiStall heart, ControlBeat control, long from)
        {
            var to = Stopwatch.GetTimestamp();
            var gaps = new Gaps { Window = heart.LongestGapMs(from, to), Control = control.LongestGapMs(from, to) };
            _out.WriteLine(name + "\tlongest gap " + gaps.Window + " ms\tcontrol gap " + gaps.Control + " ms\ttry " + attempt + (gaps.TooBusy ? "\ttoo busy" : ""));
            Assert.True(gaps.Window <= BoundMs || gaps.TooBusy, "the window stood still for " + gaps.Window + " ms while its work ran (the bound is " + BoundMs
                + " ms; a thread doing nothing stood still for " + gaps.Control + " ms)");
            return gaps;
        }

        private static void NoFaults(Faults faults, string when)
        {
            Assert.True(faults.Seen.Length == 0, when + " raised:\n" + string.Join("\n", faults.Seen.Distinct().Take(5).ToArray()));
        }

        private static void Close(Subject s, string which)
        {
            Assert.False(s.Done(), which + ": the work had already finished, so nothing was closed while it ran");
            s.Form.Close();
            var stayed = !s.Form.IsDisposed && s.Form.Visible;
            Assert.True(stayed == s.RefusesClose, which + (stayed ? ": the window didn't close" : ": the window closed, though it should wait for its answer"));
            s.Form.Dispose();
        }

        /// <summary>One run against the slow fake: the heartbeat first, then the window is closed with the work still under way.</summary>
        private Gaps WatchAndClose(Dialog d, string name, int attempt, Faults faults, int baseline)
        {
            var slow = new SlowWork();
            var s = d.Open(this, slow);
            Gaps gaps;
            try
            {
                using (var control = new ControlBeat())
                using (var heart = new UiStall())
                {
                    s.Form.Show();
                    var from = Stopwatch.GetTimestamp();
                    var hooked = s.Running == null;
                    if (d.Gated)
                    {
                        // Lets the fake go from a thread of its own, so it still happens when the UI thread is the one waiting.
                        new Thread(() =>
                        {
                            var deadline = DateTime.UtcNow.AddSeconds(10);
                            while (hooked && !slow.Entered && DateTime.UtcNow < deadline) Thread.Sleep(2);
                            Thread.Sleep(HoldMs + LetGoMs);
                            slow.Open();
                        }) { IsBackground = true }.Start();
                    }
                    if (s.Start != null) s.Start();
                    var running = s.Running ?? (() => slow.Entered);
                    Pump(() => running() || slow.Opened || s.Done(), "the work never started");
                    // Once the fake is reached, the work is under way: measure from there. What the click or the opening did
                    // before is not the work. Without a fake to reach, measure from the start.
                    if (slow.Entered) from = slow.EnteredAt;
                    Pump(() =>
                    {
                        Assert.False(d.Gated && s.Done() && !slow.Opened, "the work finished without waiting for the slow fake");
                        return (Stopwatch.GetTimestamp() - from) * 1000 / Stopwatch.Frequency >= HoldMs;
                    }, "the watch didn't end");
                    gaps = Read(name, attempt, heart, control, from);
                    Assert.True(!hooked || slow.Entered, "the work never reached the slow fake");
                }
                // A try that shows nothing is thrown away: the work may have ended while the computer wasn't running us.
                if (gaps.TooBusy) return gaps;
                Close(s, "the close during the slow work");
                slow.Open();
                if (s.Finished != null) Pump(s.Finished, "the work never finished");
                Quiet(slow, 0, baseline);
            }
            finally { slow.Open(); s.Drop(); }
            NoFaults(faults, "closing during the slow work");
            return gaps;
        }

        private void CloseAgainAndAgain(Dialog d, Faults faults, int baseline)
        {
            int[] early = null;
            // Work the test can't hold is closed one window after another while all of it still runs.
            var open = new List<Subject>();
            try
            {
                for (var i = 1; i <= Closes; i++)
                {
                    var slow = new SlowWork();
                    var s = d.Open(this, slow);
                    open.Add(s);
                    s.Form.Show();
                    if (s.Start != null) s.Start();
                    var running = s.Running ?? (() => slow.Entered);
                    Pump(() => running(), "close " + i + ": the work never started");
                    Close(s, "close " + i);
                    if (!d.Gated) continue;
                    slow.Open();
                    Quiet(slow, i, baseline);
                    open.Remove(s);
                    s.Drop();
                    NoFaults(faults, "close " + i + " of " + Closes);
                    if (i == WarmUp) early = UiProcess.GuiObjects();
                }
                if (!d.Gated)
                {
                    Pump(() => open.All(s => s.Finished()), "the work never finished");
                    Quiet(new SlowWork(), Closes, baseline);
                }
            }
            finally { foreach (var s in open) s.Drop(); }
            NoFaults(faults, "closing while the work ran");
            // Counted for the windows closed one at a time, after the warm-up.
            if (d.Gated)
            {
                var late = UiProcess.GuiObjects();
                // Healthy windows measured no climb. One object left behind by each close counted fails.
                var allowed = Closes - WarmUp - 1;
                _out.WriteLine("USER " + early[0] + " to " + late[0] + ", GDI " + early[1] + " to " + late[1]);
                Assert.True(late[0] - early[0] <= allowed, "USER objects climbed from " + early[0] + " to " + late[0]);
                Assert.True(late[1] - early[1] <= allowed, "GDI objects climbed from " + early[1] + " to " + late[1]);
            }
        }

        // ---- pumping ----------------------------------------------------------------------------------------------

        private static void Pump(Func<bool> done, string otherwise)
        {
            var watch = Stopwatch.StartNew();
            while (!done())
            {
                Assert.True(watch.Elapsed.TotalSeconds < 20, otherwise);
                Application.DoEvents();
                Thread.Sleep(2);
            }
        }

        /// <summary>Waits until the fake has returned and the pool is as it was, then runs what the workers posted back.</summary>
        private static void Quiet(SlowWork slow, int close, int baseline = int.MaxValue)
        {
            var watch = Stopwatch.StartNew();
            var still = 0;
            while (still < 2)
            {
                Assert.True(watch.Elapsed.TotalSeconds < 30, "close " + close + ": a worker thread didn't end");
                Application.DoEvents();
                Thread.Sleep(1);
                still = slow.AllLeft && UiProcess.PoolBusy() <= baseline ? still + 1 : 0;
            }
            Application.DoEvents();
        }

        // ---- making each window -----------------------------------------------------------------------------------

        private static IEnumerable<Control> All(Control root)
        {
            return root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(All(c)));
        }

        private static Button Button(Control f, string text) { return All(f).OfType<Button>().First(b => b.Text == text); }

        private static void Click(Control b)
        {
            typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(b, new object[] { EventArgs.Empty });
        }

        private static bool Says(Control root, string text) { return All(root).Any(c => c.Text.Contains(text)); }

        private static Control Named(Control root, string name) { return All(root).First(c => c.AccessibleName == name); }

        private static ScriptedLlmClient SlowModel(SlowWork slow, string answer)
        {
            return new ScriptedLlmClient().When(r => true, r => { slow.Hold(); return ScriptedLlmClient.Reply.Text(answer)(r); });
        }

        private static ActionRunner Runner(ILlmClient llm) { return new ActionRunner(llm, new PromptBuilder(null), 1024); }

        private const string Topic = "<html><head></head><body><h1>Transfers</h1><p>In order to move money, open the Transfers page.</p></body></html>";

        private Subject Assist(SlowWork slow)
        {
            var doc = FlareSimDocument.FromXml(Topic, Path.Combine(_root, "t.htm"));
            var f = new AssistForm(Runner(SlowModel(slow,
                "{\"description\":\"Move money.\",\"keywords\":[\"transfers\"],\"synonyms\":[],\"micro_content\":[],\"glossary\":[]}")), doc);
            return new Subject { Form = f, Done = () => Says(f, "Suggested from this") };
        }

        private Subject Conversation(SlowWork slow)
        {
            var doc = FlareSimDocument.FromXml(Topic);
            var blocks = new List<XmlNode> { doc.Document.SelectSingleNode("//p") };
            var f = new ConversationForm("Ask AI", Runner(SlowModel(slow, "{\"kind\":\"answer\",\"answer\":\"It is fine.\",\"changes\":[],\"note\":\"\"}")), doc, blocks, "Is this clear?");
            return new Subject { Form = f, Done = () => Says(f, "Reply 1: It is fine.") };
        }

        private Subject Insert(SlowWork slow)
        {
            var doc = FlareSimDocument.FromXml(Topic);
            var f = new InsertForm("Draft", Runner(SlowModel(slow, "{\"revised\":\"<p>Select Send.</p>\",\"note\":\"\"}")),
                                   doc, doc.Document.SelectSingleNode("//p"), "Say how to send it.");
            return new Subject { Form = f, Done = () => Says(f, "Check the new text, then select Insert.") };
        }

        private Subject FixGrammar(SlowWork slow)
        {
            var doc = FlareSimDocument.FromXml("<html><body><p>You can recieve a balance.</p></body></html>");
            var runner = Runner(SlowModel(slow, "{\"changes\":[{\"run_id\":\"r1\",\"text\":\"You can receive a balance.\"}],\"needs_restructure\":false,\"note\":\"\"}"));
            var blocks = new List<XmlNode> { doc.Document.SelectSingleNode("//p") };
            var f = new ResultForm("Fix Grammar", runner, doc, ActionKind.Rewrite, runner.PresetInstruction(RewritePresets.FixGrammar), blocks)
                { CorrectsOnly = true, FixSettings = new PluginSettings { FixLearning = "off" } };
            return new Subject { Form = f, Done = () => All(f).OfType<Button>().Any(b => b.Text == "Ignore") };
        }

        private Subject NewTopic(SlowWork slow)
        {
            var content = Path.Combine(_root, "Content");
            Directory.CreateDirectory(content);
            var runner = Runner(SlowModel(slow, "{\"title\":\"Alerts\",\"blocks\":[{\"type\":\"p\",\"text\":\"Turn on alerts.\",\"items\":[],\"rows\":[],\"sources\":[1]}],\"note\":\"\"}"));
            var f = new NewTopicForm(runner, content, "", "anthropic", n => n) { ConfirmClose = () => true };
            return new Subject
            {
                Form = f,
                Start = () =>
                {
                    Named(f, "Paste your notes or a transcript").Text = "Turn on alerts.";
                    Button(f, "Draft").PerformClick();
                },
                Done = () => All(f).OfType<Button>().Any(b => b.Text == "Create Topic" && b.Enabled)
            };
        }

        private static AddRuleForm AddRule(RuleDraft draft, Func<RuleDraft, Func<bool>, RulePreviewResult> preview)
        {
            return new AddRuleForm("Add Rule", "Add Rule", null, draft, new[] { draft.Form }, false, new string[0], preview, d => true);
        }

        private static Func<bool> PreviewShown(Form f)
        {
            var empty = new RulePreviewResult().Text;
            return () => Named(f, "Preview").Text == empty;
        }

        private Subject AddRulePreview(SlowWork slow)
        {
            var f = AddRule(new RuleDraft { Words = "utilize", Use = "use" }, (d, stop) => { slow.Hold(); return new RulePreviewResult(); });
            return new Subject { Form = f, Done = PreviewShown(f) };
        }

        private Subject AddRuleSave(SlowWork slow)
        {
            var saving = false;
            // Saving a changed pattern tries it on the project first. The look as the window opens is quick.
            var f = AddRule(new RuleDraft { Form = RuleForms.Pattern, Pattern = "utili[sz]e" },
                            (d, stop) => { if (Volatile.Read(ref saving)) slow.Hold(); return new RulePreviewResult(); });
            var shown = PreviewShown(f);
            return new Subject
            {
                Form = f,
                Start = () =>
                {
                    Pump(shown, "the first preview didn't finish");
                    Volatile.Write(ref saving, true);
                    Click(Button(f, "Add Rule"));
                },
                Done = () => f.DialogResult == DialogResult.OK
            };
        }

        private static int _patterns;

        /// <summary>A pattern that backtracks until the engine stops it, new each time so no earlier answer is remembered.</summary>
        private static string SlowPattern() { return "(a+)+c" + Interlocked.Increment(ref _patterns) + "$"; }

        private Subject AddRuleSlowPattern()
        {
            var pattern = SlowPattern();
            var f = AddRule(new RuleDraft { Form = RuleForms.Pattern, Pattern = pattern }, (d, stop) => new RulePreviewResult());
            return new Subject
            {
                Form = f,
                Running = () => Named(f, "Preview").Text == "Looking for issues…",
                Done = () => Named(f, "Preview").Text == RuleDraft.SlowPattern,
                Finished = () => RuleDraft.IsChecked(pattern)
            };
        }

        private static void Write(string root, string rel, string text)
        {
            var p = Path.Combine(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p, text);
        }

        private string Guide(string owners = null)
        {
            var root = Path.Combine(_root, "guide");
            Write(root, "G.flprj", "<CatapultProject />");
            Write(root, @"Content\Resources\StyleGuide\Words.htm",
                  "<html><body><h1>Words</h1><table><tr><th>Avoid</th><th>Use</th><th>Example</th></tr><tr><td>frobnicate</td><td>adjust</td><td>We frobnicate it.</td></tr></table></body></html>");
            if (owners != null) Write(root, @"FlareAI\owners.txt", owners);
            return root;
        }

        private StyleEngine Engine()
        {
            var guide = Guide();
            return new StyleEngine(new[] { guide }, guide);
        }

        private static TuneGuideForm Tune(Team team, IStyleService style)
        {
            return new TuneGuideForm(team, style, null, p => null, d => null);
        }

        private Subject RuleDecisions(SlowWork slow)
        {
            var f = Tune(null, new SlowStyle { OnRules = slow.Hold });
            return new Subject { Form = f, Done = () => Says(f, " from ") && Says(f, "Source: ") };
        }

        private Subject RuleDecisionsSlowPattern()
        {
            var feedback = Path.Combine(_root, "feedback-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(feedback);
            var team = Team.Load(Guide("lead@example.com"), feedback, "lead@example.com");
            var pattern = SlowPattern();
            string problem;
            var sent = GuideRequests.Send(team, new GuideRequest
            {
                Id = "r" + Guid.NewGuid().ToString("N"), Writer = "pat@example.com", Created = DateTime.UtcNow, Kind = RequestKinds.AddRule, Reason = "We need it.",
                Candidate = new RuleCandidate { Form = RuleForms.Pattern, Avoid = pattern, Title = "A slow one" }
            }, out problem);
            Assert.True(sent, problem);
            var f = Tune(team, new SlowStyle());
            var detail = new Func<string>(() => Named(f, "Details for the selected item").Text);
            return new Subject
            {
                Form = f,
                Running = () => detail().Contains("Checking the rule…"),
                Done = () => detail().Length > 0 && !detail().Contains("Checking the rule…"),
                Finished = () => RuleDraft.IsChecked(pattern)
            };
        }

        private Subject TestRules(SlowWork slow)
        {
            var f = new GuideReportForm(new SlowStyle { OnValidate = slow.Hold }, () => null, null);
            return new Subject { Form = f, Done = () => Says(f, "Rule tables pass.") };
        }

        private Subject TestRulesWithAi(SlowWork slow)
        {
            var runner = Runner(SlowModel(slow, "{\"findings\":[]}"));
            var f = new GuideReportForm(new SlowStyle(), () => runner, null);
            return new Subject
            {
                Form = f,
                Start = () =>
                {
                    Pump(() => All(f).OfType<Button>().Any(b => b.Text == "Test Prose Rules with AI…" && b.Enabled), "the tables weren't tested");
                    using (UiProcess.AnswerOk()) Click(Button(f, "Test Prose Rules with AI…"));
                },
                Done = () => Says(f, "AI applies ")
            };
        }

        private Subject Rules(SlowWork slow)
        {
            var f = new StyleRulesForm(null, Engine(), null, null, p => { if (!slow.Opened) slow.Hold(); return false; });
            return new Subject { Form = f, Done = () => All(f).OfType<ListView>().Single().Items.Count > 0 };
        }

        /// <summary>A guide that is slow to read: the engine's own lock, which every read of the guide takes, is held.</summary>
        private static void SlowGuide(SlowWork slow, StyleEngine engine)
        {
            var gate = typeof(StyleEngine).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(engine);
            slow.HoldLock(gate);
        }

        private Subject Import(SlowWork slow, Action<BuildGuideForm, StyleEngine, string> start, string done, Func<ActionRunner> runner = null)
        {
            var project = Path.Combine(_root, "docs");
            Write(project, "D.flprj", "<CatapultProject />");
            Write(project, @"Content\a.htm", "<html><body><h1>Sign in</h1><p>Select the Sign-in button. Select the sign in button.</p></body></html>");
            var topic = Path.Combine(project, @"Content\a.htm");
            var engine = Engine();
            var f = new BuildGuideForm(null, engine, topic, runner ?? (() => null), p => null);
            return new Subject { Form = f, Start = () => start(f, engine, topic), Done = () => Says(f, done) };
        }

        /// <summary>What Add notes or an old guide does once its own window has closed with these sources.</summary>
        private static void Load(BuildGuideForm f, NoteSource source)
        {
            var extract = (Action<List<NoteSource>>)Delegate.CreateDelegate(typeof(Action<List<NoteSource>>), f,
                typeof(BuildGuideForm).GetMethod("ExtractFrom", BindingFlags.NonPublic | BindingFlags.Instance));
            typeof(BuildGuideForm).GetMethod("LoadRulesFiles", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(f, new object[] { new List<NoteSource> { source }, extract });
        }

        private Subject ImportMine(SlowWork slow)
        {
            var before = 0;
            var s = Import(slow, (f, engine, topic) =>
            {
                SlowGuide(slow, engine);
                before = UiProcess.PoolBusy();
                Click(Button(f, "Mine this project"));
            }, "topics and snippets read");
            s.Running = () => UiProcess.PoolBusy() > before;
            return s;
        }

        private Subject ImportRulesFile(SlowWork slow)
        {
            var before = 0;
            var s = Import(slow, (f, engine, topic) =>
            {
                SlowGuide(slow, engine);
                before = UiProcess.PoolBusy();
                Load(f, new NoteSource { Name = "rules.md", Text = "| Avoid | Use |\n| --- | --- |\n| utilize | use |\n" });
            }, "loaded from your file");
            s.Running = () => UiProcess.PoolBusy() > before;
            return s;
        }

        private Subject ImportNotes(SlowWork slow)
        {
            var runner = Runner(SlowModel(slow, "{\"rules\":[]}"));
            return Import(slow, (f, engine, topic) => Load(f, new NoteSource { Name = "notes.txt", Text = "We write sign in as two words." }),
                          "found in your notes", () => runner);
        }

        private Subject Picker(SlowWork slow)
        {
            var project = Path.Combine(_root, "picker");
            Write(project, "D.flprj", "<CatapultProject />");
            Write(project, @"Content\a.htm", "<html><body><h1>A</h1></body></html>");
            var f = new TopicPickerForm(new ProjectFolder(project), "Merge Topics", "Compare");
            var picker = All(f).OfType<TopicPicker>().Single();
            picker.ReadEnded = slow.Hold;
            return new Subject { Form = f, Done = () => picker.Ready };
        }

        private Subject Feedback(SlowWork slow, FeedbackForm f, Action fill)
        {
            var server = new MockFeedbackServer();
            server.Respond = q => { slow.Hold(); return null; };
            var s = new Subject
            {
                Form = f,
                Start = () =>
                {
                    Environment.SetEnvironmentVariable(PluginSettings.FeedbackUrlEnvVar, server.BaseUrl);
                    fill();
                    Click(Button(f, "Send"));
                },
                Done = () => f.Result != null && f.Result.Ok,
                RefusesClose = true   // FeedbackForm keeps the window until the service answers
            };
            s.Extras.Add(server);
            s.Extras.Add(UiProcess.AnswerOk());   // the thanks a sent report gets
            return s;
        }

        private ReportContext Context()
        {
            return new ReportContext { ClientId = "0f8fad5b-d9cb-469f-a165-70867728950e", PluginVersion = "0.9.1", FlareVersion = "MadCap Flare 22.1", Os = "Windows 11", Settings = new PluginSettings() };
        }

        private static void Type(Form f, string text) { All(f).OfType<TextBox>().First(t => !t.ReadOnly).Text = text; }

        private Subject ReportProblem(SlowWork slow)
        {
            var f = new ReportProblemForm(Context());
            return Feedback(slow, f, () => Type(f, "It stopped."));
        }

        private Subject FalsePositive(SlowWork slow)
        {
            var f = new FalsePositiveForm("google:quotation-marks/2", "Put periods inside quotation marks", "feeding.", "Care and feeding.", Context());
            return Feedback(slow, f, () => All(f).OfType<RadioButton>().First().Checked = true);
        }

        private Subject ErrorReport(SlowWork slow)
        {
            var f = new ErrorReportForm("House Style couldn't lint the project.", new InvalidOperationException("The list was changed."), Context());
            return Feedback(slow, f, () => Type(f, "Linting."));
        }

        /// <summary>A gateway on this computer, saved as the writer's settings. It is slow to answer requests of one method.</summary>
        private MockFeedbackServer Gateway(SlowWork slow, string slowMethod)
        {
            var server = new MockFeedbackServer();
            server.Respond = q =>
            {
                if (q.Method == slowMethod) slow.Hold();
                return MockFeedbackServer.Answer(200, q.Method == "GET"
                    ? "{\"data\":[{\"id\":\"openai/gpt-5.2\"}]}"
                    : "{\"id\":\"c\",\"object\":\"chat.completion\",\"model\":\"openai/gpt-5.2\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"OK\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":1,\"completion_tokens\":1,\"total_tokens\":2}}");
            };
            var settings = new PluginSettings();
            settings.SelectProvider(Providers.Gateway);
            settings.BaseUrl = server.BaseUrl;
            settings.SetApiKey("sk-test-not-a-real-key");
            settings.Save();
            return server;
        }

        private Subject SettingsTest(SlowWork slow)
        {
            var server = Gateway(slow, "POST");
            var f = new SettingsForm();
            var s = new Subject
            {
                Form = f,
                Start = () => Click(Button(f, "Test connection")),
                Done = () => All(f).OfType<Label>().Any(l => l.Text.StartsWith("✓ ", StringComparison.Ordinal))
            };
            s.Extras.Add(server);
            return s;
        }

        private Subject SettingsModels(SlowWork slow)
        {
            var server = Gateway(slow, "GET");
            var f = new SettingsForm();
            var s = new Subject { Form = f, Done = () => Says(f, "available to this key") };
            s.Extras.Add(server);
            return s;
        }

        private Subject SetupTest(SlowWork slow)
        {
            var server = Gateway(slow, "POST");
            var f = new SetupForm();
            var s = new Subject
            {
                Form = f,
                Start = () => Click(Button(f, "Test connection")),
                Done = () => All(f).OfType<Label>().Any(l => l.Text.StartsWith("✓ ", StringComparison.Ordinal))
            };
            s.Extras.Add(server);
            return s;
        }

        /// <summary>A style guide whose reads can be made slow. It has one prose rule to test with the AI.</summary>
        private sealed class SlowStyle : IStyleService
        {
            public Action OnRules, OnValidate;

            public IList<GuideRule> Rules(string project) { if (OnRules != null) OnRules(); return new List<GuideRule>(); }
            public GuideReport Validate(string project) { if (OnValidate != null) OnValidate(); return new GuideReport(); }
            public IList<GuideExample> Examples(string project)
            {
                return new List<GuideExample> { new GuideExample { Id = "team:1", Layer = "team", Text = "Use plain words.", Bad = "We utilize it.", Good = "We use it." } };
            }

            public IList<LintHit> Lint(IList<string> texts, IList<int> headings, string project) { return new List<LintHit>(); }
            public IList<LintHit> Lint(IList<LintLine> lines, string project) { return new List<LintHit>(); }
            public string Guide(string project) { return ""; }
            public string[] GuideFor(string project, GuideScope scope) { return new[] { "", "", "" }; }
            public IList<string> RuleIdsFor(string project, GuideScope scope) { return new List<string>(); }
            public bool IsOff(string project, string ruleId) { return false; }
        }

        // ---- the check checks itself -------------------------------------------------------------------------------

        [Fact]
        public void TheHeartbeatShowsWorkDoneOnTheUiThread()
        {
            UiThread.Run(() =>
            {
                var error = Assert.ThrowsAny<Exception>(() => Measure("self test", attempt => Stand(attempt, false)));
                Assert.Contains("the window stood still for", error.Message);
            });
        }

        [Fact]
        public void AComputerTooBusyToMeasureFails()
        {
            UiThread.Run(() =>
            {
                var tries = 0;
                var error = Assert.ThrowsAny<Exception>(() => Measure("self test", attempt => { tries++; return Stand(attempt, true); }));
                Assert.Contains("too busy to measure, three times in a row", error.Message);
                Assert.Equal(Tries, tries);
            });
        }

        /// <summary>A try in which this thread stands still, and the control thread too when <paramref name="starved"/>.</summary>
        private Gaps Stand(int attempt, bool starved)
        {
            using (var control = new ControlBeat())
            using (var heart = new UiStall())
            {
                var from = Stopwatch.GetTimestamp();
                if (starved) control.Sleep(HoldMs);
                Thread.Sleep(HoldMs);
                Application.DoEvents();
                return Read("self test", attempt, heart, control, from);
            }
        }

        [Fact]
        public void FaultsOnOtherThreadsAndInPostedCallbacksAreSeen()
        {
            UiThread.Run(() =>
            {
                using (var faults = new Faults())
                using (var form = new Form())
                {
                    var handle = form.Handle;
                    form.BeginInvoke((Action)(() => { throw new InvalidOperationException("posted"); }));
                    var thread = new Thread(() => { throw new InvalidOperationException("thread"); });
                    thread.Start();
                    thread.Join();
                    ThreadPool.QueueUserWorkItem(_ => { throw new InvalidOperationException("pool"); });
                    Pump(() => faults.Seen.Length >= 3, "seen only: " + string.Join(" | ", faults.Seen));
                    // Caught, but lost: the product's own code threw it.
                    try { ActionRunner.VerifyCalls(new GuideExample[] { null }); } catch (NullReferenceException) { }
                    Assert.Contains(faults.Seen, x => x.StartsWith("thrown in ", StringComparison.Ordinal) && x.Contains("VerifyCalls"));
                    foreach (var what in new[] { "posted", "thread", "pool" }) Assert.Contains(faults.Seen, x => x.EndsWith(what, StringComparison.Ordinal));
                }
            });
        }
    }
}

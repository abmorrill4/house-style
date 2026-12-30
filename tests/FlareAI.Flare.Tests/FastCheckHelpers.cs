using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace FlareAI.Flare.Tests
{
    /// <summary>
    /// Asks the window to answer while its work is held. A thread of its own posts messages to the window's thread and
    /// waits for each to run, while the gate stays shut. A window that works in the background answers at once. A
    /// window that works on its own thread can't answer until the gate opens, however long the wait, so after <see cref="HangMs"/> the gate is opened for it. So the outcome is
    /// decided by what happens first, and <see cref="HangMs"/> is a hang check, not a speed limit: only a failing case
    /// waits it out.
    /// </summary>
    internal sealed class Probe
    {
        public const int HangMs = 10000;
        private const int Trips = 3;
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);
        private readonly ManualResetEvent _over = new ManualResetEvent(false);
        private volatile bool _answered;
        private volatile bool _endedFirst;

        /// <summary>The window ran every posted message.</summary>
        public bool Answered { get { return _answered; } }
        /// <summary>The work had already ended when the first message ran.</summary>
        public bool EndedFirst { get { return _endedFirst; } }
        public bool Over { get { return _over.WaitOne(0); } }

        /// <summary>Called on the window's thread once the action that starts the work has returned.</summary>
        public void Started() { _ready.Set(); }

        /// <param name="form">The window.</param>
        /// <param name="reached">The work is at the gate. Null when the gate can't say, and <see cref="Started"/> has to.</param>
        /// <param name="ended">Whether the work has ended, asked on the window's thread while the gate is shut.</param>
        /// <param name="open">Opens the gate, when the window could not answer.</param>
        public Probe(Form form, Func<bool> reached, Func<bool> ended, Action open, int hangMs = HangMs)
        {
            new Thread(() =>
            {
                try
                {
                    var clock = Stopwatch.StartNew();
                    while (!_ready.WaitOne(2) && !(reached != null && reached() && form.IsHandleCreated))
                        if (clock.ElapsedMilliseconds > hangMs) return;
                    for (var i = 0; i < Trips; i++)
                    {
                        var ran = new ManualResetEvent(false);
                        var first = i == 0;
                        form.BeginInvoke((Action)(() =>
                        {
                            if (first) _endedFirst = ended();
                            ran.Set();
                        }));
                        if (!ran.WaitOne(hangMs)) return;
                    }
                    _answered = true;
                }
                // The window went away under the probe, so it did not answer.
                catch (InvalidOperationException) { }
                finally
                {
                    // A window that answered keeps its work held, to be closed with it under way. One that didn't may
                    // be waiting at the gate, so it is let through.
                    if (!_answered) open();
                    _over.Set();
                }
            }) { IsBackground = true, Name = "probe" }.Start();
        }
    }

    /// <summary>A slow model reply, file read or preview that lasts until the test lets it go.</summary>
    internal sealed class SlowWork
    {
        private readonly ManualResetEvent _open = new ManualResetEvent(false);
        private int _entered, _left;
        private volatile bool _opened, _gaveUp;

        public bool Entered { get { return Thread.VolatileRead(ref _entered) > 0; } }
        public bool AllLeft { get { return Thread.VolatileRead(ref _left) == Thread.VolatileRead(ref _entered); } }
        public bool Opened { get { return _opened; } }
        /// <summary>Nothing opened the gate, and the wait at it ended by itself.</summary>
        public bool GaveUp { get { return _gaveUp; } }
        /// <summary>Longer than <see cref="Probe"/> ever takes to open the gate.</summary>
        private const int StuckMs = 3 * Probe.HangMs;

        /// <summary>Called by the fake. Waits for <see cref="Open"/>, and fails if nothing opens it.</summary>
        public void Hold()
        {
            Interlocked.Increment(ref _entered);
            var opened = _open.WaitOne(StuckMs);
            Interlocked.Increment(ref _left);
            if (!opened) throw new TimeoutException("The slow fake was never let go. Is its caller waiting on the thread that lets it go?");
        }

        public void Open()
        {
            _opened = true;
            _open.Set();
        }

        /// <summary>Takes <paramref name="gate"/>, a lock in the product, on a thread of its own and keeps it until <see cref="Open"/>.</summary>
        public Thread HoldLock(object gate)
        {
            var taken = new ManualResetEvent(false);
            var thread = new Thread(() =>
            {
                lock (gate)
                {
                    taken.Set();
                    _gaveUp = !_open.WaitOne(StuckMs);
                }
            }) { IsBackground = true, Name = "slow read" };
            thread.Start();
            if (!taken.WaitOne(5000)) throw new TimeoutException("The test couldn't take the lock.");
            return thread;
        }
    }

    /// <summary>
    /// Everything that goes wrong on any thread while it is on. <see cref="UiThread.Run"/> sees only what reaches the UI
    /// thread (issue 632), so this records:
    /// <list type="bullet">
    /// <item>every exception a window's handler or posted callback lets escape (Application.ThreadException);</item>
    /// <item>every exception that escapes another thread (AppDomain.UnhandledException);</item>
    /// <item>every exception thrown with House Style code on the stack, even one that is caught later
    /// (FirstChanceException). A BackgroundWorker catches what its work throws and hands it to a completion handler, and
    /// a closed window's handler returns before it looks, so "caught" can mean "lost". The few that the product catches
    /// on purpose are named in <see cref="OnPurpose"/>; a new one fails the check until someone decides about it.</item>
    /// </list>
    /// Touching a control from the wrong thread throws while it is on, as it does under a debugger (issue 295).
    /// </summary>
    internal sealed class Faults : IDisposable
    {
        /// <summary>Exception type, a frame of the method that catches it, and why it is fine.</summary>
        private static readonly string[][] OnPurpose =
        {
            // The window closed before its background check came back: AddRuleForm.Back catches this.
            new[] { "InvalidOperationException", "AddRuleForm.Back" },
            // The window closed while the topic list was being read: the read is stopped with this, and caught.
            new[] { "OperationCanceledException", "TopicPicker" },
            // The same as the first, for Rule Decisions: the look at a requested rule's pattern posts back and catches it.
            new[] { "InvalidOperationException", ".<ShowDetail>b__" },
            // How a pattern that runs too long is found: the engine stops it, and the writer is told it is too slow.
            new[] { "RegexMatchTimeoutException", "RuleDraft.Probe" }
        };

        private readonly List<string> _seen = new List<string>();
        private readonly bool _crossThread = Control.CheckForIllegalCrossThreadCalls;
        [ThreadStatic] private static bool _busy;

        public Faults()
        {
            Control.CheckForIllegalCrossThreadCalls = true;
            AppDomain.CurrentDomain.FirstChanceException += FirstChance;
            AppDomain.CurrentDomain.UnhandledException += Unhandled;
            Application.ThreadException += OnUi;   // replaces UiThread's handler for this thread, which is new for each test
        }

        public string[] Seen { get { lock (_seen) return _seen.ToArray(); } }

        private void Add(string what) { lock (_seen) _seen.Add(what); }

        private void OnUi(object sender, ThreadExceptionEventArgs e) { Add("escaped a window's handler: " + Describe(e.Exception)); }

        private void Unhandled(object sender, UnhandledExceptionEventArgs e) { Add("escaped a thread: " + Describe(e.ExceptionObject as Exception)); }

        private void FirstChance(object sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                var frames = (new StackTrace(false).GetFrames() ?? new StackFrame[0])
                    .Select(f => f.GetMethod()).Where(m => m != null && m.DeclaringType != null && IsProduct(m.DeclaringType)).ToList();
                if (frames.Count == 0) return;
                var type = e.Exception.GetType().Name;
                var names = frames.Select(m => m.DeclaringType.FullName.Replace('+', '.') + "." + m.Name).ToList();
                if (OnPurpose.Any(a => a[0] == type && names.Any(n => n.Contains(a[1])))) return;
                Add("thrown in " + string.Join(" < ", names.Take(4).ToArray()) + ": " + Describe(e.Exception));
            }
            finally { _busy = false; }
        }

        private static bool IsProduct(Type t)
        {
            var assembly = t.Assembly.GetName().Name;
            return assembly == "FlareAI.Core" || assembly == "FlareAI.Flare";
        }

        private static string Describe(Exception e) { return e == null ? "(not an Exception)" : e.GetType().Name + ": " + e.Message; }

        public void Dispose()
        {
            AppDomain.CurrentDomain.FirstChanceException -= FirstChance;
            AppDomain.CurrentDomain.UnhandledException -= Unhandled;
            Application.ThreadException -= OnUi;
            Control.CheckForIllegalCrossThreadCalls = _crossThread;
        }
    }

    internal static class UiProcess
    {
        [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int count);
        [DllImport("user32.dll")] private static extern bool EnumThreadWindows(int thread, EnumWindow each, IntPtr state);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);
        [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr window);
        [DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();
        private delegate bool EnumWindow(IntPtr window, IntPtr state);

        /// <summary>Thread pool threads doing something now. BackgroundWorker and ThreadPool work both run there.</summary>
        public static int PoolBusy()
        {
            int max, free, io;
            ThreadPool.GetMaxThreads(out max, out io);
            ThreadPool.GetAvailableThreads(out free, out io);
            return max - free;
        }

        /// <summary>The process's USER and GDI objects, after finalizers have let theirs go.</summary>
        public static int[] GuiObjects()
        {
            for (var i = 0; i < 2; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Application.DoEvents();
            }
            var me = Process.GetCurrentProcess().Handle;
            return new[] { GetGuiResources(me, 1 /* GR_USEROBJECTS */), GetGuiResources(me, 0 /* GR_GDIOBJECTS */) };
        }

        /// <summary>Selects OK in the next message box on this thread. Its own message loop runs the timer.</summary>
        public static IDisposable AnswerOk()
        {
            var timer = new System.Windows.Forms.Timer { Interval = 30 };
            timer.Tick += (s, e) => EnumThreadWindows(GetCurrentThreadId(), (window, state) =>
            {
                var name = new System.Text.StringBuilder(32);
                GetClassName(window, name, name.Capacity);
                if (name.ToString() != "#32770") return true;
                // The first button is OK. Its id differs: a box with only OK gives it Cancel's, so Esc closes it.
                var ok = FindWindowEx(window, IntPtr.Zero, "Button", null);
                if (ok != IntPtr.Zero) SendMessage(window, 0x111 /* WM_COMMAND */, (IntPtr)GetDlgCtrlID(ok), ok);
                return true;
            }, IntPtr.Zero);
            timer.Start();
            return timer;
        }
    }
}

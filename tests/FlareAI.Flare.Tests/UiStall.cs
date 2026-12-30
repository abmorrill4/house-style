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
    /// A heartbeat on the UI thread. While the thread is free, a Windows Forms timer ticks every 15 ms or so. Work done on
    /// the thread stops the ticks, so the longest time without one says how long the window stood still.
    /// </summary>
    internal sealed class UiStall : IDisposable
    {
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 10 };
        private readonly List<long> _ticks = new List<long>();

        public UiStall()
        {
            _timer.Tick += (s, e) => { lock (_ticks) _ticks.Add(Stopwatch.GetTimestamp()); };
            _timer.Start();
        }

        /// <summary>The longest time without a tick between two moments (Stopwatch timestamps), in milliseconds.</summary>
        public int LongestGapMs(long from, long to)
        {
            long last = from, longest = 0;
            long[] ticks;
            lock (_ticks) ticks = _ticks.ToArray();
            foreach (var t in ticks.Where(t => t > from && t < to).Concat(new[] { to }))
            {
                longest = Math.Max(longest, t - last);
                last = t;
            }
            return (int)(longest * 1000 / Stopwatch.Frequency);
        }

        public void Dispose() { _timer.Dispose(); }
    }

    /// <summary>
    /// The same heartbeat on a second UI thread that does nothing else, at the watched thread's priority. When it stops
    /// too, the computer was not running these threads, and a gap on the watched thread says nothing about the window.
    /// </summary>
    internal sealed class ControlBeat : IDisposable
    {
        private readonly ManualResetEvent _beating = new ManualResetEvent(false);
        private readonly Thread _thread;
        private UiStall _heart;
        private Exception _error;
        private volatile bool _stop;
        private int _sleepMs;

        public ControlBeat()
        {
            _thread = new Thread(() =>
            {
                try
                {
                    UiThread.Run(() =>
                    {
                        Thread.CurrentThread.Priority = ThreadPriority.Highest;
                        using (_heart = new UiStall())
                        using (var watch = new System.Windows.Forms.Timer { Interval = 10 })
                        {
                            watch.Tick += (s, e) =>
                            {
                                _beating.Set();
                                var sleep = Interlocked.Exchange(ref _sleepMs, 0);
                                if (sleep > 0) Thread.Sleep(sleep);
                                if (_stop) Application.ExitThread();
                            };
                            watch.Start();
                            Application.Run();
                        }
                    });
                }
                catch (Exception ex) { _error = ex; _beating.Set(); }
            }) { IsBackground = true };
            _thread.Start();
            if (!_beating.WaitOne(30000) || _error != null) throw new InvalidOperationException("The control heartbeat didn't start.", _error);
        }

        /// <summary>Makes the control thread stand still once, as a starved computer would.</summary>
        public void Sleep(int ms) { Interlocked.Exchange(ref _sleepMs, ms); }

        public int LongestGapMs(long from, long to) { return _heart.LongestGapMs(from, to); }

        public void Dispose()
        {
            _stop = true;
            if (!_thread.Join(30000)) throw new TimeoutException("The control heartbeat didn't stop.");
        }
    }

    /// <summary>A slow model reply, file read or preview that lasts until the test lets it go.</summary>
    internal sealed class SlowWork
    {
        private readonly ManualResetEvent _open = new ManualResetEvent(false);
        private int _entered, _left;
        private long _enteredAt, _openedAt;

        public bool Entered { get { return Thread.VolatileRead(ref _entered) > 0; } }
        public bool AllLeft { get { return Thread.VolatileRead(ref _left) == Thread.VolatileRead(ref _entered); } }
        public long EnteredAt { get { return Interlocked.Read(ref _enteredAt); } }
        public long OpenedAt { get { return Interlocked.Read(ref _openedAt); } }
        public bool Opened { get { return OpenedAt != 0; } }

        /// <summary>Called by the fake. Waits for <see cref="Open"/>, and fails if nothing opens it.</summary>
        public void Hold()
        {
            Interlocked.CompareExchange(ref _enteredAt, Stopwatch.GetTimestamp(), 0);
            Interlocked.Increment(ref _entered);
            var opened = _open.WaitOne(15000);
            Interlocked.Increment(ref _left);
            if (!opened) throw new TimeoutException("The slow fake was never let go. Is its caller waiting on the thread that lets it go?");
        }

        public void Open()
        {
            Interlocked.CompareExchange(ref _openedAt, Stopwatch.GetTimestamp(), 0);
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
                    _open.WaitOne(15000);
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

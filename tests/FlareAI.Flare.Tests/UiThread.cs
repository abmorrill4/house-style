using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace FlareAI.Flare.Tests
{
    /// <summary>The one way a UI test gets an STA thread.</summary>
    internal static class UiThread
    {
        // A Windows desktop has one keyboard focus, and the test shards run side by side: on the desktop the person
        // works on, a window one test shows takes the focus from another test's control, and from the person. So each
        // test process puts its windows on a desktop of its own, which is never shown.
        private static readonly Lazy<IntPtr> Desktop = new Lazy<IntPtr>(() =>
        {
            var desktop = CreateDesktop("hs-tests-" + Process.GetCurrentProcess().Id, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000 /* GENERIC_ALL */, IntPtr.Zero);
            if (desktop == IntPtr.Zero) throw new Win32Exception();
            return desktop;
        });

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();
        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr reserved, int model);
        [DllImport("imm32.dll")]
        private static extern bool ImmDisableIME(int thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr devmode, int flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetThreadDesktop(IntPtr desktop);

        /// <summary>
        /// Runs <paramref name="body"/> on a new STA thread set up for UI, and waits for it. Every UI test goes through here:
        /// anything thrown while setting the thread up, in the body, or in a window's event handler fails the test. The
        /// test host runs with legacyUnhandledExceptionPolicy, so an exception that escapes a thread ends that thread
        /// without a word and the test would pass, which is why nothing may run outside the try.
        /// </summary>
        /// <param name="stuck">Says more about a thread that didn't finish in time.</param>
        /// <param name="hangs">Asked every half second. True ends the wait before the time is up.</param>
        public static void Run(Action body, int timeoutMs = 180000, Func<Thread, string> stuck = null, Func<bool> hangs = null)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                Exception raised = null;
                try
                {
                    Enter();
                    // A handler's exception would otherwise show Windows Forms' dialog on a desktop nobody sees.
                    Application.ThreadException += (s, e) => { if (raised == null) raised = e.Exception; };
                    body();
                }
                catch (Exception ex) { error = ex; }
                if (raised != null) error = raised;   // the handler's came first; what the body threw after it follows from it
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            var waited = Stopwatch.StartNew(); var ended = false;
            while (!(ended = thread.Join((int)Math.Max(0, Math.Min(500, timeoutMs - waited.ElapsedMilliseconds)))))
                if (waited.ElapsedMilliseconds >= timeoutMs || hangs != null && hangs()) break;
            if (!ended)
                throw new TimeoutException("The UI test didn't finish in " + waited.ElapsedMilliseconds / 1000 + " s." + (stuck == null ? "" : " " + stuck(thread)));
            if (error != null) throw new Exception(error.Message, error);
        }

        /// <summary>
        /// Moves the thread to the tests' own desktop (before its first window), turns on visual styles as Flare has them,
        /// and gives the thread a Windows Forms context that stays. Windows Forms installs one itself with the first control,
        /// and takes it away again when a message loop ends, Application.DoEvents included. After that a BackgroundWorker
        /// finishes on a pool thread and touches the dialog from there, which is what hung
        /// Setup_FeedbackStatus_ChecksAWritableAndAnUnwritableFolder on the hosted runner (#295). In Flare the UI thread
        /// keeps its context, so this is how the dialogs really run.
        /// </summary>
        private static void Enter()
        {
            ImmDisableIME(-1);   // a desktop of its own has no input method service, and each first window waited for one
            // Windows won't move a thread that owns a window. COM gives the process's first STA thread a hidden one as the
            // thread starts, so COM is left for the move and joined again after it.
            var desktop = Desktop.Value;
            CoUninitialize();
            var moved = SetThreadDesktop(desktop);
            var error = Marshal.GetLastWin32Error();
            CoInitializeEx(IntPtr.Zero, 2 /* COINIT_APARTMENTTHREADED */);
            if (!moved) throw new Win32Exception(error);
            Application.EnableVisualStyles();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);   // for this thread
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }
    }
}

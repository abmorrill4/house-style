using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace FlareAI.Flare.Tests
{
    /// <summary>What every UI test's STA thread does first.</summary>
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

        [DllImport("imm32.dll")]
        private static extern bool ImmDisableIME(int thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr devmode, int flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetThreadDesktop(IntPtr desktop);

        /// <summary>
        /// Moves the thread to the tests' own desktop (before its first window), and gives it a Windows Forms context that
        /// stays. Windows Forms installs one itself with the first control, and takes it away again when a message loop
        /// ends, Application.DoEvents included. After that a BackgroundWorker finishes on a pool thread and touches the
        /// dialog from there, which is what hung Setup_FeedbackStatus_ChecksAWritableAndAnUnwritableFolder on the hosted
        /// runner (#295). In Flare the UI thread keeps its context, so this is how the dialogs really run.
        /// </summary>
        public static void Enter()
        {
            ImmDisableIME(-1);   // a desktop of its own has no input method service, and each first window waited for one
            if (!SetThreadDesktop(Desktop.Value)) throw new Win32Exception();
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }
    }
}

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FlareAI.TestKit
{
    /// <summary>
    /// What a speed check measures: the CPU time the calling thread spends in the work, not elapsed time, so a busy
    /// machine that pauses the thread doesn't count against it (#396, #425). Work that slows down with its input
    /// (quadratic, or a pattern that backtracks) burns the time itself and still misses the limit.
    /// </summary>
    public static class CpuTime
    {
        public static TimeSpan Of(Action work)
        {
            var before = Now();
            work();
            return Now() - before;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

        // Kernel plus user time the thread has run, in Windows' 100 ns units (the same as a tick).
        private static TimeSpan Now()
        {
            long creation, exit, kernel, user;
            if (!GetThreadTimes(GetCurrentThread(), out creation, out exit, out kernel, out user)) throw new Win32Exception();
            return TimeSpan.FromTicks(kernel + user);
        }
    }
}

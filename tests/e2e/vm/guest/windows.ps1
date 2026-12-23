# The titles of Flare's visible windows.
$ErrorActionPreference = "Stop"
Add-Type -TypeDefinition @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class HsWindows {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public static List<string> Titles(int[] pids) {
    var found = new List<string>();
    EnumWindows((h, l) => { uint pid; GetWindowThreadProcessId(h, out pid); if (!IsWindowVisible(h) || Array.IndexOf(pids, (int)pid) < 0) return true;
      var t = new StringBuilder(512); GetWindowText(h, t, 512); if (t.Length > 0) found.Add(t.ToString()); return true; }, IntPtr.Zero);
    return found;
  }
}
"@
[HsWindows]::Titles([int[]]@(Get-Process Flare -ErrorAction SilentlyContinue | ForEach-Object Id))

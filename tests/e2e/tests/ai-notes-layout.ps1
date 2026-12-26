# The Notes for the style guide window shows all of its instructions at its default size (#552). The window is a plain Windows Forms
# window the test hook doesn't list, so the test reads it through Windows: the instructions, wrapped at their own width, fit their height.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices;
public static class NotesWindow {
  delegate bool Each(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, Each e, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, StringBuilder l);
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int DrawText(IntPtr dc, string s, int n, ref RECT r, uint format);
  static string Text(IntPtr h) { var s = new StringBuilder(2000); SendMessage(h, 0x000D, (IntPtr)s.Capacity, s); return s.ToString(); }
  public static IntPtr Child(IntPtr window, string start) { var found = IntPtr.Zero; EnumChildWindows(window, (c, l) => { if (found == IntPtr.Zero && Text(c).StartsWith(start)) found = c; return true; }, IntPtr.Zero); return found; }
  // { the height the text needs wrapped at the control's width (8 px padding each side), the height the control has }
  public static int[] Heights(IntPtr h) {
    RECT c; GetClientRect(h, out c);
    var dc = GetDC(h); var old = SelectObject(dc, SendMessage(h, 0x31, IntPtr.Zero, IntPtr.Zero));
    var r = new RECT { Right = c.Right - 16 };
    DrawText(dc, Text(h), -1, ref r, 0x410 | 0x800);
    SelectObject(dc, old); ReleaseDC(h, dc);
    return new[] { r.Bottom + 8, c.Bottom };
  }
}
"@
Send-E2E open (Join-Path $run.Project "Content\billpay\faq.htm") | Out-Null
Send-E2E command "build" -NoWait | Out-Null
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Import Rules*" } } 60 "the Import Rules window" | Out-Null
Send-E2E dialogClick "Add notes or an old guide" -Extra @{ title = "Import Rules" } -NoWait
$window = Wait-Until { $h = [NotesWindow]::FindWindow([NullString]::Value, "House Style $([char]0x2014) Notes for the style guide"); if ($h -ne [IntPtr]::Zero) { $h } } 30 "the notes window"
if ($window -isnot [IntPtr]) { $window = [NotesWindow]::FindWindow([NullString]::Value, "House Style $([char]0x2014) Notes for the style guide") }
Start-Sleep -Seconds 1
Save-E2EScreenshot "ai-notes-layout"
$label = [NotesWindow]::Child($window, "Paste or dictate")
Assert-E2E ($label -ne [IntPtr]::Zero) "the instructions are on the window"
$h = [NotesWindow]::Heights($label)
Assert-E2E ($h[1] -ge $h[0]) "the instructions show in full (need $($h[0]) px, have $($h[1]) px)"
Write-Host "instructions need $($h[0]) px, have $($h[1]) px"
[NotesWindow]::PostMessage([NotesWindow]::Child($window, "Cancel"), 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null

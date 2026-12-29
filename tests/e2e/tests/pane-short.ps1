# A short House Style Issues pane (#523): at pane heights of about 500, 360 and 250 the list still shows three issue
# rows, also with the details pulled up tall; in a pane too short for the buttons and filters they move under More
# Options, where Lint Again and Close can be reached from the keyboard and Esc goes back; keyboard focus follows while the
# docked pane is resized; and at full height they are back under the list. Flare keeps the docked pane's size from
# paneSize, so the whole window is resized.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
function Bounds([string]$kind, [string]$arg) { (Send-E2E bounds $arg -Extra @{ kind = $kind }).value }
# The window calls are Windows' own: ShowWindow 9 restores and 3 maximizes. GetGUIThreadInfo names the focused control.
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class PaneShortWin {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Info { public int Size, Flags; public IntPtr Active, Focus, Capture, Menu, Move, Caret; public Rect CaretRect; }
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int ht, bool repaint);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref Info info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    static IntPtr Focus(IntPtr main) { uint pid; var info = new Info(); info.Size = Marshal.SizeOf(typeof(Info)); GetGUIThreadInfo(GetWindowThreadProcessId(main, out pid), ref info); return info.Focus; }
    public static string FocusText(IntPtr main) { var s = new StringBuilder(200); GetWindowText(Focus(main), s, 200); return s.ToString(); }
    public static Rect FocusRect(IntPtr main) { Rect r; GetWindowRect(Focus(main), out r); return r; }
}
"@
$flare = @(Get-Process Flare | Where-Object { $_.MainWindowTitle -like "* - MadCap Flare*" })[0].MainWindowHandle
function Size-Window([int]$height) { [void][PaneShortWin]::ShowWindow($flare, 9); [void][PaneShortWin]::MoveWindow($flare, 0, 0, 1100, $height, $true); Start-Sleep -Seconds 2 }
function Maximize { [void][PaneShortWin]::ShowWindow($flare, 3); Start-Sleep -Seconds 2 }
function Shows([string]$button) { try { [void](Bounds "button" $button); $true } catch { $false } }
function PaneSize { (Get-E2EState).pane.size }
# The window height that leaves the pane about $target pixels tall.
function Size-Pane([int]$target) {
    $h = 800
    Size-Window $h
    foreach ($try in 1..3) {
        $off = $target - (PaneSize).height
        if ([Math]::Abs($off) -le 8) { break }
        $h += $off; Size-Window $h
    }
    $s = PaneSize
    Write-Host "   window 1100x$h, pane $($s.width)x$($s.height) (wanted $target)"
    $s
}
function Assert-Rows([string]$what) {
    $list = Bounds "box" "Issues"
    $row = Bounds "row" ""
    $fit = [Math]::Floor($list.height / $row.height)
    Write-Host "   $what`: list $($list.height) px, rows $($row.height) px, $fit rows fit"
    Assert-E2E ($list.height -ge 3 * $row.height) "$what`: the list has room for three issue rows (list $($list.height) px, rows $($row.height))"
    Assert-E2E ($row.y -ge $list.y -and ($row.y + $row.height) -le ($list.y + $list.height)) "$what`: a whole issue row is inside the list"
}
# Tabs from the list until the focus is on the button, forwards to the buttons under the list. More Options is above the
# list, so Shift+Tab goes back to it.
function Focus-Button([string]$name, [string]$key = "{TAB}") {
    [void][PaneShortWin]::SetForegroundWindow($flare)
    Assert-E2E ((Send-E2E paneFocus).value.focused) "the list took the focus"
    $seen = @()
    foreach ($i in 1..60) {
        [System.Windows.Forms.SendKeys]::SendWait($key); Start-Sleep -Milliseconds 100
        $on = [PaneShortWin]::FocusText($flare)
        $seen += $on
        if ($on -eq $name) { Write-Host "   $key from the list to $name`: $($seen -join ' > ')"; return }
    }
    Assert-E2E $false "$key from the list reaches $name (went: $($seen -join ' > '))"
}
Add-Type -AssemblyName System.Windows.Forms

$faq = Join-Path $run.Project "Content\billpay\faq.htm"
$extra = (1..6 | ForEach-Object { "        <p>Item $_, e.g. a payee, can be utilized in order to pay. Please click here.</p>" }) -join "`r`n"
[IO.File]::WriteAllText($faq, [IO.File]::ReadAllText($faq).Replace("</body>", "$extra`r`n    </body>"), (New-Object Text.UTF8Encoding $true))
Send-E2E open $faq | Out-Null

foreach ($scope in "Lint Topic", "Lint Project") {
    Maximize
    Invoke-Ribbon $scope
    $rows = @((Wait-PaneDone 600).pane.panel.rows)
    Assert-E2E ($rows.Count -gt 5) "$scope found several issues"
    $tall = PaneSize
    Write-Host "   $scope, maximized: pane $($tall.width)x$($tall.height)"
    Save-E2EScreenshot "pane-short-$($scope -replace ' ')-tall"
    foreach ($target in 500, 360, 250) {
        Maximize
        $size = Size-Pane $target
        Assert-E2E ([Math]::Abs($size.height - $target) -le 30) "$scope`: the pane can be made about $target px tall (got $($size.height))"
        Send-E2E paneDrawer -Extra @{ height = 0 } | Out-Null
        Assert-Rows "$scope at $($size.height)"
        Send-E2E paneDrawer -Extra @{ height = 600 } | Out-Null
        Start-Sleep -Milliseconds 500
        Assert-Rows "$scope at $($size.height), details pulled up"
        Save-E2EScreenshot "pane-short-$($scope -replace ' ')-$target"
    }
}

# Keyboard focus stays on a bottom button in a tall pane. In a short pane, where the button is under More Options, the
# focus is on More Options, and it goes back to the button when the pane is tall again.
foreach ($name in "Lint Again", "Close") {
    Maximize
    Focus-Button $name
    foreach ($target in 500, 250, 360) {
        $size = Size-Pane $target
        $want = if (Shows "More Options") { "More Options" } else { $name }
        Assert-E2E ([PaneShortWin]::FocusText($flare) -eq $want) "focus is on $want at pane height $($size.height) (is on '$([PaneShortWin]::FocusText($flare))')"
    }
    Maximize
    Assert-E2E ([PaneShortWin]::FocusText($flare) -eq $name) "focus is back on $name at full height (is on '$([PaneShortWin]::FocusText($flare))')"
}

# At 250 the buttons are under More Options: open it, tab to each, and go back with Esc.
Maximize
$size = Size-Pane 250
Assert-E2E (-not (Shows "Lint Again")) "Lint Again is not drawn over or under the list at pane height $($size.height)"
Focus-Button "More Options" "+{TAB}"
[System.Windows.Forms.SendKeys]::SendWait(" "); Start-Sleep -Seconds 1
Assert-E2E (Shows "Back to Issues") "More Options opens"
Save-E2EScreenshot "pane-short-250-more-options"
foreach ($name in "Close", "Lint Again") {
    $seen = @([PaneShortWin]::FocusText($flare))
    foreach ($i in 1..40) {
        if ($seen[-1] -eq $name) { break }
        [System.Windows.Forms.SendKeys]::SendWait("{TAB}"); Start-Sleep -Milliseconds 100
        $seen += [PaneShortWin]::FocusText($flare)
    }
    Write-Host "   Tab to $name under More Options: $($seen -join ' > ')"
    Assert-E2E ([PaneShortWin]::FocusText($flare) -eq $name) "Tab reaches $name under More Options"
    $r = [PaneShortWin]::FocusRect($flare)
    $pane = Bounds "pane" ""
    Assert-E2E ($r.Top -ge $pane.y -and $r.Bottom -le ($pane.y + $pane.height)) "$name is scrolled into view ($($r.Top) to $($r.Bottom), pane $($pane.y) to $($pane.y + $pane.height))"
}
[System.Windows.Forms.SendKeys]::SendWait("{ESC}"); Start-Sleep -Seconds 1
Assert-E2E (Shows "More Options") "Esc closes More Options"
Assert-Rows "after More Options"

Maximize
Assert-E2E (-not (Shows "More Options")) "a tall pane has no More Options"
$list = Bounds "box" "Issues"
foreach ($name in "Lint Again", "Close") {
    $b = Bounds "button" $name
    Assert-E2E ($b.y -ge ($list.y + $list.height)) "$name is back under the list in a tall pane"
}
Save-E2EScreenshot "pane-short-tall"

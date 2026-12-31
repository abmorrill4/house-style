# A short House Style Issues pane (#523): at pane heights of about 500, 360 and 250 the list still shows three issue
# rows, also with the details pulled up tall; keyboard focus stays on Lint Again and Close while the docked pane is resized;
# at 250, Tab goes from the list to the buttons that stay at the bottom, and Shift+Tab back to the list and up through the
# filters, which scroll into view, to the first tab before it leaves the pane. Flare keeps the
# docked pane's size from paneSize, so the whole window is resized.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force -Fresh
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
# What the focused control is called: its text, or for a drop-down or a text box the name a screen reader says. For the list
# a screen reader says the selected row, so the list is known by where it is.
function FocusName {
    $r = [PaneShortWin]::FocusRect($flare); $list = Bounds "box" "Issues"
    # The hook gives the inside of the list's border, a few pixels in.
    if ([Math]::Abs($r.Top - $list.y) -le 3 -and [Math]::Abs($r.Bottom - $list.y - $list.height) -le 3) { return "[Issues]" }
    $text = [PaneShortWin]::FocusText($flare)
    if ($text) { return $text }
    "[" + [System.Windows.Automation.AutomationElement]::FocusedElement.Current.Name + "]"
}
function In-Pane {
    $r = [PaneShortWin]::FocusRect($flare); $pane = Bounds "pane" ""
    $r.Left -ge $pane.x -and $r.Right -le ($pane.x + $pane.width) -and $r.Bottom -gt $pane.y -and $r.Top -lt ($pane.y + $pane.height)   # the reason text is taller than a short pane
}
# Presses a key from where the focus is until it is on the control named $until or has left the pane, and returns the names it went to.
function Tab-Until([string]$key, [string]$until) {
    $seen = @()
    foreach ($i in 1..60) {
        [System.Windows.Forms.SendKeys]::SendWait($key); Start-Sleep -Milliseconds 150
        if (-not (In-Pane)) { $seen += "(left the pane)"; break }
        $on = FocusName
        $seen += $on
        if ($on -like $until) { break }
    }
    Write-Host "   $key`: $($seen -join ' > ')"
    $seen
}
function Focus-List {
    [void][PaneShortWin]::SetForegroundWindow($flare)
    Assert-E2E ((Send-E2E paneFocus).value.focused) "the list took the focus"
}
function Focus-Button([string]$name) {
    Focus-List
    $seen = @(Tab-Until "{TAB}" $name)
    Assert-E2E ($seen[-1] -eq $name) "Tab from the list reaches $name (went: $($seen -join ' > '))"
}
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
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

# Keyboard focus stays on the bottom strip's buttons while the pane goes from tall to short and back.
foreach ($name in "Lint Again", "Close") {
    Maximize
    Focus-Button $name
    foreach ($target in 500, 250, 360) {
        $size = Size-Pane $target
        Assert-E2E ([PaneShortWin]::FocusText($flare) -eq $name) "focus stays on $name at pane height $($size.height) (is on '$([PaneShortWin]::FocusText($flare))')"
    }
    Maximize
    Assert-E2E ([PaneShortWin]::FocusText($flare) -eq $name) "focus stays on $name back at full height (is on '$([PaneShortWin]::FocusText($flare))')"
}

# At 250: Tab from the list reaches every button that stays at the bottom, each inside the pane. Shift+Tab goes back through
# them to the list and then up through the filters to the first tab, in that order, without leaving the pane before it.
Maximize
$size = Size-Pane 250
Focus-List
$down = @(Tab-Until "{TAB}" "Close")
foreach ($name in "Change All*", "Review One by One", "Export Issues*", "Lint Again", "Close") { Assert-E2E (@($down -like $name).Count -gt 0) "Tab from the list reaches $name (went: $($down -join ' > '))" }
$back = @(Tab-Until "+{TAB}" '`[Issues`]')
Assert-E2E ($back[-1] -eq "[Issues]") "Shift+Tab goes back to the list (went: $($back -join ' > '))"
$up = @(Tab-Until "+{TAB}" "Project (*")
$want = "[Level]", "By rule", "?", "Fix All*", "Project (*"
$at = -1
foreach ($name in $want) {
    $next = -1
    for ($k = $at + 1; $k -lt $up.Count; $k++) { if ($up[$k] -like $name.Replace("[", '`[').Replace("]", '`]').Replace("?", '`?')) { $next = $k; break } }
    Assert-E2E ($next -ge 0) "Shift+Tab from the list goes up to $name next (went: $($up -join ' > '))"
    $at = $next
}
Save-E2EScreenshot "pane-short-250-shift-tab-to-top"
$list = Bounds "box" "Issues"
[void][PaneShortWin]::SetCursorPos($list.x + 40, $list.y - 10)
[PaneShortWin]::mouse_event(0x800, 0, 0, 2400, [IntPtr]::Zero)
Start-Sleep -Seconds 1
Save-E2EScreenshot "pane-short-250-wheel-top"
[PaneShortWin]::mouse_event(0x800, 0, 0, -2400, [IntPtr]::Zero)
Start-Sleep -Seconds 1
Save-E2EScreenshot "pane-short-250-wheel-bottom"
# The pointer was over the Level drop-down: the wheel scrolls the pane and doesn't change the filter.
Assert-E2E ((Get-E2EState).pane.panel.filter.level -eq "All Levels") "the wheel over the pane leaves the filter alone (is $((Get-E2EState).pane.panel.filter.level))"
Assert-E2E ((Bounds "box" "Issues").y -lt $list.y) "the wheel over the filters scrolls the pane"

Maximize
$list = Bounds "box" "Issues"
foreach ($name in "Lint Again", "Close") {
    $b = Bounds "button" $name
    Assert-E2E ($b.y -ge ($list.y + $list.height)) "$name is back under the list in a tall pane"
}
Save-E2EScreenshot "pane-short-tall"

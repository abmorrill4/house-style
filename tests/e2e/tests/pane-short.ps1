# A short House Style Issues pane (#523): with Flare's window made shorter, the list still shows rows, and Lint Again is
# back under the list once the window is maximized again. Flare 22 keeps the docked pane's size from paneSize, so the
# whole window is resized.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
function Bounds([string]$kind, [string]$arg) { (Send-E2E bounds $arg -Extra @{ kind = $kind }).value }
# The window calls are Windows' own: ShowWindow 9 restores and 3 maximizes.
Add-Type -Name PaneShortWin -Namespace "" -MemberDefinition @"
[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int cmd);
[DllImport("user32.dll")] public static extern bool MoveWindow(System.IntPtr h, int x, int y, int w, int ht, bool repaint);
"@
function Get-FlareHandle { @(Get-Process Flare | Where-Object { $_.MainWindowTitle -like "* - MadCap Flare*" })[0].MainWindowHandle }

Send-E2E open (Join-Path $run.Project "Content\billpay\faq.htm") | Out-Null
Invoke-Ribbon "Lint Topic"
$rows = @((Wait-PaneDone).pane.panel.rows)
Assert-E2E ($rows.Count -gt 2) "Lint Topic found several issues in faq.htm"
$tall = (Get-E2EState).pane.size

# Shrink the window until the pane is about as short as the one in the report.
[void][PaneShortWin]::ShowWindow((Get-FlareHandle), 9)
foreach ($height in 640, 560, 500, 450) {
    [void][PaneShortWin]::MoveWindow((Get-FlareHandle), 0, 0, 1100, $height, $true)
    Start-Sleep -Seconds 2
    $size = (Get-E2EState).pane.size
    Write-Host "   window 1100x$height, pane $($size.width)x$($size.height)"
    Save-E2EScreenshot "pane-short-$height"
    $list = Bounds "box" "Issues"
    $row = Bounds "row" ""
    Assert-E2E ($list.height -ge 3 * $row.height) "at window height $height the list is $($list.height) px, with rows of $($row.height)"
    Assert-E2E ($row.y -ge $list.y -and ($row.y + $row.height) -le ($list.y + $list.height)) "at window height $height a whole issue row is inside the list"
    if ($size.height -le 260) { break }
}
Assert-E2E ($size.height -lt $tall.height) "the pane got shorter with the window ($($tall.height) to $($size.height))"

[void][PaneShortWin]::ShowWindow((Get-FlareHandle), 3)
Start-Sleep -Seconds 2
$list = Bounds "box" "Issues"
$again = Bounds "button" "Lint Again"
Assert-E2E ($again.y -ge ($list.y + $list.height)) "Lint Again is back under the list in a tall pane"
Save-E2EScreenshot "pane-short-tall"

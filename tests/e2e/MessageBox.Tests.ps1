# Pester 3. Answering a message box of Windows' own, shown by another thread of this process.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "MessageBox.ps1")
Add-E2EWin

# The harness's Wait-Until without its pause, so a box is found as soon as Windows has made its window.
function Wait-Until([scriptblock]$Test, [int]$Seconds = 60, [string]$What = "condition") {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $Seconds) { $r = & $Test; if ($r) { return $r } }
    throw "Timed out after ${Seconds}s waiting for $What"
}

function Show-Box([string]$Action, [string]$Buttons = "OK") {
    $title = "House Style $([char]0x2014) $Action"
    $space = [runspacefactory]::CreateRunspace()
    $space.ApartmentState = "STA"
    $space.Open()
    $shell = [powershell]::Create()
    $shell.Runspace = $space
    [void]$shell.AddScript('param($title, $buttons) Add-Type -AssemblyName System.Windows.Forms; "$([System.Windows.Forms.MessageBox]::Show("The rule was added.", $title, $buttons))"').
        AddArgument($title).AddArgument($Buttons)
    @{ Title = $title; Shell = $shell; Space = $space; Shown = $shell.BeginInvoke() }
}

# What the box answered, or "still open". One left open is closed here, or its thread would keep PowerShell from ending.
function Read-Box($Box) {
    $said = if ($Box.Shown.AsyncWaitHandle.WaitOne(3000)) { "$($Box.Shell.EndInvoke($Box.Shown))" } else { "still open" }
    $left = [Diagnostics.Stopwatch]::StartNew()
    while (-not $Box.Shown.AsyncWaitHandle.WaitOne(50) -and $left.Elapsed.TotalSeconds -lt 10) {
        $h = [E2EWin]::FindWindow("#32770", $Box.Title)
        foreach ($id in 2, 7) { [void][E2EWin]::PostMessage($h, 0x0111, [IntPtr]$id, [IntPtr]::Zero) }
    }
    if ($Box.Shown.IsCompleted) { $Box.Shell.Dispose(); $Box.Space.Dispose() }
    $said
}

Describe "Confirm-MessageBox" {
    It "closes a box found the moment it opens, every time" {
        $open = @()
        foreach ($i in 1..40) {
            $box = Show-Box "Rule $i"
            Confirm-MessageBox "Rule $i" "OK"
            $said = Read-Box $box
            if ($said -ne "OK") { $open += "$i`: $said" }
        }
        ($open -join "; ") | Should Be ""
    }
    # A box caught with only some of its buttons is too rare to meet here: the helper's order for that is by reasoning.
    It "presses OK and not Cancel in a box that has both, every time" {
        $wrong = @()
        foreach ($i in 1..40) {
            $box = Show-Box "New Topic $i" "OKCancel"
            Confirm-MessageBox "New Topic $i" "OK"
            $said = Read-Box $box
            if ($said -ne "OK") { $wrong += "$i`: $said" }
        }
        ($wrong -join "; ") | Should Be ""
    }
    It "presses the button it was asked to" {
        $box = Show-Box "Delete Rule" "OKCancel"
        Confirm-MessageBox "Delete Rule" "Cancel"
        Read-Box $box | Should Be "Cancel"
        $box = Show-Box "Share" "YesNo"
        Confirm-MessageBox "Share" "Yes"
        Read-Box $box | Should Be "Yes"
    }
    It "fails and says so when the button never closes the box" {
        $box = Show-Box "Remove Rule"
        { Confirm-MessageBox "Remove Rule" "Yes" -Seconds 2 } | Should Throw "waiting for the Remove Rule message box to close on Yes"
        Read-Box $box | Should Be "still open"
    }
}

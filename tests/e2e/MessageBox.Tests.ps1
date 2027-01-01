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
    $space = [runspacefactory]::CreateRunspace()
    $space.ApartmentState = "STA"
    $space.Open()
    $shell = [powershell]::Create()
    $shell.Runspace = $space
    [void]$shell.AddScript('param($title, $buttons) Add-Type -AssemblyName System.Windows.Forms; "$([System.Windows.Forms.MessageBox]::Show("The rule was added.", $title, $buttons))"').
        AddArgument("House Style $([char]0x2014) $Action").AddArgument($Buttons)
    @{ Shell = $shell; Space = $space; Shown = $shell.BeginInvoke() }
}

# What the box answered, or "still open".
function Read-Box($Box) {
    try {
        if (-not $Box.Shown.AsyncWaitHandle.WaitOne(10000)) { return "still open" }
        "$($Box.Shell.EndInvoke($Box.Shown))"
    }
    finally { if ($Box.Shown.IsCompleted) { $Box.Shell.Dispose(); $Box.Space.Dispose() } }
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
    It "presses the button it was asked to" {
        $box = Show-Box "Delete Rule" "OKCancel"
        Confirm-MessageBox "Delete Rule" "Cancel"
        Read-Box $box | Should Be "Cancel"
        $box = Show-Box "Share" "YesNo"
        Confirm-MessageBox "Share" "Yes"
        Read-Box $box | Should Be "Yes"
    }
}

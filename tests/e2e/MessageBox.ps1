# Windows' own message boxes (dot-sourced by FlareE2E.psm1, which has Wait-Until).

function Add-E2EWin {
    if (-not ("E2EWin" -as [type])) {
        Add-Type -Name E2EWin -Namespace "" -MemberDefinition @"
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(string cls, string title);
[DllImport("user32.dll")] public static extern System.IntPtr GetDlgItem(System.IntPtr h, int id);
[DllImport("user32.dll")] public static extern bool IsWindow(System.IntPtr h);
[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr h, uint msg, System.IntPtr w, System.IntPtr l);
"@
    }
}

<# Whether House Style's message box for an action is showing: the condition to wait on before answering or reading it. #>
function Test-MessageBox([Parameter(Mandatory)][string]$Action) {
    Add-E2EWin
    [E2EWin]::FindWindow("#32770", "House Style $([char]0x2014) $Action") -ne [IntPtr]::Zero
}

<# Answers a message box House Style shows (title "House Style - <Action>", with an em dash) by its button. Message boxes
   are Windows' own dialogs, which the hook can't reach, and owned ones don't expose their buttons to UI Automation, so the
   box gets the button's command directly (OK and Yes are 1 and 6, Cancel and No are 2 and 7). #>
function Confirm-MessageBox([Parameter(Mandatory)][string]$Action, [string]$Button = "OK", [int]$Seconds = 15) {
    Add-E2EWin
    $id = @{ OK = 1; Cancel = 2; Yes = 6; No = 7 }[$Button]
    if (-not $id) { throw "Unknown message box button $Button" }
    $title = "House Style $([char]0x2014) $Action"
    $h = Wait-Until { $w = [E2EWin]::FindWindow("#32770", $title); if ($w -ne [IntPtr]::Zero) { $w } } $Seconds "the $Action message box"
    # A box is found as soon as its window is there, which can be before its buttons are, and a press that comes too early is
    # lost. So press until the box is gone.
    Wait-Until {
        if (-not [E2EWin]::IsWindow($h)) { return $true }
        # In a box whose only button is OK, Windows gives that button the Cancel command. Windows makes OK before Cancel, so
        # Cancel is looked up first: a box that is still being made never passes for one with OK alone.
        $cancel = [E2EWin]::GetDlgItem($h, 2) -ne [IntPtr]::Zero
        $press = if ([E2EWin]::GetDlgItem($h, $id) -ne [IntPtr]::Zero) { $id } elseif ($cancel -and $Button -eq "OK") { 2 } else { 0 }
        if ($press) { [void][E2EWin]::PostMessage($h, 0x0111, [IntPtr]$press, [IntPtr]::Zero) }   # WM_COMMAND
    } $Seconds "the $Action message box to close on $Button" | Out-Null
}

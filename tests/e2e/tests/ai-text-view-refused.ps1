# A topic open as text (#524): every command that changes the topic says to use the XML Editor before it calls the AI, and
# what was typed and not saved is still there. Lint Topic and a question still work on the typed text. Covers the Text Editor
# view and the Internal Text Editor. Nothing is saved.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force -Fresh -Recording (Join-Path $PSScriptRoot "ai-text-view-refused.recording")
$topic = Join-Path $run.Project "Content\billpay\troubleshoot.htm"
$disk = @(Get-Content -Path $topic)
$h1 = 0; while ($disk[$h1] -notmatch "</h1>") { $h1++ }
Send-E2E open $topic | Out-Null
Wait-Until { $e = (Get-E2EState).editor; $e -and $e.path -eq $topic } 30 "the topic to be open" | Out-Null
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Name E2EBox -Namespace "" -MemberDefinition @"
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(string cls, string title);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint GetDlgItemText(System.IntPtr h, int id, System.Text.StringBuilder text, int max);
"@

# The message box a command shows, checked and closed.
function Assert-Refused([string]$Title, [string]$Message) {
    $full = "House Style $([char]0x2014) $Title"
    $h = Wait-Until { $w = [E2EBox]::FindWindow("#32770", $full); if ($w -ne [IntPtr]::Zero) { $w } } 20 "$Title to say why it can't run"
    $text = New-Object System.Text.StringBuilder 600
    [void][E2EBox]::GetDlgItemText($h, 0xFFFF, $text, 600)
    Assert-E2E ("$text" -eq $Message) "$Title is refused: $text"
    Confirm-MessageBox $Title "OK"
    Wait-Until { [E2EBox]::FindWindow("#32770", $full) -eq [IntPtr]::Zero } 10 "the message to close" | Out-Null
}
function Start-Ask([string]$Choice) {
    Invoke-Ribbon "Ask AI"
    Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Ask AI*" } } 30 "the Ask AI window" | Out-Null
    Send-E2E dialogClick $Choice -Extra @{ title = "Ask AI" } | Out-Null
    Send-E2E dialogType "Add one short sentence about receipts." -Extra @{ title = "Ask AI"; name = "Instruction" } | Out-Null
    Send-E2E dialogClick "Run" -Extra @{ title = "Ask AI" } | Out-Null
}
function Show-View([string]$Name) {
    $w = Get-FlareWindow
    Wait-Until { $w.FindFirstDescendant($w.ConditionFactory.ByName($Name)) } 20 "the $Name tab under the topic" | Out-Null
    $w.FindFirstDescendant($w.ConditionFactory.ByName($Name)).Click()
    Start-Sleep -Seconds 2
}
function Type-AfterHeading([string]$Text) {
    # A writer's click into the text: choosing the tab leaves the keyboard focus where it was.
    $r = (Get-FlareWindow).FindFirstDescendant((Get-FlareWindow).ConditionFactory.ByName("XML Editor")).BoundingRectangle
    [FlaUI.Core.Input.Mouse]::Click([System.Drawing.Point]::new($r.X + 300, $r.Y - 400))
    Start-Sleep -Seconds 1
    [System.Windows.Forms.SendKeys]::SendWait("^{HOME}{DOWN $h1}{END}$Text")
    Start-Sleep -Seconds 2
}
function Body { (Send-E2E bodyXml).value.xml }

$xml = "Switch to the XML Editor to change this."
# A caret in the text, as a writer has: Ask AI offers Insert at the cursor only with one and nothing selected.
Show-View "XML Editor"   # Flare remembers the view last used
$r = (Get-FlareWindow).FindFirstDescendant((Get-FlareWindow).ConditionFactory.ByName("XML Editor")).BoundingRectangle
[FlaUI.Core.Input.Mouse]::Click([System.Drawing.Point]::new($r.X + 300, $r.Y - 400))
Start-Sleep -Seconds 1
Show-View "Text Editor"   # Flare remembers the view, so the test goes back to XML Editor below
try {
    # The case that lost the writer's typing: insert at the cursor.
    Type-AfterHeading "<p>Keep the ZEBRAONE receipt.</p>"
    Start-Ask "Insert at the cursor"
    Assert-Refused "Ask AI" $xml
    Show-View "XML Editor"
    Assert-E2E ((Body) -match "ZEBRAONE") "what was typed is still there after Insert at the cursor"
    Assert-E2E ((Body) -notmatch "MadCap:change") "nothing was written"
    Show-View "Text Editor"
    Type-AfterHeading "<p>Always utilize the ZEBRATWO slip.</p>"

    Invoke-Ribbon "Rewrite"
    Assert-Refused "Rewrite" $xml
    foreach ($item in "Simplify", "Shorten") {
        Invoke-RibbonMenu -Button "Rewrite" -Item $item
        Assert-Refused $item $xml
    }
    foreach ($choice in "Make a change", "Have a conversation") {   # Insert at the cursor ran above
        Start-Ask $choice
        Assert-Refused "Ask AI" $xml
    }
    Invoke-Ribbon "Topic Metadata"
    Assert-Refused "Topic Metadata" $xml
    Invoke-Ribbon "Write an Introduction"
    Assert-Refused "Write an Introduction" $xml
    Save-E2EScreenshot "ai-text-view-refused-1"

    # Reading still works, on what was typed.
    Invoke-Ribbon "Lint Topic"
    Wait-PaneDone 300 | Out-Null
    Save-E2EScreenshot "ai-text-view-refused-2-lint"
    Assert-E2E (@((Get-E2EState).pane.panel.rows | Where-Object { $_.excerpt -eq "utilize" }).Count -eq 1) "Lint Topic lists the word typed in the Text Editor"
    Send-E2E click "Close" | Out-Null
    Invoke-Ribbon "Ask AI"
    Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Ask AI*" } } 30 "the Ask AI window" | Out-Null
    Send-E2E dialogClick "Ask a question" -Extra @{ title = "Ask AI" } | Out-Null
    Send-E2E dialogType "Copy out, exactly, the sentence that has the word ZEBRATWO in it." -Extra @{ title = "Ask AI"; name = "Instruction" } | Out-Null
    Send-E2E dialogClick "Run" -Extra @{ title = "Ask AI" } | Out-Null
    $answer = Wait-Until { $d = (Get-E2EState).dialogs | Where-Object { $_.title -like "*Answer*" }; if ($d -and ($d | ConvertTo-Json -Depth 8) -match "utilize the ZEBRATWO slip") { $d } } 180 "an answer about the typed sentence"
    Save-E2EScreenshot "ai-text-view-refused-3-answer"
    Send-E2E dialogClick "Close" -Extra @{ title = "Answer" } | Out-Null

    Show-View "XML Editor"
    $after = Body
    Assert-E2E ($after -match "ZEBRAONE" -and $after -match "ZEBRATWO") "everything typed is still there"
    Assert-E2E ($after -notmatch "MadCap:change") "nothing was written"
    Assert-E2E ((@(Get-Content -Path $topic) -join "`n") -ceq ($disk -join "`n")) "troubleshoot.htm on disk is unchanged"
}
finally { Show-View "XML Editor" }

# The Internal Text Editor, on a topic the XML Editor doesn't have open.
$other = Join-Path $run.Project "Content\billpay\faq.htm"
$saved = @(Get-Content -Path $other)
function Find-Named([string]$Name, $Type) {
    $w = Get-FlareWindow
    $cond = $w.ConditionFactory.ByName($Name)
    if ($Type) { $cond = $cond.And($w.ConditionFactory.ByControlType($Type)) }
    Wait-Until {
        $hit = $w.FindFirstDescendant($cond)
        # A menu is a popup window of Flare's, outside its main window.
        if (-not $hit) { $desktop = $w.Automation.GetDesktop(); foreach ($top in $desktop.FindAllChildren($w.ConditionFactory.ByProcessId($w.Properties.ProcessId.Value))) { if (-not $hit) { $hit = $top.FindFirstDescendant($cond) } } }
        $hit
    } 20 "$Name"
}
$tree = [FlaUI.Core.Definitions.ControlType]::TreeItem
(Find-Named "billpay" $tree).Patterns.ExpandCollapse.Pattern.Expand()
(Find-Named "faq.htm" $tree).RightClick()
(Find-Named "Open with").Click()
(Find-Named "Internal Text Editor").Click()
Start-Sleep -Seconds 3
$internal = "Close the file in the Internal Text Editor and open it in the XML Editor to change this."
Invoke-Ribbon "Rewrite"
Assert-Refused "Rewrite" $internal
Invoke-Ribbon "Write an Introduction"
Assert-Refused "Write an Introduction" $internal
Invoke-Ribbon "Topic Metadata"
Assert-Refused "Topic Metadata" $internal
Start-Ask "Make a change"
Assert-Refused "Ask AI" $internal
Save-E2EScreenshot "ai-text-view-refused-4-internal"
Assert-E2E ((@(Get-Content -Path $other) -join "`n") -ceq ($saved -join "`n")) "faq.htm on disk is unchanged"

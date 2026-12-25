# A topic open in Flare's Internal Text Editor (#524): Lint Project lists what was typed there, Go To and Change are
# refused without opening a second copy of the file in the XML Editor, and half-typed XML makes Lint Project say it used
# the saved file. Nothing is saved.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$other = Join-Path $run.Project "Content\billpay\troubleshoot.htm"
$disk = @(Get-Content -Path $other)
$h1 = 0; while ($disk[$h1] -notmatch "</h1>") { $h1++ }
Send-E2E open (Join-Path $run.Project "Content\billpay\faq.htm") | Out-Null

Add-Type -AssemblyName System.Windows.Forms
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

# Content Explorer: billpay, then troubleshoot.htm, Open with, Internal Text Editor.
$tree = [FlaUI.Core.Definitions.ControlType]::TreeItem
(Find-Named "billpay" $tree).Patterns.ExpandCollapse.Pattern.Expand()
Start-Sleep -Seconds 1
(Find-Named "troubleshoot.htm" $tree).RightClick()
Start-Sleep -Seconds 1
(Find-Named "Open with").Click()
Start-Sleep -Seconds 1
(Find-Named "Internal Text Editor").Click()
Start-Sleep -Seconds 3

# Where to click into the text: below the file's tab, which gains a * once it is typed in.
$b = (Find-Named "troubleshoot.htm" ([FlaUI.Core.Definitions.ControlType]::Text)).BoundingRectangle
function Type-AtEndOfHeading([string]$Text) {
    [FlaUI.Core.Input.Mouse]::Click([System.Drawing.Point]::new($b.X + 300, $b.Y + 400))
    Start-Sleep -Seconds 1
    [System.Windows.Forms.SendKeys]::SendWait("^{HOME}{DOWN $h1}{END}$Text")
    Start-Sleep -Seconds 2
}
function WordRows {
    Send-E2E click "By file" | Out-Null
    @((Get-E2EState).pane.panel.rows | Where-Object { $_.file -like "*\billpay\troubleshoot.htm" -and $_.excerpt -eq "utilize" })
}
function Lint-Project {
    Invoke-Ribbon "Lint Project"
    Wait-PaneDone 300 | Out-Null
}

Type-AtEndOfHeading "<p>Always utilize it.</p>"
Lint-Project
Save-E2EScreenshot "project-internal-text-1-listed"
Assert-E2E (@(WordRows).Count -eq 1) "Lint Project lists the word typed in the Internal Text Editor"
Assert-E2E ($null -eq (Get-E2EState).editor) "the Internal Text Editor is the active editor"

$rows = [object[]](Get-E2EState).pane.panel.rows
$i = [array]::FindIndex($rows, [Predicate[object]]{ param($r) $r.file -like "*\billpay\troubleshoot.htm" -and $r.excerpt -eq "utilize" })
Send-E2E rowMenu "Go To" -Extra @{ index = $i } | Out-Null
Wait-Until { (Get-E2EState).pane.panel.status -like "*Close the file in the Internal Text Editor and open it in the XML Editor to go to this text.*" } 20 "Go To to be refused" | Out-Null
Send-E2E click "Change" | Out-Null
Wait-Until { (Get-E2EState).pane.panel.status -like "*Close the file in the Internal Text Editor and open it in the XML Editor to change this.*" } 20 "Change to be refused" | Out-Null
Start-Sleep -Seconds 3
Assert-E2E ($null -eq (Get-E2EState).editor) "Go To and Change didn't open the file in the XML Editor"
Assert-E2E ((@(Get-Content -Path $other) -join "`n") -ceq ($disk -join "`n")) "troubleshoot.htm on disk is unchanged"
Save-E2EScreenshot "project-internal-text-2-refused"

# Half-typed XML can't be read, so the saved file is linted and the pane says so.
Type-AtEndOfHeading "<em"
Lint-Project
Save-E2EScreenshot "project-internal-text-3-invalid"
$status = (Get-E2EState).pane.panel.status
Assert-E2E ($status -like "*couldn't read your unsaved changes in*troubleshoot.htm, so it linted the saved file.*") "the pane says it used the saved file (status: $status)"
Assert-E2E (@(WordRows).Count -eq 0) "the unreadable copy isn't listed from"

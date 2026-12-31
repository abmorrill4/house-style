# Lint Project and Lint Folders check an open topic as it is on screen, saved or not (#524): an unsaved word is listed for
# a background tab, the active tab and a topic in the Text Editor view, Go To and Change land on it, and once it is fixed,
# still unsaved, it is gone. Nothing is saved.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force -Fresh
$faq = Join-Path $run.Project "Content\billpay\faq.htm"
$about = Join-Path $run.Project "Content\billpay\about.htm"
$saved = Get-Content -Raw -Path $faq

# The "utilize" rows of one billpay topic. Other folders' topics share these file names and have the word on disk.
function WordRows([string]$Topic) {
    Send-E2E click "By file" | Out-Null
    @((Get-E2EState).pane.panel.rows | Where-Object { $_.file -like "*\billpay\$Topic" -and $_.excerpt -like "*utiliz*" })
}
function Close-Pane {
    Send-E2E click "Close" | Out-Null
    Wait-Until { -not (Get-E2EState).pane -and -not (Test-PaneOnScreen) } 10 "the pane's Close button to take the pane off screen" | Out-Null
}

Assert-E2E ($saved -notmatch "utiliz") "faq.htm as saved doesn't have the word, so a row for it comes from the editor"
Send-E2E open $faq | Out-Null
Send-E2E replace "Most changes to a payee appear" -Extra @{ text = "Most changes to a payee utilize the queue and appear" } | Out-Null
Send-E2E open $about | Out-Null
Send-E2E replace "Turn on Single" -Extra @{ text = "Utilize the switch. Turn on Single" } | Out-Null
Assert-E2E ((Get-E2EState).editor.path -like "*about.htm") "about.htm is the active topic, faq.htm is open behind it"

Invoke-Ribbon "Lint Project"
Wait-PaneDone 300 | Out-Null
Assert-E2E (@(WordRows "faq.htm").Count -eq 1) "Lint Project lists the unsaved word in faq.htm, a background tab"
Assert-E2E (@(WordRows "about.htm").Count -eq 1) "Lint Project lists the unsaved word in about.htm, the active topic"
Save-E2EScreenshot "project-unsaved-1-listed"

# The first "utilize" row is billpay\about.htm's. Go To and Change on billpay\faq.htm's row, by its place in the list.
$rows = [object[]](Get-E2EState).pane.panel.rows
$i = [array]::FindIndex($rows, [Predicate[object]]{ param($r) $r.file -like "*\billpay\faq.htm" -and $r.excerpt -eq "utilize" })
Send-E2E rowMenu "Go To" -Extra @{ index = $i } | Out-Null
Wait-Until { $e = (Get-E2EState).editor; $e.path -like "*billpay\faq.htm" -and $e.selection -eq "utilize" } 20 "Go To to select the unsaved word in faq.htm" | Out-Null
Send-E2E click "Change" | Out-Null
Wait-Until { (Send-E2E acceptedText "queue").value.text -like "*payee use the queue*" } 20 "Change to replace the unsaved word" | Out-Null
Assert-E2E ((Get-Content -Raw -Path $faq) -ceq $saved) "Change left faq.htm unsaved"
Close-Pane
Send-E2E open $about | Out-Null

$item = "Lint Folders" + [char]0x2026   # the menu item ends with an ellipsis; this file is read as ANSI
Invoke-RibbonMenu -Button "Lint Project" -Item $item
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Lint Folders*" } } 30 "the Lint Folders dialog" | Out-Null
Send-E2E dialogSelect -Extra @{ title = "Lint Folders"; text = "billpay" } | Out-Null
Send-E2E dialogClick "Lint" -Extra @{ title = "Lint Folders" } | Out-Null
Wait-PaneDone 300 | Out-Null
Assert-E2E (@(WordRows "faq.htm").Count -eq 0) "Lint Folders no longer lists the word fixed without saving"
Assert-E2E (@(WordRows "about.htm").Count -eq 1) "Lint Folders lists the unsaved word in about.htm"
Assert-E2E ((Get-Content -Raw -Path $faq) -ceq $saved) "faq.htm on disk is unchanged"
Save-E2EScreenshot "project-unsaved-2-fixed"
Close-Pane

# Text Editor view: what is typed there is checked, although Flare's XML view hasn't got it yet.
$other = Join-Path $run.Project "Content\billpay\troubleshoot.htm"
$disk = @(Get-Content -Path $other)
$h1 = 0; while ($disk[$h1] -notmatch "</h1>") { $h1++ }
Assert-E2E (($disk -join "`n") -notmatch "utiliz") "troubleshoot.htm as saved doesn't have the word"
Send-E2E open $other | Out-Null
function Show-View([string]$Name) {
    $w = Get-FlareWindow
    Wait-Until { $w.FindFirstDescendant($w.ConditionFactory.ByName($Name)) } 20 "the $Name tab under the topic" | Out-Null
    $w.FindFirstDescendant($w.ConditionFactory.ByName($Name)).Click()
    Start-Sleep -Seconds 2
}
Show-View "Text Editor"   # Flare remembers the view, so the test goes back to XML Editor below
try {
    # A writer's click into the text: choosing the tab leaves the keyboard focus where it was.
    $r = (Get-FlareWindow).FindFirstDescendant((Get-FlareWindow).ConditionFactory.ByName("XML Editor")).BoundingRectangle
    [FlaUI.Core.Input.Mouse]::Click([System.Drawing.Point]::new($r.X + 300, $r.Y - 400))
    Start-Sleep -Seconds 1
    [System.Windows.Forms.SendKeys]::SendWait("^{HOME}{DOWN $h1}{END}<p>Always utilize it.</p>")
    Start-Sleep -Seconds 2
    Invoke-Ribbon "Lint Project"
    Wait-PaneDone 300 | Out-Null
    Save-E2EScreenshot "project-unsaved-3-text-editor"
    Assert-E2E (@(WordRows "troubleshoot.htm").Count -eq 1) "Lint Project lists the word typed in the Text Editor"
    Assert-E2E ((@(Get-Content -Path $other) -join "`n") -ceq ($disk -join "`n")) "troubleshoot.htm on disk is unchanged"

    # Flare's XML view hasn't got the typed text, so Go To and Change are refused and say why.
    $rows = [object[]](Get-E2EState).pane.panel.rows
    $i = [array]::FindIndex($rows, [Predicate[object]]{ param($r) $r.file -like "*\billpay\troubleshoot.htm" -and $r.excerpt -eq "utilize" })
    Send-E2E rowMenu "Go To" -Extra @{ index = $i } | Out-Null
    Wait-Until { (Get-E2EState).pane.panel.status -like "*Switch to the XML Editor to go to this text.*" } 20 "Go To to say the topic is in the Text Editor" | Out-Null
    Send-E2E click "Change" | Out-Null
    Wait-Until { (Get-E2EState).pane.panel.status -like "*Switch to the XML Editor to change this.*" } 20 "Change to be refused in the Text Editor" | Out-Null
    Save-E2EScreenshot "project-unsaved-4-refused"
    Close-Pane
    Invoke-Ribbon "Lint Project"
    Wait-PaneDone 300 | Out-Null
    Assert-E2E (@(WordRows "troubleshoot.htm").Count -eq 1) "the typed word is still there, so nothing was written over it"
}
finally { Show-View "XML Editor" }

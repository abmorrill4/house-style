# Lint Project and Lint Folders check an open topic as it is on screen, saved or not, also when it is not the active tab
# (#524): an unsaved word is listed, and once it is fixed, still unsaved, it is gone. Nothing is saved.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$faq = Join-Path $run.Project "Content\billpay\faq.htm"
$about = Join-Path $run.Project "Content\billpay\about.htm"
$saved = Get-Content -Raw -Path $faq

function FaqRows {
    Send-E2E click "By file" | Out-Null
    @((Get-E2EState).pane.panel.rows | Where-Object { $_.file -like "*faq.htm" -and $_.excerpt -like "*utiliz*" })
}
function Close-Pane {
    Send-E2E click "Close" | Out-Null
    Wait-Until { -not (Get-E2EState).pane -and -not (Test-PaneOnScreen) } 10 "the pane's Close button to take the pane off screen" | Out-Null
}

Send-E2E open $faq | Out-Null
Send-E2E replace "Most changes to a payee appear" -Extra @{ text = "Most changes to a payee utilize the queue and appear" } | Out-Null
Send-E2E open $about | Out-Null
Assert-E2E ((Get-E2EState).editor.path -like "*about.htm") "about.htm is the active topic, faq.htm is open behind it"

Invoke-Ribbon "Lint Project"
Wait-PaneDone 300 | Out-Null
Assert-E2E (@(FaqRows).Count -ge 1) "Lint Project lists the unsaved word in faq.htm"
Save-E2EScreenshot "project-unsaved-1-listed"
Close-Pane

# Fixed by the writer, still unsaved.
Send-E2E open $faq | Out-Null
Send-E2E replace "utilize" -Extra @{ text = "use" } | Out-Null
Send-E2E open $about | Out-Null

$item = "Lint Folders" + [char]0x2026   # the menu item ends with an ellipsis; this file is read as ANSI
Invoke-RibbonMenu -Button "Lint Project" -Item $item
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Lint Folders*" } } 30 "the Lint Folders dialog" | Out-Null
Send-E2E dialogSelect -Extra @{ title = "Lint Folders"; text = "billpay" } | Out-Null
Send-E2E dialogClick "Lint" -Extra @{ title = "Lint Folders" } | Out-Null
Wait-PaneDone 300 | Out-Null
Assert-E2E (@(FaqRows).Count -eq 0) "Lint Folders no longer lists the word the writer fixed without saving"
Assert-E2E ((Get-Content -Raw -Path $faq) -ceq $saved) "faq.htm on disk is unchanged"
Save-E2EScreenshot "project-unsaved-2-fixed"

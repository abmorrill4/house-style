# Lint Folders and Lint Project with a project open and no topic open (#526): both run, the report's Change and Go To open
# the topic, and diag.log says what Flare's main window reported for the project.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
function ProjectLog { @(Get-ChildItem $run.AppData -Recurse -Filter diag.log | ForEach-Object { Get-Content $_.FullName } | Where-Object { $_ -like "*open project:*" }) }

Assert-E2E (-not (Get-E2EState).editor) "no topic is open when the project has just opened"

$item = "Lint Folders" + [char]0x2026   # the menu item ends with an ellipsis; this file is read as ANSI
Invoke-RibbonMenu -Button "Lint Project" -Item $item
$d = Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Lint Folders*" } } 30 "the Lint Folders dialog with no topic open"
ProjectLog | ForEach-Object { Write-Host "   $_" }
Send-E2E dialogSelect -Extra @{ title = "Lint Folders"; text = "billpay" } | Out-Null
Send-E2E dialogClick "Lint" -Extra @{ title = "Lint Folders" } | Out-Null
$p = (Wait-PaneDone 300).pane.panel
Assert-E2E ($p.title -like "*billpay*") "the pane's title names the folder (title: $($p.title))"
Assert-E2E ($p.rows.Count -gt 0) "Lint Folders found issues in billpay"

Invoke-Ribbon "Lint Project"
$p = (Wait-PaneDone 600).pane.panel
Assert-E2E ($p.title -notlike "*billpay*") "Lint Project's report covers the project (title: $($p.title))"
Assert-E2E (-not (Get-E2EState).editor) "linting the project opened no topic"

Send-E2E click "By file" | Out-Null
$rows = @((Get-E2EState).pane.panel.rows)
# Change first, while no topic has been opened this session. rowMenu with an item no menu has only selects the row.
$k = [array]::FindIndex([object[]]$rows, [Predicate[object]]{ param($r) $r.rule -like "Google.WordList*" -and $r.excerpt -eq "e.g." })
Assert-E2E ($k -ge 0) "the report has an issue with a Change"
$changed = $rows[$k]
Send-E2E rowMenu "nothing" -Extra @{ index = $k } | Out-Null
Assert-E2E (-not (Get-E2EState).editor) "selecting the row opened no topic"
Send-E2E click "Change" | Out-Null
# A file that isnt open is changed on disk, tracked, and saved.
$status = Wait-Until { $t = (Get-E2EState).pane.panel.status; if ($t -like "*Made 1 tracked change*") { $t } } 30 "the status after Change"
$text = [IO.File]::ReadAllText($changed.file)
Assert-E2E ($text -match 'MadCap:changes=' -and $text -match 'for example,') "the topic on disk has the change, tracked"
Write-Host "   changed: $($changed.file) | $status"
$rows = @((Get-E2EState).pane.panel.rows)
$i = [array]::FindIndex([object[]]$rows, [Predicate[object]]{ param($r) $r.excerpt -and $r.file -and $r.file -ne $changed.file })
Assert-E2E ($i -ge 0) "the report has an issue with text to go to"
Send-E2E rowMenu "Go To" -Extra @{ index = $i } | Out-Null
$ed = Wait-Until { (Get-E2EState).editor } 30 "Go To to open the topic"
Assert-E2E ($ed.path -eq $rows[$i].file) "Go To opened the issue's file (editor: $($ed.path), issue: $($rows[$i].file))"
Assert-E2E (@(ProjectLog | Where-Object { $_ -like "*ProjectSourceUrl = *.flprj*" }).Count -gt 0) "diag.log shows Flare reported the project file"
Save-E2EScreenshot "lint-no-topic"

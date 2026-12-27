# New Topic with the real AI: paste short notes, ask for a task, check the draft and create the topic. The file is in the open
# topic's folder, it opens in the XML Editor, and Undo in the notice removes it again.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force
$folder = Join-Path $run.Project "Content\billpay"
Send-E2E open (Join-Path $folder "change-a-payee.htm") | Out-Null
Start-Sleep -Seconds 2
function Dialog { (Get-E2EState).dialogs | Where-Object { $_.title -like "*New Topic*" } }
function Fill([string]$name, [string]$text) { Send-E2E dialogType $text -Extra @{ title = "New Topic"; name = $name } | Out-Null }

$notes = @(
    "how to turn on low balance alerts",
    "go to Accounts, pick the account, Alerts tab",
    "switch on Low balance, type the amount, pick email or text message, Save",
    "you get the alert once a day at most",
    "only for checking and savings accounts in Acme Online Banking"
) -join "`r`n"

Invoke-Ribbon "New Topic"
Wait-Until { Dialog } 30 "the New Topic window" | Out-Null
Fill "Paste your notes or a transcript" $notes
Fill "Write" "Task"
Start-Sleep -Seconds 2
Save-E2EScreenshot "new-topic-before-draft"
Send-E2E dialogClick "Draft" -Extra @{ title = "New Topic" } | Out-Null
Wait-Until { $d = Dialog; $d -and ($d.buttons | Where-Object { $_.text -eq "Create Topic" -and $_.enabled }) } 300 "the draft and its Create Topic button" | Out-Null
Start-Sleep -Seconds 1
Save-E2EScreenshot "new-topic-review"
$review = Dialog
$review.text | ForEach-Object { Write-Host "  window: $_" }
$name = ($review.boxes | Where-Object { $_.name -eq "File name" }).text
$title = ($review.boxes | Where-Object { $_.name -eq "Title" }).text
Assert-E2E ($title.Length -gt 0 -and $name -like "*.htm") "the draft has a title and a file name"
Assert-E2E (($review.boxes | Where-Object { $_.name -eq "Folder" }).text -eq "Content\billpay") "the folder is the open topic's folder"

Send-E2E dialogClick "Create Topic" -Extra @{ title = "New Topic" } | Out-Null
$file = Join-Path $folder $name
Wait-Until { -not (Dialog) -and (Test-Path $file) } 30 "the topic file" | Out-Null
Wait-Until { (Send-E2E toast).value.text -like "Created *" } 30 "the Created notice" | Out-Null
Start-Sleep -Seconds 3
Save-E2EScreenshot "new-topic-created"
$xml = Get-Content $file -Raw
Assert-E2E ($xml -match "<h1>") "the file has the title heading"
Assert-E2E ($xml -match "<ol>") "the task has numbered steps"
$body = (Send-E2E bodyXml).value.xml
Assert-E2E ($body -match "(?i)low balance") "the new topic is the one open in the editor"

Send-E2E toastClick | Out-Null
Wait-Until { -not (Test-Path $file) } 30 "Undo to remove the file" | Out-Null
Start-Sleep -Seconds 2
Save-E2EScreenshot "new-topic-undone"
Assert-E2E (-not (Test-Path $file)) "Undo removed the new topic"

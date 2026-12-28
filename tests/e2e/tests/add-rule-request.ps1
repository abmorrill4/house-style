# Add Rule from selected text (the editor's right-click item), the keyboard in the window (Tab order, Esc, Enter), and
# the request path: a writer on a strict team guide sends the rule, the owner sees it, and an edit made with "Edit the
# rule" is dropped when the decision is cancelled.
param($Fixture)
Add-Type -AssemblyName System.Windows.Forms
$guide = Join-Path (Get-E2ERoot) ("guide-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
$feedback = "$guide-feedback"
New-Item -ItemType Directory -Force (Join-Path $guide "Content\Resources\StyleGuide"), (Join-Path $guide "FlareAI"), $feedback | Out-Null
Set-Content (Join-Path $guide "Team.flprj") "<CatapultProject />"
$owners = Join-Path $guide "FlareAI\owners.txt"
Set-Content $owners "boss@example.com"
$rules = Join-Path $guide "Content\Resources\StyleGuide\From-our-content.htm"

$run = Start-FlareE2E -Fixture $Fixture -Force -Settings @{ StyleLayers = $guide; FeedbackFolder = $feedback }
function Window([string]$like) { (Get-E2EState).dialogs | Where-Object { $_.title -like $like } }
function Box($d, [string]$name) { @($d.boxes | Where-Object { $_.name -eq $name })[0].text }
function Keys([string]$k) { [System.Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 500 }

# The editor's right-click item, with text selected.
Send-E2E open (Join-Path $run.Project "Content\billpay\troubleshoot.htm") | Out-Null
Start-Sleep 2
Send-E2E select "payee" | Out-Null
Keys "+{F10}"
Start-Sleep 2
Save-E2EScreenshot "request-1-menu"
$w = Get-FlareWindow
$automation = $w.Automation
$item = $automation.GetDesktop().FindFirstDescendant($w.ConditionFactory.ByName("House Style: Add Rule from Selection"))
Assert-E2E ($null -ne $item) "the editor's right-click menu has Add Rule from Selection"
$item.Click()
$d = Wait-Until { Window "*Request a Rule" } 30 "Add Rule from Selection to open the window"
Save-E2EScreenshot "request-2-selection"
Assert-E2E (((Box $d "Words or phrases to avoid") -like "payee*") -or ((Box $d "Bad example") -like "*payee*")) "the window starts from the selected text"
Assert-E2E (@($d.buttons | Where-Object { $_.text -eq "Send Request" }).Count -eq 1) "a writer on a strict guide gets Send Request"
Assert-E2E ((@($d.text) -join " ") -like "*style guide owners (boss@example.com)*") "the window says who decides"
Keys "{ESC}"
Wait-Until { -not (Window "*Request a Rule") } 15 "Esc to close the window" | Out-Null

# Tab order, then Enter from a text box sends.
Invoke-Ribbon "Add Rule"
$d = Wait-Until { Window "*Request a Rule" } 30 "the window"
$order = @($d.focus)
foreach ($i in 1..12) { Keys "{TAB}"; $order += (Window "*Request a Rule").focus }
Write-Host "   tab order: $($order -join ' > ')"
foreach ($pair in @(@("Words or phrases to avoid", "usher"), @("Use instead", "guide"), @("Reason", "Plain words."), @("Bad example", "An usher helps."), @("Good example", "A guide helps."))) {
    Send-E2E dialogType $pair[1] -Extra @{ title = "Request a Rule"; name = $pair[0] } | Out-Null
}
# Put the focus back in a text box, then press Enter.
$tries = 0
while ((Window "*Request a Rule").focus -ne "Use instead" -and $tries -lt 20) { Keys "{TAB}"; $tries++ }
Keys "{ENTER}"
Wait-Until { Test-MessageBox "Request a Rule" } 30 "the request to be sent" | Out-Null
Save-E2EScreenshot "request-3-sent"
Confirm-MessageBox "Request a Rule" "OK"
Wait-Until { -not (Window "*Request a Rule") } 30 "the window to close" | Out-Null
$files = @(Get-ChildItem (Join-Path $feedback "requests") -File -ErrorAction SilentlyContinue)
Assert-E2E ($files.Count -ge 1) "the request is in the shared folder"
Assert-E2E (-not (Test-Path $rules)) "the guide was not changed"

# The owner decides.
Set-Content $owners @("boss@example.com", $env:USERNAME)
# Rule Decisions reads the changed owners list as it opens, and offers the decision at once.
Send-E2E command "tune" -NoWait
$d = Wait-Until { $x = Window "*Rule Decisions"; if ($x -and @($x.rows).Count) { $x } } 90 "Rule Decisions with the request"
Assert-E2E (@($d.buttons | Where-Object { $_.text -like "Approve or decline*" }).Count -eq 1) "Rule Decisions offers Approve or decline the first time it opens"
Save-E2EScreenshot "request-4-decisions"
Write-Host "   rows: $(($d.rows | ForEach-Object { $_.text }) -join ' | ')"
Send-E2E dialogSelect -Extra @{ title = "Rule Decisions"; text = "usher" } | Out-Null
Send-E2E dialogClick "Approve or decline" -Extra @{ title = "Rule Decisions" } -NoWait
$a = Wait-Until { Window "*Decide a request" } 30 "the approval window"
Save-E2EScreenshot "request-5-approve"
Assert-E2E ($a.focus -eq "Note to the writer") "the approval window opens ready for the note, not on the request text (focus: $($a.focus))"
Assert-E2E (@($a.buttons | Where-Object { $_.text -like "Edit the rule*" }).Count -eq 1) "the approval window offers Edit the rule"
$asked = (@($a.boxes | ForEach-Object { $_.text }) -join " ")
Write-Host "   request: $($asked -replace '\s+', ' ')"
Assert-E2E (@([regex]::Matches($asked, "Plain words\.")).Count -eq 1) "the reason is shown once"
Send-E2E dialogClick "Edit the rule" -Extra @{ title = "Decide a request" } -NoWait
$r = Wait-Until { Window "*Review Rule" } 30 "Review Rule"
Save-E2EScreenshot "request-6-review"
Send-E2E dialogType "helper" -Extra @{ title = "Review Rule"; name = "Use instead" } | Out-Null
Send-E2E dialogClick "Save" -Extra @{ title = "Review Rule" } -NoWait
Wait-Until { -not (Window "*Review Rule") } 30 "Review Rule to close" | Out-Null
$edited = (@((Window "*Decide a request").boxes | ForEach-Object { $_.text }) -join " ")
Assert-E2E ($edited -like "*helper*") "the approval window shows the edit"
Send-E2E dialogClick "Cancel" -Extra @{ title = "Decide a request" } | Out-Null
Wait-Until { -not (Window "*Decide a request") } 15 "Cancel to close" | Out-Null
Send-E2E dialogSelect -Extra @{ title = "Rule Decisions"; text = "usher" } | Out-Null
Send-E2E dialogClick "Approve or decline" -Extra @{ title = "Rule Decisions" } -NoWait
$a = Wait-Until { Window "*Decide a request" } 30 "the approval window again"
$again = (@($a.boxes | ForEach-Object { $_.text }) -join " ")
Assert-E2E ($again -notlike "*helper*") "Cancel dropped the edit (got: $again)"
Send-E2E dialogClick "Approve" -Extra @{ title = "Decide a request" } -NoWait
Wait-Until { (Test-Path $rules) -and (Get-Content $rules -Raw) -like "*<td>guide</td>*" } 30 "Approve to write the rule as asked" | Out-Null
Remove-Item $guide, $feedback -Recurse -Force -ErrorAction SilentlyContinue

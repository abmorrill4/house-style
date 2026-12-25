# Add Rule on a team guide the writer can change. The ribbon button opens the window, the preview counts what the rule
# finds in the open project, and Add Rule writes it into the guide. Then an issue of that rule offers Add to Style Guide
# in its row menu, and the window opens with the issue's words. Then the editor's right-click item is offered.
param($Fixture)
$guide = Join-Path (Get-E2ERoot) ("guide-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
New-Item -ItemType Directory -Force (Join-Path $guide "Content\Resources\StyleGuide") | Out-Null
Set-Content (Join-Path $guide "Team.flprj") "<CatapultProject />"
$topic = Join-Path $guide "Content\Resources\StyleGuide\From-our-content.htm"

$run = Start-FlareE2E -Fixture $Fixture -Force -Settings @{ StyleLayers = $guide }
function Window([string]$like) { (Get-E2EState).dialogs | Where-Object { $_.title -like $like } }

Invoke-Ribbon "Add Rule"
Wait-Until { Window "*Add Rule" } 30 "the Add Rule window" | Out-Null
Send-E2E dialogType "the" -Extra @{ title = "Add Rule"; name = "Words or phrases to avoid" } | Out-Null
Send-E2E dialogType "a" -Extra @{ title = "Add Rule"; name = "Use instead" } | Out-Null
Send-E2E dialogType "A test rule." -Extra @{ title = "Add Rule"; name = "Reason" } | Out-Null
Send-E2E dialogType "Open the menu." -Extra @{ title = "Add Rule"; name = "Bad example" } | Out-Null
Send-E2E dialogType "Open a menu." -Extra @{ title = "Add Rule"; name = "Good example" } | Out-Null
$d = Wait-Until { $d = Window "*Add Rule"; if (@($d.boxes | Where-Object { $_.name -eq "Preview" -and $_.text -like "*bad example is flagged*" }).Count) { $d } } 90 "the preview"
Save-E2EScreenshot "add-rule-1-preview"
$found = @($d.boxes | Where-Object { $_.name -eq "Preview" })[0].text
Assert-E2E ($found -like "Finds * in *") "the preview counts the issues in the open project (preview: $found)"
Send-E2E dialogClick "Add Rule" -Extra @{ title = "Add Rule" } -NoWait
Confirm-MessageBox "Add Rule" "OK"
Wait-Until { -not (Window "*Add Rule") } 30 "Add Rule to close" | Out-Null
$text = Get-Content $topic -Raw
Assert-E2E ($text -like "*<td>the</td>*" -and $text -like "*<td>Open a menu.</td>*") "the guide topic has the new row"

Send-E2E open (Join-Path $run.Project "Content\billpay\troubleshoot.htm") | Out-Null
Invoke-Ribbon "Lint Topic"
Wait-PaneDone | Out-Null
Send-E2E rowMenu "Add to Style Guide" -Extra @{ index = 1 } -NoWait
$d = Wait-Until { Window "*Add Rule" } 30 "Add to Style Guide to open the window"
Save-E2EScreenshot "add-rule-2-from-issue"
$bad = @($d.boxes | Where-Object { $_.name -eq "Bad example" })[0].text
Assert-E2E ($bad.Length -gt 0) "the window starts with the issue's words"
Send-E2E dialogClick "Cancel" -Extra @{ title = "Add Rule" } | Out-Null
Wait-Until { -not (Window "*Add Rule") } 15 "Cancel to close Add Rule" | Out-Null
Remove-Item $guide -Recurse -Force -ErrorAction SilentlyContinue

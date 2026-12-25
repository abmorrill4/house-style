# With AI on, Lint Again on an unchanged topic makes no AI call, and Review Again with AI does.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force
Send-E2E open (Join-Path $run.Project "Content\billpay\faq.htm") | Out-Null
$log = Join-Path $run.Hook "appdata\diag.log"
function ReviewCounts { @(Select-String -Path $log -Pattern "Review: (\d+) of (\d+) units from saved reviews, (\d+) sent" | ForEach-Object { $_.Matches[0] }) }

Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules and AI Review"
$p = (Wait-PaneDone 300).pane.panel
Assert-E2E ($p.status -notmatch "No AI was used") "the AI review ran (status: $($p.status))"
$first = @(ReviewCounts)[-1]
Assert-E2E ([int]$first.Groups[3].Value -gt 0) "the first lint sent the topic to the AI ($($first.Value))"

Send-E2E click "Lint Again" | Out-Null
$p = (Wait-PaneDone 300).pane.panel
Assert-E2E ($p.status -match "Used (a saved AI review|saved AI reviews for all)") "Lint Again used the saved reviews (status: $($p.status))"
$again = @(ReviewCounts)[-1]
Assert-E2E ([int]$again.Groups[3].Value -eq 0) "Lint Again sent nothing to the AI ($($again.Value))"

$before = @(ReviewCounts).Count
Invoke-RibbonMenu -Button "Lint Topic" -Item "Review Again with AI"
Wait-Until { @(ReviewCounts).Count -gt $before } 300 "the new AI review" | Out-Null
$fresh = @(ReviewCounts)[-1]
Assert-E2E ([int]$fresh.Groups[3].Value -gt 0 -and [int]$fresh.Groups[1].Value -eq 0) "Review Again with AI asked the AI again ($($fresh.Value))"

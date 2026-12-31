# Change on the needs-a-rewrite issue of the second of two identical steps rewrites that step, not the first one. The AI
# answers are recorded (ai-twin-rewrite.recording), because the test is about where Change lands, not about what a live
# model says. Record them again after the prompt, the Google rules or the topic below change: set $record to $true, run
# the test until it gets as far as its last check, copy the recording folder from the results over the one here, and set
# it back. RecordedAiTests (FlareAI.Integration.Tests) fails on a pull request when the recording no longer matches; it reads
# $model, $sentence and the topic from this file.
# Replay-only: it checks that Change lands on the second of two identical steps, so both proposals must be the same on every run.
param($Fixture)
$record = $false
$saved = Join-Path $PSScriptRoot "ai-twin-rewrite.recording"
$served = Join-Path $env:HOUSESTYLE_E2E_OUT "recording"   # a copy, so the request log stays out of the checkout
Remove-Item $served -Recurse -Force -ErrorAction SilentlyContinue
$mode = "replay"; $upstream = ""
if ($record) { $mode = "record"; $upstream = $env:HOUSESTYLE_TEST_BIFROST_URL }
else { Copy-Item $saved $served -Recurse }
if (-not ("ReplayGateway" -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot "..\media\ReplayGateway.cs") -ReferencedAssemblies System, System.Web.Extensions }
[ReplayGateway]::Stop()
[ReplayGateway]::Start(18081, $mode, $served, $upstream)
$model = "openai/gpt-6-luna"   # part of each request, so the recording is for this model
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force -Settings @{ Provider = 1; BaseUrl = "http://127.0.0.1:18081"; Model = $model; FastModel = $model; DeepModel = $model }
$sentence = "It is important to note that in order to view the fees, you will need to make use of the History page."
$topic = Join-Path $run.Project "Content\alerts\twin-rewrite.htm"
[IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Twins</title></head>
    <body>
        <h1>Twins</h1>
        <ol><li>$sentence</li><li>$sentence</li></ol>
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))
function Body { (Send-E2E bodyXml).value.xml }
function FirstStep($xml) { [regex]::Match($xml, '(?s)<li[ >].*?</li>|<li>.*?</li>').Value }
Send-E2E open $topic | Out-Null
Start-Sleep -Seconds 1
Invoke-Ribbon "Lint Topic"
Send-E2E click "Lint Again" -NoWait
Wait-PaneDone 300 | Out-Null
$rows = @((Get-E2EState).pane.panel.rows)
$at = @(0..($rows.Count - 1) | Where-Object { $rows[$_].layer -eq 'ai' -and $rows[$_].text -like '*Rewrite "*' })
Assert-E2E ($at.Count -eq 2) "each step has an issue that needs a rewrite (unanswered requests: $([ReplayGateway]::Misses); rows: $(($rows.text) -join ' | '))"
Send-E2E rowMenu "(select only)" -Extra @{ index = $at[1] } | Out-Null
Start-Sleep -Seconds 1
$before = Body
Send-E2E click "Change" -NoWait
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.buttons | Where-Object { $_.text -eq "Change" -and $_.enabled } } } 180 "the result window's Change" | Out-Null
Save-E2EScreenshot "ai-twin-rewrite-window"
Send-E2E dialogClick "Change" -Extra @{ title = "Rewrite Paragraph" } | Out-Null
Wait-Until { (Body) -ne $before } 30 "the step to change" | Out-Null
Save-E2EScreenshot "ai-twin-rewrite"
$after = Body
Assert-E2E ((FirstStep $after) -eq (FirstStep $before) -and $after.IndexOf("MadCap:change") -ge $after.IndexOf("</li>")) "the first step is as it was and the second changed: $after"
# Both the review and the rewrite came from the recording: every saved request was asked for, and no other.
$asked = @(Get-Content (Join-Path $served "index.jsonl") | ForEach-Object { ($_ | ConvertFrom-Json).key })
$unused = @(Get-ChildItem $served -Filter *.request.json | ForEach-Object { $_.Name -replace '\.request\.json$' } | Where-Object { $asked -notcontains $_ })
[ReplayGateway]::Stop()
Assert-E2E (-not $record) "recorded. Copy $served over $saved, then set `$record back to `$false"
Assert-E2E ($asked.Count -ge 2 -and -not $unused.Count -and -not [ReplayGateway]::Misses) "the review and the rewrite came from the recording ($($asked.Count) asked, unused: $($unused -join ', '))"

# Change on the needs-a-rewrite issue of the second of two identical steps rewrites that step, not the first one, with the real AI.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force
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
Send-E2E open $topic | Out-Null
Start-Sleep -Seconds 1
Invoke-Ribbon "Lint Topic"
Send-E2E click "Lint Again" -NoWait
Wait-PaneDone 300 | Out-Null
$rows = @((Get-E2EState).pane.panel.rows)
# The model chooses which of the step's words the issue quotes, so only the kind of issue counts.
$at = @(0..($rows.Count - 1) | Where-Object { $rows[$_].layer -eq 'ai' -and $rows[$_].text -like '*Rewrite "*' })
Assert-E2E ($at.Count -eq 2) "each step has an issue that needs a rewrite (rows: $(($rows.text) -join ' | '))"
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
$first = $after.IndexOf($sentence)
Assert-E2E ($first -ge 0 -and $first -lt $after.IndexOf("MadCap:change")) "the first step is as it was and the second changed: $after"

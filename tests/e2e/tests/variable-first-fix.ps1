# Two word changes in a paragraph that starts with a variable. Real Flare gives nothing to select at the start of such a
# paragraph once it holds a tracked change, so the second change used to be left out.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$topic = Join-Path $run.Project "Content\alerts\variable-first.htm"
[IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Variable first</title></head>
    <body>
        <h1>Variable first</h1>
        <p><MadCap:variable name="General.CompanyName" /> send you a statements each months.</p>
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))
Send-E2E open $topic | Out-Null
Start-Sleep -Seconds 1
$later = "months"
$earlier = "send"
Send-E2E replace $later -Extra @{ text = "month" } | Out-Null
Send-E2E replace $earlier -Extra @{ text = "sends" } | Out-Null
$read = (Send-E2E acceptedText "statements").value.text
Assert-E2E ($read -like "*sends you a statements each month.*") "both words changed: $read"
Save-E2EScreenshot "variable-first-fix"

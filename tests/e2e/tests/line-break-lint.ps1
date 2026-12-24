# Lint Topic reads a line break inside a paragraph as a break. The paragraph holds a sentence, a br, then a sentence with
# "utilize": the word is listed once, and no issue runs the two sentences together.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$topic = Join-Path $run.Project "Content\billpay\line-break-e2e.htm"
$xml = @'
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head>
        <title>Line breaks</title>
    </head>
    <body>
        <h1>Line breaks</h1>
        <p>Read the steps in this article.<br />You can utilize the form to add a payee.</p>
    </body>
</html>
'@
[IO.File]::WriteAllText($topic, $xml, (New-Object Text.UTF8Encoding($false)))

Send-E2E open $topic | Out-Null
Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules Only"
$rows = @((Wait-PaneDone 300).pane.panel.rows)
$hits = @($rows | Where-Object { $_.excerpt -match "utilize" })
$across = @($rows | Where-Object { $_.excerpt -match "article\.\s*You" })
Write-Host "   rows: $(($rows | ForEach-Object { $_.excerpt }) -join ' | ')"
Save-E2EScreenshot "line-break-lint"
Assert-E2E ($hits.Count -eq 1) "'utilize' is listed once (got $($hits.Count))"
Assert-E2E ($across.Count -eq 0) "no issue spans the line break (got $($across.Count))"

# Lint Topic leaves quoted text alone. The same sentence sits in a paragraph, in a block quotation and in an inline
# quote: only the paragraph's words are listed as issues.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$topic = Join-Path $run.Project "Content\billpay\quotes-e2e.htm"
$xml = @'
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head>
        <title>Quoted text</title>
    </head>
    <body>
        <h1>Quoted text</h1>
        <p>You can utilize the form to add a payee.</p>
        <blockquote>
            <p>You can utilize the form to add a payee.</p>
        </blockquote>
        <p>The notice says <q>you can utilize the form to add a payee</q> on the last page.</p>
    </body>
</html>
'@
[IO.File]::WriteAllText($topic, $xml, (New-Object Text.UTF8Encoding($false)))

Send-E2E open $topic | Out-Null
Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules Only"
$rows = @((Wait-PaneDone 300).pane.panel.rows)
$hits = @($rows | Where-Object { $_.excerpt -match "utilize" })
Write-Host "   rows: $(($rows | ForEach-Object { $_.excerpt }) -join ' | ')"
Save-E2EScreenshot "quotes-not-linted"
Assert-E2E ($hits.Count -eq 1) "'utilize' is listed once, for the paragraph outside the quotations (got $($hits.Count))"

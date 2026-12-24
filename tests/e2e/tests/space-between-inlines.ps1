# Lint Topic reads a space that sits alone between two inline elements. "log in" and "in order to" are each split across two
# elements, so both are listed only when the space is kept. Read as "login" and "in orderto", no rule matches them, and
# "utilize" is the only one of the three words listed.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$topic = Join-Path $run.Project "Content\billpay\space-between-inlines-e2e.htm"
$xml = @'
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head>
        <title>Spaces between elements</title>
    </head>
    <body>
        <h1>Spaces between elements</h1>
        <p>You can <i>log</i> <i>in</i> to utilize the form.</p>
        <p>Click Save <span>in order</span> <span>to</span> keep it.</p>
    </body>
</html>
'@
[IO.File]::WriteAllText($topic, $xml, (New-Object Text.UTF8Encoding($false)))

Send-E2E open $topic | Out-Null
Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules Only"
$rows = @((Wait-PaneDone 300).pane.panel.rows)
$utilize = @($rows | Where-Object { $_.excerpt -eq "utilize" })
$log = @($rows | Where-Object { $_.excerpt -eq "log" })
$order = @($rows | Where-Object { $_.excerpt -eq "in order" })
Write-Host "   rows: $(($rows | ForEach-Object { $_.excerpt }) -join ' | ')"
Save-E2EScreenshot "space-between-inlines"
Assert-E2E ($utilize.Count -eq 1) "'utilize' is listed once (got $($utilize.Count))"
Assert-E2E ($log.Count -eq 1) "'log in' split across two elements is listed once (got $($log.Count))"
Assert-E2E ($order.Count -eq 1) "'in order to' split across two elements is listed once (got $($order.Count))"

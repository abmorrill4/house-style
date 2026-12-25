# Lint Folders and Lint Project list each issue once in a .html topic, a .htm topic and a snippet. On .NET Framework a
# search for *.htm also finds .html files, so .html topics were listed twice.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$folder = Join-Path $run.Project "Content\once"
New-Item -ItemType Directory -Path $folder | Out-Null
$xml = '<?xml version="1.0" encoding="utf-8"?><html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd"><body><h1>Tools</h1><p>Always utilize the console.</p></body></html>'
$names = "page.html", "other.htm", "note.flsnp"
foreach ($n in $names) { Set-Content -Path (Join-Path $folder $n) -Value $xml -Encoding UTF8 }
Send-E2E open (Join-Path $run.Project "Content\billpay\faq.htm") | Out-Null

function Assert-Once([string]$Report) {
    Send-E2E click "By file" | Out-Null
    $rows = @((Get-E2EState).pane.panel.rows | Where-Object { $_.file -like "*\Content\once\*" })
    $got = ($rows | ForEach-Object { Split-Path $_.file -Leaf }) -join ", "
    foreach ($n in $names) {
        Assert-E2E (@($rows | Where-Object { (Split-Path $_.file -Leaf) -eq $n }).Count -eq 1) "$Report lists one issue in $n (rows: $got)"
    }
}

$item = "Lint Folders" + [char]0x2026   # the menu item ends with an ellipsis; this file is read as ANSI
Invoke-RibbonMenu -Button "Lint Project" -Item $item
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Lint Folders*" } } 30 "the Lint Folders dialog" | Out-Null
Send-E2E dialogSelect -Extra @{ title = "Lint Folders"; text = "once" } | Out-Null
Send-E2E dialogClick "Lint" -Extra @{ title = "Lint Folders" } | Out-Null
$p = (Wait-PaneDone 300).pane.panel
Assert-E2E ($p.status -match "^3 issues in 3 files") "Lint Folders counts 3 issues in 3 files (status: $($p.status))"
Assert-Once "Lint Folders"
Save-E2EScreenshot "lint-once-folders"
Send-E2E click "Close" | Out-Null
Wait-Until { -not (Get-E2EState).pane -and -not (Test-PaneOnScreen) } 10 "the pane's Close button to take the pane off screen" | Out-Null

Invoke-Ribbon "Lint Project"
Wait-PaneDone 300 | Out-Null
Assert-Once "Lint Project"
Save-E2EScreenshot "lint-once-project"

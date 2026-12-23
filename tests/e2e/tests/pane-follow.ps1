# The open Issues pane follows the writer from topic to topic. Flare raises DocumentSwitched while the topic being left
# is still active, so the pane used to stay on it until the next switch.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$content = Join-Path $run.Project "Content"

function Follow([string]$Topic) {
    Send-E2E open $Topic | Out-Null
    $leaf = Split-Path $Topic -Leaf
    Wait-Until { $p = (Get-E2EState).pane; $p -and $p.panel.title -like "* $leaf" -and -not $p.panel.reviewing } 30 "the pane to follow to $leaf" | Out-Null
}

$first = Join-Path $content "billpay\faq.htm"
Send-E2E open $first | Out-Null
Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules Only"
Wait-PaneDone | Out-Null

$others = @(Get-ChildItem $content -Recurse -Filter *.htm | Where-Object { $_.FullName -notmatch '\\Resources\\' -and $_.FullName -ne $first } |
    Sort-Object FullName | Select-Object -First 8 | ForEach-Object FullName)
Assert-E2E ($others.Count -eq 8) "the fixture has eight more topics to open"
foreach ($t in $others) { Follow $t }      # opened for the first time
foreach ($t in $others[0..3]) { Follow $t }   # already open, brought back to the front

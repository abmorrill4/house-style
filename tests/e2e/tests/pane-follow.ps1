# The open Issues pane follows the writer from topic to topic. Flare raises DocumentSwitched while the topic being left
# is still active, so the pane used to stay on it until the next switch.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$content = Join-Path $run.Project "Content"

# The whole path: two topics in different folders can have the same file name.
function Wait-Follow([string]$Topic) {
    Wait-Until { $p = (Get-E2EState).pane; $p -and $p.panel.topic -eq $Topic -and -not $p.panel.reviewing } 30 "the pane to follow to $Topic" | Out-Null
}
function Follow([string]$Topic) {
    Send-E2E open $Topic | Out-Null
    Wait-Follow $Topic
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

# Closed on one topic and reopened on another, the pane moves to the one the writer is on.
Follow $first
Send-E2E click "Close" | Out-Null
Wait-Until { -not (Get-E2EState).pane } 10 "the pane to close" | Out-Null
Send-E2E open $others[0] | Out-Null
Wait-Until { (Get-E2EState).editor.path -eq $others[0] } 30 "the other topic to be active" | Out-Null
Invoke-Ribbon "Reopen Issues"
Wait-Follow $others[0]

# A running review isn't dropped by a tab switch: the pane follows once it finishes.
Follow $first
Send-E2E paneBusy -Extra @{ on = $true } | Out-Null
$done = Get-E2EDone watches
Send-E2E open $others[1] | Out-Null
Wait-E2EDone watches $done 6   # several ticks of the topic watch
Assert-E2E ((Get-E2EState).pane.panel.topic -eq $first) "a busy pane stays on its topic"
Send-E2E paneBusy -Extra @{ on = $false } | Out-Null
Wait-Follow $others[1]

# Under the Project tab the This Topic panel isn't linted again for each topic that opens.
Follow $first
$topicPanel = (Get-E2EState).pane.panel.id
Invoke-Ribbon "Lint Project"
Wait-Until { $p = (Get-E2EState).pane; $p -and $p.panel.tab -eq "project" -and -not $p.panel.reviewing } 120 "the Project tab" | Out-Null
foreach ($t in @($others[2], $first)) {
    $done = Get-E2EDone watches
    Send-E2E open $t | Out-Null
    Wait-E2EDone watches $done 3
}
Send-E2E click "This Topic" | Out-Null
Wait-Follow $first
Assert-E2E ((Get-E2EState).pane.panel.id -eq $topicPanel) "the This Topic panel was not replaced while the Project tab showed"

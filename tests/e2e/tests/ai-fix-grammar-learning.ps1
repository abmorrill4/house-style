# Fix Grammar learns from the writer. A replacement ignored three times in a project is not offered there again. It replays
# the recording of ai-fix-grammar-suggestions.ps1, with that test's topic and sentence.
param($Fixture)
$saved = Join-Path $PSScriptRoot "ai-fix-grammar-suggestions.recording"
$served = Join-Path $env:HOUSESTYLE_E2E_OUT "recording"   # a copy, so the request log stays out of the checkout
Remove-Item $served -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item $saved $served -Recurse
if (-not ("ReplayGateway" -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot "..\media\ReplayGateway.cs") -ReferencedAssemblies System, System.Web.Extensions }
[ReplayGateway]::Stop()
[ReplayGateway]::Start(18081, "replay", $served, "")
$model = "openai/gpt-6-luna"   # part of each request, so the recording is for this model
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force -Settings @{ Provider = 1; BaseUrl = "http://127.0.0.1:18081"; Model = $model; FastModel = $model; DeepModel = $model; FixLearning = "local" }
$sentence = "You can see and recieve a balance. The list is empty. Select Save in 5 minutes."
$topic = Join-Path $run.Project "Content\alerts\fix-grammar-suggestions.htm"
[IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Fix grammar suggestions</title></head>
    <body>
        <h1>Fix grammar suggestions</h1>
        <p>$sentence</p>
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))
function Body { (Send-E2E bodyXml).value.xml }
function Reads([string]$Expected) { (Send-E2E acceptedText $Expected).value -like "*$Expected*" }
function Dialog { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Fix Grammar*" } }
function Click([string]$Button) { Send-E2E dialogClick $Button -Extra @{ title = "Fix Grammar" } | Out-Null }
function Rows { @((Dialog).buttons | Where-Object { $_.text -eq "Ignore" }).Count }
function Wait-Rows([string]$What) { Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.buttons | Where-Object { $_.text -eq "Ignore" -and $_.enabled } } } 180 $What | Out-Null }
# The click is answered before the window has closed, and a Ctrl+Z sent then is lost.
function Wait-Closed { Wait-Until { -not (Dialog) } 30 "the result window to close" | Out-Null }
function Undo([string]$To, [string]$What) {
    [System.Windows.Forms.SendKeys]::SendWait("^z")
    Wait-Until { (Body) -eq $To } 30 $What | Out-Null
}

Send-E2E open $topic | Out-Null
$before = Body
foreach ($round in 1..3) {
    Send-E2E select $sentence | Out-Null
    Invoke-RibbonMenu -Button "Rewrite" -Item "Fix Grammar"
    Wait-Rows "the list, time $round"
    Assert-E2E ((Rows) -eq 3) "time $round the list has all three fixes (rows: $(Rows))"
    Click "Ignore, 3 of 3"
    Click "Cancel"
    Wait-Closed
}
Send-E2E select $sentence | Out-Null
Invoke-RibbonMenu -Button "Rewrite" -Item "Fix Grammar"
Wait-Rows "the list after three times"
Assert-E2E ((Rows) -eq 2) "the fix ignored three times is not offered (rows: $(Rows))"
Save-E2EScreenshot "ai-fix-grammar-learned"
Click "Cancel"
Wait-Closed
Assert-E2E ((Body) -eq $before) "ignoring changes nothing"

$unused = [ReplayGateway]::Misses
[ReplayGateway]::Stop()
Assert-E2E ($unused -eq 0) "the answer came from the recording ($unused unanswered requests)"

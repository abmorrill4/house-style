# Fix Grammar learns from the writer. An ignored fix is not offered again when the writer checks again, and the choice is
# saved. That three ignores in different places stop a replacement for the project is covered by the unit tests. It
# replays the recording of ai-fix-grammar-suggestions.ps1, with that test's topic and sentence.
# Replay-only: it ignores a known fix and checks that it isn't offered again, so the answers must be the same on every run.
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
function Run-FixGrammar([string]$What) {
    Send-E2E select $sentence | Out-Null
    Invoke-RibbonMenu -Button "Rewrite" -Item "Fix Grammar"
    Wait-Rows $What
}
Run-FixGrammar "the list"
Assert-E2E ((Rows) -eq 3) "the list has all three fixes (rows: $(Rows))"
Click "Ignore, 3 of 3"
Click "Close"
Wait-Closed
$choices = Get-Content (Join-Path $run.AppData "fix-choices.json") -Raw | ConvertFrom-Json
Assert-E2E (@($choices.stopped.PSObject.Properties).Count -eq 1) "the ignored fix is saved"
foreach ($again in 1..2) {
    Run-FixGrammar "the list, check $again after ignoring"
    Assert-E2E ((Rows) -eq 2) "check $again does not offer the ignored fix (rows: $(Rows))"
    if ($again -lt 2) { Click "Close"; Wait-Closed }
}
Save-E2EScreenshot "ai-fix-grammar-learned"
Click "Close"
Wait-Closed
Assert-E2E ((Body) -eq $before) "ignoring changes nothing"

$unused = [ReplayGateway]::Misses
[ReplayGateway]::Stop()
Assert-E2E ($unused -eq 0) "the answer came from the recording ($unused unanswered requests)"

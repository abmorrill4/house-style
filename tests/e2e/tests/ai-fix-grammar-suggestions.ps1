# Fix Grammar's list. Every fix is one row, Change All makes them all as one step for Ctrl+Z, and each row is then changed or
# ignored on its own. The AI answer is replayed from ai-fix-grammar-suggestions.recording and was written by hand, because the
# test is about the window, not about what a live model says. After the prompt, the Google rules or the topic below change,
# RecordedAiTests (FlareAI.Integration.Tests) fails and names the new request. Copy it over the recording's request and rename
# that request's three files to its key.
# Replay-only: it checks how the Fix Grammar window behaves with known fixes, so the answers must be the same on every run.
param($Fixture)
$saved = Join-Path $PSScriptRoot "ai-fix-grammar-suggestions.recording"
$served = Join-Path $env:HOUSESTYLE_E2E_OUT "recording"   # a copy, so the request log stays out of the checkout
Remove-Item $served -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item $saved $served -Recurse
if (-not ("ReplayGateway" -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot "..\media\ReplayGateway.cs") -ReferencedAssemblies System, System.Web.Extensions }
[ReplayGateway]::Stop()
[ReplayGateway]::Start(18081, "replay", $served, "")
$model = "openai/gpt-6-luna"   # part of each request, so the recording is for this model
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force -Settings @{ Provider = 1; BaseUrl = "http://127.0.0.1:18081"; Model = $model; FastModel = $model; DeepModel = $model; FixLearning = "off"; FixChangeAll = "all" }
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
# A request with no saved answer never brings the list, so it is named at once instead of after the wait.
function Wait-Rows([string]$What) {
    Wait-Until {
        if ([ReplayGateway]::Misses) { throw "$([ReplayGateway]::Misses) AI request(s) had no recorded answer in ai-fix-grammar-suggestions.recording (see the top of this test)" }
        (Get-E2EState).dialogs | Where-Object { $_.buttons | Where-Object { $_.text -eq "Ignore" -and $_.enabled } }
    } 180 $What | Out-Null
}
# The click is answered before the window has closed, and a Ctrl+Z sent then is lost.
function Wait-Closed { Wait-Until { -not (Dialog) } 30 "the result window to close" | Out-Null }
function Undo([string]$To, [string]$What) {
    [System.Windows.Forms.SendKeys]::SendWait("^z")
    Wait-Until { (Body) -eq $To } 30 $What | Out-Null
}

Send-E2E open $topic | Out-Null
Send-E2E select $sentence | Out-Null
$before = Body
Invoke-RibbonMenu -Button "Rewrite" -Item "Fix Grammar"
Wait-Rows "the list of fixes"
Save-E2EScreenshot "ai-fix-grammar-list"
Assert-E2E ((Body) -eq $before) "nothing is changed before the writer chooses"
Assert-E2E ((Rows) -eq 3) "each fix is one row (rows: $(Rows))"
Assert-E2E (@((Dialog).text | Where-Object { $_ -like "Not shown (*" }).Count -eq 1) "what isn't offered is behind one link"

Click "Change All"
Wait-Closed
Assert-E2E (Reads "You must see and receive a balance. The list was empty. Select Save in 5 minutes.") "every listed fix is made"
Undo $before "one Ctrl+Z to take every fix back"

# Again, one row at a time.
Send-E2E select $sentence | Out-Null
Invoke-RibbonMenu -Button "Rewrite" -Item "Fix Grammar"
Wait-Rows "the list again"
# All three are Low, so they are listed in the order of the sentence, and the second is the misspelling.
Click "Change, 2 of 3"
Wait-Until { (Body) -ne $before } 30 "the first fix" | Out-Null
Assert-E2E (Reads "You can see and receive a balance. The list is empty.") "a row changes only its own words"
Assert-E2E ((Dialog).focus -eq "Change, 2 of 2") "the focus moves to the next row (focus: $((Dialog).focus))"
Save-E2EScreenshot "ai-fix-grammar-list-changed"
$first = Body
Click "Ignore, 1 of 2"
Assert-E2E ((Rows) -eq 1 -and (Body) -eq $first) "Ignore takes the row away and leaves the text"
Click "Change, 1 of 1"
Wait-Closed
Assert-E2E (Reads "You can see and receive a balance. The list was empty.") "the last fix is made and the window closes"
Undo $first "undo to take the last fix back"
Undo $before "undo to take the first fix back"

$unused = [ReplayGateway]::Misses
[ReplayGateway]::Stop()
Assert-E2E ($unused -eq 0) "the answer came from the recording ($unused unanswered requests)"

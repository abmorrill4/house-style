# Fix Grammar's result window with suggestions. Change All makes the corrections and leaves the window open, each suggestion
# is then changed or ignored on its own, and Ctrl+Z takes the changes back. The AI answer is replayed from
# ai-fix-grammar-suggestions.recording and was written by hand, because the test is about the window, not about what a live
# model says. After the prompt, the Google rules or the topic below change, RecordedAiTests (FlareAI.Integration.Tests)
# fails and names the new request. Copy it over the recording's request and rename that request's three files to its key.
param($Fixture)
$saved = Join-Path $PSScriptRoot "ai-fix-grammar-suggestions.recording"
$served = Join-Path $env:HOUSESTYLE_E2E_OUT "recording"   # a copy, so the request log stays out of the checkout
Remove-Item $served -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item $saved $served -Recurse
if (-not ("ReplayGateway" -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot "..\media\ReplayGateway.cs") -ReferencedAssemblies System, System.Web.Extensions }
[ReplayGateway]::Stop()
[ReplayGateway]::Start(18081, "replay", $served, "")
$model = "openai/gpt-6-luna"   # part of each request, so the recording is for this model
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force -Settings @{ Provider = 1; BaseUrl = "http://127.0.0.1:18081"; Model = $model; FastModel = $model; DeepModel = $model }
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
function Buttons { @((Dialog).buttons | ForEach-Object { $_.text }) }
function Click([string]$Button) { Send-E2E dialogClick $Button -Extra @{ title = "Fix Grammar" } | Out-Null }
# The click is answered before the window has closed, and a Ctrl+Z sent then is lost.
function Close-Result { Click "Close"; Wait-Until { -not (Dialog) } 30 "the result window to close" | Out-Null }

Send-E2E open $topic | Out-Null
Send-E2E select $sentence | Out-Null
$before = Body
Invoke-RibbonMenu -Button "Rewrite" -Item "Fix Grammar"
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.buttons | Where-Object { $_.text -eq "Ignore" -and $_.enabled } } } 180 "the result window's suggestions" | Out-Null
Save-E2EScreenshot "ai-fix-grammar-suggestions"
Assert-E2E ((Body) -eq $before) "nothing is changed before the writer chooses"

Assert-E2E (@((Dialog).text) -contains "Left out") "what was left out has its own group"

Click "Change All"   # the corrections
Wait-Until { (Body) -ne $before } 30 "the correction" | Out-Null
Assert-E2E (Reads "You can see and receive a balance. The list is empty. Select Save in 5 minutes.") "only the correction is made"
$corrected = Body
# Each row shows its sentence as it now reads, the replaced word right before the new one.
$rows = @((Dialog).marked)
Assert-E2E ($rows -contains "You canmust see and receive a balance.") "the row reads the corrected sentence (rows: $($rows -join ' | '))"
Assert-E2E ((Dialog).focus -eq "Change, suggestion 1 of 2") "the focus is on the first suggestion (focus: $((Dialog).focus))"
Save-E2EScreenshot "ai-fix-grammar-suggestions-corrected"

Click "Change"   # the first suggestion, now that the corrections are made
Wait-Until { (Body) -ne $corrected } 30 "the suggestion" | Out-Null
Assert-E2E (Reads "You must see and receive a balance. The list is empty. Select Save in 5 minutes.") "the first suggestion is made"
Assert-E2E ((Dialog).focus -eq "Change, suggestion 1 of 1") "the focus moves to the next suggestion (focus: $((Dialog).focus))"
$suggested = Body
Click "Change"   # the last suggestion
Wait-Until { (Body) -ne $suggested } 30 "the last suggestion" | Out-Null
Assert-E2E (@((Dialog).text) -contains "Left out") "the window stays open with what was left out after the last suggestion"
Assert-E2E ((Buttons) -notcontains "Change All" -and (Dialog).focus -eq "Close") "with no suggestions left the focus is on Close (focus: $((Dialog).focus))"
Save-E2EScreenshot "ai-fix-grammar-suggestions-done"
Close-Result

[System.Windows.Forms.SendKeys]::SendWait("^z")
Wait-Until { (Body) -eq $suggested } 30 "undo to take the last suggestion back" | Out-Null
[System.Windows.Forms.SendKeys]::SendWait("^z")
Wait-Until { (Body) -eq $corrected } 30 "undo to take the first suggestion back" | Out-Null
[System.Windows.Forms.SendKeys]::SendWait("^z")
Wait-Until { (Body) -eq $before } 30 "undo to take the correction back" | Out-Null

# Again, with a suggestion's Change first: it makes only its own change, and the other one is ignored.
Send-E2E select $sentence | Out-Null
Invoke-RibbonMenu -Button "Rewrite" -Item "Fix Grammar"
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.buttons | Where-Object { $_.text -eq "Ignore" -and $_.enabled } } } 180 "the suggestions again" | Out-Null
Click "Change, suggestion 1 of 2"
Wait-Until { (Body) -ne $before } 30 "the suggestion" | Out-Null
Assert-E2E (Reads "You must see and recieve a balance.") "the correction is left for Change All"
Assert-E2E (@((Dialog).text) -notcontains "Corrections made" -and (Buttons) -contains "Change All") "Change All is still there (labels: $(((Dialog).text) -join ' | '))"
Click "Ignore"
Assert-E2E ((Dialog).focus -eq "Close") "after the last Ignore the focus is on Close (focus: $((Dialog).focus))"
Close-Result
[System.Windows.Forms.SendKeys]::SendWait("^z")
Wait-Until { (Body) -eq $before } 30 "undo to take the suggestion back" | Out-Null

$unused = [ReplayGateway]::Misses
[ReplayGateway]::Stop()
Assert-E2E ($unused -eq 0) "the answer came from the recording ($unused unanswered requests)"

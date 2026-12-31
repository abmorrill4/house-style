# Topic Metadata writes the description into the open topic (#574): Add to Topic, Put Back, Change, Undo and Redo. Nothing is
# saved until the writer saves. The saved topic has one head and one description tag, and a build carries it.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force
$topic = Join-Path $run.Project "Content\alerts\description.htm"
[IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Balance alerts</title></head>
    <body>
        <h1>Balance alerts</h1>
        <p>Turn on a balance alert in <MadCap:variable name="General.ProductName" /> to get a message when your balance is low.</p>
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))

$first = "Get a message from [%=General.ProductName%] when your balance is low."
$second = "Set up a low balance alert."
function Saved { [IO.File]::ReadAllText($topic) }
function Tags { [regex]::Matches((Saved), '<meta\s[^>]*name="description"[^>]*>').Count }
function Save { Send-E2E save | Out-Null; Start-Sleep -Seconds 1 }
function Press([string]$Keys) { [System.Windows.Forms.SendKeys]::SendWait($Keys); Start-Sleep -Seconds 1; Save }

function Open-Metadata([string]$Button) {
    Invoke-Ribbon "Topic Metadata"
    Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.buttons | Where-Object { $_.text -eq $Button -and $_.enabled } } } 180 "Topic Metadata's $Button" | Out-Null
}
function Dialog-Click([string]$Button) { Send-E2E dialogClick $Button -Extra @{ title = "Topic Metadata" } | Out-Null; Start-Sleep -Seconds 1 }
# The head as the editor holds it now, saved or not.
function Assert-Head([string]$Text, [string]$What) {
    $head = (Send-E2E headXml).value.xml
    Assert-E2E ($head.Contains("content=`"$Text`"")) "${What}: $head"
}
function Dialog-Type([string]$Text) { Send-E2E dialogType $Text -Extra @{ title = "Topic Metadata"; name = "New description" } | Out-Null }

Send-E2E open $topic | Out-Null

# A topic with no description: Add to Topic, and Put Back takes it out again.
Open-Metadata "Add to Topic"
Dialog-Type $first
Dialog-Click "Add to Topic"
Assert-E2E ((Tags) -eq 0) "nothing is saved for the writer"
Assert-Head $first "Add to Topic wrote the description"
Save-E2EScreenshot "ai-description-added"
Dialog-Click "Put Back"
Dialog-Click "Close"
Save
Assert-E2E ((Tags) -eq 0) "Put Back took the description out"

# Add it, then Undo and Redo.
Open-Metadata "Add to Topic"
Dialog-Type $first
Dialog-Click "Add to Topic"
Dialog-Click "Close"
Save
Assert-E2E ((Tags) -eq 1) "one description tag"
Assert-E2E ([regex]::Matches((Saved), '<head[\s>]').Count -eq 1) "one head element"
Assert-E2E ((Saved).Contains("content=`"$first`"")) "the variable is stored by name: $(Saved)"
Assert-E2E (-not ((Saved) -match "MadCap:change")) "the description is not a tracked change"
Press "^z"
Assert-E2E ((Tags) -eq 0) "Undo takes it out"
Press "^y"
Assert-E2E ((Tags) -eq 1) "Redo puts it back"

# A topic with a description: Change replaces it, and Put Back returns the old one.
Open-Metadata "Change"
Dialog-Type $second
Dialog-Click "Change"
Save-E2EScreenshot "ai-description-changed"
Assert-Head $second "Change wrote the new description"
Dialog-Click "Put Back"
Dialog-Click "Close"
Save
Assert-E2E ((Tags) -eq 1) "still one description tag"
Assert-E2E ((Saved).Contains("content=`"$first`"")) "Put Back returned the old description"

# The build carries it.
$copy = "$($run.Project)-build"
Copy-Item $run.Project $copy -Recurse
$madbuild = Join-Path (Split-Path (Get-Process Flare | Select-Object -First 1).Path) "madbuild.exe"
$log = & $madbuild -project (Join-Path $copy "DigitalBanking.flprj") -target HTML5 | Out-String
Assert-E2E ($log -like "*Output generated*") "the project builds (madbuild: $log)"
$page = Get-ChildItem (Join-Path $copy "Output") -Recurse -Filter description.htm | Select-Object -First 1
Assert-E2E ($null -ne $page) "the topic is in the output"
Assert-E2E ([IO.File]::ReadAllText($page.FullName) -match "Get a message from Acme Online Banking when your balance is low\.") "the output has the description"
Remove-Item $copy -Recurse -Force -ErrorAction SilentlyContinue

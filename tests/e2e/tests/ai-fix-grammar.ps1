# Fix Grammar (#573) from the ribbon's Rewrite arrow and from the right-click Rewrite menu. Each run corrects a paragraph as
# a tracked change, and Ctrl+Z takes it back. The last paragraph has ten everyday errors and must read exactly right.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force -Settings @{ FixChangeAll = "all" }
$topic = Join-Path $run.Project "Content\alerts\fix-grammar.htm"
# definately, a email, the the, This are, doesnt, seperate, can views, larger then, a space before the period, acount
$many = "You will definately get a email when the the report is ready. This are the new payments. The portal doesnt keep a seperate copy. You can views it here. The file is larger then the limit . Select the acount to continue."
[IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Fix grammar</title></head>
    <body>
        <h1>Fix grammar</h1>
        <p>You will recieve your account balance.</p>
        <p>This are the recent payments.</p>
        <p>$many</p>
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))

$auto = New-Object FlaUI.UIA3.UIA3Automation
function Body { (Send-E2E bodyXml).value.xml }

# The editor's right-click menu is a popup of Flare's process.
function Find-MenuItem([string]$Name) {
    $cf = $auto.ConditionFactory
    Wait-Until {
        $hit = $null
        foreach ($p in @(Get-Process Flare -ErrorAction SilentlyContinue)) {
            foreach ($top in @($auto.GetDesktop().FindAllChildren($cf.ByProcessId($p.Id)))) {
                if (-not $hit) { $hit = $top.FindFirstDescendant($cf.ByName($Name)) }
            }
        }
        $hit
    } 15 "the menu item $Name"
}

function Approve-Change([string]$Expected) {
    Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.buttons | Where-Object { $_.text -eq "Change All" -and $_.enabled } } } 180 "the result window's Change All" | Out-Null
    Save-E2EScreenshot "ai-fix-grammar-result"
    $before = Body
    Send-E2E dialogClick "Change All" -Extra @{ title = "Fix Grammar" } | Out-Null
    Wait-Until { (Body) -ne $before } 30 "the paragraph to change" | Out-Null
    # A fix the window leaves in its list keeps it open.
    try { Send-E2E dialogClick "Close" -Extra @{ title = "Fix Grammar" } | Out-Null } catch { }
    # The click is answered before the window has closed, and a Ctrl+Z sent then is lost.
    Wait-Until { -not ((Get-E2EState).dialogs | Where-Object { $_.title -like "*Fix Grammar*" }) } 30 "the result window to close" | Out-Null
    Assert-E2E ((Body) -match "MadCap:change") "the correction is a tracked change"
    # A * in the expected text stands for what may differ, and the block is found by the words before it.
    Assert-E2E ((Send-E2E acceptedText $Expected.Split("*")[0]).value -like "*$Expected*") "the paragraph reads: $Expected"
    [System.Windows.Forms.SendKeys]::SendWait("^z")
    Wait-Until { (Body) -eq $before } 30 "undo to take the correction back" | Out-Null
}

Send-E2E open $topic | Out-Null

$first = "You will recieve your account balance."
Send-E2E select $first | Out-Null
Invoke-RibbonMenu -Button "Rewrite" -Item "Fix Grammar"
Approve-Change "will receive"

$second = "This are the recent payments."
Send-E2E select $second | Out-Null
[System.Windows.Forms.SendKeys]::SendWait("+{F10}")
(Find-MenuItem "House Style: Rewrite").Click()
(Find-MenuItem "Fix Grammar").Click()
Approve-Change "These are"
Save-E2EScreenshot "ai-fix-grammar"

Send-E2E select $many | Out-Null
Invoke-RibbonMenu -Button "Rewrite" -Item "Fix Grammar"
# The space before the period is a row only when the model agrees, so it may stay.
Approve-Change "You will definitely get an email when the report is ready. These are the new payments. The portal doesn't keep a separate copy. You can view it here. The file is larger than the limit*. Select the account to continue."

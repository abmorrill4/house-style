# A change to text that is already selected goes through, with Track Changes on (#550). Selecting an issue selects its text, and
# Flare's search goes on from the selection, so Change said "Applied 0 of 1" on a numbered step. A numbered step, a table cell, a
# nested step and a paragraph are each selected and changed, then Ask AI > Make a change rewrites a selected step. The result
# window's Change and Cancel stand apart (#552).
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force
$topic = Join-Path $run.Project "Content\alerts\selected-text.htm"
[IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Selected text</title></head>
    <body>
        <h1>Selected text</h1>
        <p>Check the balance in the paragraph.</p>
        <ol><li>Open the menu.</li><li>Check the details on the screen.</li></ol>
        <ul><li>First.<ul><li>Check the nested item.</li></ul></li></ul>
        <table><tbody><tr><td><p>Check the table cell.</p></td></tr></tbody></table>
        <ol><li>Check the amount before you pay.</li></ol>
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))

$auto = New-Object FlaUI.UIA3.UIA3Automation
function Flare { @($auto.GetDesktop().FindAllChildren() | Where-Object { $_.Name -like "* - MadCap Flare*" })[0] }
function TrackButton {
    $review = $auto.ConditionFactory.ByName("Review").And($auto.ConditionFactory.ByControlType([FlaUI.Core.Definitions.ControlType]::TabItem))
    (Flare).FindFirstDescendant($review).Patterns.SelectionItem.Pattern.Select()
    Wait-Until { (Flare).FindFirstDescendant($auto.ConditionFactory.ByName("Track Changes")) } 15 "the Track Changes button"
}
function Body { (Send-E2E bodyXml).value.xml }

Send-E2E open $topic | Out-Null
$button = TrackButton
if ("$($button.Patterns.Toggle.Pattern.ToggleState)" -ne "On") { $button.Click(); Start-Sleep -Seconds 1 }
try {
    foreach ($line in "Check the balance in the paragraph.", "Check the details on the screen.", "Check the nested item.", "Check the table cell.") {
        $before = Body
        Send-E2E select $line | Out-Null                             # as selecting the issue in the pane does
        Send-E2E replace $line -Extra @{ text = $line.Replace("Check", "Read") } | Out-Null
        $after = Body
        Assert-E2E ($after -ne $before -and $after -match "MadCap:change") "the selected text changed as a tracked change: $line"
    }

    $step = "Check the amount before you pay."
    Send-E2E select $step | Out-Null
    Invoke-Ribbon "Ask AI"
    Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Ask AI*" } } 30 "the Ask AI box" | Out-Null
    Send-E2E dialogClick "Make a change" -Extra @{ title = "Ask AI" } | Out-Null
    Send-E2E dialogType "Replace the word Check with Confirm. Change nothing else." -Extra @{ title = "Ask AI"; name = "Instruction" } | Out-Null
    Send-E2E dialogClick "Run" -Extra @{ title = "Ask AI" } -NoWait
    Wait-Until { $d = (Get-E2EState).dialogs | Where-Object { $_.buttons | Where-Object { $_.text -eq "Change" -and $_.enabled } }; $d } 180 "the result window's Change" | Out-Null
    Save-E2EScreenshot "ai-rewrite-selected-text-result"
    $change = (Send-E2E dialogBounds "Change" -Extra @{ title = "Ask AI" }).value
    $cancel = (Send-E2E dialogBounds "Cancel" -Extra @{ title = "Ask AI" }).value
    Assert-E2E ($cancel.x - ($change.x + $change.width) -ge 4) "Change and Cancel stand apart (Change ends at $($change.x + $change.width), Cancel starts at $($cancel.x))"
    $before = Body
    Send-E2E dialogClick "Change" -Extra @{ title = "Ask AI" } | Out-Null
    Wait-Until { (Body) -ne $before } 30 "the step to change" | Out-Null
    Assert-E2E ((Send-E2E acceptedText "before you pay").value -like "*Confirm the amount*") "the numbered step reads Confirm"
    Save-E2EScreenshot "ai-rewrite-selected-text"
}
finally {
    # Flare remembers Track Changes: leave it off for the next test.
    $button = TrackButton
    if ($button -and "$($button.Patterns.Toggle.Pattern.ToggleState)" -eq "On") { $button.Click() }
}

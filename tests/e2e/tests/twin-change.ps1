# Identical list items, identical paragraphs and the same sentence twice in one paragraph (#535): Change on the second issue
# changes the second place as one tracked change that one Ctrl+Z takes out, and the first issue's Change then changes the
# first. Flare's search passes over an element it has selected whole, so only real Flare shows where the change lands.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$sentence = "Always utilize the History page."
$cases = [ordered]@{
    "steps"      = "<ol><li>$sentence</li><li>$sentence</li></ol>"
    "paragraphs" = "<p>$sentence</p><p>$sentence</p>"
    "sentences"  = "<p>$sentence $sentence</p>"
}
function Keys([string]$k) { [System.Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 800 }
function Body { (Send-E2E bodyXml).value.xml }
function Rows { @((Get-E2EState).pane.panel.rows) }
function Intact([string]$xml) { ([regex]::Matches($xml, [regex]::Escape($sentence))).Count }
function Change-Issue([int]$Nth, [string]$Case) {
    $rows = Rows
    # Only the open ones: a changed issue keeps its row, with a check mark.
    $at = @(0..($rows.Count - 1) | Where-Object { $rows[$_].excerpt -eq "utilize" -and $rows[$_].text -notlike "*$([char]0x2713)*" })
    Assert-E2E ($at.Count -ge 1) "$Case has an open utilize issue (rows: $(($rows.text) -join ' | '))"
    Send-E2E rowMenu "(select only)" -Extra @{ index = $at[[Math]::Min($Nth, $at.Count - 1)] } | Out-Null
    Start-Sleep -Seconds 1
    Save-E2EScreenshot "twin-change-$Case-selected"
    $before = Body
    Send-E2E click "Change" | Out-Null
    Wait-Until { (Body) -ne $before } 30 "$Case to change" | Out-Null
    Save-E2EScreenshot "twin-change-$Case-after"
}

foreach ($case in $cases.Keys) {
    $topic = Join-Path $run.Project "Content\alerts\twin-$case.htm"
    [IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Twins</title></head>
    <body>
        <h1>Twins</h1>
        $($cases[$case])
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))
    Send-E2E open $topic | Out-Null
    Start-Sleep -Seconds 1
    Invoke-Ribbon "Lint Topic"
    Wait-PaneDone | Out-Null
    $original = Body

    Change-Issue 1 $case
    $second = Body
    Assert-E2E ((Intact $second) -eq 1) "$case changes one of the two: $second"
    Assert-E2E ($second.IndexOf($sentence) -lt $second.IndexOf("MadCap:change")) "$case changes the second one: $second"
    Keys "^z"
    Assert-E2E ((Body) -eq $original) "$case is restored by one Ctrl+Z: $(Body)"
    Wait-Until { @(Rows | Where-Object { $_.excerpt -eq "utilize" }).Count -eq 2 } 30 "$case to have both issues back" | Out-Null

    Change-Issue 1 $case
    Change-Issue 0 $case
    Assert-E2E ((Intact (Body)) -eq 0) "$case changes both, one after the other: $(Body)"
    Keys "^z"
    Keys "^z"
    Assert-E2E ((Body) -eq $original) "$case is restored by two Ctrl+Z: $(Body)"
}

# #535's own case: the same spacing issue after each of two bold words.
$topic = Join-Path $run.Project "Content\alerts\twin-spacing.htm"
[IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Twins</title></head>
    <body>
        <h1>Twins</h1>
        <p><b>Start</b>.  Then open it. <b>Next</b>.  Then close it.</p>
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))
Send-E2E open $topic | Out-Null
Start-Sleep -Seconds 1
Invoke-Ribbon "Lint Topic"
Wait-PaneDone | Out-Null
$original = Body
$rows = Rows
$at = @(0..($rows.Count - 1) | Where-Object { $rows[$_].rule -like "Google.Periods*" })
Assert-E2E ($at.Count -eq 2) "two spacing issues (rows: $(($rows.text) -join ' | '))"
Send-E2E rowMenu "(select only)" -Extra @{ index = $at[1] } | Out-Null
Start-Sleep -Seconds 1
Send-E2E click "Change" | Out-Null
Wait-Until { (Body) -ne $original } 30 "the second spacing issue to change" | Out-Null
Save-E2EScreenshot "twin-change-spacing-after"
$after = Body
Assert-E2E ($after.IndexOf("Next") -lt $after.IndexOf("MadCap:change")) "the change is after the second bold word: $after"
Keys "^z"
Assert-E2E ((Body) -eq $original) "one Ctrl+Z restores it: $(Body)"

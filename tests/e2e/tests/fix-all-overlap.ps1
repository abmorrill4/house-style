# Fix All when two changes share words ("Please u" to "U" and "utilize" to "use"). One of the two is made, the pane says that
# the other is left, and one Ctrl+Z brings the text back. Flare lists the words an operation deletes only when the operation
# ends, so only real Flare shows that no change is written into words the same operation has just deleted.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$cases = [ordered]@{
    "sentences" = @{ Body = "<p>Please utilize it. Please utilize it.</p>"; Reads = "Please use it. Please use it."; Left = 2 }
    "one"       = @{ Body = "<p>Please utilize it.</p>"; Reads = "Please use it."; Left = 1 }
    "allow"     = @{ Body = "<p>Then click on Allow. Please click on Allow.</p>"; Reads = "Then click Allow. Please click Allow."; Left = 1 }
}
function Keys([string]$k) { [System.Windows.Forms.SendKeys]::SendWait($k) }   # each use waits for what the keys do
function Body { (Send-E2E bodyXml).value.xml }

foreach ($case in $cases.Keys) {
    $topic = Join-Path $run.Project "Content\alerts\overlap-$case.htm"
    [IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Overlap</title></head>
    <body>
        <h1>Overlap</h1>
        $($cases[$case].Body)
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))
    Send-E2E open $topic | Out-Null
    Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules Only"
    Wait-PaneDone 300 | Out-Null
    $original = Body
    Send-E2E click "Fix All" | Out-Null
    Wait-Until { (Body) -ne $original } 30 "$case to change" | Out-Null
    $status = (Get-E2EState).pane.panel.status
    Save-E2EScreenshot "fix-all-overlap-$case"
    $reads = (Send-E2E acceptedText "Please").value.text
    Assert-E2E ($reads -eq $cases[$case].Reads) "$case reads '$($cases[$case].Reads)' (reads '$reads': $(Body))"
    Assert-E2E ($status -match "shares? words with (another change|other changes)") "$case says that a change was left out (status: $status)"
    Assert-E2E ($status -notmatch "No issues found") "$case doesn't say that nothing is left (status: $status)"
    $fixed = Body
    Keys "^z"
    Wait-Until { (Body) -eq $original } 15 "one Ctrl+Z to restore $case" | Out-Null
    Keys "^y"
    Wait-Until { (Body) -eq $fixed } 15 "Ctrl+Y to bring the changes back in $case" | Out-Null
    $reads = (Send-E2E acceptedText "Please").value.text
    Assert-E2E ($reads -eq $cases[$case].Reads) "$case reads the same after Ctrl+Y (reads '$reads')"
    Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules Only"
    $rows = @((Wait-PaneDone 300).pane.panel.rows | Where-Object { $_.excerpt -like "Please*" })
    Assert-E2E ($rows.Count -eq $cases[$case].Left) "the next lint lists what was left in $case (rows: $(($rows.text) -join ' | '))"
}

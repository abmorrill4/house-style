# Fix All when two changes share words ("Please u" to "U" and "utilize" to "use"). One of the two is made, the pane says that
# the other may be left, and one Ctrl+Z brings the text back. Flare lists the words an operation deletes only when the operation
# ends, so only real Flare shows that no change is written into words the same operation has just deleted.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$cases = [ordered]@{
    "sentences" = @{ Body = "<p>Please utilize it. Please utilize it.</p>"; Reads = "Please use it. Please use it."; Left = 2 }
    "one"       = @{ Body = "<p>Please utilize it.</p>"; Reads = "Please use it."; Left = 1 }
    "no-change" = @{ Body = "<p>Please click here for more topics.</p>"; Reads = "Click here for more topics."; Left = 1; Alone = $true }   # "click here" has no automatic change
    "allow"     = @{ Body = "<p>Then click on Allow. Please click on Allow.</p>"; Reads = "Then click Allow. Please click Allow."; Left = 1 }
}
function Keys([string]$k) { [System.Windows.Forms.SendKeys]::SendWait($k) }   # each use waits for what the keys do
# The paragraph as it reads once the changes are accepted, found by its last words.
function Reads([string]$case) { (Send-E2E acceptedText (($cases[$case].Reads -split " ")[-1])).value.text }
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
    $checks = Get-E2EDone edits
    Send-E2E click "Fix All" | Out-Null
    Wait-Until { (Body) -ne $original } 30 "$case to change" | Out-Null
    $status = Wait-Until { $t = (Get-E2EState).pane.panel.status; if ($t -match "Made \d+ tracked change") { $t } } 30 "the pane to say what was made in $case"
    Save-E2EScreenshot "fix-all-overlap-$case"
    $reads = Reads $case
    Assert-E2E ($reads -eq $cases[$case].Reads) "$case reads '$($cases[$case].Reads)' (reads '$reads': $(Body))"
    Assert-E2E ($status -match "^$($cases[$case].Left) issues? may be left") "$case says that an issue may be left (status: $status)"
    # A second after the change the pane looks at the topic again. By then Flare has listed the deleted words, and the pane must
    # not take that for the writer's own edit ("You fixed 2 issues", with a check mark on the row that is left).
    Wait-E2EDone edits $checks
    $pane = (Get-E2EState).pane.panel
    Save-E2EScreenshot "fix-all-overlap-$case-settled"
    Assert-E2E ($pane.status -eq $status) "$case still says the same after the pane's own check (status: $($pane.status), before: $status)"
    $may = @($pane.rows | Where-Object { -not $_.heading -and $_.text -match "^\S+ \u26A0" })
    Assert-E2E ($may.Count -eq $cases[$case].Left) "$case keeps the $($cases[$case].Left) row(s) that may be left, not marked as fixed (rows: $(($pane.rows.text) -join ' | '))"
    if (-not $cases[$case].Alone) { Assert-E2E ($status -match "shares? words with (another change|other changes)") "$case says why a change wasn't made (status: $status)" }
    Assert-E2E ($status -notmatch "No issues found") "$case doesn't say that nothing is left (status: $status)"
    $fixed = Body
    Keys "^z"
    Wait-Until { (Body) -eq $original } 15 "one Ctrl+Z to restore $case" | Out-Null
    Keys "^y"
    Wait-Until { (Body) -eq $fixed } 15 "Ctrl+Y to bring the changes back in $case" | Out-Null
    $reads = Reads $case
    Assert-E2E ($reads -eq $cases[$case].Reads) "$case reads the same after Ctrl+Y (reads '$reads')"
    Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules Only"
    # The rows from before are still listed until the lint is done, so this waits for the new list: only what was left, with no
    # row marked as changed or as "text changed".
    $left = $cases[$case].Left
    Wait-Until {
        $pane = (Get-E2EState).pane.panel
        $rows = @($pane.rows | Where-Object { -not $_.heading })
        -not $pane.reviewing -and $rows.Count -eq $left -and @($rows | Where-Object { $_.text -match "^\S+ [\u2713\u26A0]" }).Count -eq 0
    } 60 "the next lint to list the $left issue(s) left in $case" | Out-Null
}

# Each kind of rule from the Add Rule window: the preview, Add Rule, then Lint Topic shows the issue at the level chosen.
# A rule limited to a condition tag fires only in tagged text, in a topic with unsaved changes too. Then Edit Rule and
# Delete Rule in Rules change only that rule.
param($Fixture)
Add-Type -AssemblyName System.Windows.Forms
$guide = Join-Path (Get-E2ERoot) ("guide-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
New-Item -ItemType Directory -Force (Join-Path $guide "Content\Resources\StyleGuide") | Out-Null
Set-Content (Join-Path $guide "Team.flprj") "<CatapultProject />"
$rules = Join-Path $guide "Content\Resources\StyleGuide\From-our-content.htm"

$run = Start-FlareE2E -Fixture $Fixture -Force -Settings @{ StyleLayers = $guide }
$topic = Join-Path $run.Project "Content\add-rule-kinds.htm"
Set-Content $topic -Encoding UTF8 -Value @'
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd"><head><title>Gadgets</title></head><body><h1>Gadgets</h1>
<p>Please frobnitz the gadget.</p>
<p>Open the WidgetHub page.</p>
<p>Open the widgethub page.</p>
<p>The box weighs 42 zorks.</p>
<p MadCap:conditions="Default.Print">Keep the printgadget receipt.</p>
<p>Keep the printgadget box.</p>
</body></html>
'@
Send-E2E open $topic | Out-Null

function Window([string]$like) { (Get-E2EState).dialogs | Where-Object { $_.title -like $like } }
function Box($d, [string]$name) { @($d.boxes | Where-Object { $_.name -eq $name })[0].text }
function Fill([string]$name, [string]$text) { Send-E2E dialogType $text -Extra @{ title = "Add Rule"; name = $name } | Out-Null }
function Open-AddRule([string]$kind) {
    Invoke-Ribbon "Add Rule"
    Wait-Until { Window "*Add Rule" } 30 "the Add Rule window" | Out-Null
    Fill "What the rule does" $kind
}
function Preview([string]$like) {
    Wait-Until { $d = Window "*Add Rule"; if ((Box $d "Preview") -like $like) { $d } } 90 "a preview like $like"
}
function Add-It([string]$shot) {
    Save-E2EScreenshot $shot
    Write-Host "   $shot preview: $((Box (Window '*Add Rule') 'Preview') -replace '\s+', ' ')"
    Send-E2E dialogClick "Add Rule" -Extra @{ title = "Add Rule" } -NoWait
    Confirm-MessageBox "Add Rule" "OK"
    Wait-Until { -not (Window "*Add Rule") } 30 "Add Rule to close" | Out-Null
}
$script:last = $null
function Lint-Topic {
    Invoke-Ribbon "Lint Topic"
    $p = Wait-Until { $s = Wait-PaneDone; if ($s.pane.panel.id -ne $script:last) { $s.pane.panel } } 180 "a new Lint Topic result"
    $script:last = $p.id
    return $p
}
function Hits($p, [string]$word) { @($p.rows | Where-Object { -not $_.heading -and $_.excerpt -like "*$word*" -and $_.layer -eq (Split-Path $guide -Leaf) }) }

# A word or phrase, as an Error.
Open-AddRule "Use a different word"
Fill "Words or phrases to avoid" "frobnitz"
Fill "Use instead" "adjust"
Fill "Level" "Error"
Fill "Reason" "Say what the reader does."
Fill "Bad example" "Frobnitz the limit."
Fill "Good example" "Adjust the limit."
Preview "Finds 1 *" | Out-Null
Add-It "kind-1-word"

# A term.
Open-AddRule "Write a term"
Fill "Write it like this" "WidgetHub"
Fill "Level" "Warning"
Fill "Reason" "It is the product's name."
Fill "Bad example" "Open widgethub."
Fill "Good example" "Open WidgetHub."
Preview "Finds *" | Out-Null
Add-It "kind-2-term"

# A guideline: only the AI review checks it, so the preview says so and nothing is counted.
Open-AddRule "Follow a guideline"
Fill "Rule" "Start a step with the action."
Fill "Reason" "Readers scan for the verb."
Fill "Bad example" "The button should be selected."
Fill "Good example" "Select the button."
$d = Preview "*AI*"
Add-It "kind-3-guideline"

# A pattern, as a Suggestion.
Open-AddRule "Match a pattern"
Fill "Pattern" "\b\d+ zorks\b"
Fill "Level" "Suggestion"
Fill "Reason" "Use metric units."
Fill "Bad example" "It is 3 zorks."
Fill "Good example" "It is 3 kilograms."
Preview "Finds 1 *" | Out-Null
Add-It "kind-4-pattern"

# A word rule limited to a condition tag. The checklist lists the project's tags.
Open-AddRule "Use a different word"
Fill "Words or phrases to avoid" "printgadget"
Fill "Use instead" "printer"
Fill "Reason" "Printed copies use the plain word."
Fill "Bad example" "Use the printgadget."
Fill "Good example" "Use the printer."
Send-E2E dialogClick "Topics with these condition tags" -Extra @{ title = "Add Rule" } | Out-Null
Start-Sleep 1
$list = Send-E2E dialogBounds "Condition tags" -Extra @{ title = "Add Rule" }
Write-Host "   condition tag list: $($list | ConvertTo-Json -Compress -Depth 4)"
$r = $list.value
[FlaUI.Core.Input.Mouse]::Click([System.Drawing.Point]::new($r.x + 9, $r.y + 9))
Preview "Finds 1 *" | Out-Null
# At its opening size the whole window shows, with the tag list open too: the preview is not cut off by the buttons.
$found = (Send-E2E dialogBounds "Preview" -Extra @{ title = "Add Rule" }).value
$ok = (Send-E2E dialogBounds "Add Rule" -Extra @{ title = "Add Rule" }).value
Assert-E2E (($found.y + $found.height) -le $ok.y) "the preview is fully visible (preview ends at $($found.y + $found.height), buttons start at $($ok.y))"
$top = (Send-E2E dialogBounds "What the rule does" -Extra @{ title = "Add Rule" }).value
Assert-E2E (($ok.y + $ok.height - $top.y) -le 600) "the window stays compact with the tag list open ($($ok.y + $ok.height - $top.y) px from the first field to the buttons)"
Assert-E2E ($found.height -ge 40) "the preview keeps a few lines with the tag list open ($($found.height) px)"
Add-It "kind-5-tagged"
Write-Host "   guide topic: $((Get-Content $rules -Raw) -replace '\s+', ' ')"

$p = Lint-Topic
Save-E2EScreenshot "kinds-lint"
$rows = @($p.rows | Where-Object { -not $_.heading })
$rows | ForEach-Object { Write-Host "   row: $($_.text) | $($_.excerpt) | $($_.source)" }
$mark = @{ Error = [string][char]0x2716; Warning = [string][char]0x25B2 }
Assert-E2E (@(Hits $p "frobnitz").Count -eq 1) "the word rule fires once"
Assert-E2E (@(Hits $p "widgethub").Count -eq 1) "the term rule fires on the lower-case spelling only"
Assert-E2E (@(Hits $p "zorks").Count -eq 1) "the pattern rule fires once"
Assert-E2E (@(Hits $p "printgadget").Count -eq 1) "the tagged rule fires only in the tagged paragraph"

# The same in text that isn't saved yet.
Send-E2E insertRaw '<p xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd" MadCap:conditions="Default.Print">Fold the printgadget label.</p><p>Fold the printgadget lid.</p>' -Extra @{ after = "Keep the printgadget box." } | Out-Null
$p = Lint-Topic
Assert-E2E (@(Hits $p "printgadget").Count -eq 2) "the tagged rule fires in the unsaved tagged paragraph, not the untagged one (got $(@(Hits $p 'printgadget').Count))"
Assert-E2E ((Get-Content $topic -Raw) -notlike "*Fold the*") "the topic was not saved"

# Edit Rule and Delete Rule change only their rule.
$before = Get-Content $rules -Raw
Send-E2E command "rules" -NoWait
Wait-Until { $d = Window "*Rules"; $d -and @($d.rows).Count } 60 "the Rules window" | Out-Null
Send-E2E dialogType "frobnitz" -Extra @{ title = "Rules"; name = "Search rules" } | Out-Null
Start-Sleep 2
Write-Host "   rules rows: $(((Window '*Rules').rows | ForEach-Object { $_.text }) -join ' | ')"
Send-E2E dialogSelect -Extra @{ title = "Rules"; text = "frobnitz" } | Out-Null
Send-E2E dialogClick "Edit Rule" -Extra @{ title = "Rules" } -NoWait
$e = Wait-Until { Window "*Edit Rule" } 30 "Edit Rule"
Save-E2EScreenshot "kind-6-edit"
Assert-E2E ((Box $e "Words or phrases to avoid") -eq "frobnitz") "Edit Rule shows the rule's words"
Send-E2E dialogType "tweak" -Extra @{ title = "Edit Rule"; name = "Use instead" } | Out-Null
Send-E2E dialogClick "Save" -Extra @{ title = "Edit Rule" } -NoWait
Wait-Until { (Test-MessageBox "Edit Rule") -or -not (Window "*Edit Rule") } 30 "Edit Rule to answer" | Out-Null
if (Window "*Edit Rule") { Save-E2EScreenshot "kind-6-after-save"; Confirm-MessageBox "Edit Rule" "OK" }
Wait-Until { -not (Window "*Edit Rule") } 30 "Edit Rule to close" | Out-Null
$after = Get-Content $rules -Raw
Assert-E2E ($after -like "*<td>tweak</td>*" -and $after -notlike "*<td>adjust</td>*") "Edit Rule changed the word rule"
Assert-E2E (($after -replace "tweak", "adjust" -replace '\s+', '') -eq ($before -replace '\s+', '')) "nothing else in the guide topic changed"
Start-Sleep 3
Send-E2E dialogSelect -Extra @{ title = "Rules"; text = "frobnitz" } | Out-Null
Send-E2E dialogClick "Delete Rule" -Extra @{ title = "Rules" } -NoWait
Confirm-MessageBox "Delete Rule" "OK"
Wait-Until { (Get-Content $rules -Raw) -notlike "*frobnitz*" } 30 "the rule to be deleted" | Out-Null
$left = Get-Content $rules -Raw
Assert-E2E ($left -like "*WidgetHub*" -and $left -like "*zorks*" -and $left -like "*printgadget*" -and $left -like "*Start a step with the action.*") "the other rules are still there"
Send-E2E dialogClick "Close" -Extra @{ title = "Rules" } | Out-Null
Remove-Item $guide -Recurse -Force -ErrorAction SilentlyContinue

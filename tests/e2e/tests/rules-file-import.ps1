# Import Rules loads a pasted rules table with AI off and no key: the rules appear in the list, the row the guide already
# has is named in a list of rows to check, and Save a Template and Copy the Prompt are there.
param($Fixture)
$repo = Resolve-Path (Join-Path $PSScriptRoot "..\..\..")
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$guide = Join-Path (Get-E2ERoot) "team-guide-$stamp"
Copy-Item (Join-Path $repo "styleguide") $guide -Recurse
Remove-Item (Join-Path $guide "Content\Resources\StyleGuide\Google") -Recurse -Force

$run = Start-FlareE2E -Fixture $Fixture -Force -Settings @{ StyleLayers = $guide; AiOff = $true }
function Dialog([string]$Title) { (Get-E2EState).dialogs | Where-Object { $_.title -like "*$Title" } }

$table = @(
    "| Type | Don't write | Write instead | Guideline | Level |",
    "|---|---|---|---|---|",
    "| Word | frobnicate | adjust | | Error |",
    "| Word | utilize | use | | Warning |",
    "| Guideline | | | Name the ticket queue before the ticket. | Warning |"
) -join "`r`n"

Send-E2E command build -NoWait   # a dialog: the command answers when it closes
Wait-Until { Dialog "Import Rules" } 30 "the Import Rules window" | Out-Null
$d = Dialog "Import Rules"
foreach ($name in "Save a Template", "Copy the Prompt") {
    Assert-E2E (@($d.buttons | Where-Object { $_.text -like "$name*" }).Count -eq 1) "Import Rules has $name (buttons: $(@($d.buttons.text) -join ' | '))"
}
Send-E2E dialogClick "Add notes or an old guide" -Extra @{ title = "Import Rules" } -NoWait
Wait-Until { Dialog "Notes for the style guide" } 30 "the notes box" | Out-Null
Send-E2E dialogType $table -Extra @{ title = "Notes for the style guide"; name = "Notes" } | Out-Null
Send-E2E dialogClick "Extract rules" -Extra @{ title = "Notes for the style guide" } -NoWait

# The row the guide already flags is listed for the writer, then the list holds the other two.
Wait-Until { Dialog "Rows to Check" } 60 "the rows to check" | Out-Null
Send-E2E dialogClick "Close" -Extra @{ title = "Rows to Check" } | Out-Null
$d = Wait-Until { $x = Dialog "Import Rules"; if (@($x.rows).Count -gt 0) { $x } } 30 "the loaded rules"
$titles = @($d.rows.text) -join " | "
Assert-E2E (@($d.rows).Count -eq 2) "two rules loaded (rows: $titles)"
Assert-E2E ($titles -like "*frobnicate*") "the word rule is listed (rows: $titles)"
Assert-E2E ($titles -notlike "*utilize*") "the rule the guide already has is left out (rows: $titles)"
Send-E2E dialogClick "Close" -Extra @{ title = "Import Rules" } | Out-Null

Remove-Item $guide -Recurse -Force -ErrorAction SilentlyContinue

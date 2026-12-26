# The Notes for the style guide window shows all of its instructions at its default size (#552). Run it at 100% and at 125%
# scaling (the VM's scale is set before Flare starts).
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force
Send-E2E open (Join-Path $run.Project "Content\billpay\faq.htm") | Out-Null
Send-E2E command "build" | Out-Null
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Import Rules*" } } 60 "the Import Rules window" | Out-Null
Send-E2E dialogClick "Add notes or an old guide" -Extra @{ title = "Import Rules" } -NoWait
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Notes for the style guide*" } } 30 "the notes window" | Out-Null
Save-E2EScreenshot "ai-notes-layout"
$cut = @((Get-E2EState).clipped)
Assert-E2E ($cut.Count -eq 0) "the instructions show in full (cut off: $($cut -join ' | '))"
Send-E2E dialogClick "Cancel" -Extra @{ title = "Notes for the style guide" } | Out-Null

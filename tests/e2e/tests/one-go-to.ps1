# An issue only the writer can fix (a web address typed into the text) has one Go To button, not two (#551).
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
Send-E2E open (Join-Path $run.Project "Content\alerts\review-alert-history.htm") | Out-Null
Invoke-Ribbon "Lint Topic"
Wait-PaneDone | Out-Null
Send-E2E paneRow "Hard coded" | Out-Null
$buttons = @((Get-E2EState).pane.buttons)
Save-E2EScreenshot "one-go-to"
$goTo = @($buttons | Where-Object { $_.text -eq "Go To" })
Assert-E2E ($goTo.Count -eq 1) "the card has one Go To (buttons: $(($buttons.text) -join ' | '))"
Assert-E2E (@($buttons | Where-Object { $_.text -eq "Change" }).Count -eq 0) "and no Change button"

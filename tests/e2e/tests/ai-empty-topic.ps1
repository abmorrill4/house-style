# Commands that need text say the topic is empty, with no error report (#600). Text typed straight into the body, outside a
# paragraph, is linted and changed like any other, and its topic is never called empty. No AI call is made: AI is on only
# because the commands ask for it before they look at the topic.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force
function Topic([string]$Name, [string]$Body) {
    $file = Join-Path $run.Project "Content\$Name"
    Set-Content $file -Encoding UTF8 "<?xml version=`"1.0`" encoding=`"utf-8`"?><html xmlns:MadCap=`"http://www.madcapsoftware.com/Schemas/MadCap.xsd`"><head /><body>$Body</body></html>"
    Send-E2E open $file | Out-Null
    Start-Sleep -Seconds 2
}
function NoReport { Assert-E2E (-not ((Get-E2EState).dialogs | Where-Object { $_.title -like "*ran into a problem*" })) "no error report" }

Topic "empty-600.htm" ""
Invoke-Ribbon "Rewrite"
Confirm-MessageBox "Rewrite"
NoReport
Invoke-Ribbon "Topic Metadata"
Confirm-MessageBox "Topic Metadata"
NoReport
Invoke-Ribbon "Ask AI"
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Ask AI*" } } 30 "the Ask AI box" | Out-Null
Send-E2E dialogClick "Have a conversation" -Extra @{ title = "Ask AI" } | Out-Null
Send-E2E dialogType "What does this topic say?" -Extra @{ title = "Ask AI"; name = "Instruction" } | Out-Null
Send-E2E dialogClick "Run" -Extra @{ title = "Ask AI" } -NoWait
Confirm-MessageBox "Ask AI"
NoReport
Save-E2EScreenshot "empty-topic-commands"

Topic "loose-600.htm" "Never utilize the console."
Invoke-Ribbon "Rewrite"
Confirm-MessageBox "Rewrite"
NoReport
Send-E2E command "rulesonly" -NoWait
$s = Wait-PaneDone
Save-E2EScreenshot "loose-text-lint"
Assert-E2E (@($s.pane.panel.rows).Count -gt 0) "text outside a paragraph is linted: $($s.pane.panel.status)"
Send-E2E click "Change" | Out-Null
Start-Sleep -Seconds 2
$xml = (Send-E2E bodyXml).value.xml
Assert-E2E ($xml -match 'MadCap:change' -and $xml -match '>use<') "Change made a tracked change outside a paragraph: $xml"
Save-E2EScreenshot "loose-text-change"
# The tracked change splits the sentence. It is still not in a paragraph.
Invoke-Ribbon "Rewrite"
Confirm-MessageBox "Rewrite"
NoReport

# The space alone between two inline elements is kept outside a paragraph too. Lost, these would read "login" and "in orderto".
Topic "loose-inline-600.htm" "You can <i>log</i> <i>in</i> to the form. Click Save <span>in order</span> <span>to</span> keep it."
Send-E2E command "rulesonly" -NoWait
Start-Sleep -Seconds 2
$rows = @((Wait-PaneDone).pane.panel.rows)
$found = ($rows | ForEach-Object { $_.excerpt }) -join ' | '
Save-E2EScreenshot "loose-inline-lint"
Assert-E2E (@($rows | Where-Object { $_.excerpt -eq "log" }).Count -eq 1) "'log in' is read as two words: $found"
Assert-E2E (@($rows | Where-Object { $_.excerpt -eq "in order" }).Count -eq 1) "'in order to' is read as three words: $found"

# With no topic opened all session (#526), in a project whose path has a space and a non-ASCII letter: the report before a
# build appears, and Change on a variable issue in a shared snippet asks about every topic that uses it and writes the
# variable into that snippet and nothing else.
param($Fixture)
# This file is read as ANSI, so non-ASCII letters are built from their codes.
$run = Start-FlareE2E -Fixture $Fixture -Force -Folder ("Acme b$([char]0x00E4)nk project")
$snippet = Join-Path $run.Project "Content\Resources\Snippets\SupportContact.flsnp"
$text = [IO.File]::ReadAllText($snippet)
[IO.File]::WriteAllText($snippet, $text.Replace("</body>", "    <p>Acme Financial answers every call.</p>`r`n    </body>"), (New-Object Text.UTF8Encoding $true))
function Hashes { $h = @{}; Get-ChildItem (Join-Path $run.Project "Content") -Recurse -File | ForEach-Object { $h[$_.FullName] = (Get-FileHash $_.FullName).Hash }; $h }
$before = Hashes

Assert-E2E (-not (Get-E2EState).editor) "no topic is open when the project has just opened"
Send-E2E command "compileStart" | Out-Null
$toast = Wait-Until { $t = (Send-E2E toast).value; if ($t -and $t.text -like "Building.*") { $t } } 300 "the report before a build with no topic open"
Write-Host "   toast: $($toast.text)"
Assert-E2E (-not (Get-E2EState).editor) "the report before a build opened no topic"
Send-E2E toastClick | Out-Null
$p = (Wait-PaneDone 600).pane.panel
Assert-E2E ($p.rows.Count -gt 0) "Show Issues listed the project's issues"

Send-E2E click "By file" | Out-Null
$rows = @((Get-E2EState).pane.panel.rows)
$i = [array]::FindIndex([object[]]$rows, [Predicate[object]]{ param($r) $r.file -like "*SupportContact.flsnp" -and $r.excerpt -like "*Acme Financial*" })
Assert-E2E ($i -ge 0) "the literal company name in the snippet is an issue (snippet rows: $(@($rows | Where-Object { $_.file -like '*.flsnp' } | ForEach-Object { "$($_.rule): $($_.excerpt)" }) -join ' | '))"
Write-Host "   row: $($rows[$i].rule): $($rows[$i].text)"

Assert-E2E (-not (Get-E2EState).editor) "nothing has opened a topic before Change"
Send-E2E rowMenu "nothing" -Extra @{ index = $i } | Out-Null
Assert-E2E (-not (Get-E2EState).editor) "selecting the row opened no topic"
Send-E2E click "Change" -NoWait
Add-Type -Name Box -Namespace "" -MemberDefinition @"
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(string cls, string title);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindowEx(System.IntPtr parent, System.IntPtr after, string cls, string title);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(System.IntPtr h, System.Text.StringBuilder s, int max);
"@
$h = Wait-Until { $w = [Box]::FindWindow("#32770", "House Style"); if ($w -ne [IntPtr]::Zero) { $w } } 60 "the question before the snippet changes"
$said = ""
$c = [IntPtr]::Zero
while (($c = [Box]::FindWindowEx($h, $c, "Static", [NullString]::Value)) -ne [IntPtr]::Zero) { $sb = New-Object Text.StringBuilder 1000; [void][Box]::GetWindowText($c, $sb, 1000); $said += $sb.ToString() }
Write-Host "   question: $($said -replace '\s+', ' ')"
Assert-E2E ($said -match 'This changes SupportContact\.flsnp, used in (\d+) topics\.') "the question names the snippet and its topics (got: $said)"
Assert-E2E ([int]$Matches[1] -gt 1) "the snippet is used in more than one topic"
Save-E2EScreenshot "lint-no-topic-snippet-question"
$ok = [Box]::FindWindowEx($h, [IntPtr]::Zero, "Button", "OK")
Add-Type -Name Press -Namespace "" -MemberDefinition '[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr h, uint msg, System.IntPtr w, System.IntPtr l);'
[void][Press]::PostMessage($h, 0x0111, [IntPtr]1, $ok)

$ed = Wait-Until { $e = (Get-E2EState).editor; if ($e -and $e.path -like "*SupportContact.flsnp") { $e } } 60 "the snippet to open"
$xml = Wait-Until { $x = (Send-E2E bodyXml).value.xml; if ($x -match '(?s)name="General\.CompanyName"(?:(?!</p>).)*answers every call') { $x } } 30 "the variable in the snippet's sentence"
Write-Host "   body: $(($xml -replace 'xmlns(:\w+)?="[^"]*"', '') -replace '\s+', ' ')"
$s = (Get-E2EState).pane.panel
Write-Host "   status: $($s.status)"
Write-Host "   snippet row: $(@($s.rows | Where-Object { $_.file -like '*SupportContact.flsnp' } | ForEach-Object { $_.text }) -join ' | ')"
Get-ChildItem $run.AppData -Recurse -Filter diag.log | Get-Content | Select-String "InsertVariable|GoTo|Exception" | Select-Object -Last 10 | ForEach-Object { Write-Host "   log: $_" }
Assert-E2E (@($s.rows | Where-Object { $_.file -like '*SupportContact.flsnp' -and $_.text -like "*$([char]0x2713)*" }).Count -eq 1) "the snippet's issue is marked as changed"
Assert-E2E ($xml -match 'MadCap:changes=') "the change in the snippet is tracked (body: $xml)"
Assert-E2E ((Send-E2E save).value.saved) "the snippet saved"
$after = Hashes
$changed = @($after.Keys | Where-Object { $after[$_] -ne $before[$_] })
Assert-E2E ($changed.Count -eq 1 -and $changed[0] -eq $snippet) "only the snippet changed on disk (changed: $($changed -join ', '))"
$saved = [IO.File]::ReadAllText($snippet)
Write-Host "   saved: $([regex]::Match($saved, '(?s)<p>(?:(?!</p>).)*answers every call\.</p>').Value -replace '\s+', ' ')"
Assert-E2E ($saved -match '(?s)name="General\.CompanyName"(?:(?!</p>).)*answers every call') "the saved snippet has the variable in that sentence"

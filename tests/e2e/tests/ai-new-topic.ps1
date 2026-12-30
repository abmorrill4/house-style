# New Topic with the real AI: paste short notes, ask for a task, check the draft and create the topic. The file is in the open
# topic's folder, it opens in the XML Editor, and Undo in the notice removes it again.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force
$folder = Join-Path $run.Project "Content\billpay"
Send-E2E open (Join-Path $folder "change-a-payee.htm") | Out-Null
Start-Sleep -Seconds 2
function Dialog { (Get-E2EState).dialogs | Where-Object { $_.title -like "*New Topic*" } }
function Fill([string]$name, [string]$text) { Send-E2E dialogType $text -Extra @{ title = "New Topic"; name = $name } | Out-Null }

$notes = @(
    "how to turn on low balance alerts",
    "go to Accounts, pick the account, Alerts tab",
    "switch on Low balance, type the amount, pick email or text message, Save",
    "you get the alert once a day at most",
    "only for checking and savings accounts in Acme Online Banking"
) -join "`r`n"

Invoke-Ribbon "New Topic"
Wait-Until { Dialog } 30 "the New Topic window" | Out-Null
Fill "Paste your notes or a transcript" $notes
Fill "Write" "Task"
Start-Sleep -Seconds 2
Save-E2EScreenshot "new-topic-before-draft"
Send-E2E dialogClick "Draft" -Extra @{ title = "New Topic" } | Out-Null
Wait-Until { $d = Dialog; $d -and ($d.buttons | Where-Object { $_.text -eq "Create Topic" -and $_.enabled }) } 300 "the draft and its Create Topic button" | Out-Null
Start-Sleep -Seconds 1
Save-E2EScreenshot "new-topic-review"
$review = Dialog
$review.text | ForEach-Object { Write-Host "  window: $_" }
$name = ($review.boxes | Where-Object { $_.name -eq "File name" }).text
$title = ($review.boxes | Where-Object { $_.name -eq "Title" }).text
Assert-E2E ($title.Length -gt 0 -and $name -like "*.htm") "the draft has a title and a file name"
Assert-E2E (($review.boxes | Where-Object { $_.name -eq "Folder" }).text -eq "Content\billpay") "the folder is the open topic's folder"

Send-E2E dialogClick "Create Topic" -Extra @{ title = "New Topic" } | Out-Null
$file = Join-Path $folder $name
Wait-Until { -not (Dialog) -and (Test-Path $file) } 30 "the topic file" | Out-Null
Wait-Until { (Send-E2E toast).value.text -like "Created *" } 30 "the Created notice" | Out-Null
Start-Sleep -Seconds 3
Save-E2EScreenshot "new-topic-created"
$xml = Get-Content $file -Raw
Assert-E2E ($xml -match "<h1>") "the file has the title heading"
Assert-E2E ($xml -match "<ol>") "the task has numbered steps"
$body = (Send-E2E bodyXml).value.xml
Assert-E2E ($body -match "(?i)low balance") "the new topic is the one open in the editor"

Send-E2E toastClick | Out-Null
Wait-Until { -not (Test-Path $file) } 30 "Undo to remove the file" | Out-Null
Start-Sleep -Seconds 2
Save-E2EScreenshot "new-topic-undone"
Assert-E2E (-not (Test-Path $file)) "Undo removed the new topic"

# ---- Draft Again, Cancel and a last look for errors ----
# The draft preview is a rich text box, which the hook's state leaves out, so it is read from its window.
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class NewTopicWindows {
    delegate bool Proc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(Proc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, Proc p, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, StringBuilder l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    static string Class(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, s.Capacity); return s.ToString(); }
    static string Title(IntPtr h) { var s = new StringBuilder(256); GetWindowText(h, s, s.Capacity); return s.ToString(); }
    static List<IntPtr> Top(uint pid) {
        var found = new List<IntPtr>();
        EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) found.Add(h); return true; }, IntPtr.Zero);
        return found;
    }
    public static string Preview(uint pid) {
        string text = null;
        foreach (var w in Top(pid)) {
            if (!Title(w).Contains("New Topic")) continue;
            EnumChildWindows(w, (h, l) => {
                if (Class(h).IndexOf("richedit", StringComparison.OrdinalIgnoreCase) < 0) return true;
                var s = new StringBuilder(65536); SendMessage(h, 0x000D, (IntPtr)s.Capacity, s); text = s.ToString(); return false;
            }, IntPtr.Zero);
        }
        return text;
    }
    // Message boxes and Windows error boxes of one process.
    public static string[] Boxes(uint pid) {
        var titles = new List<string>();
        foreach (var w in Top(pid)) if (Class(w) == "#32770") titles.Add(Title(w));
        return titles.ToArray();
    }
}
"@
$flare = [uint32](Get-Process Flare | Select-Object -First 1).Id
function Lines { @(([NewTopicWindows]::Preview($flare) -split "[\r\n]+") | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
function Content { @(Get-ChildItem (Join-Path $run.Project "Content") -Recurse -File -Include *.htm, *.html | ForEach-Object { $_.FullName } | Sort-Object) -join "`n" }
function Ready { $d = Dialog; $d -and ($d.buttons | Where-Object { $_.text -eq "Create Topic" -and $_.enabled }) }
function Open-NewTopic {
    Invoke-Ribbon "New Topic"
    Wait-Until { Dialog } 30 "the New Topic window" | Out-Null
    Fill "Paste your notes or a transcript" $notes
    Fill "Write" "Task"
    Start-Sleep -Seconds 1
}
$files = Content

Open-NewTopic
Send-E2E dialogClick "Draft" -Extra @{ title = "New Topic" } | Out-Null
Wait-Until { Ready } 300 "the first draft" | Out-Null
$before = Lines
$oldTitle = ((Dialog).boxes | Where-Object { $_.name -eq "Title" }).text
Assert-E2E ($before.Count -gt 3) "the draft preview can be read"

Fill "Change the draft" "Add one short sentence at the end of the introduction that says the alert is free. Change nothing else."
Send-E2E dialogClick "Draft Again" -Extra @{ title = "New Topic" } | Out-Null
Wait-Until { (Ready) -and ((Lines) -join "`n") -ne ($before -join "`n") } 300 "a changed draft" | Out-Null
Start-Sleep -Seconds 1
Save-E2EScreenshot "new-topic-drafted-again"
$after = Lines
Write-Host "  first draft:`n$($before -join "`n")"
Write-Host "  second draft:`n$($after -join "`n")"
$kept = @($before | Where-Object { $after -ccontains $_ }).Count
Write-Host "  $kept of $($before.Count) lines unchanged"
Assert-E2E (($after -join " ") -match "(?i)\bfree\b") "Draft Again made the change that was asked for"
Assert-E2E (($after -join " ") -match "(?i)checking (and|or) savings" -and ($after -join " ") -match "(?i)once (a|per) day") "the facts that weren't asked about are still there"
Assert-E2E ($kept -ge [int][math]::Ceiling($before.Count * 0.6)) "most of the draft that wasn't asked about stayed as it was"
Assert-E2E (((Dialog).boxes | Where-Object { $_.name -eq "Title" }).text -eq $oldTitle) "the title stayed"

# Cancel with a draft asks first. Cancel in the question keeps the window and the draft. OK closes without a file.
Send-E2E dialogClick "Cancel" -Extra @{ title = "New Topic" } -NoWait
Wait-Until { [NewTopicWindows]::Boxes($flare).Count -eq 1 } 15 "the question before closing" | Out-Null
Save-E2EScreenshot "new-topic-close-question"
Confirm-MessageBox "New Topic" "Cancel"
Wait-Until { [NewTopicWindows]::Boxes($flare).Count -eq 0 } 15 "the question to go away" | Out-Null
Start-Sleep -Seconds 1
Assert-E2E ([bool](Ready)) "the window stays with its draft"
Assert-E2E (((Lines) -join "`n") -eq ($after -join "`n")) "the draft is still there"
Send-E2E dialogClick "Cancel" -Extra @{ title = "New Topic" } -NoWait
Confirm-MessageBox "New Topic" "OK"
Wait-Until { -not (Dialog) } 15 "the window to close" | Out-Null
Start-Sleep -Seconds 2
Assert-E2E ((Content) -ceq $files) "closing created no file"

# Cancel while drafting: the notes would be lost, so it asks first. OK closes, and the answer that was on its way shows nothing.
Open-NewTopic
Send-E2E dialogClick "Draft" -Extra @{ title = "New Topic" } | Out-Null
$busy = Dialog
Assert-E2E ([bool]($busy.text | Where-Object { $_ -like "Writing the draft*" })) "the window is drafting"
$watch = [Diagnostics.Stopwatch]::StartNew()
Send-E2E dialogClick "Cancel" -Extra @{ title = "New Topic" } -NoWait
Wait-Until { [NewTopicWindows]::Boxes($flare).Count -eq 1 } 15 "the question before closing while drafting" | Out-Null
Save-E2EScreenshot "new-topic-drafting-question"
Confirm-MessageBox "New Topic" "OK"
Wait-Until { -not (Dialog) } 5 "the window to close while drafting" | Out-Null
Write-Host "  closed while drafting in $([math]::Round($watch.Elapsed.TotalSeconds, 1)) s"
Start-Sleep -Seconds 20
Save-E2EScreenshot "new-topic-canceled"
Assert-E2E (-not (Dialog)) "the window stays closed"
Assert-E2E ((Content) -ceq $files) "canceling created no file"

# No crash: Flare still answers, no error box is open, and diag.log holds no unexpected error.
Assert-E2E ([bool](Get-Process -Id $flare -ErrorAction SilentlyContinue)) "Flare is still running"
Assert-E2E (@((Get-E2EState).dialogs).Count -eq 0) "no House Style window is left open"
Assert-E2E ([NewTopicWindows]::Boxes($flare).Count -eq 0) "no error box is open"
$log = @(Get-Content (Join-Path $run.AppData "diag.log") -Encoding UTF8 -ErrorAction SilentlyContinue)
Assert-E2E ($log.Count -gt 0) "diag.log was written"
$errors = @($log | Where-Object { $_ -match "Exception|(?i)unhandled|crash" })
$errors | ForEach-Object { Write-Host "  log: $_" }
Assert-E2E ($errors.Count -eq 0) "diag.log shows no errors"

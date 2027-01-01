# Fix All in Lint Folders while another program holds one of the files: Flare says that it couldn't write the file, and the
# pane says which topic isn't saved. That topic stays open with its change, and it can be saved once the file is free.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$folder = Join-Path $run.Project "Content\save-refused"
New-Item -ItemType Directory $folder -Force | Out-Null
$topics = @{}
foreach ($name in "a", "b", "c") {
    $topics[$name] = Join-Path $folder "$name.htm"
    [IO.File]::WriteAllText($topics[$name], @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head><title>Topic $name</title></head>
    <body>
        <h1>Topic $name</h1>
        <p>Then utilize the form.</p>
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))
}
$original = [IO.File]::ReadAllText($topics.b)
$batch = "changes in 3 files"   # what the dialog's title says before the changes are made
function Status { (Get-E2EState).pane.panel.status }
# Flare's own message box: something holds Flare's main window, and it isn't the dialog that lists the changes.
function FlareAsks {
    if (@((Get-E2EState).dialogs | Where-Object { $_.title -like "*$batch*" }).Count) { return $false }
    $w = Get-FlareWindow
    [bool]($w -and -not $w.Properties.IsEnabled.ValueOrDefault)
}

Send-E2E open (Join-Path $run.Project "Content\billpay\faq.htm") | Out-Null
$item = "Lint Folders" + [char]0x2026   # the menu item ends with an ellipsis; this file is read as ANSI
Invoke-RibbonMenu -Button "Lint Project" -Item $item
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Lint Folders*" } } 30 "the Lint Folders dialog" | Out-Null
Send-E2E dialogSelect -Extra @{ title = "Lint Folders"; text = "save-refused" } | Out-Null
Send-E2E dialogClick "Lint" -Extra @{ title = "Lint Folders" } | Out-Null
Wait-PaneDone 300 | Out-Null

$held = [IO.File]::Open($topics.b, "Open", "Read", "Read")   # another program reading it: Flare can open it but not write it
try {
    Send-E2E click "Fix All" -NoWait   # a dialog: the click answers when the changes are made
    Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*$batch*" } } 30 "the dialog that lists the changes" | Out-Null
    Send-E2E dialogClick "Change" -Extra @{ title = $batch } | Out-Null
    Wait-Until { FlareAsks } 60 "Flare to say that it couldn't write b.htm" | Out-Null
    Save-E2EScreenshot "save-refused-1-flare"
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
    # Flare must ask nothing more: "Save changes to b.htm?" would hold the batch here, and No would throw the change away.
    $status = Wait-Until { $t = Status; if ($t -match "Made \d+ tracked change") { $t } } 30 "the pane to say what was made, with no other question from Flare"
    Save-E2EScreenshot "save-refused-2-status"
    Wait-Until { $w = Get-FlareWindow; $w -and $w.Properties.IsEnabled.ValueOrDefault } 10 "Flare to be free, with no question open" | Out-Null
    Assert-E2E ($status -like "*Changes in 2 files are tracked and saved.*") "the status counts only the two saved files (status: $status)"
    Assert-E2E ($status -like "*Flare couldn't save b.htm. It's still open, so save it there*") "the status names the topic that isn't saved (status: $status)"
    Assert-E2E ([IO.File]::ReadAllText($topics.b) -ceq $original) "b.htm on disk is as it was"
    foreach ($name in "a", "c") { Assert-E2E ([IO.File]::ReadAllText($topics[$name]) -match "MadCap:change") "$name.htm on disk has its tracked change" }
}
finally { $held.Dispose() }

Send-E2E open $topics.b | Out-Null
$reads = (Send-E2E acceptedText "form").value.text
Assert-E2E ($reads -eq "Then use the form.") "b.htm is still open with its change (reads '$reads')"
Assert-E2E ((Send-E2E save).value.saved -eq $true) "b.htm can be saved once the file is free"
Assert-E2E ([IO.File]::ReadAllText($topics.b) -match "MadCap:change") "b.htm on disk has its tracked change"

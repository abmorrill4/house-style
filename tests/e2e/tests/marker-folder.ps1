# Paragraph markers live in stylesheets under %TEMP%\FlareAI-markers. Clearing that folder while Flare is open must not
# stop the next lint from marking, and a second Flare window must not remove the first window's stylesheets.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force -Fresh
$dir = Join-Path ([IO.Path]::GetTempPath()) "FlareAI-markers"
$log = Join-Path $run.AppData "diag.log"
$mine = "p$($run.Process.Id)-*.css"
function Sheets { @(Get-ChildItem $dir -Filter $mine -ErrorAction SilentlyContinue) }
function Lint {
    Invoke-Ribbon "Lint Topic"
    Wait-PaneDone | Out-Null
    Wait-Until { @(Sheets).Count -gt 0 } 30 "this window's marker stylesheet" | Out-Null
}
Send-E2E open (Join-Path $run.Project "Content\billpay\faq.htm") | Out-Null
Lint
Assert-E2E (@(Sheets).Count -eq 1) "the first lint writes this window's stylesheet"
Save-E2EScreenshot "marker-folder-1-first-lint"

Remove-Item -LiteralPath $dir -Recurse -Force
Assert-E2E (-not (Test-Path $dir)) "the marker folder is gone while Flare is open"
Lint
Assert-E2E (@(Sheets).Count -eq 1) "linting again makes the folder and the stylesheet again"
Save-E2EScreenshot "marker-folder-2-after-delete"
# Flare opens its Messages pane for a stylesheet a topic links to and can't find.
$auto = New-Object FlaUI.UIA3.UIA3Automation
$window = @($auto.GetDesktop().FindAllChildren() | Where-Object { $_.Name -like "* - MadCap Flare*" })[0]
$messages = $window.FindFirstDescendant($auto.ConditionFactory.ByName("Messages"))
Assert-E2E (-not $messages) "Flare reports no missing stylesheet (its Messages pane stays closed)"
$errors = @(Get-Content $log -ErrorAction SilentlyContinue | Where-Object { $_ -match 'markers|DirectoryNotFound|FlareAI-markers' })
Write-Host "   diag.log marker lines: $($errors.Count) $($errors -join ' / ')"
Assert-E2E (Test-Path $log) "diag.log was written"
Assert-E2E ($errors.Count -eq 0) "diag.log has no marker or missing folder errors"

# A second Flare window, on its own copy of the project and without the test hook.
$copy = Join-Path $run.Dir "second"
Copy-Item $Fixture $copy -Recurse
$flprj = Get-ChildItem $copy -Filter *.flprj | Select-Object -First 1
$before = @(Sheets | ForEach-Object { $_.Name })
# A stylesheet of a process that is gone: the second window removes it at start, which shows its start-up sweep has run.
$stale = Join-Path $dir "p2147483000-mdead-1.css"
Set-Content -LiteralPath $stale ""
$second = Start-Process $run.Process.Path -ArgumentList "`"$($flprj.FullName)`"" -PassThru
try {
    # House Style is loaded once the second window has its ribbon tab.
    Wait-Until {
        $second.Refresh()
        if ($second.HasExited) { throw "the second Flare exited" }
        $w = @($auto.GetDesktop().FindAllChildren($auto.ConditionFactory.ByProcessId($second.Id)) | Where-Object { $_.Name -like "$($flprj.Name)*" })[0]
        $w -and $w.FindFirstDescendant($auto.ConditionFactory.ByName("House Style")) -and -not (Test-Path -LiteralPath $stale)
    } 180 "the second Flare to open the project with House Style loaded" | Out-Null
    Write-Host "   second window: $($second.MainWindowTitle) (process $($second.Id)), first is process $($run.Process.Id)"
    Save-E2EScreenshot "marker-folder-3-second-window"
    $after = @(Sheets | ForEach-Object { $_.Name })
    Write-Host "   first window's stylesheets before: $($before -join ', ') after: $($after -join ', ')"
    Assert-E2E (($after -join ',') -eq ($before -join ',')) "opening a second window leaves the first window's stylesheet"
}
finally { if (-not $second.HasExited) { Stop-Process -Id $second.Id -Force; $second.WaitForExit(30000) | Out-Null } }

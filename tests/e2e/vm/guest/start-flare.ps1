# (Re)starts the session's Flare. $a.fixture "" means a copy of the current run's project (edits kept) and its topic.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms
$screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
if ($screen.Width -ne 1920 -or $screen.Height -ne 1080) { throw "The screen is $($screen.Width)x$($screen.Height), not 1920x1080." }
$fixture = $a.fixture
$topic = $a.topic
$old = $null
if ($Run) {
    $old = $Run.Dir
    if (-not $fixture) {
        $fixture = $Run.Project
        if (-not $topic) {
            try {
                $editor = (Get-E2EState).editor
                if ($editor -and $editor.path -and $editor.path.StartsWith($Run.Project + "\", [StringComparison]::OrdinalIgnoreCase)) { $topic = $editor.path.Substring($Run.Project.Length + 1) }
            }
            catch { Write-Host "(the open topic is unknown: $($_.Exception.Message))" }
        }
    }
}
if (-not $fixture) { throw "No session to restart." }
# Wait until Flare is gone from the process list: it stays listed for a moment after it has exited (Wait-Process is
# already satisfied then), and install-plugin.ps1 takes that for a running Flare.
foreach ($i in 1..60) {
    $left = @(Get-Process Flare -ErrorAction SilentlyContinue)
    if (-not $left.Count) { break }
    $left | Where-Object { -not $_.HasExited } | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
}
if ($a.install) { $null = & "$Tree\scripts\install-plugin.ps1" -NoBuild }

# One watcher for the session: it dismisses Flare's update notice whenever Flare shows it.
if (-not (Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -like "*dismiss-update.ps1*" })) {
    Start-Process powershell.exe -WindowStyle Hidden -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$Tree\tests\e2e\vm\guest\dismiss-update.ps1`""
}
# Every run folder is noted for cleanup, the one of a start that fails too.
$before = @(Get-ChildItem C:\HouseStyle\e2e -Directory -ErrorAction SilentlyContinue | ForEach-Object FullName)
try { $new = Start-FlareE2E -Fixture $fixture -Force }
finally { Get-ChildItem C:\HouseStyle\e2e -Directory -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.FullName } | ForEach-Object { Add-Content "$HsRoot\rundirs.txt" $_.FullName } }
if ($topic) { $null = Send-E2E open (Join-Path $new.Project $topic) }
@{ dir = $new.Dir; hook = $new.Hook; project = $new.Project } | ConvertTo-Json | Set-Content "$HsRoot\session.json" -Encoding UTF8
if ($old -and $old -ne $new.Dir) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue }
"SESSION " + (@{ project = $new.Project; topic = $topic; version = $new.Version; flareStartSeconds = $new.FlareStartSeconds } | ConvertTo-Json -Compress)

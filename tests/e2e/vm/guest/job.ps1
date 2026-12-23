# What the scheduled task runs: main.ps1 in its own process, its output in files, killed when it takes too long.
param([int]$TimeoutSec)
$d = $PSScriptRoot
$p = Start-Process powershell.exe -NoNewWindow -PassThru -RedirectStandardOutput "$d\out.txt" -RedirectStandardError "$d\err.txt" -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$d\main.ps1`""
$null = $p.Handle   # without it ExitCode reads empty
if ($p.WaitForExit($TimeoutSec * 1000)) { $code = $p.ExitCode }
else {
    # The command and what it started, but never Flare: that belongs to the session.
    $all = @(Get-CimInstance Win32_Process)
    $queue = @($p.Id)
    $kill = @()
    while ($queue.Count) {
        $id = $queue[0]; $queue = @($queue | Select-Object -Skip 1)
        $kill += $id
        $queue += @($all | Where-Object { $_.ParentProcessId -eq $id -and $_.Name -ne "Flare.exe" } | ForEach-Object { $_.ProcessId })
    }
    $kill | ForEach-Object { Stop-Process -Id $_ -Force -ErrorAction SilentlyContinue }
    $code = 124
    Set-Content "$d\timeout.txt" "timed out after $TimeoutSec s and was killed"
    try { Add-Content "$d\err.txt" "timed out after $TimeoutSec s and was killed" } catch { }
}
Set-Content "$d\exit.tmp" $code
Move-Item "$d\exit.tmp" "$d\exit.txt"

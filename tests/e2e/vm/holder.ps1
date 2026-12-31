# The process that owns the VM for a session. It lives until the lock is taken from it (vm.ps1 stop), or until the lease
# is over: then it stops the session itself, which cleans the VM, and exits. A lock left behind is stale at once.
param([Parameter(Mandatory)][string]$LockDir, [Parameter(Mandatory)][string]$Vm, [Parameter(Mandatory)][string]$Entry, [int]$Starter = 0, [int]$PollSeconds = 3)
$ErrorActionPreference = "Stop"
Import-Module (Join-Path $PSScriptRoot "Vm.psm1") -DisableNameChecking
$module = Get-Module Vm
& $module { param($d) $script:LockDir = $d } $LockDir
$had = $false
while ($true) {
    Start-Sleep -Seconds $PollSeconds
    $mine = "$(Get-Content (Join-Path $LockDir "$Vm.lock") -ErrorAction SilentlyContinue) ".StartsWith("$PID ")
    if ($had -and -not $mine) { break }
    $had = $had -or $mine
    # start waits for its turn before it gives the lock to this process, and writes the lease when the session is up. If it
    # dies before that, there is no session to keep.
    if ($Starter -and -not (Get-Process -Id $Starter -ErrorAction SilentlyContinue)) {
        $up = & $module { param($vm) $h = Get-Holder $vm; [bool]($h -and $h.PSObject.Properties["expires"]) } $Vm
        if (-not $up) { break }
    }
    if (-not $mine) { continue }
    $over = & $module {
        param($vm)
        $h = Get-Holder $vm
        if (-not ($h -and $h.PSObject.Properties["expires"] -and (Test-LeaseOver $h (Get-Date)))) { return $null }
        # A verb still running finishes first.
        try { (Enter-SessionUse $vm 0).Dispose() } catch { return $null }
        $h
    } $Vm
    if (-not $over) { continue }
    Add-Content (Join-Path $LockDir "leases.log") "$(Get-Date -Format s) $Vm lease of $($over.name) is over, stopping its session"
    if (Test-Path -LiteralPath $Entry) { & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $Entry stop -As $over.name *>> (Join-Path $LockDir "leases.log") }
    break
}

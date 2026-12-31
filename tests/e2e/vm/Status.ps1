# status: what the VM is doing, and a named fault for anything that would stop a run.

function Get-VmStatus([string]$Vm) {
    $r = [ordered]@{ vm = $Vm; running = $false; heartbeat = $null; lock = "free"; session = $null; user = $null; flare = $null; plugin = $null
        licence = $null; holder = $null; waiting = @(); flareVersion = $null; windows = @(); windowsDaysLeft = $null; passwordExpires = $null; freeGB = $null; checkpoints = @(); thumbnail = $null; faults = @() }
    try {
        $v = Get-VM -Name $Vm
        $r.running = $v.State -eq "Running"
        $r.heartbeat = "$($v.Heartbeat)"
        $r.checkpoints = @(Get-VMSnapshot -VMName $Vm | ForEach-Object Name)
    }
    catch { $r.faults += "no such VM: $($_.Exception.Message)"; return $r }

    $state = Get-State $Vm
    $lock = Get-VmLock $Vm
    $live = Test-SessionLive $Vm $state
    $holder = Get-Holder $Vm
    if ($holder) { $r.holder = Format-Holder $holder }
    $r.waiting = @(Get-Waiters $Vm | ForEach-Object { "$($_.name), to run $($_.what), since $(([datetime]$_.since).ToString('h:mm tt'))" })
    if ($live) { $r.lock = "session"; $r.session = "from $($state.repo), build $($state.build), since $($state.started)" }
    elseif ($lock -and $lock.Alive) { $r.lock = "run in progress (PID $($lock.Owner))" }
    if ($state -and -not $live) { $r.faults += "stale session, its host process is gone (vm.ps1 stop)" }
    elseif ($lock -and -not $lock.Alive) { $r.faults += "stale lock from PID $($lock.Owner) (vm.ps1 stop)" }
    if (-not $r.running) { $r.faults += "not running ($($v.State))"; return $r }

    $s = $null
    try {
        $s = Connect-Guest $Vm
        $g = Invoke-Command -Session $s -ArgumentList $script:Guest, ${function:Get-FlareAppDir}.ToString() {
            param($root, $find)
            $flare = & ([scriptblock]::Create($find))
            $dll = "$flare\Plugins\FlareAI\FlareAI.Flare.dll"
            $os = Get-CimInstance SoftwareLicensingProduct -Filter "ApplicationID='55c92734-d682-4d71-983e-d6ec3f16059f' and PartialProductKey is not null" | Select-Object -First 1
            $lic = Get-ChildItem 'C:\ProgramData\MadCap Software\Flare\*.mcdat' -ErrorAction SilentlyContinue | Select-Object -First 1
            $pw = (Get-LocalUser factory).PasswordExpires
            $explorer = Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -gt 0 | Select-Object -First 1
            [pscustomobject]@{
                User = [string]$(if ($explorer) { "factory, session $($explorer.SessionId)" })
                Locked = [bool](Get-Process LogonUI -ErrorAction SilentlyContinue | Where-Object SessionId -gt 0)
                FlareInstalled = [bool]$flare
                FlareVersion = [string]$(if ($flare) { [Diagnostics.FileVersionInfo]::GetVersionInfo("$flare\Flare.exe").FileVersion })
                Flare = @(Get-Process Flare -ErrorAction SilentlyContinue).Count
                Plugin = [string]$(if (Test-Path $dll) { [Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion })
                Licence = [string]$(if ($lic) { "licence file from $($lic.LastWriteTime.ToString('yyyy-MM-dd'))" })
                GraceMinutes = $(if ($os) { $os.GracePeriodRemaining })
                LicenceStatus = $(if ($os) { $os.LicenseStatus })
                Password = [string]$(if ($pw) { $pw.ToString('yyyy-MM-dd') })
                FreeGB = [math]::Round((Get-PSDrive C).Free / 1GB, 1)
                Leftovers = @(Get-ScheduledTask -TaskName 'hsvm-*' -ErrorAction SilentlyContinue).Count -gt 0 -or (Test-Path "$root\tree")
            }
        }
        $r.user = $g.User; $r.flareVersion = $g.FlareVersion; $r.plugin = $g.Plugin; $r.licence = $g.Licence; $windows = Get-WindowsExpiry $g.GraceMinutes $g.LicenceStatus
        $r.windowsDaysLeft = $windows.DaysLeft; $r.passwordExpires = $g.Password; $r.freeGB = $g.FreeGB
        $r.flare = if ($g.Flare) { "running" } else { "not running" }
        if (-not $g.User) { $r.faults += "nobody is signed in to the desktop" }
        if ($g.Locked) { $r.faults += "the screen is locked" }
        if (-not $g.FlareInstalled) { $r.faults += "Flare is not installed" }
        if ($windows.Fault) { $r.faults += $windows.Fault }
        if ($g.Password) { $r.faults += "the guest password expires $($g.Password)" }
        if ($g.FreeGB -lt 10) { $r.faults += "only $($g.FreeGB) GB free" }
        if ($live -and -not $g.Flare) { $r.faults += "the session is up but Flare isn't running (vm.ps1 install or stop)" }
        if ($g.Leftovers -and $r.lock -eq "free") { $r.faults += "files or tasks left over from an earlier run (vm.ps1 stop)" }
        # Window titles exist only in the desktop session.
        if ($g.Flare -and $g.User -and -not $g.Locked) {
            $w = Invoke-GuestJob $s (Get-GuestCall "windows") 30
            $r.windows = @($w.Out -split "`r?`n" | Where-Object { $_ })
            if ($r.lock -eq "free") { Remove-EmptyRoot $s }
            if ($r.windows -match 'Licensing|Activation|Trial') { $r.faults += "Flare isn't activated or its trial expired (window: $(@($r.windows -match 'Licensing|Activation|Trial')[0]))" }
        }
    }
    catch {
        $r.faults += $_.Exception.Message -replace "^${Vm}: ", ""
        try { $p = New-ShotPath $Vm; Save-Thumbnail $Vm $p; $r.thumbnail = $p } catch { $r.faults += "no host thumbnail either: $($_.Exception.Message)" }
    }
    finally { if ($s) { Remove-PSSession $s } }
    $r
}

function Invoke-Status($Cli) {
    $r = [pscustomobject](Get-VmStatus $Cli.VM)
    if ($Cli.Json) { Say (ConvertTo-Json -InputObject @($r) -Depth 4) }
    else {
        Say "$($r.vm): $(if ($r.faults.Count) { 'FAULT' } else { 'healthy' })"
        Say "  running $($r.running), heartbeat $($r.heartbeat), signed in: $($r.user)"
        Say "  use: $($r.lock)$(if ($r.session) { ", $($r.session)" })"
        if ($r.holder) { Say "  held by: $($r.holder)" }
        foreach ($w in $r.waiting) { Say "  waiting: $w" }
        Say "  Flare $($r.flareVersion) $($r.flare), plugin $(if ($r.plugin) { $r.plugin } else { 'not installed' }), $($r.licence)"
        if ($r.windows.Count) { Say "  Flare windows: $($r.windows -join ' | ')" }
        Say "  Windows evaluation days left $($r.windowsDaysLeft), password expires $(if ($r.passwordExpires) { $r.passwordExpires } else { 'never' }), free $($r.freeGB) GB"
        Say "  checkpoints: $($r.checkpoints -join ', ')"
        if ($r.thumbnail) { Say "  PowerShell Direct failed. The screen, from the host: $($r.thumbnail)" }
        foreach ($f in $r.faults) { Say "$($r.vm): $f" }
    }
    if ($r.faults.Count) { 1 } else { 0 }
}

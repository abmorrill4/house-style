# The verbs that work on a live session: start, run, shot, ui, install, open, stop, and the VM's checkpoint and reset.
# A session is: Flare open on the guest, G:\HouseStyle\vm\locks\<VM>.session.json on the host, and a small hidden host
# process whose PID is in the VM's lock file and which lives until the lock is removed.

function Get-StatePath([string]$Vm) { Join-Path $script:LockDir "$Vm.session.json" }

function Get-State([string]$Vm) {
    $f = Get-StatePath $Vm
    if (-not (Test-Path $f)) { return $null }
    $s = Get-Content $f -Raw | ConvertFrom-Json
    $m = @{}
    foreach ($p in $s.manifest.PSObject.Properties) { $m[$p.Name] = $p.Value }
    $s.manifest = $m
    $s
}

function Save-State([string]$Vm, $State) { $State | ConvertTo-Json -Depth 5 | Set-Content (Get-StatePath $Vm) -Encoding UTF8 }

# Live = its holder process still owns the lock.
function Test-SessionLive([string]$Vm, $State) {
    $lock = Get-VmLock $Vm
    [bool]($State -and $lock -and $lock.Alive -and $lock.Owner -eq $State.holder)
}

# Another checkout's live session is left alone. A checkout that no longer exists owns nothing.
function Assert-Mine([string]$Vm, $State) {
    if ((Test-SessionLive $Vm $State) -and $State.repo -ne $script:Repo -and (Test-Path $State.repo)) {
        Unusable "$Vm has a session started from $($State.repo), not from this checkout"
    }
}

function Get-MySession([string]$Vm) {
    $state = Get-State $Vm
    if (-not $state) { Unusable "no session on $Vm (start one: vm.ps1 start)" }
    if (-not (Test-SessionLive $Vm $state)) { Unusable "the session on $Vm is stale, its host process is gone (clean it: vm.ps1 stop)" }
    Assert-Mine $Vm $state
    $state
}

function Start-Holder([string]$Vm) {
    # Escapes all of PowerShell's single quotes, the curly ones too.
    $lock = [Management.Automation.Language.CodeGeneration]::EscapeSingleQuotedStringContent((Join-Path $script:LockDir "$Vm.lock"))
    $cmd = "while (`$true) { Start-Sleep 3; if (-not (`"`$(Get-Content '$lock' -ErrorAction SilentlyContinue) `").StartsWith(`"`$PID `")) { break } }"
    Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile", "-EncodedCommand", ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($cmd)))
}

function Invoke-Build($Session, [string]$BuildId) {
    $null = Invoke-GuestStep $Session "the plugin build" (Get-GuestCall "build" @{ buildId = $BuildId }) 600
}

# Restart = install the built plugin, then Flare on a fresh copy of $Fixture ("" keeps the session's project and edits).
function Invoke-Restart($Session, [string]$Fixture, [string]$Topic, [switch]$Install) {
    $out = Invoke-GuestStep $Session "starting Flare" (Get-GuestCall "start-flare" @{ fixture = $Fixture; topic = $Topic; install = [bool]$Install }) 420
    $line = @($out -split "`n" | Where-Object { $_ -like "SESSION *" })[-1]
    if (-not $line) { throw "starting Flare gave no result:`n$out" }
    $line.Substring(8) | ConvertFrom-Json
}

function Invoke-Start($Cli) {
    $vm = $Cli.VM
    $busy = "$vm is in use (vm.ps1 status shows by whom)"
    $lock = Get-VmLock $vm
    if ($lock -and $lock.Alive) { Unusable $busy }
    $holder = Start-Holder $vm
    if (-not (Lock-Vm $vm $holder.Id)) { Stop-Process -Id $holder.Id -Force; Unusable $busy }
    Remove-Item (Get-StatePath $vm) -ErrorAction SilentlyContinue
    $s = $null; $ok = $false
    $total = [Diagnostics.Stopwatch]::StartNew()
    try {
        Say "vm: $vm"
        $s = Wait-Guest $vm
        Clear-Guest $s
        $t = [Diagnostics.Stopwatch]::StartNew()
        $manifest = Get-TreeManifest
        $buildId = Get-BuildId $manifest
        Send-Files $s $script:Repo @($manifest.Keys) "$script:Guest\tree"
        $fixture = "$script:Guest\tree\corpus\DigitalBanking"
        $topic = if ($Cli.Topic) { $Cli.Topic } elseif (-not $Cli.Project) { "Content\billpay\faq.htm" } else { "" }
        if ($Cli.Project) { Send-Project $s $Cli.Project; $fixture = "$script:Guest\fixture" }
        Say ("copy: {0:N1}s ({1} files, build {2})" -f $t.Elapsed.TotalSeconds, $manifest.Count, $buildId)
        $t.Restart()
        Invoke-Build $s $buildId
        Say ("build: {0:N1}s" -f $t.Elapsed.TotalSeconds)
        $t.Restart()
        $run = Invoke-Restart $s $fixture $topic -Install
        Say ("install and Flare start: {0:N1}s (Flare ready in {1}s)" -f $t.Elapsed.TotalSeconds, $run.flareStartSeconds)
        Save-State $vm ([pscustomobject]@{ holder = $holder.Id; repo = $script:Repo; build = $buildId; manifest = $manifest; started = (Get-Date -Format s) })
        $ok = $true
        Say "plugin: $($run.version)"
        Say "project: $($run.project)"
        Add-Timing "start" ([ordered]@{ total = (Get-Seconds $total); flareStartSeconds = $run.flareStartSeconds })
        Say ("session up on {0} in {1:N1}s. Stop it with: vm.ps1 stop" -f $vm, $total.Elapsed.TotalSeconds)
        0
    }
    finally {
        if (-not $ok) {
            try { $shot = New-ShotPath $vm; Save-Thumbnail $vm $shot; Note "screen at the failure: $shot" } catch { Note "no thumbnail: $($_.Exception.Message)" }
            if ($s) { try { Clear-Guest $s } catch { Note "cleanup: $($_.Exception.Message)" } }
            Unlock-Vm $vm $holder.Id
        }
        if ($s) { Remove-PSSession $s }
    }
}

function Invoke-Run($Cli) {
    $vm = $Cli.VM
    $code = if ($Cli.File) { [IO.File]::ReadAllText($Cli.File) } else { $Cli.Command }
    $state = Get-State $vm
    $temporary = $false
    if (Test-SessionLive $vm $state) { Assert-Mine $vm $state }
    else {
        if (-not (Lock-Vm $vm $PID)) { Unusable "$vm is in use by another run (vm.ps1 status)" }
        $temporary = $true
    }
    $s = $null
    try {
        $s = Connect-Guest $vm
        $r = Invoke-GuestJob $s $code $Cli.TimeoutSec
        [Console]::Out.Write($r.Out)
        [Console]::Error.Write($r.Err)
        if ($null -eq $r.Code) { 1 } else { $r.Code }
    }
    finally {
        if ($s) {
            if ($temporary) { Remove-EmptyRoot $s }
            Remove-PSSession $s
        }
        if ($temporary) { Unlock-Vm $vm $PID }
    }
}

# The desktop from inside the guest when it can be had, else the host's thumbnail. Read only, so no lock needed.
function Invoke-Shot($Cli) {
    $vm = $Cli.VM
    $path = if ($Cli.Out) { $Cli.Out } else { New-ShotPath $vm }
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    $s = $null
    $why = $null
    try {
        $s = Connect-Guest $vm
        $desktop = Invoke-Command -Session $s { [bool](Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -gt 0) -and -not (Get-Process LogonUI -ErrorAction SilentlyContinue | Where-Object SessionId -gt 0) }
        if (-not $desktop) { $why = "the screen is locked or nobody is signed in" }
        else {
            $r = Invoke-GuestJob $s (Get-GuestCall "shot" @{ window = [bool]$Cli.Window }) 30 -Keep @{ "shot.png" = $path }
            if ($r.Code -ne 0) { $why = ($r.Err -replace '\s+', ' ').Trim() }
            if (-not (Test-SessionLive $vm (Get-State $vm)) -and -not (Get-VmLock $vm)) { Remove-EmptyRoot $s }
        }
    }
    catch { $why = $_.Exception.Message }
    finally { if ($s) { Remove-PSSession $s } }
    if ($why) {
        Note "host thumbnail$(if ($Cli.Window) { ' (the whole screen)' }): $why"
        Save-Thumbnail $vm $path
    }
    Say $path
    0
}

function Invoke-Ui($Cli) {
    $null = Get-MySession $Cli.VM
    $s = Connect-Guest $Cli.VM
    try {
        $p = @{ action = $Cli.Action; name = $Cli.Name; type = $Cli.Type; id = $Cli.Id; text = $Cli.Text; keys = $Cli.Keys; at = $Cli.At; inWindow = $Cli.InWindow; depth = $Cli.Depth; index = $Cli.Index; mouse = $Cli.Mouse }
        $r = Invoke-GuestJob $s (Get-GuestCall "ui" $p) $Cli.TimeoutSec
        [Console]::Out.Write($r.Out)
        [Console]::Error.Write($r.Err)
        if ($null -eq $r.Code) { 1 } else { $r.Code }
    }
    finally { Remove-PSSession $s }
}

# One window of the live session through its states, a screenshot of each (guest\look.ps1).
function Invoke-Look($Cli) {
    $null = Get-MySession $Cli.VM
    $spec = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $Cli.File).ProviderPath)
    $out = if ($Cli.Out) { $Cli.Out } else { Join-Path $script:OutRoot ("look-{0}-{1}" -f [IO.Path]::GetFileNameWithoutExtension($Cli.File), (Get-Date -Format "yyyyMMdd-HHmmss")) }
    New-Item -ItemType Directory -Force $out | Out-Null
    $total = [Diagnostics.Stopwatch]::StartNew()
    $s = Connect-Guest $Cli.VM
    try {
        $r = Invoke-GuestJob $s (Get-GuestCall "look" @{ spec = $spec }) 900
        [Console]::Out.Write($r.Out)
        [Console]::Error.Write($r.Err)
        if (Invoke-Command -Session $s -ArgumentList "$script:Guest\out\look" { param($d) [bool](Get-ChildItem $d -ErrorAction SilentlyContinue) }) {
            Copy-Item "$script:Guest\out\look\*" -Destination $out -FromSession $s -Force
        }
        Add-Timing "look" (Get-Seconds $total)
        Say ("screenshots in {0} after {1:N0}s" -f $out, $total.Elapsed.TotalSeconds)
        if ($null -eq $r.Code) { 1 } else { $r.Code }
    }
    finally { Remove-PSSession $s }
}

function Invoke-Install($Cli) {
    $vm = $Cli.VM
    $state = Get-MySession $vm
    $s = Connect-Guest $vm
    try {
        $total = [Diagnostics.Stopwatch]::StartNew()
        $t = [Diagnostics.Stopwatch]::StartNew()
        $manifest = Get-TreeManifest
        $delta = Get-ManifestDelta $state.manifest $manifest
        $buildId = Get-BuildId $manifest
        if ($delta.Removed.Count) { Invoke-Command -Session $s -ArgumentList "$script:Guest\tree", $delta.Removed { param($t, $f) $f | ForEach-Object { Remove-Item -LiteralPath (Join-Path $t $_) -Force -ErrorAction SilentlyContinue } } }
        Send-Files $s $script:Repo $delta.Changed "$script:Guest\tree"
        $state.manifest = $manifest
        Save-State $vm $state
        Say ("copy: {0:N1}s ({1} changed, {2} removed, build {3})" -f $t.Elapsed.TotalSeconds, $delta.Changed.Count, $delta.Removed.Count, $buildId)
        $t.Restart()
        # Flare stays up while it builds: a build that fails leaves the running session as it was.
        Invoke-Build $s $buildId
        Say ("build: {0:N1}s" -f $t.Elapsed.TotalSeconds)
        $t.Restart()
        $run = Invoke-Restart $s "" "" -Install
        Say ("install and Flare restart: {0:N1}s (Flare ready in {1}s)" -f $t.Elapsed.TotalSeconds, $run.flareStartSeconds)
        $state.build = $buildId
        Save-State $vm $state
        Say "plugin: $($run.version)"
        if ($run.topic) { Say "topic: $($run.topic)" }
        Add-Timing "install" ([ordered]@{ total = (Get-Seconds $total); flareStartSeconds = $run.flareStartSeconds })
        Say ("installed in {0:N1}s" -f $total.Elapsed.TotalSeconds)
        0
    }
    finally { Remove-PSSession $s }
}

function Invoke-Open($Cli) {
    $vm = $Cli.VM
    $null = Get-MySession $vm
    $s = Connect-Guest $vm
    try {
        if ($Cli.Project) {
            Send-Project $s $Cli.Project
            $run = Invoke-Restart $s "$script:Guest\fixture" ""
            Say "project: $($run.project)"
        }
        else { Say (Invoke-GuestStep $s "open" (Get-GuestCall "open" @{ topic = $Cli.Topic }) 90) }
        0
    }
    finally { Remove-PSSession $s }
}

function Invoke-Stop($Cli) {
    $vm = $Cli.VM
    $state = Get-State $vm
    $lock = Get-VmLock $vm
    if (Test-SessionLive $vm $state) { Assert-Mine $vm $state }
    elseif ($lock -and $lock.Alive) { Unusable "$vm is held by another run (PID $($lock.Owner)), not by a session: left alone" }
    # A stale or missing session: take the VM so nothing else starts on it while it is cleaned.
    if (-not (Test-SessionLive $vm $state) -and -not (Lock-Vm $vm $PID)) { Unusable "$vm was just taken by another run" }
    $owner = (Get-VmLock $vm).Owner
    $code = 0
    try {
        $s = Connect-Guest $vm
        try { Clear-Guest $s } finally { Remove-PSSession $s }
        Say "${vm}: $(if ($state) { 'session stopped' } else { 'no session' }), guest clean"
    }
    catch { Note "vm: ${vm}: the lock is released but the guest was not cleaned: $($_.Exception.Message)"; $code = 1 }
    finally {
        Remove-Item (Get-StatePath $vm) -ErrorAction SilentlyContinue
        Unlock-Vm $vm $owner
    }
    $code
}

# Takes the VM for a checkpoint or reset: ends this checkout's session first, never another run's.
function Lock-ForMaintenance([string]$Vm) {
    $state = Get-State $Vm
    if (Test-SessionLive $Vm $state) {
        Assert-Mine $Vm $state
        Unlock-Vm $Vm $state.holder
    }
    if (-not (Lock-Vm $Vm $PID)) { Unusable "$Vm is in use by another run" }
    Remove-Item (Get-StatePath $Vm) -ErrorAction SilentlyContinue
}

# Only called by whoever holds the VM.
function Repair-Checkpoints([string]$Vm) {
    $repair = Get-CheckpointRepair (Get-VMSnapshot -VMName $Vm)
    $repair.Remove | Remove-VMSnapshot
    if ($repair.Promote) {
        Rename-VMSnapshot -VMSnapshot $repair.Promote -NewName "clean"
        Say "${Vm}: an earlier checkpoint stopped half-way. Its checkpoint is now 'clean'."
    }
}

function Invoke-Checkpoint($Cli) {
    $vm = $Cli.VM
    if ($Cli.WhatIf) {
        Say "would end any session on $vm, remove this tool's files and Flare's plugin from the guest, and take the Standard checkpoint 'clean' (replacing an earlier 'clean')"
        return 0
    }
    Lock-ForMaintenance $vm
    try {
        Repair-Checkpoints $vm
        $s = Connect-Guest $vm
        try { Clear-Guest $s } finally { Remove-PSSession $s }
        $type = (Get-VM $vm).CheckpointType
        try {
            Set-VM -Name $vm -CheckpointType Standard
            # The new checkpoint is taken from -Passthru: looking it up by name right after can find nothing.
            $new = Checkpoint-VM -Name $vm -SnapshotName "clean-new" -Passthru
        }
        finally { Set-VM -Name $vm -CheckpointType $type }
        Get-VMSnapshot -VMName $vm | Where-Object Name -eq "clean" | Remove-VMSnapshot
        Rename-VMSnapshot -VMSnapshot $new -NewName "clean"
        Say "${vm}: checkpoint 'clean' taken"
        0
    }
    finally { Unlock-Vm $vm $PID }
}

function Invoke-Reset($Cli) {
    $vm = $Cli.VM
    if ($Cli.WhatIf) {
        $snapshot = @(Select-CleanCheckpoint $vm (Get-VMSnapshot -VMName $vm))
        Say "would end any session on $vm, restore checkpoint 'clean' and wait for the desktop. $(if ($snapshot.Count) { "'clean' is from $($snapshot[0].CreationTime)" } else { "There is no 'clean' checkpoint yet." })"
        return 0
    }
    Lock-ForMaintenance $vm
    try {
        Repair-Checkpoints $vm
        $snapshot = @(Select-CleanCheckpoint $vm (Get-VMSnapshot -VMName $vm))
        if (-not $snapshot.Count) { Unusable "$vm has no checkpoint 'clean' (take one: vm.ps1 checkpoint)" }
        $t = [Diagnostics.Stopwatch]::StartNew()
        Restore-VMSnapshot -VMSnapshot $snapshot[0] -Confirm:$false
        $s = Wait-Guest $vm 8
        Remove-PSSession $s
        Say ("{0}: restored 'clean' and signed in after {1:N0}s" -f $vm, $t.Elapsed.TotalSeconds)
        0
    }
    finally { Unlock-Vm $vm $PID }
}

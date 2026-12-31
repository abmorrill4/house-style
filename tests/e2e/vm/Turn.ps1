# Whose turn it is on the VM. One owner at a time: a run (test, docs, checkpoint) holds it for its own length, a hand
# session (start ... stop) holds a lease. Everyone else queues, first come first served. Everything here is files in the
# lock folder, and nothing outlives its process: a lock, a queue ticket or a lease whose process is gone is taken over.
#   <VM>.lock         "PID start-ticks" of the owner (Get-VmLock in Lib.ps1)
#   <VM>.holder.json  who that is and what they run
#   <VM>.queue\       one ticket per waiter
#   <VM>.busy         held open while a session's verb runs, so a lease never ends in the middle of one

$script:TurnPollSeconds = 2
$script:WaitMinutesDefault = 240
$script:LeaseMinutesDefault = 45
$script:IdleMinutesDefault = 10

function Get-HolderPath([string]$Vm) { Join-Path $script:LockDir "$Vm.holder.json" }

# The owner's note, or nothing when the lock is free, stale or from a checkout that writes none.
function Get-Holder([string]$Vm) {
    $lock = Get-VmLock $Vm
    if (-not ($lock -and $lock.Alive)) { return $null }
    try { $h = Get-Content -LiteralPath (Get-HolderPath $Vm) -Raw -ErrorAction Stop | ConvertFrom-Json } catch { return $null }
    if ($h -and $h.owner -eq $lock.Owner) { $h }
}

function Set-Holder([string]$Vm, $Holder) {
    $path = Get-HolderPath $Vm
    $Holder | ConvertTo-Json | Set-Content -LiteralPath "$path.tmp" -Encoding UTF8
    Move-Item -LiteralPath "$path.tmp" $path -Force
}

function Format-Holder($Holder) {
    if (-not $Holder) { return "another run" }
    $text = "$($Holder.name), running $($Holder.what), for $([int]((Get-Date) - [datetime]$Holder.since).TotalMinutes) min"
    if ($Holder.PSObject.Properties["expires"]) { $text += ", lease ends $(([datetime]$Holder.expires).ToString('h:mm tt'))" }
    $text
}

# The queue, first in line first. A ticket whose process is gone is removed.
function Get-Waiters([string]$Vm) {
    foreach ($f in @(Get-ChildItem (Join-Path $script:LockDir "$Vm.queue") -Filter *.json -ErrorAction SilentlyContinue | Sort-Object Name)) {
        try { $t = Get-Content -LiteralPath $f.FullName -Raw -ErrorAction Stop | ConvertFrom-Json } catch { continue }   # being written
        if (-not $t) { continue }
        if ((Get-ProcessStart $t.pid) -ne [long]$t.start) { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue; continue }
        $t | Add-Member file $f.FullName -PassThru
    }
}

# Waits until $Owner holds the VM. False when -WaitMinutes passed first (0 means don't wait). -ParentId is the shell that
# asked, for an elevated run: when it is gone, nobody wants the turn any more.
function Wait-VmTurn([string]$Vm, [int]$Owner, [string]$Name, [string]$What, [int]$WaitMinutes, [int]$ParentId = 0) {
    $dir = Join-Path $script:LockDir "$Vm.queue"
    New-Item -ItemType Directory -Force $dir | Out-Null
    $ticket = Join-Path $dir ("{0:D19}-{1}.json" -f [DateTime]::UtcNow.Ticks, $PID)
    @{ pid = $PID; start = (Get-ProcessStart $PID); name = $Name; what = $What; since = (Get-Date -Format s) } | ConvertTo-Json | Set-Content -LiteralPath $ticket -Encoding UTF8
    $until = (Get-Date).AddMinutes($WaitMinutes)
    $said = ""; $saidAt = Get-Date
    try {
        while ($true) {
            $waiters = @(Get-Waiters $Vm)
            $ahead = 0
            foreach ($w in $waiters) { if ($w.file -eq $ticket) { break }; $ahead++ }
            if ($ahead -eq 0 -and (Lock-Vm $Vm $Owner)) {
                Set-Holder $Vm ([ordered]@{ owner = $Owner; name = $Name; what = $What; since = (Get-Date -Format s) })
                return $true
            }
            $holder = Get-Holder $Vm
            $key = "$(if ($holder) { "$($holder.name)|$($holder.what)" })|$ahead"   # no note: an older checkout holds it
            if ($key -ne $said -or ((Get-Date) - $saidAt).TotalSeconds -ge 60) {
                Say "waiting for ${Vm}: held by $(Format-Holder $holder). $ahead ahead of this one."
                $said = $key; $saidAt = Get-Date
            }
            if ((Get-Date) -ge $until) { return $false }
            if ($ParentId -and -not (Get-Process -Id $ParentId -ErrorAction SilentlyContinue)) { Unusable "the shell that asked for $Vm is gone" }
            Start-Sleep -Seconds $script:TurnPollSeconds
        }
    }
    finally { Remove-Item -LiteralPath $ticket -Force -ErrorAction SilentlyContinue }
}

# Who is asking: -As, else HOUSESTYLE_VM_AS, else the checkout.
function Get-CallerName($Cli) {
    if ($Cli["As"]) { return $Cli["As"] }
    if ($env:HOUSESTYLE_VM_AS) { return $env:HOUSESTYLE_VM_AS }
    $script:Repo
}

# A run's turn: waits, or throws that the VM is busy.
function Request-Turn($Cli, [string]$What, [int]$Owner = $PID) {
    $vm = $Cli.VM
    $name = Get-CallerName $Cli
    $state = Get-State $vm
    if ((Test-SessionLive $vm $state) -and (Get-SessionName $state) -eq $name) { Unusable "you hold a session on $vm ($name). Stop it first: vm.ps1 stop" }
    $minutes = if ($null -ne $Cli["WaitMinutes"]) { [int]$Cli["WaitMinutes"] } else { $script:WaitMinutesDefault }
    if (-not (Wait-VmTurn $vm $Owner $name $What $minutes ([int]$Cli["ParentId"]))) {
        Unusable "$vm is in use by $(Format-Holder (Get-Holder $vm)) (vm.ps1 status)"
    }
}

# One verb of a session at a time. The handle closes by itself when its process dies.
function Enter-SessionUse([string]$Vm, [int]$Seconds = 900) {
    New-Item -ItemType Directory -Force $script:LockDir | Out-Null
    $until = (Get-Date).AddSeconds($Seconds)
    while ($true) {
        try { return [IO.File]::Open((Join-Path $script:LockDir "$Vm.busy"), "OpenOrCreate", "ReadWrite", "None") }
        catch [IO.IOException] {
            if ((Get-Date) -ge $until) { Unusable "another command of this session is still running on $Vm" }
            Start-Sleep -Milliseconds 500
        }
    }
}

# Ends a verb of a session: the idle time counts from here.
function Exit-SessionUse([string]$Vm, $Handle, [string]$Verb) {
    try {
        $h = Get-Holder $Vm
        if ($h -and $h.PSObject.Properties["expires"]) {
            $h.what = "a session (last: $Verb)"
            $h.lastUsed = (Get-Date -Format s)
            Set-Holder $Vm $h
        }
    }
    finally { if ($Handle) { $Handle.Dispose() } }
}

# Whether a lease is over: past its limit, or unused for its idle time.
function Test-LeaseOver($Holder, [datetime]$Now) {
    [bool]($Now -ge [datetime]$Holder.expires -or $Now -ge ([datetime]$Holder.lastUsed).AddMinutes($Holder.idleMinutes))
}

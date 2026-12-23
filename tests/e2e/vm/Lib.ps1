# The parts with no Hyper-V in them (covered by Vm.Tests.ps1).

# Returns what is wrong with the arguments, or $null.
function Test-VmArgs($Cli) {
    $verb = $Cli.Verb
    if (-not $verb) { return "no verb. Verbs: $($script:Verbs -join ', ') (Get-Help tests\e2e\vm.ps1)" }
    if ($script:Verbs -notcontains $verb) { return "unknown verb '$verb'. Verbs: $($script:Verbs -join ', ')" }
    if ($Cli.VM -and $script:VmNames -notcontains $Cli.VM) { return "unknown VM '$($Cli.VM)'. VMs: $($script:VmNames -join ', ')" }
    if (-not $Cli.VM -and "run", "shot", "ui", "install", "open", "stop", "checkpoint", "reset" -contains $verb) { return "$verb needs -VM" }
    if ($Cli.Action -and $verb -ne "ui") { return "unexpected argument '$($Cli.Action)'" }
    if (($Cli.Install -or $Cli.Uninstall) -and $verb -ne "health") { return "-Install and -Uninstall only work with health" }
    if ($Cli.Install -and $Cli.Uninstall) { return "health takes -Install or -Uninstall, not both" }
    if ($Cli.WhatIf -and "checkpoint", "reset" -notcontains $verb) { return "-WhatIf only works with checkpoint and reset: $verb would really run" }
    switch ($verb) {
        "run" {
            if (-not $Cli.Command -eq -not $Cli.File) { return "run needs -Command or -File (one of them)" }
            if ($Cli.File -and -not (Test-Path -LiteralPath $Cli.File -PathType Leaf)) { return "no file $($Cli.File)" }
            if ($Cli.TimeoutSec -lt 1) { return "-TimeoutSec must be at least 1" }
        }
        "open" { if (-not $Cli.Topic -eq -not $Cli.Project) { return "open needs -Topic or -Project (one of them)" } }
        "ui" {
            if ("tree", "find", "click", "type", "key" -notcontains $Cli.Action) { return "ui needs tree, find, click, type or key" }
            if ($Cli.At -and $Cli.At -notmatch '^\s*\d+\s*,\s*\d+\s*$') { return "-At is x,y" }
            if ($Cli.Action -eq "find" -and -not ($Cli.Name -or $Cli.Id -or $Cli.Type)) { return "ui find needs -Name, -Id or -Type" }
            if ($Cli.Action -eq "click" -and -not ($Cli.Name -or $Cli.Id -or $Cli.At)) { return "ui click needs -Name, -Id or -At" }
            if ($Cli.Action -eq "type" -and -not $Cli.Text) { return "ui type needs -Text" }
            if ($Cli.Action -eq "key" -and -not $Cli.Keys) { return "ui key needs -Keys (SendKeys syntax, such as {ESC} or ^s)" }
        }
        "test" { if (-not $Cli.Test.Count -eq -not $Cli.All) { return "test needs -Test names or -All (one of them)" } }
    }
    if ($Cli.Project -and -not (Test-Path -LiteralPath $Cli.Project)) { return "no project $($Cli.Project)" }
    $null
}

# The host thumbnail is RGB565, two bytes a pixel (plus a few trailing bytes).
function ConvertFrom-Rgb565([byte[]]$Bytes, [int]$Width, [int]$Height, [string]$Path) {
    if ($Bytes.Length -lt $Width * $Height * 2) { throw "thumbnail has $($Bytes.Length) bytes, too few for ${Width}x$Height" }
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format16bppRgb565)
    try {
        $data = $bmp.LockBits((New-Object System.Drawing.Rectangle(0, 0, $Width, $Height)), "WriteOnly", $bmp.PixelFormat)
        for ($y = 0; $y -lt $Height; $y++) {
            [Runtime.InteropServices.Marshal]::Copy($Bytes, $y * $Width * 2, [IntPtr]($data.Scan0.ToInt64() + $y * $data.Stride), $Width * 2)
        }
        $bmp.UnlockBits($data)
        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $bmp.Dispose() }
}

# Elevated, or able to use Hyper-V as it is (Hyper-V Administrators). Asking Hyper-V is the only honest test.
function Test-HyperVAccess([string[]]$Names = $script:VmNames) {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { return $true }
    try { [bool]@(Get-VM -Name $Names -ErrorAction Stop).Count } catch { $false }
}

# When a process started, in UTC ticks; 0 when it is gone. CIM answers for processes this user may not open.
function Get-ProcessStart([int]$Id) {
    $p = Get-Process -Id $Id -ErrorAction SilentlyContinue
    if (-not $p) { return [long]0 }
    try { return $p.StartTime.ToUniversalTime().Ticks } catch { }
    $c = Get-CimInstance Win32_Process -Filter "ProcessId=$Id" -ErrorAction SilentlyContinue
    if ($c) { $c.CreationDate.ToUniversalTime().Ticks } else { [long]0 }
}

# A lock file holds "PID start-ticks" of the process that owns the VM. A dead PID, or one that now belongs to a process
# started at another time (reused after a reboot), is a stale lock.
function Get-VmLock([string]$Vm, [string]$Dir = $script:LockDir) {
    $f = Join-Path $Dir "$Vm.lock"
    if (-not (Test-Path $f)) { return $null }
    $owner = 0; $stamp = [long]0
    try {
        $parts = -split "$(Get-Content $f -Raw)"
        [void][int]::TryParse($parts[0], [ref]$owner)
        if ($parts.Count -gt 1) { [void][long]::TryParse($parts[1], [ref]$stamp) }
    }
    catch { }
    $started = if ($owner) { Get-ProcessStart $owner } else { [long]0 }
    # A second of slack: the two ways of asking round differently. A lock with no time is judged by its PID.
    $alive = [bool]($started -and (-not $stamp -or [Math]::Abs($started - $stamp) -lt [TimeSpan]::TicksPerSecond))
    [pscustomobject]@{ Path = $f; Owner = $owner; Alive = $alive }
}

# True when the VM is now locked by $Owner; false when a live process holds it.
function Lock-Vm([string]$Vm, [int]$Owner, [string]$Dir = $script:LockDir) {
    New-Item -ItemType Directory -Force $Dir | Out-Null
    $lock = Get-VmLock $Vm $Dir
    if ($lock) {
        if ($lock.Alive) { return $false }
        Remove-Item $lock.Path -Force -ErrorAction SilentlyContinue
    }
    try {
        $s = [IO.File]::Open((Join-Path $Dir "$Vm.lock"), "CreateNew", "Write", "Read")
        try { $b = [Text.Encoding]::ASCII.GetBytes("$Owner $(Get-ProcessStart $Owner)"); $s.Write($b, 0, $b.Length) } finally { $s.Dispose() }
        $true
    }
    catch [IO.IOException] { $false }
}

# Removes the lock only when $Owner holds it (or nobody alive does).
function Unlock-Vm([string]$Vm, [int]$Owner, [string]$Dir = $script:LockDir) {
    $lock = Get-VmLock $Vm $Dir
    if ($lock -and ($lock.Owner -eq $Owner -or -not $lock.Alive)) { Remove-Item $lock.Path -Force -ErrorAction SilentlyContinue }
}

# The one checkpoint 'clean' among $Snapshots, or nothing. Two would leave reset guessing.
function Select-CleanCheckpoint([string]$Vm, $Snapshots) {
    $clean = @($Snapshots | Where-Object { $_ -and $_.Name -eq "clean" })
    if ($clean.Count -gt 1) {
        Unusable "$Vm has $($clean.Count) checkpoints named 'clean' (from $(@($clean | ForEach-Object CreationTime) -join ', ')): delete all but one in Hyper-V Manager, or take a new one (vm.ps1 checkpoint -VM $Vm replaces them all)"
    }
    if ($clean.Count) { $clean[0] }
}

# What a test run's rows amount to. A test that produced no result, or whose Flare never came up, did not run: it is
# never a pass, and it makes the exit code 200.
function Get-TestOutcome($Rows) {
    $notRun = @($Rows | Where-Object { -not $_.passed -and "not-run", "no-result", "vm", "preflight" -contains $_.kind })
    $passed = @($Rows | Where-Object { $_.passed }).Count
    $failed = @($Rows).Count - $passed - $notRun.Count
    [pscustomobject]@{ Passed = $passed; Failed = $failed; NotRun = @($notRun | ForEach-Object test); Code = $(if ($notRun.Count) { 200 } else { $failed }) }
}

# What goes to the guest: the tree without what a build and the live tests never read.
function Test-ShipPath([string]$Rel) {
    if ($Rel -match '^(docs|docs-site|site|changes|\.git|\.claude)/') { return $false }
    if ($Rel -match '^corpus/' -and $Rel -notmatch '^corpus/DigitalBanking/') { return $false }
    if ($Rel -match '^tests/' -and $Rel -notmatch '^tests/(e2e/|Directory\.Build\.targets$)') { return $false }
    $true
}

# Manifests are path -> hash. Returns what to copy and what to delete.
function Get-ManifestDelta([hashtable]$Old, [hashtable]$New) {
    [pscustomobject]@{
        Changed = @($New.Keys | Where-Object { -not $Old.ContainsKey($_) -or $Old[$_] -ne $New[$_] })
        Removed = @($Old.Keys | Where-Object { -not $New.ContainsKey($_) })
    }
}

function Get-TextHash([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    -join ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text)) | Select-Object -First 4 | ForEach-Object { $_.ToString("x2") })
}

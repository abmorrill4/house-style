# The parts with no Hyper-V in them (covered by Vm.Tests.ps1).

# Returns what is wrong with the arguments, or $null.
function Test-VmArgs($Cli) {
    $verb = $Cli.Verb
    if (-not $verb) { return "no verb. Verbs: $($script:Verbs -join ', ') (Get-Help tests\e2e\vm.ps1)" }
    if ($script:Verbs -notcontains $verb) { return "unknown verb '$verb'. Verbs: $($script:Verbs -join ', ')" }
    if ($Cli.VM -and $Cli.VM -ne $script:VmName) { return "unknown VM '$($Cli.VM)'. The VM is $script:VmName" }
    if ($Cli.Action -and $verb -ne "ui") { return "unexpected argument '$($Cli.Action)'" }
    if (($Cli.Install -or $Cli.Uninstall) -and $verb -ne "health") { return "-Install and -Uninstall only work with health" }
    if ($Cli.Install -and $Cli.Uninstall) { return "health takes -Install or -Uninstall, not both" }
    if ($Cli["Live"] -and $verb -ne "test") { return "-Live only works with test" }
    if ($Cli["Live"] -and $Cli["Record"]) { return "-Record saves the answers and -Live ignores them: use one" }
    if (($Cli.Record -or $Cli.DryRun) -and "test", "docs-shots", "docs-video", "docs-update" -notcontains $verb) { return "-Record and -DryRun only work with test, docs-shots, docs-video and docs-update" }
    if ($Cli["FreshEach"] -and $verb -ne "test") { return "-FreshEach only works with test" }
    if ($Cli["Changed"] -and $verb -ne "test") { return "-Changed only works with test" }
    if (($Cli["Minutes"] -or $Cli["IdleMinutes"]) -and $verb -ne "start") { return "-Minutes and -IdleMinutes only work with start" }
    if ([int]$Cli["Minutes"] -lt 0 -or [int]$Cli["IdleMinutes"] -lt 0 -or [int]$Cli["WaitMinutes"] -lt 0) { return "-Minutes, -IdleMinutes and -WaitMinutes can't be negative" }
    if ($Cli.Only -and "docs-shots", "docs-update" -notcontains $verb) { return "-Only only works with docs-shots and docs-update" }
    if ($Cli.NoPublish -and $verb -ne "docs-update") { return "-NoPublish only works with docs-update" }
    if ($Cli.WhatIf -and "checkpoint", "reset" -notcontains $verb) { return "-WhatIf only works with checkpoint and reset: $verb would really run" }
    if ($verb -eq "start" -and -not $Cli["As"]) { return "start needs -As <name>, a name for your session that no other chat uses (or set HOUSESTYLE_VM_AS)" }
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
        "test" {
            if (@(@(($Cli.Test.Count -gt 0), [bool]$Cli.All, [bool]$Cli["Changed"]) | Where-Object { $_ }).Count -ne 1) { return "test needs -Test names or -All or -Changed (one of them)" }
        }
        "look" {
            if (-not $Cli.File) { return "look needs -File, a spec of the window and its states (tests\e2e\README.md)" }
            if (-not (Test-Path -LiteralPath $Cli.File -PathType Leaf)) { return "no file $($Cli.File)" }
            $problem = Test-LookSpec ([IO.File]::ReadAllText((Resolve-Path -LiteralPath $Cli.File).ProviderPath))
            if ($problem) { return "$($Cli.File): $problem" }
        }
        "docs-video" { if (-not $Cli.Name) { return "docs-video needs -Name, a clip in tests\e2e\media\clips" } }
    }
    if ($Cli.Project -and -not (Test-Path -LiteralPath $Cli.Project)) { return "no project $($Cli.Project)" }
    $null
}

# What is wrong with a look spec, or $null. Its steps are the ones the docs media scripts use (tests\e2e\media\README.md).
function Test-LookSpec([string]$Json) {
    try { $spec = ConvertFrom-Json -InputObject $Json } catch { return "not JSON: $($_.Exception.Message)" }
    $steps = "open", "click", "hover", "type", "keys", "select", "command", "hook", "waitPane", "waitDialog", "waitBox", "close", "pause", "sizeDialog", "widenPane", "trackChanges"
    $known = "title", "open", "states", "tabs", "minSize", "after"
    foreach ($p in @($spec.PSObject.Properties | ForEach-Object Name)) { if ($known -notcontains $p) { return "unknown field '$p' (fields: $($known -join ', '))" } }
    if (-not $spec.PSObject.Properties["open"]) { return "needs 'open', the steps that bring up the window" }
    $lists = @(, @($spec.open))
    if ($spec.PSObject.Properties["after"]) { $lists += , @($spec.after) }
    $names = @()
    if ($spec.PSObject.Properties["states"]) {
        foreach ($state in @($spec.states)) {
            if (-not $state.PSObject.Properties["name"] -or $state.name -notmatch '^[a-z0-9-]+$') { return "each state has a name of lower-case letters, digits and dashes" }
            if ($names -contains $state.name) { return "state '$($state.name)' is listed twice" }
            if (-not $state.PSObject.Properties["steps"]) { return "state '$($state.name)' has no steps" }
            $names += $state.name
            $lists += , @($state.steps)
        }
    }
    foreach ($list in $lists) {
        foreach ($step in @($list)) {
            if (-not $step.PSObject.Properties["do"] -or $steps -notcontains $step.do) { return "unknown step $(ConvertTo-Json -InputObject $step -Compress -Depth 4)" }
        }
    }
    if ($spec.PSObject.Properties["tabs"] -and -not ($spec.tabs -ge 0 -and $spec.tabs -le 100)) { return "tabs is the most Tab presses to follow, 0 to 100" }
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
function Test-HyperVAccess {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { return $true }
    try { [bool](Get-VM -Name $script:VmName -ErrorAction Stop) } catch { $false }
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
    # Looking at a stale lock and replacing it is one step for one process, or two could each remove the other's.
    try { $guard = [IO.File]::Open((Join-Path $Dir "$Vm.guard"), "OpenOrCreate", "ReadWrite", "None") }
    catch [IO.IOException] { return $false }
    try {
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
    finally { $guard.Dispose() }
}

# Hands the lock from $From to $To in one step, so nobody waiting can get in between. False when $From doesn't hold it.
function Move-VmLock([string]$Vm, [int]$From, [int]$To, [string]$Dir = $script:LockDir) {
    try { $guard = [IO.File]::Open((Join-Path $Dir "$Vm.guard"), "OpenOrCreate", "ReadWrite", "None") }
    catch [IO.IOException] { return $false }
    try {
        $lock = Get-VmLock $Vm $Dir
        if (-not ($lock -and $lock.Alive -and $lock.Owner -eq $From)) { return $false }
        [IO.File]::WriteAllText($lock.Path, "$To $(Get-ProcessStart $To)")
        $true
    }
    finally { $guard.Dispose() }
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
        Unusable "$Vm has $($clean.Count) checkpoints named 'clean' (from $(@($clean | ForEach-Object CreationTime) -join ', ')): delete all but one in Hyper-V Manager, or take a new one (vm.ps1 checkpoint replaces them all)"
    }
    if ($clean.Count) { $clean[0] }
}

# What to do with the checkpoints before using them. A 'checkpoint' that died after removing 'clean' and before the
# rename left the only good one as 'clean-new': that one becomes 'clean'. Any other 'clean-new' is a leftover.
function Get-CheckpointRepair($Snapshots) {
    $new = @($Snapshots | Where-Object { $_ -and $_.Name -eq "clean-new" } | Sort-Object CreationTime -Descending)
    $promote = $null
    if ($new.Count -and -not @($Snapshots | Where-Object { $_ -and $_.Name -eq "clean" }).Count) {
        $promote = $new[0]
        $new = @($new | Select-Object -Skip 1)
    }
    @{ Promote = $promote; Remove = $new }
}

# What a test run's rows amount to. A test that produced no result, or whose Flare never came up, did not run: it is
# never a pass, and it makes the exit code 200.
function Get-TestOutcome($Rows) {
    $notRun = @($Rows | Where-Object { -not $_.passed -and "not-run", "no-result", "vm", "preflight" -contains $_.kind })
    $passed = @($Rows | Where-Object { $_.passed }).Count
    $failed = @($Rows).Count - $passed - $notRun.Count
    [pscustomobject]@{ Passed = $passed; Failed = $failed; NotRun = @($notRun | ForEach-Object test); Code = $(if ($notRun.Count) { 200 } else { $failed }) }
}

# The row for one test from the results.json its guest run left. A file that is missing, cut short, empty or about
# another test is that test's row too, a failed one: it never vanishes.
function Read-TestRow([string]$Json, [string]$Test, [string]$Why) {
    $row = $null; $problem = "no results.json"
    if (Test-Path -LiteralPath $Json) {
        try {
            $parsed = Get-Content -LiteralPath $Json -Raw | ConvertFrom-Json
            $row = @($parsed | ForEach-Object { $_ } | Where-Object { $_ -and $_.PSObject.Properties["test"] -and $_.test -eq $Test -and $_.PSObject.Properties["passed"] })[0]
            if (-not $row) { $problem = "results.json has no row for this test" }
        }
        catch { $problem = "results.json can't be read: $($_.Exception.Message)" }
    }
    if (-not $row) { $row = [pscustomobject]@{ test = $Test; passed = $false; kind = "no-result"; seconds = 0; error = "$problem ($Why)" } }
    $row
}

# Exactly one row for each requested test, whatever happened on the way.
function Complete-TestRows($Rows, [string[]]$Tests, [string]$Why) {
    foreach ($t in $Tests) {
        $mine = @($Rows | Where-Object { $_.test -eq $t })
        if ($mine.Count) { $mine[-1] }
        else { [pscustomobject]@{ test = $t; passed = $false; kind = "not-run"; seconds = 0; error = $Why } }
    }
}

# What Windows says about its own licence: minutes of grace left and LicenseStatus (1 = licensed). A permanent
# licence has 0 minutes and status 1; 0 minutes with any other status is an evaluation that has run out.
function Get-WindowsExpiry($Minutes, $Status) {
    $days = $null; $fault = $null
    if ($null -ne $Minutes) {
        if ($Minutes -gt 0) {
            $days = [int][math]::Floor($Minutes / 1440)
            if ($days -lt 30) { $fault = "Windows evaluation ends in $days days" }
        }
        elseif ($Status -ne 1) { $days = 0; $fault = "Windows evaluation has expired (licence status $Status)" }
    }
    [pscustomobject]@{ DaysLeft = $days; Fault = $fault }
}

# The live tests a change calls for, from tests\e2e\areas.json: the branch's own tests (a test or recording it changed),
# the tests of the areas its source files are in, and the smoke tests. A change under "everything" runs them all. A source
# file no area names under anything the harness or the plugin build reads (src, tests\e2e, scripts, tools, ref, lib,
# installer) runs everything too; any other is returned as Unmapped, to be said out loud. release.ps1 doesn't use this: it runs every test.
function Select-ChangedTests([string[]]$Changed, [string[]]$AllTests, $Map) {
    $picked = New-Object System.Collections.Generic.List[string]
    $unmapped = @()
    $live = $false
    foreach ($f in @($Changed | Where-Object { $_ } | ForEach-Object { $_.Replace('\', '/') })) {
        if ($f -match '^tests/e2e/tests/([^/]+?)(\.ps1$|\.recording/)') {
            if ($AllTests -contains $Matches[1]) { $picked.Add($Matches[1]); $live = $true }
            continue
        }
        if ($f -notlike "*.Tests.ps1" -and @($Map.everything | Where-Object { $f -like $_ }).Count) { return [pscustomobject]@{ All = $true; Tests = @($AllTests); Because = $f; Unmapped = @() } }
        $areas = @($Map.areas | Where-Object { @($_.paths | Where-Object { $f -like $_ }).Count })
        if ($areas.Count) {
            foreach ($pattern in @($areas | ForEach-Object { $_.tests })) { foreach ($t in @($AllTests | Where-Object { $_ -like $pattern })) { $picked.Add($t) } }
        }
        # Plugin source is never "no effect": a README-like pattern must not swallow it.
        elseif (($f -notmatch '^src/' -or $f -like "*/CLAUDE.md") -and @($Map.noLiveTests | Where-Object { $f -like $_ }).Count) { continue }
        elseif ($f -match '^(src|tests/e2e|scripts|tools|ref|lib|installer)/') { return [pscustomobject]@{ All = $true; Tests = @($AllTests); Because = $f; Unmapped = @() } }
        else { $unmapped += $f }
        $live = $true
    }
    if ($live) { foreach ($t in @($Map.smoke)) { $picked.Add($t) } }
    [pscustomobject]@{ All = $false; Tests = @($AllTests | Where-Object { $picked -contains $_ }); Because = $null; Unmapped = $unmapped }
}

# One line per VM job in timings.jsonl, so where the time goes is read, not guessed. Never fails the job.
function Add-Timing([string]$What, $Seconds) {
    try {
        $row = [ordered]@{ at = (Get-Date -Format s); what = $What; seconds = $Seconds }
        New-Item -ItemType Directory -Force $script:OutRoot | Out-Null
        Add-Content -LiteralPath (Join-Path $script:OutRoot "timings.jsonl") (ConvertTo-Json -InputObject $row -Compress -Depth 4)
    }
    catch { Note "vm: timing not written: $($_.Exception.Message)" }
}

function Get-Seconds([Diagnostics.Stopwatch]$Watch) { [Math]::Round($Watch.Elapsed.TotalSeconds, 1) }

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

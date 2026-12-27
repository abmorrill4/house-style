# Talking to a VM: PowerShell Direct (session 0, no desktop), jobs in the desktop session, the host's view of the screen.

function Connect-Guest([string]$Vm) {
    $cred = Import-Clixml (Join-Path $script:VmDir "factory-credential.xml")
    try { New-PSSession -VMName $Vm -Credential $cred }
    catch {
        $m = $_.Exception.Message
        $state = (Get-VM -Name $Vm).State   # asked only now: loading the Hyper-V module costs a second on every command
        if ($state -ne "Running") { Unusable "$Vm is $state, not running" }
        if ($m -match 'credential is invalid|user name or password') { Unusable "${Vm}: sign-in failed, the saved password is rejected" }
        Unusable "${Vm}: PowerShell Direct failed: $($m -replace '\s+', ' ')"
    }
}

# Starts a VM that is off, and waits for PowerShell Direct and the signed-in desktop.
function Wait-Guest([string]$Vm, [int]$Minutes = 4) {
    if ((Get-VM -Name $Vm).State -ne "Running") { Say "starting $Vm"; Start-VM -Name $Vm }
    $until = (Get-Date).AddMinutes($Minutes)
    while ($true) {
        $s = $null
        try {
            $s = Connect-Guest $Vm
            if (Invoke-Command -Session $s { @(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -gt 0).Count }) { return $s }
            $last = "nobody is signed in to the desktop"
        }
        catch { $last = $_.Exception.Message }
        if ($s) { Remove-PSSession $s }
        if ((Get-Date) -gt $until -or $last -match 'saved password') { Unusable "${Vm}: not ready: $last" }
        Start-Sleep 5
    }
}

# Runs $Code (PowerShell text) as the signed-in factory user, un-elevated, in the desktop session (a scheduled task).
# guest\job.ps1 enforces the timeout inside the guest, so a hung command dies even if this process does.
function Start-GuestJob($Session, [string]$Code, [int]$TimeoutSec = 120, [hashtable]$Env = @{}) {
    $id = "{0}-{1}" -f (Get-Date -Format "HHmmssfff"), (Get-Random -Maximum 9999)
    $files = @{}
    foreach ($n in "job", "main", "preamble") { $files["$n.ps1"] = [IO.File]::ReadAllText((Join-Path $PSScriptRoot "guest\$n.ps1")) }
    $files["user.ps1"] = $Code
    Invoke-Command -Session $Session -ArgumentList $script:Guest, $id, $files, $Env, $TimeoutSec {
        param($root, $id, $files, $vars, $timeout)
        $d = "$root\jobs\$id"
        New-Item -ItemType Directory -Force $d | Out-Null
        foreach ($n in $files.Keys) { Set-Content "$d\$n" $files[$n] -Encoding UTF8 }
        # Read and deleted by main.ps1 first thing: AI keys never stay on the guest's disk.
        if ($vars.Count) { $vars | ConvertTo-Json | Set-Content "$d\env.json" }
        # conhost --headless: a console window, even a hidden one, takes the foreground from Flare and with it the keys.
        # schtasks, not the ScheduledTasks cmdlets: those take about 2 s more for every command. /it is the desktop session.
        $run = "conhost.exe --headless powershell.exe -NoProfile -ExecutionPolicy Bypass -File $d\job.ps1 -TimeoutSec $timeout"
        $null = schtasks.exe /create /tn "hsvm-$id" /tr $run /sc once /st 23:59 /ru "$env:COMPUTERNAME\factory" /it /rl limited /f 2>&1
        if ($LASTEXITCODE) { throw "schtasks /create failed ($LASTEXITCODE)" }
        $null = schtasks.exe /run /tn "hsvm-$id" 2>&1
        if ($LASTEXITCODE) { throw "schtasks /run failed ($LASTEXITCODE)" }
    }
    [pscustomobject]@{ Id = $id; Session = $Session; Deadline = (Get-Date).AddSeconds($TimeoutSec + 60); Started = Get-Date }
}

function Test-GuestJob($Job) {
    Invoke-Command -Session $Job.Session -ArgumentList "$script:Guest\jobs\$($Job.Id)\exit.txt" { param($f) Test-Path $f }
}

# Out, Err, Code; removes the task and the job's folder. -Keep names files of the job folder to copy to the host first.
function Receive-GuestJob($Job, [hashtable]$Keep = @{}) {
    foreach ($k in $Keep.Keys) {
        $src = "$script:Guest\jobs\$($Job.Id)\$k"
        if (Invoke-Command -Session $Job.Session -ArgumentList $src { param($f) Test-Path $f }) { Copy-Item $src -Destination $Keep[$k] -FromSession $Job.Session -Force }
    }
    Invoke-Command -Session $Job.Session -ArgumentList $script:Guest, $Job.Id {
        param($root, $id)
        $d = "$root\jobs\$id"
        $read = { param($f) if (-not (Test-Path $f)) { return "" }; $s = New-Object IO.FileStream($f, "Open", "Read", "ReadWrite"); try { (New-Object IO.StreamReader($s, [Text.Encoding]::UTF8)).ReadToEnd() } finally { $s.Dispose() } }
        $code = "$(& $read "$d\exit.txt")".Trim()
        $r = [pscustomobject]@{ Out = [string](& $read "$d\out.txt"); Err = [string](& $read "$d\err.txt"); Code = $(if ($code -ne "") { [int]$code } else { $null }) }
        $null = schtasks.exe /delete /tn "hsvm-$id" /f 2>&1
        Remove-Item $d -Recurse -Force -ErrorAction SilentlyContinue
        $r
    }
}

function Invoke-GuestJob($Session, [string]$Code, [int]$TimeoutSec = 120, [hashtable]$Keep = @{}, [hashtable]$Env = @{}) {
    $job = Start-GuestJob $Session $Code $TimeoutSec $Env
    while (-not (Test-GuestJob $job)) {
        if ((Get-Date) -gt $job.Deadline) {
            $null = Receive-GuestJob $job
            Unusable "a command got no answer from the desktop session (is factory signed in and the screen unlocked?)"
        }
        Start-Sleep -Milliseconds 200
    }
    Receive-GuestJob $job $Keep
}

# A job of the tool's own that has to work: its error output becomes the failure.
function Invoke-GuestStep($Session, [string]$What, [string]$Code, [int]$TimeoutSec = 300) {
    $r = Invoke-GuestJob $Session $Code $TimeoutSec
    if ($r.Code -ne 0) { throw "$What failed (exit $($r.Code)):`n$($r.Out.TrimEnd())`n$($r.Err.TrimEnd())" }
    $r.Out.TrimEnd()
}

# A guest\*.ps1 script with its arguments, as job text. The arguments travel as base64 data, never as script: no value
# can end a string (PowerShell also ends a single-quoted one at the curly apostrophes).
function Get-GuestCall([string]$ScriptName, [hashtable]$Params = @{}) {
    $text = [IO.File]::ReadAllText((Join-Path $PSScriptRoot "guest\$ScriptName.ps1"))
    $data = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($Params | ConvertTo-Json -Depth 4 -Compress)))
    "`$a = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('$data')) | ConvertFrom-Json`n$text"
}

# The screen as the host sees it. Works at a lock screen and when the guest is unreachable.
function Save-Thumbnail([string]$Vm, [string]$Path) {
    $ns = "root\virtualization\v2"
    $system = Get-CimInstance -Namespace $ns -ClassName Msvm_ComputerSystem -Filter "ElementName='$Vm'"
    $settings = Get-CimAssociatedInstance $system -ResultClassName Msvm_VirtualSystemSettingData -Association Msvm_SettingsDefineState
    $svc = Get-CimInstance -Namespace $ns -ClassName Msvm_VirtualSystemManagementService
    $r = Invoke-CimMethod $svc -MethodName GetVirtualSystemThumbnailImage -Arguments @{ TargetSystem = $settings; WidthPixels = [uint16]1920; HeightPixels = [uint16]1080 }
    if ($r.ReturnValue -ne 0 -or -not $r.ImageData) { throw "Hyper-V gave no thumbnail of $Vm (code $($r.ReturnValue))" }
    New-Item -ItemType Directory -Force (Split-Path $Path) | Out-Null
    ConvertFrom-Rgb565 ([byte[]]$r.ImageData) 1920 1080 $Path
}

function New-ShotPath([string]$Vm) { Join-Path $script:OutRoot ("shots\{0}-{1}.png" -f $Vm, (Get-Date -Format "yyyyMMdd-HHmmss-fff")) }

# ---- shipping the working tree

function Get-Manifest([string]$Root, [string[]]$Files) {
    $m = @{}
    $sha = [Security.Cryptography.SHA256]::Create()
    foreach ($f in $Files) {
        $p = Join-Path $Root $f
        if (Test-Path -LiteralPath $p -PathType Leaf) { $m[$f] = [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($p))) }
    }
    $m
}

# Tracked and untracked files of this checkout, uncommitted changes included.
function Get-TreeManifest {
    $files = @(git -C $script:Repo -c core.quotePath=false ls-files -co --exclude-standard)
    if ($LASTEXITCODE -or -not $files.Count) { throw "git ls-files found nothing in $script:Repo" }
    Get-Manifest $script:Repo @($files | Where-Object { Test-ShipPath $_ })
}

# <head> or <head>.dirty.<hash of what goes into the plugin>. It is built into the DLL, so status can read it back.
function Get-BuildId([hashtable]$Manifest) {
    $head = "$(git -C $script:Repo rev-parse --short HEAD)".Trim()
    if (-not @(git -C $script:Repo status --porcelain -- src styleguide).Count) { return $head }
    $lines = [string[]]@($Manifest.Keys | Where-Object { $_ -match '^(src|styleguide)/' } | ForEach-Object { "$_ $($Manifest[$_])" })
    [Array]::Sort($lines, [StringComparer]::Ordinal)
    "$head.dirty.$(Get-TextHash ($lines -join "`n"))"
}

function Send-Files($Session, [string]$Root, [string[]]$Files, [string]$Destination) {
    if (-not $Files.Count) { return }
    Add-Type -AssemblyName System.IO.Compression.FileSystem, System.IO.Compression
    $zip = Join-Path ([IO.Path]::GetTempPath()) ("hsvm-$PID-" + (Get-Random) + ".zip")
    try {
        $z = [IO.Compression.ZipFile]::Open($zip, "Create")
        try { foreach ($f in $Files) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, (Join-Path $Root $f), $f, "Fastest") } }
        finally { $z.Dispose() }
        Invoke-Command -Session $Session -ArgumentList $script:Guest { param($r) New-Item -ItemType Directory -Force $r | Out-Null }
        Copy-Item $zip -Destination "$script:Guest\ship.zip" -ToSession $Session -Force
        Invoke-Command -Session $Session -ArgumentList "$script:Guest\ship.zip", $Destination {
            param($zip, $dest)
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $z = [IO.Compression.ZipFile]::OpenRead($zip)
            try {
                foreach ($e in $z.Entries) {
                    $p = Join-Path $dest $e.FullName
                    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p))
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $p, $true)
                    [IO.File]::SetLastWriteTime($p, (Get-Date))   # newer than the last build, so an incremental build sees it
                }
            }
            finally { $z.Dispose() }
            Remove-Item $zip
        }
    }
    finally { Remove-Item $zip -ErrorAction SilentlyContinue }
}

# A -Project argument (folder or .flprj) goes to C:\hsvm\fixture.
function Send-Project($Session, [string]$Project) {
    $p = (Resolve-Path -LiteralPath $Project).ProviderPath
    if (Test-Path -LiteralPath $p -PathType Leaf) { $p = Split-Path $p }
    if (-not (Get-ChildItem -LiteralPath $p -Filter *.flprj)) { throw "no .flprj in $p" }
    $files = @(Get-ChildItem -LiteralPath $p -Recurse -File | ForEach-Object { $_.FullName.Substring($p.TrimEnd('\').Length + 1) })
    Invoke-Command -Session $Session -ArgumentList "$script:Guest\fixture" { param($d) Remove-Item $d -Recurse -Force -ErrorAction SilentlyContinue }
    Send-Files $Session $p $files "$script:Guest\fixture"
}

# After a job on a VM with no session: nothing of the tool's stays behind.
function Remove-EmptyRoot($Session) {
    Invoke-Command -Session $Session -ArgumentList $script:Guest {
        param($r)
        if ((Test-Path $r) -and -not (Test-Path "$r\tree") -and -not (Get-ChildItem "$r\jobs" -ErrorAction SilentlyContinue)) { Remove-Item $r -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

# Takes everything this tool put on the guest away again. Only called by whoever holds the VM.
function Clear-Guest($Session, [switch]$NewBaseline) {
    $state = Get-Content (Join-Path $PSScriptRoot "guest\flare-state.ps1") -Raw
    Invoke-Command -Session $Session -ArgumentList $script:Guest, ${function:Get-FlareAppDir}.ToString(), $state, ([bool]$NewBaseline) {
        param($root, $find, $state, $newBaseline)
        Get-ScheduledTask -TaskName "hsvm-*" -ErrorAction SilentlyContinue | ForEach-Object { Stop-ScheduledTask -TaskName $_.TaskName -ErrorAction SilentlyContinue; Unregister-ScheduledTask -TaskName $_.TaskName -Confirm:$false -ErrorAction SilentlyContinue }
        Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -like "*$root\*" } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
        # Flare stays listed, its DLLs still locked, for a moment after it exits: wait until it is gone.
        foreach ($i in 1..60) {
            $left = @(Get-Process Flare -ErrorAction SilentlyContinue)
            if (-not $left.Count) { break }
            $left | Where-Object { -not $_.HasExited } | Stop-Process -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 500
        }
        # Flare's own settings, with Flare closed: back to the recorded state, or record it when there is none yet.
        . ([scriptblock]::Create($state))
        if ($newBaseline -or -not (Test-Path $script:FlareBaseline)) { Save-FlareState $script:FlareBaseline }
        else { Restore-FlareState $script:FlareBaseline }
        if ((Test-Path "$root\tree") -and (Get-Command dotnet -ErrorAction SilentlyContinue)) { $ErrorActionPreference = "Continue"; dotnet build-server shutdown *> $null }
        $flare = & ([scriptblock]::Create($find))
        if ($flare -and (Test-Path "$flare\Plugins\FlareAI")) { Remove-Item "$flare\Plugins\FlareAI" -Recurse -Force }
        # What the plugin keeps outside a run's folder. Another branch's build must not find it.
        foreach ($kept in "AppData\Roaming\FlareAI", "AppData\Local\FlareAI", "AppData\Local\HouseStyle", "AppData\Local\Temp\FlareAI-markers", "Documents\House Style Practice") {
            Remove-Item "C:\Users\factory\$kept" -Recurse -Force -ErrorAction SilentlyContinue
        }
        if (Test-Path "$root\rundirs.txt") { Get-Content "$root\rundirs.txt" | Where-Object { $_ -like 'C:\HouseStyle\e2e\*' } | ForEach-Object { Remove-Item $_ -Recurse -Force -ErrorAction SilentlyContinue } }
        foreach ($i in 1..10) {
            if (-not (Test-Path $root)) { break }
            Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 500
        }
        if (Test-Path $root) { throw "could not remove $root" }
    }
}

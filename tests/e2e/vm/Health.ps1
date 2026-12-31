# health: whether the VM is usable, plus the expiry dates and a release that is stuck, and a Den Den notice to the owner
# when the answer changes.
#
# Files in G:\HouseStyle\vm:
#   health.json         what the guests can't say: { "flareSubscriptionEnds": "yyyy-MM-dd" }. Edit it after a renewal.
#   health-state.json   what the owner was last told (written here, never by hand)
#   health.log          the last run's output
#
# One fault episode is one Den Den "notice". Filing it pushes the owner's phone, a change or the weekly reminder pushes
# the same notice again, and when the faults clear it says so and is closed. The owner can close it sooner.

$script:DenDen = "https://den-agents.praeviderant.com/api"
$script:DenDenToken = Join-Path $env:USERPROFILE ".config\denden\token"
$script:HealthTask = "HouseStyleVmHealth"

function Invoke-DenDen([string]$Method, [string]$Path, $Body, [hashtable]$Headers = @{}) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    if (-not (Test-Path $script:DenDenToken)) { throw "no Den Den token at $script:DenDenToken" }
    $req = @{ Method = $Method; Uri = "$script:DenDen/$Path"; TimeoutSec = 30
        Headers = @{ Authorization = "Bearer $([IO.File]::ReadAllText($script:DenDenToken).Trim())" } + $Headers }
    if ($Body) { $req.Body = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 4)); $req.ContentType = "application/json; charset=utf-8" }
    Invoke-RestMethod @req
}

# The faults that are true whatever a session or a run is doing on the VM.
$script:LastingFault = '^(no such VM|Windows evaluation|the guest password expires|only [\d.]+ GB free)'

# Everything wrong right now, one line each. While a session or a run holds the VM, the rest of what its status says is
# that work in progress (Flare closed, being reinstalled, rebooting), so what was last reported for it stands.
function Get-HealthFaults([datetime]$Now, [string[]]$Known) {
    $faults = @()
    $vm = $script:VmName
    try {
        $status = Get-VmStatus $vm
        $mine = @($status.faults)
        if ($status.lock -and $status.lock -ne "free") {
            $before = @($Known | Where-Object { $_ -and $_.StartsWith("${vm}: ") } | ForEach-Object { $_.Substring($vm.Length + 2) })
            # With the guest unread (rebooting, off), the lasting faults can't be seen either, so those stand too.
            if ($null -ne $status.freeGB) { $before = @($before | Where-Object { $_ -notmatch $script:LastingFault }) }
            $mine = @(@($mine | Where-Object { $_ -match $script:LastingFault }) + $before | Select-Object -Unique)
        }
        $faults += @($mine | ForEach-Object { "${vm}: $_" })
    }
    catch { $faults += "${vm}: the status check itself failed: $($_.Exception.Message)" }
    $faults += @(Get-WeeklyFreshFault)
    $faults += @(Get-ReleaseFault)
    $config = Join-Path $script:VmDir "health.json"
    try {
        $ends = [datetime]::ParseExact((Get-Content $config -Raw -ErrorAction Stop | ConvertFrom-Json).flareSubscriptionEnds, "yyyy-MM-dd", [Globalization.CultureInfo]::InvariantCulture)
        $days = [int]($ends - $Now.Date).TotalDays
        if ($days -lt 0) { $faults += "the Flare subscription ended $($ends.ToString('yyyy-MM-dd'))" }
        elseif ($days -le 30) { $faults += "the Flare subscription ends $($ends.ToString('yyyy-MM-dd')), in $days days" }
    }
    catch { $faults += "can't read the Flare subscription end date from $config ($($_.Exception.Message))" }
    @($faults)
}

# A change that has waited a day for a release, whatever stopped it. The owner's channel says so too, from a check that
# doesn't run on this PC. This one is for the day that one is broken.
function Read-ReleaseState { $ErrorActionPreference = "Continue"; node (Join-Path $script:Repo "scripts\release\releases.mjs") status --json | Out-String }
function Get-ReleaseFault {
    try {
        $s = Read-ReleaseState | ConvertFrom-Json
        if (-not $s -or -not $s.PSObject.Properties["stuck"]) { throw "no answer from releases.mjs" }
        if ($s.stuck) { "a release has been stuck for $([int]$s.hours) hours: $($s.why)" }
    }
    catch { "can't tell whether a release is stuck ($($_.Exception.Message))" }
}

# A fault without its counts and dates, so "ends in 29 days" is the same fault tomorrow.
function Get-FaultKeys([string[]]$Faults) { @($Faults | ForEach-Object { $_ -replace '\d+([.\-]\d+)*', '#' } | Sort-Object -Unique) }

# What there is to tell: new, changed, reminder, cleared, or nothing.
function Get-HealthNews([string[]]$Keys, $State, [datetime]$Now) {
    $before = @(Get-FaultKeys @($State.faults | Where-Object { $_ }))
    if (-not $Keys.Count) { if ($before.Count) { return "cleared" }; return $null }
    if (-not $before.Count) { return "new" }
    if (($Keys -join "`n") -ne ($before -join "`n")) { return "changed" }
    if (($Now.Date - ([datetime]$State.told).Date).TotalDays -ge 7) { return "reminder" }
    $null
}

# A state file that can't be read counts as empty: the next telling starts afresh rather than every run failing.
function Read-HealthState {
    $s = [pscustomobject]@{ faults = @(); told = $null; episode = $null; createKey = $null; unreadable = $null }
    $f = Join-Path $script:VmDir "health-state.json"
    if (-not (Test-Path $f)) { return $s }
    try {
        $saved = Get-Content $f -Raw | ConvertFrom-Json
        if ($saved -isnot [pscustomobject]) { throw "it is not a JSON object" }
        $read = @{}
        foreach ($p in $saved.PSObject.Properties) { $read[$p.Name] = $p.Value }
        $s.faults = @($read["faults"] | Where-Object { $_ })
        if ($read["told"]) { $s.told = ([datetime]$read["told"]).ToString("yyyy-MM-dd") }
        if ($read["episode"]) { $s.episode = [int]$read["episode"] }
        $s.createKey = $read["createKey"]
        if ($s.faults.Count -and -not $s.told) { throw "it has faults but no date" }
    }
    catch {
        $s.faults = @(); $s.told = $null; $s.episode = $null; $s.createKey = $null
        $s.unreadable = $_.Exception.Message
    }
    $s
}

function Save-HealthState($State) {
    $State | Select-Object faults, told, episode, createKey | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $script:VmDir "health-state.json") -Encoding UTF8
}

# The episode's notice while it is still open, else nothing. Throws when Den Den can't say.
function Get-OpenNotice($State) {
    if (-not $State.episode) { return }
    try { $t = Invoke-DenDen GET "tickets/$($State.episode)" }
    catch { if ($_.Exception.Message -match '\(404\)') { return }; throw }
    if ($t.type -eq "notice" -and $t.status -eq "open") { $t }
}

# New words on the notice, then open to open, which pushes the phone again.
function Update-Notice($Notice, [string]$Title, [string]$Text) {
    $null = Invoke-DenDen PATCH "tickets/$($Notice.id)" @{ title = $Title; fields = @{ description = $Text } } @{ "If-Match" = "$($Notice.row_version)" }
    $null = Invoke-DenDen POST "tickets/$($Notice.id)/moves" @{ to = "open"; note = $Title }
}

# Returns the notice that told it, or nothing when the owner has closed the one there was to clear. Throws when the
# telling failed, so nothing is recorded as told.
function Send-HealthNews([string]$News, [string[]]$Faults, $State) {
    $title = switch ($News) {
        "cleared" { "House Style test VM: all clear" }
        default {
            $more = if ($Faults.Count -gt 1) { " (and $($Faults.Count - 1) more)" }
            "$(@{ new = 'House Style test VM'; changed = 'House Style test VM, changed'; reminder = 'House Style test VM, still' }[$News]): $($Faults[0])$more"
        }
    }
    if ($title.Length -gt 200) { $title = $title.Substring(0, 197) + "..." }
    $text = if ($Faults.Count) { ($Faults | ForEach-Object { "- $_" }) -join "`n" } else { "Every fault reported earlier is gone." }

    $notice = Get-OpenNotice $State
    if ($notice) { Update-Notice $notice $title $text; return $notice.id }
    if ($News -eq "cleared") { return }

    # The same create key until the filing is known to have worked, so a retry doesn't file a second notice.
    $new = @{ type = "notice"; title = $title; fields = @{ description = $text } }
    foreach ($attempt in 1, 2) {
        if (-not $State.createKey) { $State.createKey = [guid]::NewGuid().ToString("n"); Save-HealthState $State }
        $new.idempotency_key = "hs-health-$($State.createKey)"
        $t = Invoke-DenDen POST "tickets" $new
        if ($t.status -eq "open") { break }
        $State.createKey = $null   # an earlier try's notice, closed since
    }
    if ($t.title -ne $title) { Update-Notice $t $title $text }   # an earlier try's notice, with older words
    $State.episode = $t.id
    $State.createKey = $null
    $t.id
}

# Closes the episode's notice once nothing is wrong. One that can't be closed now is tried again by the next run.
function Close-Notice($State, $Log) {
    try {
        $notice = Get-OpenNotice $State
        if ($notice) { $null = Invoke-DenDen POST "tickets/$($notice.id)/moves" @{ to = "closed" } }
        $State.episode = $null
        Save-HealthState $State
    }
    catch { $Log.Add("could not close notice $($State.episode): $($_.Exception.Message)") }
}

# 0: the owner is up to date, faults or not. 1: there was something to tell and it could not be told.
function Invoke-HealthCheck([datetime]$Now = (Get-Date)) {
    $log = New-Object System.Collections.Generic.List[string]
    $log.Add("$($Now.ToString('yyyy-MM-dd HH:mm')) health check")
    $code = 0
    try {
        $state = Read-HealthState
        $faults = @(Get-HealthFaults $Now $state.faults)
        foreach ($f in $faults) { $log.Add("fault: $f") }
        if (-not $faults.Count) { $log.Add("healthy") }
        if ($state.unreadable) { $log.Add("health-state.json can't be read ($($state.unreadable)), starting over") }
        $news = Get-HealthNews @(Get-FaultKeys $faults) $state $Now
        if ($news) {
            $notice = Send-HealthNews $news $faults $state
            $state.faults = $faults; $state.told = $Now.ToString("yyyy-MM-dd")
            $log.Add($(if ($notice) { "told the owner ($news), Den Den notice $notice" } else { "cleared, and the owner had already closed the notice" }))
        }
        else { $log.Add("nothing new to tell") }
        if (-not $state.faults.Count) { $state.createKey = $null }
        Save-HealthState $state
        if (-not $state.faults.Count -and $state.episode) { Close-Notice $state $log }
    }
    catch { $log.Add("could not finish: $($_.Exception.Message)"); $code = 1 }
    foreach ($l in $log) { Say $l }
    Set-Content (Join-Path $script:VmDir "health.log") $log -Encoding UTF8
    $code
}

# Daily at 9:00, as this user, hidden, elevated (Hyper-V), and at the next chance if the PC was off.
function Install-HealthTask {
    $entry = Join-Path $script:Repo "tests\e2e\vm.ps1"
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $launcher = Join-Path $script:Repo "tests\e2e\vm\health.vbs"
    $action = New-ScheduledTaskAction -Execute "wscript.exe" -Argument "//B //NoLogo `"$launcher`" `"$entry`""
    $trigger = New-ScheduledTaskTrigger -Daily -At "9:00"
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 5)
    $null = Register-ScheduledTask -TaskName $script:HealthTask -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force `
        -Description "House Style test VM: daily health check, tells the owner through Den Den (tests\e2e\vm.ps1 health)"
    Say "registered $script:HealthTask, daily at 9:00, running $entry"
}

function Uninstall-HealthTask {
    if (Get-ScheduledTask -TaskName $script:HealthTask -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $script:HealthTask -Confirm:$false
        Say "removed $script:HealthTask"
    }
    else { Say "$script:HealthTask is not registered" }
}

# Once the release check runs on a kept Flare, Sunday runs every test both ways: a difference puts the release check back
# to running both, and failures of the per-test run are kept in weekly-fresh.json for the daily check to report.
function Invoke-WeeklyRun([string]$Out, [string[]]$With) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $script:Repo "tests\e2e\vm.ps1") test -All -As weekly-fresh -WaitMinutes 120 -Out $Out @With | ForEach-Object { Say $_ }
    try { Get-Content (Join-Path $Out "results.json") -Raw -ErrorAction Stop | ConvertFrom-Json | ForEach-Object { $_ } | Where-Object { $_ } } catch { }
}

# True when it ran.
function Invoke-WeeklyFresh([datetime]$Now = (Get-Date)) {
    $note = Join-Path $script:VmDir "weekly-fresh.json"
    $comparisons = Join-Path $script:OutRoot "release\reuse-compare.json"
    if ($Now.DayOfWeek -ne "Sunday" -or -not (Test-ReusePromoted $comparisons)) { return $false }
    $last = try { (Get-Content $note -Raw -ErrorAction Stop | ConvertFrom-Json).date } catch { $null }
    if ($last -eq $Now.ToString("yyyy-MM-dd")) { return $false }
    $out = Join-Path $script:OutRoot ("weekly-fresh-" + $Now.ToString("yyyyMMdd"))
    $fresh = @(Invoke-WeeklyRun $out @("-FreshEach"))
    $kept = @(Invoke-WeeklyRun (Join-Path $out "reuse") @())
    $expected = @(Get-ChildItem (Join-Path $script:Repo "tests\e2e\tests") -Filter *.ps1 | ForEach-Object BaseName)
    $compared = Compare-ReuseRows $fresh $kept $expected
    if ($compared.Verdict -eq "differ") {
        Add-ReuseComparison $comparisons "weekly $($Now.ToString('yyyy-MM-dd'))" $compared.Differences
        Say "the kept-Flare run differs on $($compared.Differences -join ', '): the release check runs both ways again"
    }
    $failed = @($fresh | Where-Object { $_.passed -ne $true } | ForEach-Object { $_.test })
    if (-not $fresh.Count) { $failed = @("no results") }
    @{ date = $Now.ToString("yyyy-MM-dd"); failed = $failed; results = $out } | ConvertTo-Json | Set-Content $note -Encoding UTF8
    $true
}

function Get-WeeklyFreshFault {
    $w = try { Get-Content (Join-Path $script:VmDir "weekly-fresh.json") -Raw -ErrorAction Stop | ConvertFrom-Json } catch { return }
    $failed = @($w.failed | Where-Object { $_ })
    if ($failed.Count) { "$($script:VmName): the weekly fresh-Flare run of $($w.date) failed: $($failed -join ', ') ($($w.results))" }
}

function Invoke-Health($Cli) {
    if ($Cli.Install) { Install-HealthTask; return 0 }
    if ($Cli.Uninstall) { Uninstall-HealthTask; return 0 }
    # The daily check and its notice come first and never depend on the weekly run.
    $code = Invoke-HealthCheck
    try {
        if ((Invoke-WeeklyFresh) -and (Get-WeeklyFreshFault)) { $code = Invoke-HealthCheck }   # tell it today
    }
    catch { Say "the weekly fresh-Flare run failed: $($_.Exception.Message)" }
    $code
}

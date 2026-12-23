# health: status plus the expiry dates, and a Den Den ticket to the owner when the answer changes.
#
# Files in G:\HouseStyle\vm:
#   health.json         what the guests can't say: { "flareSubscriptionEnds": "yyyy-MM-dd" }. Edit it after a renewal.
#   health-state.json   what the owner was last told (written here, never by hand)
#   health.log          the last run's output
#
# Den Den has no notice type, and only a move into needs_owner pushes the phone, which only the owner can leave. So one
# fault episode is one "work" ticket; a later push is a child of it. A ticket the owner hands back (Doing) that the
# check no longer needs is moved to Done by the next run.

$script:DenDen = "https://den-agents.praeviderant.com/api"
$script:DenDenToken = Join-Path $env:USERPROFILE ".config\denden\token"
$script:HealthTask = "HouseStyleVmHealth"

function Invoke-DenDen([string]$Method, [string]$Path, $Body) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    if (-not (Test-Path $script:DenDenToken)) { throw "no Den Den token at $script:DenDenToken" }
    $req = @{ Method = $Method; Uri = "$script:DenDen/$Path"; TimeoutSec = 30
        Headers = @{ Authorization = "Bearer $([IO.File]::ReadAllText($script:DenDenToken).Trim())" } }
    if ($Body) { $req.Body = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 4)); $req.ContentType = "application/json; charset=utf-8" }
    Invoke-RestMethod @req
}

# Everything wrong right now, one line each.
function Get-HealthFaults([datetime]$Now) {
    $faults = @()
    foreach ($vm in $script:VmNames) {
        try { $faults += @((Get-VmStatus $vm).faults | ForEach-Object { "${vm}: $_" }) }
        catch { $faults += "${vm}: the status check itself failed: $($_.Exception.Message)" }
    }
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

# A fault without its counts and dates, so "ends in 29 days" is the same fault tomorrow. HSFACTORY2 keeps its 2.
function Get-FaultKeys([string[]]$Faults) { @($Faults | ForEach-Object { $_ -replace '(?<![A-Za-z\d])\d+([.\-]\d+)*', '#' } | Sort-Object -Unique) }

# What there is to tell: new, changed, reminder, cleared, or nothing.
function Get-HealthNews([string[]]$Keys, $State, [datetime]$Now) {
    $before = @($State.faults)
    if (-not $Keys.Count) { if ($before.Count) { return "cleared" }; return $null }
    if (-not $before.Count) { return "new" }
    if (($Keys -join "`n") -ne ($before -join "`n")) { return "changed" }
    if (($Now.Date - ([datetime]$State.told).Date).TotalDays -ge 7) { return "reminder" }
    $null
}

function Read-HealthState {
    $s = [pscustomobject]@{ faults = @(); told = $null; episode = $null; tickets = @(); pending = $null }
    $f = Join-Path $script:VmDir "health-state.json"
    if (Test-Path $f) {
        $saved = Get-Content $f -Raw | ConvertFrom-Json
        foreach ($p in $saved.PSObject.Properties) { $s.($p.Name) = $p.Value }
    }
    $s.faults = @($s.faults | Where-Object { $_ }); $s.tickets = @($s.tickets | Where-Object { $_ })
    $s
}

function Save-HealthState($State) { $State | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $script:VmDir "health-state.json") -Encoding UTF8 }

# Gets the ticket into needs_owner, which is what pushes the phone.
function Push-Ticket([int]$Id, [string]$Note) {
    $status = (Invoke-DenDen GET "tickets/$Id").status
    if ($status -eq "todo") { $null = Invoke-DenDen POST "tickets/$Id/moves" @{ to = "doing" }; $status = "doing" }
    if ($status -eq "doing") { $null = Invoke-DenDen POST "tickets/$Id/moves" @{ to = "needs_owner"; note = $Note } }
}

# Closes the tickets the owner has handed back and that are no longer the episode's own.
function Close-HandedBack($State) {
    foreach ($id in @($State.tickets | Where-Object { $_ -ne $State.episode })) {
        $status = (Invoke-DenDen GET "tickets/$id").status
        if ($status -eq "doing") { $null = Invoke-DenDen POST "tickets/$id/moves" @{ to = "done"; note = "Handed back, nothing more to do." }; $status = "done" }
        if ($status -eq "done") { $State.tickets = @($State.tickets | Where-Object { $_ -ne $id }) }
    }
}

function Send-HealthNews([string]$News, [string[]]$Faults, $State) {
    $title = switch ($News) {
        "cleared" { "House Style test VMs: all clear" }
        default {
            $more = if ($Faults.Count -gt 1) { " (and $($Faults.Count - 1) more)" }
            "$(@{ new = 'House Style test VMs'; changed = 'House Style test VMs, changed'; reminder = 'House Style test VMs, still' }[$News]): $($Faults[0])$more"
        }
    }
    if ($title.Length -gt 200) { $title = $title.Substring(0, 197) + "..." }
    $text = if ($Faults.Count) { ($Faults | ForEach-Object { "- $_" }) -join "`n" } else { "Every fault reported earlier is gone." }
    $text += "`n`nMove this ticket to Doing to dismiss it. The next daily check closes it."
    if ($text.Length -gt 2000) { $text = $text.Substring(0, 1997) + "..." }

    # The same create key until the telling succeeds, so a retry doesn't file a second ticket.
    if (-not $State.pending) { $State.pending = "hs-health-$([guid]::NewGuid().ToString('n'))"; Save-HealthState $State }

    $root = $null
    if ($State.episode) { $root = Invoke-DenDen GET "tickets/$($State.episode)" }
    if ($root -and $root.status -eq "done") { $root = $null }
    if ($root -and $root.status -ne "needs_owner") {
        $null = Invoke-DenDen POST "tickets/$($root.id)/comments" @{ body = "$title`n`n$text" }
        Push-Ticket $root.id $text
    }
    else {
        $new = @{ type = "work"; title = $title; fields = @{ priority = "p1"; description = $text }; idempotency_key = $State.pending }
        if ($root) {
            $null = Invoke-DenDen POST "tickets/$($root.id)/comments" @{ body = "$title`n`n$text" }
            $new.parent_id = $root.id
        }
        $t = Invoke-DenDen POST "tickets" $new
        if (-not $root) { $State.episode = $t.id }
        $State.tickets = @(@($State.tickets) + $t.id | Select-Object -Unique)
        Push-Ticket $t.id $text
    }
    if ($News -eq "cleared") { $State.episode = $null }
}

# 0: the owner is up to date, faults or not. 1: there was something to tell and it could not be told.
function Invoke-HealthCheck([datetime]$Now = (Get-Date)) {
    $log = New-Object System.Collections.Generic.List[string]
    $log.Add("$($Now.ToString('yyyy-MM-dd HH:mm')) health check")
    $code = 0
    try {
        $faults = @(Get-HealthFaults $Now)
        foreach ($f in $faults) { $log.Add("fault: $f") }
        if (-not $faults.Count) { $log.Add("healthy") }
        $state = Read-HealthState
        $keys = @(Get-FaultKeys $faults)
        $news = Get-HealthNews $keys $state $Now
        Close-HandedBack $state
        if ($news) {
            Send-HealthNews $news $faults $state
            $state.faults = $keys; $state.told = $Now.ToString("yyyy-MM-dd"); $state.pending = $null
            $log.Add("told the owner ($news), Den Den ticket $(if ($state.episode) { $state.episode } else { $state.tickets[-1] })")
        }
        else { $log.Add("nothing new to tell") }
        Save-HealthState $state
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
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 30)
    $null = Register-ScheduledTask -TaskName $script:HealthTask -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force `
        -Description "House Style test VMs: daily health check, tells the owner through Den Den (tests\e2e\vm.ps1 health)"
    Say "registered $script:HealthTask, daily at 9:00, running $entry"
}

function Uninstall-HealthTask {
    if (Get-ScheduledTask -TaskName $script:HealthTask -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $script:HealthTask -Confirm:$false
        Say "removed $script:HealthTask"
    }
    else { Say "$script:HealthTask is not registered" }
}

function Invoke-Health($Cli) {
    if ($Cli.Install) { Install-HealthTask; return 0 }
    if ($Cli.Uninstall) { Uninstall-HealthTask; return 0 }
    Invoke-HealthCheck
}

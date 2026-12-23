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

# A state file that can't be read counts as empty: the next telling starts afresh rather than every run failing.
function Read-HealthState {
    $s = [pscustomobject]@{ faults = @(); told = $null; episode = $null; episodeKey = $null; pushes = 0; tickets = @(); unreadable = $null }
    $f = Join-Path $script:VmDir "health-state.json"
    if (-not (Test-Path $f)) { return $s }
    try {
        $saved = Get-Content $f -Raw | ConvertFrom-Json
        if ($saved -isnot [pscustomobject]) { throw "it is not a JSON object" }
        $read = @{}
        foreach ($p in $saved.PSObject.Properties) { $read[$p.Name] = $p.Value }
        $s.faults = @($read["faults"] | Where-Object { $_ })
        $s.tickets = @($read["tickets"] | Where-Object { $_ } | ForEach-Object { [int]$_ })
        if ($read["told"]) { $s.told = ([datetime]$read["told"]).ToString("yyyy-MM-dd") }
        if ($read["episode"]) { $s.episode = [int]$read["episode"] }
        $s.episodeKey = $read["episodeKey"]
        $s.pushes = [int]$read["pushes"]
        if ($s.faults.Count -and -not $s.told) { throw "it has faults but no date" }
    }
    catch {
        $s.faults = @(); $s.tickets = @(); $s.told = $null; $s.episode = $null; $s.episodeKey = $null; $s.pushes = 0
        $s.unreadable = $_.Exception.Message
    }
    $s
}

function Save-HealthState($State) {
    $State | Select-Object faults, told, episode, episodeKey, pushes, tickets | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $script:VmDir "health-state.json") -Encoding UTF8
}

# Gets the ticket into needs_owner, which is what pushes the phone. Throws when it can't, so nothing is recorded as told.
function Push-Ticket([int]$Id, [string]$Note) {
    $status = (Invoke-DenDen GET "tickets/$Id").status
    if ($status -eq "needs_owner") { return }   # an earlier attempt at this telling got this far
    if ($status -eq "todo") { $null = Invoke-DenDen POST "tickets/$Id/moves" @{ to = "doing" } }
    elseif ($status -ne "doing") { throw "ticket $Id is '$status', so it can't be pushed" }
    $null = Invoke-DenDen POST "tickets/$Id/moves" @{ to = "needs_owner"; note = $Note }
}

# Closes the tickets the owner has handed back and that are no longer the episode's own. Housekeeping: a ticket that
# won't cooperate is noted and never stops the telling.
function Close-HandedBack($State, $Log) {
    foreach ($id in @($State.tickets | Where-Object { $_ -ne $State.episode })) {
        try {
            $status = (Invoke-DenDen GET "tickets/$id").status
            if ($status -eq "doing") { $null = Invoke-DenDen POST "tickets/$id/moves" @{ to = "done"; note = "Handed back, nothing more to do." }; $status = "done" }
            if ($status -eq "done") { $State.tickets = @($State.tickets | Where-Object { $_ -ne $id }) }
        }
        catch {
            $Log.Add("could not tidy ticket ${id}: $($_.Exception.Message)")
            if ($_.Exception.Message -match '\(404\)') { $State.tickets = @($State.tickets | Where-Object { $_ -ne $id }) }
        }
    }
}

# A comment is history, not the telling.
function Add-TicketComment([int]$Id, [string]$Body, $Log) {
    try { $null = Invoke-DenDen POST "tickets/$Id/comments" @{ body = $Body } }
    catch { $Log.Add("could not comment on ticket ${Id}: $($_.Exception.Message)") }
}

# Returns the ticket that was pushed. Throws when nothing was.
function Send-HealthNews([string]$News, [string[]]$Faults, [string[]]$Keys, $State, $Log) {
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

    if (-not $State.episodeKey) { $State.episodeKey = [guid]::NewGuid().ToString("n"); $State.pushes = 0; Save-HealthState $State }

    $root = $null
    if ($State.episode) {
        try { $root = Invoke-DenDen GET "tickets/$($State.episode)" }
        catch { $Log.Add("could not read ticket $($State.episode), starting a new one: $($_.Exception.Message)") }
    }
    if ($root -and ($root.status -eq "todo" -or $root.status -eq "doing")) {
        try {
            Add-TicketComment $root.id "$title`n`n$text" $Log
            Push-Ticket $root.id $text
            return $root.id
        }
        catch { $Log.Add("could not push ticket $($root.id), starting a new one: $($_.Exception.Message)") }
        $root = $null
    }
    if ($root -and $root.status -ne "needs_owner") { $root = $null }   # done, or a status this doesn't know

    # The same create key until this telling succeeds, so a retry doesn't file a second ticket.
    $new = @{ type = "work"; title = $title; fields = @{ priority = "p1"; description = $text }
        idempotency_key = "hs-health-$($State.episodeKey)-$($State.pushes)-$(Get-TextHash "$News`n$($Keys -join "`n")")" }
    $t = $null
    if ($root) {
        Add-TicketComment $root.id "$title`n`n$text" $Log
        $new.parent_id = $root.id
        try { $t = Invoke-DenDen POST "tickets" $new }
        catch {
            $Log.Add("could not file under ticket $($root.id), starting a new one: $($_.Exception.Message)")
            $root = $null; $new.Remove("parent_id"); $new.idempotency_key += "-root"
        }
    }
    if (-not $t) { $t = Invoke-DenDen POST "tickets" $new }
    if (-not $root) { $State.episode = $t.id }
    $State.tickets = @(@($State.tickets) + $t.id | Select-Object -Unique)
    Save-HealthState $State
    try { Push-Ticket $t.id $text }
    catch { $State.pushes++; Save-HealthState $State; throw }   # a new key next time: this ticket may be beyond pushing
    $t.id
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
        if ($state.unreadable) { $log.Add("health-state.json can't be read ($($state.unreadable)), starting over") }
        $keys = @(Get-FaultKeys $faults)
        $news = Get-HealthNews $keys $state $Now
        Close-HandedBack $state $log
        if ($news) {
            $ticket = Send-HealthNews $news $faults $keys $state $log
            $state.faults = $keys; $state.told = $Now.ToString("yyyy-MM-dd"); $state.pushes++
            if ($news -eq "cleared") { $state.episode = $null; $state.episodeKey = $null }
            $log.Add("told the owner ($news), Den Den ticket $ticket")
        }
        else {
            # Nothing told and nothing wrong: an episode that was never told is over.
            if (-not $state.faults.Count) { $state.episode = $null; $state.episodeKey = $null }
            $log.Add("nothing new to tell")
        }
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

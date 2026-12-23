# Pester 3. vm.ps1 health with no VM and no Den Den: the status and the API calls are mocked.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Import-Module (Join-Path $here "Vm.psm1") -Force -DisableNameChecking

InModuleScope Vm {
    Describe "health: what counts as news" {
        $now = [datetime]"2027-01-20 09:00"
        function State($faults, $told) { [pscustomobject]@{ faults = @($faults); told = $told } }
        It "ignores counts and dates, but not which VM" {
            @(Get-FaultKeys "HSFACTORY: Windows evaluation ends in 29 days")[0] | Should Be @(Get-FaultKeys "HSFACTORY: Windows evaluation ends in 28 days")[0]
            @(Get-FaultKeys "HSFACTORY: not running (Off)", "HSFACTORY2: not running (Off)").Count | Should Be 2
            @(Get-FaultKeys "HSFACTORY2: x")[0] | Should Be "HSFACTORY2: x"
        }
        It "tells a new fault set, a change, a clear and a weekly reminder, and nothing else" {
            Get-HealthNews @("a") (State @() $null) $now | Should Be "new"
            Get-HealthNews @("a") (State "a" "2027-01-19") $now | Should BeNullOrEmpty
            Get-HealthNews @("a", "b") (State "a" "2027-01-19") $now | Should Be "changed"
            Get-HealthNews @("a") (State "a" "2027-01-13") $now | Should Be "reminder"
            Get-HealthNews @() (State "a" "2027-01-19") $now | Should Be "cleared"
            Get-HealthNews @() (State @() $null) $now | Should BeNullOrEmpty
        }
    }

    Describe "health: a fault episode on Den Den" {
        $script:VmDir = "$TestDrive"
        Set-Content "$TestDrive\health.json" '{ "flareSubscriptionEnds": "2027-12-07" }'
        $script:tickets = @{}
        $script:faults = @()
        $script:down = $false
        $script:refuse = @{}
        Mock Say { }
        Mock Get-VmStatus { @{ faults = @(if ($Vm -eq "HSFACTORY") { $script:faults }) } }
        Mock Invoke-DenDen {
            if ($script:down) { throw "unreachable" }
            if ($script:refuse["$Method $Path"]) { throw $script:refuse["$Method $Path"] }
            if ($Method -eq "POST" -and $Path -eq "tickets") {
                $id = $script:tickets.Count + 1
                $script:tickets[$id] = @{ id = $id; status = "todo"; parent = $Body["parent_id"]; pushes = 0 }
                return [pscustomobject]$script:tickets[$id]
            }
            $id = [int]($Path -split '/')[1]
            if ($Path -like "*/moves") {
                $script:tickets[$id].status = $Body.to
                if ($Body.to -eq "needs_owner") { $script:tickets[$id].pushes++ }
            }
            [pscustomobject]$script:tickets[$id]
        }
        function Pushes { ($script:tickets.Values | ForEach-Object { $_.pushes } | Measure-Object -Sum).Sum }
        function Check($day) { Invoke-HealthCheck ([datetime]"2027-01-01").AddDays($day) }

        It "says nothing while healthy" {
            Check 0 | Should Be 0
            $script:tickets.Count | Should Be 0
        }
        It "retries the next day when Den Den can't be reached" {
            $script:faults = @("not running (Off)"); $script:down = $true
            Check 1 | Should Be 1
            $script:down = $false
            Check 2 | Should Be 0
            $script:tickets.Count | Should Be 1
            $script:tickets[1].status | Should Be "needs_owner"
        }
        It "doesn't repeat an unchanged fault, then reminds after a week with a child ticket" {
            Check 3 | Out-Null
            Pushes | Should Be 1
            Check 9 | Out-Null
            Pushes | Should Be 2
            $script:tickets[2].parent | Should Be 1
        }
        It "pushes the episode ticket again once the owner has handed it back" {
            $script:tickets[1].status = "doing"
            $script:faults = @("not running (Off)", "the screen is locked")
            Check 10 | Out-Null
            $script:tickets.Count | Should Be 2
            $script:tickets[1].pushes | Should Be 2
        }
        It "tells when it clears and closes what the owner hands back" {
            $script:faults = @()
            Check 11 | Out-Null
            Pushes | Should Be 4
            foreach ($t in @($script:tickets.Values)) { $t.status = "doing" }
            Check 12 | Out-Null
            @($script:tickets.Values | Where-Object { $_.status -ne "done" }).Count | Should Be 0
            Pushes | Should Be 4
        }
        It "starts a new episode the next time" {
            $script:faults = @("the screen is locked")
            Check 13 | Out-Null
            $script:tickets[4].parent | Should BeNullOrEmpty
        }
        It "reports a subscription within 30 days, and a missing date file" {
            $script:faults = @()
            @(Get-HealthFaults ([datetime]"2027-11-06")).Count | Should Be 0
            (Get-HealthFaults ([datetime]"2027-11-07")) | Should Match "ends 2027-12-07, in 30 days"
            Remove-Item "$TestDrive\health.json"
            (Get-HealthFaults ([datetime]"2027-01-01")) | Should Match "can't read the Flare subscription"
        }
    }
    Describe "health: when something is wrong on the way" {
        $script:VmDir = "$TestDrive"
        Set-Content "$TestDrive\health.json" '{ "flareSubscriptionEnds": "2027-12-07" }'
        $script:tickets = @{}; $script:faults = @(); $script:down = $false; $script:refuse = @{}; $script:keys = @{}
        Mock Say { }
        Mock Get-VmStatus { @{ faults = @(if ($Vm -eq "HSFACTORY") { $script:faults }) } }
        Mock Invoke-DenDen {
            if ($script:down) { throw "unreachable" }
            if ($script:refuse["$Method $Path"]) { throw $script:refuse["$Method $Path"] }
            if ($Method -eq "POST" -and $Path -eq "tickets") {
                if ($script:keys[$Body.idempotency_key]) { return [pscustomobject]$script:tickets[$script:keys[$Body.idempotency_key]] }
                $id = $script:tickets.Count + 1
                $script:keys[$Body.idempotency_key] = $id
                $script:tickets[$id] = @{ id = $id; status = "todo"; parent = $Body["parent_id"]; pushes = 0 }
                return [pscustomobject]$script:tickets[$id]
            }
            $id = [int]($Path -split '/')[1]
            if ($Path -like "*/moves") { $script:tickets[$id].status = $Body.to; if ($Body.to -eq "needs_owner") { $script:tickets[$id].pushes++ } }
            [pscustomobject]$script:tickets[$id]
        }
        function Check($day) { Invoke-HealthCheck ([datetime]"2027-01-01").AddDays($day) }
        function Log { Get-Content "$TestDrive\health.log" -Raw }

        It "starts over, and says so, when the state file is corrupt" {
            foreach ($bad in '{ "faults": [', '', 'null', '{ "faults": ["x"], "told": "soon" }') {
                Set-Content "$TestDrive\health-state.json" $bad
                Check 0 | Should Be 0
                Log | Should Match "can't be read"
            }
        }
        It "reads a state file from the version before" {
            Set-Content "$TestDrive\health-state.json" '{ "faults": [], "told": null, "episode": null, "tickets": [], "pending": null }'
            Check 0 | Should Be 0
            Log | Should Not Match "can't be read"
        }
        It "does not reuse a failed telling's ticket once the fault has cleared" {
            $script:faults = @("the screen is locked")
            $script:refuse["POST tickets/1/moves"] = "no"
            Check 1 | Should Be 1
            $script:faults = @(); $script:refuse = @{}
            Check 2 | Should Be 0
            $script:tickets[1].status = "done"
            $script:faults = @("the screen is locked")
            Check 3 | Should Be 0
            $script:tickets.Count | Should Be 2
            $script:tickets[2].pushes | Should Be 1
        }
        It "files a new ticket when the episode's is in a status it can't be pushed from, and only then says told" {
            $script:tickets[2].status = "blocked"
            $script:faults = @("not running (Off)")
            $script:down = $true
            Check 4 | Should Be 1
            (Get-Content "$TestDrive\health-state.json" -Raw) | Should Not Match "not running"
            $script:down = $false
            Check 5 | Should Be 0
            $script:tickets[3].pushes | Should Be 1
            $script:tickets[3].parent | Should BeNullOrEmpty
        }
        It "tells the news although a tracked ticket is gone or refuses its move" {
            $script:tickets[2].status = "doing"
            $script:refuse["POST tickets/2/moves"] = "conflict"
            $script:refuse["GET tickets/3"] = "The remote server returned an error: (404) Not Found."
            $script:faults = @("only # GB free")
            Check 6 | Should Be 0
            Log | Should Match "told the owner"
            Log | Should Match "could not tidy ticket 2"
            $script:tickets[4].pushes | Should Be 1
        }
    }
}

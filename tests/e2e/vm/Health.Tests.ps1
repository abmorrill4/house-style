# Pester 3. vm.ps1 health with no VM and no Den Den: the status and the API calls are mocked.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Import-Module (Join-Path $here "Vm.psm1") -Force -DisableNameChecking

InModuleScope Vm {
    Describe "health: what counts as news" {
        $now = [datetime]"2027-01-20 09:00"
        function State($faults, $told) { [pscustomobject]@{ faults = @($faults); told = $told } }
        It "ignores counts and dates" {
            @(Get-FaultKeys "HSFACTORY: Windows evaluation ends in 29 days")[0] | Should Be @(Get-FaultKeys "HSFACTORY: Windows evaluation ends in 28 days")[0]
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

    # Den Den's notice type as far as the health check uses it. A filing and a move to open each push.
    function Invoke-FakeDenDen($Method, $Path, $Body, $Headers) {
        if ($script:down) { throw "unreachable" }
        $refused = "$Method $Path $(if ($Path -like '*/moves') { $Body.to })".Trim()
        if ($script:refuse[$refused]) { throw $script:refuse[$refused] }
        if ($Method -eq "POST" -and $Path -eq "tickets") {
            if (-not $script:keys[$Body.idempotency_key]) {
                $id = $script:tickets.Count + 1
                $script:keys[$Body.idempotency_key] = $id
                $script:tickets[$id] = @{ id = $id; type = $Body.type; status = "open"; title = $Body.title; text = $Body.fields.description; row_version = 1; pushes = 1 }
            }
            return [pscustomobject]$script:tickets[$script:keys[$Body.idempotency_key]]
        }
        $t = $script:tickets[[int]($Path -split '/')[1]]
        if (-not $t) { throw "The remote server returned an error: (404) Not Found." }
        if ($Method -eq "PATCH") {
            if ($Headers["If-Match"] -ne "$($t.row_version)") { throw "precondition_failed" }
            $t.title = $Body.title; $t.text = $Body.fields.description; $t.row_version++
        }
        if ($Path -like "*/moves") {
            if ($t.status -ne "open") { throw "conflict" }
            $t.status = $Body.to; $t.row_version++
            if ($Body.to -eq "open") { $t.pushes++ }
        }
        [pscustomobject]$t
    }
    function Reset-Fake { $script:tickets = @{}; $script:keys = @{}; $script:refuse = @{}; $script:down = $false; $script:faults = @(); $script:lock = "free"; $script:freeGB = 50 }
    function Pushes { ($script:tickets.Values | ForEach-Object { $_.pushes } | Measure-Object -Sum).Sum }
    function Check($day) { Invoke-HealthCheck ([datetime]"2027-01-01").AddDays($day) }
    function Log { Get-Content "$TestDrive\health.log" -Raw }

    Describe "health: a fault episode on Den Den" {
        $script:VmDir = "$TestDrive"
        Set-Content "$TestDrive\health.json" '{ "flareSubscriptionEnds": "2027-12-07" }'
        Reset-Fake
        Mock Say { }
        Mock Get-VmStatus { @{ lock = "free"; freeGB = 50; faults = @($script:faults) } }
        Mock Invoke-DenDen { Invoke-FakeDenDen $Method $Path $Body $Headers }
        Mock Read-ReleaseState { '{"stuck":false,"hours":3,"why":"x"}' }

        It "says nothing while healthy" {
            Check 0 | Should Be 0
            $script:tickets.Count | Should Be 0
        }
        It "files one notice, and retries the next day when Den Den can't be reached" {
            $script:faults = @("not running (Off)"); $script:down = $true
            Check 1 | Should Be 1
            $script:down = $false
            Check 2 | Should Be 0
            $script:tickets.Count | Should Be 1
            $script:tickets[1].type | Should Be "notice"
            Pushes | Should Be 1
        }
        It "doesn't repeat an unchanged fault, then reminds after a week with an update" {
            Check 3 | Out-Null
            Pushes | Should Be 1
            Check 9 | Out-Null
            Pushes | Should Be 2
            $script:tickets.Count | Should Be 1
            $script:tickets[1].title | Should Match "still: HSFACTORY: not running"
        }
        It "updates the notice when the faults change" {
            $script:faults = @("not running (Off)", "the screen is locked")
            Check 10 | Out-Null
            $script:tickets.Count | Should Be 1
            Pushes | Should Be 3
            $script:tickets[1].text | Should Match "the screen is locked"
        }
        It "updates and closes the notice when it clears" {
            $script:faults = @()
            Check 11 | Out-Null
            Pushes | Should Be 4
            $script:tickets[1].title | Should Match "all clear"
            $script:tickets[1].status | Should Be "closed"
            Check 12 | Out-Null
            Pushes | Should Be 4
        }
        It "starts a new notice the next time, and another when the owner has closed it and the faults change" {
            $script:faults = @("the screen is locked")
            Check 13 | Out-Null
            $script:tickets.Count | Should Be 2
            $script:tickets[2].status = "closed"
            Check 14 | Out-Null
            $script:tickets.Count | Should Be 2
            $script:faults = @("nobody is signed in to the desktop")
            Check 15 | Out-Null
            $script:tickets.Count | Should Be 3
        }
        It "says nothing more when the owner closed the notice before it cleared" {
            $script:tickets[3].status = "closed"
            $script:faults = @()
            Check 16 | Should Be 0
            Pushes | Should Be 6
        }
        It "reports a release that is stuck, and that it can't tell" {
            Mock Read-ReleaseState { '{"stuck":true,"hours":26.4,"why":"The live tests haven''t started."}' }
            Get-HealthFaults ([datetime]"2027-01-01") | Should Be "a release has been stuck for 26 hours: The live tests haven't started."
            Mock Read-ReleaseState { "" }
            Get-HealthFaults ([datetime]"2027-01-01") | Should Match "can't tell whether a release is stuck"
            Mock Read-ReleaseState { '{"stuck":false,"hours":3,"why":"x"}' }
        }
        It "reports a subscription within 30 days, and a missing date file" {
            @(Get-HealthFaults ([datetime]"2027-11-06")).Count | Should Be 0
            (Get-HealthFaults ([datetime]"2027-11-07")) | Should Match "ends 2027-12-07, in 30 days"
            Remove-Item "$TestDrive\health.json"
            (Get-HealthFaults ([datetime]"2027-01-01")) | Should Match "can't read the Flare subscription"
        }
    }

    Describe "health: a VM that a session or a run holds" {
        $script:VmDir = "$TestDrive"
        Set-Content "$TestDrive\health.json" '{ "flareSubscriptionEnds": "2027-12-07" }'
        Reset-Fake
        Mock Say { }
        Mock Get-VmStatus { @{ freeGB = $script:freeGB; lock = $script:lock; faults = @($script:faults) } }
        Mock Invoke-DenDen { Invoke-FakeDenDen $Method $Path $Body $Headers }
        Mock Read-ReleaseState { '{"stuck":false,"hours":3,"why":"x"}' }

        It "says nothing about what the work on it is doing" {
            foreach ($held in "session", "run in progress (PID 12)") {
                $script:lock = $held
                $script:faults = @("the session is up but Flare isn't running (vm.ps1 install or stop)", "Flare 2026 is not installed", "not running (Off)")
                Check 0 | Should Be 0
            }
            $script:tickets.Count | Should Be 0
        }
        It "still reports what is wrong whoever holds it" {
            $script:faults = @("only 4.5 GB free", "Flare 2026 is not installed")
            Check 1 | Out-Null
            $script:tickets[1].text | Should Be "- HSFACTORY: only 4.5 GB free"
        }
        It "lets an earlier fault stand while the VM is held, and clears it once it is free and gone" {
            $script:lock = "free"; $script:faults = @("the screen is locked")
            Check 2 | Out-Null
            $script:lock = "session"; $script:faults = @()
            Check 3 | Out-Null
            Pushes | Should Be 2
            $script:tickets[1].status | Should Be "open"
            $script:lock = "free"
            Check 4 | Out-Null
            Pushes | Should Be 3
            $script:tickets[1].status | Should Be "closed"
        }
    }

    Describe "health: a held VM whose guest can't be read" {
        $script:VmDir = "$TestDrive"
        Set-Content "$TestDrive\health.json" '{ "flareSubscriptionEnds": "2027-12-07" }'
        Reset-Fake
        Mock Say { }
        Mock Get-VmStatus { @{ freeGB = $script:freeGB; lock = $script:lock; faults = @($script:faults) } }
        Mock Invoke-DenDen { Invoke-FakeDenDen $Method $Path $Body $Headers }
        Mock Read-ReleaseState { '{"stuck":false,"hours":3,"why":"x"}' }

        It "keeps a lasting fault already told, and does not call it clear" {
            $script:faults = @("Windows evaluation ends in 20 days")
            Check 0 | Out-Null
            $script:lock = "run in progress (PID 12)"; $script:freeGB = $null; $script:faults = @("not running (Off)")
            Check 1 | Out-Null
            Pushes | Should Be 1
            $script:tickets[1].status | Should Be "open"
        }
    }

    Describe "health: when something is wrong on the way" {
        $script:VmDir = "$TestDrive"
        Set-Content "$TestDrive\health.json" '{ "flareSubscriptionEnds": "2027-12-07" }'
        Reset-Fake
        Mock Say { }
        Mock Get-VmStatus { @{ lock = "free"; freeGB = 50; faults = @($script:faults) } }
        Mock Invoke-DenDen { Invoke-FakeDenDen $Method $Path $Body $Headers }
        Mock Read-ReleaseState { '{"stuck":false,"hours":3,"why":"x"}' }

        It "starts over, and says so, when the state file is corrupt" {
            foreach ($bad in '{ "faults": [', '', 'null', '{ "faults": ["x"], "told": "soon" }') {
                Set-Content "$TestDrive\health-state.json" $bad
                Check 0 | Should Be 0
                Log | Should Match "can't be read"
            }
        }
        It "leaves the work ticket of the version before alone and files a notice" {
            $script:tickets[1] = @{ id = 1; type = "work"; status = "needs_owner"; pushes = 0 }
            Set-Content "$TestDrive\health-state.json" '{ "faults": ["HSFACTORY: not running (Off)"], "told": "2027-01-01", "episode": 1, "episodeKey": "a", "pushes": 1, "tickets": [1] }'
            $script:faults = @("the screen is locked")
            Check 1 | Should Be 0
            Log | Should Not Match "can't be read"
            $script:tickets[2].type | Should Be "notice"
            $script:tickets[1].status | Should Be "needs_owner"
        }
        It "does not record a failed update as told, and sends it the next time" {
            $script:faults = @("not running (Off)")
            $script:refuse["POST tickets/2/moves open"] = "no"
            Check 2 | Should Be 1
            (Get-Content "$TestDrive\health-state.json" -Raw) | Should Not Match "not running"
            $script:refuse = @{}
            Check 3 | Should Be 0
            $script:tickets[2].pushes | Should Be 2
        }
        It "closes on a later run when closing failed, without telling again" {
            $script:faults = @()
            $script:refuse["POST tickets/2/moves closed"] = "no"
            Check 4 | Should Be 0
            Log | Should Match "could not close notice 2"
            $script:tickets[2].status | Should Be "open"
            $told = $script:tickets[2].pushes
            $script:refuse = @{}
            Check 5 | Should Be 0
            $script:tickets[2].status | Should Be "closed"
            $script:tickets[2].pushes | Should Be $told
        }
        It "uses the notice an unanswered filing made" {
            $script:faults = @("the screen is locked")
            $key = "abc"
            $script:tickets[3] = @{ id = 3; type = "notice"; status = "open"; title = "old words"; row_version = 1; pushes = 1 }
            $script:keys["hs-health-$key"] = 3
            Set-Content "$TestDrive\health-state.json" "{ ""faults"": [], ""createKey"": ""$key"" }"
            Check 6 | Should Be 0
            $script:tickets.Count | Should Be 3
            $script:tickets[3].title | Should Match "the screen is locked"
        }
    }
}

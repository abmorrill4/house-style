# Pester 3. Turn-taking on the VM (Turn.ps1, holder.ps1), with real processes and a lock folder of the test's own.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Import-Module (Join-Path $here "Vm.psm1") -Force -DisableNameChecking

Describe "Turn-taking between two processes" {
    InModuleScope Vm {
        # A second process that takes its turn, says so by writing $Got, and holds the VM until it is killed or $Seconds pass.
        function Start-Taker([string]$Dir, [string]$Name, [string]$Got, [int]$Seconds = 60) {
            $code = @"
Import-Module '$(Join-Path (Get-Module Vm).ModuleBase "Vm.psm1")' -DisableNameChecking
& (Get-Module Vm) {
    `$script:LockDir = '$Dir'; `$script:TurnPollSeconds = 1
    if (Wait-VmTurn 'A' `$PID '$Name' 'test toast' 5) { Set-Content '$Got' '$Name'; Start-Sleep $Seconds; Unlock-Vm 'A' `$PID }
}
"@
            Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand", ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code)))
}

        function Wait-For([scriptblock]$Until) {
            foreach ($i in 1..200) { if (& $Until) { return $true }; Start-Sleep -Milliseconds 100 }
            $false
}

        $script:TurnPollSeconds = 1
        $script:said = @()
        Mock Say { $script:said += $Text }

        It "waits for the holder, names it, and gets the VM when it is done" {
            $script:LockDir = Join-Path $TestDrive "two"
            $got = Join-Path $TestDrive "two.got"
            $other = Start-Taker $script:LockDir "branch-a" $got 4
            try {
                Wait-For { Test-Path $got } | Should Be $true
                Wait-VmTurn "A" $PID "branch-b" "shot" 0 | Should Be $false
                Wait-VmTurn "A" $PID "branch-b" "shot" 2 | Should Be $true
                ($script:said -join "`n") | Should Match "held by branch-a, running test toast, for \d+ min\. 0 ahead"
                (Get-Holder "A").name | Should Be "branch-b"
                @(Get-Waiters "A").Count | Should Be 0
            }
            finally { Unlock-Vm "A" $PID; Stop-Process -Id $other.Id -Force -ErrorAction SilentlyContinue }
        }

        It "takes over from a holder that crashed" {
            $script:LockDir = Join-Path $TestDrive "crash"
            $got = Join-Path $TestDrive "crash.got"
            $other = Start-Taker $script:LockDir "branch-a" $got
            Wait-For { Test-Path $got } | Should Be $true
            Stop-Process -Id $other.Id -Force
            $other.WaitForExit()
            Get-Holder "A" | Should BeNullOrEmpty
            Wait-VmTurn "A" $PID "branch-b" "shot" 0 | Should Be $true
            Unlock-Vm "A" $PID
        }

        It "serves waiters in the order they came, and forgets one that is gone" {
            $script:LockDir = Join-Path $TestDrive "queue"
            Lock-Vm "A" $PID | Should Be $true
            $first = Start-Taker $script:LockDir "first" (Join-Path $TestDrive "first.got")
            $gone = $second = $null
            try {
                Wait-For { @(Get-Waiters "A").Count -eq 1 } | Should Be $true
                $gone = Start-Taker $script:LockDir "gone" (Join-Path $TestDrive "gone.got")
                Wait-For { @(Get-Waiters "A").Count -eq 2 } | Should Be $true
                $second = Start-Taker $script:LockDir "second" (Join-Path $TestDrive "second.got")
                Wait-For { @(Get-Waiters "A").Count -eq 3 } | Should Be $true
                (@(Get-Waiters "A" | ForEach-Object name) -join ",") | Should Be "first,gone,second"
                Stop-Process -Id $gone.Id -Force
                $gone.WaitForExit()
                Unlock-Vm "A" $PID
                Wait-For { Test-Path (Join-Path $TestDrive "first.got") } | Should Be $true
                Test-Path (Join-Path $TestDrive "second.got") | Should Be $false
                (@(Get-Waiters "A" | ForEach-Object name) -join ",") | Should Be "second"
            }
            finally { foreach ($p in $first, $gone, $second) { if ($p) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } } }
        }
    }
}

Describe "A lease" {
    InModuleScope Vm {
        $now = Get-Date
        function New-Lease([int]$ExpiresIn, [int]$UnusedFor) {
            [pscustomobject]@{ expires = $now.AddMinutes($ExpiresIn).ToString("s"); lastUsed = $now.AddMinutes(-$UnusedFor).ToString("s"); idleMinutes = 10 }
        }

        It "is over past its limit or left unused, not before" {
            Test-LeaseOver (New-Lease 30 1) $now | Should Be $false
            Test-LeaseOver (New-Lease -1 0) $now | Should Be $true
            Test-LeaseOver (New-Lease 30 11) $now | Should Be $true
        }

        It "that expired ends the session once its running verb is done, and frees the VM" {
            $script:LockDir = Join-Path $TestDrive "lease"
            New-Item -ItemType Directory -Force $script:LockDir | Out-Null
            $told = Join-Path $TestDrive "stopped.txt"
            $entry = Join-Path $TestDrive "entry.ps1"
            Set-Content $entry "Set-Content '$told' (`$args -join ' ')"
            $use = Enter-SessionUse "A"
            $holder = Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$(Join-Path (Get-Module Vm).ModuleBase 'holder.ps1')`"", "-LockDir", "`"$($script:LockDir)`"", "-Vm", "A", "-Entry", "`"$entry`"", "-PollSeconds", "1"
            try {
                Lock-Vm "A" $holder.Id | Should Be $true
                Set-Holder "A" ([ordered]@{ owner = $holder.Id; name = "branch-a"; what = "a session"; since = (Get-Date -Format s)
                        expires = (Get-Date).AddMinutes(-1).ToString("s"); lastUsed = (Get-Date -Format s); idleMinutes = 10 })
                Start-Sleep -Seconds 4
                Test-Path $told | Should Be $false
                $use.Dispose()
                $holder.WaitForExit(60000) | Should Be $true
                Get-Content $told | Should Be "stop -As branch-a"
                (Get-VmLock "A").Alive | Should Be $false
                Get-Holder "A" | Should BeNullOrEmpty
            }
            finally { $use.Dispose(); Stop-Process -Id $holder.Id -Force -ErrorAction SilentlyContinue }
        }
    }
}

Describe "The holder of a session that is starting" {
    InModuleScope Vm {
        It "stays while the start waits for its turn, and goes when the start is gone" {
            $script:LockDir = Join-Path $TestDrive "starting"
            New-Item -ItemType Directory -Force $script:LockDir | Out-Null
            $starter = Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile", "-Command", "Start-Sleep 60"
            $holder = Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$(Join-Path (Get-Module Vm).ModuleBase 'holder.ps1')`"", "-LockDir", "`"$($script:LockDir)`"", "-Vm", "A", "-Entry", "none", "-Starter", $starter.Id, "-PollSeconds", "1"
            try {
                $holder.WaitForExit(5000) | Should Be $false
                Stop-Process -Id $starter.Id -Force
                $holder.WaitForExit(60000) | Should Be $true
            }
            finally { foreach ($p in $starter, $holder) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
        }
    }
}

Describe "A session and its names" {
    InModuleScope Vm {
        $script:LockDir = Join-Path $TestDrive "names"
        $state = [pscustomobject]@{ holder = $PID; name = "branch-a"; repo = $script:Repo }
        Mock Test-SessionLive { $true }

        It "lets its own name drive and refuses another" {
            { Assert-Mine "A" $state @{ As = "branch-a" } } | Should Not Throw
            { Assert-Mine "A" $state @{ As = "branch-b" } } | Should Throw "a session of branch-a"
        }

        It "refuses a run that would wait for the caller's own session" {
            Mock Get-State { $state }
            { Request-Turn @{ VM = "A"; As = "branch-a" } "test toast" } | Should Throw "Stop it first"
        }
    }
}

Describe "Turn arguments" {
    InModuleScope Vm {
        It "takes lease limits with start only" {
            Test-VmArgs @{ Verb = "test"; VM = "HSFACTORY"; Test = @("toast"); Minutes = 5; Action = ""; Command = ""; File = ""; Topic = ""; Project = ""; All = $false; WhatIf = $false; Install = $false; Uninstall = $false; Record = $false; DryRun = $false; NoPublish = $false; Only = @() } | Should Match "only work with start"
        }
    }
}

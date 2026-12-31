# Pester 3. One Flare across tests: the project back to the fixture, the note of the kept Flare, and the release gate.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "..\Reuse.ps1")
. (Join-Path $here "ReuseGate.ps1")

function New-Tree([string]$Root, [hashtable]$Files) {
    foreach ($rel in $Files.Keys) {
        $p = Join-Path $Root $rel
        New-Item -ItemType Directory -Force (Split-Path $p) | Out-Null
        Set-Content -LiteralPath $p $Files[$rel]
    }
}

Describe "The project between tests" {
    $files = @{ "a.flprj" = "p"; "Content\one.htm" = "one"; "Content\two.htm" = "two" }

    It "puts back changed and missing files and removes added ones, Flare's own folders included" {
        $fixture = Join-Path $TestDrive "fixture"; $project = Join-Path $TestDrive "project"
        New-Tree $fixture $files; New-Tree $project $files
        Set-Content (Join-Path $project "Content\one.htm") "ONE"   # same length
        Remove-Item (Join-Path $project "Content\two.htm")
        New-Tree $project @{ "Content\new\added.htm" = "x"; "Project\Users\me.xml" = "flare's"; "Output\out.htm" = "built" }
        $diff = @(Restore-E2EProject $fixture $project)
        (@($diff | ForEach-Object { "$($_.kind) $($_.path)" } | Sort-Object) -join "; ") | Should Be "added Content\new\added.htm; added Output\out.htm; added Project\Users\me.xml; changed Content\one.htm; missing Content\two.htm"
        @(Get-E2EProjectDiff $fixture $project).Count | Should Be 0
        Test-Path (Join-Path $project "Content\new") | Should Be $false
        Test-Path (Join-Path $project "Project\Users\me.xml") | Should Be $false
        Test-Path (Join-Path $project "Output") | Should Be $false
        Test-E2ENeedsRestart $diff | Should Be $false
    }

    It "leaves the index Flare holds open" {
        $fixture = Join-Path $TestDrive "f2"; $project = Join-Path $TestDrive "p2"
        New-Tree $fixture $files; New-Tree $project $files
        New-Tree $project @{ "Analyzer\Content.cadbf\Content12.s3db-wal" = "open" }
        $held = [IO.File]::Open((Join-Path $project "Analyzer\Content.cadbf\Content12.s3db-wal"), "Open", "ReadWrite", "None")
        try { @(Restore-E2EProject $fixture $project).Count | Should Be 0 }
        finally { $held.Dispose() }
    }

    It "needs a restart when a file Flare loads had changed" {
        Test-E2ENeedsRestart @([pscustomobject]@{ path = "a.flprj"; kind = "changed" }) | Should Be $true
        Test-E2ENeedsRestart @([pscustomobject]@{ path = "Project\TOCs\x.fltoc"; kind = "added" }) | Should Be $true
    }

    It "reads back the kept Flare, and a damaged note means a restart" {
        $f = Join-Path $TestDrive "kept\kept.json"
        Read-E2EKept $f | Should BeNullOrEmpty
        Write-E2EKept $f @{ processId = 5; next = 9 }
        (Read-E2EKept $f).next | Should Be 9
        Set-Content $f "{ half"
        (Read-E2EKept $f).restartReason | Should Match "can't be read"
    }
}

Describe "What the end of a run says about resets" {
    It "counts each kept Flare that couldn't be reset, with its reason, and says nothing when there was none" {
        $rows = @([pscustomobject]@{ test = "a"; restartReason = "the test before, x, failed" },
            [pscustomobject]@{ test = "b"; restartReason = "the kept Flare couldn't be reset: 2 documents stayed open" },
            [pscustomobject]@{ test = "c"; restartReason = $null })
        $said = @(Format-E2EResetFailures $rows)
        $said.Count | Should Be 2
        $said[0] | Should Match "^1 times"
        $said[1] | Should Be "  before b: 2 documents stayed open"
        @(Format-E2EResetFailures @($rows[0], $rows[2])).Count | Should Be 0
    }
}

Describe "The release gate for a kept Flare" {
    function Row($n, $ok, $kind) { [pscustomobject]@{ test = $n; passed = $ok; kind = $kind } }

    It "counts only two runs that both passed every test" {
        (Compare-ReuseRows @((Row "a" $true), (Row "b" $true)) @((Row "a" $true), (Row "b" $true)) "a", "b").Verdict | Should Be "match"
        $d = Compare-ReuseRows @((Row "a" $true), (Row "b" $true)) @((Row "a" $true), (Row "b" $false)) "a", "b"
        "$($d.Verdict) $($d.Differences -join ',')" | Should Be "differ b"
        (Compare-ReuseRows @((Row "a" $false)) @((Row "a" $false)) "a").Verdict | Should BeNullOrEmpty
        (Compare-ReuseRows @((Row "a" $false "not-run")) @((Row "a" $false "not-run")) "a").Verdict | Should BeNullOrEmpty
        (Compare-ReuseRows @((Row "a" $true)) @((Row "a" $true)) "a", "b").Verdict | Should BeNullOrEmpty
        (Compare-ReuseRows @((Row "a" $true)) @((Row "a" $false "not-run")) "a").Verdict | Should BeNullOrEmpty
    }

    It "needs three commits, loses it to a later difference, and earns it again" {
        $f = Join-Path $TestDrive "compare.json"
        Test-ReusePromoted $f | Should Be $false
        foreach ($i in 1..3) { Add-ReuseComparison $f "a" @() }
        Test-ReusePromoted $f | Should Be $false
        foreach ($c in "b", "c") { Add-ReuseComparison $f $c @() }
        Test-ReusePromoted $f | Should Be $true
        Get-ReuseStatus $f | Should BeNullOrEmpty
        Add-ReuseComparison $f "weekly" @("toast")
        Test-ReusePromoted $f | Should Be $false
        foreach ($c in "d", "e") { Add-ReuseComparison $f $c @() }
        Test-ReusePromoted $f | Should Be $false
        Add-ReuseComparison $f "f" @()
        Test-ReusePromoted $f | Should Be $true
    }

    It "reads a damaged file as no matches" {
        $f = Join-Path $TestDrive "damaged.json"
        Set-Content $f "[ half"
        Test-ReusePromoted $f | Should Be $false
    }
}

Describe "Tests that change what Flare remembers ask for their own" {
    It "has -Fresh on each that switches views, floats or resizes, or starts a second Flare" {
        foreach ($f in Get-ChildItem (Join-Path $here "..\tests") -Filter *.ps1) {
            $s = Get-Content $f.FullName -Raw
            if ($s -notmatch 'Show-View|Internal Text Editor|paneFloat|MoveWindow|Start-Process \$[Ff]lare|Flare\.exe') { continue }
            "$($f.BaseName) $([bool]($s -match 'Start-FlareE2E[^\r\n]* -Fresh'))" | Should Be "$($f.BaseName) True"
        }
    }
}

# The module itself, with Flare and its hook stood in for. Nothing here starts, asks or stops a Flare.
Import-Module (Join-Path $here "..\FlareE2E.psm1") -Force

Describe "Keeping Flare from one test to the next" {
    InModuleScope FlareE2E {
        $fixture = Join-Path $TestDrive "fixture"
        New-Item -ItemType Directory -Force $fixture | Out-Null
        Set-Content (Join-Path $fixture "a.flprj") "p"
        $started = (Get-Date).AddMinutes(-5)
        $script:flare = [pscustomobject]@{ Id = 4242; StartTime = $started; HasExited = $false }
        $script:state = [pscustomobject]@{ pane = $null; editor = $null; dialogs = @() }
        $script:answer = [pscustomobject]@{ restart = $null; documents = 0 }
        $script:stopped = 0
        $script:flares = 1
        $script:toast = $null
        Mock Get-Process { if ($Id) { $script:flare } else { @($script:flare) * $script:flares } }
        Mock Stop-Process { $script:stopped++ }
        Mock Wait-Process { }
        Mock Get-E2EState { $script:state }
        Mock Send-E2E { if ($Verb -eq "toast") { [pscustomobject]@{ value = [pscustomobject]@{ text = $script:toast } } } else { [pscustomobject]@{ value = $script:answer } } }
        Mock Stop-E2ETrackChanges { }
        Mock Get-FlareWindow { [pscustomobject]@{ Properties = [pscustomobject]@{ IsEnabled = [pscustomobject]@{ ValueOrDefault = $true } } } }
        Mock Set-E2EMaximized { }
        Mock Write-Host { }

        # A test that passed leaves its Flare, with a topic it changed and a file it added.
        function Leave-Flare([string]$Name) {
            $env:HOUSESTYLE_E2E_KEPT = Join-Path $TestDrive "$Name\kept.json"
            $dir = Join-Path $TestDrive "$Name\run"
            New-Item -ItemType Directory -Force (Join-Path $dir "project"), (Join-Path $dir "hook\appdata") | Out-Null
            Copy-Item (Join-Path $fixture "a.flprj") (Join-Path $dir "project")
            Set-Content (Join-Path $dir "project\left.htm") "x"
            Set-Content (Join-Path $dir "hook\appdata\dismissed.json") "{}"
            Set-Content (Join-Path $dir "export.csv") "x"
            Reset-E2ETiming
            $script:Keepable = $true; $script:KeptFixture = $fixture
            $script:Run = [pscustomobject]@{ Process = $script:flare; Dir = $dir; Hook = (Join-Path $dir "hook"); Next = 7; Version = "1+x"; Resolution = "1x1" }
            Complete-FlareE2E "one" $true
            $script:Run = $null
            Reset-E2ETiming
            $dir
        }

        AfterEach { $env:HOUSESTYLE_E2E_KEPT = $null; $script:flares = 1; $script:toast = $null; $script:state = [pscustomobject]@{ pane = $null; editor = $null; dialogs = @() }; $script:answer = [pscustomobject]@{ restart = $null; documents = 0 } }

        It "resets it for the next test" {
            $dir = Leave-Flare "ok"
            $run = Resume-FlareE2E $fixture @{ AiOff = $true } @{ TourOffered = $true } $false
            $run.Next | Should Be 7
            (Get-E2EReuse).reused | Should Be $true
            Test-Path (Join-Path $dir "project\left.htm") | Should Be $false
            Test-Path (Join-Path $dir "export.csv") | Should Be $false
            Test-Path (Join-Path $dir "hook\appdata\dismissed.json") | Should Be $false
            (Get-Content (Join-Path $dir "hook\appdata\settings.json") -Raw) | Should Match "AiOff"
            $script:stopped | Should Be 0
        }

        It "starts again, and says why, when the plugin can't be shown to be clean" {
            foreach ($case in @(
                    @{ name = "pane"; state = [pscustomobject]@{ pane = @{}; editor = $null; dialogs = @() }; why = "pane is still open" },
                    @{ name = "box"; state = [pscustomobject]@{ pane = $null; editor = $null; dialogs = @([pscustomobject]@{ title = "Rules" }) }; why = "left open: Rules" },
                    @{ name = "docs"; answer = [pscustomobject]@{ restart = $null; documents = 2 }; why = "2 documents stayed open" },
                    @{ name = "memory"; answer = [pscustomobject]@{ restart = $null; documents = 0; left = @("GuideSeed.Failed") }; why = "GuideSeed.Failed" },
                    @{ name = "notice"; toast = "1 issue"; why = "notice" },
                    @{ name = "two"; flares = 2; why = "another Flare" },
                    @{ name = "ribbon"; answer = [pscustomobject]@{ restart = "another ribbon"; documents = 0 }; why = "another ribbon" })) {
                $null = Leave-Flare $case.name
                if ($case["state"]) { $script:state = $case["state"] }
                if ($case["answer"]) { $script:answer = $case["answer"] }
                $script:flares = if ($case["flares"]) { $case["flares"] } else { 1 }
                $script:toast = $case["toast"]
                Resume-FlareE2E $fixture @{} @{} $false | Should BeNullOrEmpty
                (Get-E2EReuse).restartReason | Should Match $case.why
                $script:state = [pscustomobject]@{ pane = $null; editor = $null; dialogs = @() }; $script:answer = [pscustomobject]@{ restart = $null; documents = 0 }
            }
        }

        It "closes Flare after a failure, even one before the test held it" {
            $env:HOUSESTYLE_E2E_KEPT = Join-Path $TestDrive "early\kept.json"
            Reset-E2ETiming; $script:Run = $null; $script:stopped = 0
            Complete-FlareE2E "boom" $false
            $script:stopped | Should Be 1
        }

        It "starts again after a test that failed" {
            $env:HOUSESTYLE_E2E_KEPT = Join-Path $TestDrive "failed\kept.json"
            Reset-E2ETiming; $script:Run = $null
            Complete-FlareE2E "boom" $false
            Reset-E2ETiming
            Resume-FlareE2E $fixture @{} @{} $false | Should BeNullOrEmpty
            (Get-E2EReuse).restartReason | Should Be "the test before, boom, failed"
        }

        Context "the order of the reset" {   # its own mocks
            It "turns Track Changes off for the next test, with the pane and topics closed first" {
                $null = Leave-Flare "tracked"
                $script:order = @()
                Mock Send-E2E { $script:order += $Verb; if ($Verb -eq "toast") { [pscustomobject]@{ value = [pscustomobject]@{ text = $null } } } else { [pscustomobject]@{ value = $script:answer } } }
                Mock Stop-E2ETrackChanges { $script:order += "track changes off" }
                Resume-FlareE2E $fixture @{} @{} $false | Should Not BeNullOrEmpty
                ($script:order -join ",") | Should Be "reset,track changes off,reset,toast"
            }
        }

        Context "a project that was not put back" {   # its own mocks
            It "starts again when the project still differs after it was put back" {
                $null = Leave-Flare "differs"
                Mock Restore-E2EProject { }
                $script:stopped = 0
                Resume-FlareE2E $fixture @{} @{} $false | Should BeNullOrEmpty
                (Get-E2EReuse).restartReason | Should Match "still differs from the fixture: left.htm"
                $script:stopped | Should Be 1
            }
        }
    }
}

Describe "Turning Track Changes off" {
    InModuleScope FlareE2E {
        $project = Join-Path $TestDrive "project"
        New-Item -ItemType Directory -Force (Join-Path $project "Content") | Out-Null
        Set-Content (Join-Path $project "Content\a.htm") "x"
        # One stand-in element for both the Review tab and the button.
        $script:element = [pscustomobject]@{ clicks = 0; Patterns = [pscustomobject]@{
                SelectionItem = [pscustomobject]@{ Pattern = (New-Object psobject | Add-Member ScriptMethod Select { } -PassThru) }
                Toggle = [pscustomobject]@{ Pattern = [pscustomobject]@{ ToggleState = "On" } } }
            Properties = [pscustomobject]@{ IsEnabled = [pscustomobject]@{ ValueOrDefault = $true } } }
        $script:element | Add-Member ScriptMethod Click { $this.clicks++; $this.Patterns.Toggle.Pattern.ToggleState = "Off" }
        $script:window = New-Object psobject | Add-Member ScriptMethod FindFirstDescendant { $script:element } -PassThru
        $script:Run = $null   # no kept Flare from the tests above, whose heartbeat Wait-Until would check
        Mock Send-E2E { }
        Mock Get-E2EState { [pscustomobject]@{ editor = @{} } }
        Mock Get-FlareWindow { $script:window }

        It "clicks the button when it is on, from a topic it opened itself, and leaves it when it is off" {
            Stop-E2ETrackChanges $project
            $script:element.clicks | Should Be 1
            $script:element.Patterns.Toggle.Pattern.ToggleState | Should Be "Off"
            Assert-MockCalled Send-E2E -Times 1 -Exactly -ParameterFilter { $Verb -eq "open" }
            Stop-E2ETrackChanges $project
            $script:element.clicks | Should Be 1
        }
    }
}

Describe "Flare's recorded settings and recorded answers at a start" {
    InModuleScope FlareE2E {
        $script:events = @()
        Mock Get-Process { if ($script:events -notcontains "stopped") { [pscustomobject]@{ Id = 1 } } }
        Mock Stop-Process { $script:events += "stopped"; [pscustomobject]@{ Id = 1 } }
        Mock Wait-Process { }
        Mock Restore-FlareState { $script:events += "restored"; throw "a file is locked" }
        Mock Write-Host { }
        AfterEach { $env:HOUSESTYLE_E2E_BASELINE = $null }

        It "restores only once Flare is closed, and a failure there leaves none running" {
            $env:HOUSESTYLE_E2E_BASELINE = "C:\nowhere"; $env:HOUSESTYLE_E2E_KEPT = $null
            Reset-E2ETiming; $script:events = @()
            { Start-FlareE2E -Fixture $TestDrive -Force } | Should Throw "a file is locked"
            ($script:events -join ",") | Should Be "stopped,restored"
        }

        It "fails when the recording is missing and nothing is being recorded" {
            $was = $env:HOUSESTYLE_E2E_RECORD; $env:HOUSESTYLE_E2E_RECORD = $null
            try { { Start-FlareE2E -Fixture $TestDrive -Force -Ai -Recording (Join-Path $TestDrive "none.recording") } | Should Throw "No recorded AI answers" }
            finally { $env:HOUSESTYLE_E2E_RECORD = $was }
        }

        It "replays nothing in a release check, and replays otherwise" {
            $was = $env:HOUSESTYLE_E2E_RECORD, $env:HOUSESTYLE_E2E_LIVE, $env:ANTHROPIC_API_KEY, $env:HOUSESTYLE_TEST_BIFROST_KEY
            $env:HOUSESTYLE_E2E_RECORD = $null; $env:ANTHROPIC_API_KEY = "sk-test-not-a-real-key"; $env:HOUSESTYLE_TEST_BIFROST_KEY = $null
            $env:HOUSESTYLE_E2E_BASELINE = "C:\nowhere"; $env:HOUSESTYLE_E2E_KEPT = $null
            Mock Start-E2EReplay { $script:events += "replay"; @{} }
            try {
                foreach ($live in "1", $null) {
                    $env:HOUSESTYLE_E2E_LIVE = $live
                    Reset-E2ETiming; $script:events = @()
                    { Start-FlareE2E -Fixture $TestDrive -Force -Ai -Recording $TestDrive } | Should Throw "a file is locked"
                    ($script:events -contains "replay") | Should Be (-not $live)
                }
            }
            finally { $env:HOUSESTYLE_E2E_RECORD, $env:HOUSESTYLE_E2E_LIVE, $env:ANTHROPIC_API_KEY, $env:HOUSESTYLE_TEST_BIFROST_KEY = $was }
        }

        It "names the recorded requests nothing asked for" {
            foreach ($k in "aa", "bb") { Set-Content (Join-Path $TestDrive "$k.request.json") "{}" }
            (@(Get-E2EUnused $TestDrive @("aa")) -join ",") | Should Be "bb"
        }
    }
}

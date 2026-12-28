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

        It "names the recorded requests nothing asked for" {
            foreach ($k in "aa", "bb") { Set-Content (Join-Path $TestDrive "$k.request.json") "{}" }
            (@(Get-E2EUnused $TestDrive @("aa")) -join ",") | Should Be "bb"
        }
    }
}

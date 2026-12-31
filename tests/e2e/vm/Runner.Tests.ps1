# Pester 3. The runner's loop (Runner.ps1) with stand-in tests that start no Flare: what makes a test pass or fail, which
# answers a release check uses, and the recorded answers, through the real replay gateway on this computer.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Import-Module (Join-Path $here "..\FlareE2E.psm1") -Force
. (Join-Path $here "..\Runner.ps1")

function Post-Replay([string]$Body) {
    $q = [Net.WebRequest]::Create("http://127.0.0.1:18081/v1/chat/completions")
    $q.Method = "POST"; $q.Proxy = $null; $q.ServicePoint.Expect100Continue = $false
    $bytes = [Text.Encoding]::UTF8.GetBytes($Body)
    $stream = $q.GetRequestStream(); $stream.Write($bytes, 0, $bytes.Length); $stream.Close()
    try { $q.GetResponse().Close() } catch [Net.WebException] { }
}

Describe "The runner" {
    $was = @{}
    foreach ($n in "OUT", "KEPT", "LIVE", "RECORD") { $was[$n] = [Environment]::GetEnvironmentVariable("HOUSESTYLE_E2E_$n") }
    AfterAll { foreach ($n in $was.Keys) { [Environment]::SetEnvironmentVariable("HOUSESTYLE_E2E_$n", $was[$n]) } }

    # A stand-in repo and fixture, what the preflight check reads in them, and a recording of one request.
    $repo = Join-Path $TestDrive "repo"; $fixture = Join-Path $TestDrive "fixture"; $tests = Join-Path $TestDrive "tests"; $recording = Join-Path $TestDrive "one.recording"
    New-Item -ItemType Directory -Force "$repo\src\FlareAI.Flare", "$repo\src\FlareAI.Core", "$fixture\Content", $tests, $recording | Out-Null
    Set-Content "$repo\src\FlareAI.Flare\E2EHook.cs" "// none"
    $sha = [Security.Cryptography.SHA256]::Create()
    $key = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes('{"asked":1}'))).Replace("-", "").ToLowerInvariant().Substring(0, 32)
    Set-Content "$recording\$key.0.body" '{}'
    Set-Content "$recording\$key.0.meta" '200 1'
    Set-Content "$recording\$key.request.json" '{"asked":1}'

    $replay = "param(`$Fixture)`r`n& (Get-Module FlareE2E) { param(`$r) `$null = Start-E2EReplay `$r @{} } '$recording'"
    $saysLive = "param(`$Fixture)`r`nAdd-Content (Join-Path `$env:HOUSESTYLE_E2E_OUT 'live.txt') `"`$env:HOUSESTYLE_E2E_LIVE.`""
    Set-Content "$tests\ok.ps1" "param(`$Fixture)"
    Set-Content "$tests\boom.ps1" "param(`$Fixture)`r`nthrow 'boom'"
    Set-Content "$tests\live.ps1" $saysLive
    Set-Content "$tests\only.ps1" "# Replay-only: a reason`r`n$saysLive"
    Set-Content "$tests\asked.ps1" "$replay`r`nPost-Replay '{`"asked`":1}'"
    Set-Content "$tests\missed.ps1" "$replay`r`nPost-Replay '{`"asked`":1}'`r`nPost-Replay '{`"asked`":2}'"
    Set-Content "$tests\unused.ps1" $replay

    $script:runs = 0
    function Run([string[]]$Names, [switch]$Live) {
        $script:runs++
        $script:out = Join-Path $TestDrive "out$script:runs"
        New-Item -ItemType Directory -Force $script:out | Out-Null
        $env:HOUSESTYLE_E2E_OUT = $script:out; $env:HOUSESTYLE_E2E_KEPT = $null; $env:HOUSESTYLE_E2E_RECORD = $null
        $files = @($Names | ForEach-Object { Get-Item (Join-Path $tests "$_.ps1") })
        $script:failed = Invoke-E2ERun -Files $files -Fixture $fixture -repo $repo -out $script:out -Root $script:out -PreflightRoot (Join-Path $here "..") -FreshEach -Live:$Live 6>$null
        $rows = @{}
        foreach ($r in @(Get-Content (Join-Path $script:out "results.json") -Raw | ConvertFrom-Json | ForEach-Object { $_ })) { $rows[$r.test] = $r }
        $rows
    }

    It "reports a test that threw as a failure, and counts it" {
        $rows = Run "ok", "boom"
        $rows.ok.passed | Should Be $true
        $rows.boom.passed | Should Be $false
        $rows.boom.kind | Should Be "test"
        $rows.boom.error | Should Be "boom"
        $script:failed | Should Be 1
    }

    It "asks the live model with -Live, except in a Replay-only test, and not without it" {
        $null = Run "live", "only" -Live
        (@(Get-Content "$script:out\live.txt") -join " ") | Should Be "1. ."
        $null = Run "live"
        (@(Get-Content "$script:out\live.txt") -join " ") | Should Be "."
    }

    It "hands its own -Live to the loop" {
        $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $here "..\Run-FlareE2E.ps1"), [ref]$null, [ref]$null)
        $call = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq "Invoke-E2ERun" }, $true))
        $call.Count | Should Be 1
        $call[0].Extent.Text | Should Match '-Live:\$Live\b'
    }

    It "passes a test whose recorded answers were all there and all asked for" {
        (Run "asked").asked.error | Should BeNullOrEmpty
        $script:failed | Should Be 0
    }

    It "fails a test that asked for an answer nobody recorded" {
        $rows = Run "missed"
        $rows.missed.passed | Should Be $false
        $rows.missed.error | Should Match "^1 AI request\(s\) had no recorded answer"
    }

    It "fails a test that left a recorded answer unasked" {
        $rows = Run "unused"
        $rows.unused.passed | Should Be $false
        $rows.unused.error | Should Match "^1 recorded AI answer\(s\) were never asked for"
    }
}

# Pester 3. scripts\release.ps1 against a throwaway repo with its own origin, a stand-in vm.ps1 and a mocked gh.
# No VM is touched and nothing is released.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$source = (Resolve-Path (Join-Path $here '..\..')).Path

$stub = @'
param([string]$Verb, [string]$Test, [switch]$FailFast, [string]$Out)
Add-Content $env:HS_FAKE_LOG $(if ($Verb -eq "test") { "test $Test failfast=$([bool]$FailFast)" } else { $Verb })
if ($Verb -eq "status") { exit [int]$env:HS_FAKE_STATUS }
if ($env:HS_FAKE_ROWS) { Set-Content (Join-Path $Out "results.json") $env:HS_FAKE_ROWS }
exit [int]$env:HS_FAKE_TEST
'@
$pass = '[{"test":"toast","passed":true,"kind":"","error":""},{"test":"ai-fix","passed":true,"kind":"","error":""}]'
$fail = '[{"test":"toast","passed":false,"kind":"test","error":"no toast"},{"test":"ai-fix","passed":false,"kind":"not-run","error":"stopped"}]'
$aiOnly = '[{"test":"toast","passed":true,"kind":"","error":""}]'
$notRun = '[{"test":"toast","passed":false,"kind":"not-run","error":"no VM"}]'

# A clone of a bare origin, one tagged commit and one shipping commit after it.
function New-ReleaseRepo {
    $root = Join-Path $env:TEMP ('rel-' + [guid]::NewGuid().ToString('N'))
    $r = Join-Path $root 'repo'
    git init -q --bare (Join-Path $root 'origin.git')
    git init -q $r
    git -C $r symbolic-ref HEAD refs/heads/main
    foreach ($c in ('user.email t@example.com', 'user.name t', 'commit.gpgsign false', 'tag.gpgsign false', 'core.autocrlf false')) { $k, $v = $c -split ' '; git -C $r config $k $v }
    New-Item -ItemType Directory -Force "$r\scripts\release", "$r\tests\e2e", "$r\src", "$r\changes" | Out-Null
    Copy-Item "$source\scripts\release.ps1" "$r\scripts"
    Copy-Item "$source\scripts\release\Build-WhatsNew.ps1" "$r\scripts\release"
    Set-Content "$r\tests\e2e\vm.ps1" $stub
    New-Item -ItemType Directory -Force "$r\tests\e2e\tests" | Out-Null
    Set-Content "$r\tests\e2e\tests\toast.ps1" "# stand-in"
    Set-Content "$r\tests\e2e\tests\ai-fix.ps1" "# stand-in"
    Set-Content "$r\src\a.cs" "a"
    git -C $r add -A; git -C $r commit -q -m base; git -C $r tag v0.3.4
    Set-Content "$r\src\a.cs" "b"
    git -C $r commit -q -am "Change a"
    git -C $r remote add origin (Join-Path $root 'origin.git')
    git -C $r push -q origin main --tags
    @{ Root = $root; Repo = $r }
}

Describe 'release.ps1' {
    AfterAll { Remove-Variable hsDispatched, hsCalls, hsWatch, hsRepo, hsEnd, hsRunSha, hsCi, hsBusy -Scope Global -ErrorAction SilentlyContinue }
    $env:HS_FAKE_LOG = Join-Path $TestDrive 'vm.log'
    $global:hsDispatched = $null
    $global:hsWatch = 0
    # A function, not Mock: Pester 3 mocks an .exe under the name gh.exe, which the script never calls. Should the
    # function ever be missed, the real gh has no login and no GitHub remote here.
    $env:GH_CONFIG_DIR = Join-Path $TestDrive 'gh'; $env:GH_TOKEN = ''; $env:GH_REPO = ''
    function gh {
        $line = $args -join ' '
        $global:hsCalls += $line
        $global:LASTEXITCODE = 0
        if ($line -like 'run list --workflow build.yml*') { "[{""status"":""completed"",""conclusion"":""$global:hsCi"",""url"":""https://x/ci""}]" }
        elseif ($line -like 'run list --workflow release.yml --limit 5*') { "[{""status"":""$global:hsBusy"",""url"":""https://x/runs/5""}]" }
        elseif ($line -like 'api *') { '[{"ghsa_id":"GHSA-aaaa","state":"draft","severity":"high","summary":"Draft one"},{"ghsa_id":"GHSA-bbbb","state":"published","severity":"low","summary":"Old one"}]' }
        elseif ($line -like 'run list*') {
            $sha = git -C $global:hsRepo rev-parse HEAD
            $old = "{""databaseId"":6,""headSha"":""$sha"",""url"":""https://x/runs/6"",""createdAt"":""2027-01-01T00:00:00Z"",""event"":""workflow_dispatch""}"
            if ($global:hsRunSha) { $sha = $global:hsRunSha }
            $new = "{""databaseId"":7,""headSha"":""$sha"",""url"":""https://x/runs/7"",""createdAt"":""2027-01-02T00:00:00Z"",""event"":""workflow_dispatch""}"
            if ($global:hsDispatched) { "[$old,$new]" } else { "[$old]" }
        }
        elseif ($line -like 'run view*') {
            if ($global:hsEnd) { "{""status"":""completed"",""conclusion"":""$global:hsEnd""}" } else { $global:LASTEXITCODE = 1 }
        }
        elseif ($line -like 'workflow run*') { $global:hsDispatched = $line }
        elseif ($line -like 'run watch*') { $global:LASTEXITCODE = $global:hsWatch }
        elseif ($line -like 'release view*') { '{"tagName":"v0.3.5","url":"https://x/releases/v0.3.5"}' }
    }

    BeforeEach {
        $made = New-ReleaseRepo
        $global:hsRepo = $made.Repo
        $script:results = Join-Path $made.Root 'results'
        $global:hsDispatched = $null
        $global:hsCalls = @()
        $global:hsWatch = 0
        $global:hsEnd = "success"
        $global:hsRunSha = $null
        $global:hsCi = "success"
        $global:hsBusy = "completed"
        $script:locks = Join-Path $made.Root 'locks'
        $env:HS_FAKE_STATUS = 0; $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $pass
        Remove-Item $env:HS_FAKE_LOG -ErrorAction SilentlyContinue
        Push-Location $made.Root
    }
    AfterEach { Pop-Location }

    function Run([hashtable]$With = @{}) {
        if (-not $With.ReportsScript) { $With.ReportsScript = Join-Path $TestDrive 'no-reports.ps1' }
        $script:output = (& "$global:hsRepo\scripts\release.ps1" -ResultsRoot $script:results -LockDir $script:locks @With 6>&1 | Out-String)
        Set-Location (Split-Path $global:hsRepo)
        $LASTEXITCODE
    }
    function VmLog { @(Get-Content $env:HS_FAKE_LOG -ErrorAction SilentlyContinue) }

    It 'refuses a dirty tree' {
        Set-Content "$global:hsRepo\new.txt" x
        Run | Should Be 1
        $script:output | Should Match 'uncommitted or untracked'
        VmLog | Should BeNullOrEmpty
    }
    It 'refuses a branch other than main' {
        git -C $global:hsRepo checkout -q -b topic
        Run | Should Be 1
        $script:output | Should Match 'not main'
    }
    It 'refuses a checkout behind origin/main' {
        git -C $global:hsRepo reset -q --hard HEAD~1
        Run | Should Be 1
        $script:output | Should Match 'is not origin/main'
        VmLog | Should BeNullOrEmpty
    }
    It 'stops on an unhealthy VM, before any test' {
        $env:HS_FAKE_STATUS = 1
        Run | Should Be 1
        $script:output | Should Match 'not healthy'
        VmLog | Should Be 'status'
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'stops on a failed live test and says which, and where its artifacts are' {
        $env:HS_FAKE_TEST = 1; $env:HS_FAKE_ROWS = $fail
        Run | Should Be 1
        $script:output | Should Match 'toast \(test\): no toast'
        $script:output | Should Match ([regex]::Escape($script:results) + '\\\d{8}-\d{6}-\d{3}\\toast')
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'stops when tests did not run (exit 200)' {
        $env:HS_FAKE_TEST = 200; $env:HS_FAKE_ROWS = $notRun
        Run | Should Be 1
        $script:output | Should Match 'Tests did not run'
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'stops when there are no results, whatever the exit code' {
        $env:HS_FAKE_ROWS = ''
        Run | Should Be 1
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'records the checked commit and, with -CheckOnly, starts nothing' {
        Run @{ CheckOnly = $true } | Should Be 0
        $global:hsDispatched | Should BeNullOrEmpty
        $head = git -C $global:hsRepo rev-parse HEAD
        $script:output | Should Match "passed for commit $head"
        $script:output | Should Match 'WARNING: 1 files under src/'
        $record = Get-Content (Get-ChildItem $script:results -Recurse -Filter release-check.json).FullName -Raw | ConvertFrom-Json
        $record.commit | Should Be $head
        $record.passed | Should Be $true
        VmLog | Should Be @('status', 'test ai-fix,toast failfast=True')
    }
    It 'dispatches and watches when everything passed' {
        Run | Should Be 0
        $head = git -C $global:hsRepo rev-parse HEAD
        $global:hsDispatched | Should Be "workflow run release.yml --ref main -f expected_sha=$head"
        $script:output | Should Match 'released v0.3.5'
        ($global:hsCalls -contains 'run watch 7 --exit-status') | Should Be $true
    }
    It 'passes -Version, -DryRun and -NoAi through' {
        $env:HS_FAKE_ROWS = $aiOnly
        Run @{ Version = '0.4.0'; DryRun = $true; NoAi = $true } | Should Be 0
        $head = git -C $global:hsRepo rev-parse HEAD
        $global:hsDispatched | Should Be "workflow run release.yml --ref main -f expected_sha=$head -f version=0.4.0 -f dry_run=true"
        $script:output | Should Match 'WITHOUT the ai-\* tests'
        $script:output | Should Match 'dry run passed'
        (VmLog)[1] | Should Be 'test toast failfast=True'
    }
    It 'reports a failed release run' {
        $global:hsWatch = 1; $global:hsEnd = "failure"
        Run | Should Be 1
        $script:output | Should Match 'release run FAILED'
    }
    It 'says it could not watch, not that the run failed, when gh cannot be reached' {
        $global:hsWatch = 1; $global:hsEnd = $null
        Run | Should Be 1
        $script:output | Should Match 'COULD NOT WATCH'
        $script:output | Should Match 'gh run view 7'
        $script:output | Should Not Match 'FAILED'
    }
    It 'reports success when only the watch failed' {
        $global:hsWatch = 1
        Run | Should Be 0
        $script:output | Should Match 'released v0.3.5'
    }
    It 'finds the run although main moved, and says the commit check stopped it' {
        $global:hsRunSha = '0000000000000000000000000000000000000000'; $global:hsWatch = 1; $global:hsEnd = "failure"
        Run | Should Be 1
        $script:output | Should Match 'commit check, nothing was released'
        ($global:hsCalls -contains 'run watch 7 --exit-status') | Should Be $true
    }
    It 'stops when a test has no result, although the exit code is 0' {
        $env:HS_FAKE_ROWS = '[{"test":"toast","passed":true}]'
        Run | Should Be 1
        $script:output | Should Match 'ai-fix has no result'
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'prints what will ship and the draft advisories before the tests' {
        Run @{ CheckOnly = $true } | Should Be 0
        $script:output | Should Match '0\.3\.5 from'
        $script:output | Should Match '1 commits on main since v0\.3\.4'
        $script:output | Should Match 'GHSA-aaaa \(high\) Draft one'
        $script:output | Should Not Match 'GHSA-bbbb'
    }
    It 'stops before any test when CI failed on the commit or a release run is going' {
        $global:hsCi = "failure"
        Run | Should Be 1
        $script:output | Should Match 'CI failure on this commit'
        $global:hsCi = "success"; $global:hsBusy = "in_progress"
        Run | Should Be 1
        $script:output | Should Match 'already going'
        VmLog | Should BeNullOrEmpty
    }
    It 'with -Status, says what waits and what blocks, without the VM and without releasing' {
        Run @{ Status = $true } | Should Be 0
        $script:output | Should Match 'not been checked'
        $script:output | Should Match 'nothing blocks it'
        New-Item -ItemType Directory -Force $script:locks | Out-Null
        Set-Content "$script:locks\HSFACTORY.lock" "$PID 0"
        git -C $global:hsRepo checkout -q -b topic
        Run @{ Status = $true } | Should Be 1
        $script:output | Should Match 'BLOCKED: The checkout is on .topic.'
        $script:output | Should Match 'BLOCKED: The test VM is in use'
        VmLog | Should BeNullOrEmpty
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'with -Rerun, runs only what has not passed, and names the test that passed later as flaky' {
        $env:HS_FAKE_TEST = 200; $env:HS_FAKE_ROWS = '[{"test":"ai-fix","passed":true},{"test":"toast","passed":false,"kind":"test","error":"no toast"}]'
        Run | Should Be 1
        Remove-Item $env:HS_FAKE_LOG
        $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = '[{"test":"toast","passed":true}]'
        Run @{ Rerun = $true } | Should Be 0
        (VmLog)[1] | Should Be 'test toast failfast=True'
        $script:output | Should Match 'FLAKY[^:]*: toast'
        $global:hsDispatched | Should Match 'expected_sha='
    }
    It 'with -Rerun after a passed check, releases without running the tests again' {
        Run @{ CheckOnly = $true } | Should Be 0
        Remove-Item $env:HS_FAKE_LOG
        Run @{ Rerun = $true } | Should Be 0
        VmLog | Should BeNullOrEmpty
        $script:output | Should Match 'every test already passed'
        $script:output | Should Not Match 'FLAKY'
    }
    It 'refuses -Rerun on a commit that was never checked' {
        Run @{ Rerun = $true } | Should Be 1
        $script:output | Should Match 'needs an earlier check'
        VmLog | Should BeNullOrEmpty
    }
    It 'runs the test that failed last time first, even on a new commit' {
        $env:HS_FAKE_TEST = 200; $env:HS_FAKE_ROWS = $fail
        Run | Should Be 1
        Set-Content "$global:hsRepo\src\a.cs" "c"
        git -C $global:hsRepo commit -q -am "Fix"; git -C $global:hsRepo push -q origin main
        Remove-Item $env:HS_FAKE_LOG
        $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $pass
        Run | Should Be 0
        (VmLog)[1] | Should Be 'test toast,ai-fix failfast=True'
        $script:output | Should Not Match 'FLAKY'
    }
    It 'after releasing, lists the advisories and the reports to close, and closes nothing' {
        $reports = Join-Path $TestDrive 'reports.ps1'
        Set-Content $reports 'param([switch]$WhatIf) if ($WhatIf) { "report #3: would close, all of #9 are closed"; "report #4: waiting on #10" } else { "CLOSED SOMETHING" }'
        Run @{ ReportsScript = $reports } | Should Be 0
        $script:output | Should Match 'report #3: would close'
        $script:output | Should Not Match 'report #4|CLOSED SOMETHING'
        $script:output | Should Match 'gh issue close N .*Fixed in House Style 0\.3\.5'
        @($global:hsCalls | Where-Object { $_ -like 'api*' -and $_ -match '-X|--method|-f ' }).Count | Should Be 0
    }
    It 'fails on a parameter it does not know, before doing anything' {
        foreach ($typo in '-WhatIf', '-DryRunn', '-Dry-Run', 'extra words') {
            $out = cmd /c "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$global:hsRepo\scripts\release.ps1`" -ResultsRoot `"$script:results`" $typo 2>&1"
            $LASTEXITCODE | Should Not Be 0
            VmLog | Should BeNullOrEmpty
        }
    }
}

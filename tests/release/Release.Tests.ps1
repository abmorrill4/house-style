# Pester 3. scripts\release.ps1 against a throwaway repo with its own origin, a stand-in vm.ps1 and a mocked gh.
# No VM is touched and nothing is released.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$source = (Resolve-Path (Join-Path $here '..\..')).Path

$stub = @'
param([string]$Verb, [string]$Test, [string]$Out, [switch]$Json, [switch]$FreshEach, [switch]$Live)
if ($Verb -eq "test" -and $env:HS_FAKE_LIVE) { Add-Content $env:HS_FAKE_LIVE "$([bool]$Live)" }
Add-Content $env:HS_FAKE_LOG $(if ($Verb -eq "test") { "$(if ($FreshEach) { 'test' } else { 'reuse' }) $Test" } else { $Verb })
if ($Verb -eq "status" -and $env:HS_FAKE_FAULT -and -not @(Get-Content $env:HS_FAKE_LOG | Where-Object { $_ -eq "stop" }).Count) {
    "[{""vm"":""HSFACTORY"",""flareVersion"":""1"",""faults"":[""$env:HS_FAKE_FAULT""]}]"; exit 1
}
if ($Verb -eq "stop") { exit 0 }
if ($Verb -eq "status") {
    "[{""vm"":""HSFACTORY"",""flareVersion"":""$env:HS_FAKE_FLARE"",""faults"":[$(if ([int]$env:HS_FAKE_STATUS) { '""not running""' })]}]"
    exit [int]$env:HS_FAKE_STATUS
}
$build = "$(git -C (Split-Path (Split-Path $PSScriptRoot)) rev-parse --short HEAD)"
if ($env:HS_FAKE_ROWS) {
    $rows = $env:HS_FAKE_ROWS.Replace("@BUILD@", $build)
    New-Item -ItemType Directory -Force $Out | Out-Null
    Set-Content (Join-Path $Out "results.json") $rows
    foreach ($r in @($rows | ConvertFrom-Json | ForEach-Object { $_ })) {
        New-Item -ItemType Directory -Force (Join-Path $Out $r.test) | Out-Null
        if (-not $r.passed -or $r.firstTry) { Set-Content (Join-Path $Out "$($r.test)\$($r.test).png") "" }
        if ($r.firstTry) { Set-Content (Join-Path $Out "$($r.test)\$($r.test)-retry.png") "" }
    }
}
if ($env:HS_FAKE_DIRTY) { Set-Content (Join-Path (Split-Path (Split-Path $PSScriptRoot)) "dirty.txt") "x" }
$repo = Split-Path (Split-Path $PSScriptRoot)
if ($env:HS_FAKE_NOFETCH) { git -C $repo remote set-url origin (Join-Path $repo "no-such-origin") }
if ($env:HS_FAKE_COMMIT) { git -C $repo commit -q --allow-empty -m "Local" }
if ($env:HS_FAKE_MOVE) {
    $origin = "$(git -C $repo remote get-url origin)"
    $tree = "main^{tree}"; $parent = @("-p", "main")
    if ($env:HS_FAKE_MOVE -eq "replace") { $parent = @() }
    if ($env:HS_FAKE_MOVE -eq "workflow") {   # the same tree without its workflow
        $env:GIT_INDEX_FILE = Join-Path (Split-Path $origin) "moved.index"
        git -C $origin read-tree main; git -C $origin --work-tree=. update-index --force-remove .github/workflows/build.yml
        $tree = git -C $origin write-tree
        $env:GIT_INDEX_FILE = ""
    }
    $next = git -C $origin -c user.name=t -c user.email=t@example.com commit-tree $tree @parent -m "Merged during the check"
    git -C $origin update-ref refs/heads/main $next
}
exit [int]$env:HS_FAKE_TEST
'@
function Row($test, $passed, $kind = "", $build = "@BUILD@", $extra = "") { "{""test"":""$test"",""passed"":$(if ($passed) { 'true' } else { 'false' }),""kind"":""$kind"",""error"":""boom"",""version"":""0.1.0+$build""$extra}" }
function Rows { "[$($args -join ',')]" }
$pass = Rows (Row "toast" $true) (Row "ai-fix" $true)
$fail = Rows (Row "toast" $false "test") (Row "ai-fix" $true)
$toastOk = Rows (Row "toast" $true)
$toastBad = Rows (Row "toast" $false "test")
$aiOnly = $toastOk

# A clone of a bare origin, one tagged commit and one shipping commit after it.
function New-ReleaseRepo {
    $root = Join-Path $env:TEMP ('rel-' + [guid]::NewGuid().ToString('N'))
    $r = Join-Path $root 'repo'
    git init -q --bare (Join-Path $root 'origin.git')
    git init -q $r
    git -C $r symbolic-ref HEAD refs/heads/main
    foreach ($c in ('user.email t@example.com', 'user.name t', 'commit.gpgsign false', 'tag.gpgsign false', 'core.autocrlf false')) { $k, $v = $c -split ' '; git -C $r config $k $v }
    New-Item -ItemType Directory -Force "$r\scripts\release", "$r\tests\e2e", "$r\src", "$r\changes" | Out-Null
    Copy-Item "$source\scripts\release.ps1", "$source\scripts\FlareApp.ps1" "$r\scripts"
    Copy-Item "$source\tests\e2e\vm" "$r\tests\e2e" -Recurse
    Copy-Item "$source\tests\e2e\Reuse.ps1" "$r\tests\e2e"   # Vm.psm1 loads it
    Copy-Item "$source\scripts\release\Build-WhatsNew.ps1" "$r\scripts\release"
    Set-Content "$r\tests\e2e\vm.ps1" $stub
    New-Item -ItemType Directory -Force "$r\tests\e2e\media" | Out-Null
    Set-Content "$r\tests\e2e\media\media.mjs" 'if (process.env.HS_FAKE_STALE) { console.log(`Retake shot ${process.env.HS_FAKE_STALE}. ${process.argv.slice(2).join(" ")}`); process.exit(1) }'
    New-Item -ItemType Directory -Force "$r\tests\e2e\tests", "$r\.github\workflows" | Out-Null
    Set-Content "$r\.github\workflows\build.yml" "env:", "  DOCS_CHECKS: fail"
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
    AfterAll { Remove-Variable hsDispatched, hsCalls, hsWatch, hsRepo, hsEnd, hsStatuses, hsHolds, hsNoStatus, hsCi, hsBusy, hsCiState -Scope Global -ErrorAction SilentlyContinue }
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
        if ($line -like 'run list --workflow build.yml*') {
            if ($global:hsCiState -eq "unreadable") { $global:LASTEXITCODE = 1 }
            elseif ($global:hsCiState -eq "none") { "[]" }
            else { "[{""status"":""$global:hsCiState"",""conclusion"":""$global:hsCi"",""url"":""https://x/ci""}]" }
        }
        elseif ($line -like 'run list --workflow release.yml --limit 5*') { "[{""status"":""$global:hsBusy"",""url"":""https://x/runs/5""}]" }
        elseif ($line -like 'api repos/*/statuses/*') {
            if ($global:hsNoStatus) { $global:LASTEXITCODE = 1 } else { $global:hsStatuses += $line -replace '^api repos/abmorrill4/house-style/statuses/' }
        }
        elseif ($line -like 'api repos/*/issues*') {
            if ($global:hsHolds -eq "unreadable") { $global:LASTEXITCODE = 1 }
            elseif ($env:HS_FAKE_HOLD -and (Test-Path $env:HS_FAKE_LOG)) { '[{"number":8,"state":"open","title":"Releases are on hold","created_at":"2020-01-01T00:00:00Z"}]' }   # it came once the VM was in use
            else { $global:hsHolds }
        }
        elseif ($line -like 'api *') { '[{"ghsa_id":"GHSA-aaaa","state":"draft","severity":"high","summary":"Draft one"},{"ghsa_id":"GHSA-bbbb","state":"published","severity":"low","summary":"Old one"}]' }
        elseif ($line -like 'run list*') {
            $old = "{""databaseId"":6,""url"":""https://x/runs/6"",""createdAt"":""2027-01-01T00:00:00Z"",""event"":""workflow_dispatch""}"
            $new = "{""databaseId"":7,""url"":""https://x/runs/7"",""createdAt"":""2027-01-02T00:00:00Z"",""event"":""workflow_dispatch""}"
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
        $global:hsStatuses = @()
        $global:hsHolds = "[]"
        $global:hsNoStatus = $false
        $global:hsCi = "success"
        $global:hsBusy = "completed"
        $global:hsCiState = "completed"
        $env:HS_FAKE_FLARE = "21.0.0.1"; $env:HS_FAKE_DIRTY = ""; $env:HS_FAKE_MOVE = ""; $env:HS_FAKE_COMMIT = ""; $env:HS_FAKE_NOFETCH = ""
        $script:locks = Join-Path $made.Root 'locks'
        $env:HS_FAKE_STATUS = 0; $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $pass
        Remove-Item $env:HS_FAKE_LOG -ErrorAction SilentlyContinue
        Push-Location $made.Root
    }
    AfterEach { Pop-Location }

    function Run([hashtable]$With = @{}) {
        if (-not $With.ReportsScript) { $With.ReportsScript = Join-Path $TestDrive 'no-reports.ps1' }
        $script:output = (& "$global:hsRepo\scripts\release.ps1" -ResultsRoot $script:results -LockDir $script:locks @With 6>&1 | Out-String -Width 4000)
        Set-Location (Split-Path $global:hsRepo)
        $LASTEXITCODE
    }
    # The last live-tests status set, as "state description".
    function LastStatus { if ($global:hsStatuses.Count) { $global:hsStatuses[-1] -replace '^[0-9a-f]{40} -f state=(\w+) -f context=live-tests -f description=', '$1 ' } }
    function VmLog { @(Get-Content $env:HS_FAKE_LOG -ErrorAction SilentlyContinue) }

    It 'asks the live model, and names the tests that ran on saved answers' {
        $env:HS_FAKE_LIVE = Join-Path $TestDrive 'live.log'
        $env:HS_FAKE_ROWS = Rows (Row "toast" $true) (Row "ai-fix" $true "" "@BUILD@" ',"recorded":"two identical steps"')
        try {
            Run @{ CheckOnly = $true } | Should Be 0
            (@(Get-Content $env:HS_FAKE_LIVE | Sort-Object -Unique) -join ",") | Should Be "True"
            $script:output | Should Match '1 tests ran on saved AI answers'
            $script:output | Should Match 'ai-fix: two identical steps'
        }
        finally { $env:HS_FAKE_LIVE = "" }
    }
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
        Run | Should Be 2
        $script:output | Should Match 'toast \(test\): boom'
        LastStatus | Should Be 'error The live tests failed: toast. Each gets one rerun on this commit: -Rerun (exit 1).'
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
        VmLog | Should Be @('status', 'test ai-fix,toast', 'reuse ai-fix,toast')
    }
    It 'dispatches and watches when everything passed' {
        Run | Should Be 0
        $head = git -C $global:hsRepo rev-parse HEAD
        $global:hsDispatched | Should Be "workflow run release.yml --ref main -f commit=$head"
        $script:output | Should Match 'released v0.3.5'
        ($global:hsCalls -contains 'run watch 7 --exit-status') | Should Be $true
        $global:hsStatuses.Count | Should Be 1
        $global:hsStatuses[0] | Should Match "^$head "
        LastStatus | Should Be 'success Every live test passed (2 tests).'
    }
    It 'releases nothing on hold, before the tests or when the hold came during them, and says why' {
        $global:hsHolds = '[{"number":7,"state":"open","title":"Some words","created_at":"2020-01-01T00:00:00Z"}]'
        Run | Should Be 1
        $script:output | Should Match 'on hold \(#7\)'
        $script:output | Should Not Match 'Some words'
        VmLog | Should BeNullOrEmpty
        Run @{ CheckOnly = $true } | Should Be 0
        LastStatus | Should Match '^success'
        $env:HS_FAKE_HOLD = "1"; $global:hsHolds = "[]"; Remove-Item $env:HS_FAKE_LOG
        try { Run @{ Rerun = $true } | Should Be 1 } finally { $env:HS_FAKE_HOLD = "" }
        $script:output | Should Match 'on hold \(#8\)'
        LastStatus | Should Match '^success'
        $global:hsHolds = "unreadable"
        Run @{ Rerun = $true } | Should Be 1
        $script:output | Should Match "Couldn't read whether releases are on hold"
        Run @{ Status = $true } | Should Be 1
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'never releases a commit older than a withdrawal, though the fix has lifted the hold' {
        $global:hsHolds = '[{"number":9,"state":"closed","title":"House Style 0.3.4 is withdrawn","created_at":"2099-01-01T00:00:00Z"}]'
        Run | Should Be 1
        $script:output | Should Match 'older than the withdrawal in #9'
        $global:hsDispatched | Should BeNullOrEmpty
        $global:hsHolds = '[{"number":9,"state":"closed","title":"House Style 0.3.4 is withdrawn","created_at":"2020-01-01T00:00:00Z"},{"number":10,"state":"closed","title":"Releases are on hold","created_at":"2099-01-01T00:00:00Z"}]'
        Run | Should Be 0
    }
    It 'releases nothing when GitHub does not take the result' {
        $global:hsNoStatus = $true
        Run | Should Be 1
        $script:output | Should Match 'needs the live-tests status'
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'refuses to release without the ai-* tests' {
        Run @{ NoAi = $true } | Should Be 1
        $script:output | Should Match 'needs every live test'
        VmLog | Should BeNullOrEmpty
        $env:HS_FAKE_ROWS = $aiOnly
        Run @{ NoAi = $true; CheckOnly = $true } | Should Be 0
        LastStatus | Should BeNullOrEmpty
    }
    It 'passes -Version, -DryRun and -NoAi through' {
        $env:HS_FAKE_ROWS = $aiOnly
        Run @{ Version = '0.4.0'; DryRun = $true; NoAi = $true } | Should Be 0
        $head = git -C $global:hsRepo rev-parse HEAD
        $global:hsDispatched | Should Be "workflow run release.yml --ref main -f commit=$head -f version=0.4.0 -f dry_run=true"
        $script:output | Should Match 'WITHOUT the ai-\* tests'
        $script:output | Should Match 'dry run passed'
        (VmLog)[1] | Should Be 'test toast'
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
    It 'stops when a test has no result, although the exit code is 0' {
        $env:HS_FAKE_ROWS = $toastOk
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
        Set-Content "$script:locks\HSFACTORY.lock" "$PID $((Get-Process -Id $PID).StartTime.ToUniversalTime().Ticks)"
        git -C $global:hsRepo checkout -q -b topic
        Run @{ Status = $true } | Should Be 1
        $script:output | Should Match 'BLOCKED: The checkout is on .topic.'
        $script:output | Should Match 'BLOCKED: The test VM is in use'
        VmLog | Should BeNullOrEmpty
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'blocks on stale docs media, frame-only included, in -Status and in a release' {
        $env:HS_FAKE_STALE = 'ribbon'
        try {
            Run @{ Status = $true } | Should Be 1
            $script:output | Should Match 'BLOCKED: Docs media is stale.*ribbon\. stale --strict'
            Run | Should Be 1
            $script:output | Should Match 'STOPPED.*Docs media is stale'
            VmLog | Should BeNullOrEmpty
            $global:hsDispatched | Should BeNullOrEmpty
        }
        finally { Remove-Item Env:HS_FAKE_STALE }
    }
    It 'only warns about stale docs media while DOCS_CHECKS is warn' {
        Set-Content "$global:hsRepo\.github\workflows\build.yml" "env:", "  # Docs work is paused.", "  DOCS_CHECKS: warn"
        git -C $global:hsRepo commit -q -am "Pause docs"
        git -C $global:hsRepo push -q origin main
        $env:HS_FAKE_STALE = 'ribbon'
        try {
            Run @{ Status = $true } | Should Be 0
            $script:output | Should Match 'WARNING: docs media is stale.*ribbon'
            $script:output | Should Match 'nothing blocks it'
            $script:output | Should Not Match 'BLOCKED'
            Run @{ CheckOnly = $true } | Should Be 0
            $script:output | Should Match 'WARNING: docs media is stale.*ribbon'
        }
        finally { Remove-Item Env:HS_FAKE_STALE }
    }
    It 'keeps no match from a -NoAi run, and three of one commit are not enough' {
        $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $pass
        foreach ($i in 1..3) { Run @{ CheckOnly = $true } | Should Be 0 }
        Remove-Item $env:HS_FAKE_LOG
        Run @{ CheckOnly = $true } | Should Be 0
        @(VmLog | Where-Object { $_ -like 'test *' }).Count | Should Be 1
        $script:output = ''
        Run @{ Status = $true } | Out-Null
        $script:output | Should Match '1 of 3 clean matches'
    }
    It 'runs the kept Flare alone after three commits matched' {
        $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $pass
        New-Item -ItemType Directory -Force $script:results | Out-Null
        ConvertTo-Json -InputObject @('a', 'b', 'c' | ForEach-Object { @{ commit = $_; matched = $true; differences = @() } }) | Set-Content (Join-Path $script:results 'reuse-compare.json')
        Run @{ CheckOnly = $true } | Should Be 0
        @(VmLog | Where-Object { $_ -like 'test *' }).Count | Should Be 0
        @(VmLog | Where-Object { $_ -like 'reuse *' }).Count | Should Be 1
    }
    It 'keeps the passes when the comparison run gives nothing readable' {
        $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $pass
        New-Item -ItemType Directory -Force $script:results | Out-Null
        Set-Content (Join-Path $script:results 'reuse-compare.json') '[ half'
        Run @{ CheckOnly = $true } | Should Be 0
    }
    function FailOnce { $env:HS_FAKE_TEST = 1; $env:HS_FAKE_ROWS = $fail; $null = Run; Remove-Item $env:HS_FAKE_LOG; $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $toastOk }
    function PassCheck { $null = Run @{ CheckOnly = $true }; Remove-Item $env:HS_FAKE_LOG }
    function Records { @(Get-ChildItem $script:results -Recurse -Filter release-check.json | Sort-Object FullName) }

    It 'with -Rerun, runs only what has not passed, and reports the flaky test with both screenshots and the issue command' {
        FailOnce
        Run @{ Rerun = $true } | Should Be 0
        (VmLog)[1] | Should Be 'test toast'
        $script:output | Should Match 'FLAKY[^\n]*toast'
        $script:output | Should Match 'failed: .*\\toast\\toast\.png'
        $script:output | Should Match 'passed: .*\\toast'
        $script:output | Should Match 'gh issue create -R abmorrill4/house-style .*--label bug --label area:e2e --label from:owner'
        @($global:hsCalls | Where-Object { $_ -like 'issue create*' }).Count | Should Be 0
        $global:hsDispatched | Should Match 'commit='
        Run @{ Status = $true } | Should Be 0
        $script:output | Should Match 'FLAKY[^\n]*toast'
    }
    It 'gives a test one rerun per commit, and blocks it after the second failure' {
        FailOnce
        $env:HS_FAKE_TEST = 1; $env:HS_FAKE_ROWS = $toastBad
        Run @{ Rerun = $true } | Should Be 1
        LastStatus | Should Be 'failure The live tests failed. toast failed twice on this commit, so it is not run again until there is a new commit. (exit 1).'
        Remove-Item $env:HS_FAKE_LOG
        $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $pass
        foreach ($with in @{}, @{ Rerun = $true }) {
            Run $with | Should Be 1
            $script:output | Should Match 'toast failed twice on this commit'
            LastStatus | Should Match '^failure toast failed twice'
        }
        VmLog | Should BeNullOrEmpty
        Run @{ Status = $true } | Should Be 1
        $script:output | Should Match 'BLOCKED: toast failed twice'
    }
    It 'blocks a commit only after three checks in which Flare did not start or a result went missing' {
        $down = Rows (Row "toast" $false "vm" "@BUILD@" ',"firstTry":{"kind":"vm"}') (Row "ai-fix" $false "not-run")
        $env:HS_FAKE_TEST = 200; $env:HS_FAKE_ROWS = $down
        Run | Should Be 1
        $env:HS_FAKE_ROWS = Rows (Row "toast" $false "no-result") (Row "ai-fix" $true)
        Run | Should Be 1
        LastStatus | Should Match '^error '
        $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $pass
        Run | Should Be 0
        $env:HS_FAKE_TEST = 200; $env:HS_FAKE_ROWS = $down
        Run | Should Be 1
        LastStatus | Should Match "^failure .*Flare didn't start for toast in 3 checks"
        Remove-Item $env:HS_FAKE_LOG
        Run | Should Be 1
        VmLog | Should BeNullOrEmpty
    }
    It 'cleans up what a stopped run left on the VM, and nothing else' {
        $env:HS_FAKE_FAULT = "stale lock from PID 12 (vm.ps1 stop)"
        try {
            Run @{ CheckOnly = $true } | Should Be 0
            ((VmLog)[0..2] -join ',') | Should Be 'status,stop,status'
            Remove-Item $env:HS_FAKE_LOG
            $env:HS_FAKE_FAULT = "the screen is locked"
            Run | Should Be 1
            (VmLog) -join ',' | Should Be 'status'
        }
        finally { $env:HS_FAKE_FAULT = "" }
    }
    It 'reports a test that passed only on the retry inside a run as flaky' {
        $env:HS_FAKE_ROWS = Rows (Row "toast" $true "" "@BUILD@" ',"firstTry":{"kind":"vm"}') (Row "ai-fix" $true)
        Run @{ CheckOnly = $true } | Should Be 0
        $script:output | Should Match 'FLAKY[^\n]*toast'
        $script:output | Should Match 'passed: .*toast-retry\.png'
    }
    It 'points at the retry screenshot when the retry failed too' {
        $env:HS_FAKE_TEST = 1; $env:HS_FAKE_ROWS = Rows (Row "toast" $false "vm" "@BUILD@" ',"firstTry":{"kind":"vm"}') (Row "ai-fix" $true)
        Run | Should Be 1
        $script:output | Should Match 'toast \(vm\): boom\r?\n\s+\S+toast-retry\.png'
    }
    It 'with -Rerun after a passed check, releases without running the tests again, and says so' {
        PassCheck
        Run @{ Rerun = $true } | Should Be 0
        VmLog | Should Be 'status'
        $script:output | Should Match 'No test is run'
        $script:output | Should Not Match 'FLAKY'
        $global:hsDispatched | Should Match 'commit='
    }
    It 'runs everything again when the Flare version or the AI setting differs' {
        PassCheck
        $env:HS_FAKE_FLARE = "22.0.0.0"
        $null = Run @{ Rerun = $true; CheckOnly = $true }
        (VmLog)[1] | Should Be 'test ai-fix,toast'
        Remove-Item $env:HS_FAKE_LOG
        $env:HS_FAKE_ROWS = $aiOnly
        $null = Run @{ Rerun = $true; CheckOnly = $true; NoAi = $true }
        (VmLog)[1] | Should Be 'test toast'
    }
    It 'does not reuse a pass of another plugin build' {
        $env:HS_FAKE_ROWS = Rows (Row "toast" $true "" "fffffff") (Row "ai-fix" $true "" "fffffff")
        PassCheck
        $null = Run @{ Rerun = $true; CheckOnly = $true }
        (VmLog)[1] | Should Be 'test ai-fix,toast'
    }
    It 'does not pass a first run on tests that ran another plugin build' {
        $env:HS_FAKE_ROWS = Rows (Row "toast" $true) (Row "ai-fix" $true "" "fffffff")
        Run | Should Be 1
        $build = git -C $global:hsRepo rev-parse --short HEAD
        $script:output | Should Match "The release needs plugin build $build, but the tests ran build fffffff \(exit 0\)"
        $global:hsDispatched | Should BeNullOrEmpty
        (Get-Content (Records)[-1].FullName -Raw | ConvertFrom-Json).passed | Should Be $false
    }
    It 'names the failed tests before it says the fetch failed' {
        $env:HS_FAKE_NOFETCH = "1"; $env:HS_FAKE_TEST = 1; $env:HS_FAKE_ROWS = $fail
        Run | Should Be 1
        $script:output | Should Match '(?s)toast \(test\): boom.*git fetch .*failed'
        $global:hsDispatched | Should BeNullOrEmpty
    }
    It 'does not reuse a pass older than 24 hours' {
        PassCheck
        $f = (Records)[-1].FullName
        $old = (Get-Date).AddHours(-25).ToString("yyyy-MM-dd HH:mm:ss")
        (Get-Content $f -Raw) -replace '"checked":\s*"[^"]*"', """checked"": ""$old""" | Set-Content $f
        $null = Run @{ Rerun = $true; CheckOnly = $true }
        (VmLog)[1] | Should Be 'test ai-fix,toast'
    }
    It 'releases the commit it tested when main moved during the tests' {
        $env:HS_FAKE_MOVE = "1"
        $head = git -C $global:hsRepo rev-parse HEAD
        Run | Should Be 0
        $now = git -C $global:hsRepo rev-parse origin/main
        $now | Should Not Be $head
        $script:output | Should Match "main is now ahead at $now\."
        $global:hsDispatched | Should Be "workflow run release.yml --ref main -f commit=$head"
        $global:hsStatuses[-1] | Should Match "^$head -f state=success"
        $record = Get-Content (Records)[-1].FullName -Raw | ConvertFrom-Json
        $record.commit | Should Be $head
        (@($record.passedTests) -join ',') | Should Be 'toast,ai-fix'
    }
    It 'releases nothing when a workflow changed on main during the tests, or the commit is gone from main' {
        foreach ($case in @{ how = "workflow"; say = 'with a changed workflow' }, @{ how = "replace"; say = 'is no longer on main' }) {
            $env:HS_FAKE_MOVE = $case.how
            Run @{ } | Should Be 1
            $script:output | Should Match $case.say
            $global:hsDispatched | Should BeNullOrEmpty
            LastStatus | Should Match '^error'
            $env:HS_FAKE_MOVE = ""
            git -C $global:hsRepo fetch -q origin; git -C $global:hsRepo reset -q --hard origin/main
        }
    }
    It 'does not count the passes of the older commit for the newer one' {
        $env:HS_FAKE_MOVE = "1"
        $null = Run @{ CheckOnly = $true }
        $env:HS_FAKE_MOVE = ""; Remove-Item $env:HS_FAKE_LOG
        git -C $global:hsRepo pull -q origin main
        Run @{ Rerun = $true } | Should Be 1
        $script:output | Should Match 'needs an earlier check'
        VmLog | Should BeNullOrEmpty
        Run @{ Status = $true } | Should Be 0
        $script:output | Should Match 'has not been checked'
    }
    It 'gives a failed test its rerun although main moved, and releases the commit it tested' {
        $env:HS_FAKE_MOVE = "1"; $env:HS_FAKE_TEST = 1; $env:HS_FAKE_ROWS = $fail
        $head = git -C $global:hsRepo rev-parse HEAD
        Run | Should Be 2
        Run | Should Be 1
        $script:output | Should Match 'is not origin/main'
        $env:HS_FAKE_MOVE = ""; $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $toastOk
        Run @{ Rerun = $true } | Should Be 0
        $global:hsDispatched | Should Be "workflow run release.yml --ref main -f commit=$head"
    }
    It 'records no pass when HEAD moved during the tests' {
        $env:HS_FAKE_COMMIT = "1"
        Run @{ CheckOnly = $true } | Should Be 1
        $script:output | Should Match 'HEAD moved from .* so no pass was saved'
        (Get-Content (Records)[-1].FullName -Raw | ConvertFrom-Json).passed | Should Be $false
    }
    It 'stops on release notes that break the copy rules, before any test' {
        Set-Content "$global:hsRepo\changes\a.md" "- Turn AI on or off from the tab."
        Set-Content "$global:hsRepo\changes\b.md" "- Turn AI on or off from the pane."
        git -C $global:hsRepo add -A; git -C $global:hsRepo commit -q -m notes; git -C $global:hsRepo push -q origin main
        Run | Should Be 1
        $script:output | Should Match 'Release note changes/b\.md: same opening as a\.md'
        VmLog | Should BeNullOrEmpty
        Run @{ Status = $true } | Should Be 1
        $script:output | Should Match 'BLOCKED: Release note changes/b\.md'
    }
    It 'records no pass when the checkout changed during the tests' {
        $env:HS_FAKE_DIRTY = "1"
        Run @{ CheckOnly = $true } | Should Be 1
        $script:output | Should Match 'uncommitted or untracked files\. The checkout changed during the check, so no pass was saved'
        Remove-Item "$global:hsRepo\dirty.txt", $env:HS_FAKE_LOG
        $env:HS_FAKE_DIRTY = ""
        $null = Run @{ Rerun = $true; CheckOnly = $true }
        (VmLog)[1] | Should Be 'test ai-fix,toast'
    }
    It 'blocks on CI that is running, missing or unreadable' {
        foreach ($case in @{ state = "in_progress"; say = "CI is still running" }, @{ state = "none"; say = "CI has not run" }, @{ state = "unreadable"; say = "Couldn't read CI" }) {
            $global:hsCiState = $case.state
            Run | Should Be 1
            $script:output | Should Match $case.say
        }
        VmLog | Should BeNullOrEmpty
    }
    It 'ignores a lock left by a process that is gone, though its PID is in use again' {
        New-Item -ItemType Directory -Force $script:locks | Out-Null
        Set-Content "$script:locks\HSFACTORY.lock" "$PID $((Get-Process -Id $PID).StartTime.ToUniversalTime().Ticks - [TimeSpan]::TicksPerDay)"
        Run @{ Status = $true } | Should Be 0
    }
    It 'refuses -Rerun on a commit that was never checked' {
        Run @{ Rerun = $true } | Should Be 1
        $script:output | Should Match 'needs an earlier check'
        VmLog | Should BeNullOrEmpty
    }
    It 'runs the test that failed last time first, even on a new commit' {
        $env:HS_FAKE_TEST = 200; $env:HS_FAKE_ROWS = $fail
        Run | Should Be 2
        Set-Content "$global:hsRepo\src\a.cs" "c"
        git -C $global:hsRepo commit -q -am "Fix"; git -C $global:hsRepo push -q origin main
        Remove-Item $env:HS_FAKE_LOG
        $env:HS_FAKE_TEST = 0; $env:HS_FAKE_ROWS = $pass
        Run | Should Be 0
        (VmLog)[1] | Should Be 'test toast,ai-fix'
        $script:output | Should Not Match 'FLAKY'
    }
    It 'after releasing, lists the advisories and the reports to close, and closes nothing' {
        $reports = Join-Path $TestDrive 'reports.ps1'
        Set-Content $reports 'param([switch]$WhatIf) if ($WhatIf) { "report #3: would close, all of #9 are closed"; "report #4: waiting on #10" } else { "CLOSED SOMETHING" }'
        Run @{ ReportsScript = $reports } | Should Be 0
        $script:output | Should Match 'report #3: would close'
        $script:output | Should Not Match 'report #4|CLOSED SOMETHING'
        $script:output | Should Match 'gh issue close N .*Fixed in House Style 0\.3\.5'
        @($global:hsCalls | Where-Object { $_ -like 'api*' -and $_ -notlike 'api repos/*/statuses/*' -and $_ -match '-X|--method|-f ' }).Count | Should Be 0
    }
    It 'fails on a parameter it does not know, before doing anything' {
        foreach ($typo in '-WhatIf', '-DryRunn', '-Dry-Run', 'extra words') {
            $out = cmd /c "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$global:hsRepo\scripts\release.ps1`" -ResultsRoot `"$script:results`" $typo 2>&1"
            $LASTEXITCODE | Should Not Be 0
            VmLog | Should BeNullOrEmpty
        }
    }
}

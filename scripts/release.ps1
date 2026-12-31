<#
.SYNOPSIS  Release House Style, after proving the commit in real Flare on the test VM. scripts\release\auto.ps1 runs it for
every release. Run it by hand only when the owner asks.
.DESCRIPTION
  release.ps1 [-Version x.y.z] [-DryRun] [-NoAi] [-CheckOnly] [-Rerun]
  release.ps1 -Status

  Refuses unless: the checkout is main, clean and equal to origin/main; the changes/ notes follow the copy rules; CI
  finished and passed on the commit and no release run is going; the VM is healthy (tests\e2e\vm.ps1 status); every live test ran and passed, on the plugin build
  made from this commit (vm.ps1 test). The AI tests ask the live model, except those marked Replay-only, which are
  listed with the reason. A release also needs no hold (scripts\release\releases.mjs).
  Then it starts release.yml for this commit and watches it. It never prompts. Before the tests it prints what will ship.
  The result goes on the commit as its "live-tests" status on GitHub, and release.yml releases no commit without a pass.

  Tests that failed in the last check run first, then tests changed since the last release, then the rest. A failed test
  does not stop the others. A VM or install failure does.

  A test gets one rerun per commit. A second failure blocks the release until there is a new commit. A Flare that didn't
  start blocks it after three checks. A test that failed
  and then passed on the same commit is reported as flaky, with both screenshots and the command to file it.

  -Status     only prints what is waiting to be released and what blocks it. No VM. Exit 1 when something blocks.
  -CheckOnly  everything except starting release.yml.
  -Rerun      runs only the tests that have no recent pass on this commit, which main may have left behind. A pass counts when it is under 24 hours old
              and has the same commit, plugin build, Flare version and AI setting. When every test has one, none is run.
  -DryRun     passed to release.yml: a draft release that is deleted again, nothing published.
  -NoAi       leaves the ai-* tests out. The output and release-check.json say so. Only with -CheckOnly or -DryRun.

  Each run leaves release-check.json (the commit checked and the outcome) with the test results.
  When main moves during the tests, the commit that was tested is still the one released, unless a workflow file changed
  on main since. When the checkout itself changes during the tests, no pass is saved.
  Exit codes: 0 released (or the check passed); 1 refused, or something failed; 2 live tests failed and get one rerun.
#>
# A mistyped switch (-WhatIf, -DryRunn) must fail, not fall into $args and start a real release.
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Position = 0)][string]$Version,
    [switch]$DryRun,
    [switch]$NoAi,
    [switch]$CheckOnly,
    [switch]$Rerun,
    [switch]$Status,
    [string]$ResultsRoot = "E:\HouseStyle\e2e\vm\release",   # the tests point these three elsewhere
    [string]$LockDir = "G:\HouseStyle\vm\locks",
    [string]$ReportsScript
)
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot
. (Join-Path $repo "tests\e2e\vm\ReuseGate.ps1")
$vm = Join-Path $repo "tests\e2e\vm.ps1"
$slug = "abmorrill4/house-style"
if (-not $ReportsScript) { $ReportsScript = Join-Path (Split-Path $repo) "house-style-factory\scripts\reports.ps1" }

$commit = $null
function Stop-Release([string]$Why, [string]$State = "error", [int]$Code = 1) {
    $null = Set-LiveStatus $State $Why
    Write-Host "release: STOPPED, nothing was released. $Why"
    exit $Code
}

# The live tests' result on the commit: success, failure (it needs a new commit) or error (it can be tried again).
# release.yml reads it, and releases.mjs takes from it why a release waits. It is public, so it gets no paths.
function Set-LiveStatus([string]$State, [string]$Text) {
    if (-not $commit -or $Status) { return $false }
    $ErrorActionPreference = "Continue"
    $line = ("$Text" -split "`r?`n")[0] -replace '\s*(Results: )?[A-Za-z]:\\.*$', '' -replace '"', "'"
    if ($line.Length -gt 140) { $line = $line.Substring(0, 137) + "..." }
    foreach ($i in 1..3) {
        $null = gh api "repos/$slug/statuses/$commit" -f "state=$State" -f "context=live-tests" -f "description=$line"
        if (-not $LASTEXITCODE) { return $true }
        Start-Sleep $i
    }
    Write-Host "release: couldn't set the live-tests status of $commit on GitHub."
    $false
}

# Native commands write progress to stderr, which Windows PowerShell 5.1 can turn into a terminating error.
function Invoke-Git {
    $ErrorActionPreference = "Continue"
    $out = git -C $repo @args
    if ($LASTEXITCODE) { Stop-Release "git $args failed." }
    $out
}

# A gh call for its JSON, from inside the repo: the parsed items, or $null when gh failed.
function Read-Gh {
    $ErrorActionPreference = "Continue"
    Push-Location $repo
    try {
        $json = gh @args | Out-String
        if ($LASTEXITCODE) { return $null }
        $parsed = ConvertFrom-Json $json
        , @($parsed | ForEach-Object { $_ })
    }
    finally { Pop-Location }
}

# What is wrong with the files here, or nothing. With $Commit, HEAD also has to still be that commit. No network.
function Get-TreeFault([string]$Commit) {
    $branch = "$(Invoke-Git rev-parse --abbrev-ref HEAD)"
    if ($branch -ne "main") { return "The checkout is on '$branch', not main." }
    if (@(Invoke-Git status --porcelain).Count) { return "The checkout has uncommitted or untracked files." }
    $head = "$(Invoke-Git rev-parse HEAD)"
    if ($Commit -and $head -ne $Commit) { return "HEAD moved from $Commit to $head." }
}

# What is wrong with this checkout, or nothing. $Commit is the commit that was tested, when tests have run: main may be
# ahead of it.
function Get-CheckoutFault([string]$Commit) {
    $fault = Get-TreeFault $Commit
    if ($fault) { return $fault }
    $null = Invoke-Git fetch --quiet --tags origin main
    $head = "$(Invoke-Git rev-parse HEAD)"
    $remote = "$(Invoke-Git rev-parse origin/main)"
    if ($head -eq $remote) { return }
    if (-not $Commit) { return "HEAD ($head) is not origin/main ($remote). Pull or push first." }
    if (@(Invoke-Git rev-list --first-parent origin/main) -notcontains $Commit) { return "$Commit is no longer on main." }
    # GitHub refuses release.yml a tag on a commit whose workflow files differ from main's.
    if (@(Invoke-Git diff --name-only $Commit $remote '--' .github/workflows).Count) { return "main moved to $remote during the check, with a changed workflow. Pull, then run the check again." }
}

# What breaks the copy rules in the notes that would ship from $Commit. CI runs the same check, but this one names the
# note, and before the live tests.
function Get-NoteProblems([string]$Commit) {
    & (Join-Path $PSScriptRoot "release\Build-WhatsNew.ps1") -Version $next -Check -Repo $repo -Head $Commit |
        ForEach-Object { "Release note changes/$_" }
}

# Whether docs work is paused: the one DOCS_CHECKS setting of .github\workflows\build.yml, which the pull request checks
# follow too. Anything but a clear "warn" blocks, a missing file or line included.
function Test-DocsPaused {
    $yml = Join-Path $repo ".github\workflows\build.yml"
    if (-not (Test-Path -LiteralPath $yml)) { return $false }
    $set = @(Get-Content -LiteralPath $yml | ForEach-Object { if ($_ -match '^\s*DOCS_CHECKS:\s*[''"]?([A-Za-z]+)[''"]?\s*(#.*)?$') { $Matches[1] } })
    $set.Count -eq 1 -and $set[0] -ceq "warn"
}

# Every screenshot and clip that is out of date, the frame-only ones a pull request may leave too. While docs work is
# paused they are listed as a warning and nothing is returned. A check that can't run blocks either way.
function Get-StaleMedia {
    $ErrorActionPreference = "Continue"
    $global:LASTEXITCODE = 1   # no node is a blocker, not a pass
    $said = @(node (Join-Path $repo "tests\e2e\media\media.mjs") stale --strict 2>&1 | ForEach-Object { "$_" })
    if (-not $global:LASTEXITCODE) { return }
    $items = @($said | Where-Object { $_ -match 'Retake ' } | ForEach-Object { $_ -replace '^.*?Retake ', '' })
    if ($items.Count -and (Test-DocsPaused)) {
        Write-Host "release: WARNING: docs media is stale, not blocking while DOCS_CHECKS is warn: $($items -join ' ')"
        return
    }
    if (-not $items.Count) { $items = $said }
    "Docs media is stale (vm.ps1 docs-update on main): $($items -join ' ')"
}

# Reasons GitHub gives not to release $Commit.
function Get-GitHubBlockers([string]$Commit) {
    $ci = Read-Gh run list --workflow build.yml --branch main --commit $Commit --limit 1 --json "status,conclusion,url"
    if ($null -eq $ci) { "Couldn't read CI for this commit (gh run list failed)." }
    elseif (-not $ci.Count) { "CI has not run on this commit yet." }
    elseif ($ci[0].status -ne "completed") { "CI is still running on this commit: $($ci[0].url)" }
    elseif ($ci[0].conclusion -ne "success") { "CI $($ci[0].conclusion) on this commit: $($ci[0].url)" }
    $runs = Read-Gh run list --workflow release.yml --limit 5 --json "status,url"
    if ($null -eq $runs) { "Couldn't read the release runs (gh run list failed)." }
    foreach ($r in @($runs)) { if ($r -and $r.status -and $r.status -ne "completed") { "A release run is already going: $($r.url)" } }
}

# Whether somebody holds releases, or a version was withdrawn after $commit was merged. Not being able to tell counts as
# a hold. Only the numbers are shown, because anyone can write an issue's title.
function Get-Hold {
    $holds = Read-Gh api "repos/$slug/issues?state=all&labels=hold-releases&per_page=100"
    if ($null -eq $holds) { return "Couldn't read whether releases are on hold." }
    $merged = [DateTimeOffset]::FromUnixTimeSeconds([long]"$(Invoke-Git show -s --format=%ct $commit)")
    foreach ($h in $holds) {
        if (-not $h) { continue }
        if ($h.state -eq "open") { "Releases are on hold (#$($h.number))." }
        elseif ($h.title -like "* is withdrawn" -and [DateTimeOffset]$h.created_at -gt $merged) { "This commit is older than the withdrawal in #$($h.number), so it has the same fault." }
    }
}

# The advisories not yet published, or $null when they couldn't be read.
function Get-DraftAdvisories {
    $all = Read-Gh api "repos/$slug/security-advisories?per_page=100"
    if ($null -eq $all) { return $null }
    , @($all | Where-Object { $_.state -eq "draft" -or $_.state -eq "triage" })
}

function Format-Advisory($a) { "  $($a.ghsa_id) ($($a.severity)) $($a.summary)  https://github.com/$slug/security/advisories/$($a.ghsa_id)" }

# What would ship from $Commit: the version, the notes writers would see, and the advisories to publish with it.
function Show-Summary([string]$Commit) {
    Show-Flaky
    $merged = @(Invoke-Git log --first-parent "--format=%h" "$tag..$Commit").Count
    Write-Host "release: $next from $Commit. $merged commits on main since $tag."
    if (-not $merged) { return }
    Write-Host "release: notes writers would see:"
    foreach ($line in (& (Join-Path $PSScriptRoot "release\Build-WhatsNew.ps1") -Version $next -NotesOnly -Repo $repo -Head $Commit) -split "`n") {
        if ($line -match '^## Install or update') { break }
        if ($line.Trim()) { Write-Host "  $line" }
    }
    $shipping = @(Invoke-Git diff --name-only $tag $Commit '--' src styleguide | Where-Object { $_ -notlike "*.md" })
    $notes = @(Invoke-Git diff --name-only --diff-filter=A $tag $Commit '--' changes | Where-Object { $_ -like "changes/*.md" -and $_ -ne "changes/README.md" })
    if ($shipping.Count -and -not $notes.Count -and -not (Test-Path (Join-Path $repo "docs\release-notes\$next.md"))) {
        Write-Host "release: WARNING: $($shipping.Count) files under src/ or styleguide/ changed since $tag, but there are no changes/ notes."
    }
    $drafts = Get-DraftAdvisories
    if ($null -eq $drafts) { Write-Host "release: couldn't read the security advisories." }
    elseif ($drafts.Count) {
        Write-Host "release: $($drafts.Count) draft security advisories. Publish the ones this release fixes, after it:"
        foreach ($a in $drafts) { Write-Host (Format-Advisory $a) }
    }
}

# Earlier release checks, oldest first (the folder names are times), each with its folder and test rows. The rows come
# from the results.json the run wrote test by test, so a run that was killed still counts.
function Read-Checks {
    foreach ($f in @(Get-ChildItem $ResultsRoot -Recurse -Filter release-check.json -ErrorAction SilentlyContinue | Sort-Object FullName)) {
        try { $c = Get-Content $f.FullName -Raw | ConvertFrom-Json } catch { Write-Host "release: can't read $($f.FullName), ignoring it."; continue }
        $rows = @()
        $results = Join-Path $f.DirectoryName "results.json"
        if (Test-Path $results) {
            try { $parsed = Get-Content $results -Raw | ConvertFrom-Json; $rows = @($parsed | ForEach-Object { $_ } | Where-Object { $_ }) }
            catch { Write-Host "release: can't read $results." }
        }
        $c | Add-Member folder $f.DirectoryName -Force
        $c | Add-Member rows $rows -Force -PassThru
    }
}

function Get-Shot([string]$Folder, [string]$Test, [string]$Suffix) {
    $png = Join-Path $Folder "$Test\$Test$Suffix.png"
    if (Test-Path $png) { $png } else { Join-Path $Folder $Test }
}

# For each test that has failed on this commit: how many tries failed, their screenshots, and where it passed after.
# A retry inside a run (row.firstTry) is a try like any other. Only a failure of the test itself counts toward blocking
# it (counted). A Flare that didn't start, or a run that left no result, is mostly the VM's fault, so it takes three
# checks (lost). A change that keeps Flare from starting looks the same, and must not take the VM for ever.
function Get-History($Checks) {
    $h = @{}
    foreach ($c in $Checks) {
        foreach ($r in $c.rows) {
            if ($r.kind -eq "not-run" -or -not $r.test) { continue }
            $retried = [bool]$r.firstTry
            $shots = @()
            if ($retried) { $shots += Get-Shot $c.folder $r.test "" }
            if ($r.passed -ne $true) { $shots += Get-Shot $c.folder $r.test $(if ($retried) { "-retry" } else { "" }) }
            if (-not $h[$r.test]) { $h[$r.test] = [pscustomobject]@{ fails = 0; counted = 0; lost = 0; failed = @(); passed = $null } }
            if ($r.passed -ne $true) { if ("vm", "no-result" -contains $r.kind) { $h[$r.test].lost++ } else { $h[$r.test].counted++ } }
            if ($retried -and "vm", "no-result" -notcontains $r.firstTry.kind) { $h[$r.test].counted++ }
            $h[$r.test].fails += $shots.Count
            $h[$r.test].failed += $shots
            if ($r.passed -eq $true -and $h[$r.test].fails) { $h[$r.test].passed = Get-Shot $c.folder $r.test $(if ($retried) { "-retry" } else { "" }) }
        }
    }
    $h
}

function Test-Blocked($One) { $One.counted -ge 2 -or $One.lost -ge 3 }
function Get-Blocked($History) { @($History.Keys | Where-Object { Test-Blocked $History[$_] } | Sort-Object) }
function Format-Blocked([string]$Test, $One) {
    if ($One.counted -ge 2) { "$Test failed twice on this commit, so it is not run again until there is a new commit." }
    else { "Flare didn't start for $Test in $($One.lost) checks of this commit, so it is not run again until there is a new commit. Look at the VM first." }
}

function Write-IssueCommand([string]$Test) {
    Write-Host "           gh issue create -R $slug --title `"Flaky or failing live test: $Test`" --label bug --label area:e2e --label from:owner --body `"$Test failed on commit $($commit.Substring(0, 7)) during a release check.`""
}

# The tests of this commit that passed only after failing, and those that are blocked.
function Show-Flaky {
    $history = Get-History @(Read-Checks | Where-Object { $_.commit -eq $commit })
    foreach ($t in @($history.Keys | Sort-Object)) {
        $x = $history[$t]
        if (-not (Test-Blocked $x) -and -not $x.passed) { continue }
        Write-Host "release: $(if (Test-Blocked $x) { "BLOCKED TEST: $t failed $($x.counted + $x.lost) times" } else { "FLAKY: $t passed only on its rerun" })"
        foreach ($s in $x.failed) { Write-Host "           failed: $s" }
        if ($x.passed) { Write-Host "           passed: $($x.passed)" }
        Write-IssueCommand $t
    }
}

# The plugin build the VM gets from a clean checkout of $commit (vm.ps1 builds it into the DLL).
function Get-Build { "$(Invoke-Git rev-parse --short HEAD)" }
# A pass counts only when it was run on that build: on a first run for each row, on a rerun for the earlier record.
function Test-SameBuild([string]$Ran, [string]$Build) { $Ran -eq $Build }

if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+$') { Stop-Release "-Version must be x.y.z." }
if ($NoAi -and -not ($CheckOnly -or $DryRun -or $Status)) { Stop-Release "A release needs every live test. Use -NoAi with -CheckOnly or -DryRun." }
if ($Status) { $null = Invoke-Git fetch --quiet --tags origin main }
else { $fault = Get-CheckoutFault $(if ($Rerun) { "$(Invoke-Git rev-parse HEAD)" }); if ($fault) { Stop-Release $fault } }
$commit = "$(Invoke-Git rev-parse $(if ($Status) { 'origin/main' } else { 'HEAD' }))"

$tag = @(Invoke-Git tag -l "v*" --sort=-v:refname | Where-Object { $_ -match '^v\d+\.\d+\.\d+$' })[0]
if (-not $tag) { Stop-Release "No v* tag to compare with." }
$next = $Version
if (-not $next) { $p = $tag.Substring(1).Split('.'); $next = "$($p[0]).$($p[1]).$([int]$p[2] + 1)" }

Show-Summary $commit
$checks = @(Read-Checks)
$mine = @($checks | Where-Object { $_.commit -eq $commit })

if ($Status) {
    $blockers = @(Get-CheckoutFault) + @(Get-NoteProblems $commit) + @(Get-StaleMedia) + @(Get-GitHubBlockers $commit) + @(Get-Hold)
    $module = Import-Module (Join-Path $repo "tests\e2e\vm\Vm.psm1") -DisableNameChecking -PassThru
    $lock = Get-VmLock "HSFACTORY" $LockDir   # knows a reused PID by the process start time in the lock
    Remove-Module $module   # left loaded, it would shadow another checkout's copy in the caller's session
    if ($lock -and $lock.Alive) { $blockers += "The test VM is in use." }
    $h = Get-History $mine
    $blockers += @(Get-Blocked $h | ForEach-Object { Format-Blocked $_ $h[$_] })
    if ($mine.Count) {
        $last = $mine[-1]
        Write-Host "release: last check of this commit, $($last.checked): $(if ($last.passed) { 'passed' } else { "failed $(@($last.failed) -join ', ')" })"
    }
    else { Write-Host "release: this commit has not been checked in Flare." }
    $both = Get-ReuseStatus (Join-Path $ResultsRoot "reuse-compare.json")
    if ($both) { Write-Host "release: $both" }
    $blockers = @($blockers | Where-Object { $_ })
    if (-not $blockers.Count) { Write-Host "release: nothing blocks it."; exit 0 }
    foreach ($b in $blockers) { Write-Host "release: BLOCKED: $b" }
    exit 1
}

$problems = @(Get-NoteProblems $commit)
if ($problems.Count) { Stop-Release ($problems -join [Environment]::NewLine) }
$hold = @(if (-not ($CheckOnly -or $DryRun)) { Get-Hold })
foreach ($b in @(Get-StaleMedia) + @(Get-GitHubBlockers $commit) + $hold) { Stop-Release $b }
$history = Get-History $mine
$blocked = @(Get-Blocked $history)
if ($blocked.Count) { Stop-Release (($blocked | ForEach-Object { Format-Blocked $_ $history[$_] }) -join " ") "failure" }
if ($Rerun -and -not $mine.Count) { Stop-Release "-Rerun needs an earlier check of commit $commit. Run it without -Rerun." }

# ---- the VM
function Invoke-Vm {
    $ErrorActionPreference = "Continue"
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File $vm @args
}

# Reading the status changes nothing on the VM. It gives the Flare version a pass has to match.
$state = $null
foreach ($try in 1, 2) {
    $said = Invoke-Vm status -Json | Out-String
    $code = $LASTEXITCODE
    $state = try { $said | ConvertFrom-Json | ForEach-Object { $_ } | Select-Object -First 1 } catch { $null }
    # What a run left when the PC restarted under it is no fault: vm.ps1 names those that its own stop clears, and stop
    # leaves a VM that somebody holds alone.
    $left = @($state.faults | Where-Object { $_ })
    if ($try -eq 2 -or -not $code -or -not $left.Count -or @($left | Where-Object { $_ -notmatch '\(vm\.ps1 stop\)$' }).Count) { break }
    Write-Host "release: cleaning up after an earlier run: $($left -join '; ')"
    Invoke-Vm stop | ForEach-Object { Write-Host $_ }
}
if ($code -or -not $state) {
    foreach ($f in @($state.faults)) { if ($f) { Write-Host "release: $f" } }
    if (-not $state) { Write-Host $said }
    Stop-Release "The test VM is not healthy (vm.ps1 status, exit $code). Fix the faults above first."
}
$flare = "$($state.flareVersion)"
if (-not $flare) { Stop-Release "vm.ps1 status gave no Flare version." }

# ---- which tests, in what order
$expected = @(Get-ChildItem (Join-Path $repo "tests\e2e\tests") -Filter *.ps1 | ForEach-Object BaseName)
if ($NoAi) { $expected = @($expected | Where-Object { $_ -notlike "ai-*" }) }
$build = Get-Build
$ai = -not $NoAi

# -Rerun keeps a pass only when everything it was proved with is the same, and it is under a day old.
$carried = @{}
if ($Rerun) {
    foreach ($c in $mine) {
        $at = [datetime]::MinValue
        $null = [datetime]::TryParseExact("$($c.checked)", "yyyy-MM-dd HH:mm:ss", [Globalization.CultureInfo]::InvariantCulture, "None", [ref]$at)
        if ((Test-SameBuild $c.build $build) -and $c.flare -eq $flare -and $c.ai -eq $ai -and ((Get-Date) - $at).TotalHours -lt 24) {
            foreach ($t in @($c.passedTests)) { if ($t) { $carried[$t] = $true } }
        }
        foreach ($r in $c.rows) { if ($r.passed -ne $true -and $r.kind -ne "not-run") { $carried.Remove("$($r.test)") } }
    }
}

$lastFailed = @(if ($checks.Count) { $checks[-1].rows | Where-Object { $_.passed -ne $true -and $_.kind -ne "not-run" } | ForEach-Object { $_.test } })
$changed = @(Invoke-Git diff --name-only $tag $commit '--' tests/e2e/tests | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) })
$order = @(@($lastFailed) + @($changed) + @($expected) | Where-Object { $_ -and $expected -contains $_ -and -not $carried[$_] } | Select-Object -Unique)

# ---- the live tests
# Until one kept Flare has matched a Flare per test on three full checks, the per-test run decides and the kept one is
# run beside it to compare. After that the kept one decides (the health check runs the other weekly).
$comparisons = Join-Path $ResultsRoot "reuse-compare.json"
$promoted = Test-ReusePromoted $comparisons
$mode = @(if (-not $promoted) { "-FreshEach" })
$out = Join-Path $ResultsRoot (Get-Date -Format "yyyyMMdd-HHmmss-fff")
New-Item -ItemType Directory -Force $out | Out-Null
$record = [ordered]@{ commit = $commit; checked = (Get-Date -Format "yyyy-MM-dd HH:mm:ss"); build = $null; flare = $flare; ai = $ai; passed = $false; passedTests = @() }
function Save-Record { ConvertTo-Json -InputObject $record -Depth 4 | Set-Content (Join-Path $out "release-check.json") -Encoding UTF8 }
Save-Record   # before the tests, so that a killed run's failures are counted

$code = 0
$rows = @()
if ($order.Count) {
    if ($NoAi) { Write-Host "release: -NoAi, the ai-* tests are NOT being run." }
    if ($Rerun -and $carried.Count) { Write-Host "release: -Rerun, $($order.Count) tests to run. $($carried.Count) have a recent pass on this commit." }
    elseif ($Rerun) { Write-Host "release: -Rerun, no pass under 24 hours old with this build, Flare and AI setting. Every test runs." }
    Invoke-Vm test -Test ($order -join ",") -Out $out -Live @mode | ForEach-Object { Write-Host $_ }
    $code = $LASTEXITCODE
    $results = Join-Path $out "results.json"
    if (Test-Path $results) {
        try { $parsed = Get-Content $results -Raw | ConvertFrom-Json; $rows = @($parsed | ForEach-Object { $_ } | Where-Object { $_ }) }
        catch { Write-Host "release: results.json can't be read: $($_.Exception.Message)" }
    }
}
else { Write-Host "release: -Rerun, every test passed on this commit in the last 24 hours with the same build, Flare and AI setting. No test is run. The VM was only asked for its status." }

# The comparison run. It decides nothing here, and nothing that goes wrong in it loses the deciding run's passes. Only a
# comparison over every test, the ai-* ones included, is kept.
if (-not $promoted -and $rows.Count) {
    try {
        Write-Host "release: running the tests again with one Flare kept across them, to compare."
        $kept = Join-Path $out "reuse"
        Invoke-Vm test -Test ($order -join ",") -Out $kept -Live | ForEach-Object { Write-Host $_ }
        $reuseRows = @(Get-Content (Join-Path $kept "results.json") -Raw | ConvertFrom-Json | ForEach-Object { $_ } | Where-Object { $_ })
        $compared = Compare-ReuseRows $rows $reuseRows $expected
        foreach ($row in $rows) {
            $other = @($reuseRows | Where-Object { $_.test -eq $row.test })[0]
            if ($other) { $row | Add-Member reuseSeconds $other.seconds -Force; $row | Add-Member reusePassed $other.passed -Force }
        }
        ConvertTo-Json -InputObject @($rows) -Depth 5 | Set-Content $results -Encoding UTF8
        $counts = -not $NoAi -and $order.Count -eq $expected.Count -and $compared.Verdict
        if ($counts) { Add-ReuseComparison $comparisons $commit $compared.Differences }
        if ($compared.Differences.Count) { Write-Host "release: the kept-Flare run differs on: $($compared.Differences -join ', ') ($kept)" }
        elseif ($counts) { Write-Host "release: the kept-Flare run matches, test by test." }
        else { Write-Host "release: the two runs don't count as a match (part of the tests, -NoAi, or a test that failed or did not run)." }
    }
    catch { Write-Host "release: the kept-Flare comparison failed: $($_.Exception.Message)" }
}

$recorded = @($rows | Where-Object { $_.PSObject.Properties["recorded"] -and $_.recorded })
if ($recorded.Count) {
    Write-Host "release: $($recorded.Count) tests ran on saved AI answers, not the live model:"
    foreach ($r in $recorded) { Write-Host "release:   $($r.test): $($r.recorded)" }
}

# Every test in the checkout has to be there by name and passed; the exit code alone doesn't show that one vanished.
$names = @($rows | ForEach-Object { $_.test }) + @($carried.Keys)
$missing = @($expected | Where-Object { $names -notcontains $_ })
$bad = @($rows | Where-Object { $_.passed -ne $true })
$failed = @($bad | Where-Object { $_.kind -ne "not-run" })
$notRun = @($bad | Where-Object { $_.kind -eq "not-run" })
# The plugin version names the build that was installed: 0.1.0+<build>.
$builds = @($rows | Where-Object { $_.passed -eq $true } | ForEach-Object { if ($_.version) { "$($_.version)".Split('+')[-1] } else { "unknown" } } | Sort-Object -Unique)
$otherBuilds = @($builds | Where-Object { -not (Test-SameBuild $_ $build) })
$passed = $code -eq 0 -and $expected.Count -gt 0 -and -not $missing.Count -and -not $bad.Count -and -not $otherBuilds.Count

# Named before the results are saved and origin is fetched, so that a failed fetch doesn't hide them.
if (-not $passed) {
    foreach ($r in $failed) {
        $shot = Get-Shot $out $r.test $(if ($r.firstTry) { "-retry" } else { "" })
        Write-Host "release: $($r.test) ($($r.kind)): $($r.error)"
        Write-Host "           $shot"
    }
    if ($notRun.Count) { Write-Host "release: $($notRun.Count) tests did not run: $(@($notRun | ForEach-Object { $_.test }) -join ', ')" }
    foreach ($m in $missing) { Write-Host "release: $m has no result" }
}

# The results belong to $commit as long as the files here stayed that commit, wherever origin/main has gone since. They
# are saved before the fetch, so neither a moved main nor a failed fetch loses them. -Rerun and -Status read only the
# records of the commit in hand, so an older commit's passes never count for a newer one.
$mainMoved = $false
$fault = Get-TreeFault $commit
if ($fault) { $fault = "$fault The checkout changed during the check, so no pass was saved. Run it again." }
else {
    $record.build = if ($rows.Count) { $builds -join "," } else { $build }
    $record.passed = $passed
    $record.passedTests = @($rows | Where-Object { $_.passed -eq $true } | ForEach-Object { $_.test })
    # A run that only reused passes adds none of its own: it must not make them look newer.
    Save-Record
    $fault = Get-CheckoutFault $commit
    $now = "$(Invoke-Git rev-parse origin/main)"
    $mainMoved = $now -ne $commit
}
$withoutAi = if ($NoAi) { " WITHOUT the ai-* tests" }

if (-not $passed) {
    $history = Get-History @(Read-Checks | Where-Object { $_.commit -eq $commit })
    Show-Flaky
    $twice = @(Get-Blocked $history)
    $why = if ($code -eq 201) { "vm.ps1 refused to run the tests (see above)" }
    elseif ($twice.Count) { "The live tests failed. $(($twice | ForEach-Object { Format-Blocked $_ $history[$_] }) -join ' ')" }
    elseif ($otherBuilds.Count) { "The release needs plugin build $build, but the tests ran build $($otherBuilds -join ', ')" }
    elseif ($failed.Count) { "The live tests failed: $(@($failed | ForEach-Object { $_.test }) -join ', '). Each gets one rerun on this commit: -Rerun" }
    elseif ($code -eq 200 -or $notRun.Count) { "Tests did not run" }
    elseif ($code -eq 0 -and $missing.Count) { "Tests have no result" }
    else { "The live tests failed" }
    # A Flare that didn't start gets no rerun at once: the job's next turn tries again.
    $again = $code -ne 201 -and -not $twice.Count -and -not $fault -and @($failed | Where-Object { "vm", "no-result" -notcontains $_.kind }).Count
    Stop-Release "$why (exit $code). Results: $out$(if ($fault) { " $fault" })" $(if ($twice.Count) { "failure" } else { "error" }) $(if ($again) { 2 } else { 1 })
}
if ($fault) { Stop-Release $fault }
Write-Host "release: the release check passed for commit $commit$withoutAi ($($expected.Count) tests). $out\release-check.json"
if ($mainMoved) { Write-Host "release: main is now ahead at $now. The commit that was tested is the one released." }
Show-Flaky
$marked = -not $NoAi -and (Set-LiveStatus "success" "Every live test passed ($($expected.Count) tests).")
if ($CheckOnly) { Write-Host "release: -CheckOnly, release.yml was not started."; exit 0 }
if (-not $DryRun) {
    if (-not $marked) { Write-Host "release: STOPPED, nothing was released. release.yml needs the live-tests status."; exit 1 }
    # The passes stand, so these two leave the status as it is: the next try with -Rerun starts here.
    foreach ($h in @(Get-Hold)) { Write-Host "release: STOPPED, nothing was released. $h"; exit 1 }
}

# ---- release.yml
Set-Location $repo
$ErrorActionPreference = "Continue"
function Get-Runs {
    $json = gh run list --workflow release.yml --event workflow_dispatch --limit 20 --json "databaseId,url,createdAt,event" | Out-String
    if ($LASTEXITCODE) { return }   # before the dispatch this stops the release; after it, the next poll tries again
    ConvertFrom-Json $json | ForEach-Object { $_ }
}
$before = @(Get-Runs | ForEach-Object { $_.databaseId })
if ($LASTEXITCODE) { Write-Host "release: STOPPED, nothing was released. gh run list failed."; exit 1 }
$inputs = @("-f", "commit=$commit")
if ($Version) { $inputs += "-f", "version=$Version" }
if ($DryRun) { $inputs += "-f", "dry_run=true" }
gh workflow run release.yml --ref main @inputs
if ($LASTEXITCODE) { Write-Host "release: STOPPED, nothing was released. gh workflow run failed."; exit 1 }

# The newest run that wasn't there before. GitHub lists it under main's newest commit, not the one being released.
$run = $null
foreach ($i in 1..60) {
    $run = @(Get-Runs | Where-Object { $before -notcontains $_.databaseId -and $_.event -eq "workflow_dispatch" } | Sort-Object createdAt -Descending)[0]
    if ($run) { break }
    Start-Sleep 2
}
if (-not $run) { Write-Host "release: release.yml was started but its run didn't show up. Check: gh run list --workflow release.yml"; exit 1 }
Write-Host "release: watching $($run.url)"
gh run watch $run.databaseId --exit-status

# The watch also fails on a network or API error, so the run itself says how it ended.
$end = $null
foreach ($i in 1..3) {
    $json = gh run view $run.databaseId --json "status,conclusion" | Out-String
    if (-not $LASTEXITCODE) { $end = ConvertFrom-Json $json; break }
    Start-Sleep 5
}
if (-not $end -or $end.status -ne "completed") {
    Write-Host "release: COULD NOT WATCH the release run. It may still be going, and may release: $($run.url)"
    Write-Host "release: check it with: gh run view $($run.databaseId)"
    exit 1
}
if ($end.conclusion -ne "success") {
    Write-Host "release: the release run FAILED ($($end.conclusion)): $($run.url)"
    Write-Host "release: retry its failed jobs with: gh run rerun $($run.databaseId) --failed"
    exit 1
}
if ($DryRun) { Write-Host "release: dry run passed, nothing was published. $($run.url)"; exit 0 }
$release = gh release view "v$next" --json "tagName,url" | Out-String | ConvertFrom-Json
Write-Host "release: released $($release.tagName) from commit ${commit}: $($release.url)"

# ---- left to do by hand. Listed only: nothing here publishes an advisory or closes a report.
Write-Host "release: left to do:"
$drafts = Get-DraftAdvisories
if ($null -eq $drafts) { Write-Host "  Couldn't read the security advisories. Check https://github.com/$slug/security/advisories" }
elseif ($drafts.Count) {
    Write-Host "  Publish the advisories this release fixes:"
    foreach ($a in $drafts) { Write-Host (Format-Advisory $a) }
}
else { Write-Host "  No draft advisories." }
if (Test-Path $ReportsScript) {
    $said = @(pwsh -NoProfile -File $ReportsScript -WhatIf)
    if ($LASTEXITCODE) { Write-Host "  Couldn't list the tester reports: pwsh $ReportsScript -WhatIf" }
    else {
        $closable = @($said | Where-Object { $_ -match 'would close' })
        if (-not $closable.Count) { Write-Host "  No tester reports to close." }
        else {
            Write-Host "  Close these with: gh issue close N -R $slug-reports --comment `"Fixed in House Style $($release.tagName.TrimStart('v')).`""
            foreach ($line in $closable) { Write-Host "  $line" }
        }
    }
}
else { Write-Host "  List the tester reports to close: pwsh repos\house-style-factory\scripts\reports.ps1 -WhatIf" }
Show-Flaky
exit 0

<#
.SYNOPSIS  Release House Style, after proving the commit in real Flare on the test VM. Run only when the owner asks.
.DESCRIPTION
  release.ps1 [-Version x.y.z] [-DryRun] [-NoAi] [-CheckOnly] [-Rerun]
  release.ps1 -Status

  Stops at the first thing that fails: the checkout is main, clean and equal to origin/main; CI has not failed on the
  commit and no release run is going; the VM is healthy (tests\e2e\vm.ps1 status); every live test ran and passed
  (vm.ps1 test). Then it starts release.yml and watches it. It never prompts. Before the tests it prints what will ship.

  Tests that failed in the last check run first, then tests changed since the last release, then the rest. The run stops
  at the first failure.

  -Status     only prints what is waiting to be released and what blocks it. No VM. Exit 1 when something blocks.
  -CheckOnly  everything except starting release.yml.
  -Rerun      runs only the tests that have not passed on this commit, and keeps the passes of earlier checks of it.
              A test that failed on this commit and passed later is reported as flaky.
  -DryRun     passed to release.yml: a draft release that is deleted again, nothing published.
  -NoAi       leaves the ai-* tests out. The output and release-check.json say so.

  Each run leaves release-check.json (the commit checked and the outcome) with the test results.
  Exit codes: 0 released (or the check passed); 1 refused, or something failed.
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
$vm = Join-Path $repo "tests\e2e\vm.ps1"
$slug = "abmorrill4/house-style"
if (-not $ReportsScript) { $ReportsScript = Join-Path (Split-Path $repo) "house-style-factory\scripts\reports.ps1" }

function Stop-Release([string]$Why) { Write-Host "release: STOPPED, nothing was released. $Why"; exit 1 }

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

# What is wrong with this checkout, or nothing.
function Get-CheckoutFault([string]$Commit) {
    $branch = "$(Invoke-Git rev-parse --abbrev-ref HEAD)"
    if ($branch -ne "main") { return "The checkout is on '$branch', not main." }
    if (@(Invoke-Git status --porcelain).Count) { return "The checkout has uncommitted or untracked files." }
    $null = Invoke-Git fetch --quiet --tags origin main
    $head = "$(Invoke-Git rev-parse HEAD)"
    $remote = "$(Invoke-Git rev-parse origin/main)"
    if ($head -ne $remote) { return "HEAD ($head) is not origin/main ($remote). Pull or push first." }
    if ($Commit -and $head -ne $Commit) { return "main moved from $Commit to $head during the check. Run it again." }
}

# Reasons GitHub gives not to release $Commit.
function Get-GitHubBlockers([string]$Commit) {
    $ci = Read-Gh run list --workflow build.yml --branch main --commit $Commit --limit 1 --json "status,conclusion,url"
    if ($null -eq $ci) { Write-Host "release: couldn't read CI for this commit." }
    elseif ($ci.Count -and $ci[0].status -eq "completed" -and $ci[0].conclusion -ne "success") { "CI $($ci[0].conclusion) on this commit: $($ci[0].url)" }
    $runs = Read-Gh run list --workflow release.yml --limit 5 --json "status,url"
    foreach ($r in @($runs)) { if ($r -and $r.status -and $r.status -ne "completed") { "A release run is already going: $($r.url)" } }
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

# Earlier release checks, oldest first (the folder names are times).
function Read-Checks {
    foreach ($f in @(Get-ChildItem $ResultsRoot -Recurse -Filter release-check.json -ErrorAction SilentlyContinue | Sort-Object FullName)) {
        try { Get-Content $f.FullName -Raw | ConvertFrom-Json } catch { Write-Host "release: can't read $($f.FullName), ignoring it." }
    }
}

if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+$') { Stop-Release "-Version must be x.y.z." }
if ($Status) { $null = Invoke-Git fetch --quiet --tags origin main }
else { $fault = Get-CheckoutFault; if ($fault) { Stop-Release $fault } }
$commit = "$(Invoke-Git rev-parse origin/main)"

$tag = @(Invoke-Git tag -l "v*" --sort=-v:refname | Where-Object { $_ -match '^v\d+\.\d+\.\d+$' })[0]
if (-not $tag) { Stop-Release "No v* tag to compare with." }
$next = $Version
if (-not $next) { $p = $tag.Substring(1).Split('.'); $next = "$($p[0]).$($p[1]).$([int]$p[2] + 1)" }

Show-Summary $commit
$checks = @(Read-Checks)
$mine = @($checks | Where-Object { $_.commit -eq $commit })

if ($Status) {
    $blockers = @(Get-CheckoutFault) + @(Get-GitHubBlockers $commit)
    $lock = Join-Path $LockDir "HSFACTORY.lock"
    if (Test-Path $lock) {
        $owner = @(-split "$(Get-Content $lock -Raw)")[0]
        if ($owner -and (Get-Process -Id $owner -ErrorAction SilentlyContinue)) { $blockers += "The test VM is in use." }
    }
    if ($mine.Count) {
        $last = $mine[-1]
        Write-Host "release: last check of this commit, $($last.checked): $(if ($last.passed) { 'passed' } else { "failed $(@($last.failed) -join ', ')" })"
    }
    else { Write-Host "release: this commit has not been checked in Flare." }
    $blockers = @($blockers | Where-Object { $_ })
    if (-not $blockers.Count) { Write-Host "release: nothing blocks it."; exit 0 }
    foreach ($b in $blockers) { Write-Host "release: BLOCKED: $b" }
    exit 1
}

foreach ($b in @(Get-GitHubBlockers $commit)) { Stop-Release $b }

# ---- which tests, in what order
$expected = @(Get-ChildItem (Join-Path $repo "tests\e2e\tests") -Filter *.ps1 | ForEach-Object BaseName)
if ($NoAi) { $expected = @($expected | Where-Object { $_ -notlike "ai-*" }) }

# On this commit: the tests whose latest result is a pass, and those that have ever failed.
$carried = @{}; $failedBefore = @{}
foreach ($c in $mine) {
    foreach ($t in @($c.passedTests)) { if ($t) { $carried[$t] = $true } }
    foreach ($t in @($c.failed)) { if ($t) { $carried.Remove($t); $failedBefore[$t] = $true } }
    foreach ($t in @($c.flaky)) { if ($t) { $failedBefore[$t] = $true } }
}
if (-not $Rerun) { $carried = @{} }
elseif (-not $mine.Count) { Stop-Release "-Rerun needs an earlier check of commit $commit. Run it without -Rerun." }

$lastFailed = @(if ($checks.Count) { $checks[-1].failed })
$changed = @(Invoke-Git diff --name-only $tag $commit '--' tests/e2e/tests | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) })
$order = @(@($lastFailed) + @($changed) + @($expected) | Where-Object { $_ -and $expected -contains $_ -and -not $carried[$_] } | Select-Object -Unique)

# ---- the VM and the live tests
function Invoke-Vm {
    $ErrorActionPreference = "Continue"
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File $vm @args | ForEach-Object { Write-Host $_ }
}

$out = Join-Path $ResultsRoot (Get-Date -Format "yyyyMMdd-HHmmss-fff")
New-Item -ItemType Directory -Force $out | Out-Null
$code = 0
$rows = @()
if ($order.Count) {
    Invoke-Vm status
    if ($LASTEXITCODE) { Stop-Release "The test VM is not healthy (vm.ps1 status, exit $LASTEXITCODE). Fix the faults above first." }
    if ($NoAi) { Write-Host "release: -NoAi, the ai-* tests are NOT being run." }
    if ($carried.Count) { Write-Host "release: -Rerun, $($order.Count) tests to run. $($carried.Count) already passed on this commit." }
    Invoke-Vm test -Test ($order -join ",") -FailFast -Out $out
    $code = $LASTEXITCODE
    $results = Join-Path $out "results.json"
    if (Test-Path $results) {
        try { $parsed = Get-Content $results -Raw | ConvertFrom-Json; $rows = @($parsed | ForEach-Object { $_ } | Where-Object { $_ }) }
        catch { Write-Host "release: results.json can't be read: $($_.Exception.Message)" }
    }
}
else { Write-Host "release: -Rerun, every test already passed on this commit." }

# Every test in the checkout has to be there by name and passed; the exit code alone doesn't show that one vanished.
$names = @($rows | ForEach-Object { $_.test }) + @($carried.Keys)
$missing = @($expected | Where-Object { $names -notcontains $_ })
$bad = @($rows | Where-Object { $_.passed -ne $true })
$failed = @($bad | Where-Object { "not-run", "no-result", "vm", "preflight" -notcontains $_.kind })
$notRun = @($bad | Where-Object { $failed -notcontains $_ })
$passedTests = @($rows | Where-Object { $_.passed -eq $true } | ForEach-Object { $_.test })
$flaky = @(@($passedTests) + @($carried.Keys) | Where-Object { $failedBefore[$_] } | Sort-Object -Unique)
$passed = $code -eq 0 -and $expected.Count -gt 0 -and -not $missing.Count -and -not $bad.Count
ConvertTo-Json -InputObject ([ordered]@{
        commit = $commit; checked = (Get-Date -Format "yyyy-MM-dd HH:mm:ss"); passed = $passed; exit = $code
        tests = $rows.Count; passedTests = $passedTests; failed = @($failed | ForEach-Object { $_.test })
        notRun = @($notRun | ForEach-Object { $_.test }); missing = $missing; flaky = $flaky; noAi = [bool]$NoAi
    }) | Set-Content (Join-Path $out "release-check.json") -Encoding UTF8

if ($flaky.Count) { Write-Host "release: FLAKY (failed before on this commit, passed later): $($flaky -join ', '). Find out why." }
if (-not $passed) {
    foreach ($r in $failed) {
        $folder = Join-Path $out $r.test
        $shot = Join-Path $folder "$($r.test).png"
        Write-Host "release: $($r.test) ($($r.kind)): $($r.error)"
        Write-Host "           $(if (Test-Path $shot) { $shot } else { $folder })"
    }
    if ($notRun.Count) { Write-Host "release: $($notRun.Count) tests did not run: $(@($notRun | ForEach-Object { $_.test }) -join ', ')" }
    foreach ($m in $missing) { Write-Host "release: $m has no result" }
    $why = if ($code -eq 201) { "vm.ps1 refused to run the tests (see above)" }
    elseif ($failed.Count) { "The live tests failed. Fix it and run again, or use -Rerun if it needs no new commit" }
    elseif ($code -eq 200 -or $notRun.Count) { "Tests did not run" }
    elseif ($code -eq 0 -and $missing.Count) { "Tests have no result" }
    else { "The live tests failed" }
    Stop-Release "$why (exit $code). Results: $out"
}
$fault = Get-CheckoutFault $commit
if ($fault) { Stop-Release $fault }
$withoutAi = if ($NoAi) { " WITHOUT the ai-* tests" }
Write-Host "release: the release check passed for commit $commit$withoutAi ($($expected.Count) tests). $out\release-check.json"
if ($CheckOnly) { Write-Host "release: -CheckOnly, release.yml was not started."; exit 0 }

# ---- release.yml
Set-Location $repo
$ErrorActionPreference = "Continue"
function Get-Runs {
    $json = gh run list --workflow release.yml --event workflow_dispatch --limit 20 --json "databaseId,headSha,url,createdAt,event" | Out-String
    if ($LASTEXITCODE) { return }   # before the dispatch this stops the release; after it, the next poll tries again
    ConvertFrom-Json $json | ForEach-Object { $_ }
}
$before = @(Get-Runs | ForEach-Object { $_.databaseId })
if ($LASTEXITCODE) { Stop-Release "gh run list failed." }
# release.yml refuses to run for any commit but this one, should main move before GitHub picks it up.
$inputs = @("-f", "expected_sha=$commit")
if ($Version) { $inputs += "-f", "version=$Version" }
if ($DryRun) { $inputs += "-f", "dry_run=true" }
gh workflow run release.yml --ref main @inputs
if ($LASTEXITCODE) { Stop-Release "gh workflow run failed." }

# The newest run that wasn't there before, whatever commit it is on: a run that main moved under still has to be found.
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
    if ($run.headSha -ne $commit) {
        Write-Host "release: STOPPED by release.yml's commit check, nothing was released. main moved from $commit to $($run.headSha) after the tests. Run it again. $($run.url)"
        exit 1
    }
    Write-Host "release: the release run FAILED ($($end.conclusion)): $($run.url)"
    Write-Host "release: retry its failed jobs with: gh run rerun $($run.databaseId) --failed"
    exit 1
}
if ($DryRun) { Write-Host "release: dry run passed, nothing was published. $($run.url)"; exit 0 }
$view = @("release", "view")
if ($Version) { $view += "v$Version" }
$release = gh @view --json "tagName,url" | Out-String | ConvertFrom-Json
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
exit 0

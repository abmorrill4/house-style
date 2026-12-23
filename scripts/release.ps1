<#
.SYNOPSIS  Release House Style, after proving the commit in real Flare on the test VMs. Run only when the owner asks.
.DESCRIPTION
  release.ps1 [-Version x.y.z] [-DryRun] [-NoAi] [-CheckOnly]

  Stops at the first thing that fails: the checkout is main, clean and equal to origin/main; the VMs are healthy
  (tests\e2e\vm.ps1 status); every live test ran and passed (vm.ps1 test -All). Then it starts release.yml and watches
  it. It never prompts.

  -CheckOnly  everything except starting release.yml.
  -DryRun     passed to release.yml: a draft release that is deleted again, nothing published.
  -NoAi       leaves the ai-* tests out. The output and release-check.json say so.

  Each run leaves release-check.json (the commit checked and the outcome) with the test results.
  Exit codes: 0 released (or the check passed); 1 refused, or something failed.
#>
param(
    [string]$Version,
    [switch]$DryRun,
    [switch]$NoAi,
    [switch]$CheckOnly,
    [string]$ResultsRoot = "E:\HouseStyle\e2e\vm\release"   # the tests point this elsewhere
)
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot
$vm = Join-Path $repo "tests\e2e\vm.ps1"

function Stop-Release([string]$Why) { Write-Host "release: STOPPED, nothing was released. $Why"; exit 1 }

# Native commands write progress to stderr, which Windows PowerShell 5.1 can turn into a terminating error.
function Invoke-Git {
    $ErrorActionPreference = "Continue"
    $out = git -C $repo @args
    if ($LASTEXITCODE) { Stop-Release "git $args failed." }
    $out
}

function Assert-Checkout([string]$Commit) {
    $branch = "$(Invoke-Git rev-parse --abbrev-ref HEAD)"
    if ($branch -ne "main") { Stop-Release "The checkout is on '$branch', not main." }
    if (@(Invoke-Git status --porcelain).Count) { Stop-Release "The checkout has uncommitted or untracked files." }
    $null = Invoke-Git fetch --quiet --tags origin main
    $head = "$(Invoke-Git rev-parse HEAD)"
    $remote = "$(Invoke-Git rev-parse origin/main)"
    if ($head -ne $remote) { Stop-Release "HEAD ($head) is not origin/main ($remote). Pull or push first." }
    if ($Commit -and $head -ne $Commit) { Stop-Release "main moved from $Commit to $head during the check. Run it again." }
    $head
}

if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+$') { Stop-Release "-Version must be x.y.z." }
$commit = Assert-Checkout

# ---- what would ship
$tag = @(Invoke-Git tag -l "v*" --sort=-v:refname | Where-Object { $_ -match '^v\d+\.\d+\.\d+$' })[0]
if (-not $tag) { Stop-Release "No v* tag to compare with." }
$next = $Version
if (-not $next) { $p = $tag.Substring(1).Split('.'); $next = "$($p[0]).$($p[1]).$([int]$p[2] + 1)" }
Write-Host "release: $next from $commit. Commits since ${tag}:"
Invoke-Git log --first-parent "--format=  %h %s" "$tag..HEAD" | ForEach-Object { Write-Host $_ }
Write-Host "release: notes writers would see:"
& (Join-Path $PSScriptRoot "release\Build-WhatsNew.ps1") -Version $next -NotesOnly -Repo $repo | ForEach-Object { Write-Host $_ }
$shipping = @(Invoke-Git diff --name-only $tag HEAD '--' src styleguide | Where-Object { $_ -notlike "*.md" })
$notes = @(Invoke-Git diff --name-only --diff-filter=A $tag HEAD '--' changes | Where-Object { $_ -like "changes/*.md" -and $_ -ne "changes/README.md" })
if ($shipping.Count -and -not $notes.Count -and -not (Test-Path (Join-Path $repo "docs\release-notes\$next.md"))) {
    Write-Host "release: WARNING: $($shipping.Count) files under src/ or styleguide/ changed since $tag, but there are no changes/ notes."
}

# ---- the VMs and the live tests
function Invoke-Vm {
    $ErrorActionPreference = "Continue"
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File $vm @args | ForEach-Object { Write-Host $_ }
}

Invoke-Vm status
if ($LASTEXITCODE) { Stop-Release "The test VMs are not healthy (vm.ps1 status, exit $LASTEXITCODE). Fix the faults above first." }

$out = Join-Path $ResultsRoot (Get-Date -Format "yyyyMMdd-HHmmss")
New-Item -ItemType Directory -Force $out | Out-Null
$testArgs = @("test", "-All", "-Out", $out)
if ($NoAi) { $testArgs += "-NoAi"; Write-Host "release: -NoAi, the ai-* tests are NOT being run." }
Invoke-Vm @testArgs
$code = $LASTEXITCODE

$results = Join-Path $out "results.json"
$rows = @()
if (Test-Path $results) { $parsed = Get-Content $results -Raw | ConvertFrom-Json; $rows = @($parsed | ForEach-Object { $_ }) }
$bad = @($rows | Where-Object { -not $_.passed })
$passed = $code -eq 0 -and $rows.Count -gt 0 -and -not $bad.Count
ConvertTo-Json -InputObject ([ordered]@{
        commit = $commit; checked = (Get-Date -Format "yyyy-MM-dd HH:mm:ss"); passed = $passed; exit = $code
        tests = $rows.Count; failed = @($bad | ForEach-Object { $_.test }); noAi = [bool]$NoAi
    }) | Set-Content (Join-Path $out "release-check.json") -Encoding UTF8

if (-not $passed) {
    foreach ($r in $bad) { Write-Host "release: $($r.test) ($($r.kind)): $($r.error)"; Write-Host "           $(Join-Path $out $r.test)" }
    $why = switch ($code) { 200 { "Tests did not run" } 201 { "vm.ps1 refused to run the tests (see above)" } default { "The live tests failed" } }
    Stop-Release "$why (exit $code). Results: $out"
}
$null = Assert-Checkout $commit
$withoutAi = if ($NoAi) { " WITHOUT the ai-* tests" }
Write-Host "release: the release check passed for commit $commit$withoutAi ($($rows.Count) tests). $out\release-check.json"
if ($CheckOnly) { Write-Host "release: -CheckOnly, release.yml was not started."; exit 0 }

# ---- release.yml
Set-Location $repo
$ErrorActionPreference = "Continue"
function Get-Runs {
    $json = gh run list --workflow release.yml --event workflow_dispatch --limit 20 --json "databaseId,headSha,url" | Out-String
    if ($LASTEXITCODE) { return }   # before the dispatch this stops the release; after it, the next poll tries again
    ConvertFrom-Json $json | ForEach-Object { $_ }
}
$before = @(Get-Runs | ForEach-Object { $_.databaseId })
if ($LASTEXITCODE) { Stop-Release "gh run list failed." }
$inputs = @()
if ($Version) { $inputs += "-f", "version=$Version" }
if ($DryRun) { $inputs += "-f", "dry_run=true" }
gh workflow run release.yml --ref main @inputs
if ($LASTEXITCODE) { Stop-Release "gh workflow run failed." }

$run = $null
foreach ($i in 1..60) {
    $run = @(Get-Runs | Where-Object { $before -notcontains $_.databaseId -and $_.headSha -eq $commit })[0]
    if ($run) { break }
    Start-Sleep 2
}
if (-not $run) { Write-Host "release: release.yml was started but its run didn't show up. Check: gh run list --workflow release.yml"; exit 1 }
Write-Host "release: watching $($run.url)"
gh run watch $run.databaseId --exit-status
if ($LASTEXITCODE) {
    Write-Host "release: the release run FAILED: $($run.url)"
    Write-Host "release: retry its failed jobs with: gh run rerun $($run.databaseId) --failed"
    exit 1
}
if ($DryRun) { Write-Host "release: dry run passed, nothing was published. $($run.url)"; exit 0 }
$view = @("release", "view")
if ($Version) { $view += "v$Version" }
$release = gh @view --json "tagName,url" | Out-String | ConvertFrom-Json
Write-Host "release: released $($release.tagName) from commit ${commit}: $($release.url)"
exit 0

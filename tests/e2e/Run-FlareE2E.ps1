<#
.SYNOPSIS Runs the end-to-end tests in real Flare and writes results.json; the exit code is the number of failures.
.DESCRIPTION Each test (tests\*.ps1) gets a fresh Flare on a fresh copy of the fixture project, with the
plugin's settings isolated in the run folder. A failure saves Flare's state (JSON) and a screenshot next to results.json.
Closes any running Flare: don't run it while you have unsaved work in Flare.
A watchdog ends a test that runs past -TestMinutes: it saves a screenshot and the open windows' titles, then
kills Flare, which also frees a UI Automation call stuck on an unresponsive window.
-QueueSeconds is how long the job waited before this run (-1 when unknown). Each results.json row also records
installSeconds, flareStartSeconds, resolution, windowState, paneWidth and paneHeight (see README.md).
Flare is maximized at the start of every run.
.EXAMPLE powershell.exe -File tests\e2e\Run-FlareE2E.ps1 -Install
.EXAMPLE powershell.exe -File tests\e2e\Run-FlareE2E.ps1 -Test lint-menu
#>
param(
    [Alias('Scenario')][string[]]$Test,                      # names without .ps1; default all
    [switch]$Install,                         # build Release and install into Flare first
    [switch]$NoAi,                            # skip tests that call the AI (no key, or to save cost)
    [string]$Fixture,                         # default: corpus\DigitalBanking in the repo
    [string]$RepoRoot,                        # the checkout to build and test, when this harness runs from a copy (the factory)
    [string]$OutDir,
    [int]$QueueSeconds = -1,                  # seconds the job waited before this run; -1 means unknown
    [switch]$FreshEach,                       # start Flare for every test, instead of one kept across them
    [switch]$Live,                            # ask the live model where a test has saved answers (a release check)
    [string]$KeptFile,                        # where the kept Flare is noted, when each test is a run of its own (the VM)
    [int]$TestMinutes = 12                # a test still running after this is hung (its own waits add up to ~11)
)
$ErrorActionPreference = "Stop"
if ($PSVersionTable.PSEdition -ne "Desktop") { throw "Run with Windows PowerShell 5.1 (powershell.exe): UI Automation needs .NET Framework." }
Import-Module (Join-Path $PSScriptRoot "FlareE2E.psm1") -Force
. (Join-Path $PSScriptRoot "Runner.ps1")
if (-not $OutDir) { $OutDir = Join-Path (Get-E2ERoot) ("results-" + (Get-Date -Format "yyyyMMdd-HHmmss")) }
$repo = if ($RepoRoot) { Resolve-Path $RepoRoot } else { Resolve-Path (Join-Path $PSScriptRoot "..\..") }
if (-not $Fixture) { $Fixture = Join-Path $repo "corpus\DigitalBanking" }
$Fixture = Resolve-Path $Fixture

$installSeconds = $null
if ($Install) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Get-Process Flare -ErrorAction SilentlyContinue | Stop-Process -Force -PassThru | Wait-Process -Timeout 30
    & (Join-Path $repo "scripts\install-plugin.ps1")
    if ($LASTEXITCODE) { throw "install-plugin.ps1 failed" }
    $installSeconds = [int]$sw.Elapsed.TotalSeconds
}
# The size this 5.1 process sees: it is DPI-unaware, so a scaled desktop reports the scaled size.
$resolution = try { Add-Type -AssemblyName System.Windows.Forms; $b = [System.Windows.Forms.SystemInformation]::VirtualScreen; "$($b.Width)x$($b.Height)" } catch { $null }

$files = Get-ChildItem (Join-Path $repo "tests\e2e\tests") -Filter *.ps1 |
    Where-Object { -not $Test -or $Test -contains $_.BaseName }
if ($NoAi) { $files = $files | Where-Object { $_.BaseName -notlike "ai-*" } }
if (-not @($files).Count) { throw "No tests to run (check -Test names)." }   # an empty run must not look like a pass
$out = $OutDir
New-Item -ItemType Directory -Force $out | Out-Null
$env:HOUSESTYLE_E2E_OUT = $out   # Save-E2EScreenshot puts its screenshots here
# The test VM has a recorded copy of Flare's own settings (vm\guest\flare-state.ps1); no other machine does.
$env:HOUSESTYLE_E2E_BASELINE = if (Test-Path "C:\HouseStyle\flare-baseline") { "C:\HouseStyle\flare-baseline" }
# One Flare across tests. With -KeptFile the caller ends it (vm.ps1 cleans the guest), else this run does.
$env:HOUSESTYLE_E2E_KEPT = if ($FreshEach) { $null } elseif ($KeptFile) { $KeptFile } else { Join-Path (Get-E2ERoot) "kept.json" }
if ($env:HOUSESTYLE_E2E_KEPT -and -not $KeptFile) { Remove-Item -LiteralPath $env:HOUSESTYLE_E2E_KEPT -ErrorAction SilentlyContinue }
$failed = Invoke-E2ERun -Files $files -Fixture $Fixture -repo $repo -out $out -Root (Get-E2ERoot) -PreflightRoot $PSScriptRoot `
    -KeptFile $KeptFile -Live:$Live -FreshEach:$FreshEach -TestMinutes $TestMinutes -installSeconds $installSeconds `
    -QueueSeconds $QueueSeconds -resolution $resolution
exit $failed

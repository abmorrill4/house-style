<#
.SYNOPSIS  The release job on the PC with the test VM. Every 30 minutes it releases House Style when something is due.
.DESCRIPTION
  auto.ps1 -Install     makes a checkout of its own beside this one (house-style-release) and registers the task
  auto.ps1 -Uninstall   removes the task. The checkout stays
  auto.ps1              one turn of the job. Only in its own checkout

  A turn asks releases.mjs whether a release is due (a change writers would notice, no hold, checks passed, four hours
  since the last one). If so it brings the checkout to main's newest commit and runs release.ps1, which runs every live
  test and starts release.yml only if they all pass. A test that failed gets one rerun. release.ps1 decides, never this
  script. The checkout changes only then, so nothing runs here that main's own checks haven't passed. When it is broken,
  -Install brings it up to date.

  Nothing here reports a fault to anyone, and nothing has to: releases.mjs sees on GitHub that a change has waited a day,
  whatever the reason, this job being off included.

  Turning it off: -Uninstall, or `releases.mjs hold` from anywhere, which also stops a release that is being made.
  job.log beside the release checks has a line for each turn. Exit codes: release.ps1's, 0 when nothing was due.
#>
[CmdletBinding(PositionalBinding = $false)]
param([switch]$Install, [switch]$Uninstall, [string]$ResultsRoot = "E:\HouseStyle\e2e\vm\release")   # the tests point it elsewhere
$ErrorActionPreference = "Stop"
$repo = Split-Path (Split-Path $PSScriptRoot)
$task = "HouseStyleRelease"
$own = "housestyle.releasejob"   # git config of the job's checkout. The job resets the files there, so it runs nowhere else

function Invoke-Git([string]$In) {
    $ErrorActionPreference = "Continue"
    $out = git -C $In @args
    if ($LASTEXITCODE) { throw "git $args failed" }
    $out
}

if ($Uninstall) {
    if (Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue) { Unregister-ScheduledTask -TaskName $task -Confirm:$false; Write-Host "auto: removed $task" }
    else { Write-Host "auto: $task is not registered" }
    exit 0
}

if ($Install) {
    if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw "Run -Install from an elevated PowerShell." }
    $clone = Join-Path (Split-Path $repo) "house-style-release"
    if (-not (Test-Path $clone)) {
        $null = Invoke-Git $repo clone --quiet "$(Invoke-Git $repo remote get-url origin)" $clone
        $null = Invoke-Git $clone config $own true
    }
    elseif ((git -C $clone config --local --get $own) -ne "true") { throw "$clone exists and is not the release job's checkout" }
    $null = Invoke-Git $clone fetch --quiet --tags origin main
    $null = Invoke-Git $clone checkout --quiet --force -B main origin/main
    # As the VM's health task: this user, no window, elevated (Hyper-V), and at the next chance after the PC was off.
    $action = New-ScheduledTaskAction -Execute "wscript.exe" -Argument "//B //NoLogo `"$clone\scripts\release\auto.vbs`" `"$clone\scripts\release\auto.ps1`""
    $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(5) -RepetitionInterval (New-TimeSpan -Minutes 30)
    $principal = New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 8)
    $null = Register-ScheduledTask -TaskName $task -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force `
        -Description "House Style: releases main when a change waits and every live test passes (scripts\release\auto.ps1)"
    Write-Host "auto: registered $task, every 30 minutes, first in 5, running $clone"
    exit 0
}

if ((git -C $repo config --local --get $own) -ne "true") { Write-Host "auto: this is not the release job's checkout. Run auto.ps1 -Install."; exit 1 }

New-Item -ItemType Directory -Force $ResultsRoot | Out-Null
$log = Join-Path $ResultsRoot "job.log"
if ((Test-Path $log) -and (Get-Item $log).Length -gt 5MB) { Move-Item $log "$log.old" -Force }
function Log([string]$Text) { Write-Host $Text; Add-Content -LiteralPath $log "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $Text" -Encoding UTF8 }
function Invoke-Release {
    $ErrorActionPreference = "Continue"
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo "scripts\release.ps1") -ResultsRoot $ResultsRoot @args 2>&1 | ForEach-Object { Log "$_" }
    $script:code = $LASTEXITCODE
}

$code = 1
try {
    $said = & { $ErrorActionPreference = "Continue"; node (Join-Path $PSScriptRoot "releases.mjs") status --json | Out-String }
    if ($LASTEXITCODE) { throw "releases.mjs couldn't read GitHub" }
    $state = $said | ConvertFrom-Json
    if (-not $state.due) { Log "auto: $($state.why)"; exit 0 }
    $null = Invoke-Git $repo fetch --quiet --tags origin main
    $commit = "$(Invoke-Git $repo rev-parse origin/main)"
    if ($commit -ne $state.tip) { Log "auto: main moved just now. The next turn takes it."; exit 0 }
    $null = Invoke-Git $repo checkout --quiet --force -B main $commit
    $null = Invoke-Git $repo clean -ffdq

    # A commit that was checked before (a stopped run, a restart of the PC) keeps its passes and its count of failures.
    $before = @(Get-ChildItem $ResultsRoot -Recurse -Filter release-check.json -ErrorAction SilentlyContinue | Select-String -SimpleMatch $commit -List)
    Log "auto: releasing $commit. $($state.why)"
    if ($before.Count) { Invoke-Release -Rerun } else { Invoke-Release }
    if ($code -eq 2) { Log "auto: one rerun for the tests that failed."; Invoke-Release -Rerun }
    Log "auto: release.ps1 ended with $code."
}
catch { Log "auto: could not finish: $($_.Exception.Message)" }
exit $code

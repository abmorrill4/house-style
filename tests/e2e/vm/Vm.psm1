# Host side of tests\e2e\vm.ps1: locks, shipping the tree, running scripts in the guest's desktop session, screenshots.
# Windows PowerShell 5.1. Nothing here runs Hyper-V at import, so the Pester tests load it anywhere.
Set-StrictMode -Version 2
$ErrorActionPreference = "Stop"

$script:VmDir = "G:\HouseStyle\vm"            # credential, config and lock files
$script:LockDir = "$script:VmDir\locks"
$script:OutRoot = "E:\HouseStyle\e2e\vm"      # screenshots and test results
$script:VmName = "HSFACTORY"
$script:Guest = "C:\hsvm"
$script:Repo = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
$script:Verbs = "status", "start", "run", "shot", "ui", "install", "open", "test", "stop", "checkpoint", "reset", "health", "docs-shots", "docs-video", "docs-update", "look"

function Say([string]$Text) { [Console]::Out.WriteLine($Text) }
function Note([string]$Text) { [Console]::Error.WriteLine($Text) }
function Unusable([string]$Text) { throw (New-Object InvalidOperationException $Text) }   # vm.ps1 exits 200

. (Join-Path $PSScriptRoot "..\..\..\scripts\FlareApp.ps1")
. (Join-Path $PSScriptRoot "Lib.ps1")
. (Join-Path $PSScriptRoot "Guest.ps1")
. (Join-Path $PSScriptRoot "Turn.ps1")
. (Join-Path $PSScriptRoot "..\Reuse.ps1")
. (Join-Path $PSScriptRoot "ReuseGate.ps1")
. (Join-Path $PSScriptRoot "Session.ps1")
. (Join-Path $PSScriptRoot "Status.ps1")
. (Join-Path $PSScriptRoot "TestRun.ps1")
. (Join-Path $PSScriptRoot "Health.ps1")
. (Join-Path $PSScriptRoot "Media.ps1")

function Invoke-VmVerb($Cli) {
    if (-not $Cli.VM) { $Cli.VM = $script:VmName }   # the one place -VM is defaulted
    switch ($Cli.Verb) {
        "status" { Invoke-Status $Cli }
        "start" { Invoke-Start $Cli }
        "run" { Invoke-Run $Cli }
        "shot" { Invoke-Shot $Cli }
        "ui" { Invoke-Ui $Cli }
        "look" { Invoke-Look $Cli }
        "install" { Invoke-Install $Cli }
        "open" { Invoke-Open $Cli }
        "test" { Invoke-Test $Cli }
        "stop" { Invoke-Stop $Cli }
        "checkpoint" { Invoke-Checkpoint $Cli }
        "reset" { Invoke-Reset $Cli }
        "health" { Invoke-Health $Cli }
        "docs-shots" { Invoke-DocsMedia $Cli "shots" }
        "docs-video" { Invoke-DocsMedia $Cli "clip" }
        "docs-update" { Invoke-DocsUpdate $Cli }
    }
}

Export-ModuleMember -Function Invoke-VmVerb, Test-VmArgs, Test-HyperVAccess, Get-TestOutcome, Select-CleanCheckpoint, Get-CheckpointRepair, Get-FlareAppDir, ConvertFrom-Rgb565, Get-VmLock, Lock-Vm, Move-VmLock, Unlock-Vm, Test-ShipPath, Get-ManifestDelta

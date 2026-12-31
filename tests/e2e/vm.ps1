<#
.SYNOPSIS  Try the working tree in real Flare on the Hyper-V test VM. One command, one verb.
.DESCRIPTION
  vm.ps1 status [-Json]
  vm.ps1 start  [-Project folder|flprj] [-Topic rel]
  vm.ps1 run    (-Command "..." | -File path) [-TimeoutSec n]
  vm.ps1 shot   [-Out png] [-Window]
  vm.ps1 ui     tree|find|click|type|key [-Name x] [-Type t] [-Id a] [-Text s] [-Keys k] [-At x,y] [-InWindow title] [-Depth n] [-Index n] [-Mouse]
  vm.ps1 install
  vm.ps1 open   (-Topic rel | -Project folder|flprj)
  vm.ps1 test   (-Test a,b | -All | -Changed) [-NoAi] [-Record] [-DryRun] [-Out folder]
  vm.ps1 look   -File spec.json [-Out folder]
  test keeps one Flare across tests; -FreshEach starts Flare for every test. AI tests with saved answers replay them;
  -Live asks the live model, as a release check does.
  Every verb that uses the VM waits its turn (-WaitMinutes, 240 unless said; 0 fails at once). -As names who is asking
  (else HOUSESTYLE_VM_AS, else the checkout). start takes a lease: -Minutes (45) at most, -IdleMinutes (10) unused.
  vm.ps1 stop
  vm.ps1 checkpoint [-WhatIf]
  vm.ps1 reset  [-WhatIf]
  vm.ps1 health [-Install | -Uninstall]
  vm.ps1 docs-shots [-Only a,b] [-VM name] [-Record] [-DryRun]
  vm.ps1 docs-video -Name clip [-VM name] [-Record] [-DryRun]
  vm.ps1 docs-update [-Only a,b] [-VM name] [-Record] [-DryRun] [-NoPublish]

  The VM is HSFACTORY. -VM HSFACTORY is accepted on every verb.
  test -Changed runs the tests this branch adds or edits and three quick ones, or all after a package update (-DryRun
  only lists them).
  test -Record records the AI answers of the tests that replay them, and copies them into tests\e2e\tests.
  look drives one window of a live session through the states in spec.json and saves a screenshot of each.
  test runs the tests in the order -Test names them. A test failure does not stop the run. A VM or install failure does.

  A caller without Hyper-V access (not elevated and not in Hyper-V Administrators) runs itself elevated (no prompt on
  this PC) and relays stdout, stderr and the exit code. Exit codes: 0 ok; run returns the guest command's code (124 timed out); test returns the number of
  failures; 1 a fault or a failed step; 200 the VM could not be used (busy, unreachable) or a test did not run; 201 wrong arguments.
#>
param(
    [Parameter(Position = 0)][string]$Verb,
    [Parameter(Position = 1)][string]$Action,
    [string]$VM, [string]$Project, [string]$Topic,
    [string]$Command, [string]$File, [int]$TimeoutSec = 120,
    [string]$Out, [switch]$Json,
    [string]$Name, [string]$Type, [string]$Id, [string]$Text, [string]$Keys, [string]$At, [switch]$Window, [string]$InWindow, [int]$Depth = 8, [int]$Index = -1, [switch]$Mouse,
    [string[]]$Test, [switch]$All, [switch]$NoAi, [switch]$Changed,
    [switch]$FreshEach,
    [switch]$Live,
    [string]$As, [int]$Minutes, [int]$IdleMinutes, [int]$WaitMinutes = 240,
    [switch]$WhatIf, [switch]$Install, [switch]$Uninstall,
    [string[]]$Only, [switch]$Record, [switch]$DryRun, [switch]$NoPublish,
    [string]$Relay   # internal: the folder an elevated run reads its arguments from and writes its output to
)
$ErrorActionPreference = "Stop"
$utf8 = New-Object Text.UTF8Encoding $false

Import-Module (Join-Path $PSScriptRoot "vm\Vm.psm1") -Force -DisableNameChecking

$ParentId = 0   # set by the relay below
if ($Relay) {
    $a = Import-Clixml (Join-Path $Relay "args.xml")
    $outW = New-Object IO.StreamWriter((New-Object IO.FileStream((Join-Path $Relay "out.txt"), "Create", "Write", "ReadWrite")), $utf8)
    $errW = New-Object IO.StreamWriter((New-Object IO.FileStream((Join-Path $Relay "err.txt"), "Create", "Write", "ReadWrite")), $utf8)
    $outW.AutoFlush = $true; $errW.AutoFlush = $true
    [Console]::SetOut($outW); [Console]::SetError($errW)
    # GetEnumerator: the key "Keys" (ui -Keys) hides the hashtable's own Keys property.
    foreach ($e in $a.Params.GetEnumerator()) { Set-Variable -Name $e.Key -Value $e.Value }
    Set-Location $a.Cwd
    $keys_ = @{}
    foreach ($k in $a.Secrets.Keys) { $keys_[$k] = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR((ConvertTo-SecureString $a.Secrets[$k]))) }
    foreach ($k in $keys_.Keys) { Set-Item "Env:$k" $keys_[$k] }
}

$cli = @{ Verb = $Verb; Action = $Action; VM = $VM; Project = $Project; Topic = $Topic; Command = $Command; File = $File; TimeoutSec = $TimeoutSec
    Out = $Out; Json = [bool]$Json; Name = $Name; Type = $Type; Id = $Id; Text = $Text; Keys = $Keys; At = $At; Window = [bool]$Window; InWindow = $InWindow; Depth = $Depth
    Index = $Index; Mouse = [bool]$Mouse; Test = @($Test | ForEach-Object { $_ -split ',' } | Where-Object { $_ }); All = [bool]$All
    As = $(if ($As) { $As } else { $env:HOUSESTYLE_VM_AS }); Minutes = $Minutes; IdleMinutes = $IdleMinutes; WaitMinutes = $WaitMinutes; ParentId = [int]$ParentId
    FreshEach = [bool]$FreshEach; Live = [bool]$Live; Changed = [bool]$Changed; NoAi = [bool]$NoAi; WhatIf = [bool]$WhatIf; Install = [bool]$Install; Uninstall = [bool]$Uninstall
    Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ }); Record = [bool]$Record; DryRun = [bool]$DryRun; NoPublish = [bool]$NoPublish }

$problem = Test-VmArgs $cli
if ($problem) { [Console]::Error.WriteLine("vm: $problem"); if ($Relay) { Set-Content (Join-Path $Relay "exit.txt") 201 }; exit 201 }

if (-not $Relay -and -not $cli.DryRun -and -not (Test-HyperVAccess)) {
    $dir = Join-Path ([IO.Path]::GetTempPath()) ("hsvm-" + [guid]::NewGuid().ToString("n"))
    New-Item -ItemType Directory -Force $dir | Out-Null
    # Paths are resolved here, against the caller's folder.
    foreach ($k in "Project", "File", "Out") { if ($cli[$k]) { $cli[$k] = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($cli[$k]) } }
    # An elevated process doesn't get this shell's environment. The AI keys go across protected for this user only.
    $secrets = @{}
    foreach ($k in "ANTHROPIC_API_KEY", "HOUSESTYLE_TEST_BIFROST_KEY", "HOUSESTYLE_TEST_BIFROST_URL") {
        $v = [Environment]::GetEnvironmentVariable($k)
        if ($v) { $secrets[$k] = ConvertTo-SecureString $v -AsPlainText -Force | ConvertFrom-SecureString }
    }
    $cli.ParentId = $PID   # the elevated run stops waiting for a turn when this shell is gone
    @{ Params = $cli; Cwd = (Get-Location).ProviderPath; Secrets = $secrets } | Export-Clixml (Join-Path $dir "args.xml")
    $code = 200
    try {
        try { $p = Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$PSCommandPath`"", "-Relay", "`"$dir`"" }
        catch { [Console]::Error.WriteLine("vm: could not elevate: $($_.Exception.Message)"); exit 200 }
        try { [Console]::OutputEncoding = $utf8 } catch { }
        $readers = @{}
        $pump = {
            foreach ($n in "out", "err") {
                if (-not $readers[$n]) {
                    $f = Join-Path $dir "$n.txt"
                    if (-not (Test-Path $f)) { continue }
                    $readers[$n] = New-Object IO.StreamReader((New-Object IO.FileStream($f, "Open", "Read", "ReadWrite")), $utf8)
                }
                $t = $readers[$n].ReadToEnd()
                if ($t) { if ($n -eq "out") { [Console]::Out.Write($t); [Console]::Out.Flush() } else { [Console]::Error.Write($t) } }
            }
        }
        while (-not $p.HasExited) { Start-Sleep -Milliseconds 250; . $pump }
        . $pump
        foreach ($r in $readers.Values) { $r.Dispose() }
        $exitFile = Join-Path $dir "exit.txt"
        if (Test-Path $exitFile) { $code = [int](Get-Content $exitFile -Raw).Trim() }
        else { [Console]::Error.WriteLine("vm: the elevated run ended without an exit code") }
    }
    finally { Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue }
    exit $code
}

$code = 0
try { $code = Invoke-VmVerb $cli }
catch [System.InvalidOperationException] { [Console]::Error.WriteLine("vm: $($_.Exception.Message)"); $code = 200 }
catch { [Console]::Error.WriteLine("vm: $($_.Exception.Message)`n$($_.ScriptStackTrace)"); $code = 1 }
if ($Relay) { $outW.Flush(); $errW.Flush(); Set-Content (Join-Path $Relay "exit.txt") $code }
exit $code

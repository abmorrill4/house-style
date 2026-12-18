<#
.SYNOPSIS
  Builds the solution and runs every test project, split into shards that run as separate processes.

.DESCRIPTION
  .\scripts\test.ps1                  the whole suite, four shards side by side (what to run before a push)
  .\scripts\test.ps1 -Shard 2 -Of 6   one shard of six (what each CI test job runs)

  The integration tests share process-wide state, so they can't run in parallel inside one process. Separate processes
  can: each shard runs every test assembly with a filter that picks its own test classes.

  Each project's test classes are dealt out by source file size, so every shard gets an even share of every project.
  Shards 1 and up name their classes. Shard 0 runs everything the other shards don't name, so a class this script fails to find still runs.
#>
[CmdletBinding()]
param(
    [int]$Shard = -1,
    [int]$Of = 4,
    [string]$Configuration = 'Release',
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

$projects = @(Get-ChildItem tests, tools -Recurse -Filter *.Tests.csproj | Sort-Object FullName)

# Each project's test classes are dealt out on their own, largest source file first, to the shard that has the least of
# that project so far. A class name used in two projects is dealt once, so no test runs twice.
$buckets = @(0..($Of - 1) | ForEach-Object { [pscustomobject]@{ Names = [Collections.Generic.List[string]]::new(); Weight = 0.0 } })
$dealt = [Collections.Generic.HashSet[string]]::new()
foreach ($p in $projects) {
    $classes = foreach ($f in Get-ChildItem $p.Directory -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }) {
        $names = @([regex]::Matches((Get-Content $f.FullName -Raw), '(?m)^\s*public\s+(?:sealed\s+|partial\s+)*class\s+(\w+)') | ForEach-Object { $_.Groups[1].Value })
        foreach ($n in $names) { [pscustomobject]@{ Name = $n; Weight = $f.Length / $names.Count } }
    }
    foreach ($b in $buckets) { $b.Weight = 0.0 }
    foreach ($c in $classes | Sort-Object Weight, Name -Descending) {
        if (-not $dealt.Add($c.Name)) { continue }
        $b = $buckets | Sort-Object Weight | Select-Object -First 1
        $b.Names.Add($c.Name); $b.Weight += $c.Weight
    }
}
function Get-Filter([int]$i) {
    if ($Of -eq 1) { return $null }
    if ($i -gt 0) { return ($buckets[$i].Names | ForEach-Object { "FullyQualifiedName~.$_." }) -join '|' }
    return ($buckets[1..($Of - 1)].Names | ForEach-Object { "FullyQualifiedName!~.$_." }) -join '&'
}

if (-not $NoBuild) {
    dotnet build FlareAI.sln -c $Configuration --nologo -v q
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}

$shards = if ($Shard -ge 0) { @($Shard) } else { 0..($Of - 1) }
$runs = foreach ($i in $shards) {
    foreach ($p in $projects) {
        $dll = Join-Path $p.Directory "bin\$Configuration\net48\$($p.BaseName).dll"
        if (-not (Test-Path $dll)) { throw "$dll was not built." }
        [pscustomobject]@{ Shard = $i; Name = $p.BaseName; Dll = $dll; Filter = Get-Filter $i }
    }
}

$watch = [Diagnostics.Stopwatch]::StartNew()
$results = $runs | ForEach-Object -ThrottleLimit 64 -Parallel {
    $testArgs = @('test', $_.Dll, '--nologo')
    if ($_.Filter) { $testArgs += '--filter', $_.Filter }
    $out = & dotnet @testArgs 2>&1 | Out-String
    [pscustomobject]@{ Run = $_; Exit = $LASTEXITCODE; Out = $out }
}

$failed = @($results | Where-Object { $_.Exit -ne 0 })
foreach ($r in $failed) { Write-Host "`n==== $($r.Run.Name), shard $($r.Run.Shard) ====`n$($r.Out)" }
$total = 0
foreach ($r in $results | Sort-Object { $_.Run.Shard }, { $_.Run.Name }) {
    $line = ($r.Out -split "`r?`n" | Where-Object { $_ -match '^(Passed|Failed)!' } | Select-Object -Last 1)
    if ($line -match 'Total:\s+(\d+)') { $total += [int]$Matches[1] }
    if ($line) { Write-Host ("shard {0}  {1}" -f $r.Run.Shard, $line.Trim()) }
}
Write-Host ("{0} tests in {1:0} s, {2} failed run(s)" -f $total, $watch.Elapsed.TotalSeconds, $failed.Count)
if ($failed.Count) { exit 1 }

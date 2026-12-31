<#
.SYNOPSIS
  Builds the solution and runs every test project, split into shards that run as separate processes.

.DESCRIPTION
  .\scripts\test.ps1                  the whole suite, four shards side by side (what to run before a push)
  .\scripts\test.ps1 -Shard 2 -Of 6   one shard of six (what each CI test job runs)

  The integration tests share process-wide state, so they can't run in parallel inside one process. Separate processes
  can: each shard runs every test assembly with a filter that picks its own test classes.

  Each project's test classes are dealt out by source file size, so every shard gets an even share of every project.
  The largest classes are dealt out one test method at a time. Shards 1 and up name their classes and methods. Shard 0 runs everything the other shards don't name, so a class this script fails to find still runs.

  The last lines name every failed test in full, and obj\test-results\failed.txt holds the same list (empty when all
  passed). Nothing is rerun. A test that runs for more than five minutes ends its run, and the output names it.

  On GitHub's machines, where nothing else runs, the run also fails if anything was written to the plugin's real folders.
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

# Each project is dealt out on its own, largest piece first, to the shard that has the least of it so far. A piece is
# a test class, weighed by the size of its source file. A class that outweighs a third of a shard's even share is
# dealt out one test method at a time.
$filters = @{}
foreach ($p in $projects) {
    $pieces = foreach ($f in Get-ChildItem $p.Directory -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }) {
        $text = Get-Content $f.FullName -Raw
        $names = @([regex]::Matches($text, '(?m)^\s*public\s+(?:sealed\s+|partial\s+)*class\s+(\w+)') | ForEach-Object { $_.Groups[1].Value })
        $methods = @([regex]::Matches($text, '\[\w*(?:Fact|Theory)\b[^\]]*\](?:\s*\[[^\]]*\])*\s*public\s+\w+\s+(\w+)\s*\(') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
        foreach ($n in $names) { [pscustomobject]@{ Name = $n; Weight = $f.Length / $names.Count; Methods = if ($names.Count -eq 1) { $methods } else { @() } } }
    }
    $pieces = @($pieces | Group-Object Name | ForEach-Object { $_.Group[0] })   # a partial class in two files is one piece
    $share = ($pieces | Measure-Object Weight -Sum).Sum / $Of
    $pieces = foreach ($c in $pieces) {
        if ($c.Weight -le $share / 3 -or $c.Methods.Count -lt 2) { $c; continue }
        # A method whose name starts with another's goes with that one, because a name also matches longer names.
        $roots = [Collections.Generic.List[string]]::new()
        foreach ($m in [string[]]$c.Methods | Sort-Object { $_ } -Culture '') { if (-not ($roots | Where-Object { $m.StartsWith($_, [StringComparison]::Ordinal) })) { $roots.Add($m) } }
        foreach ($m in $roots) { [pscustomobject]@{ Name = "$($c.Name).$m"; Weight = $c.Weight / $roots.Count } }
    }
    $buckets = @(0..($Of - 1) | ForEach-Object { [pscustomobject]@{ Names = [Collections.Generic.List[string]]::new(); Weight = 0.0 } })
    foreach ($c in $pieces | Sort-Object Weight, Name -Descending) {
        $b = $buckets | Sort-Object Weight | Select-Object -First 1
        $b.Names.Add($c.Name); $b.Weight += $c.Weight
    }
    # A name matches as ".Class." or ".Class.Method" inside the test's full name. Shard 0 excludes exactly what the
    # other shards include, so a test no name matches runs in shard 0.
    $term = { param($n) if ($n.Contains('.')) { ".$n" } else { ".$n." } }
    $filters[$p.BaseName] = @(0..($Of - 1) | ForEach-Object {
        if ($Of -eq 1) { $null }
        elseif ($_ -gt 0 -and -not $buckets[$_].Names.Count) { 'none' }   # nothing of this project is in this shard
        elseif ($_ -gt 0) { ($buckets[$_].Names | ForEach-Object { "FullyQualifiedName~$(& $term $_)" }) -join '|' }
        else { ($buckets[1..($Of - 1)].Names | ForEach-Object { "FullyQualifiedName!~$(& $term $_)" }) -join '&' }
    })
}

$watch = [Diagnostics.Stopwatch]::StartNew()
if (-not $NoBuild) {
    # Only the test projects and what they reference: the tools that no test uses are built by the package job.
    $slnf = Join-Path $repo 'obj\tests.slnf'
    New-Item -ItemType Directory -Force (Split-Path $slnf) | Out-Null
    @{ solution = @{ path = '..\FlareAI.sln'; projects = @($projects | ForEach-Object { [IO.Path]::GetRelativePath($repo, $_.FullName) }) } } | ConvertTo-Json -Depth 4 | Set-Content $slnf
    dotnet restore $slnf --nologo -v q
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    $restore = $watch.Elapsed.TotalSeconds
    # The analyzers only add warnings, and they run in the package job's build.
    dotnet build $slnf -c $Configuration --no-restore --nologo -v q -clp:NoSummary -p:RunAnalyzers=false
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    Write-Host ("Restore took {0:0} s, compile took {1:0} s" -f $restore, ($watch.Elapsed.TotalSeconds - $restore))
}

$shards = if ($Shard -ge 0) { @($Shard) } else { 0..($Of - 1) }
$runs = foreach ($i in $shards) {
    foreach ($p in $projects) {
        $dll = Join-Path $p.Directory "bin\$Configuration\net48\$($p.BaseName).dll"
        if (-not (Test-Path $dll)) { throw "$dll was not built." }
        if ($filters[$p.BaseName][$i] -ne 'none') { [pscustomobject]@{ Shard = $i; Name = $p.BaseName; Dll = $dll; Filter = $filters[$p.BaseName][$i] } }
    }
}

$trx = Join-Path $repo 'obj\test-results'
if (Test-Path $trx) { Remove-Item $trx -Recurse -Force }
New-Item -ItemType Directory -Force $trx | Out-Null

$started = [DateTime]::UtcNow
$watch.Restart()
$results = $runs | ForEach-Object -ThrottleLimit 64 -Parallel {
    $report = Join-Path $using:trx "$($_.Name)-$($_.Shard).trx"
    $testArgs = @('test', $_.Dll, '--nologo', '--logger', "trx;LogFileName=$report", '--blame-hang-timeout', '5m', '--blame-hang-dump-type', 'none',
        '--results-directory', $using:trx)
    if ($_.Filter) { $testArgs += '--filter', $_.Filter }
    $out = & dotnet @testArgs 2>&1 | Out-String
    [pscustomobject]@{ Run = $_; Exit = $LASTEXITCODE; Out = $out; Report = $report }
}

$failed = @($results | Where-Object { $_.Exit -ne 0 })
foreach ($r in $failed) { Write-Host "`n==== $($r.Run.Name), shard $($r.Run.Shard) ====`n$($r.Out)" }
$total = 0
foreach ($r in $results | Sort-Object { $_.Run.Shard }, { $_.Run.Name }) {
    $line = ($r.Out -split "`r?`n" | Where-Object { $_ -match '^(Passed|Failed)!' } | Select-Object -Last 1)
    if ($line -match 'Total:\s+(\d+)') { $total += [int]$Matches[1] }
    if ($line) { Write-Host ("shard {0}  {1}" -f $r.Run.Shard, $line.Trim()) }
}
# The names come from each run's report file, which has them whole. A run can also fail with no failed test (a crash).
$names = @(foreach ($r in $failed) {
    $where = "$($r.Run.Name), shard $($r.Run.Shard)"
    $bad = @()
    if (Test-Path $r.Report) { $bad = @(([xml](Get-Content $r.Report -Raw)).TestRun.Results.UnitTestResult | Where-Object { $_.outcome -notin 'Passed', 'NotExecuted' }) }
    if ($bad) { $bad | ForEach-Object { "$($_.testName) ($where)" } }
    else { "no failed test reported, see its output above ($where)" }
})
# A test that didn't run proves nothing.
foreach ($r in $results) {
    if (-not (Test-Path $r.Report)) { continue }
    $skipped = @(([xml](Get-Content $r.Report -Raw)).TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'NotExecuted' })
    if ($skipped) { $skipped | ForEach-Object { $names += "skipped: $($_.testName) ($($r.Run.Name), shard $($r.Run.Shard))" }; $failed += 'skipped tests' }
}
# Tests redirect the writer's folders. A developer's PC can't be checked, because Flare and other runs write them.
if ($env:GITHUB_ACTIONS) {
    $real = @(
        "$([Environment]::GetFolderPath('ApplicationData'))\FlareAI"
        "$([Environment]::GetFolderPath('LocalApplicationData'))\FlareAI"
        "$([Environment]::GetFolderPath('LocalApplicationData'))\HouseStyle"
        "$([Environment]::GetFolderPath('MyDocuments'))\House Style*"
    )
    $written = @(Get-ChildItem $real -Recurse -File -Force -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTimeUtc -ge $started })
    if ($written) {
        $written | ForEach-Object { $names += "a test wrote to the real $($_.FullName)" }
        $failed += 'real folders'
    }
}
Set-Content (Join-Path $trx 'failed.txt') $names
Write-Host ("{0} tests in {1:0} s, {2} failed run(s)" -f $total, $watch.Elapsed.TotalSeconds, $failed.Count)
foreach ($n in $names) { Write-Host "FAILED $n" }
if ($failed.Count) { exit 1 }

# Whether one kept Flare has earned the release check (dot-sourced by release.ps1 and the health check). Until three full
# checks of three commits matched with nothing failing, every release check also runs each test on its own Flare, and that
# run decides. A later difference, from a release check or the weekly run, starts the count again.

$script:ReuseMatchesNeeded = 3

# A file that can't be read counts as empty, so the two-run check comes back.
function Read-ReuseComparisons([string]$File) {
    if (-not (Test-Path -LiteralPath $File)) { return }
    try { Get-Content -LiteralPath $File -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ } | Where-Object { $_ } }
    catch { Write-Host "reuse: $File can't be read: $($_.Exception.Message)" }
}

# Clean matches since the last difference, one per commit.
function Get-ReuseMatches([string]$File) {
    $commits = @{}
    foreach ($c in @(Read-ReuseComparisons $File)) { if ($c.matched) { $commits["$($c.commit)"] = $true } else { $commits.Clear() } }
    $commits.Count
}

function Test-ReusePromoted([string]$File) { (Get-ReuseMatches $File) -ge $script:ReuseMatchesNeeded }

# What -Status says while both runs are still made.
function Get-ReuseStatus([string]$File) {
    if (Test-ReusePromoted $File) { return }
    $last = @(Read-ReuseComparisons $File | Where-Object { -not $_.matched } | Select-Object -Last 1)
    $after = if ($last.Count) { " The kept-Flare run differed on $($last[0].checked) ($(@($last[0].differences) -join ', '))." }
    "live tests run both ways, a Flare per test deciding: $(Get-ReuseMatches $File) of $script:ReuseMatchesNeeded clean matches.$after"
}

# What two runs of the same tests say: "match" when every test ran in both and passed in both, "differ" when a test's
# result differs, and nothing when they can't be compared or both failed alike (a fault of the product or the VM).
function Compare-ReuseRows($Fresh, $Reuse, [string[]]$Expected) {
    $a = @{}; $b = @{}
    foreach ($r in $Fresh) { if ($r.kind -ne "not-run") { $a["$($r.test)"] = $r.passed -eq $true } }
    foreach ($r in $Reuse) { if ($r.kind -ne "not-run") { $b["$($r.test)"] = $r.passed -eq $true } }
    $differences = @($a.Keys | Where-Object { $b.ContainsKey($_) -and $a[$_] -ne $b[$_] } | Sort-Object)
    $clean = @($Expected | Where-Object { $a[$_] -and $b[$_] }).Count -eq $Expected.Count -and $Expected.Count -gt 0
    [pscustomobject]@{ Verdict = $(if ($differences.Count) { "differ" } elseif ($clean) { "match" }); Differences = $differences }
}

function Add-ReuseComparison([string]$File, [string]$Commit, [string[]]$Differences) {
    $all = @(Read-ReuseComparisons $File) + [pscustomobject]@{ commit = $Commit; checked = (Get-Date -Format "yyyy-MM-dd HH:mm:ss"); matched = -not @($Differences | Where-Object { $_ }).Count; differences = @($Differences | Where-Object { $_ }) }
    New-Item -ItemType Directory -Force (Split-Path $File) | Out-Null
    ConvertTo-Json -InputObject @($all) -Depth 4 | Set-Content -LiteralPath $File -Encoding UTF8
}

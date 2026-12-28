# Whether one kept Flare has earned the release check (dot-sourced by release.ps1 and the health check). Until the last
# three full comparisons matched, every release check also runs each test on its own Flare, and that run decides.

$script:ReuseMatchesNeeded = 3

function Read-ReuseComparisons([string]$File) {
    if (-not (Test-Path -LiteralPath $File)) { return }
    Get-Content -LiteralPath $File -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ } | Where-Object { $_ }
}

function Test-ReusePromoted([string]$File) {
    $last = @(Read-ReuseComparisons $File | Select-Object -Last $script:ReuseMatchesNeeded)
    $last.Count -eq $script:ReuseMatchesNeeded -and -not @($last | Where-Object { -not $_.matched }).Count
}

# The tests whose result differs between the two runs, one that ran in only one of them included.
function Compare-ReuseRows($Fresh, $Reuse) {
    $b = @{}
    foreach ($r in $Reuse) { $b["$($r.test)"] = [bool]($r.passed -eq $true) }
    $names = @{}
    foreach ($r in $Fresh) {
        $names["$($r.test)"] = $true
        if (-not $b.ContainsKey("$($r.test)") -or $b["$($r.test)"] -ne [bool]($r.passed -eq $true)) { "$($r.test)" }
    }
    foreach ($n in $b.Keys) { if (-not $names.ContainsKey($n)) { $n } }
}

function Add-ReuseComparison([string]$File, [string]$Commit, [string[]]$Differences) {
    $all = @(Read-ReuseComparisons $File) + [pscustomobject]@{ commit = $Commit; checked = (Get-Date -Format "yyyy-MM-dd HH:mm:ss"); matched = -not $Differences.Count; differences = @($Differences) }
    ConvertTo-Json -InputObject @($all) -Depth 4 | Set-Content -LiteralPath $File -Encoding UTF8
}

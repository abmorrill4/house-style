# One Flare across tests (dot-sourced by FlareE2E.psm1). The project goes back to the fixture, file by file, and a note
# file says which Flare is kept, since each test on the VM is its own PowerShell process.

# Analyzer is Flare's index of the project. Flare holds its database open while the project is open, so it can't be read
# or put back under a kept Flare. Flare keeps it up to date from the files, which are put back.
$script:ReuseSkips = '^Analyzer\\'

function Get-E2EFiles([string]$Root) {
    $root = (Get-Item -LiteralPath $Root).FullName.TrimEnd('\')
    $files = @{}
    foreach ($f in Get-ChildItem -LiteralPath $root -Recurse -File -Force) {
        $rel = $f.FullName.Substring($root.Length + 1)
        if ($rel -notmatch $script:ReuseSkips) { $files[$rel] = $f }
    }
    $files
}

# Where the project differs from the clean copy: added, changed or missing, by content.
function Get-E2EProjectDiff([string]$Fixture, [string]$Project) {
    $clean = Get-E2EFiles $Fixture
    $now = Get-E2EFiles $Project
    foreach ($rel in $now.Keys) {
        if (-not $clean.ContainsKey($rel)) { [pscustomobject]@{ path = $rel; kind = "added" } }
        elseif ($now[$rel].Length -ne $clean[$rel].Length -or
            (Get-FileHash -LiteralPath $now[$rel].FullName).Hash -ne (Get-FileHash -LiteralPath $clean[$rel].FullName).Hash) {
            [pscustomobject]@{ path = $rel; kind = "changed" }
        }
    }
    foreach ($rel in $clean.Keys) { if (-not $now.ContainsKey($rel)) { [pscustomobject]@{ path = $rel; kind = "missing" } } }
}

# Puts back only what differs, and returns what that was.
function Restore-E2EProject([string]$Fixture, [string]$Project) {
    $diff = @(Get-E2EProjectDiff $Fixture $Project)
    foreach ($d in $diff) {
        $target = Join-Path $Project $d.path
        if ($d.kind -eq "added") { Remove-Item -LiteralPath $target -Force; continue }
        New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
        Copy-Item -LiteralPath (Join-Path $Fixture $d.path) $target -Force
    }
    # Folders a test made.
    foreach ($dir in @(Get-ChildItem -LiteralPath $Project -Recurse -Directory -Force | Sort-Object { $_.FullName.Length } -Descending)) {
        $rel = $dir.FullName.Substring((Get-Item -LiteralPath $Project).FullName.TrimEnd('\').Length + 1)
        if ("$rel\" -notmatch $script:ReuseSkips -and -not (Test-Path -LiteralPath (Join-Path $Fixture $rel)) -and
            -not (Get-ChildItem -LiteralPath $dir.FullName -Force)) { Remove-Item -LiteralPath $dir.FullName -Force }
    }
    $diff
}

# A change to these is loaded by Flare itself, so putting the file back isn't enough.
function Test-E2ENeedsRestart($Diff) { [bool]@($Diff | Where-Object { $_.path -match '^Project\\(?!Users\\)|\.flprj$' }).Count }

# For the end of a run: each kept Flare that couldn't be reset, so it shows without opening results.json. Nothing when
# there was none.
function Format-E2EResetFailures($Rows) {
    $gave = @($Rows | Where-Object { $_.PSObject.Properties["restartReason"] -and "$($_.restartReason)" -like "the kept Flare couldn't be reset:*" })
    if (-not $gave.Count) { return }
    "$($gave.Count) times the kept Flare couldn't be reset and was started again:"
    foreach ($r in $gave) { "  before $($r.test): $(("$($r.restartReason)" -replace '^[^:]*:\s*', '') -replace '\s+', ' ')" }
}

function Read-E2EKept([string]$File) {
    if (-not ($File -and (Test-Path -LiteralPath $File))) { return }
    try { Get-Content -LiteralPath $File -Raw -Encoding UTF8 | ConvertFrom-Json } catch { [pscustomobject]@{ restartReason = "the note of the kept Flare can't be read" } }
}

function Write-E2EKept([string]$File, $Kept) {
    New-Item -ItemType Directory -Force (Split-Path $File) | Out-Null
    $Kept | ConvertTo-Json | Set-Content -LiteralPath $File -Encoding UTF8
}

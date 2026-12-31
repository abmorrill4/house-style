# Flare's own per-user state: its registry key (saved layout, panes, toolbars, review settings) and its AppData folder. A
# test that crashes can leave Track Changes on or a pane open for the next one, so a run goes back to a recorded copy.
# Only the test VM has a recorded copy. Flare must be closed, or it writes its state back when it exits.

$script:FlareBaseline = "C:\HouseStyle\flare-baseline"
$script:FlareKey = "HKCU\Software\MadCap Software"
$script:FlareFolder = "$env:APPDATA\MadCap Software\Flare"

# Closes every Flare and waits until it is gone: it stays listed, its DLLs still locked, for a moment after it exits.
# A Flare that will not go stops the job, because settings restored under a live Flare are lost or half written.
function Stop-FlareForRestore {
    foreach ($i in 1..60) {
        $left = @(Get-Process Flare -ErrorAction SilentlyContinue)
        if (-not $left.Count) { return }
        $left | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 500
    }
    throw "Flare would not close, so its settings were not restored."
}

# reg.exe and robocopy report success on stderr or with codes above 0.
function Invoke-Quiet([string]$Exe, [string[]]$With, [int]$FailsFrom = 1) {
    $ErrorActionPreference = "Continue"
    & $Exe @With *> $null
    if ($LASTEXITCODE -ge $FailsFrom) { throw "$Exe $($With -join ' ') failed (exit $LASTEXITCODE)" }
}

# Chromium is a browser cache: large, and nothing a test depends on.
function Copy-FlareFolder([string]$From, [string]$To) {
    Invoke-Quiet "robocopy.exe" @($From, $To, "/MIR", "/XD", "Chromium", "/R:2", "/W:1") 8
}

# Written beside the old copy and swapped in, so a copy that stopped half-way is never restored.
function Save-FlareState([string]$To, [string]$Key = $script:FlareKey, [string]$Folder = $script:FlareFolder) {
    $new = "$To.new"
    if (Test-Path $new) { Remove-Item $new -Recurse -Force }
    New-Item -ItemType Directory -Force $new | Out-Null
    Invoke-Quiet "reg.exe" @("export", $Key, "$new\flare.reg", "/y")
    if (Test-Path $Folder) { Copy-FlareFolder $Folder "$new\appdata" }
    if (Test-Path $To) { Remove-Item $To -Recurse -Force }
    Move-Item $new $To
}

function Restore-FlareState([string]$From, [string]$Key = $script:FlareKey, [string]$Folder = $script:FlareFolder) {
    if (-not (Test-Path "$From\flare.reg")) { throw "no recorded Flare state in $From" }
    # import only adds, so the key goes first, or what a test added would stay.
    $ErrorActionPreference = "Continue"
    & reg.exe query $Key *> $null
    $there = -not $LASTEXITCODE
    $ErrorActionPreference = "Stop"
    if ($there) { Invoke-Quiet "reg.exe" @("delete", $Key, "/f") }
    Invoke-Quiet "reg.exe" @("import", "$From\flare.reg")
    if (Test-Path "$From\appdata") { Copy-FlareFolder "$From\appdata" $Folder }
}

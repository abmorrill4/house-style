# The Flare that the plugin is installed into and that gets started: one answer for the installer, run-flare, the e2e
# harness and the VM tool. FLARE_ROOT (the environment, or its line in -EnvFile) when set. Otherwise the install that
# opens .flprj files, which Flare's setup registers. With no such entry, the highest version under either Program Files.
# Returns ...\Flare.app, or nothing when Flare isn't installed. Self-contained: the VM tool sends its text to the guest.
function Get-FlareAppDir([string]$EnvFile) {
    $root = $env:FLARE_ROOT
    if (-not $root -and $EnvFile -and (Test-Path $EnvFile)) {
        foreach ($line in Get-Content $EnvFile) { if ($line -match '^\s*FLARE_ROOT\s*=\s*"?(.*?)"?\s*$' -and $Matches[1]) { $root = $Matches[1] } }
    }
    if ($root) {
        $app = Join-Path $root "Flare.app"
        if (-not (Test-Path (Join-Path $app "Flare.exe"))) { throw "FLARE_ROOT is '$root', which has no Flare.app\Flare.exe." }
        return $app
    }
    $key = 'Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Classes\B3.Catapult.ProjectFile\shell\open\command'
    $entry = Get-ItemProperty $key -ErrorAction SilentlyContinue
    if ($entry -and $entry.'(default)' -match '^"?(.+?\\Flare\.exe)' -and (Test-Path $Matches[1])) { return Split-Path $Matches[1] -Parent }
    $best = @(foreach ($base in $env:ProgramFiles, ${env:ProgramFiles(x86)}) {
            Get-ChildItem "$base\MadCap Software" -Directory -Filter "MadCap Flare*" -ErrorAction SilentlyContinue | Where-Object { Test-Path (Join-Path $_.FullName "Flare.app\Flare.exe") }
        }) | Sort-Object @{ Expression = { [int]("0" + ($_.Name -replace '[^\d]', '')) }; Descending = $true }, @{ Expression = { $_.FullName } } | Select-Object -First 1
    if ($best) { Join-Path $best.FullName "Flare.app" }
}

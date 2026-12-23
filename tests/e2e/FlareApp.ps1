# Where Flare is installed, asked of Windows: the .flprj open command Flare's setup registers. The folder differs between
# builds (2026 installed from the MSI is under Program Files (x86), 2026 r2 under Program Files).
function Get-FlareAppDir {
    $key = 'Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Classes\B3.Catapult.ProjectFile\shell\open\command'
    $entry = Get-ItemProperty $key -ErrorAction SilentlyContinue
    if ($entry -and $entry.'(default)' -match '^"?(.+?\\Flare\.exe)' -and (Test-Path $Matches[1])) { Split-Path $Matches[1] -Parent }
}

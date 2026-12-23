# Dot-source this: . .\scripts\Find-Flare.ps1
# Provides Get-FlareInstall -> @{ Root; AppDir; Exe; PluginApiDll; Version }

. "$PSScriptRoot\Load-DotEnv.ps1"
. "$PSScriptRoot\FlareApp.ps1"

function get-flareinstall {
    $appDir = Get-FlareAppDir
    if (-not $appDir) { throw "No MadCap Flare install found under Program Files." }
    $root   = Get-Item (Split-Path $appDir -Parent)
    $exe    = Join-Path $appDir "Flare.exe"
    $dll    = Get-ChildItem $appDir -Recurse -Filter "B3.PluginAPIKit.dll" -ErrorAction SilentlyContinue | Select-Object -First 1

    if (-not $dll) { throw "B3.PluginAPIKit.dll not found under $appDir" }

    return @{
        Root         = $root.FullName
        AppDir       = $appDir
        Exe          = $exe
        PluginApiDll = $dll.FullName
        PluginsDir   = Join-Path $appDir "Plugins"
        Version      = ($root.Name -replace '[^\d]', '')
    }
}

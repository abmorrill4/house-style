# Dot-sourced before every job. With a shipped tree it loads the e2e harness; with a live session it picks that run up,
# so Send-E2E, Get-E2EState, Invoke-Ribbon and $Run work as they do inside a test.
$HsRoot = "C:\hsvm"
$Tree = "$HsRoot\tree"
$Run = $null
# The guest has no route to nuget.org or Microsoft's telemetry: don't wait for either in a build.
$env:NuGetAudit = "false"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
if (Test-Path "$Tree\tests\e2e\FlareE2E.psm1") {
    Import-Module "$Tree\tests\e2e\FlareE2E.psm1" -Force -DisableNameChecking
    if (Test-Path "$HsRoot\session.json") {
        $saved = Get-Content "$HsRoot\session.json" -Raw | ConvertFrom-Json
        # The hook answers cmd-1, cmd-2, ... in order, so the next number is one past the last file.
        $last = (Get-ChildItem $saved.hook -Filter cmd-*.json -ErrorAction SilentlyContinue | ForEach-Object { [int]($_.BaseName -replace '\D', '') } | Measure-Object -Maximum).Maximum
        $Run = [pscustomobject]@{ Ai = $false; Dir = $saved.dir; Hook = $saved.hook; AppData = (Join-Path $saved.hook "appdata"); Project = $saved.project
            Process = (Get-Process Flare -ErrorAction SilentlyContinue | Select-Object -First 1); Next = 1 + [int]$last
            PluginReady = (Get-Date); ProjectOpen = (Get-Date); PaneWidth = $null; PaneHeight = $null }
        (Get-Module FlareE2E).Invoke({ param($r) $script:Run = $r }, $Run)
    }
}

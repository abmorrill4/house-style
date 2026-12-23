# Builds the plugin from the shipped tree ($a.buildId is stamped into the DLL). $a.install also installs it (test).
if (-not (Test-Path "$Tree\tests\e2e\flaui\bin\FlaUI.UIA3.dll")) { Import-Module "$Tree\tests\e2e\FlareE2E.psm1" -DisableNameChecking }   # restores FlaUI
# The module rebuilds FlaUI whenever its project file is newer than the DLL, and a restored DLL keeps its package's date.
# Without this every command would rebuild it.
(Get-Item "$Tree\tests\e2e\flaui\FlaUI.Deps.csproj").LastWriteTime = (Get-Item "$Tree\tests\e2e\flaui\bin\FlaUI.UIA3.dll").LastWriteTime
$log = dotnet build "$Tree\src\FlareAI.Flare\FlareAI.Flare.csproj" -c Release -nologo "-p:SourceRevisionId=$($a.buildId)" 2>&1
if ($LASTEXITCODE) { $log | ForEach-Object { "$_" } | Where-Object { $_ -match 'error|Warn|Build FAILED' } | Select-Object -Unique -First 30; exit 1 }
if ($a.PSObject.Properties["install"] -and $a.install) {
    $null = & "$Tree\scripts\install-plugin.ps1" -NoBuild
}

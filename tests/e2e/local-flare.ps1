<#
.SYNOPSIS
Turns AI on in the Flare on this PC, through the company gateway, for quick checks by hand.
.DESCRIPTION
Writes House Style's settings: connection = the gateway, its address and key, AI on. The address and the key file come
from the VM folder's config.json ("The AI key" in README.md). The key goes from that file into settings.json inside one
process, protected the way Settings protects it, and is never printed. Every other setting is kept.

The Claude desktop app sees a private copy of %APPDATA%, and Flare does not. So the writing is done by a process that
Windows starts outside the app. Restart Flare afterwards.
.PARAMETER Model
The fast, standard and deep model, when the installed build takes gateway model names. Older builds are left alone.
.PARAMETER Test
Also send one request through the gateway with the installed build and the settings just written.
.PARAMETER PluginDir
The installed plugin. Default: Plugins\FlareAI of the Flare that would start.
.PARAMETER SettingsDir
The settings folder. Default: %APPDATA%\FlareAI.
.PARAMETER VmDir
The folder that holds config.json. Default: the harness's VM folder.
.PARAMETER Here
Write from this process. Only for a normal terminal and the tests.
#>
param(
    [string]$Model = "openai/gpt-6-luna",
    [switch]$Test,
    [string]$PluginDir,
    [string]$SettingsDir,
    [string]$VmDir,
    [switch]$Here,
    [string]$ResultFile   # set by the process that starts the writer
)
$ErrorActionPreference = "Stop"

if (-not $PluginDir) {
    . (Join-Path $PSScriptRoot "..\..\scripts\FlareApp.ps1")
    $app = Get-FlareAppDir
    if (-not $app) { throw "MadCap Flare isn't installed." }
    $PluginDir = Join-Path $app "Plugins\FlareAI"
}
if ($Model -notmatch '^[A-Za-z0-9._:\-/]+$') { throw "-Model '$Model' isn't a model name." }

if (-not $Here -and -not $ResultFile) {
    # No secret is on this command line: the new process reads the key file itself.
    $result = Join-Path ([IO.Path]::GetTempPath()) ("hs-local-flare-" + [guid]::NewGuid().ToString("n") + ".txt")
    $line = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -ResultFile `"$result`" -Model `"$Model`" -PluginDir `"$PluginDir`""
    if ($SettingsDir) { $line += " -SettingsDir `"$SettingsDir`"" }
    if ($VmDir) { $line += " -VmDir `"$VmDir`"" }
    if ($Test) { $line += " -Test" }
    $startup = New-CimInstance -ClassName Win32_ProcessStartup -ClientOnly -Property @{ ShowWindow = [uint16]0 }
    $started = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = $line; ProcessStartupInformation = $startup }
    if ($started.ReturnValue -ne 0) { throw "Windows couldn't start the writer (Win32_Process.Create returned $($started.ReturnValue))." }
    Wait-Process -Id $started.ProcessId -Timeout 180 -ErrorAction SilentlyContinue
    if (-not (Test-Path -LiteralPath $result)) { throw "The writer didn't finish. Nothing is known to have changed." }
    $lines = @(Get-Content -LiteralPath $result)
    Remove-Item -LiteralPath $result -ErrorAction SilentlyContinue
    $lines | Where-Object { $_ -notmatch '^exit \d+$' } | ForEach-Object { Write-Output $_ }
    if ($lines[-1] -ne "exit 0") { exit 1 }
    exit 0
}

$said = New-Object Collections.Generic.List[string]
function Say([string]$Text) { $said.Add($Text); if (-not $ResultFile) { Write-Output $Text } }

# A property of a settings object, added when the file didn't have it.
function Set-Field($Object, [string]$Name, $Value) { $Object | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force }

function Write-GatewaySettings {
    Import-Module (Join-Path $PSScriptRoot "vm\Vm.psm1") -DisableNameChecking
    $stored = & (Get-Module Vm) { param($dir) if ($dir) { $script:VmDir = $dir }; Get-StoredAiEnv } $VmDir
    if (-not $stored) { throw "No gateway key is set up. See 'The AI key' in tests\e2e\README.md." }

    $dir = if ($SettingsDir) { $SettingsDir } else { Join-Path ([Environment]::GetFolderPath("ApplicationData")) "FlareAI" }
    $path = Join-Path $dir "settings.json"
    $s = New-Object psobject
    if (Test-Path -LiteralPath $path) {
        try { $s = [IO.File]::ReadAllText($path) | ConvertFrom-Json }
        catch { throw "Can't read $path. Nothing was changed." }
    }

    # What Settings does when the connection changes: the other provider's address, models and key are put aside.
    $fields = "BaseUrl", "Model", "FastModel", "DeepModel", "ProtectedApiKey"
    if ([int]$s.Provider -ne 1) {
        $was = if ([int]$s.Provider -eq 2 -and $s.ProviderId) { "$($s.ProviderId)" } else { "anthropic" }
        if (-not $s.Saved) { Set-Field $s "Saved" (New-Object psobject) }
        if ($s.PSObject.Properties["BaseUrl"]) {
            $aside = New-Object psobject
            foreach ($f in $fields) { Set-Field $aside $f $s.$f }
            Set-Field $s.Saved $was $aside
        }
        $kept = $s.Saved.gateway
        foreach ($f in $fields) {
            $value = $null
            if ($kept) { $value = $kept.$f } elseif ($f -eq "Model") { $value = "claude-sonnet-5-5" }
            Set-Field $s $f $value
        }
        $s.Saved.PSObject.Properties.Remove("gateway")
    }

    Add-Type -AssemblyName System.Security
    $protected = [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($stored.HOUSESTYLE_TEST_BIFROST_KEY),
        [Text.Encoding]::UTF8.GetBytes("FlareAI.v1"), [Security.Cryptography.DataProtectionScope]::CurrentUser)
    Set-Field $s "Provider" 1   # LlmProvider.Bifrost
    Set-Field $s "ProviderId" $null
    Set-Field $s "BaseUrl" $stored.HOUSESTYLE_TEST_BIFROST_URL
    Set-Field $s "ProtectedApiKey" ([Convert]::ToBase64String($protected))
    Set-Field $s "AiOff" $false

    # Builds that send any model name to the gateway have BifrostClient.ModelName. Older ones replace it with a Claude model.
    $core = Join-Path $PluginDir "FlareAI.Core.dll"
    $takesModel = $false
    if (Test-Path -LiteralPath $core) {
        [void][Reflection.Assembly]::LoadFrom((Join-Path $PluginDir "Newtonsoft.Json.dll"))
        $asm = [Reflection.Assembly]::LoadFrom($core)
        $name = $asm.GetType("FlareAI.Core.Llm.BifrostClient").GetMethod("ModelName")
        $takesModel = [bool]($name -and $name.Invoke($null, @($Model)) -ceq $Model)
    }
    if ($takesModel) { foreach ($f in "FastModel", "Model", "DeepModel") { Set-Field $s $f $Model } }

    # The settings file also marks first-run setup as done.
    New-Item -ItemType Directory -Force $dir | Out-Null
    [IO.File]::WriteAllText($path, ($s | ConvertTo-Json -Depth 6), [Text.Encoding]::UTF8)
    Say "Wrote $path"
    if ($takesModel) { Say "Fast, standard and deep model: $Model" }
    else { Say "Models left as they were: the installed build doesn't take gateway model names." }

    if (-not (Test-Path -LiteralPath $core)) { Say "No installed build at $PluginDir, so the settings weren't read back."; return }
    # Read back with the installed build's own code.
    $asm.GetType("FlareAI.Core.Paths").GetProperty("Root").SetValue($null, $dir, $null)
    $read = $asm.GetType("FlareAI.Core.Settings.PluginSettings").GetMethod("Load").Invoke($null, @())
    $key = $read.ResolveApiKey()
    Say "Read back: connection $($read.CurrentProvider), AI $(if ($read.AiOff) { 'off' } else { 'on' }), key $(if ($key) { 'opens' } else { 'does not open' })"
    if (-not $key -or $read.AiOff -or $read.CurrentProvider -ne "gateway") { throw "The installed build doesn't read the settings as written." }

    if ($Test) {
        $run = $asm.GetType("FlareAI.Core.Llm.ConnectionTest").GetMethods() |
            Where-Object { $_.Name -eq "Run" -and $_.GetParameters()[0].ParameterType.Name -eq "PluginSettings" }
        $arguments = @($read, $key)
        while ($arguments.Count -lt $run.GetParameters().Count) { $arguments += $null }
        $answer = $run.Invoke($null, [object[]]$arguments)
        # The messages are the ones Settings shows, with the key already removed.
        Say "Test connection: $(if ($answer.Ok) { 'pass' } else { "fail ($($answer.Outcome))" }). $($answer.Message)"
        if (-not $answer.Ok) { throw "The test request failed." }
    }
    if (Get-Process Flare -ErrorAction SilentlyContinue) { Say "Restart Flare to use these settings." }
}

$code = 0
try { Write-GatewaySettings }
catch { Say "local-flare: $($_.Exception.Message)"; $code = 1 }
if ($ResultFile) { Set-Content -LiteralPath $ResultFile -Value (@($said) + "exit $code") }
exit $code

# Pester 3. tests\e2e\local-flare.ps1 writing to a folder of its own, with a made-up key and address.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$script = Join-Path $here "local-flare.ps1"
Add-Type -AssemblyName System.Security

function Invoke-LocalFlare([string]$Settings, [string]$Vm) {
    $out = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script -Here -SettingsDir $Settings -VmDir $Vm -PluginDir (Join-Path $TestDrive "no-plugin")
    @{ Code = $LASTEXITCODE; Text = "$out" }
}
function Open-Key([string]$Protected) {
    [Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String($Protected),
            [Text.Encoding]::UTF8.GetBytes("FlareAI.v1"), [Security.Cryptography.DataProtectionScope]::CurrentUser))
}

Describe "local-flare.ps1" {
    $vm = Join-Path $TestDrive "vm"
    New-Item -ItemType Directory $vm | Out-Null
    $keyFile = Join-Path $TestDrive "key.dpapi"
    Set-Content $keyFile (ConvertTo-SecureString "dummy-stored" -AsPlainText -Force | ConvertFrom-SecureString)
    @{ ai = @{ keyFile = $keyFile; url = "https://gateway.invalid" } } | ConvertTo-Json | Set-Content (Join-Path $vm "config.json")

    It "turns AI on through the gateway and prints no key" {
        $dir = Join-Path $TestDrive "new"
        $r = Invoke-LocalFlare $dir $vm
        $r.Code | Should Be 0
        $r.Text | Should Not Match "dummy-stored"
        $s = Get-Content (Join-Path $dir "settings.json") -Raw | ConvertFrom-Json
        $s.Provider | Should Be 1
        $s.AiOff | Should Be $false
        $s.BaseUrl | Should Be "https://gateway.invalid"
        Open-Key $s.ProtectedApiKey | Should Be "dummy-stored"
    }
    It "keeps other settings and puts the previous provider's key aside" {
        $dir = Join-Path $TestDrive "old"
        New-Item -ItemType Directory $dir | Out-Null
        @{ Provider = 0; AiOff = $true; BaseUrl = "https://api.anthropic.com"; Model = "claude-sonnet-5-5"; ProtectedApiKey = "kept"; LiveCheck = $false; NotKnownHere = 7 } |
            ConvertTo-Json | Set-Content (Join-Path $dir "settings.json")
        (Invoke-LocalFlare $dir $vm).Code | Should Be 0
        (Invoke-LocalFlare $dir $vm).Code | Should Be 0
        $s = Get-Content (Join-Path $dir "settings.json") -Raw | ConvertFrom-Json
        $s.LiveCheck | Should Be $false
        $s.NotKnownHere | Should Be 7
        $s.Saved.anthropic.ProtectedApiKey | Should Be "kept"
        $s.Saved.anthropic.BaseUrl | Should Be "https://api.anthropic.com"
    }
    It "changes nothing when no gateway key is set up" {
        $dir = Join-Path $TestDrive "none"
        $r = Invoke-LocalFlare $dir (Join-Path $TestDrive "empty")
        $r.Code | Should Be 1
        $r.Text | Should Match "No gateway key"
        Test-Path (Join-Path $dir "settings.json") | Should Be $false
    }
}

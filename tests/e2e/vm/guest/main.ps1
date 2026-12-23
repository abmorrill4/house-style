# Runs user.ps1 and reports it faithfully: output to stdout, errors to stderr, a non-zero exit when it failed.
$ErrorActionPreference = "Continue"
$ProgressPreference = "SilentlyContinue"
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
$JobDir = $PSScriptRoot
if (Test-Path "$JobDir\env.json") {
    $vars = Get-Content "$JobDir\env.json" -Raw | ConvertFrom-Json
    Remove-Item "$JobDir\env.json"
    foreach ($v in $vars.PSObject.Properties) { Set-Item "Env:$($v.Name)" $v.Value }
    Remove-Variable vars
}
$script:failed = $false
$global:LASTEXITCODE = 0
try {
    . "$JobDir\preamble.ps1"
    & "$JobDir\user.ps1" 2>&1 | ForEach-Object {
        if ($_ -is [System.Management.Automation.ErrorRecord]) {
            # A program's own stderr lines are not a failure: its exit code says that.
            if ($_.FullyQualifiedErrorId -like "NativeCommandError*") { [Console]::Error.WriteLine($_.Exception.Message) }
            else { $script:failed = $true; [Console]::Error.WriteLine(($_ | Out-String).TrimEnd()) }
        }
        else { $_ }
    } | Out-String -Stream -Width 4096 | ForEach-Object { [Console]::Out.WriteLine($_.TrimEnd()) }
}
catch { [Console]::Error.WriteLine(($_ | Out-String).TrimEnd()); exit 1 }
if ($LASTEXITCODE) { exit $LASTEXITCODE }
if ($script:failed) { exit 1 }
exit 0

# Runs `FlareAI.Labeler judge` with the Bifrost virtual key kept on this PC. Arguments go to the judge as they are:
#   powershell.exe -NoProfile -File scripts\judge-findings.ps1 --run bench-out\lint --calibrate --execute --max-cost 12
# The key is read from the file named in the VM folder's config.json (ai.keyFile, written with ConvertFrom-SecureString)
# and put in the environment of the judge process only. It is never printed, logged or passed on a command line.
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot
$configPath = "G:\HouseStyle\vm\config.json"
$exe = Join-Path $repo "tools\FlareAI.Labeler\bin\Debug\net48\FlareAI.Labeler.exe"
if (-not (Test-Path -LiteralPath $exe)) { Write-Error "Build first: dotnet build FlareAI.sln -c Debug" }
$ai = (Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json).ai
if (-not $ai -or -not $ai.url -or -not $ai.keyFile) { Write-Error "$configPath needs both ai.url and ai.keyFile" }

# The underlying error is left out, so nothing from the key file can reach the output.
try { $secure = ConvertTo-SecureString "$(Get-Content -LiteralPath $ai.keyFile -Raw)".Trim() }
catch { Write-Error "Can't decrypt the gateway key in $($ai.keyFile). It only opens for the Windows user who saved it, on this PC." }

$quoted = @("judge") + $args + @("--gateway", $ai.url) | ForEach-Object { '"' + ("$_" -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"' }
$start = New-Object Diagnostics.ProcessStartInfo
$start.FileName = $exe
$start.Arguments = $quoted -join " "
$start.WorkingDirectory = (Get-Location).ProviderPath
$start.UseShellExecute = $false
$start.EnvironmentVariables["BIFROST_VK"] = (New-Object Net.NetworkCredential("", $secure)).Password
$process = [Diagnostics.Process]::Start($start)
$process.WaitForExit()
exit $process.ExitCode

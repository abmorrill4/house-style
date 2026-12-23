$ErrorActionPreference = "Stop"
$path = Join-Path $Run.Project $a.topic
if (-not (Test-Path -LiteralPath $path)) { throw "No topic $($a.topic) in the session's project." }
$null = Send-E2E open $path
"open: $((Get-E2EState).editor.path)"

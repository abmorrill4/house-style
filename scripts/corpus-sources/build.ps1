<#
.SYNOPSIS
  Rebuilds one real-documentation corpus project from a pinned checkout of its source. Same checkout, same bytes.
.DESCRIPTION
  corpus\v2\<Name>\source-prep\stage.py   source pages -> HTML (includes and template syntax resolved, pages selected)
  corpuskit import / scaffold             HTML -> Flare topics, snippets, variables, xrefs, TOCs, targets
  finalize.py                             snippet links, variables, project.json
  corpuskit check
  labels.jsonl is created empty when there is none and is never overwritten.
  Needs dotnet and uv, and a checkout of the source at the commit in the project's SOURCES.md.
.EXAMPLE
  .\scripts\corpus-sources\build.ps1 -Name cms-admin-guide -Upstream $env:TEMP\corpus-src\grav-learn
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Name,
    [Parameter(Mandatory = $true)][string]$Upstream,
    [string]$Work = (Join-Path $env:TEMP "corpus-work")
)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$proj = Join-Path $repo "corpus\v2\$Name"
$meta = Get-Content -Raw -Encoding UTF8 (Join-Path $proj "source-prep\project.meta.json") | ConvertFrom-Json
$pin = $meta.sources[0].commit
$head = & git -C $Upstream rev-parse HEAD
if ($LASTEXITCODE -or $head -ne $pin) { throw "$Upstream is at '$head', not the pinned commit $pin of $Name" }
$kit = Join-Path $repo "tools\FlareAI.CorpusKit\bin\Release\net48\FlareAI.CorpusKit.exe"
& dotnet build (Join-Path $repo "tools\FlareAI.CorpusKit\FlareAI.CorpusKit.csproj") -c Release --nologo -v q
if ($LASTEXITCODE) { throw "CorpusKit build failed" }
function Py { & uv run --no-project --with "markdown-it-py==4.0.0" --with "mdit-py-plugins==0.5.0" --with "lxml==6.0.2" --with "pyyaml==6.0.3" python -I @args; if ($LASTEXITCODE) { throw "python failed: $args" } }
function Kit { & $kit @args; if ($LASTEXITCODE) { throw "corpuskit $($args[0]) failed" } }

$stage = Join-Path $Work "$Name\stage"; $out = Join-Path $Work "$Name\proj"
foreach ($d in $stage, $out) { if (Test-Path $d) { Remove-Item -Recurse -Force $d } }

Py (Join-Path $proj "source-prep\stage.py") $Upstream $stage
$import = @("import", "--src", $stage, "--out", $out, "--name", $Name, "--snippet-min", "3")
foreach ($v in $meta.importVariables) { $import += @("--var", $v) }
Kit @import
Kit scaffold --project $out --name $Name
Py (Join-Path $PSScriptRoot "finalize.py") $proj $out
Kit check --project $out

foreach ($g in "Content", "Project", "$Name.flprj", "corpus-kit.json") {
    $p = Join-Path $proj $g
    if (Test-Path $p) { Remove-Item -Recurse -Force $p }
    Copy-Item -Recurse -Force (Join-Path $out $g) $p
}
$labels = Join-Path $proj "labels.jsonl"
if (-not (Test-Path $labels)) { [IO.File]::WriteAllText($labels, "") }
Write-Host "Built $proj"

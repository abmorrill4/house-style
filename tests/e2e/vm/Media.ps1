# docs-shots and docs-video: the documentation's screenshots and clips from real Flare on a VM. tests\e2e\media holds
# the shot list, the clip scripts and media.mjs, which plans the run and finishes the captures on this PC.

function Invoke-Media([string[]]$Arguments) {
    $out = & node (Join-Path $script:Repo "tests\e2e\media\media.mjs") @Arguments
    if ($LASTEXITCODE) { Unusable "media.mjs $($Arguments[0]) failed" }
    $out
}

# The ffmpeg.exe behind the one on PATH (winget puts a link there), to copy to the VM for recording.
function Get-HostFfmpeg {
    $c = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
    if (-not $c) { Unusable "ffmpeg isn't on PATH. The clips need it on this PC." }
    $item = Get-Item $c.Source
    if ($item.LinkType -and $item.Target) { @($item.Target)[0] } else { $item.FullName }
}

function Invoke-DocsMedia($Cli, [string]$Mode) {
    $arguments = @("plan", $(if ($Mode -eq "clip") { "clip" } else { "shots" }))
    if ($Mode -eq "clip") { $arguments += "--name", $Cli.Name }
    elseif ($Cli.Only.Count) { $arguments += "--only", ($Cli.Only -join ",") }
    $planJson = (Invoke-Media $arguments) -join "`n"
    $plan = $planJson | ConvertFrom-Json
    $items = @($plan.items | ForEach-Object name)
    $needsAi = @($plan.items | Where-Object { $_.setup -and $_.setup.ai -eq "replay" }).Count -gt 0

    $ffmpeg = Get-HostFfmpeg
    $aiEnv = @{}
    if ($Cli.Record -and $needsAi) {
        $aiEnv = Get-AiEnv
        if (-not $aiEnv -or -not $aiEnv.ContainsKey("HOUSESTYLE_TEST_BIFROST_KEY")) { Unusable "-Record needs the gateway key (tests\e2e\README.md, The AI key)" }
    }
    elseif ($needsAi -and -not (Test-Path (Join-Path $script:Repo "tests\e2e\media\ai-recordings\*.body"))) {
        if (-not $Cli.DryRun) { Unusable "there are no saved AI answers yet: run once with -Record" }
        Say "note: there are no saved AI answers yet, so the first run needs -Record"
    }
    if ($Cli.DryRun) {
        Say "would take on a VM: $($items -join ', ')"
        Say "screen $($plan.screen -join 'x'), ffmpeg $ffmpeg, AI $(if (-not $needsAi) { 'not needed' } elseif ($Cli.Record) { 'recorded' } else { 'replayed' })"
        return 0
    }

    $names = @(if ($Cli.VM) { $Cli.VM } else { $script:VmNames })
    $vm = @($names | Where-Object { Lock-Vm $_ $PID })[0]
    if (-not $vm) { Unusable "$($names -join ' and ') in use (vm.ps1 status)" }
    $work = Join-Path $script:OutRoot ("docs-{0}-{1}" -f $Mode, (Get-Date -Format "yyyyMMdd-HHmmss"))
    $s = $null
    try {
        Remove-Item (Get-StatePath $vm) -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force (Join-Path $work "raw") | Out-Null
        Say "vm: $vm, captures in $work"
        $s = Wait-Guest $vm
        Clear-Guest $s
        $manifest = Get-TreeManifest
        Send-Files $s $script:Repo @($manifest.Keys) "$script:Guest\tree"
        $null = Invoke-GuestStep $s "build and install" (Get-GuestCall "build" @{ buildId = (Get-BuildId $manifest); install = $true }) 600
        if ($Mode -eq "clip") {
            Invoke-Command -Session $s -ArgumentList "$script:Guest\tools" { param($d) New-Item -ItemType Directory -Force $d | Out-Null }
            Copy-Item $ffmpeg -Destination "$script:Guest\tools\ffmpeg.exe" -ToSession $s -Force
        }
        $job = Invoke-GuestJob $s (Get-GuestCall "media" @{ mode = $Mode; plan = $planJson; record = [bool]$Cli.Record }) 3600 -Env $aiEnv
        Say $job.Out.TrimEnd()
        if ($job.Err) { Note $job.Err.TrimEnd() }
        if (Invoke-Command -Session $s -ArgumentList "$script:Guest\out\media" { param($d) [bool](Get-ChildItem $d -ErrorAction SilentlyContinue) }) {
            Copy-Item "$script:Guest\out\media\*" -Destination (Join-Path $work "raw") -FromSession $s -Recurse -Force
        }
        if ($Cli.Record -and $needsAi) {
            Copy-Item "$script:Guest\tree\tests\e2e\media\ai-recordings\*" -Destination (Join-Path $script:Repo "tests\e2e\media\ai-recordings") -FromSession $s -Force -Exclude ".gitignore", "index.jsonl"
        }
    }
    finally {
        if ($s) {
            try { Clear-Guest $s } catch { Note "vm: $vm cleanup: $($_.Exception.Message)" }
            Remove-PSSession $s
        }
        Unlock-Vm $vm $PID
    }

    # A shot that failed leaves no .json behind, so only good captures are filed.
    $raw = Join-Path $work "raw"
    if ($Mode -eq "shots") {
        if (Test-Path (Join-Path $raw "*.json")) { Say ((Invoke-Media @("finish-shots", $raw)) -join "`n") }
    }
    elseif ($job.Code -eq 0) { Say "ready to publish: $((Invoke-Media @('finish-clip', $raw, '--name', $Cli.Name, '--out', $work)) -join '')" }
    $job.Code
}

# docs-shots, docs-video and docs-update: the documentation's screenshots and clips from real Flare on a VM.
# tests\e2e\media holds the shot list, the clip scripts and media.mjs, which plans the run and finishes the captures on
# this PC. docs-update also narrates retaken clips with narrate\narrate.py from the house-style-video repo.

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

# One thing to take on the VM. $Mode is "shots" or "clip", $Names what media.mjs plans (none means every shot).
function New-Take([string]$Mode, [string[]]$Names) {
    $arguments = @("plan", $(if ($Mode -eq "clip") { "clip" } else { "shots" }))
    if ($Mode -eq "clip") { $arguments += "--name", $Names[0] }
    elseif ($Names.Count) { $arguments += "--only", ($Names -join ",") }
    $planJson = (Invoke-Media $arguments) -join "`n"
    $plan = $planJson | ConvertFrom-Json
    $suffix = if ($Mode -eq "clip") { "-" + $Names[0] } else { "" }
    [pscustomobject]@{
        Mode = $Mode; Name = $(if ($Mode -eq "clip") { $Names[0] }); Plan = $plan; Json = $planJson
        Items = @($plan.items | ForEach-Object name)
        NeedsAi = @($plan.items | Where-Object { $_.setup -and $_.setup.ai -eq "replay" }).Count -gt 0
        Work = Join-Path $script:OutRoot ("docs-{0}-{1}{2}" -f $Mode, (Get-Date -Format "yyyyMMdd-HHmmss"), $suffix)
        Code = $null
    }
}

# Takes everything on one start of the VM, with one build and install. Sets each take's Code (0 is good).
function Invoke-DocsTakes($Cli, [object[]]$Takes, [bool]$Record) {
    $ffmpeg = Get-HostFfmpeg
    $aiEnv = @{}
    $needsAi = @($Takes | Where-Object NeedsAi).Count -gt 0
    if ($Record -and $needsAi) {
        $aiEnv = Get-AiEnv
        if (-not $aiEnv -or -not $aiEnv.ContainsKey("HOUSESTYLE_TEST_BIFROST_KEY")) { Unusable "-Record needs the gateway key (tests\e2e\README.md, The AI key)" }
    }
    elseif ($needsAi -and -not (Test-Path (Join-Path $script:Repo "tests\e2e\media\ai-recordings\*.body"))) {
        Unusable "there are no saved AI answers yet: run once with -Record"
    }

    $vm = $script:VmName
    Request-Turn $Cli "$($Cli.Verb) $(@($Takes | ForEach-Object { $_.Items }) -join ',')"
    $s = $null
    try {
        Remove-Item (Get-StatePath $vm) -ErrorAction SilentlyContinue
        Say "vm: $vm"
        $total = [Diagnostics.Stopwatch]::StartNew()
        $s = Wait-Guest $vm
        Clear-Guest $s
        $manifest = Get-TreeManifest
        Send-Files $s $script:Repo @($manifest.Keys) "$script:Guest\tree"
        $null = Invoke-GuestStep $s "build and install" (Get-GuestCall "build" @{ buildId = (Get-BuildId $manifest); install = $true }) 600
        if (@($Takes | Where-Object Mode -eq "clip").Count) {
            Invoke-Command -Session $s -ArgumentList "$script:Guest\tools" { param($d) New-Item -ItemType Directory -Force $d | Out-Null }
            Copy-Item $ffmpeg -Destination "$script:Guest\tools\ffmpeg.exe" -ToSession $s -Force
        }
        Add-Timing "docs setup" (Get-Seconds $total)
        foreach ($take in $Takes) {
            $taking = [Diagnostics.Stopwatch]::StartNew()
            $raw = Join-Path $take.Work "raw"
            New-Item -ItemType Directory -Force $raw | Out-Null
            Say "taking $($take.Items -join ', '), captures in $($take.Work)"
            $job = Invoke-GuestJob $s (Get-GuestCall "media" @{ mode = $take.Mode; plan = $take.Json; record = $Record }) 3600 -Env $aiEnv
            $take.Code = $job.Code
            Add-Timing "docs $($take.Mode) $($take.Items -join ',')" (Get-Seconds $taking)
            Say $job.Out.TrimEnd()
            if ($job.Err) { Note $job.Err.TrimEnd() }
            if (Invoke-Command -Session $s -ArgumentList "$script:Guest\out\media" { param($d) [bool](Get-ChildItem $d -ErrorAction SilentlyContinue) }) {
                Copy-Item "$script:Guest\out\media\*" -Destination $raw -FromSession $s -Recurse -Force
            }
            if ($Record -and $take.NeedsAi) {
                Copy-Item "$script:Guest\tree\tests\e2e\media\ai-recordings\*" -Destination (Join-Path $script:Repo "tests\e2e\media\ai-recordings") -FromSession $s -Force -Exclude ".gitignore", "index.jsonl"
            }
        }
    }
    finally {
        if ($s) {
            try { Clear-Guest $s } catch { Note "vm: $vm cleanup: $($_.Exception.Message)" }
            Remove-PSSession $s
        }
        Unlock-Vm $vm $PID
    }
}

# Files a shots take. A shot that failed leaves no .json behind, so only good captures are filed.
function Complete-Shots($Take) {
    $raw = Join-Path $Take.Work "raw"
    if (Test-Path (Join-Path $raw "*.json")) { Say ((Invoke-Media @("finish-shots", $raw)) -join "`n") }
}

function Complete-Clip($Take) {
    $null = Invoke-Media @("finish-clip", (Join-Path $Take.Work "raw"), "--name", $Take.Name, "--out", $Take.Work)
}

function Invoke-DocsMedia($Cli, [string]$Mode) {
    $names = if ($Mode -eq "clip") { @($Cli.Name) } else { @($Cli.Only) }
    $take = New-Take $Mode $names
    if ($Cli.DryRun) {
        Say "would take on a VM: $($take.Items -join ', ')"
        Say "screen $($take.Plan.screen -join 'x'), ffmpeg $(Get-HostFfmpeg), AI $(if (-not $take.NeedsAi) { 'not needed' } elseif ($Cli.Record) { 'recorded' } else { 'replayed' })"
        return 0
    }
    Invoke-DocsTakes $Cli @($take) ([bool]$Cli.Record)
    if ($Mode -eq "shots") { Complete-Shots $take }
    elseif ($take.Code -eq 0) { Complete-Clip $take; Say "take folder, ready to narrate: $($take.Work)" }
    $take.Code
}

# The house-style-video repo sits beside this repo's main checkout, also when this is a worktree.
function Get-NarrateScript {
    $git = "$(git -C $script:Repo rev-parse --path-format=absolute --git-common-dir)".Trim()
    $script = Join-Path (Split-Path (Split-Path $git)) "house-style-video\narrate\narrate.py"
    if (-not (Test-Path $script)) { Unusable "clips need the house-style-video repo beside this one. No file $script" }
    (Resolve-Path $script).Path
}

# One narration step. What it prints comes through here, so an elevated run shows it too. Throws when it fails.
function Invoke-Narrate([string]$Script, [string]$Step, [string]$Name, [string]$Take) {
    $clip = Join-Path $script:Repo "tests\e2e\media\clips\$Name.json"
    $ErrorActionPreference = "Continue"   # 5.1 makes a native program's stderr an error
    $env:PYTHONUNBUFFERED = "1"
    $env:PYTHONUTF8 = "1"
    # narrate.py is written for Git Bash (sh, ssh, sed). An elevated run has a plain Windows PATH, without them.
    $gitRoot = Split-Path (Split-Path (Split-Path "$(git --exec-path)".Trim()))
    $path = $env:PATH
    try {
        $env:PATH = "$gitRoot\usr\bin;$path"
        & python $Script $Step $clip $Take 2>&1 | ForEach-Object { Say "  $_" }
        if ($LASTEXITCODE) { throw "narrate.py $Step failed (exit $LASTEXITCODE)" }
    }
    finally { $env:PATH = $path }
}

# Narrates one good take and puts it on the site. Unless every step works (a failure or Ctrl+C), the clip's files go
# back as they were, so it stays stale and the next run does it again. Returns what to tell at the end.
function Publish-Clip($Take, [string]$Narrate, [bool]$NoPublish) {
    $name = $Take.Name
    $data = Join-Path $script:Repo "docs-site\src\data"
    $listing = Join-Path $data "videos.json"
    $files = (Join-Path $data "media.json"), $listing, (Join-Path $script:Repo "docs-site\src\assets\videos\$name.webp")
    $before = @{}
    foreach ($f in $files) { if (Test-Path $f) { $before[$f] = [IO.File]::ReadAllBytes($f) } }
    $old = (Get-Content $listing -Raw -Encoding UTF8 | ConvertFrom-Json) | Where-Object slug -eq $name | ForEach-Object youtubeId
    $narrated = Join-Path $Take.Work "house-style-$name\narrated"
    $done = $false
    $why = ""
    try {
        Complete-Clip $Take
        $steps = "make", "upload", "link"
        if (-not $NoPublish) { $steps += "publish" }
        foreach ($step in $steps) {
            Say "${name}: $step"
            $doing = [Diagnostics.Stopwatch]::StartNew()
            Invoke-Narrate $Narrate $step $name $Take.Work
            Add-Timing "narrate $step $name" (Get-Seconds $doing)
        }
        $done = $true
    }
    catch { $why = $_.Exception.Message }
    finally {
        if (-not $done) {
            foreach ($f in $files) {
                if ($before.ContainsKey($f)) { [IO.File]::WriteAllBytes($f, $before[$f]) } else { Remove-Item $f -ErrorAction SilentlyContinue }
            }
        }
    }
    if (-not $done) {
        $id = Join-Path $narrated "video-id"
        $left = if (Test-Path $id) { " The upload $((Get-Content $id -Raw).Trim()) is on YouTube and not used." } else { "" }
        return [pscustomobject]@{ Ok = $false; Lines = @("FAILED $name. $why.$left Take folder $($Take.Work)") }
    }
    $new = (Get-Content (Join-Path $narrated "video-id") -Raw).Trim()
    $lines = @("$name is now video $new ($(if ($NoPublish) { 'Private' } else { 'Public' }))")
    if ($old) { $lines += "  it replaces video $old, which is still on YouTube as it was" }
    $lines += "  look at $(Join-Path $narrated 'check.png')"
    [pscustomobject]@{ Ok = $true; Lines = $lines }
}

# Whether this checkout changes what the plugin shows, against where it left main.
function Test-BranchChangesSource {
    $ErrorActionPreference = "Continue"
    $base = git -C $script:Repo merge-base HEAD origin/main 2>$null
    if (-not $base) { return $false }
    git -C $script:Repo diff --quiet "$base" -- src styleguide 2>$null
    $LASTEXITCODE -eq 1
}

# Every stale screenshot and clip, from retake to published video.
function Invoke-DocsUpdate($Cli) {
    $arguments = @("stale", "--json")
    if ($Cli.Only.Count) { $arguments += "--only", ($Cli.Only -join ",") }
    $stale = @(ConvertFrom-Json -InputObject ((Invoke-Media $arguments) -join "`n") | ForEach-Object { $_ })
    # Frame-only staleness is retaken once, on main's state, not on every branch that causes it. -Only takes it anyway.
    if (-not $Cli.Only.Count -and (Test-BranchChangesSource)) {
        $later = @($stale | Where-Object { $_.frameOnly })
        if ($later.Count) { Say "left for main after merge, only the frame is stale: $(@($later | ForEach-Object name) -join ', ')" }
        $stale = @($stale | Where-Object { -not $_.frameOnly })
    }
    $shots = @($stale | Where-Object { $_.kind -eq "shot" } | ForEach-Object name)
    $clips = @($stale | Where-Object { $_.kind -eq "clip" } | ForEach-Object name)
    if (-not ($shots.Count + $clips.Count)) { Say "every screenshot and clip asked for is current"; return 0 }
    foreach ($item in $stale) { Say "$($item.kind) $($item.name): $($item.reasons -join ', ')" }
    if ($Cli.DryRun) {
        if ($shots.Count) { Say "would retake $($shots.Count) screenshots: $($shots -join ', ')" }
        if ($clips.Count) { Say "would retake, narrate, upload, link$(if (-not $Cli.NoPublish) { ' and publish' }) $($clips.Count) clips: $($clips -join ', ')" }
        return 0
    }
    $narrate = if ($clips.Count) { Get-NarrateScript }   # before the VM, so a missing repo fails in a second

    $takes = @()
    if ($shots.Count) { $takes += New-Take "shots" $shots }
    foreach ($c in $clips) { $takes += New-Take "clip" @($c) }
    Invoke-DocsTakes $Cli $takes ([bool]$Cli.Record)

    $failed = 0
    $report = @()
    foreach ($take in $takes) {
        if ($take.Mode -eq "shots") {
            Complete-Shots $take
            if ($take.Code) { $failed += $take.Code; $report += "FAILED $($take.Code) screenshots. See <name>-failed.png in $(Join-Path $take.Work 'raw')" }
        }
        elseif ($take.Code) { $failed++; $report += "FAILED $($take.Name). The recording failed, see $(Join-Path $take.Work 'raw')" }
        else {
            $done = Publish-Clip $take $narrate ([bool]$Cli.NoPublish)
            if (-not $done.Ok) { $failed++ }
            $report += $done.Lines
        }
    }

    Say ""
    if ($shots.Count) {
        $changed = @(git -C $script:Repo status --porcelain -- docs-site/src/assets/screenshots | ForEach-Object { $_.Substring(3) })
        Say "screenshots retaken: $($shots.Count). Files that changed, look at each:"
        foreach ($f in $changed) { Say "  $(Join-Path $script:Repo $f.Replace('/', '\'))" }
        if (-not $changed.Count) { Say "  none" }
    }
    foreach ($line in $report) { Say $line }
    Say "then commit the changes under docs-site\src"
    $failed
}

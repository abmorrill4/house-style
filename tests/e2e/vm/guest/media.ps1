# Takes the screenshots, or records one clip, in the desktop session. $a.plan is media.mjs's plan as JSON text, $a.mode is
# "shots" or "clip", $a.record lets AI requests with no saved answer reach the gateway (HOUSESTYLE_TEST_BIFROST_* set).
# Raw captures go to C:\hsvm\out\media; the host crops and files them.
$ErrorActionPreference = "Stop"
Remove-TypeData System.Array -ErrorAction SilentlyContinue   # else 5.1 writes rectangles as {value, Count}
if (-not (Get-Module FlareE2E)) { throw "The tree isn't on the guest." }
$media = "$Tree\tests\e2e\media"
Import-Module "$media\Input.psm1" -Force -DisableNameChecking
Import-Module "$media\Steps.psm1" -Force -DisableNameChecking
$plan = $a.plan | ConvertFrom-Json
$out = "$HsRoot\out\media"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null
$recordings = "$media\ai-recordings"
$docs = "C:\Docs"   # short and clean: this path can show on screen
$marker = "$docs\.housestyle-docs"
$dummyKey = "sk-ant-docs-not-a-real-key"
# Flare signs tracked changes with this name and these initials, and they show on screen.
$reviewKey = "HKCU:\Software\MadCap Software\Shared\Review"
$captureName, $captureInitials = "Writer", "WR"
$reviewNow = Get-ItemProperty $reviewKey -ErrorAction SilentlyContinue
# A run that was killed leaves the capture's own values behind. They aren't the originals, so restoring removes them.
$nameWas = "$($reviewNow.UserName)"
if ($nameWas -ceq $captureName) { $nameWas = "" }
$initialsWas = "$($reviewNow.Initials)"
if ($initialsWas -ceq $captureInitials) { $initialsWas = "" }

# Only while Flare is closed: it reads them as it starts and writes them as it closes.
function Set-ReviewUser([string]$Name, [string]$Initials) {
    if (-not (Test-Path $reviewKey)) { New-Item $reviewKey -Force | Out-Null }
    foreach ($v in @{ UserName = $Name; Initials = $Initials }.GetEnumerator()) {
        if ($v.Value) { Set-ItemProperty $reviewKey $v.Key $v.Value } else { Remove-ItemProperty $reviewKey $v.Key -ErrorAction SilentlyContinue }
    }
}

function Protect-Key([string]$Key) {
    Add-Type -AssemblyName System.Security
    [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($Key), [Text.Encoding]::UTF8.GetBytes("FlareAI.v1"), [Security.Cryptography.DataProtectionScope]::CurrentUser))
}

function Remove-Docs {
    if (-not (Test-Path $docs)) { return }
    if (-not (Test-Path $marker)) { throw "$docs exists and isn't this tool's. Remove it first." }
    # Flare's helpers can hold a project database for a moment after it closes.
    foreach ($try in 1..30) {
        try { Remove-Item $docs -Recurse -Force; return }
        catch { if ($try -eq 30) { throw }; Start-Sleep 1 }
    }
}

# A fresh C:\Docs and Flare on it, set up as the shot's setup says.
function Start-Setup($Setup) {
    try { Set-TrackChanges $false } catch { }
    Stop-FlareE2E
    Get-Process Flare -ErrorAction SilentlyContinue | Stop-Process -Force -PassThru | Wait-Process -Timeout 30
    Remove-Docs
    New-Item -ItemType Directory -Force $docs | Out-Null
    Set-Content $marker "made by tests\e2e\vm\guest\media.ps1"
    Copy-Item "$media\seed\Old style guide.pdf" $docs
    $fixture = "$HsRoot\docs-fixture"
    Remove-Item $fixture -Recurse -Force -ErrorAction SilentlyContinue
    Copy-Item "$Tree\corpus\DigitalBanking" $fixture -Recurse
    Copy-Item "$media\seed\schedule-a-payment.htm" "$fixture\Content\billpay"

    $has = { param($n) [bool]$Setup.PSObject.Properties[$n] }
    $settings = @{ AutoUpdate = $false; AiOff = $true }
    if ($Setup.ai -ne "off") { $settings.AiOff = $false }
    # "nokey" is for the Settings window, which would try a made-up key and show that it was rejected.
    if ($Setup.ai -in "key", "replay") { $settings.ProtectedApiKey = Protect-Key $dummyKey }
    if ($Setup.ai -eq "replay") {
        if (-not ("ReplayGateway" -as [type])) { Add-Type -Path "$media\ReplayGateway.cs" -ReferencedAssemblies System, System.Web.Extensions }
        $mode = "replay"; $upstream = ""
        if ($a.record) {
            if (-not $env:HOUSESTYLE_TEST_BIFROST_URL -or -not $env:HOUSESTYLE_TEST_BIFROST_KEY) { throw "-Record needs the gateway key." }
            $mode = "record"; $upstream = $env:HOUSESTYLE_TEST_BIFROST_URL
            $settings.ProtectedApiKey = Protect-Key $env:HOUSESTYLE_TEST_BIFROST_KEY
        }
        elseif (-not (Test-Path "$recordings\*.body")) { throw "No saved AI answers yet. Run once with -Record." }
        [ReplayGateway]::Stop()
        [ReplayGateway]::Start(18080, $mode, $recordings, $upstream)
        $settings.Provider = 1; $settings.BaseUrl = "http://127.0.0.1:18080"
    }
    if (& $has "guide") {
        $guide = "$docs\Team Style Guide"
        Copy-Item "$Tree\styleguide" $guide -Recurse
        Remove-Item "$guide\Content\Resources\StyleGuide\Google" -Recurse -Force
        $settings.StyleLayers = $guide
        if (& $has "owner") { New-Item -ItemType Directory -Force "$guide\FlareAI" | Out-Null; Set-Content "$guide\FlareAI\owners.txt" "factory" }
    }
    if (& $has "request") {
        $settings.FeedbackFolder = "$docs\Team Feedback"
        New-Item -ItemType Directory -Force "$docs\Team Feedback\requests" | Out-Null
        $request = Get-Content "$media\seed\request.json" -Raw
        Set-Content "$docs\Team Feedback\requests\$(($request | ConvertFrom-Json).Id).json" $request -Encoding UTF8
    }
    Set-ReviewUser $captureName $captureInitials
    $script:Run = Start-FlareE2E -Fixture $fixture -Folder "DigitalBanking" -RunDir $docs -Force -Settings $settings -HideFirstTimeNotes
    Start-Sleep 3
    Close-EmptyPane
}

function Assert-NoMisses {
    if (("ReplayGateway" -as [type]) -and [ReplayGateway]::Misses) { throw "The AI asked for something with no saved answer. Run again with -Record." }
}

# Long enough to read the caption that is up.
function Wait-Caption {
    if ($script:caption) {
        $need = 1.0 + 0.42 * @($script:caption.Text -split '\s+').Count   # a calm reading pace, and room for a voice later
        $left = $script:caption.At + $need - (Get-TakeSeconds)
        if ($left -gt 0) { Start-Sleep -Milliseconds ([int]($left * 1000)) }
    }
}

$failed = 0
try {
    Set-Screen $plan.screen[0] $plan.screen[1]
    if ($a.mode -eq "shots") {
        Set-InputPace
        $alive = $false
        foreach ($shot in $plan.items) {
            $watch = [Diagnostics.Stopwatch]::StartNew()
            try {
                if ($shot.setup) { $alive = $false; Start-Setup $shot.setup; $alive = $true }
                elseif (-not $alive) { throw "the shot it continues failed" }
                foreach ($step in $shot.steps) { Invoke-Step $step }
                # Off to a corner, so no tooltip or highlight shows, unless a menu is what the shot is of.
                if (-not $shot.crop.PSObject.Properties["menus"]) { Move-Pointer ($plan.screen[0] - 2) 400 }
                Start-Sleep 1
                Assert-NoMisses
                $rects = Get-CropRects $shot.crop
                $screen = Save-Screen "$out\$($shot.name).png"
                ConvertTo-Json -InputObject @{ rects = $rects; screen = $screen } -Depth 4 | Set-Content "$out\$($shot.name).json"
                "ok   $($shot.name) ($([int]$watch.Elapsed.TotalSeconds)s)"
            }
            catch {
                $failed++; $alive = $false
                "FAIL $($shot.name): $($_.Exception.Message)"
                $null = Save-Screen "$out\$($shot.name)-failed.png"
            }
        }
    }
    else {
        $clip = @($plan.items)[0]
        $watch = [Diagnostics.Stopwatch]::StartNew()
        try {
            Start-Setup $clip.setup
            Set-InputPace
            foreach ($step in $clip.prepare) { Invoke-Step $step }
            Move-Pointer ([int]($plan.screen[0] / 2)) ([int]($plan.screen[1] * 0.6))
            Set-InputPace -Human
            $script:caption = $null
            Start-Take $out "$HsRoot\tools\ffmpeg.exe"
            try {
                foreach ($step in $clip.steps) {
                    if ($step.PSObject.Properties["caption"]) {
                        Wait-Caption
                        Write-TakeEvent "caption" $step.caption
                        $script:caption = @{ Text = $step.caption; At = (Get-TakeSeconds) }
                    }
                    Invoke-Step $step
                    if ($step.PSObject.Properties["poster"]) { Write-TakeEvent "poster" }
                }
                Wait-Caption
                Start-Sleep 1
                Assert-NoMisses
            }
            finally { Stop-Take }
            "ok   $($clip.name) ($([int]$watch.Elapsed.TotalSeconds)s)"
        }
        catch {
            $failed++
            "FAIL $($clip.name): $($_.Exception.Message)"
            $null = Save-Screen "$out\$($clip.name)-failed.png"
        }
    }
}
finally {
    try { Set-TrackChanges $false } catch { }
    # A Flare that won't stop must not skip the rest.
    try { Stop-FlareE2E } catch { Write-Host "($($_.Exception.Message))" }
    try { Get-Process Flare -ErrorAction SilentlyContinue | Stop-Process -Force -PassThru | Wait-Process -Timeout 30 }
    catch { Write-Host "($($_.Exception.Message))" }
    Set-ReviewUser $nameWas $initialsWas
    if ("ReplayGateway" -as [type]) { [ReplayGateway]::Stop() }
    try { Remove-Docs } catch { Write-Host "($($_.Exception.Message))" }
    Restore-Screen
}
exit $failed

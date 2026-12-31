# Drives real Flare for end-to-end checks. Flare's own UI (trial dialog, ribbon) through UI Automation (FlaUI); the
# issues pane and House Style's dialogs through the plugin's E2E hook (src/FlareAI.Flare/E2EHook.cs), which Flare turns
# on when it starts with HOUSESTYLE_E2E_DIR set. Windows PowerShell 5.1.
Set-StrictMode -Version 2
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "..\..\scripts\FlareApp.ps1")
. (Join-Path $PSScriptRoot "Reuse.ps1")

# FlaUI, restored from NuGet by flaui\FlaUI.Deps.csproj on first use. Unlike the UI Automation client in .NET
# Framework, its calls time out, so an unresponsive Flare fails a call instead of blocking the run.
$flaui = Join-Path $PSScriptRoot "flaui\bin"
$deps = Join-Path $PSScriptRoot "flaui\FlaUI.Deps.csproj"
$dll = Join-Path $flaui "FlaUI.UIA3.dll"
if (-not (Test-Path $dll) -or (Get-Item $deps).LastWriteTime -gt (Get-Item $dll).LastWriteTime) {   # missing, or the version changed
    dotnet build $deps -c Release -o $flaui -nologo -v q | Out-Host
    if ($LASTEXITCODE) { throw "Couldn't restore FlaUI (dotnet build tests\e2e\flaui\FlaUI.Deps.csproj)." }
}
foreach ($d in "Interop.UIAutomationClient", "FlaUI.Core", "FlaUI.UIA3") { Add-Type -Path (Join-Path $flaui "$d.dll") }
$script:Auto = New-Object FlaUI.UIA3.UIA3Automation
$script:Auto.ConnectionTimeout = [TimeSpan]::FromSeconds(5)
$script:Auto.TransactionTimeout = [TimeSpan]::FromSeconds(10)
$script:Cf = $script:Auto.ConditionFactory
$script:CT = [FlaUI.Core.Definitions.ControlType]
$script:Run = $null

# A Flare UI thread blocked this long counts as hung (the plugin's E2E hook writes heartbeat.json from it every second).
$script:HeartbeatSeconds = 60

# Where a test's time goes, for results.json: Flare's starts by phase, and the time spent in Wait-Until (the outermost
# wait only, so a wait inside a wait counts once). Run-FlareE2E resets it before each test.
$script:Timing = $null
$script:WaitDepth = 0
$script:Replaying = $false
$script:Recording = $null

# Keeping one Flare across tests is on when the runner names the note file ($env:HOUSESTYLE_E2E_KEPT). Per test: how
# often it started Flare, whether its Flare may be kept, whether it got the kept one, and why not.
$script:Starts = 0
$script:Keepable = $false
$script:Reused = $false
$script:RestartReason = $null
$script:KeptFixture = $null

# Recorded AI requests this test asked for, over all its Flare starts.
$script:Asked = @{}

function Reset-E2ETiming {
    $script:Asked = @{}
    $script:Timing = [ordered]@{ launches = 0; readySeconds = 0.0; projectSeconds = 0.0; maximizeSeconds = 0.0; resetSeconds = 0.0; waitSeconds = 0.0; waits = 0 }
    $script:WaitDepth = 0
    $script:Starts = 0
    $script:Keepable = $false
    $script:Reused = $false
    $script:RestartReason = $null
}
Reset-E2ETiming
. (Join-Path $PSScriptRoot "vm\guest\flare-state.ps1")

function Get-E2ETiming {
    $t = [ordered]@{}
    foreach ($k in $script:Timing.Keys) { $t[$k] = [Math]::Round($script:Timing[$k], 1) }
    $t
}

# Requests the run's recorded AI answers didn't have. 0 when the run isn't replaying.
function Get-E2EReplayMisses { if ($script:Replaying) { [ReplayGateway]::Misses } else { 0 } }

<# Where runs go: E:\HouseStyle\e2e on the dev PC, C:\HouseStyle\e2e in a test VM (no E: there). #>
function Get-E2ERoot { if (Test-Path "E:\") { "E:\HouseStyle\e2e" } else { "$env:SystemDrive\HouseStyle\e2e" } }

<# Throws when the plugin is up but Flare's UI thread has stopped answering, naming the windows it had open. #>
function Assert-Heartbeat {
    if (-not ($script:Run -and $script:Run.PSObject.Properties["ProjectOpen"])) { return }
    if (-not (Get-Process Flare -ErrorAction SilentlyContinue)) { throw "Flare exited (crashed or closed) during the test." }
    $f = Join-Path $script:Run.Hook "heartbeat.json"
    if (-not (Test-Path $f)) { return }   # a plugin build without the heartbeat
    $age = ((Get-Date) - (Get-Item $f).LastWriteTime).TotalSeconds
    if ($age -lt $script:HeartbeatSeconds) { return }
    $open = try { ((Get-Content $f -Raw | ConvertFrom-Json).windows) -join "; " } catch { "unknown" }
    throw "Flare's UI thread stopped responding: no heartbeat for $([int]$age)s (open windows: $open)"
}

function Wait-Until([scriptblock]$Test, [int]$Seconds = 60, [string]$What = "condition") {
    $deadline = (Get-Date).AddSeconds($Seconds)
    $last = $null
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $script:WaitDepth++
    try {
    while ((Get-Date) -lt $deadline) {
        Assert-Heartbeat
        # A UI Automation call that times out or finds its element gone is "not yet", not a failure.
        try { $r = & $Test; $last = $null }
        catch {
            # PowerShell wraps a .NET method's exception: look at the inner one too.
            $types = "$($_.Exception.GetType().FullName) $(if ($_.Exception.InnerException) { $_.Exception.InnerException.GetType().FullName })"
            if ($types -notmatch 'COMException|Timeout|ElementNotAvailable|FlaUI\.') { throw }
            $r = $null; $last = $_.Exception.Message
        }
        if ($r) { return $r }
        Start-Sleep -Milliseconds 300
    }
    throw "Timed out after ${Seconds}s waiting for $What$(if ($last) { " (last UI Automation error: $last)" })"
    }
    finally {
        $script:WaitDepth--
        if ($script:WaitDepth -eq 0) { $script:Timing.waitSeconds += $watch.Elapsed.TotalSeconds; $script:Timing.waits++ }
    }
}

function Get-FlareWindow([string]$Name) {
    # Any Flare process: on a fresh install the licensing wizard runs in a child Flare.exe, and Start-FlareE2E closes
    # every other Flare before it starts, so they are all this run's.
    $desktop = $script:Auto.GetDesktop()
    $wins = foreach ($p in @(Get-Process Flare -ErrorAction SilentlyContinue)) { @($desktop.FindAllChildren($script:Cf.ByProcessId($p.Id))) }
    if ($Name) { return @($wins | Where-Object { $_.Name -eq $Name })[0] }
    # Flare has several top-level windows (floating editors, toasts): the main one is "<project> - MadCap Flare …".
    return @($wins | Where-Object { $_.Name -like "* - MadCap Flare*" })[0]
}

<# Flare starts from the window layout in flare-layout.panelayoutwpf (the explorers on the left, documents in the middle,
   no Dynamic Help), whatever layout the last session left. Only while Flare is closed: it reads the layout as it starts.
   The folder is Flare 22's. #>
function Set-FlareLayout {
    $dir = Join-Path $env:APPDATA "MadCap Software\Flare\CatapultMdiEditor\PaneLayoutsWpf v.9\Flare"
    New-Item -ItemType Directory -Force $dir | Out-Null
    Copy-Item (Join-Path $PSScriptRoot "flare-layout.panelayoutwpf") (Join-Path $dir "Default.panelayoutwpf") -Force
    $ui = "HKCU:\Software\MadCap Software\Flare\CatapultMdiEditor\UI"
    if (-not (Test-Path $ui)) { New-Item $ui -Force | Out-Null }
    Set-ItemProperty $ui -Name PaneConfiguration -Value Default   # not a named layout someone saved
}

<#
.SYNOPSIS Starts Flare on a fresh copy of a fixture project, with the plugin isolated in its own settings folder.
.PARAMETER Fixture  A Flare project folder (copied; the original is never touched).
.PARAMETER Folder   The name of the copy's folder, for a test that needs spaces or non-ASCII letters in the project path.
.PARAMETER Ai       Turn AI review on (needs ANTHROPIC_API_KEY, from the environment or the repo's .env, or HOUSESTYLE_TEST_BIFROST_KEY and HOUSESTYLE_TEST_BIFROST_URL for the gateway).
.PARAMETER Force    Close a Flare that is already running (its unsaved work is lost).
.PARAMETER RunDir   The run's folder instead of a new one under the E2E root, for a short path that can show in a screenshot. It
                    must not hold an earlier run.
.PARAMETER Settings More plugin settings for this run (for example StyleLayers, to point at a team guide).
.PARAMETER Fresh    This test needs a Flare started for it (it is about startup, moves or floats windows, can crash Flare,
                    or needs something only a start reads), and it is not kept for the next test.
.PARAMETER Recording A folder of recorded AI answers for this test. When it exists the run replays it and calls no model. When
                    HOUSESTYLE_E2E_RECORD is set (vm.ps1 test -Record) the answers are recorded again, through the gateway. With
                    neither, the run calls the live model.
#>
function Start-FlareE2E {
    param([Parameter(Mandatory)][string]$Fixture, [switch]$Ai, [switch]$Force, [hashtable]$Settings = @{}, [string]$Folder = "project", [string]$RunDir = "", [switch]$HideFirstTimeNotes, [string]$Recording = "", [switch]$Fresh)
    Stop-E2EReplay
    # A release check asks the live model (Run-FlareE2E -Live), unless the test says it can only be replayed.
    if ($env:HOUSESTYLE_E2E_LIVE) { $Recording = "" }
    $script:Starts++
    # A test that starts Flare a second time wants a restart, and what it leaves isn't kept.
    $script:Keepable = [bool]($env:HOUSESTYLE_E2E_KEPT -and $script:Starts -eq 1 -and -not $Fresh -and $Folder -eq "project" -and -not $RunDir)
    $replayKey = $null
    if ($Recording -and -not $env:HOUSESTYLE_E2E_RECORD -and -not (Test-Path -LiteralPath $Recording)) {
        throw "No recorded AI answers in $Recording. Record them: vm.ps1 test -Test <name> -Record"
    }
    if ($Ai -and $Recording) {
        $Settings = Start-E2EReplay $Recording $Settings
        $replayKey = if ($env:HOUSESTYLE_E2E_RECORD) { $env:HOUSESTYLE_TEST_BIFROST_KEY } else { "sk-replay-not-a-real-key" }
    }
    # A run with only the Bifrost key (a factory branch on the Flare VM) sends every AI test through the gateway.
    $Bifrost = -not $replayKey -and $Ai -and -not $env:ANTHROPIC_API_KEY -and $env:HOUSESTYLE_TEST_BIFROST_KEY
    if ($Bifrost) {
        if (-not $env:HOUSESTYLE_TEST_BIFROST_URL -or -not $env:HOUSESTYLE_TEST_BIFROST_KEY) { throw "-Bifrost needs HOUSESTYLE_TEST_BIFROST_URL and HOUSESTYLE_TEST_BIFROST_KEY." }
        $Ai = $true
        # A test that names its own provider (Provider = 2 with ProviderId and a gateway BaseUrl) gets the gateway key there.
        $Settings = $Settings.Clone()
        if (-not $Settings.ContainsKey('Provider')) {
            $Settings.Provider = 1   # LlmProvider.Bifrost
            if (-not $Settings.ContainsKey('BaseUrl')) { $Settings.BaseUrl = $env:HOUSESTYLE_TEST_BIFROST_URL }
            # The tests run on Luna. One that asserts something about a Claude model names it in -Settings, and one about the default model leaves the names blank.
            foreach ($k in 'Model', 'FastModel', 'DeepModel') { if (-not $Settings.ContainsKey($k)) { $Settings[$k] = 'openai/gpt-6-luna' } }
        }
    }
    # The AI key the run needs. It goes into the settings file below, protected the way Settings protects it:
    # the plugin reads no key from anywhere else.
    $aiKey = $null
    if ($replayKey) { $aiKey = $replayKey }
    elseif ($Bifrost) { $aiKey = $env:HOUSESTYLE_TEST_BIFROST_KEY }
    elseif ($Ai) {
        $aiKey = $env:ANTHROPIC_API_KEY
        if (-not $aiKey) {
            # The repo's .env: this checkout's, else the main checkout's (worktrees don't have one).
            $repo = Split-Path (Split-Path $PSScriptRoot)
            $main = Split-Path (git -C $repo rev-parse --path-format=absolute --git-common-dir)
            foreach ($f in (Join-Path $repo ".env"), (Join-Path $main ".env")) {
                if (-not (Test-Path $f)) { continue }
                foreach ($line in Get-Content $f) { if ($line -match '^\s*ANTHROPIC_API_KEY\s*=\s*"?(.*?)"?\s*$') { $aiKey = $Matches[1] } }
                if ($aiKey) { break }
            }
        }
        if (-not $aiKey) { throw "-Ai needs ANTHROPIC_API_KEY (in the shell or in .env), or HOUSESTYLE_TEST_BIFROST_KEY and HOUSESTYLE_TEST_BIFROST_URL. vm.ps1 test can also use the gateway key kept on this PC." }
    }
    $protectedKey = $null
    if ($aiKey) {
        Add-Type -AssemblyName System.Security
        $protectedKey = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($aiKey), [Text.Encoding]::UTF8.GetBytes("FlareAI.v1"), [Security.Cryptography.DataProtectionScope]::CurrentUser))
    }

    # Setup already done and the tour already offered, so no first-run dialogs; AI per -Ai.
    $base = @{ AiOff = (-not $Ai); WriteDiagnostics = $true; LiveCheck = $false }
    if ($protectedKey) {
        $base.ProtectedApiKey = $protectedKey
        if (-not $Bifrost) { $base.Provider = 0; $base.BaseUrl = "https://api.anthropic.com" }   # LlmProvider.AnthropicDirect: a new install starts on OpenAI
    }
    foreach ($k in $Settings.Keys) { $base[$k] = $Settings[$k] }   # -Settings wins, so a run can turn AI or linting as you type back on
    $onboarding = @{ FirstStart = (Get-Date).ToUniversalTime().ToString("o"); TourOffered = $true; ChecklistHidden = $true; ProjectLinted = $true }
    if ($HideFirstTimeNotes) { $onboarding.NotesShown = @(0, 1) }   # docs captures: no tip over a recording

    $script:KeptFixture = "$(Resolve-Path $Fixture)"
    if ($env:HOUSESTYLE_E2E_KEPT) {
        if ($script:Keepable) {
            $kept = Resume-FlareE2E $script:KeptFixture $base $onboarding ([bool]$Ai)
            if ($kept) { return $kept }
        }
        elseif ($script:Starts -eq 1) { $script:RestartReason = "the test asks for its own Flare" }
        Remove-Item -LiteralPath $env:HOUSESTYLE_E2E_KEPT -ErrorAction SilentlyContinue
    }
    $script:Run = $null
    $running = Get-Process Flare -ErrorAction SilentlyContinue
    if ($running) {
        if (-not $Force) { throw "Flare is running. Close it, or pass -Force to close it (unsaved work is lost)." }
        Stop-FlareForRestore
    }
    # On the test VM, a test's first Flare starts from Flare's recorded settings, whatever the one before left behind.
    # Only now that no Flare is running: it would hold the files, and write its own settings back when it exits.
    if ($script:Starts -eq 1 -and $env:HOUSESTYLE_E2E_BASELINE) { Restore-FlareState $env:HOUSESTYLE_E2E_BASELINE }
    $flare = Get-FlareAppDir -EnvFile (Join-Path $PSScriptRoot "..\..\.env")
    if (-not $flare) { throw "Flare isn't installed." }
    if (-not (Test-Path (Join-Path $flare "Plugins\FlareAI\FlareAI.Flare.dll"))) {
        throw "House Style isn't installed in the Flare that would start ($flare). Run scripts\install-plugin.ps1. To use another Flare, set FLARE_ROOT for both."
    }
    $flare = Join-Path $flare "Flare.exe"
    $dir = if ($RunDir) { $RunDir } else { Join-Path (Get-E2ERoot) (Get-Date -Format "yyyyMMdd-HHmmss") }
    if ($RunDir -and ((Test-Path (Join-Path $dir "hook")) -or (Test-Path (Join-Path $dir $Folder)))) { throw "$dir holds an earlier run." }
    $hook = Join-Path $dir "hook"
    $appdata = Join-Path $hook "appdata"
    New-Item -ItemType Directory -Force $appdata | Out-Null
    Copy-Item $Fixture (Join-Path $dir $Folder) -Recurse
    $flprj = Get-ChildItem (Join-Path $dir $Folder) -Filter *.flprj | Select-Object -First 1

    $base | ConvertTo-Json | Set-Content (Join-Path $appdata "settings.json")
    $onboarding | ConvertTo-Json | Set-Content (Join-Path $appdata "onboarding.json")
    # Flare loads a plugin only when it is turned on for this user.
    $key = "HKCU:\Software\MadCap Software\Flare\Plugins\House Style"
    New-Item $key -Force | Out-Null
    New-ItemProperty $key -Name Activated -Value True -PropertyType String -Force | Out-Null
    # A fresh install asks for its UI language at start until this is set (its OK button can't be automated).
    New-ItemProperty "HKCU:\Software\MadCap Software\Flare" -Name RunSelectLanguageUIOnStartup -Value False -PropertyType String -Force | Out-Null

    Set-FlareLayout
    $env:HOUSESTYLE_E2E_DIR = $hook
    $launched = Get-Date
    try { $proc = Start-Process $flare -ArgumentList "`"$($flprj.FullName)`"" -PassThru }
    finally {
        Remove-Item Env:HOUSESTYLE_E2E_DIR
    }
    $script:Run = [pscustomobject]@{ Ai = [bool]$Ai; Dir = $dir; Hook = $hook; AppData = $appdata; Project = (Join-Path $dir $Folder); Process = $proc; Next = 1 }

    # Trial copies show the licensing wizard at every start: continue in trial mode.
    $readyFile = Join-Path $hook "ready.json"
    $wiz = Wait-Until { $w = Get-FlareWindow "Licensing Wizard"; if ($w) { $w } elseif (Test-Path $readyFile) { "licensed" } } 120 "the licensing wizard or House Style to start"
    if ($wiz -ne "licensed") {
        $finish = Wait-Until { $wiz.FindFirstDescendant($script:Cf.ByAutomationId("mFinish")) } 15 "the licensing wizard's Finish button"
        # Under UIA3 a WinForms click runs inside the call, so a slow licence check can time it out after the click
        # happened, or the wizard's process exits under it. The ready.json wait below decides either way.
        try { $finish.Patterns.Invoke.Pattern.Invoke() } catch { Write-Host "   (licensing wizard Finish: $($_.Exception.Message))" }
    }
    $ready = Wait-Until { Test-Path (Join-Path $hook "ready.json") } 120 "House Style to start in Flare (is the plugin installed and turned on?)"
    $script:Run | Add-Member PluginReady (Get-Date)   # Run-FlareE2E: after this, every failure is the plugin's (a test failure)
    $script:Timing.launches++
    $script:Timing.readySeconds += ($script:Run.PluginReady - $launched).TotalSeconds
    $script:Run | Add-Member Version ((Get-Content (Join-Path $hook "ready.json") | ConvertFrom-Json).version)
    Wait-Until { $w = Get-FlareWindow; $w -and $w.Name -like "$($flprj.Name)*" } 120 "the project to open" | Out-Null
    $script:Run | Add-Member FlareStartSeconds ([int]((Get-Date) - $launched).TotalSeconds)
    $script:Timing.projectSeconds += ((Get-Date) - $script:Run.PluginReady).TotalSeconds
    $maximizing = [Diagnostics.Stopwatch]::StartNew()
    Set-E2EMaximized
    $script:Timing.maximizeSeconds += $maximizing.Elapsed.TotalSeconds
    $script:Run | Add-Member WindowState $(try { "$((Get-FlareWindow).Patterns.Window.Pattern.WindowVisualState.Value)" } catch { $null })
    # The size this 5.1 process sees: it is DPI-unaware, so a scaled desktop reports the scaled size.
    $resolution = try { Add-Type -AssemblyName System.Windows.Forms; $b = [System.Windows.Forms.SystemInformation]::VirtualScreen; "$($b.Width)x$($b.Height)" } catch { $null }
    $script:Run | Add-Member -MemberType NoteProperty -Name Resolution -Value $resolution -Force
    # The House Style pane opens on the first lint: Wait-PaneDone fills in its size.
    $script:Run | Add-Member -MemberType NoteProperty -Name PaneWidth -Value $null -Force
    $script:Run | Add-Member -MemberType NoteProperty -Name PaneHeight -Value $null -Force
    $script:Run | Add-Member Replay ([bool]($script:Replaying -and -not $env:HOUSESTYLE_E2E_RECORD))
    $script:Run | Add-Member ProjectOpen (Get-Date)   # the heartbeat is checked from here: opening a project may block the UI thread
    return $script:Run
}

function Set-E2EMaximized {
    # Writers work with Flare maximized: do the same, and wait until it reads Maximized. A modal notice of Flare's own
    # (an update offer) refuses the call while it is up, so ask again until it is gone.
    $script:windowState = $null
    try {
        Wait-Until {
            $w = Get-FlareWindow
            if ($w) {
                $script:windowState = "$($w.Patterns.Window.Pattern.WindowVisualState.Value)"
                if ($script:windowState -eq "Maximized") { $true }
                else {
                    try { $w.Patterns.Window.Pattern.SetWindowVisualState([FlaUI.Core.Definitions.WindowVisualState]::Maximized) }
                    catch { Write-Host "   (maximizing Flare: $($_.Exception.Message))" }
                }
            }
        } 30 "Flare to be maximized" | Out-Null
    } catch { throw "Flare didn't maximize within 30 seconds (window state: $script:windowState)." }
}

# The Flare the test before left running, put back to how a start leaves it: nothing open, the project as the fixture,
# the plugin's settings this test's and its memory empty. Returns nothing, with $script:RestartReason saying why, when it
# can't be shown to be that; the caller then starts Flare.
function Resume-FlareE2E([string]$Fixture, [hashtable]$Base, [hashtable]$Onboarding, [bool]$Ai) {
    $kept = Read-E2EKept $env:HOUSESTYLE_E2E_KEPT
    if (-not $kept) { return }
    # Gone before anything is tried, so a run that dies here keeps nothing.
    Remove-Item -LiteralPath $env:HOUSESTYLE_E2E_KEPT
    if ($kept.PSObject.Properties["restartReason"]) { $script:RestartReason = $kept.restartReason; return }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try {
        if ($kept.fixture -ne $Fixture) { throw "it has another project open" }
        $proc = Get-Process -Id $kept.processId -ErrorAction SilentlyContinue
        if (-not $proc -or $proc.StartTime.ToUniversalTime().Ticks -ne [long]$kept.processStart) { throw "Flare is gone" }
        $script:Run = [pscustomobject]@{ Ai = $Ai; Dir = $kept.dir; Hook = $kept.hook; AppData = (Join-Path $kept.hook "appdata"); Project = (Join-Path $kept.dir "project"); Process = $proc; Next = [int]$kept.next }
        foreach ($p in @{ PluginReady = Get-Date; Version = $kept.version; FlareStartSeconds = 0; WindowState = $null; Resolution = $kept.resolution; PaneWidth = $null; PaneHeight = $null
                Replay = [bool]($script:Replaying -and -not $env:HOUSESTYLE_E2E_RECORD); ProjectOpen = Get-Date }.GetEnumerator()) { $script:Run | Add-Member -MemberType NoteProperty -Name $p.Key -Value $p.Value }
        Assert-E2EIdle
        # Flare turns Track Changes off only from a topic that has the focus, and the issues pane keeps the focus while it
        # is open. So the pane and the topics close first, and the reset after it closes the topic opened here.
        $null = Send-E2E reset
        Stop-E2ETrackChanges $script:Run.Project

        Get-ChildItem -LiteralPath $script:Run.AppData -Force | Remove-Item -Recurse -Force
        $Base | ConvertTo-Json | Set-Content (Join-Path $script:Run.AppData "settings.json")
        $Onboarding | ConvertTo-Json | Set-Content (Join-Path $script:Run.AppData "onboarding.json")
        $reset = (Send-E2E reset).value
        if ($reset.restart) { throw $reset.restart }
        if ($reset.documents) { throw "$($reset.documents) documents stayed open" }
        if ($reset.PSObject.Properties["left"] -and @($reset.left | Where-Object { $_ }).Count) { throw "the plugin still remembers: $(@($reset.left) -join ', ')" }
        if ((Send-E2E toast).value.text) { throw "a notice is still remembered" }
        if (@(Get-Process Flare -ErrorAction SilentlyContinue).Count -ne 1) { throw "another Flare is running" }

        # Whatever a test wrote beside the project: exports, a second copy, its logs.
        Get-ChildItem -LiteralPath $script:Run.Dir -Force | Where-Object { $_.Name -notin "project", "hook" } | Remove-Item -Recurse -Force
        Get-ChildItem -LiteralPath $script:Run.Hook -Force | Where-Object { $_.Name -notin "appdata", "heartbeat.json", "ready.json" -and $_.Name -notmatch '^(cmd|res)-' } | Remove-Item -Recurse -Force
        $diff = @(Restore-E2EProject $Fixture $script:Run.Project)
        if (Test-E2ENeedsRestart $diff) { throw "the project's own files had changed: $(@($diff | ForEach-Object path) -join ', ')" }
        $left = @(Get-E2EProjectDiff $Fixture $script:Run.Project)
        if ($left.Count) { throw "the project still differs from the fixture: $(@($left | ForEach-Object path) -join ', ')" }
        $state = Get-E2EState
        if ($state.pane) { throw "the issues pane is still open" }
        Assert-E2EIdle
        Set-E2EMaximized
    }
    catch {
        $script:RestartReason = "the kept Flare couldn't be reset: $($_.Exception.Message)"
        Write-Host "   (starting Flare again: $($script:RestartReason))"
        $script:Run = $null
        Get-Process Flare -ErrorAction SilentlyContinue | Stop-Process -Force -PassThru | Wait-Process -Timeout 30
        return
    }
    $script:Reused = $true
    $script:Timing.resetSeconds += $watch.Elapsed.TotalSeconds
    $script:Run
}

# No window of House Style's is open, and no window of anyone's is holding Flare's main window.
function Assert-E2EIdle {
    $open = @((Get-E2EState).dialogs | Where-Object { $_ })
    if ($open.Count) { throw "a window is left open: $(@($open | ForEach-Object title) -join '; ')" }
    $w = Get-FlareWindow
    if (-not $w) { throw "Flare's main window is gone" }
    if (-not $w.Properties.IsEnabled.ValueOrDefault) { throw "a modal window is holding Flare" }
}

# Flare remembers Track Changes while it runs. The button is on the Review tab while a topic is open, and reports disabled
# and ignores clicks while the focus is outside the editor.
function Stop-E2ETrackChanges([string]$Project) {
    # With every topic closed the button isn't there to read, so open one, which takes the focus. The reset closes it again.
    $topic = @(Get-ChildItem -LiteralPath (Join-Path $Project "Content") -Recurse -Filter *.htm | Sort-Object FullName)[0]
    if (-not $topic) { throw "no topic to read Track Changes with" }
    $null = Send-E2E open $topic.FullName
    Wait-Until { (Get-E2EState).editor } 30 "a topic to read Track Changes with" | Out-Null
    $review = $script:Cf.ByName("Review").And($script:Cf.ByControlType($script:CT::TabItem))
    $w = Get-FlareWindow
    $tab = $w.FindFirstDescendant($review)
    if (-not $tab) { throw "no Review tab to read Track Changes on" }
    $tab.Patterns.SelectionItem.Pattern.Select()
    $button = Wait-Until { (Get-FlareWindow).FindFirstDescendant($script:Cf.ByName("Track Changes")) } 10 "the Track Changes button"
    if ("$($button.Patterns.Toggle.Pattern.ToggleState)" -ne "On") { return }
    Wait-Until { (Get-FlareWindow).FindFirstDescendant($script:Cf.ByName("Track Changes")).Properties.IsEnabled.ValueOrDefault } 10 "the Track Changes button to take a click (the focus is outside the editor)" | Out-Null
    $button.Click()
    Wait-Until { "$((Get-FlareWindow).FindFirstDescendant($script:Cf.ByName('Track Changes')).Patterns.Toggle.Pattern.ToggleState)" -eq "Off" } 10 "Track Changes to be off" | Out-Null
}

<#
.SYNOPSIS The end of a test. Flare is kept for the next one only when this one passed and may share it.
#>
function Complete-FlareE2E([string]$Test, [bool]$Passed) {
    if (-not $env:HOUSESTYLE_E2E_KEPT) { Stop-FlareE2E; return }
    $note = if (-not $Passed) { @{ restartReason = "the test before, $Test, failed" } }
    elseif (-not $script:Keepable) { @{ restartReason = "the test before, $Test, needed its own Flare" } }
    elseif (-not $script:Run -or $script:Run.Process.HasExited) { @{ restartReason = "Flare was gone after $Test" } }
    # A failed test's Flare is closed whether or not the test got as far as holding it.
    if (-not $Passed) { Get-Process Flare -ErrorAction SilentlyContinue | Stop-Process -Force -PassThru | Wait-Process -Timeout 30 }
    if ($note) { Stop-FlareE2E }
    else {
        $note = @{ processId = $script:Run.Process.Id; processStart = "$($script:Run.Process.StartTime.ToUniversalTime().Ticks)"; dir = $script:Run.Dir; hook = $script:Run.Hook
            next = $script:Run.Next; fixture = $script:KeptFixture; version = $script:Run.Version; resolution = $script:Run.Resolution }
    }
    Write-E2EKept $env:HOUSESTYLE_E2E_KEPT $note
}

# For the test's row in results.json.
function Get-E2EReuse { [pscustomobject]@{ reused = $script:Reused; restartReason = $script:RestartReason } }

function Stop-E2EReplay {
    if ($script:Replaying) {
        foreach ($k in [ReplayGateway]::Asked()) { $script:Asked[$k] = $true }
        [ReplayGateway]::Stop(); $script:Replaying = $false
    }
}

# The recorded requests nothing asked for: the recording no longer says what the plugin sends.
# Why a test runs on saved answers even in a release check: its "# Replay-only:" line, or nothing.
function Get-E2EReplayOnly([string]$TestFile) {
    $line = Select-String -LiteralPath $TestFile -Pattern '^#\s*Replay-only:\s*(\S.*)$' | Select-Object -First 1
    if ($line) { $line.Matches[0].Groups[1].Value.Trim() }
}

# Why this run of the test used saved answers, or nothing when every answer came from the live model.
function Get-E2ERecordedReason([string]$TestFile, [bool]$Live) {
    $only = Get-E2EReplayOnly $TestFile
    if ($only) { return $only }
    if (-not $Live -and (Select-String -LiteralPath $TestFile -Pattern '-Recording\b' -Quiet)) { "a development run replays by default" }
}

function Get-E2EUnused([string]$Recording, [string[]]$Asked) {
    Get-ChildItem -LiteralPath $Recording -Filter *.request.json | ForEach-Object { $_.Name -replace '\.request\.json$' } | Where-Object { $Asked -notcontains $_ }
}

# For a test that replayed a recording and passed. None while recording, or when it replayed nothing.
function Get-E2EReplayUnused {
    if (-not $script:Replaying -or $env:HOUSESTYLE_E2E_RECORD) { return }
    Get-E2EUnused $script:Recording @(@($script:Asked.Keys) + @([ReplayGateway]::Asked()))
}

# Serves a copy of the recording (the request log stays out of the checkout), or records into that copy.
function Start-E2EReplay([string]$Recording, [hashtable]$Settings) {
    $served = Join-Path $(if ($env:HOUSESTYLE_E2E_OUT) { $env:HOUSESTYLE_E2E_OUT } else { Get-E2ERoot }) "recording"
    $mode = "replay"; $upstream = ""
    # A second Flare start in the same test keeps what the first recorded.
    if ($env:HOUSESTYLE_E2E_RECORD) {
        if (-not $env:HOUSESTYLE_TEST_BIFROST_URL -or -not $env:HOUSESTYLE_TEST_BIFROST_KEY) { throw "Recording needs the gateway key." }
        $mode = "record"; $upstream = $env:HOUSESTYLE_TEST_BIFROST_URL
    }
    else {
        Remove-Item $served -Recurse -Force -ErrorAction SilentlyContinue
        Copy-Item -LiteralPath $Recording $served -Recurse
    }
    if (-not ("ReplayGateway" -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot "media\ReplayGateway.cs") -ReferencedAssemblies System, System.Web.Extensions }
    [ReplayGateway]::Stop()
    [ReplayGateway]::MaxDelayMs = 1000   # a test checks the plugin, not how long the model took
    [ReplayGateway]::Start(18081, $mode, $served, $upstream)
    $script:Replaying = $true
    $script:Recording = $Recording
    $s = $Settings.Clone()
    $s.Provider = 1; $s.BaseUrl = "http://127.0.0.1:18081"
    foreach ($k in 'Model', 'FastModel', 'DeepModel') { if (-not $s.ContainsKey($k)) { $s[$k] = 'openai/gpt-6-luna' } }   # part of each request
    $s
}

# One results.json row: the test's own fields first (their order is unchanged), then the run-level values.
function New-E2EResultRow($Test, $Result, $InstallSeconds, [int]$QueueSeconds, $Resolution) {
    $row = [ordered]@{ test = $Test }
    foreach ($k in $Result.Keys) { $row[$k] = $Result[$k] }
    $row.installSeconds = $InstallSeconds
    $row.queueSeconds = if ($QueueSeconds -lt 0) { $null } else { $QueueSeconds }
    $row.resolution = $Resolution
    [pscustomobject]$row
}

function Stop-FlareE2E {
    if ($script:Run) { Get-Process Flare -ErrorAction SilentlyContinue | Stop-Process -Force -PassThru | Wait-Process -Timeout 30 }   # and its child processes
}

<#
.SYNOPSIS Sends one command to the plugin's E2E hook and returns its answer (ok, value, error, state).
#>
function Send-E2E {
    param([Parameter(Mandatory)][string]$Verb, [string]$Arg, [hashtable]$Extra = @{}, [switch]$NoWait, [int]$Seconds = 60)
    $id = $script:Run.Next; $script:Run.Next++
    $cmd = @{ verb = $Verb; arg = $Arg } + $Extra
    $path = Join-Path $script:Run.Hook "cmd-$id.json"
    ($cmd | ConvertTo-Json -Compress) | Set-Content "$path.tmp"
    Move-Item "$path.tmp" $path
    if ($NoWait) { return }
    $res = Join-Path $script:Run.Hook "res-$id.json"
    Wait-Until { Test-Path $res } $Seconds "an answer to $Verb $Arg" | Out-Null
    # UTF-8 (the hook writes it without a BOM, which Windows PowerShell would read as ANSI, garbling check marks and severity signs).
    $r = Get-Content $res -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $r.ok) { throw "$Verb $Arg failed: $($r.error)" }
    # Flare can answer a first open while the topic it is leaving is still the active one. Every later verb works on the
    # active topic, so return only once that is the file asked for.
    if ($Verb -eq "open") {
        $r.state = Wait-Until { $s = Get-E2EState; if ($s.editor -and $s.editor.path -ieq $Arg) { $s } } $Seconds "$Arg to be the active topic"
    }
    return $r
}

function Get-E2EState { (Send-E2E state).state }

<# How much background work the plugin has finished: "edits" (the check after typing), "saves" (the check on save) or
   "watches" (looks at which topic is active, two a second). Read it before the action, then Wait-E2EDone. #>
function Get-E2EDone([Parameter(Mandatory)][ValidateSet("edits", "saves", "watches")][string]$Kind) { [int](Get-E2EState).done.$Kind }

<# Waits until the plugin has finished that work -Count more times than -Since: what hasn't changed by then won't. #>
function Wait-E2EDone([Parameter(Mandatory)][ValidateSet("edits", "saves", "watches")][string]$Kind, [Parameter(Mandatory)][int]$Since, [int]$Count = 1) {
    Wait-Until { (Get-E2EDone $Kind) -ge $Since + $Count } 60 "House Style to finish ($Kind)" | Out-Null
}

<# Waits until the pane is open and done linting (status no longer says Linting/Reviewing). Fails when the run has AI on and the status says the AI review failed. #>
function Wait-PaneDone([int]$Seconds = 180) {
    $s = Wait-Until {
        $s = Get-E2EState
        if ($s.pane -and -not $s.pane.panel.reviewing -and $s.pane.panel.status -and $s.pane.panel.status -notmatch '^(Linting|Reviewing)') { $s }
    } $Seconds "the issues pane to finish"
    if ($null -eq $script:Run.PaneWidth -and $s.pane.PSObject.Properties["size"] -and $s.pane.size) {
        $script:Run.PaneWidth = [int]$s.pane.size.width
        $script:Run.PaneHeight = [int]$s.pane.size.height
    }
    if ($script:Run.Ai -and $s.pane.panel.status -match 'AI review failed') { throw "The AI review failed (status: $($s.pane.panel.status))" }
    return $s
}

<# The House Style ribbon tab, selected, and its button (or split button) labeled $Label. #>
function Get-RibbonButton([string]$Label) {
    # UI Automation can miss the tab for a moment (a tooltip opening, the ribbon relaying out): look again until it shows.
    $tabCond = $script:Cf.ByName("House Style").And($script:Cf.ByControlType($script:CT::TabItem))
    $tab = Wait-Until { $w = Get-FlareWindow; if ($w) { $w.FindFirstDescendant($tabCond) } } 15 "the House Style ribbon tab"
    $tab.Patterns.SelectionItem.Pattern.Select()
    $kind = $script:Cf.ByControlType($script:CT::Button).Or($script:Cf.ByControlType($script:CT::SplitButton))
    Wait-Until { $tab.FindFirstDescendant($script:Cf.ByName($Label).And($kind)) } 10 "ribbon button $Label"
}

<# Clicks a House Style ribbon button by its label, through UI Automation (the writer's path). A split button's main part. #>
function Invoke-Ribbon([Parameter(Mandatory)][string]$Label) {
    $b = Get-RibbonButton $Label
    if ($b.ControlType -eq $script:CT::SplitButton -and -not $b.Patterns.Invoke.IsSupported) {
        $b = Wait-Until { $b.FindFirstChild($script:Cf.ByControlType($script:CT::Button)) } 10 "the main part of ribbon button $Label"
    }
    $b.Patterns.Invoke.Pattern.Invoke()
}

<# Opens a ribbon split button's menu and clicks the item labeled $Item (for example Help, What's New). #>
function Invoke-RibbonMenu([Parameter(Mandatory)][string]$Button, [Parameter(Mandatory)][string]$Item) {
    $b = Get-RibbonButton $Button
    if ($b.Patterns.ExpandCollapse.IsSupported) { $b.Patterns.ExpandCollapse.Pattern.Expand() }
    else {
        # No expand pattern on the split button itself: its drop-down part is a child button (the one that isn't the main part).
        $parts = @($b.FindAllChildren($script:Cf.ByControlType($script:CT::Button)))
        if ($parts.Count -lt 2) { throw "Ribbon button $Button has no menu to open." }
        $parts[-1].Patterns.Invoke.Pattern.Invoke()
    }
    # The menu is a popup window of Flare's, not inside the ribbon: search the desktop for this process's menu items.
    $cond = $script:Cf.ByName($Item).And($script:Cf.ByControlType($script:CT::MenuItem).Or($script:Cf.ByControlType($script:CT::Button)))
    $m = Wait-Until {
        $hit = $null
        $w = Get-FlareWindow; if ($w) { $hit = $w.FindFirstDescendant($cond) }
        if (-not $hit) {
            $desktop = $script:Auto.GetDesktop()
            foreach ($p in @(Get-Process Flare -ErrorAction SilentlyContinue)) {
                foreach ($top in @($desktop.FindAllChildren($script:Cf.ByProcessId($p.Id)))) { if (-not $hit) { $hit = $top.FindFirstDescendant($cond) } }
            }
        }
        $hit
    } 10 "menu item $Item under $Button"
    Write-Host "   (menu item $Item`: $($m.ControlType), invoke $($m.Patterns.Invoke.IsSupported))"
    if ($m.Patterns.Invoke.IsSupported) { $m.Patterns.Invoke.Pattern.Invoke() }
    else {
        # The popup slides open. A click sent while it is still moving lands where the item was, so wait until the
        # item has stopped (two reads of its rectangle agree) before clicking where a writer would.
        $seen = $null; $deadline = (Get-Date).AddSeconds(5)
        while ((Get-Date) -lt $deadline) {
            $r = $m.BoundingRectangle
            if ($null -ne $seen -and $r -eq $seen -and $r.Width -gt 0) { break }
            $seen = $r; Start-Sleep -Milliseconds 150
        }
        $m.Click()   # a writer's click: moves the mouse there
    }
}

<# One field of this run's plugin settings (settings.json in the run folder). Never the API key, and never the whole file. #>
function Get-E2ESetting([Parameter(Mandatory)][string]$Name) {
    if ($Name -eq "ProtectedApiKey") { throw "Get-E2ESetting won't read ProtectedApiKey." }
    if (-not $script:Run) { throw "No run: call Start-FlareE2E first." }
    $file = Join-Path $script:Run.AppData "settings.json"
    $s = Get-Content $file -Raw -Encoding UTF8 | ConvertFrom-Json
    $p = $s.PSObject.Properties[$Name]
    if ($p) { return $p.Value }
    return $null
}

<# True while the issues pane is on screen (its title, through UI Automation): what the writer sees, not the plugin's state. #>
function Test-PaneOnScreen {
    $w = Get-FlareWindow
    $titles = $w.FindAllDescendants($script:Cf.ByFrameworkId("WPF").And($script:Cf.ByControlType($script:CT::Text)))
    return [bool]@($titles | Where-Object { $_.Name -like "House Style Issues*" -and -not $_.Properties.IsOffscreen.ValueOrDefault }).Count
}

function Add-E2EWin {
    if (-not ("E2EWin" -as [type])) {
        Add-Type -Name E2EWin -Namespace "" -MemberDefinition @"
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(string cls, string title);
[DllImport("user32.dll")] public static extern System.IntPtr GetDlgItem(System.IntPtr h, int id);
[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr h, uint msg, System.IntPtr w, System.IntPtr l);
"@
    }
}

<# Whether House Style's message box for an action is showing: the condition to wait on before answering or reading it. #>
function Test-MessageBox([Parameter(Mandatory)][string]$Action) {
    Add-E2EWin
    [E2EWin]::FindWindow("#32770", "House Style $([char]0x2014) $Action") -ne [IntPtr]::Zero
}

<# Answers a message box House Style shows (title "House Style - <Action>", with an em dash) by its button. Message boxes
   are Windows' own dialogs, which the hook can't reach, and owned ones don't expose their buttons to UI Automation, so the
   box gets the button's command directly (OK and Yes are 1 and 6, Cancel and No are 2 and 7). #>
function Confirm-MessageBox([Parameter(Mandatory)][string]$Action, [string]$Button = "OK") {
    Add-E2EWin
    $id = @{ OK = 1; Cancel = 2; Yes = 6; No = 7 }[$Button]
    if (-not $id) { throw "Unknown message box button $Button" }
    $title = "House Style $([char]0x2014) $Action"
    $h = Wait-Until { $w = [E2EWin]::FindWindow("#32770", $title); if ($w -ne [IntPtr]::Zero) { $w } } 15 "the $Action message box"
    # In a box whose only button is OK, Windows gives that button the Cancel command.
    if ($Button -eq "OK" -and [E2EWin]::GetDlgItem($h, 1) -eq [IntPtr]::Zero) { $id = 2 }
    [void][E2EWin]::PostMessage($h, 0x0111, [IntPtr]$id, [IntPtr]::Zero)   # WM_COMMAND
}

function Save-E2EScreenshot([Parameter(Mandatory)][string]$Name) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
    $dir = if ($env:HOUSESTYLE_E2E_OUT) { $env:HOUSESTYLE_E2E_OUT } else { $script:Run.Dir }   # the runner's results folder, uploaded by CI
    $bmp.Save((Join-Path $dir "$Name.png"))
}

function Assert-E2E([object]$Condition, [string]$Message) {
    if ($Condition -isnot [bool]) { throw "FAIL: Assert-E2E needs a true or false value but got $(if ($null -eq $Condition) { 'nothing' } else { $Condition.GetType().Name }): $Message" }
    if (-not $Condition) { throw "FAIL: $Message" }
}

Export-ModuleMember -Function Get-E2EReplayOnly, Get-E2ERecordedReason, Get-E2EReplayUnused, Get-E2EDone, Wait-E2EDone, Complete-FlareE2E, Get-E2EReuse, Reset-E2ETiming, Get-E2ETiming, Get-E2EReplayMisses, Stop-E2EReplay, Get-E2ERoot, New-E2EResultRow, Start-FlareE2E, Stop-FlareE2E, Send-E2E, Get-E2EState, Wait-PaneDone, Invoke-Ribbon, Invoke-RibbonMenu, Get-E2ESetting, Test-PaneOnScreen, Assert-E2E, Wait-Until, Confirm-MessageBox, Test-MessageBox, Save-E2EScreenshot, Get-FlareWindow


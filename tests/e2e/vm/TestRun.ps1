# test: tests\e2e\tests through Run-FlareE2E.ps1 in the guest, one test per call, in the order asked for.

# The gateway key kept on this PC, or nothing. config.json in the VM folder says where it is:
#   { "ai": { "keyFile": "<a file written with ConvertFrom-SecureString>", "url": "<the gateway>" } }
function Get-StoredAiEnv {
    $config = Join-Path $script:VmDir "config.json"
    if (-not (Test-Path -LiteralPath $config)) { return $null }
    try { $json = Get-Content -LiteralPath $config -Raw | ConvertFrom-Json }
    catch { Unusable "can't read $config ($($_.Exception.Message))" }
    if (-not $json -or -not $json.PSObject.Properties["ai"] -or -not $json.ai) { return $null }
    $ai = $json.ai
    # A stored key that is set up but broken stops the run. Using .env in its place would test a different provider unnoticed.
    if (-not $ai.PSObject.Properties["keyFile"] -or -not $ai.PSObject.Properties["url"] -or -not $ai.keyFile -or -not $ai.url) { Unusable "$config needs both ai.keyFile and ai.url" }
    if (-not [IO.Path]::IsPathRooted("$($ai.keyFile)")) { Unusable "ai.keyFile in $config must be a full path" }
    if (-not (Test-Path -LiteralPath $ai.keyFile)) { Unusable "the gateway key file $($ai.keyFile), named in $config, is missing" }
    # The underlying error is left out, so nothing from the file can reach the output.
    try {
        $secure = ConvertTo-SecureString "$(Get-Content -LiteralPath $ai.keyFile -Raw)".Trim()
        $key = (New-Object Net.NetworkCredential("", $secure)).Password
    }
    catch { Unusable "can't decrypt the gateway key in $($ai.keyFile). It only opens for the Windows user who saved it, on this PC." }
    @{ HOUSESTYLE_TEST_BIFROST_KEY = $key; HOUSESTYLE_TEST_BIFROST_URL = $ai.url }
}

# The AI key, first found: ANTHROPIC_API_KEY in the shell, the Bifrost pair in the shell, the gateway key kept on this
# PC, ANTHROPIC_API_KEY in .env.
function Get-AiEnv {
    if ($env:ANTHROPIC_API_KEY) { return @{ ANTHROPIC_API_KEY = $env:ANTHROPIC_API_KEY } }
    if ($env:HOUSESTYLE_TEST_BIFROST_KEY -and $env:HOUSESTYLE_TEST_BIFROST_URL) {
        return @{ HOUSESTYLE_TEST_BIFROST_KEY = $env:HOUSESTYLE_TEST_BIFROST_KEY; HOUSESTYLE_TEST_BIFROST_URL = $env:HOUSESTYLE_TEST_BIFROST_URL }
    }
    $stored = Get-StoredAiEnv
    if ($stored) { return $stored }
    # The guest has no .git or .env, so the key is read here: this checkout's .env, else the main checkout's.
    $main = Split-Path "$(git -C $script:Repo rev-parse --path-format=absolute --git-common-dir)".Trim()
    foreach ($f in (Join-Path $script:Repo ".env"), (Join-Path $main ".env")) {
        if (-not (Test-Path $f)) { continue }
        foreach ($line in Get-Content $f) { if ($line -match '^\s*ANTHROPIC_API_KEY\s*=\s*"?(.*?)"?\s*$' -and $Matches[1]) { return @{ ANTHROPIC_API_KEY = $Matches[1] } } }
    }
    $null
}

# What the branch changed against main, uncommitted and untracked files included, and the tests that calls for.
function Get-ChangedTests([string[]]$AllTests) {
    $base = "$(git -C $script:Repo merge-base origin/main HEAD)".Trim()
    if (-not $base) { Unusable "no common commit with origin/main (git fetch origin)" }
    $changed = @(git -C $script:Repo -c core.quotePath=false diff --name-only --no-renames $base) +
        @(git -C $script:Repo -c core.quotePath=false ls-files -o --exclude-standard)
    $map = Get-Content (Join-Path $script:Repo "tests\e2e\areas.json") -Raw | ConvertFrom-Json
    $s = Select-ChangedTests $changed $AllTests $map
    if ($s.All) { Say "vm: running every test, because $($s.Because) changed" }
    else { Say "vm: $(@($s.Tests).Count) of $($AllTests.Count) tests for $($changed.Count) changed files (release.ps1 still runs all)" }
    if (@($s.Unmapped).Count) { Say "vm: no area in tests\e2e\areas.json for $(@($s.Unmapped) -join ', '). Name a test with -Test, or use -All, when it reaches further than the smoke tests." }
    $s.Tests
}

# A recording a passing test made, into the checkout. The request log isn't part of it.
function Save-Recording([string]$Results, [string]$Test) {
    # A test that starts the replay gateway itself also leaves a "recording" folder, a copy of saved answers: not a new one.
    if (-not (Select-String -LiteralPath (Join-Path $script:Repo "tests\e2e\tests\$Test.ps1") -Pattern '-Recording\b' -Quiet)) { return }
    $from = Join-Path $Results "recording"
    if (-not (Test-Path (Join-Path $from "*.body"))) { return }
    $to = Join-Path $script:Repo "tests\e2e\tests\$Test.recording"
    Remove-Item $to -Recurse -Force -ErrorAction SilentlyContinue
    Copy-Item $from $to -Recurse
    Remove-Item (Join-Path $to "index.jsonl") -ErrorAction SilentlyContinue
    Say "       recorded $to"
}

function Invoke-Test($Cli) {
    $vm = $script:VmName
    $dir = Join-Path $script:Repo "tests\e2e\tests"
    $all = @(Get-ChildItem $dir -Filter *.ps1 | ForEach-Object BaseName)
    $tests = @(if ($Cli.All) { $all } elseif ($Cli["Changed"]) { Get-ChangedTests $all } else { $Cli.Test | Select-Object -Unique })
    $unknown = @($tests | Where-Object { $all -notcontains $_ })
    if ($unknown.Count) { Note "vm: no such test: $($unknown -join ', ')"; return 201 }
    if ($Cli.NoAi) { $tests = @($tests | Where-Object { $_ -notlike "ai-*" }) }
    if (-not $tests.Count) {
        if ($Cli["Changed"]) { Say "vm: nothing this branch changed needs a live test"; return 0 }
        Note "vm: no tests to run"; return 201
    }
    if ($Cli["DryRun"]) { Say "would run $($tests.Count) tests: $($tests -join ', ')"; return 0 }
    $record = [bool]$Cli["Record"]
    $aiEnv = @{}
    if (@($tests -like "ai-*").Count) {
        $aiEnv = Get-AiEnv
        if (-not $aiEnv) { Note "vm: the ai-* tests found no AI key. Set ANTHROPIC_API_KEY (in the shell or in .env), or point $(Join-Path $script:VmDir 'config.json') at the gateway key. Or pass -NoAi."; return 201 }
        if ($record) {
            if (-not $aiEnv.ContainsKey("HOUSESTYLE_TEST_BIFROST_KEY")) { Note "vm: -Record needs the gateway key (tests\e2e\README.md, The AI key)"; return 201 }
            $aiEnv = $aiEnv.Clone(); $aiEnv.HOUSESTYLE_E2E_RECORD = "1"
        }
    }

    $what = "test $(if ($tests.Count -le 4) { $tests -join ',' } else { "$($tests.Count) tests" })"
    try { Request-Turn $Cli $what }
    catch [System.InvalidOperationException] { Unusable "$($_.Exception.Message). Not run: $($tests -join ', ')" }
    # Named after the wait, so two queued runs don't share a folder.
    $out = if ($Cli.Out) { $Cli.Out } else { Join-Path $script:OutRoot ("results-" + (Get-Date -Format "yyyyMMdd-HHmmss")) }

    $total = [Diagnostics.Stopwatch]::StartNew()
    $rows = New-Object System.Collections.Generic.List[object]
    $why = $null
    $session = $null
    try {
        New-Item -ItemType Directory -Force $out | Out-Null
        Remove-Item (Get-StatePath $vm) -ErrorAction SilentlyContinue
        # With -Out used before, an earlier run's results must not be read as this one's.
        foreach ($old in @($tests) + "results.json") {
            $p = Join-Path $out $old
            if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
        }

        $manifest = Get-TreeManifest
        $buildId = Get-BuildId $manifest
        Say "$($tests.Count) tests on $vm, build $buildId, results in $out"
        $phase = [Diagnostics.Stopwatch]::StartNew()
        $session = Wait-Guest $vm
        $setup = [ordered]@{ connectSeconds = (Get-Seconds $phase) }; $phase.Restart()
        Clear-Guest $session
        $setup.clearSeconds = (Get-Seconds $phase); $phase.Restart()
        Send-Files $session $script:Repo @($manifest.Keys) "$script:Guest\tree"
        $setup.copySeconds = (Get-Seconds $phase); $phase.Restart()
        $null = Invoke-GuestStep $session "build and install" (Get-GuestCall "build" @{ buildId = $buildId; install = $true }) 600
        $setup.buildSeconds = (Get-Seconds $phase)
        Add-Timing "test setup" $setup
        Say ("  built and installed, {0:N0}s after the start" -f $total.Elapsed.TotalSeconds)

        foreach ($t in $tests) {
            $started = Get-Date
            $r = Invoke-GuestJob $session (Get-GuestCall "test" @{ test = $t; fresh = [bool]$Cli["FreshEach"]; live = [bool]$Cli["Live"] }) 1800 -Env $(if ($t -like "ai-*") { $aiEnv } else { @{} })
            $local = Join-Path $out $t
            New-Item -ItemType Directory -Force $local | Out-Null
            Set-Content (Join-Path $local "run.log") ($r.Out + $r.Err) -Encoding UTF8
            # A job that died early leaves no folder, or an empty one: that is the test's fault, not the VM's.
            if (Invoke-Command -Session $session -ArgumentList "$script:Guest\out\$t" { param($d) [bool](Get-ChildItem $d -ErrorAction SilentlyContinue) }) {
                Copy-Item "$script:Guest\out\$t\*" -Destination $local -FromSession $session -Recurse -Force
            }
            $row = Read-TestRow (Join-Path $local "results.json") $t "exit $($r.Code): $(($r.Out + $r.Err) -replace '\s+', ' ')"
            if ($row.kind -eq "no-result") { $row.seconds = [int]((Get-Date) - $started).TotalSeconds }
            # The whole job as the host waited for it: the row's seconds plus starting the job and copying its results.
            $row | Add-Member jobSeconds ([int]((Get-Date) - $started).TotalSeconds) -Force
            if ($record -and $row.passed) { Save-Recording $local $t }
            $rows.Add($row)
            ConvertTo-Json -InputObject @($rows.ToArray()) -Depth 5 | Set-Content (Join-Path $out "results.json") -Encoding UTF8
            Say ("  {0,-4} {1,-30} {2,4}s{3}" -f $(if ($row.passed) { "PASS" } else { "FAIL" }), $t, $row.seconds, $(if ($row.passed) { "" } else { "  ($($row.kind)) $($row.error)" }))
            if (-not $row.passed) {
                # A retry saves its own screenshot: that one shows how the test ended.
                $shot = Join-Path $local "$t$(if ($row.PSObject.Properties['firstTry']) { '-retry' }).png"
                Say "       $(if (Test-Path -LiteralPath $shot) { $shot } else { $local })"
                # The next test starts its own Flare after a failed one, so only a VM that can't run Flare stops the rest.
                if ($row.kind -eq "vm") { $why = "not run: stopped after a VM failure in $t"; break }
            }
        }
    }
    catch {
        $why = "${vm}: $($_.Exception.Message)"
        Note "vm: $why"
    }
    finally {
        if ($session) {
            try { Clear-Guest $session } catch { Note "vm: $vm cleanup: $($_.Exception.Message)" }
            Remove-PSSession $session
        }
        Unlock-Vm $vm $PID
    }

    $final = @(Complete-TestRows $rows.ToArray() $tests $why)
    ConvertTo-Json -InputObject $final -Depth 5 | Set-Content (Join-Path $out "results.json") -Encoding UTF8
    $o = Get-TestOutcome $final
    Add-Timing "test run" ([ordered]@{ tests = $tests.Count; total = (Get-Seconds $total) })
    Say ("{0} passed, {1} failed, {2} not run, {3:N1} minutes. {4}\results.json" -f $o.Passed, $o.Failed, $o.NotRun.Count, $total.Elapsed.TotalMinutes, $out)
    Format-E2EResetFailures $final | ForEach-Object { Say $_ }
    if ($o.NotRun.Count) { Note "vm: not run: $($o.NotRun -join ', ')" }
    $o.Code
}

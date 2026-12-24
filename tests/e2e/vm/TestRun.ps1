# test: tests\e2e\tests through Run-FlareE2E.ps1 in the guest, one test per call, handed to whichever VM is free.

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

function Invoke-Test($Cli) {
    $dir = Join-Path $script:Repo "tests\e2e\tests"
    $all = @(Get-ChildItem $dir -Filter *.ps1 | ForEach-Object BaseName)
    $tests = @(if ($Cli.All) { $all } else { $Cli.Test | Select-Object -Unique })
    $unknown = @($tests | Where-Object { $all -notcontains $_ })
    if ($unknown.Count) { Note "vm: no such test: $($unknown -join ', ')"; return 201 }
    if ($Cli.NoAi) { $tests = @($tests | Where-Object { $_ -notlike "ai-*" }) }
    if (-not $tests.Count) { Note "vm: no tests to run"; return 201 }
    $aiEnv = @{}
    if (@($tests -like "ai-*").Count) {
        $aiEnv = Get-AiEnv
        if (-not $aiEnv) { Note "vm: the ai-* tests found no AI key. Set ANTHROPIC_API_KEY (in the shell or in .env), or point $(Join-Path $script:VmDir 'config.json') at the gateway key. Or pass -NoAi."; return 201 }
    }

    $want = if ($Cli.VMs) { $Cli.VMs } elseif ($Cli.All) { $script:VmNames.Count } else { 1 }
    $names = @(if ($Cli.VM) { $Cli.VM } else { $script:VmNames })
    $out = if ($Cli.Out) { $Cli.Out } else { Join-Path $script:OutRoot ("results-" + (Get-Date -Format "yyyyMMdd-HHmmss")) }
    New-Item -ItemType Directory -Force $out | Out-Null

    $total = [Diagnostics.Stopwatch]::StartNew()
    $queue = New-Object System.Collections.Generic.Queue[string]
    foreach ($t in $tests) { $queue.Enqueue($t) }
    $rows = New-Object System.Collections.Generic.List[object]
    $workers = @()
    $broken = @()
    try {
        foreach ($n in $names) {
            if ($workers.Count -ge $want) { break }
            if (Lock-Vm $n $PID) { Remove-Item (Get-StatePath $n) -ErrorAction SilentlyContinue; $workers += [pscustomobject]@{ Vm = $n; Session = $null; Job = $null; Test = $null; Done = $false } }
        }
        if (-not $workers.Count) { Unusable "$($names -join ' and ') in use (vm.ps1 status). Not run: $($tests -join ', ')" }
        if ($workers.Count -lt $want) { Say "only $($workers.Count) VM free ($($workers[0].Vm))" }

        # With -Out used before, an earlier run's results must not be read as this one's.
        foreach ($old in @($tests) + "results.json") {
            $p = Join-Path $out $old
            if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
        }

        $manifest = Get-TreeManifest
        $buildId = Get-BuildId $manifest
        Say "$($tests.Count) tests on $(@($workers | ForEach-Object Vm) -join ' and '), build $buildId, results in $out"
        foreach ($w in $workers) {
            try {
                $w.Session = Wait-Guest $w.Vm
                Clear-Guest $w.Session
                Send-Files $w.Session $script:Repo @($manifest.Keys) "$script:Guest\tree"
                $w.Job = Start-GuestJob $w.Session ((Get-GuestCall "build" @{ buildId = $buildId; install = $true })) 600
            }
            catch { $broken += "$($w.Vm): $($_.Exception.Message)"; Note "vm: $($broken[-1])"; $w.Done = $true }
        }

        while (@($workers | Where-Object { -not $_.Done }).Count) {
            foreach ($w in @($workers | Where-Object { -not $_.Done })) {
                try {
                    if ($w.Job) {
                        if (-not (Test-GuestJob $w.Job)) {
                            if ((Get-Date) -gt $w.Job.Deadline) { throw "no answer from the desktop session" }
                            continue
                        }
                        $r = Receive-GuestJob $w.Job
                        $w.Job = $null
                        if (-not $w.Test) {
                            if ($r.Code -ne 0) { throw "build and install failed:`n$($r.Out)`n$($r.Err)" }
                            Say ("  {0}: built and installed, {1:N0}s after the start" -f $w.Vm, $total.Elapsed.TotalSeconds)
                        }
                        else {
                            $t = $w.Test
                            $local = Join-Path $out $t
                            New-Item -ItemType Directory -Force $local | Out-Null
                            Set-Content (Join-Path $local "run.log") ($r.Out + $r.Err) -Encoding UTF8
                            # A job that died early leaves no folder, or an empty one: that is the test's fault, not the VM's.
                            if (Invoke-Command -Session $w.Session -ArgumentList "$script:Guest\out\$t" { param($d) [bool](Get-ChildItem $d -ErrorAction SilentlyContinue) }) {
                                Copy-Item "$script:Guest\out\$t\*" -Destination $local -FromSession $w.Session -Recurse -Force
                            }
                            $why = "exit $($r.Code): $(($r.Out + $r.Err) -replace '\s+', ' ')"
                            $row = Read-TestRow (Join-Path $local "results.json") $t $w.Vm $why
                            if ($row.kind -eq "no-result") { $row.seconds = [int]((Get-Date) - $w.Started).TotalSeconds }
                            $rows.Add($row)
                            $w.Test = $null   # only now: until its row is in, a failure here hands the test back
                            ConvertTo-Json -InputObject @($rows.ToArray()) -Depth 5 | Set-Content (Join-Path $out "results.json") -Encoding UTF8
                            Say ("  {0,-4} {1,-30} {2,4}s {3}{4}" -f $(if ($row.passed) { "PASS" } else { "FAIL" }), $t, $row.seconds, $w.Vm, $(if ($row.passed) { "" } else { "  ($($row.kind)) $($row.error)" }))
                        }
                    }
                    if ($queue.Count) {
                        $t = $queue.Dequeue()
                        $w.Test = $t
                        $w | Add-Member Started (Get-Date) -Force
                        $w.Job = Start-GuestJob $w.Session (Get-GuestCall "test" @{ test = $t }) 1800 $(if ($t -like "ai-*") { $aiEnv } else { @{} })
                    }
                    else { $w.Done = $true }
                }
                catch {
                    $broken += "$($w.Vm): $($_.Exception.Message)"
                    Note "vm: $($broken[-1])"
                    if ($w.Test) { $queue.Enqueue($w.Test) }   # the other VM takes it
                    $w.Job = $null; $w.Test = $null; $w.Done = $true
                }
            }
            # A VM that finished early picks up what a broken one gave back.
            if ($queue.Count) { @($workers | Where-Object { $_.Done -and $_.Session -and -not (@($broken) -like "$($_.Vm):*") }) | ForEach-Object { $_.Done = $false } }
            Start-Sleep -Milliseconds 700
        }
    }
    finally {
        foreach ($w in $workers) {
            if ($w.Session) {
                try { Clear-Guest $w.Session } catch { Note "vm: $($w.Vm) cleanup: $($_.Exception.Message)" }
                Remove-PSSession $w.Session
            }
            Unlock-Vm $w.Vm $PID
        }
    }

    $final = @(Complete-TestRows $rows.ToArray() $tests "no VM could run it: $($broken -join ' | ')")
    ConvertTo-Json -InputObject $final -Depth 5 | Set-Content (Join-Path $out "results.json") -Encoding UTF8
    $o = Get-TestOutcome $final
    Say ("{0} passed, {1} failed, {2} not run, {3:N1} minutes. {4}\results.json" -f $o.Passed, $o.Failed, $o.NotRun.Count, $total.Elapsed.TotalMinutes, $out)
    foreach ($b in $broken) { Note "vm: unusable: $b" }
    if ($o.NotRun.Count) { Note "vm: not run: $($o.NotRun -join ', ')" }
    $o.Code
}

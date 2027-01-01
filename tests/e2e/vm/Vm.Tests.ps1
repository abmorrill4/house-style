# Pester 3. The parts of tests\e2e\vm.ps1 that need no VM.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Import-Module (Join-Path $here "Vm.psm1") -Force -DisableNameChecking
$entry = Join-Path $here "..\vm.ps1"

function New-Cli([hashtable]$Set) {
    $c = @{ Verb = ""; Action = ""; VM = ""; Project = ""; Topic = ""; Command = ""; File = ""; TimeoutSec = 120; Name = ""; Type = ""; Id = ""
        Text = ""; Keys = ""; At = ""; Test = @(); All = $false; WhatIf = $false; Install = $false; Uninstall = $false
        Only = @(); Record = $false; DryRun = $false; NoPublish = $false }
    foreach ($k in $Set.Keys) { $c[$k] = $Set[$k] }
    $c
}

Describe "vm.ps1 arguments" {
    It "names the verbs when the verb is missing or unknown" {
        Test-VmArgs (New-Cli @{}) | Should Match "Verbs: status"
        Test-VmArgs (New-Cli @{ Verb = "strat" }) | Should Match "unknown verb"
    }
    It "needs no -VM, and knows only the one" {
        Test-VmArgs (New-Cli @{ Verb = "stop" }) | Should BeNullOrEmpty
        Test-VmArgs (New-Cli @{ Verb = "stop"; VM = "HSX" }) | Should Match "unknown VM"
        Test-VmArgs (New-Cli @{ Verb = "reset"; VM = "HSFACTORY" }) | Should BeNullOrEmpty
    }
    It "wants one of -Command and -File, -Topic and -Project, -Test and -All" {
        Test-VmArgs (New-Cli @{ Verb = "run"; VM = "HSFACTORY" }) | Should Match "-Command or -File"
        Test-VmArgs (New-Cli @{ Verb = "open"; VM = "HSFACTORY" }) | Should Match "-Topic or -Project"
        Test-VmArgs (New-Cli @{ Verb = "test" }) | Should Match "-Test names or -All"
        Test-VmArgs (New-Cli @{ Verb = "test"; Test = @("toast"); All = $true }) | Should Match "one of them"
    }
    It "checks ui's action and what each needs" {
        Test-VmArgs (New-Cli @{ Verb = "ui"; VM = "HSFACTORY" }) | Should Match "tree, find"
        Test-VmArgs (New-Cli @{ Verb = "ui"; VM = "HSFACTORY"; Action = "click" }) | Should Match "needs -Name"
        Test-VmArgs (New-Cli @{ Verb = "ui"; VM = "HSFACTORY"; Action = "click"; At = "10;4" }) | Should Match "x,y"
        Test-VmArgs (New-Cli @{ Verb = "ui"; VM = "HSFACTORY"; Action = "click"; At = "10,4" }) | Should BeNullOrEmpty
    }
    It "exits 201 with the problem on stderr, before elevating" {
        $out = cmd /c "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$entry`" stop -VM HSX 2>&1"
        $LASTEXITCODE | Should Be 201
        "$out" | Should Match "unknown VM"
    }
}

Describe "RGB565 thumbnail" {
    It "writes the pixels as a PNG" {
        Add-Type -AssemblyName System.Drawing
        # 3x2 (an odd width pads each row): red, green, blue / white, black, red. Four trailing bytes, as Hyper-V sends.
        $px = 0xF800, 0x07E0, 0x001F, 0xFFFF, 0x0000, 0xF800
        $bytes = [byte[]]@(($px | ForEach-Object { [BitConverter]::GetBytes([uint16]$_) }) + @(0, 0, 0, 0))
        $png = Join-Path $TestDrive "t.png"
        ConvertFrom-Rgb565 $bytes 3 2 $png
        $b = New-Object System.Drawing.Bitmap $png
        try {
            $got = foreach ($y in 0..1) { foreach ($x in 0..2) { $c = $b.GetPixel($x, $y); "$($c.R),$($c.G),$($c.B)" } }
            ($got -join " ") | Should Be "255,0,0 0,255,0 0,0,255 255,255,255 0,0,0 255,0,0"
        }
        finally { $b.Dispose() }
    }
    It "refuses too few bytes" {
        { ConvertFrom-Rgb565 ([byte[]](1, 2)) 3 2 (Join-Path $TestDrive "x.png") } | Should Throw
    }
}

Describe "VM locks" {
    It "is held by one live process, and only its owner releases it" {
        $d = Join-Path $TestDrive "locks"
        Lock-Vm "A" $PID $d | Should Be $true
        Lock-Vm "A" $PID $d | Should Be $false
        (Get-VmLock "A" $d).Alive | Should Be $true
        Unlock-Vm "A" 1 $d
        (Get-VmLock "A" $d).Owner | Should Be $PID
        Unlock-Vm "A" $PID $d
        Get-VmLock "A" $d | Should BeNullOrEmpty
    }
    It "takes over a dead process's lock" {
        $d = Join-Path $TestDrive "stale"
        $gone = Start-Process cmd.exe -ArgumentList "/c exit" -PassThru -WindowStyle Hidden
        $gone.WaitForExit()
        Lock-Vm "A" $gone.Id $d | Should Be $true
        (Get-VmLock "A" $d).Alive | Should Be $false
        Lock-Vm "A" $PID $d | Should Be $true
        (Get-VmLock "A" $d).Owner | Should Be $PID
    }
}

Describe "What is shipped to the guest" {
    It "leaves out docs, the site, the corpus beyond DigitalBanking and the other tests" {
        foreach ($p in "src/FlareAI.Flare/Plugin.cs", "scripts/install-plugin.ps1", "corpus/DigitalBanking/a.flprj", "tests/e2e/tests/toast.ps1", "tests/Directory.Build.targets", "styleguide/x.xml") { Test-ShipPath $p | Should Be $true }
        foreach ($p in "docs/PLAN.md", "docs-site/package.json", "site/index.html", "corpus/Other/a.htm", "tests/FlareAI.Core.Tests/a.cs", ".claude/settings.json") { Test-ShipPath $p | Should Be $false }
    }
    It "copies what changed and removes what went" {
        $d = Get-ManifestDelta @{ a = "1"; b = "2"; c = "3" } @{ a = "1"; b = "9"; d = "4" }
        (($d.Changed | Sort-Object) -join ",") | Should Be "b,d"
        ($d.Removed -join ",") | Should Be "c"
    }
}

Describe "Every verb without -VM" {
    InModuleScope Vm {
        $verbs = @{ status = "Invoke-Status"; start = "Invoke-Start"; run = "Invoke-Run"; shot = "Invoke-Shot"; ui = "Invoke-Ui"; install = "Invoke-Install"
            open = "Invoke-Open"; test = "Invoke-Test"; stop = "Invoke-Stop"; checkpoint = "Invoke-Checkpoint"; reset = "Invoke-Reset"; health = "Invoke-Health"
            "docs-shots" = "Invoke-DocsMedia"; "docs-video" = "Invoke-DocsMedia"; "docs-update" = "Invoke-DocsUpdate"; look = "Invoke-Look" }
        foreach ($h in $verbs.Values) { Mock $h { $Cli.VM } }
        It "has a case here for each verb" {
            (($verbs.Keys | Sort-Object) -join ",") | Should Be (($script:Verbs | Sort-Object) -join ",")
        }
        It "goes to HSFACTORY" {
            foreach ($v in $verbs.Keys) { "$v $(Invoke-VmVerb @{ Verb = $v; VM = '' })" | Should Be "$v HSFACTORY" }
        }
    }
}

Describe "status without -VM" {
    InModuleScope Vm {
        $script:LockDir = Join-Path $TestDrive "locks"
        $script:said = @()
        function Get-VM { param($Name) if ($Name -ne "HSFACTORY") { throw "no VM '$Name'" }; [pscustomobject]@{ State = "Off"; Heartbeat = "" } }
        function Get-VMSnapshot { }
        Mock Say { $script:said += $Text }
        It "asks Hyper-V for HSFACTORY" {
            $null = Invoke-VmVerb @{ Verb = "status"; VM = ""; Json = $false }
            ($script:said -join "`n") | Should Match "HSFACTORY: not running"
            ($script:said -join "`n") | Should Not Match "no such VM"
        }
    }
}

Describe "-WhatIf" {
    It "is refused by the verbs that would ignore it" {
        foreach ($v in "stop", "install", "shot", "run", "start", "status", "test") {
            Test-VmArgs (New-Cli @{ Verb = $v; VM = "HSFACTORY"; Command = "x"; Test = @("toast"); WhatIf = $true }) | Should Match "-WhatIf only works"
        }
        foreach ($v in "checkpoint", "reset") { Test-VmArgs (New-Cli @{ Verb = $v; VM = "HSFACTORY"; WhatIf = $true }) | Should BeNullOrEmpty }
    }
    It "exits 201 from the entry script" {
        $out = cmd /c "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$entry`" stop -VM HSFACTORY -WhatIf 2>&1"
        $LASTEXITCODE | Should Be 201
        "$out" | Should Match "-WhatIf only works"
    }
}

Describe "Guest script arguments" {
    It "arrive as they were, whatever quotes they hold" {
        InModuleScope Vm {
            # The ASCII quotes and the four curly ones PowerShell 5.1 also ends a single-quoted string at.
            $text = "it's $([char]0x2018)a$([char]0x2019) $([char]0x201A)b$([char]0x201B) `"c`" `$(throw 'ran') " + '`n'
            $code = Get-GuestCall "ui" @{ action = "type"; text = $text }
            $first = ($code -split "`n")[0]
            $a = $null
            . ([scriptblock]::Create($first))
            $a.text | Should BeExactly $text
            $errors = $null
            $null = [Management.Automation.Language.Parser]::ParseInput($code, [ref]$null, [ref]$errors)
            @($errors).Count | Should Be 0
        }
    }
}

Describe "The checkpoint 'clean'" {
    $one = [pscustomobject]@{ Name = "clean"; CreationTime = "a" }
    $other = [pscustomobject]@{ Name = "clean-new"; CreationTime = "b" }
    It "is the one of that name, and two are refused" {
        (Select-CleanCheckpoint "A" @($other, $one)).CreationTime | Should Be "a"
        Select-CleanCheckpoint "A" @($other) | Should BeNullOrEmpty
        Select-CleanCheckpoint "A" $null | Should BeNullOrEmpty   # a VM with no checkpoint at all
        { Select-CleanCheckpoint "A" @($one, $one) } | Should Throw "2 checkpoints named 'clean'"
    }
}

Describe "A checkpoint that stopped half-way" {
    function Snap($name, $time) { [pscustomobject]@{ Name = $name; CreationTime = $time } }
    It "promotes 'clean-new' when there is no 'clean'" {
        $r = Get-CheckpointRepair @((Snap "clean-new" 1), (Snap "clean-new" 2))
        $r.Promote.CreationTime | Should Be 2
        @($r.Remove).CreationTime | Should Be 1
    }
    It "removes a leftover 'clean-new' beside 'clean'" {
        $r = Get-CheckpointRepair @((Snap "clean" 1), (Snap "clean-new" 2))
        $r.Promote | Should BeNullOrEmpty
        @($r.Remove).CreationTime | Should Be 2
    }
    It "does nothing without a 'clean-new'" {
        foreach ($s in @((Snap "clean" 1), (Snap "other" 2)), @()) {
            $r = Get-CheckpointRepair $s
            $r.Promote | Should BeNullOrEmpty
            @($r.Remove).Count | Should Be 0
        }
    }
}

Describe "Which Flare is used" {
    $root = Join-Path $TestDrive "MadCap Flare 99"
    New-Item -ItemType Directory -Force (Join-Path $root "Flare.app") | Out-Null
    Set-Content (Join-Path $root "Flare.app\Flare.exe") ""
    It "takes FLARE_ROOT, from the environment before the .env file, and refuses one without Flare" {
        $old = $env:FLARE_ROOT
        try {
            $env:FLARE_ROOT = $root
            Get-FlareAppDir | Should Be (Join-Path $root "Flare.app")
            $env:FLARE_ROOT = $null
            $envFile = Join-Path $TestDrive "flare.env"
            Set-Content $envFile "FLARE_ROOT=`"$root`""
            Get-FlareAppDir -EnvFile $envFile | Should Be (Join-Path $root "Flare.app")
            $env:FLARE_ROOT = Join-Path $TestDrive "nothing"
            { Get-FlareAppDir -EnvFile $envFile } | Should Throw "has no Flare.app"
        }
        finally { $env:FLARE_ROOT = $old }
    }
}

Describe "A test run's outcome" {
    function Row($test, $passed, $kind) { [pscustomobject]@{ test = $test; passed = $passed; kind = $kind } }
    It "counts failures when every test ran" {
        (Get-TestOutcome @((Row "a" $true $null), (Row "b" $false "test"))).Code | Should Be 1
        (Get-TestOutcome @((Row "a" $true $null))).Code | Should Be 0
    }
    It "is 200 and names the tests when any did not run, the rest passing or not" {
        foreach ($kind in "not-run", "no-result", "vm", "preflight") {
            $o = Get-TestOutcome @((Row "a" $true $null), (Row "b" $false $kind))
            $o.Code | Should Be 200
            $o.Passed | Should Be 1
            ($o.NotRun -join ",") | Should Be "b"
        }
    }
}

Describe "A lock after a reboot" {
    It "is stale when its PID now belongs to a process started at another time" {
        $d = Join-Path $TestDrive "reused"
        New-Item -ItemType Directory -Force $d | Out-Null
        $start = (Get-Process -Id $PID).StartTime.ToUniversalTime().Ticks
        Set-Content (Join-Path $d "A.lock") "$PID $($start - [TimeSpan]::TicksPerDay)"
        (Get-VmLock "A" $d).Alive | Should Be $false
        Lock-Vm "A" $PID $d | Should Be $true
        (Get-VmLock "A" $d).Alive | Should Be $true
    }
}

Describe "A test's row" {
    InModuleScope Vm {
        It "is a failed one when results.json is missing, cut short, empty or about another test" {
            foreach ($content in $null, '[{"test":"toast","pas', '', '[]', '[{"test":"other","passed":true}]') {
                $f = Join-Path $TestDrive "r.json"
                Remove-Item $f -ErrorAction SilentlyContinue
                if ($null -ne $content) { Set-Content $f $content }
                $row = Read-TestRow $f "toast" "exit 1"
                $row.test | Should Be "toast"
                $row.passed | Should Be $false
                (Get-TestOutcome @($row)).Code | Should Be 200
            }
        }
        It "is the guest's own when it can be read" {
            $f = Join-Path $TestDrive "ok.json"
            Set-Content $f '[{"test":"toast","passed":true,"kind":null}]'
            (Read-TestRow $f "toast" "").passed | Should Be $true
        }
        It "exists exactly once for every requested test" {
            $rows = @(Complete-TestRows @([pscustomobject]@{ test = "a"; passed = $true; kind = $null }) @("a", "b") "gone")
            $rows.Count | Should Be 2
            $rows[1].test | Should Be "b"
            (Get-TestOutcome $rows).Code | Should Be 200
        }
    }
}

Describe "Windows expiry" {
    InModuleScope Vm {
        It "names an expired evaluation and one ending soon, not a permanent licence" {
            (Get-WindowsExpiry 0 5).Fault | Should Match "expired"
            (Get-WindowsExpiry 0 5).DaysLeft | Should Be 0
            (Get-WindowsExpiry (29 * 1440) 2).Fault | Should Match "ends in 29 days"
            (Get-WindowsExpiry (89 * 1440) 2).Fault | Should BeNullOrEmpty
            (Get-WindowsExpiry 0 1).Fault | Should BeNullOrEmpty
            (Get-WindowsExpiry $null $null).Fault | Should BeNullOrEmpty
        }
    }
}

Describe "Where the AI key comes from" {
    InModuleScope Vm {
        $names = "ANTHROPIC_API_KEY", "HOUSESTYLE_TEST_BIFROST_KEY", "HOUSESTYLE_TEST_BIFROST_URL"
        $saved = @{}
        foreach ($n in $names) { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
        $oldDir = $script:VmDir
        $oldRepo = $script:Repo
        $script:VmDir = Join-Path $TestDrive "vm"
        $script:Repo = Join-Path $TestDrive "repo"
        New-Item -ItemType Directory -Force $script:VmDir, $script:Repo | Out-Null
        $null = git -C $script:Repo init --quiet
        $config = Join-Path $script:VmDir "config.json"
        $keyFile = Join-Path $TestDrive "key.dpapi"
        $envFile = Join-Path $script:Repo ".env"

        function Reset-Case {
            foreach ($n in $names) { [Environment]::SetEnvironmentVariable($n, $null) }
            Set-Content $envFile "ANTHROPIC_API_KEY=dummy-dotenv"
            Set-Content $keyFile (ConvertTo-SecureString "dummy-stored" -AsPlainText -Force | ConvertFrom-SecureString)
            @{ ai = @{ keyFile = $keyFile; url = "https://gateway.invalid" } } | ConvertTo-Json | Set-Content $config
        }

        try {
            It "takes ANTHROPIC_API_KEY from the shell first" {
                Reset-Case
                $env:ANTHROPIC_API_KEY = "dummy-shell"
                $env:HOUSESTYLE_TEST_BIFROST_KEY = "dummy-pair"
                $env:HOUSESTYLE_TEST_BIFROST_URL = "https://pair.invalid"
                $got = Get-AiEnv
                $got.ANTHROPIC_API_KEY | Should Be "dummy-shell"
                $got.Count | Should Be 1
            }
            It "then the gateway pair in the shell" {
                Reset-Case
                $env:HOUSESTYLE_TEST_BIFROST_KEY = "dummy-pair"
                $env:HOUSESTYLE_TEST_BIFROST_URL = "https://pair.invalid"
                $got = Get-AiEnv
                $got.HOUSESTYLE_TEST_BIFROST_KEY | Should Be "dummy-pair"
                $got.HOUSESTYLE_TEST_BIFROST_URL | Should Be "https://pair.invalid"
            }
            It "then the stored gateway key, over .env" {
                Reset-Case
                $got = Get-AiEnv
                $got.HOUSESTYLE_TEST_BIFROST_KEY | Should Be "dummy-stored"
                $got.HOUSESTYLE_TEST_BIFROST_URL | Should Be "https://gateway.invalid"
                $got.Count | Should Be 2
            }
            It "falls through to .env without a config or an ai object" {
                Reset-Case
                Remove-Item $config
                (Get-AiEnv).ANTHROPIC_API_KEY | Should Be "dummy-dotenv"
                Set-Content $config '{ }'
                (Get-AiEnv).ANTHROPIC_API_KEY | Should Be "dummy-dotenv"
            }
            It "stops when the stored key is set up but its file is missing or a field is empty" {
                Reset-Case
                Remove-Item $keyFile
                { Get-AiEnv } | Should Throw
                Reset-Case
                Set-Content $config '{ "ai": { "keyFile": "relative.dpapi", "url": "https://gateway.invalid" } }'
                { Get-AiEnv } | Should Throw
                Set-Content $config '{ "ai": { "url": "https://gateway.invalid" } }'
                { Get-AiEnv } | Should Throw
            }
            It "finds nothing when there is no key anywhere" {
                Reset-Case
                Remove-Item $config, $envFile
                Get-AiEnv | Should BeNullOrEmpty
            }
            It "names a key file it can't decrypt, without what is in it" {
                Reset-Case
                Set-Content $keyFile "dummy-not-encrypted"
                $message = ""
                try { $null = Get-AiEnv } catch { $message = $_.Exception.Message }
                $message | Should Match ([regex]::Escape($keyFile))
                $message | Should Not Match "dummy-not-encrypted"
            }
        }
        finally {
            foreach ($n in $names) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
            $script:VmDir = $oldDir
            $script:Repo = $oldRepo
        }
    }
}

# vm.ps1 test with stand-ins for everything that would touch the VM. Functions come before cmdlets of the same name.
Describe "A test run" {
    InModuleScope Vm {
        $script:LockDir = Join-Path $TestDrive "locks"
        $script:OutRoot = Join-Path $TestDrive "root"
        $script:Repo = Join-Path $TestDrive "repo"
        New-Item -ItemType Directory -Force (Join-Path $script:Repo "tests\e2e\tests") | Out-Null
        foreach ($n in "a", "b", "c") { Set-Content (Join-Path $script:Repo "tests\e2e\tests\$n.ps1") "" }
        function Invoke-Command { $false }
        function Remove-PSSession { }
        Mock Say { $script:said += $Text }
        Mock Note { }
        Mock Get-TreeManifest { @{ x = "1" } }
        Mock Get-BuildId { "abc" }
        Mock Wait-Guest { "session" }
        Mock Clear-Guest { }
        Mock Send-Files { }
        Mock Invoke-GuestStep { "" }
        Mock Get-GuestCall { $Params["test"] }
        Mock Invoke-GuestJob { $script:ran += $Code; [pscustomobject]@{ Out = ""; Err = ""; Code = 1 } }
        # "b" fails as $script:kind, the rest pass.
        Mock Read-TestRow {
            $row = [pscustomobject]@{ test = $Test; passed = $Test -ne "b"; kind = $(if ($Test -eq "b") { $script:kind }); seconds = 1; error = "boom" }
            if ($Test -eq "b" -and $script:retried) { $row | Add-Member firstTry ([pscustomobject]@{ kind = "vm" }) }
            $row
        }
        function Run($tests, $kind = "test", $retried = $false) {
            $script:ran = @(); $script:said = @(); $script:kind = $kind; $script:retried = $retried
            Invoke-Test @{ VM = "HSFACTORY"; All = $false; Test = $tests; NoAi = $false; Out = (Join-Path $TestDrive "out") }
        }

        It "runs every test in the order asked for, past a test failure" {
            Run @("c", "b", "a") | Should Be 1
            ($script:ran -join ",") | Should Be "c,b,a"
            ($script:said -join "`n") | Should Match ([regex]::Escape((Join-Path $TestDrive "out\b")))
            Get-VmLock "HSFACTORY" | Should BeNullOrEmpty
        }
        It "writes each job's host time and the setup phases" {
            $null = Run @("a")
            (Get-Content (Join-Path $TestDrive "out\results.json") -Raw) | Should Match '"jobSeconds"'
            (Get-Content (Join-Path $script:OutRoot "timings.jsonl") -Raw) | Should Match "buildSeconds"
        }
        It "only lists the tests with -DryRun, and takes no lock" {
            $script:ran = @(); $script:said = @()
            Invoke-Test @{ VM = "HSFACTORY"; All = $false; Test = @("a", "c"); NoAi = $false; DryRun = $true; Out = "" } | Should Be 0
            @($script:ran).Count | Should Be 0
            ($script:said -join "`n") | Should Match "would run 2 tests: a, c"
        }
        It "stops at once on a VM failure and records the rest as not run" {
            Run @("b", "a", "c") "vm" | Should Be 200
            ($script:ran -join ",") | Should Be "b"
            $rows = Get-Content (Join-Path $TestDrive "out\results.json") -Raw | ConvertFrom-Json
            (($rows | ForEach-Object { $_.kind }) -join ",") | Should Be "vm,not-run,not-run"
        }
        It "points at the retry's screenshot when a retry failed" {
            Mock Invoke-Command { $true }
            function Invoke-Command { $true }
            function Copy-Item { param($Path, $Destination, $FromSession, [switch]$Recurse, [switch]$Force) Set-Content (Join-Path $Destination "b.png") ""; Set-Content (Join-Path $Destination "b-retry.png") "" }
            $null = Run @("b") "test" $true
            ($script:said -join "`n") | Should Match "b-retry\.png"
        }
    }
}

# The repo's own areas.json against its own tests and source.
Describe "Tests picked for a change" {
    InModuleScope Vm {
        $repo = (Resolve-Path (Join-Path (Get-Module Vm).ModuleBase "..\..\..")).Path   # an earlier block moves $script:Repo
        $map = Get-Content (Join-Path $repo "tests\e2e\areas.json") -Raw | ConvertFrom-Json
        $all = @(Get-ChildItem (Join-Path $repo "tests\e2e\tests") -Filter *.ps1 | ForEach-Object BaseName)
        function Pick([string[]]$Files) { Select-ChangedTests $Files $all $map }
        It "names only tests and source paths that exist" {
            foreach ($t in @($map.smoke) + @($map.areas | ForEach-Object { $_.tests })) { "$t $(@($all -like $t).Count -gt 0)" | Should Be "$t True" }
            foreach ($p in @($map.areas | ForEach-Object { $_.paths })) { "$p $(Test-Path (Join-Path $repo $p))" | Should Be "$p True" }
        }
        It "runs a changed test, its recording too, with the smoke set" {
            $r = Pick "tests/e2e/tests/toast.ps1", "tests/e2e/tests/ai-conversation.recording/x.0.body"
            $r.All | Should Be $false
            (($r.Tests | Sort-Object) -join ",") | Should Be ((@($map.smoke) + "toast" + "ai-conversation" | Sort-Object) -join ",")
        }
        It "runs an area's tests for its source" {
            $r = Pick "src/FlareAI.Flare/UI/Toast.cs"
            $r.All | Should Be $false
            ($r.Tests -contains "toast") | Should Be $true
            $r.Tests.Count | Should Be (@($map.smoke).Count + 1)
        }
        It "runs everything when the harness, the fixture or a project file changes" {
            foreach ($f in "tests/e2e/FlareE2E.psm1", "tests/e2e/vm/guest/test.ps1", "src/FlareAI.Flare/FlareAI.Flare.csproj", "corpus/DigitalBanking/x.flprj") { "$f $((Pick $f).All)" | Should Be "$f True" }
        }
        It "runs everything for a source or harness file no area names, and for the shared ones" {
            foreach ($f in "src/New/A.cs", "tests/e2e/New.ps1", "src/FlareAI.Flare/Plugin.cs", "src/FlareAI.Flare/Commands.cs", "src/FlareAI.Flare/UI/PanelHost.cs", "src/FlareAI.Core/Actions/ActionRunner.cs",
                "src/FlareAI.Core/Settings/PluginSettings.cs", "tests/e2e/Reuse.ps1", "tests/e2e/vm/Turn.ps1", "tests/e2e/vm.ps1") { "$f $((Pick $f).All)" | Should Be "$f True" }
        }
        It "has an entry for every source folder" {
            $patterns = @($map.everything) + @($map.areas | ForEach-Object { $_.paths })
            $folders = @(Get-ChildItem (Join-Path $repo "src") -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
                    ForEach-Object { $_.DirectoryName.Substring($repo.Length + 1).Replace('\', '/') } | Sort-Object -Unique)
            $folders.Count -gt 5 | Should Be $true
            foreach ($d in $folders) { "$d $([bool]@($patterns | Where-Object { $_ -match "^$d/[^/]+$" }).Count)" | Should Be "$d True" }
        }
        It "names a file outside the source that no area has, and runs the smoke set for it" {
            $r = Pick "notes/new-thing.txt"
            $r.All | Should Be $false
            (($r.Tests | Sort-Object) -join ",") | Should Be ((@($map.smoke) | Sort-Object) -join ",")
            $r.Unmapped.Count | Should Be 1
        }
        It "runs nothing for docs, notes and unit tests" {
            $r = Pick "docs-site/src/a.md", "changes/x.md", "tests/FlareAI.Core.Tests/ATests.cs", "src/FlareAI.Flare/CLAUDE.md", "tests/e2e/vm/Vm.Tests.ps1"
            $r.All | Should Be $false
            @($r.Tests).Count | Should Be 0
        }
    }
}

Describe "A look spec" {
    InModuleScope Vm {
        It "passes every spec in the repo" {
            $repo = (Resolve-Path (Join-Path (Get-Module Vm).ModuleBase "..\..\..")).Path
            foreach ($f in Get-ChildItem (Join-Path $repo "tests\e2e\looks") -Filter *.json) { Test-LookSpec (Get-Content $f.FullName -Raw) | Should BeNullOrEmpty }
        }
        It "says what is wrong" {
            Test-LookSpec "{" | Should Match "not JSON"
            Test-LookSpec '{}' | Should Match "needs 'open'"
            Test-LookSpec '{"open":[{"do":"clik"}]}' | Should Match "unknown step"
            Test-LookSpec '{"open":[],"state":[]}' | Should Match "unknown field"
            Test-LookSpec '{"open":[],"states":[{"name":"A B","steps":[]}]}' | Should Match "lower-case"
        }
    }
}

Describe "docs-update and frame staleness" {
    InModuleScope Vm {
        $script:said = @()
        Mock Say { $script:said += $Text }
        Mock Invoke-Media { '[{"kind":"shot","name":"ribbon","reasons":["a changed"],"frameOnly":false},{"kind":"clip","name":"rewrite-ask-ai","reasons":["b changed"],"frameOnly":true}]' }
        function Get-Said([bool]$Branch, [string[]]$Only = @()) {
            $script:said = @(); $script:branch = $Branch
            Mock Test-BranchChangesSource { $script:branch }
            $null = Invoke-DocsUpdate @{ Only = $Only; DryRun = $true; NoPublish = $false }
            $script:said -join "`n"
        }

        It "leaves a frame-only item for main on a branch that changes the plugin" {
            $said = Get-Said $true
            $said | Should Match "left for main after merge, only the frame is stale: rewrite-ask-ai"
            $said | Should Not Match "would retake[^`n]*clips"
        }
        It "takes it on main's state, or when -Only names it" {
            Get-Said $false | Should Match "would retake[^`n]*clips: rewrite-ask-ai"
            Get-Said $true @("rewrite-ask-ai") | Should Match "would retake[^`n]*clips: rewrite-ask-ai"
        }
    }
}

Describe "Sessions and their names" {
    InModuleScope Vm {
        function New-Start([hashtable]$Set) {
            $c = @{ Verb = ""; Action = ""; VM = ""; Project = ""; Topic = ""; Command = ""; File = ""; TimeoutSec = 120; Name = ""; Type = ""; Id = ""
                Text = ""; Keys = ""; At = ""; Test = @(); All = $false; WhatIf = $false; Install = $false; Uninstall = $false
                Only = @(); Record = $false; DryRun = $false; NoPublish = $false }
            foreach ($k in $Set.Keys) { $c[$k] = $Set[$k] }
            $c
        }
        It "asks for a name before starting a session" {
            Test-VmArgs (New-Start @{ Verb = "start"; VM = "HSFACTORY" }) | Should Match "-As"
            Test-VmArgs (New-Start @{ Verb = "start"; VM = "HSFACTORY"; As = "pane-fix" }) | Should Not Match "-As"
        }
        It "hands the lock over only from its owner, with nobody able to get in between" {
            $dir = Join-Path $TestDrive "locks"
            Lock-Vm "T" $PID $dir | Should Be $true
            Move-VmLock "T" 1 $PID $dir | Should Be $false
            Move-VmLock "T" $PID $PID $dir | Should Be $true
            (Get-VmLock "T" $dir).Owner | Should Be $PID
            Lock-Vm "T" $PID $dir | Should Be $false
        }
        It "answers shot from the host, without a turn, while another run has the VM" {
            $script:LockDir = Join-Path $TestDrive "shot"
            Mock Get-State { $null }
            Mock Get-VmLock { [pscustomobject]@{ Alive = $true; Owner = 1 } }
            Mock Save-Thumbnail { }
            Mock Request-Turn { throw "queued" }
            Mock Say { }
            Mock Note { }
            Invoke-Shot @{ VM = "HSFACTORY"; Out = (Join-Path $TestDrive "shot\a.png"); Window = $false; As = "x" } | Should Be 0
            Assert-MockCalled Save-Thumbnail 1
        }
    }
}

Describe "The weekly run and the daily check" {
    InModuleScope Vm {
        Context "a weekly run that breaks" {
        It "checks and tells first, whatever the weekly run does" {
            $script:order = @()
            Mock Invoke-HealthCheck { $script:order += "check"; 0 }
            Mock Invoke-WeeklyFresh { $script:order += "weekly"; throw "disk full" }
            Mock Say { }
            Invoke-Health @{ Install = $false; Uninstall = $false } | Should Be 0
            ($script:order -join ",") | Should Be "check,weekly"
        }
        }
        It "puts release back to both runs when the weekly kept run differs" {
            $script:OutRoot = Join-Path $TestDrive "out"; $script:VmDir = Join-Path $TestDrive "vmdir"
            New-Item -ItemType Directory -Force $script:VmDir | Out-Null
            $file = Join-Path $script:OutRoot "release\reuse-compare.json"
            foreach ($c in "a", "b", "c") { Add-ReuseComparison $file $c @() }
            $script:Repo = Join-Path $TestDrive "repo"
            New-Item -ItemType Directory -Force (Join-Path $script:Repo "tests\e2e\tests") | Out-Null
            Set-Content (Join-Path $script:Repo "tests\e2e\tests\toast.ps1") "#"
            Mock Invoke-WeeklyRun { [pscustomobject]@{ test = "toast"; passed = [bool]($With -contains "-FreshEach"); kind = $null } }
            Mock Say { }
            Invoke-WeeklyFresh ([datetime]"2026-12-27 09:00") | Should Be $true
            Test-ReusePromoted $file | Should Be $false
            Get-ReuseStatus $file | Should Match "0 of 3 clean matches.*toast"
        }
    }
}

Describe "the guest's test job" {
    $guest = "$here\guest\test.ps1"
    function Get-RunnerArgs([bool]$Fresh) {
        $seen = New-Object System.Collections.ArrayList
        function powershell.exe { foreach ($x in $args) { [void]$seen.Add($x) }; $global:LASTEXITCODE = 0 }
        $a = [pscustomobject]@{ test = "toast"; fresh = $Fresh }
        $Tree = "C:\tree"; $HsRoot = "C:\hsvm"
        & $guest
        $seen.ToArray()
    }
    It "passes -FreshEach to the runner whole" {
        (Get-RunnerArgs $true)[-1] | Should Be "-FreshEach"
    }
    It "passes the kept file otherwise" {
        $got = Get-RunnerArgs $false
        $got[-2] | Should Be "-KeptFile"
        $got[-1] | Should Be "C:\hsvm\kept.json"
    }
}

Describe "Recorded answers and the live model" {
    Import-Module "$here\..\FlareE2E.psm1" -Force
    $tests = "$here\..\tests"

    It "replays by default, and asks the model in a release check unless the test says it can't" {
        $saved = Join-Path $TestDrive "saved.ps1"; Set-Content $saved 'Start-FlareE2E -Ai -Recording (Join-Path $PSScriptRoot "x.recording")'
        $only = Join-Path $TestDrive "only.ps1"; Set-Content $only "# Replay-only: two identical steps.`r`nStart-FlareE2E -Ai"
        $live = Join-Path $TestDrive "live.ps1"; Set-Content $live 'Start-FlareE2E -Ai'
        Get-E2ERecordedReason $saved $false | Should Be "a development run replays by default"
        Get-E2ERecordedReason $saved $true | Should BeNullOrEmpty
        Get-E2ERecordedReason $only $true | Should Be "two identical steps."
        Get-E2ERecordedReason $live $false | Should BeNullOrEmpty
    }

    It "has a reason on every test that answers from its own recording" {
        foreach ($f in Get-ChildItem $tests -Filter ai-*.ps1) {
            if ((Get-Content $f.FullName -Raw) -notmatch 'ReplayGateway') { continue }
            "$($f.BaseName) $([bool](Get-E2EReplayOnly $f.FullName))" | Should Be "$($f.BaseName) True"
        }
    }

    It "passes -Live from the guest job to the runner" {
        $seen = New-Object System.Collections.ArrayList
        function powershell.exe { foreach ($x in $args) { [void]$seen.Add($x) }; $global:LASTEXITCODE = 0 }
        $a = [pscustomobject]@{ test = "toast"; fresh = $false; live = $true }
        $Tree = "C:\tree"; $HsRoot = "C:\hsvm"
        & "$here\guest\test.ps1"
        $seen[$seen.Count - 1] | Should Be "-Live"
    }

    It "takes -Live only with test, and not while recording" {
        Test-VmArgs (New-Cli @{ Verb = "look"; Live = $true }) | Should Be "-Live only works with test"
        Test-VmArgs (New-Cli @{ Verb = "test"; Live = $true; Record = $true; All = $true }) | Should Match "use one"
    }
}

Describe "A Flare that will not close" {
    . "$here\guest\flare-state.ps1"
    Mock Start-Sleep { }
    Mock Stop-Process { }

    It "stops the job before any settings are restored" {
        Mock Get-Process { [pscustomobject]@{ HasExited = $false } }
        { Stop-FlareForRestore } | Should Throw "would not close"
    }
    It "returns once Flare is gone" {
        Mock Get-Process { }
        { Stop-FlareForRestore } | Should Not Throw
    }
    It "is what both restores wait on" {
        (Get-Content "$here\Guest.ps1" -Raw) | Should Match 'Stop-FlareForRestore\s+if \(\$newBaseline'
        (Get-Content "$here\..\FlareE2E.psm1" -Raw) | Should Match 'Stop-FlareForRestore'
    }
}

Describe "Files the harness and the plugin build read" {
    $map = Get-Content "$here\..\areas.json" -Raw | ConvertFrom-Json

    It "runs everything for each" {
        $all = "lint-menu", "one-go-to", "setup-team-guide", "toast"
        foreach ($f in "scripts/FlareApp.ps1", "scripts/install-plugin.ps1", "scripts/Find-Flare.ps1", "scripts/bootstrap.ps1", "ref/B3.AppKit/B3.AppKit.cs", "tools/FlareAI.Updater/Program.cs", "Directory.Build.props", "FlareAI.sln") {
            "$f $((& (Get-Module Vm) { param($f, $all, $map) Select-ChangedTests @($f) $all $map } $f $all $map).All)" | Should Be "$f True"
        }
    }
    It "has every script the harness loads under everything" {
        $loaded = Get-ChildItem "$here\.." -Recurse -Include *.ps1, *.psm1 | Where-Object { $_.Name -notlike "*.Tests.ps1" } |
            ForEach-Object { [regex]::Matches((Get-Content $_.FullName -Raw), '(?<=(\.|&|Join-Path \$repo)\s*\(?[^\r\n]{0,60})scripts\\[\w-]+\.ps1') } | ForEach-Object { $_.Value.Replace("\", "/") } | Sort-Object -Unique
        @($loaded) -contains "scripts/FlareApp.ps1" | Should Be $true
        foreach ($f in $loaded) { "$f $(@($map.everything | Where-Object { $f -like $_ }).Count -gt 0)" | Should Be "$f True" }
    }
}


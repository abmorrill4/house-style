# Pester 3. The parts of the screenshot and video tooling that need no VM and no Flare. media.test.mjs covers media.mjs.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$entry = Join-Path $here "..\vm.ps1"

function Invoke-Vm([string]$Arguments) {
    $out = cmd /c "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$entry`" $Arguments 2>&1"
    @{ Code = $LASTEXITCODE; Text = "$out" }
}

Describe "docs media scripts" {
    It "parse" {
        $files = @(Get-ChildItem $here -Filter *.ps*1) + (Get-Item "$here\..\vm\Media.ps1") + (Get-Item "$here\..\vm\guest\media.ps1")
        foreach ($f in $files) {
            $errors = $null
            [void][Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$null, [ref]$errors)
            "$($f.Name): $(@($errors).Count)" | Should Be "$($f.Name): 0"
        }
    }
    It "compile their native helpers" {
        Import-Module "$here\Input.psm1", "$here\Steps.psm1" -Force -DisableNameChecking
        if (-not ("ReplayGateway" -as [type])) { Add-Type -Path "$here\ReplayGateway.cs" -ReferencedAssemblies System, System.Web.Extensions }
        ("ReplayGateway" -as [type]).Name | Should Be "ReplayGateway"
    }
    It "export what the guest scripts call from Steps.psm1" {
        $defined = [regex]::Matches((Get-Content "$here\Steps.psm1" -Raw), '(?m)^function ([\w-]+)') | ForEach-Object { $_.Groups[1].Value }
        $module = Import-Module "$here\Steps.psm1" -Force -DisableNameChecking -PassThru
        foreach ($f in Get-ChildItem "$here\..\vm\guest" -Filter *.ps1) {
            $s = Get-Content $f.FullName -Raw
            if ($s -notmatch 'Steps\.psm1') { continue }
            foreach ($n in $defined) {
                if ($s -match "(?<![\w-])$n(?![\w-])" -and $s -notmatch "function $n\b") { "$($f.Name) $n $($module.ExportedFunctions.ContainsKey($n))" | Should Be "$($f.Name) $n True" }
            }
        }
    }
    It "records only what a replay needs, and only a 200" {
        # A made-up gateway answer with the account's details in it.
        $answer = '{"id":"msg_made_up","object":"chat.completion","model":"m","service_tier":"default","usage":{"total_tokens":3},' +
            '"choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"<p>it''s</p>","extra":"x"}}],' +
            '"extra_fields":{"request_id":"req_madeup","provider_response_headers":{"Anthropic-Organization-Id":"00000000-0000-0000-0000-000000000000","Anthropic-Workspace-Id":"wrkspc_madeup","Request-Id":"req_madeup"}}}'
        $dir = Join-Path $TestDrive "recordings"
        New-Item -ItemType Directory -Force $dir | Out-Null
        $request = [Text.Encoding]::UTF8.GetBytes("{}")
        [ReplayGateway]::Save($dir, "refused", 429, $answer, 5, $request) | Should Be $false
        @(Get-ChildItem $dir).Count | Should Be 0
        [ReplayGateway]::Save($dir, "ok", 200, $answer, 5, $request) | Should Be $true
        $body = [IO.File]::ReadAllText((Join-Path $dir "ok.0.body"))
        $body | Should Not Match "extra_fields|headers|Organization|Workspace|Request-Id|req_|wrkspc_|msg_|[0-9a-f]{8}-[0-9a-f]{4}-|service_tier"
        $kept = $body | ConvertFrom-Json
        $kept.choices[0].message.content | Should Be "<p>it's</p>"
        $kept.choices[0].finish_reason | Should Be "stop"
        $kept.usage.total_tokens | Should Be 3
    }
    It "passes the media tests" {
        $out = cmd /c "node --test `"$here\media.test.mjs`" 2>&1"
        if ($LASTEXITCODE) { Write-Host ($out -join "`n") }
        $LASTEXITCODE | Should Be 0
    }
}

Describe "vm.ps1 docs verbs" {
    It "wants a clip name" {
        $r = Invoke-Vm "docs-video -DryRun"
        $r.Code | Should Be 201
        $r.Text | Should Match "needs -Name"
    }
    It "keeps -DryRun to the docs verbs" {
        (Invoke-Vm "status -DryRun").Code | Should Be 201
    }
    It "keeps -NoPublish to docs-update" {
        (Invoke-Vm "docs-shots -NoPublish -DryRun").Code | Should Be 201
    }
    It "lists what docs-update would do without a VM" {
        $r = Invoke-Vm "docs-update -DryRun"
        $r.Code | Should Be 0
        $r.Text | Should Match "current|would retake"
    }
    It "names a shot or clip that -Only doesn't know" {
        $r = Invoke-Vm "docs-update -Only nope -DryRun"
        $r.Code | Should Be 200
        $r.Text | Should Match "no such shot or clip: nope"
    }
}

Describe "crop rectangles from the harness" {
    # A stand-in for FlareE2E.psm1: the hook's answers and one ribbon button, no Flare.
    $fake = New-Module -Name FlareE2E -ScriptBlock {
        function Send-E2E($Verb, $Arg, $Extra) { [pscustomobject]@{ value = [pscustomobject]@{ x = 10; y = 20; width = 30; height = 40 } } }
        function Get-FlareWindow {
            $w = New-Object psobject
            $w | Add-Member -MemberType ScriptMethod -Name FindAllDescendants -Value { } -PassThru
        }
        function Get-RibbonButton($Label) {
            $b = [pscustomobject]@{ BoundingRectangle = [pscustomobject]@{ X = 1; Y = 2; Width = 3; Height = 100 } }
            $b | Add-Member -MemberType ScriptMethod -Name FindAllChildren -Value { } -PassThru
        }
        $script:CT = @{ Button = 1; Text = 2 }
        $script:Cf = New-Object psobject
        foreach ($m in "ByControlType", "ByFrameworkId") {
            $script:Cf | Add-Member -MemberType ScriptMethod -Name $m -Value { New-Object psobject | Add-Member -MemberType ScriptMethod -Name And -Value { } -PassThru }
        }
        Export-ModuleMember -Function Send-E2E, Get-FlareWindow
    } | Import-Module -PassThru
    Import-Module "$here\Steps.psm1" -Force -DisableNameChecking

    It "are lists of four numbers that survive the trip to JSON" {
        Remove-TypeData System.Array -ErrorAction SilentlyContinue
        $rects = Get-CropRects ([pscustomobject]@{ ribbon = @("Lint Topic", "Rules"); pane = $true })
        ConvertTo-Json -InputObject @{ rects = $rects } -Depth 4 -Compress | Should Be '{"rects":[[1,2,3,100],[1,2,3,100],[10,20,30,40]]}'
    }
    It "point at the arrow of a button that has no parts" {
        $r = Get-TargetRect ([pscustomobject]@{ ribbonArrow = "Lint Topic" })
        ($r -join ",") | Should Be "1,64,3,38"
    }
    It "read a pane control from the hook" {
        $r = Get-TargetRect ([pscustomobject]@{ pane = [pscustomobject]@{ kind = "button"; text = "Change" } })
        ($r -join ",") | Should Be "10,20,30,40"
    }

    Remove-Module $fake, Steps
}

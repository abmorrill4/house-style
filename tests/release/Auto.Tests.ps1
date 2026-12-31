# Pester 3. scripts\release\auto.ps1 in a throwaway checkout with stand-ins for releases.mjs and release.ps1. No task is
# registered, no VM is touched and nothing is released.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$source = (Resolve-Path (Join-Path $here '..\..')).Path

$release = @'
param([switch]$Rerun, [string]$ResultsRoot)
Add-Content $env:HS_AUTO_LOG "release $(if ($Rerun) { 'rerun' }) $(git -C (Split-Path $PSScriptRoot) rev-parse HEAD)"
$codes = @("$env:HS_AUTO_CODES" -split ',')
$n = @(Get-Content $env:HS_AUTO_LOG).Count
exit [int]$codes[$n - 1]
'@
$state = @'
import { execFileSync } from 'node:child_process';
if (process.env.HS_AUTO_DOWN) { console.error('releases: unreachable'); process.exit(1); }
const git = (...args) => execFileSync('git', args, { cwd: import.meta.dirname, encoding: 'utf8' }).trim();
git('fetch', '-q', 'origin', 'main');   // as releases.mjs does
const tip = process.env.HS_AUTO_TIP || git('rev-parse', 'origin/main');
console.log(JSON.stringify({ due: !process.env.HS_AUTO_WAIT, why: process.env.HS_AUTO_WAIT || 'A change waits.', tip }));
'@

Describe 'auto.ps1' {
    $env:HS_AUTO_LOG = Join-Path $TestDrive 'auto.log'
    BeforeEach {
        $script:root = Join-Path $env:TEMP ('auto-' + [guid]::NewGuid().ToString('N'))
        $script:repo = Join-Path $script:root 'job'
        $script:other = Join-Path $script:root 'other'
        $script:results = Join-Path $script:root 'results'
        git init -q --bare (Join-Path $script:root 'origin.git')
        git -C (Join-Path $script:root 'origin.git') symbolic-ref HEAD refs/heads/main
        git init -q $script:other
        git -C $script:other symbolic-ref HEAD refs/heads/main
        foreach ($c in ('user.email t@example.com', 'user.name t', 'commit.gpgsign false', 'core.autocrlf false')) { $k, $v = $c -split ' '; git -C $script:other config $k $v }
        New-Item -ItemType Directory -Force "$script:other\scripts\release" | Out-Null
        Copy-Item "$source\scripts\release\auto.ps1" "$script:other\scripts\release"
        Set-Content "$script:other\scripts\release.ps1" $release
        Set-Content "$script:other\scripts\release\releases.mjs" $state
        git -C $script:other add -A; git -C $script:other commit -q -m base
        git -C $script:other remote add origin (Join-Path $script:root 'origin.git')
        git -C $script:other push -q origin main
        git clone -q (Join-Path $script:root 'origin.git') $script:repo
        git -C $script:repo config housestyle.releasejob true
        $env:HS_AUTO_CODES = "0"; $env:HS_AUTO_WAIT = ""; $env:HS_AUTO_DOWN = ""; $env:HS_AUTO_TIP = ""
        Remove-Item $env:HS_AUTO_LOG -ErrorAction SilentlyContinue
    }
    AfterEach { Remove-Item $script:root -Recurse -Force -ErrorAction SilentlyContinue }
    AfterAll { foreach ($v in 'LOG', 'CODES', 'WAIT', 'DOWN', 'TIP') { Remove-Item "Env:HS_AUTO_$v" -ErrorAction SilentlyContinue } }

    function Turn([string]$In = $script:repo) {
        $script:output = powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$In\scripts\release\auto.ps1" -ResultsRoot $script:results | Out-String
        $LASTEXITCODE
    }
    function Released { @(Get-Content $env:HS_AUTO_LOG -ErrorAction SilentlyContinue | ForEach-Object { ($_ -replace '[0-9a-f]{40}$', '').Trim() }) }

    It 'releases the newest commit of main from its own checkout, whatever was left there' {
        Set-Content "$script:other\new.txt" "x"
        git -C $script:other add -A; git -C $script:other commit -q -m "Merged"; git -C $script:other push -q origin main
        Set-Content "$script:repo\left.txt" "x"; Set-Content "$script:repo\scripts\release.ps1" "broken"
        Turn | Should Be 0
        Released | Should Be 'release'
        (Get-Content $env:HS_AUTO_LOG) | Should Match "$(git -C $script:other rev-parse HEAD)$"
        Test-Path "$script:repo\left.txt" | Should Be $false
        Get-Content "$script:results\job.log" -Raw | Should Match 'release\.ps1 ended with 0'
    }
    It 'does nothing when nothing is due, and logs why' {
        $env:HS_AUTO_WAIT = "Releases are on hold."
        Set-Content "$script:other\new.txt" "x"
        git -C $script:other add -A; git -C $script:other commit -q -m "Merged"; git -C $script:other push -q origin main
        Turn | Should Be 0
        Test-Path "$script:repo\new.txt" | Should Be $false   # main's newest files come only with a release that is due
        Released | Should BeNullOrEmpty
        Get-Content "$script:results\job.log" -Raw | Should Match 'on hold'
    }
    It 'gives failed tests one rerun, and only one' {
        $env:HS_AUTO_CODES = "2,2"
        Turn | Should Be 2
        (Released) -join ',' | Should Be 'release,release rerun'
        Remove-Item $env:HS_AUTO_LOG
        $env:HS_AUTO_CODES = "1"
        Turn | Should Be 1
        (Released) -join ',' | Should Be 'release'
    }
    It 'goes on from an earlier check of the same commit' {
        New-Item -ItemType Directory -Force "$script:results\1" | Out-Null
        Set-Content "$script:results\1\release-check.json" "{ ""commit"": ""$(git -C $script:repo rev-parse HEAD)"" }"
        Turn | Should Be 0
        Released | Should Be 'release rerun'
    }
    It 'waits a turn when main moves while it looks' {
        $env:HS_AUTO_TIP = "0" * 40
        Turn | Should Be 0
        Released | Should BeNullOrEmpty
    }
    It 'fails, and releases nothing, when GitHub or the origin is out of reach' {
        $env:HS_AUTO_DOWN = "1"
        Turn | Should Be 1
        $env:HS_AUTO_DOWN = ""
        git -C $script:repo remote set-url origin (Join-Path $script:root 'gone.git')
        Turn | Should Be 1
        $script:output | Should Match 'could not finish'
        Released | Should BeNullOrEmpty
    }
    It 'refuses to run in any other checkout, and leaves its files alone' {
        Set-Content "$script:other\mine.txt" "x"
        Turn $script:other | Should Be 1
        $script:output | Should Match 'not the release job'
        Test-Path "$script:other\mine.txt" | Should Be $true
        Released | Should BeNullOrEmpty
    }
}

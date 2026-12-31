# A team style guide kept in a Git clone (#540). The clone is behind its server: the pane says the guide has changed,
# for Lint Topic and Lint Project, and stops saying so after a pull. When the check can't be made the team guide line
# says why, without slowing a lint. A guide folder that isn't a clone says nothing. Needs Git and the internet on the VM.
param($Fixture)
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$clone = Join-Path (Get-E2ERoot) "guide-clone-$stamp"
$plain = Join-Path (Get-E2ERoot) "guide-plain-$stamp"

function Run-Git([string]$Arguments) {
    $out = & cmd.exe /c "git -C `"$clone`" -c user.name=e2e -c user.email=e2e@example.com $Arguments 2>&1"
    if ($LASTEXITCODE) { throw "git $Arguments failed: $($out -join ' ')" }
}

# A clone that stopped at an old release, so the server's branch has commits it has never had.
New-Item -ItemType Directory -Force $clone | Out-Null
Run-Git "init -q"
Run-Git "remote add origin https://github.com/abmorrill4/house-style.git"
Run-Git "fetch -q origin refs/tags/v0.3.9"
Run-Git "checkout -q -b main FETCH_HEAD"
Run-Git "config branch.main.remote origin"
Run-Git "config branch.main.merge refs/heads/main"
# The team guide is an untracked folder inside the clone, so a pull never touches it.
$guide = Join-Path $clone "team-guide"
foreach ($to in $guide, $plain) {
    Copy-Item (Join-Path $clone "styleguide") $to -Recurse
    Remove-Item (Join-Path $to "Content\Resources\StyleGuide\Google") -Recurse -Force
}

$script:last = $null
function Start-With([string]$Guide) {
    $script:run = Start-FlareE2E -Fixture $Fixture -Force -Fresh -Settings @{ StyleLayers = $Guide }
    $script:last = $null
    Send-E2E open (Join-Path $script:run.Project "Content\billpay\faq.htm") | Out-Null
}
function Lint([string]$Button = "Lint Topic") {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    Invoke-Ribbon $Button
    $p = Wait-Until { $s = Wait-PaneDone; if ($s.pane.panel.id -ne $script:last) { $s.pane.panel } } 180 "a new $Button result"
    $script:last = $p.id
    Write-Host "   ($Button took $([int]$watch.Elapsed.TotalSeconds) s; guide line: $($p.guideLine); status: $($p.status))"
    return $p
}
function Says($p) { "$($p.status) $($p.guideLine)" }
# The check runs behind a lint, so lint until its answer shows.
function Lint-Until([string]$Text, [string]$Button = "Lint Topic") {
    Wait-Until { $p = Lint $Button; if ((Says $p) -like "*$Text*") { $p } else { Start-Sleep -Seconds 3 } } 120 "the pane to say '$Text'"
}
$changed = "The team style guide team-guide has changed. Pull it to get the latest rules."

# 1. Behind the server.
Start-With $guide
Lint-Until $changed | Out-Null
Save-E2EScreenshot "guide-update-changed"
$p = Lint "Lint Project"
Assert-E2E ((Says $p) -like "*$changed*") "Lint Project says the guide changed (guide line: $($p.guideLine); status: $($p.status))"
Save-E2EScreenshot "guide-update-changed-project"

# 2. Pulled.
Run-Git "pull -q --ff-only"
Send-E2E open (Join-Path $run.Project "Content\billpay\faq.htm") | Out-Null
$p = Lint
Assert-E2E ((Says $p) -notlike "*has changed*") "no notice after a pull (guide line: $($p.guideLine); status: $($p.status))"
Assert-E2E ((Says $p) -notlike "*Couldn't check*") "no problem note after a pull (guide line: $($p.guideLine))"

# 3. Can't check. A commit of our own moves the branch, so the next lint asks again without waiting a minute.
Run-Git "remote set-url origin git@github.com:abmorrill4/house-style.git"
Run-Git "commit -q --allow-empty -m one"
Lint-Until "Couldn't check team-guide for updates because its Git address doesn't start with https." | Out-Null
# A server that never answers: the lint doesn't wait for it.
Run-Git "remote set-url origin https://192.0.2.1/guide.git"
Run-Git "commit -q --allow-empty -m two"
$watch = [Diagnostics.Stopwatch]::StartNew()
$p = Lint
Assert-E2E ($watch.Elapsed.TotalSeconds -lt 15) "the lint didn't wait for the server ($([int]$watch.Elapsed.TotalSeconds) s)"
# The answer arrives behind a lint, once git has given up: lint until the pane names it.
$p = Lint-Until "because the Git server"
Assert-E2E ($p.guideLine -match "Couldn't check team-guide for updates because (the Git server couldn't be reached|the Git server took too long to answer)\.") "a server that doesn't answer is named (guide line: $($p.guideLine))"
Save-E2EScreenshot "guide-update-unreachable"
$log = Get-Content (Join-Path $run.AppData "diag.log") -ErrorAction SilentlyContinue
Assert-E2E (@($log).Count -gt 0) "diag.log was written"
Assert-E2E (@($log | Where-Object { $_ -match "Exception" }).Count -eq 0) "diag.log shows no errors"

# 4. No Git on this computer.
$path = $env:PATH
try {
    $env:PATH = (($path -split ';') | Where-Object { $_ -notmatch '\\Git\\' }) -join ';'
    Start-With $guide
}
finally { $env:PATH = $path }
Lint-Until "Couldn't check team-guide for updates because Git isn't installed on this computer." | Out-Null
Save-E2EScreenshot "guide-update-no-git"

# 5. A guide folder that isn't a Git clone.
Start-With $plain
Lint | Out-Null
Start-Sleep -Seconds 5
$p = Lint
Assert-E2E ((Says $p) -notmatch "has changed|Couldn't check .* for updates") "a plain folder says nothing (guide line: $($p.guideLine); status: $($p.status))"

# Share with My Team. The writer's own rule and disabled rule go into the shared guide and their own guide is set aside.
# A target that can't be written and an own guide that can't be moved both say so and leave nothing half made. A folder
# holding only .git is accepted. A teammate who points at the folder gets the same results, and a later change to the
# team guide applies to the sharer too.
param($Fixture)
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$team = Join-Path (Get-E2ERoot) "shared-$stamp"
$locked = Join-Path (Get-E2ERoot) "shared-locked-$stamp"
$empty = Join-Path (Get-E2ERoot) "shared-empty-$stamp"
New-Item -ItemType Directory -Force $team, $locked, $empty | Out-Null
New-Item -ItemType Directory -Force (Join-Path $team ".git") | Out-Null
Set-Content (Join-Path $team ".git\HEAD") "ref: refs/heads/main"

Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public static class Res {
 [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct DEVMODE {
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName; public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields, x, y, o, f; public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
  [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName; public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, a, b, c, d, e, g, h, i; }
 [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettings(string n, int m, ref DEVMODE d);
 [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettings(ref DEVMODE d, int f);
 public static int Set(int w, int h) { var d = new DEVMODE(); d.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)); EnumDisplaySettings(null, -1, ref d); d.dmPelsWidth = w; d.dmPelsHeight = h; d.dmFields = 0x180000; return ChangeDisplaySettings(ref d, 0); }
}
"@
[void][Res]::Set(1366, 768)
trap { [void][Res]::Set(1920, 1080); break }
$run = Start-FlareE2E -Fixture $Fixture -Force -Settings @{ StyleLayers = "" }
$own = Join-Path $run.AppData "StyleGuide"
function Dialog([string]$like) { (Get-E2EState).dialogs | Where-Object { $_.title -like $like } | Select-Object -First 1 }
function Say($d) { "$($d.title) :: $(@($d.text) -join ' ')" }
Add-Type -Name BoxText -Namespace "" -MemberDefinition @"
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(string cls, string title);
[DllImport("user32.dll")] public static extern System.IntPtr GetDlgItem(System.IntPtr h, int id);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(System.IntPtr h, System.Text.StringBuilder s, int n);
"@
# The text of a Windows message box with this command's caption, or $null.
function Read-Box([string]$action) {
    $h = [BoxText]::FindWindow("#32770", "House Style $([char]0x2014) $action")
    if ($h -eq [IntPtr]::Zero) { return $null }
    $b = New-Object System.Text.StringBuilder 2000
    [void][BoxText]::GetWindowText([BoxText]::GetDlgItem($h, 0xFFFF), $b, 2000)
    "$b"
}
function Close-Dialog([string]$title, [string]$button = "OK") {
    Send-E2E dialogClick $button -Extra @{ title = $title } | Out-Null
    Wait-Until { -not (Dialog "*$title") } 15 "$title to close" | Out-Null
}

$topic = Join-Path $run.Project "Content\share-guide.htm"
Set-Content $topic -Encoding UTF8 -Value @'
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd"><head><title>Limits</title></head><body><h1>Limits</h1>
<p>You can frobnicate your daily limit. We utilize your settings to do this. Please click here.</p>
</body></html>
'@
$script:last = $null
function Lint-Topic {
    Send-E2E open $topic | Out-Null
    Invoke-Ribbon "Lint Topic"
    $p = Wait-Until { $s = Wait-PaneDone; if ($s.pane.panel.id -ne $script:last) { $s.pane.panel } } 180 "a new Lint Topic result"
    $script:last = $p.id
    return $p
}
function Row($p, $word) { @($p.rows | Where-Object { $_.excerpt -like "*$word*" }) | Select-Object -First 1 }
function Rows-Text($p) { ($p.rows | ForEach-Object { "$($_.excerpt) [$($_.source)]" }) -join " | " }

# 1. The writer's own rule (Add Rule) and a rule they disable for all projects.
Invoke-Ribbon "Add Rule"
Wait-Until { Dialog "*Add Rule" } 30 "the Add Rule window" | Out-Null
Send-E2E dialogType "frobnicate" -Extra @{ title = "Add Rule"; name = "Words or phrases to avoid" } | Out-Null
Send-E2E dialogType "adjust" -Extra @{ title = "Add Rule"; name = "Use instead" } | Out-Null
Send-E2E dialogType "Say adjust." -Extra @{ title = "Add Rule"; name = "Reason" } | Out-Null
Send-E2E dialogType "We frobnicate it." -Extra @{ title = "Add Rule"; name = "Bad example" } | Out-Null
Send-E2E dialogType "We adjust it." -Extra @{ title = "Add Rule"; name = "Good example" } | Out-Null
Wait-Until { @((Get-E2EState).dialogs | Where-Object { $_.title -like "*Add Rule" } | ForEach-Object { $_.buttons } | Where-Object { $_.text -eq "Add Rule" -and $_.enabled }).Count } 30 "Add Rule to be ready" | Out-Null
Send-E2E dialogClick "Add Rule" -Extra @{ title = "Add Rule" } -NoWait
Confirm-MessageBox "Add Rule"
Wait-Until { -not (Dialog "*Add Rule") } 30 "Add Rule to close" | Out-Null
$p = Lint-Topic
Assert-E2E ($null -ne (Row $p "frobnicate")) "the writer's own rule fires (rows: $(Rows-Text $p))"
$utilize = Row $p "utilize"
Assert-E2E ($null -ne $utilize) "utilize is flagged before it is disabled"
$index = [array]::IndexOf(@($p.rows | ForEach-Object { $_.excerpt }), $utilize.excerpt)
Send-E2E rowMenu "(select only)" -Extra @{ index = $index } | Out-Null
Send-E2E click "Disable Rule" -NoWait
Wait-Until { Dialog "*Disable Rule" } 15 "Disable Rule" | Out-Null
Send-E2E dialogClick "For all my projects" -Extra @{ title = "Disable Rule" } | Out-Null
Close-Dialog "Disable Rule"
$p = Lint-Topic
Assert-E2E ($null -eq (Row $p "utilize")) "utilize is off for the writer (rows: $(Rows-Text $p))"

function Start-Share([string]$folder, [string]$name) {
    Send-E2E command shareguide -NoWait
    Wait-Until { Dialog "*Share with My Team" } 30 "the Share with My Team dialog" | Out-Null
    Send-E2E dialogType $name -Extra @{ title = "Share with My Team"; name = "Name" } | Out-Null
    Send-E2E dialogType $folder -Extra @{ title = "Share with My Team"; name = "Folder" } | Out-Null
}
function Try-Share([string]$label) {
    Send-E2E dialogClick "Share" -Extra @{ title = "Share with My Team" } -NoWait
    Wait-Until { (Test-MessageBox "Share with My Team") -or @((Get-E2EState).dialogs | Where-Object { @($_.buttons | ForEach-Object { $_.text }) -contains "OK" -or "$($_.text)" -like "*couldn't*" }).Count } 60 "Share to answer" | Out-Null
    $all = @((Get-E2EState).dialogs)
    $all | ForEach-Object { Write-Host "   $label -> $(Say $_)"; if ($_.boxes) { $_.boxes | ForEach-Object { Write-Host "      box $($_.name): $($_.text)" } } }
    $box = Read-Box "Share with My Team"
    if ($box) { Write-Host "   $label -> box: $box" }
    Save-E2EScreenshot "share-$label"
    return $all
}

function Close-Share {
    Add-Type -AssemblyName System.Windows.Forms
    for ($i = 0; $i -lt 6; $i++) {
        if (Read-Box "Share with My Team") { Confirm-MessageBox "Share with My Team"; Wait-Until { -not (Test-MessageBox "Share with My Team") } 15 "the message box to close" | Out-Null; continue }
        $all = @((Get-E2EState).dialogs | Where-Object { $_.title -like "*Share with My Team" })
        if (-not $all.Count) { return }
        $err = @($all | Where-Object { @($_.buttons.text) -contains "OK" }) | Select-Object -First 1
        if ($err) { [System.Windows.Forms.SendKeys]::SendWait("{ENTER}") } else { [System.Windows.Forms.SendKeys]::SendWait("{ESC}") }
        Wait-Until { @((Get-E2EState).dialogs | Where-Object { $_.title -like "*Share with My Team" }).Count -lt $all.Count } 15 "a Share window to close" | Out-Null
    }
    throw "the Share dialogs stayed open"
}

# 2. A target that can't be written.
& icacls $locked /deny "$($env:USERNAME):(OI)(CI)(WD,AD)" | Out-Null
try {
    Start-Share $locked "Acme Team"
    Try-Share "locked-target" | Out-Null
    Close-Share
    Assert-E2E (@(Get-ChildItem $locked -Force).Count -eq 0) "nothing is left in the folder that can't be written"
    Assert-E2E (Test-Path $own) "the writer's own guide is still there"
    Assert-E2E ((Get-E2ESetting StyleLayers) -ne $locked) "the setting is unchanged"
}
finally { & icacls $locked /remove:d "$($env:USERNAME)" | Out-Null }

# 3. The writer's own guide can't be moved (a file in it is held open).
$held = Get-ChildItem $own -Recurse -File -Filter *.htm | Select-Object -First 1
$handle = [IO.File]::Open($held.FullName, "Open", "Read", "Read")
try {
    Start-Share $empty "Acme Team"
    Try-Share "own-held" | Out-Null
    Close-Share
    Assert-E2E (@(Get-ChildItem $empty -Force).Count -eq 0) "nothing is left when the own guide can't be moved ($(@(Get-ChildItem $empty -Force).Name -join ', '))"
    Assert-E2E (Test-Path (Join-Path $own "Content")) "the own guide is whole"
}
finally { $handle.Dispose() }

# 4. Share into a folder holding only .git, with a topic of the own guide open in Flare.
Send-E2E open $held.FullName | Out-Null
Wait-Until { $e = (Get-E2EState).editor; $e -and $e.path -eq $held.FullName } 15 "the held topic to be open" | Out-Null
Start-Share $team "Acme Team"
Save-E2EScreenshot "share-dialog"
Try-Share "git-folder" | Out-Null
if (-not (Read-Box "Share with My Team")) {
    # Refused because Flare holds the open topic. The message asks to close it, so close it and share again.
    Close-Share
    Assert-E2E (@(Get-ChildItem $team -Force).Name -join "," -eq ".git") "a refused share leaves only .git"
    Send-E2E open $held.FullName | Out-Null
    Wait-Until { $e = (Get-E2EState).editor; $e -and $e.path -eq $held.FullName } 15 "the held topic to be open" | Out-Null
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.SendKeys]::SendWait("^{F4}")
    Wait-Until { $e = (Get-E2EState).editor; -not ($e -and $e.path -eq $held.FullName) } 15 "the held topic to close" | Out-Null
    Start-Share $team "Acme Team"
    Try-Share "after-close" | Out-Null
}
$done = Read-Box "Share with My Team"
Assert-E2E ($done -like "*Your team can now use Acme Team*") "Share says the team can use it (got: $done)"
Confirm-MessageBox "Share with My Team"
Wait-Until { -not (Test-MessageBox "Share with My Team") } 15 "the message box to close" | Out-Null
Assert-E2E ((Get-E2ESetting StyleLayers) -eq $team) "House Style uses the shared guide"
Assert-E2E (Test-Path (Join-Path $team "StyleGuide.flprj")) "the guide project is there"
Assert-E2E (Test-Path (Join-Path $team ".git\HEAD")) ".git is kept"
Assert-E2E (-not (Test-Path $own)) "the writer's own guide is set aside"
Assert-E2E (@(Get-ChildItem $run.AppData -Directory -Filter "StyleGuide.backup-*").Count -eq 1) "a backup of the own guide is kept"
$p = Lint-Topic
Assert-E2E ((Row $p "frobnicate").source -like "Acme Team*") "the writer's rule is now the team's (rows: $(Rows-Text $p))"
Assert-E2E ($null -eq (Row $p "utilize")) "the disabled rule stays disabled (rows: $(Rows-Text $p))"

# 5. Sharing again is refused while a team guide is in use.
Send-E2E command shareguide -NoWait
$refused = Wait-Until { Read-Box "Share with My Team" } 30 "the refusal"
Assert-E2E ($refused -like "*You already use the team style guide Acme Team*") "Share is refused with a team guide (got: $refused)"
Confirm-MessageBox "Share with My Team"
Wait-Until { -not (Test-MessageBox "Share with My Team") } 15 "the message box to close" | Out-Null

# 6. Style Guide Settings on the shared guide, with Google's rules off and on.
function Guide-Settings {
    Send-E2E command guidesettings -NoWait
    Wait-Until { Dialog "*Style Guide Settings" } 30 "Style Guide Settings" | Out-Null
}
Guide-Settings
Save-E2EScreenshot "settings-team"
Send-E2E dialogClick "Owners approve changes" -Extra @{ title = "Style Guide Settings" } | Out-Null
Save-E2EScreenshot "settings-owners"
Send-E2E dialogClick "Anyone on the team" -Extra @{ title = "Style Guide Settings" } | Out-Null
Send-E2E dialogType "Acme Help" -Extra @{ title = "Style Guide Settings"; name = "Name" } | Out-Null
Send-E2E dialogClick "Use Google's rules too" -Extra @{ title = "Style Guide Settings" } | Out-Null
Close-Dialog "Style Guide Settings" "Save"
$p = Lint-Topic
Assert-E2E ($p.guideLine -like "*Acme Help*") "the new name is used (pane: $($p.guideLine))"
Assert-E2E ($p.guideLine -like "*Google's rules are disabled in this guide.*") "the pane says Google's rules are off (pane: $($p.guideLine))"
Assert-E2E (@($p.rows | Where-Object { $_.source -like "Google*" }).Count -eq 0) "no issue comes from Google (rows: $(Rows-Text $p))"
$without = @($p.rows).Count
Save-E2EScreenshot "google-off-pane"
Guide-Settings
Send-E2E dialogClick "Use Google's rules too" -Extra @{ title = "Style Guide Settings" } | Out-Null
Close-Dialog "Style Guide Settings" "Save"
$p = Lint-Topic
Assert-E2E ($p.guideLine -notlike "*Google's rules are disabled*") "the notice is gone with Google's rules on (pane: $($p.guideLine))"
Assert-E2E ($p.guideLine -notlike "*Couldn't check*") "a clone with no commit yet brings no update notice (pane: $($p.guideLine))"
Assert-E2E (@($p.rows).Count -ge $without) "turning Google's rules on doesn't find less ($(@($p.rows).Count) against $without)"
Write-Host "   rows with Google on: $(Rows-Text $p)"

# 7. A later change to the team guide wins: an owner enables the rule again.
$row = '(?s)\s*<tr>(?:(?!</tr>).)*<td>off</td>(?:(?!</tr>).)*</tr>'
$changed = @(Get-ChildItem (Join-Path $team "Content\Resources\StyleGuide") -Recurse -File -Filter *.htm | Where-Object { $_.FullName -notlike "*\Google\*" -and (Get-Content $_.FullName -Raw) -match $row })
Assert-E2E ($changed.Count -gt 0) "the disabled rule is written in the team's guide"
foreach ($f in $changed) {
    Write-Host "   team change in $($f.FullName.Substring($team.Length + 1))"
    [IO.File]::WriteAllText($f.FullName, ((Get-Content $f.FullName -Raw) -replace $row, ""))
}
$p = Lint-Topic
Assert-E2E ($null -ne (Row $p "utilize")) "with the team's change gone, the sharer sees utilize again (rows: $(Rows-Text $p))"

# 8. A teammate who has only the folder.
$run = Start-FlareE2E -Fixture $Fixture -Force -Settings @{ StyleLayers = $team }
$script:last = $null
$topic2 = Join-Path $run.Project "Content\share-guide.htm"
Set-Content $topic2 -Encoding UTF8 -Value (Get-Content $topic -Raw)
$topic = $topic2
$p = Lint-Topic
Assert-E2E ((Row $p "frobnicate").source -like "Acme Help*") "a teammate gets the team's rule under the guide name (rows: $(Rows-Text $p))"
Guide-Settings
Save-E2EScreenshot "teammate-settings"
Close-Dialog "Style Guide Settings" "Cancel"

Remove-Item $team, $locked, $empty -Recurse -Force -ErrorAction SilentlyContinue
[void][Res]::Set(1920, 1080)

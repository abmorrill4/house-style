# New Style Guide asks for a name and a folder, makes an empty guide project there and uses it. Style Guide Settings
# turns Google's rules off for the guide, and Lint Topic says so.
param($Fixture)
$guide = Join-Path (Get-E2ERoot) ("new-guide-" + (Get-Date -Format "yyyyMMdd-HHmmss"))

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
function Dialog([string]$Title) { (Get-E2EState).dialogs | Where-Object { $_.title -like "*$Title" } }

Invoke-RibbonMenu -Button "Style Guide Settings" -Item "New Style Guide"
Wait-Until { Dialog "New Style Guide" } 30 "the New Style Guide dialog" | Out-Null
Send-E2E dialogType "Acme Help" -Extra @{ title = "New Style Guide"; name = "Name" } | Out-Null
Send-E2E dialogType $guide -Extra @{ title = "New Style Guide"; name = "Folder" } | Out-Null
Save-E2EScreenshot "new-style-guide-dialog"
Send-E2E dialogClick "Create" -Extra @{ title = "New Style Guide" } -NoWait
Wait-Until { Test-Path (Join-Path $guide "StyleGuide.flprj") } 30 "the new guide project" | Out-Null
Confirm-MessageBox "New Style Guide"   # says the guide is in use
Assert-E2E ((Get-E2ESetting StyleLayers) -eq $guide) "House Style uses the new guide (got: $(Get-E2ESetting StyleLayers))"

# The open menu, for the screenshot.
Add-Type -AssemblyName System.Windows.Forms
& (Get-Module FlareE2E) {
    $b = Get-RibbonButton "Style Guide Settings"
    if ($b.Patterns.ExpandCollapse.IsSupported) { $b.Patterns.ExpandCollapse.Pattern.Expand() }
    else { @($b.FindAllChildren($script:Cf.ByControlType($script:CT::Button)))[-1].Patterns.Invoke.Pattern.Invoke() }
}
Start-Sleep 2
Save-E2EScreenshot "ribbon-menu"
[System.Windows.Forms.SendKeys]::SendWait("{ESC}")
Start-Sleep 1

Invoke-Ribbon "Add Rule"
Wait-Until { Dialog "Add Rule" } 30 "the Add Rule window" | Out-Null
foreach ($f in @{ "Words or phrases to avoid" = "frobnicate"; "Use instead" = "adjust"; "Reason" = "Say adjust."; "Bad example" = "We frobnicate it."; "Good example" = "We adjust it." }.GetEnumerator()) {
    Send-E2E dialogType $f.Value -Extra @{ title = "Add Rule"; name = $f.Key } | Out-Null
}
Wait-Until { @((Get-E2EState).dialogs | Where-Object { $_.title -like "*Add Rule" } | ForEach-Object { $_.buttons } | Where-Object { $_.text -eq "Add Rule" -and $_.enabled }).Count } 30 "Add Rule to be ready" | Out-Null
Send-E2E dialogClick "Add Rule" -Extra @{ title = "Add Rule" } -NoWait
Confirm-MessageBox "Add Rule"
Wait-Until { -not (Dialog "Add Rule") } 30 "Add Rule to close" | Out-Null
$rules = Get-ChildItem (Join-Path $guide "Content") -Recurse -Filter *.htm | Where-Object { (Get-Content $_.FullName -Raw) -like "*frobnicate*" }
Assert-E2E (@($rules).Count -eq 1) "Add Rule writes into the new guide"

Send-E2E command guidesettings -NoWait
Wait-Until { Dialog "Style Guide Settings" } 30 "the Style Guide Settings dialog" | Out-Null
Send-E2E dialogClick "Use Google's rules too" -Extra @{ title = "Style Guide Settings" } | Out-Null
Send-E2E dialogClick "Save" -Extra @{ title = "Style Guide Settings" } | Out-Null
Wait-Until { -not (Dialog "Style Guide Settings") } 15 "Style Guide Settings to close" | Out-Null
$saved = Get-Content (Join-Path $guide "FlareAI\guide.txt") -Raw
Assert-E2E ($saved -match "google = off") "the guide records that Google's rules are off (got: $saved)"

$topic = Join-Path $run.Project "Content\new-guide.htm"
Set-Content $topic -Encoding UTF8 -Value @'
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd"><head><title>Limits</title></head><body><h1>Limits</h1>
<p>Please click here to learn more. We frobnicate it.</p>
</body></html>
'@
Send-E2E open $topic | Out-Null
Invoke-Ribbon "Lint Topic"
$p = Wait-Until { $s = Wait-PaneDone; if ($s.pane.panel) { $s.pane.panel } } 180 "the Lint Topic result"
Assert-E2E ($p.guideLine -like "*Acme Help*") "the pane names the guide (got: $($p.guideLine))"
Assert-E2E ($p.guideLine -like "*Google's rules are disabled in this guide.*") "the pane says Google's rules are off (got: $($p.guideLine))"
Add-Type -AssemblyName UIAutomationClient
$line = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst("Descendants", (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, "Team style guide")))
Assert-E2E ($line.Current.BoundingRectangle.Height -lt 60) "the guide line is as tall as its two lines (rect: $($line.Current.BoundingRectangle))"
Assert-E2E (@($p.rows | Where-Object { $_.source -eq "Google" }).Count -eq 0) "no issue comes from Google"
Assert-E2E (@($p.rows | Where-Object { $_.excerpt -like "*frobnicate*" -and $_.source -like "Acme Help*" }).Count -eq 1) "the added rule fires under the guide's name"

# Google's rules back on, and lint finds more.
Send-E2E command guidesettings -NoWait
Wait-Until { Dialog "Style Guide Settings" } 30 "Style Guide Settings" | Out-Null
Send-E2E dialogClick "Use Google's rules too" -Extra @{ title = "Style Guide Settings" } | Out-Null
Send-E2E dialogClick "Save" -Extra @{ title = "Style Guide Settings" } | Out-Null
Wait-Until { -not (Dialog "Style Guide Settings") } 15 "Style Guide Settings to close" | Out-Null
$off = @($p.rows).Count
Invoke-Ribbon "Lint Topic"
$p = Wait-Until { $s = Wait-PaneDone; if ($s.pane.panel.guideLine -notlike "*disabled*") { $s.pane.panel } } 180 "a result with Google's rules on"
Assert-E2E (@($p.rows).Count -gt $off) "with Google's rules on, lint finds more ($(@($p.rows).Count) against $off)"

# The guide builds and opens as a Flare project.
$copy = "$guide-build"
Copy-Item $guide $copy -Recurse
$madbuild = Join-Path (Split-Path (Get-Process Flare | Select-Object -First 1).Path) "madbuild.exe"
$log = & $madbuild -project (Join-Path $copy "StyleGuide.flprj") -target HTML5 | Out-String
Assert-E2E ($log -like "*Output generated*") "the new guide builds (madbuild: $log)"
$run = Start-FlareE2E -Fixture $guide -Force
Wait-E2EDone watches (Get-E2EDone watches) 4
Save-E2EScreenshot "new-guide-opened"
Assert-E2E (@((Get-E2EState).dialogs).Count -eq 0) "the guide opens in Flare with no message"
Remove-Item $copy -Recurse -Force -ErrorAction SilentlyContinue

Remove-Item $guide -Recurse -Force -ErrorAction SilentlyContinue
[void][Res]::Set(1920, 1080)

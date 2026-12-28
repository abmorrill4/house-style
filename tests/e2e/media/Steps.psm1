# Carries out the steps of shots.json and clips\*.json in the running Flare, and finds the rectangles a shot is cropped
# to. Loaded in the VM's desktop session after FlareE2E.psm1 and Input.psm1.
Set-StrictMode -Version 2
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing

if (-not ("HsWin" -as [type])) {
    Add-Type -TypeDefinition @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class HsWin {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct DEVMODE {
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName; public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
    public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput; public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName; public short dmLogPixels;
    public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight; }
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int he, bool repaint);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettings(string d, int m, ref DEVMODE dm);
  [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsW")] public static extern int ChangeDisplaySettings(ref DEVMODE dm, int f);
  [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsW")] public static extern int RestoreDisplaySettings(IntPtr dm, int f);
  // The visible top-level window of these processes whose title contains the text.
  public static IntPtr Find(int[] pids, string title) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => { uint pid; GetWindowThreadProcessId(h, out pid); if (!IsWindowVisible(h) || Array.IndexOf(pids, (int)pid) < 0) return true;
      var t = new StringBuilder(512); GetWindowText(h, t, 512); if (t.ToString().IndexOf(title, StringComparison.OrdinalIgnoreCase) < 0) return true; found = h; return false; }, IntPtr.Zero);
    return found;
  }
  // The window as it looks, without the invisible resize border: x, y, width, height.
  public static int[] Bounds(IntPtr h) {
    RECT r; if (DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(RECT))) != 0) GetWindowRect(h, out r);
    return new[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top };
  }
}
"@
}

# ---- the screen

# The screen at the list's size for this session only. Restore-Screen puts it back.
function Set-Screen([int]$Width, [int]$Height) {
    $dpi = try { [int](Get-ItemProperty "HKCU:\Control Panel\Desktop\WindowMetrics" -Name AppliedDPI -ErrorAction Stop).AppliedDPI } catch { 96 }
    if ($dpi -ne 96) { throw "The VM's display scale is $dpi DPI, not 100%." }
    $dm = New-Object HsWin+DEVMODE
    $dm.dmSize = [Runtime.InteropServices.Marshal]::SizeOf($dm)
    [void][HsWin]::EnumDisplaySettings($null, -1, [ref]$dm)
    $dm.dmPelsWidth = $Width; $dm.dmPelsHeight = $Height; $dm.dmFields = 0x80000 -bor 0x100000
    $r = [HsWin]::ChangeDisplaySettings([ref]$dm, 0)
    if ($r -ne 0) { throw "The VM's display didn't take ${Width}x$Height (code $r)." }
    Start-Sleep 2
}

function Restore-Screen {
    [void][HsWin]::RestoreDisplaySettings([IntPtr]::Zero, 0)
}

# The VM's saved layout docks an empty pane on the right. It's gray where an open document is white: click its X.
function Close-EmptyPane {
    $w = [System.Windows.Forms.SystemInformation]::VirtualScreen.Width
    $bmp = New-Object System.Drawing.Bitmap 1, 1
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($w - 100, 400, 0, 0, $bmp.Size)
    $c = $bmp.GetPixel(0, 0)
    $g.Dispose(); $bmp.Dispose()
    if ($c.R -eq $c.G -and $c.G -eq $c.B -and $c.R -gt 200 -and $c.R -lt 250) {
        Invoke-PointerClick @(($w - 24), 156, 10, 10)
        Start-Sleep 1
    }
}

function Save-Screen([string]$Path) {
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    , @($b.Width, $b.Height)
}

# ---- finding things

function Get-FlarePids { [int[]]@(Get-Process Flare -ErrorAction SilentlyContinue | ForEach-Object Id) }

function Find-Window([string]$Title) { [HsWin]::Find((Get-FlarePids), $Title) }

function Wait-Window([string]$Title, [int]$Seconds = 60) {
    Wait-Until { $h = Find-Window $Title; if ($h -ne [IntPtr]::Zero) { $h } } $Seconds "the $Title window"
}

function ConvertTo-Rect($R) { , @([int]$R.x, [int]$R.y, [int]$R.width, [int]$R.height) }

# A named element in any of Flare's top-level windows (menus are popups of their own), through UI Automation.
function Get-UiaRect([string]$Name, [string[]]$Types, [string]$Window = "") {
    $r = & (Get-Module FlareE2E) {
        param($name, $types, $window)
        $cond = $script:Cf.ByName($name)
        if ($types) {
            $any = $script:Cf.ByControlType([FlaUI.Core.Definitions.ControlType]$types[0])
            foreach ($t in $types | Select-Object -Skip 1) { $any = $any.Or($script:Cf.ByControlType([FlaUI.Core.Definitions.ControlType]$t)) }
            $cond = $cond.And($any)
        }
        $hit = Wait-Until {
            $found = $null
            $desktop = $script:Auto.GetDesktop()
            if ($window) {
                # By its handle: a window owned by a dialog is too deep in the tree to look for by name.
                $h = [HsWin]::Find([int[]]@(Get-Process Flare | ForEach-Object Id), $window)
                if ($h -ne [IntPtr]::Zero) { $found = $script:Auto.FromHandle($h).FindFirstDescendant($cond) }
            }
            else {
                foreach ($p in @(Get-Process Flare -ErrorAction SilentlyContinue)) {
                    foreach ($top in @($desktop.FindAllChildren($script:Cf.ByProcessId($p.Id)))) { if (-not $found) { $found = $top.FindFirstDescendant($cond) } }
                }
            }
            if ($found -and $found.BoundingRectangle.Width -gt 0) { $found }
        } 15 "$name$(if ($window) { " in $window" })"
        $seen = $null
        foreach ($i in 1..20) {   # a popup slides open: wait until it has stopped
            $b = $hit.BoundingRectangle
            if ($null -ne $seen -and $b -eq $seen) { break }
            $seen = $b; Start-Sleep -Milliseconds 150
        }
        , @([int]$seen.X, [int]$seen.Y, [int]$seen.Width, [int]$seen.Height)
    } $Name $Types $Window
    , @($r)
}

function Get-TabRect { Get-UiaRect "House Style" "TabItem" }

function Get-RibbonRect([string]$Label, [switch]$Arrow) {
    $r = & (Get-Module FlareE2E) {
        param($label, $arrow)
        $b = Get-RibbonButton $label
        $parts = @($b.FindAllChildren($script:Cf.ByControlType($script:CT::Button)))
        $x = $b.BoundingRectangle
        if ($parts.Count -ge 2) { $x = $parts[$(if ($arrow) { -1 } else { 0 })].BoundingRectangle }
        elseif ($arrow) { , @([int]$x.X, [int]($x.Y + $x.Height * 0.62), [int]$x.Width, [int]($x.Height * 0.38)); return }   # the lower third holds the arrow
        , @([int]$x.X, [int]$x.Y, [int]$x.Width, [int]$x.Height)
    } $Label ([bool]$Arrow)
    , @($r)
}

# The House Style tab's groups and buttons, their captions included.
function Get-RibbonStripRects {
    & (Get-Module FlareE2E) {
        [void](Get-RibbonButton "Settings")   # selects the tab
        $tab = (Get-FlareWindow).FindFirstDescendant($script:Cf.ByName("House Style").And($script:Cf.ByControlType($script:CT::TabItem)))
        foreach ($e in $tab.FindAllDescendants()) {
            $b = $e.BoundingRectangle
            if ($b.Width -gt 0 -and $b.Height -gt 0) { , @([int]$b.X, [int]$b.Y, [int]$b.Width, [int]$b.Height) }
        }
    }
}

# The issues pane and its title bar, which is Flare's.
function Get-PaneRects {
    , (ConvertTo-Rect (Send-E2E bounds -Extra @{ kind = "pane" }).value)
    & (Get-Module FlareE2E) {
        $w = Get-FlareWindow
        $titles = $w.FindAllDescendants($script:Cf.ByFrameworkId("WPF").And($script:Cf.ByControlType($script:CT::Text)))
        foreach ($t in $titles | Where-Object { $_.Name -like "House Style Issues*" -and -not $_.Properties.IsOffscreen.ValueOrDefault }) {
            $b = $t.BoundingRectangle
            , @([int]$b.X, [int]$b.Y, [int]$b.Width, [int]$b.Height)
        }
    }
}

function Get-CropRects($Crop) {
    $rects = New-Object System.Collections.Generic.List[object]
    foreach ($p in $Crop.PSObject.Properties) {
        switch ($p.Name) {
            "window" { $rects.Add([HsWin]::Bounds((Find-Window " - MadCap Flare"))) }
            "dialog" { $rects.Add([HsWin]::Bounds((Wait-Window $p.Value))) }
            "ribbon" { foreach ($label in $p.Value) { $rects.Add((Get-RibbonRect $label)) } }
            "ribbonStrip" {
                $strip = @(Get-RibbonStripRects)
                foreach ($r in $strip) { $rects.Add($r) }
                # A little air right of the last tab, which would otherwise touch the edge.
                $right = ($strip | ForEach-Object { $_[0] + $_[2] } | Measure-Object -Maximum).Maximum
                $top = ($strip | ForEach-Object { $_[1] } | Measure-Object -Minimum).Minimum
                $rects.Add(@([int]$right, [int]$top, 8, 1))
            }
            "pane" { foreach ($r in Get-PaneRects) { $rects.Add($r) } }
            "menus" { foreach ($name in $p.Value) { $rects.Add((Get-UiaRect $name "MenuItem", "Button")) } }
            "region" { $rects.Add(@($p.Value)) }   # fixed: the screen and Flare's layout are the same every run
            default { throw "Unknown crop $($p.Name)" }
        }
    }
    , @($rects.ToArray())
}

# Flare's Track Changes on the Review tab. Flare remembers it, so a run that turns it on turns it off again.
$script:Tracking = $false
function Set-TrackChanges([bool]$On) {
    if (-not $On -and -not $script:Tracking) { return }
    & (Get-Module FlareE2E) {
        param($want)
        $w = Get-FlareWindow
        $w.FindFirstDescendant($script:Cf.ByName("Review").And($script:Cf.ByControlType($script:CT::TabItem))).Patterns.SelectionItem.Pattern.Select()
        $b = Wait-Until { (Get-FlareWindow).FindFirstDescendant($script:Cf.ByName("Track Changes")) } 15 "the Track Changes button"
        if (("$($b.Patterns.Toggle.Pattern.ToggleState)" -eq "On") -ne $want) { $b.Click(); Start-Sleep 1 }
    } $On
    $script:Tracking = $On
}

# ---- steps

function Get-TargetRect($On) {
    if ($On.PSObject.Properties["tab"]) { return , (Get-TabRect) }
    if ($On.PSObject.Properties["ribbon"]) { return , (Get-RibbonRect $On.ribbon) }
    if ($On.PSObject.Properties["ribbonArrow"]) { return , (Get-RibbonRect $On.ribbonArrow -Arrow) }
    if ($On.PSObject.Properties["pane"]) { return , (ConvertTo-Rect (Send-E2E bounds $On.pane.text -Extra @{ kind = $On.pane.kind }).value) }
    if ($On.PSObject.Properties["dialog"]) { return , (ConvertTo-Rect (Send-E2E dialogBounds $On.dialog.name -Extra @{ title = $On.dialog.title }).value) }
    if ($On.PSObject.Properties["menu"]) { return , (Get-UiaRect $On.menu "MenuItem", "Button") }
    if ($On.PSObject.Properties["uia"]) { return , (Get-UiaRect $On.uia.name @() $On.uia.window) }
    throw "Unknown target $($On | ConvertTo-Json -Compress)"
}

function Get-DialogState([string]$Title) { @((Get-E2EState).dialogs | Where-Object { $_.title -like "*$Title*" })[0] }

function ConvertTo-Table($Object) {
    $h = @{}
    if ($Object) { foreach ($p in $Object.PSObject.Properties) { $h[$p.Name] = $p.Value } }
    $h
}

function Invoke-Step($Step) {
    $has = { param($n) [bool]$Step.PSObject.Properties[$n] }
    switch ($Step.do) {
        "open" {
            Send-E2E open (Join-Path (& (Get-Module FlareE2E) { $script:Run.Project }) $Step.topic) | Out-Null
            $leaf = Split-Path $Step.topic -Leaf
            Wait-Until { $e = (Get-E2EState).editor; $e -and $e.path -like "*$leaf" } 30 "$leaf to open" | Out-Null
            Start-Sleep 2
            [void][HsWin]::SetForegroundWindow((Find-Window " - MadCap Flare"))
        }
        "click" { Invoke-PointerClick (Get-TargetRect $Step.on) }
        "hover" { $r = Get-TargetRect $Step.on; Move-Pointer ([int]($r[0] + $r[2] / 2)) ([int]($r[1] + $r[3] / 2)) }
        "type" { Send-Text $Step.text }
        "keys" { [System.Windows.Forms.SendKeys]::SendWait($Step.keys); Start-Sleep -Milliseconds 700 }
        "select" { Send-E2E select $Step.text | Out-Null; Start-Sleep -Milliseconds 700 }
        "command" { Send-E2E command $Step.id -NoWait; Start-Sleep 1 }
        "hook" { Send-E2E $Step.verb $(if (& $has "arg") { $Step.arg }) -Extra (ConvertTo-Table $(if (& $has "extra") { $Step.extra })) | Out-Null; Start-Sleep 1 }
        "waitPane" {
            $s = Wait-PaneDone 300
            if ($s.pane.panel.status -match 'AI review failed') { throw "The AI review failed: $($s.pane.panel.status)" }
            Start-Sleep 1
        }
        "waitDialog" {
            Wait-Window $Step.title 90 | Out-Null
            if (& $has "rows") { Wait-Until { $d = Get-DialogState $Step.title; $d -and @($d.rows).Count -gt 0 } 240 "rows in $($Step.title)" | Out-Null }
            Start-Sleep 1
        }
        "waitBox" {
            Wait-Until {
                $d = Get-DialogState $Step.title
                if ($d) {
                    @($d.boxes | Where-Object { $_.name -eq $Step.box -and $_.text -like $Step.like }).Count -gt 0 -or
                    @($d.buttons | Where-Object { $_.text -eq $Step.box -and $_.enabled }).Count -gt 0
                }
            } 240 "$($Step.box) in $($Step.title)" | Out-Null
        }
        "sizeDialog" {
            $h = Wait-Window $Step.title
            $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
            [void][HsWin]::MoveWindow($h, [int](($b.Width - $Step.width) / 2), [int](($b.Height - $Step.height) / 2), $Step.width, $Step.height, $true)
            Start-Sleep 1
        }
        "trackChanges" { Set-TrackChanges $Step.on }
        "widenPane" {
            # Drag the splitter right of the docked pane, as a writer would.
            $p = (Send-E2E bounds -Extra @{ kind = "pane" }).value
            $x = [int]($p.x + $p.width + 3); $y = [int]($p.y + $p.height / 2)
            Invoke-PointerDrag $x $y ($x + $Step.width - $p.width) $y
            Start-Sleep 1
            $now = (Send-E2E bounds -Extra @{ kind = "pane" }).value
            if ([math]::Abs($now.width - $Step.width) -gt 20) { throw "The pane is $($now.width) wide, not $($Step.width)." }
        }
        "close" { Send-E2E dialogClick "Close" -Extra @{ title = $Step.title } | Out-Null }
        "pause" { Start-Sleep -Milliseconds ([int]($Step.seconds * 1000)) }
        default { throw "Unknown step $($Step.do)" }
    }
}

Export-ModuleMember -Function Wait-Window, Set-TrackChanges, Close-EmptyPane, Set-Screen, Restore-Screen, Save-Screen, Find-Window, Get-CropRects, Get-TargetRect, Invoke-Step

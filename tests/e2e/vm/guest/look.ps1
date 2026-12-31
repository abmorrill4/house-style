# One window of the session's Flare through its states: as it opens, each state, its smallest size and its Tab order.
# $a.spec is the spec's JSON text. Screenshots, cut to the window, and look.json go to C:\hsvm\out\look.
$ErrorActionPreference = "Stop"
Remove-TypeData System.Array -ErrorAction SilentlyContinue   # else 5.1 writes rectangles as {value, Count}
if (-not $Run) { throw "No session: start one with vm.ps1 start." }
Import-Module "$Tree\tests\e2e\media\Input.psm1" -Force -DisableNameChecking
Import-Module "$Tree\tests\e2e\media\Steps.psm1" -Force -DisableNameChecking
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$spec = $a.spec | ConvertFrom-Json
function Has($Name) { [bool]$spec.PSObject.Properties[$Name] }
$out = "$HsRoot\out\look"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null
$title = if (Has "title") { $spec.title } else { " - MadCap Flare" }
$report = [ordered]@{ window = $title; size = $null; minSize = $null; tabOrder = @(); shots = @() }

function Get-Window { Wait-Window $title 60 }
function Get-Bounds { , [HsWin]::Bounds((Get-Window)) }

# The window only, as far as it is on the screen.
function Save-Window([string]$Name) {
    $b = Get-Bounds
    $area = [System.Drawing.Rectangle]::Intersect([System.Windows.Forms.SystemInformation]::VirtualScreen, (New-Object System.Drawing.Rectangle $b[0], $b[1], $b[2], $b[3]))
    $bmp = New-Object System.Drawing.Bitmap $area.Width, $area.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($area.Location, [System.Drawing.Point]::Empty, $area.Size)
    $bmp.Save("$out\$Name.png", [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    $script:report.shots += "$Name.png"
    "ok   $Name"
}

$failed = 0
# A part that fails leaves the screen as it was then, and the parts after it still run.
function Invoke-Part([string]$Name, [scriptblock]$Body) {
    try { & $Body }
    catch {
        $script:failed++
        "FAIL $Name`: $($_.Exception.Message)"
        $null = Save-Screen "$out\$Name-failed.png"
    }
}

Set-InputPace
Invoke-Part "01-open" {
    foreach ($step in $spec.open) { Invoke-Step $step }
    [void][HsWin]::SetForegroundWindow((Get-Window))
    Start-Sleep -Milliseconds 700
    $b = Get-Bounds
    $script:report.size = @($b[2], $b[3])
    Save-Window "01-open"
}
if ($failed) { exit 1 }

$n = 1
if (Has "states") {
    foreach ($state in $spec.states) {
        $n++
        $name = "{0:D2}-{1}" -f $n, $state.name
        Invoke-Part $name {
            foreach ($step in $state.steps) { Invoke-Step $step }
            Start-Sleep -Milliseconds 500
            Save-Window $name
        }
    }
}

# Tab until the focus comes back to where it started.
$max = if (Has "tabs") { [int]$spec.tabs } else { 40 }
if ($max) {
    Invoke-Part "tab" {
        $auto = New-Object FlaUI.UIA3.UIA3Automation
        [void][HsWin]::SetForegroundWindow((Get-Window))
        $first = $null
        foreach ($i in 1..$max) {
            [System.Windows.Forms.SendKeys]::SendWait("{TAB}")
            Start-Sleep -Milliseconds 250
            $e = $auto.FocusedElement()
            $focus = [ordered]@{ name = "$($e.Properties.Name.ValueOrDefault)"; type = "$($e.Properties.ControlType.ValueOrDefault)"; at = "$($e.Properties.BoundingRectangle.ValueOrDefault)" }
            $key = $focus.Values -join "|"
            if ($key -eq $first) { break }
            if (-not $first) { $first = $key }
            $script:report.tabOrder += $focus
            Save-Window ("tab-{0:D2}" -f $i)
        }
    }
}

# A window with a minimum size stops there.
if (-not (Has "minSize") -or $spec.minSize) {
    Invoke-Part "min-size" {
        $h = Get-Window
        $b = Get-Bounds
        [void][HsWin]::MoveWindow($h, $b[0], $b[1], 1, 1, $true)
        Start-Sleep -Milliseconds 700
        $small = Get-Bounds
        $script:report.minSize = @($small[2], $small[3])
        Save-Window "min-size"
        [void][HsWin]::MoveWindow($h, $b[0], $b[1], $b[2], $b[3], $true)
    }
}

if (Has "after") { Invoke-Part "after" { foreach ($step in $spec.after) { Invoke-Step $step } } }
ConvertTo-Json -InputObject $report -Depth 4 | Set-Content "$out\look.json" -Encoding UTF8
"size $($report.size -join 'x'), smallest $($report.minSize -join 'x'), $(@($report.tabOrder).Count) tab stops"
exit $failed

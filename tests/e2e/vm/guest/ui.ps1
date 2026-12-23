# Flare's UI through UI Automation (FlaUI, loaded by the harness module): tree, find, click, type, key.
$ErrorActionPreference = "Stop"
if (-not ("FlaUI.UIA3.UIA3Automation" -as [type])) { throw "No session: the harness isn't loaded." }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$auto = New-Object FlaUI.UIA3.UIA3Automation
$auto.ConnectionTimeout = [TimeSpan]::FromSeconds(5)
$auto.TransactionTimeout = [TimeSpan]::FromSeconds(10)
$cf = $auto.ConditionFactory

function Prop($e, $n) { try { $e.Properties.$n.ValueOrDefault } catch { $null } }
function Line($e) {
    $b = Prop $e BoundingRectangle
    $flags = @()
    if (-not (Prop $e IsEnabled)) { $flags += "disabled" }
    if (Prop $e IsOffscreen) { $flags += "offscreen" }
    $where = if ($b) { "[$($b.X),$($b.Y) $($b.Width)x$($b.Height)]" }
    "$(Prop $e ControlType) `"$(Prop $e Name)`" id=$(Prop $e AutomationId) $where $($flags -join ' ')".TrimEnd()
}
# Flare's top-level windows, dialogs included; -InWindow narrows them by title.
function Roots {
    $pids = @(Get-Process Flare -ErrorAction SilentlyContinue | ForEach-Object Id)
    if (-not $pids.Count) { throw "Flare isn't running." }
    $all = @($auto.GetDesktop().FindAllChildren() | Where-Object { $pids -contains (Prop $_ ProcessId) })
    if ($a.inWindow) {
        $owned = @($all | ForEach-Object { $_.FindAllChildren($cf.ByControlType([FlaUI.Core.Definitions.ControlType]::Window)) })
        $all = @(@($all) + $owned | Where-Object { (Prop $_ Name) -like "*$($a.inWindow)*" })
        if (-not $all.Count) { throw "No Flare window like *$($a.inWindow)*." }
    }
    $all
}
function Find-Elements {
    $conditions = @()
    if ($a.name -and $a.name -notmatch '\*') { $conditions += $cf.ByName($a.name) }
    if ($a.id) { $conditions += $cf.ByAutomationId($a.id) }
    if ($a.type) { $conditions += $cf.ByControlType([FlaUI.Core.Definitions.ControlType]$a.type) }
    foreach ($root in Roots) {
        if ($conditions.Count) {
            $c = $conditions[0]
            foreach ($more in $conditions | Select-Object -Skip 1) { $c = $c.And($more) }
            $hits = @($root.FindAllDescendants($c))
        }
        else { $hits = @($root.FindAllDescendants()) }
        if ($a.name -match '\*') { $hits = @($hits | Where-Object { (Prop $_ Name) -like $a.name }) }
        $hits
    }
}
# The one to act on: -Index, else the first that is on screen and enabled, controls before their text labels.
function Pick {
    $found = @(Find-Elements)
    if (-not $found.Count) { throw "Nothing found (name '$($a.name)', id '$($a.id)', type '$($a.type)')." }
    if ($a.index -ge 0) { if ($a.index -ge $found.Count) { throw "Only $($found.Count) found." }; return $found[$a.index] }
    $usable = @($found | Where-Object { (Prop $_ IsEnabled) -and -not (Prop $_ IsOffscreen) })
    if (-not $usable.Count) { throw "$($found.Count) found, none enabled and on screen." }
    $best = @($usable | Where-Object { "$(Prop $_ ControlType)" -notin "Text", "Image" }) + $usable
    if ($usable.Count -gt 1) { Write-Host "($($usable.Count) match; using the first control. -Type or -Index picks another.)" }
    $best[0]
}
function Click-At([int]$x, [int]$y) {
    [FlaUI.Core.Input.Mouse]::MoveTo((New-Object System.Drawing.Point($x, $y)))
    [FlaUI.Core.Input.Mouse]::Click([FlaUI.Core.Input.MouseButton]::Left)
}
function Click-Centre($e) {
    $b = Prop $e BoundingRectangle
    Click-At ($b.X + [int]($b.Width / 2)) ($b.Y + [int]($b.Height / 2))
}

switch ($a.action) {
    "tree" {
        $script:count = 0
        function Walk($e, $d) {
            if ($script:count -ge 1500) { return }
            $script:count++
            ("  " * $d) + (Line $e)
            if ($d -lt $a.depth) { foreach ($c in $e.FindAllChildren()) { Walk $c ($d + 1) } }
        }
        foreach ($root in Roots) { Walk $root 0 }
        if ($script:count -ge 1500) { "(cut at 1500 elements: narrow with -InWindow or -Depth)" }
    }
    "find" {
        $found = @(Find-Elements)
        $i = 0
        foreach ($e in $found | Select-Object -First 100) { "$i  $(Line $e)"; $i++ }
        "$($found.Count) found"
        if (-not $found.Count) { exit 1 }
    }
    "click" {
        if ($a.at) {
            $x, $y = $a.at -split ','
            Click-At ([int]$x) ([int]$y)
            "clicked at $($a.at)"
            return
        }
        $e = Pick
        $what = Line $e
        $how = "mouse"
        if ($a.mouse) { Click-Centre $e }
        elseif ($e.Patterns.Invoke.IsSupported) { $how = "invoke"; $e.Patterns.Invoke.Pattern.Invoke() }
        elseif ($e.Patterns.SelectionItem.IsSupported) { $how = "select"; $e.Patterns.SelectionItem.Pattern.Select() }
        elseif ($e.Patterns.Toggle.IsSupported) { $how = "toggle"; $e.Patterns.Toggle.Pattern.Toggle() }
        elseif ($e.Patterns.ExpandCollapse.IsSupported) { $how = "expand"; $e.Patterns.ExpandCollapse.Pattern.Expand() }
        else { Click-Centre $e }
        "$how`: $what"
    }
    "type" {
        if ($a.name -or $a.id -or $a.type) {
            $e = Pick
            if ($e.Patterns.Value.IsSupported -and -not $e.Patterns.Value.Pattern.IsReadOnly.ValueOrDefault) { $e.Patterns.Value.Pattern.SetValue($a.text); "set value: $(Line $e)"; return }
            Click-Centre $e
            Start-Sleep -Milliseconds 200
        }
        [FlaUI.Core.Input.Keyboard]::Type($a.text)
        "typed $($a.text.Length) characters"
    }
    "key" {
        if ($a.name -or $a.id) { (Pick).Focus() }
        [System.Windows.Forms.SendKeys]::SendWait($a.keys)
        "sent $($a.keys)"
    }
}

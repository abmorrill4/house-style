# Presses Cancel on Flare's "New Updates Available" notice whenever it shows. Never Skip This Version or Download.
# Runs until killed (the session) or until -ParentPid exits (a test).
param([int]$ParentPid)
$ErrorActionPreference = "Stop"
$mutex = New-Object Threading.Mutex($false, "hsvm-dismiss-update")
if (-not $mutex.WaitOne(0)) { exit }
$flaui = Join-Path $PSScriptRoot "..\..\flaui\bin"
foreach ($d in "Interop.UIAutomationClient", "FlaUI.Core", "FlaUI.UIA3") { Add-Type -Path (Join-Path $flaui "$d.dll") }
$auto = New-Object FlaUI.UIA3.UIA3Automation
$auto.ConnectionTimeout = [TimeSpan]::FromSeconds(3)
$auto.TransactionTimeout = [TimeSpan]::FromSeconds(5)
$cf = $auto.ConditionFactory
$button = $cf.ByControlType([FlaUI.Core.Definitions.ControlType]::Button)
$window = $cf.ByControlType([FlaUI.Core.Definitions.ControlType]::Window)
while (-not $ParentPid -or (Get-Process -Id $ParentPid -ErrorAction SilentlyContinue)) {
    try {
        foreach ($p in @(Get-Process Flare -ErrorAction SilentlyContinue)) {
            foreach ($top in @($auto.GetDesktop().FindAllChildren($cf.ByProcessId($p.Id)))) {
                # The notice is a window of its own, or one owned by the main window.
                foreach ($w in @($top) + @($top.FindAllChildren($window))) {
                    if ($w.Properties.Name.ValueOrDefault -notlike "*Update*") { continue }
                    if (-not $w.FindFirstDescendant($cf.ByName("Skip This Version").And($button))) { continue }
                    $cancel = $w.FindFirstDescendant($cf.ByName("Cancel").And($button))
                    if ($cancel) {
                        $cancel.Patterns.Invoke.Pattern.Invoke()
                        Add-Content C:\hsvm\notice.log ("{0:HH:mm:ss.f} update notice cancelled, Flare started {1:HH:mm:ss.f}" -f (Get-Date), $p.StartTime)
                    }
                }
            }
        }
    }
    catch { }   # Flare busy or a window gone: look again
    Start-Sleep -Milliseconds 700
}

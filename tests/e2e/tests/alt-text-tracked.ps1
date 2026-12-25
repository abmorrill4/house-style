# Images changed with Track Changes on (#451 follow-up): a deleted image and the image a paste replaced are not reported
# for missing alt text, by Lint Topic or Lint Folders; a current image and one inside a tracked insertion still are. The
# deletions are made in the editor with the mouse and keyboard, as a writer makes them, so the saved XML is Flare's own.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$imgs = Join-Path $run.Project "Content\Images"
New-Item -ItemType Directory -Force $imgs | Out-Null
foreach ($n in "gone", "old", "kept") {
    $b = New-Object System.Drawing.Bitmap 120, 40
    $g = [System.Drawing.Graphics]::FromImage($b); $g.Clear([System.Drawing.Color]::SteelBlue)
    $g.DrawString($n, (New-Object System.Drawing.Font "Arial", 14), [System.Drawing.Brushes]::White, 5, 8); $g.Dispose()
    $b.Save((Join-Path $imgs "$n.png"), [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
}
$topic = Join-Path $run.Project "Content\tracked\images.htm"
New-Item -ItemType Directory -Force (Split-Path $topic) | Out-Null
[IO.File]::WriteAllText($topic, @"
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head>
        <title>Images</title>
    </head>
    <body>
        <h1>Images</h1>
        <p>This paragraph has <img src="../Images/gone.png" /> an image to delete.</p>
        <p>This paragraph has <img src="../Images/old.png" /> an image to replace.</p>
        <p>This paragraph has <img src="../Images/kept.png" /> an image to keep.</p>
    </body>
</html>
"@, (New-Object Text.UTF8Encoding $true))
Send-E2E open $topic | Out-Null

# The clicks are at places on the 1920x1080 screen the guest has, with Flare maximized. A click that misses fails the
# checks on the saved XML below.
function Click([int]$x, [int]$y) {
    [FlaUI.Core.Input.Mouse]::MoveTo((New-Object System.Drawing.Point($x, $y))); [FlaUI.Core.Input.Mouse]::Click([FlaUI.Core.Input.MouseButton]::Left)
    Start-Sleep -Milliseconds 800
}
function Keys([string]$k) { [System.Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 800 }
$auto = New-Object FlaUI.UIA3.UIA3Automation
function TrackButton {
    $w = @($auto.GetDesktop().FindAllChildren() | Where-Object { $_.Name -like "* - MadCap Flare*" })[0]
    $w.FindFirstDescendant($auto.ConditionFactory.ByName("Track Changes"))
}
Click 395 43   # the Review tab
$button = Wait-Until { TrackButton } 15 "the Track Changes button"
if ("$($button.Patterns.Toggle.Pattern.ToggleState)" -ne "On") { $button.Click(); Start-Sleep -Seconds 1 }
Assert-E2E ("$((TrackButton).Patterns.Toggle.Pattern.ToggleState)" -eq "On") "Track Changes is on"
try {
    Click 595 367; Keys "{DEL}"   # delete gone.png
    Click 595 481; Keys "^c"      # copy kept.png
    Click 595 424; Keys "^v"      # paste it over old.png
    Keys "^s"
    Start-Sleep -Seconds 2
    Save-E2EScreenshot "alt-text-tracked-editor"
    $xml = [IO.File]::ReadAllText($topic)
    Write-Host ($xml -replace '(?m)^', '   ')
    [xml]$doc = $xml
    $ns = New-Object Xml.XmlNamespaceManager $doc.NameTable; $ns.AddNamespace("MadCap", "http://www.madcapsoftware.com/Schemas/MadCap.xsd")
    $removed = @($doc.SelectNodes("//MadCap:changeData/MadCap:RemoveChange", $ns) | ForEach-Object { $_.GetAttribute("id", $ns.LookupNamespace("MadCap")) })
    $added = @($doc.SelectNodes("//MadCap:changeData/MadCap:AddChange", $ns) | ForEach-Object { $_.GetAttribute("id", $ns.LookupNamespace("MadCap")) })
    function Change($img) { $img.GetAttribute("changes", $ns.LookupNamespace("MadCap")) }
    $all = @($doc.SelectNodes("//*[local-name()='img']"))
    $gone = @($all | Where-Object { $_.src -like "*gone.png" })
    $old = @($all | Where-Object { $_.src -like "*old.png" })
    $kept = @($all | Where-Object { $_.src -like "*kept.png" })
    Assert-E2E ($gone.Count -eq 1 -and $removed -contains (Change $gone[0])) "the deleted image is saved as a tracked removal"
    Assert-E2E ($old.Count -eq 1 -and $removed -contains (Change $old[0])) "the replaced image is saved as a tracked removal"
    Assert-E2E ($kept.Count -eq 2 -and @($kept | Where-Object { $added -contains (Change $_) }).Count -eq 1) "the pasted image is saved as a tracked addition"

    function AltRows($pane) { @($pane.rows | Where-Object { $_.rule -eq "Structure.AltText" -and (-not $_.file -or $_.file -eq $topic) }) }
    function Check-Alt($pane, [string]$what) {
        $alt = @(AltRows $pane)
        $said = @($alt | ForEach-Object { ($_.text -replace '[^\x20-\x7e]', '').Trim() })
        Write-Host "   $what`: $($said -join ' | ')"
        Assert-E2E ($alt.Count -eq 2) "$what lists two images without alt text: the kept one and the pasted one (got $($said -join ' | '))"
        Assert-E2E (@($said | Where-Object { $_ -like '*"kept.png"*' }).Count -eq 2) "$what names only kept.png"
    }
    Invoke-Ribbon "Lint Topic"
    Check-Alt ((Wait-PaneDone).pane.panel) "Lint Topic"
    Save-E2EScreenshot "alt-text-tracked-lint-topic"

    Invoke-RibbonMenu -Button "Lint Project" -Item ("Lint Folders" + [char]0x2026)
    Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Lint Folders*" } } 30 "the Lint Folders dialog" | Out-Null
    Send-E2E dialogSelect -Extra @{ title = "Lint Folders"; text = "tracked" } | Out-Null
    Send-E2E dialogClick "Lint" -Extra @{ title = "Lint Folders" } | Out-Null
    $p = (Wait-PaneDone 300).pane.panel
    Assert-E2E ($p.title -like "*tracked*") "the report is the tracked folder's (title: $($p.title))"
    Send-E2E click "By file" | Out-Null
    Check-Alt ((Get-E2EState).pane.panel) "Lint Folders"
    Save-E2EScreenshot "alt-text-tracked-lint-folders"
}
finally {
    # Flare remembers Track Changes: leave it off for the next test.
    Click 395 43
    $button = TrackButton
    if ($button -and "$($button.Patterns.Toggle.Pattern.ToggleState)" -eq "On") { $button.Click() }
}

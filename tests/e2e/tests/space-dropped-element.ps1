# Single spaces on each side of something lint leaves out (an image, an index keyword, a named anchor, a snippet) are not
# "one space between sentences" issues, from the editor or from disk. A real double space is, and Change leaves one space.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
function New-TestFile([string]$path, [string]$text) {
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding($false)))
}
Add-Type -AssemblyName System.Drawing
$png = Join-Path $run.Project "Content\Images\dot.png"
New-Item -ItemType Directory -Force (Split-Path $png) | Out-Null
$b = New-Object System.Drawing.Bitmap 16, 16; $b.Save($png, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
New-TestFile (Join-Path $run.Project "Content\Resources\Snippets\Inline.flsnp") @'
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head />
    <body>
        <p>Your bank can help.</p>
    </body>
</html>
'@
$topic = Join-Path $run.Project "Content\spacing\spacing.htm"
New-TestFile $topic @'
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head>
        <title>Spacing</title>
    </head>
    <body>
        <h1>Spacing</h1>
        <p>Save the file. <img src="../Images/dot.png" alt="Dot" /> Then close it.</p>
        <p>Add a payee. <MadCap:keyword term="payee" /> Then pay it.</p>
        <p>Read the terms. <a name="terms" /> Then accept them.</p>
        <p>Call us. <MadCap:snippetText src="../Resources/Snippets/Inline.flsnp" /> Then wait.</p>
        <p>Print the report.  Then file it.</p>
    </body>
</html>
'@
function Spacing($rows) { @($rows | Where-Object { $_.rule -like "Google.Periods*" }) }
function Check($rows, [string]$what) {
    $found = @(Spacing $rows)
    Write-Host "   $what`: $(@($rows | ForEach-Object { if ($_.rule) { "$($_.rule) [$($_.excerpt)]" } }) -join ' | ')"
    Assert-E2E ($found.Count -eq 1) "$what lists one extra space, the real one (got $($found.Count))"
}

Send-E2E open $topic | Out-Null
Invoke-RibbonMenu -Button "Lint Project" -Item ("Lint Folders" + [char]0x2026)
Wait-Until { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Lint Folders*" } } 30 "the Lint Folders dialog" | Out-Null
Send-E2E dialogSelect -Extra @{ title = "Lint Folders"; text = "spacing" } | Out-Null
Send-E2E dialogClick "Lint" -Extra @{ title = "Lint Folders" } | Out-Null
$p = (Wait-PaneDone 300).pane.panel
Send-E2E click "By file" | Out-Null
Check ((Get-E2EState).pane.panel.rows) "Lint Folders"

Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules Only"
$p = (Wait-PaneDone).pane.panel
Check $p.rows "Lint Topic"
Save-E2EScreenshot "space-dropped-element"
$rows = @($p.rows)
$i = @(0..($rows.Count - 1) | Where-Object { $rows[$_].rule -like "Google.Periods*" })[0]
Send-E2E rowMenu "nothing" -Extra @{ index = $i } | Out-Null
Send-E2E click "Change" | Out-Null
Wait-Until { @(Spacing (Get-E2EState).pane.panel.rows | Where-Object { $_.text -notlike "*$([char]0x2713)*" }).Count -eq 0 } 30 "the issue to be changed" | Out-Null
Assert-E2E ((Send-E2E save).value.saved) "the topic saved"

# The paragraph as it reads with the tracked change accepted: what a RemoveChange marks is left out.
$saved = [IO.File]::ReadAllText($topic)
Write-Host "   saved: $([regex]::Match($saved, '(?s)<p>Print(?:(?!</p>).)*</p>').Value)"
$doc = New-Object Xml.XmlDocument; $doc.PreserveWhitespace = $true; $doc.LoadXml($saved)
$ns = New-Object Xml.XmlNamespaceManager $doc.NameTable; $ns.AddNamespace("MadCap", "http://www.madcapsoftware.com/Schemas/MadCap.xsd")
$removed = @($doc.SelectNodes("//MadCap:changeData/MadCap:RemoveChange", $ns) | ForEach-Object { $_.GetAttribute("id", $ns.LookupNamespace("MadCap")) })
Assert-E2E ($removed.Count -ge 1) "Change is a tracked removal"
foreach ($n in @($doc.SelectNodes("//*[@MadCap:changes]", $ns))) {
    if ($removed -contains $n.GetAttribute("changes", $ns.LookupNamespace("MadCap"))) { [void]$n.ParentNode.RemoveChild($n) }
}
$text = @($doc.SelectNodes("//*[local-name()='p']") | Where-Object { $_.InnerText -like "Print*" })[0].InnerText
Assert-E2E ($text -match '^Print the report\.[ \u00A0]Then file it\.$') "one space is left between the sentences (reads: '$text')"

Invoke-Ribbon "Lint Topic"
$p = (Wait-PaneDone).pane.panel
Assert-E2E (@(Spacing $p.rows).Count -eq 0) "linting again lists no extra space"

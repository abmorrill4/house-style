# New Style Guide asks for a name and a folder, makes an empty guide project there and uses it. Style Guide Settings
# turns Google's rules off for the guide, and Lint Topic says so.
param($Fixture)
$guide = Join-Path (Get-E2ERoot) ("new-guide-" + (Get-Date -Format "yyyyMMdd-HHmmss"))

$run = Start-FlareE2E -Fixture $Fixture -Force -Settings @{ StyleLayers = "" }
function Dialog([string]$Title) { (Get-E2EState).dialogs | Where-Object { $_.title -like "*$Title" } }

Send-E2E command newguide -NoWait   # a dialog: the command answers when it closes
Wait-Until { Dialog "New Style Guide" } 30 "the New Style Guide dialog" | Out-Null
Send-E2E dialogType "Acme Help" -Extra @{ title = "New Style Guide"; name = "Name" } | Out-Null
Send-E2E dialogType $guide -Extra @{ title = "New Style Guide"; name = "Folder" } | Out-Null
Send-E2E dialogClick "Create" -Extra @{ title = "New Style Guide" } -NoWait
Wait-Until { Test-Path (Join-Path $guide "StyleGuide.flprj") } 30 "the new guide project" | Out-Null
Wait-Until { Dialog "New Style Guide" } 30 "the message that the guide is in use" | Out-Null
Send-E2E dialogClick "OK" -Extra @{ title = "New Style Guide" } | Out-Null
Wait-Until { -not (Dialog "New Style Guide") } 15 "the message to close" | Out-Null
Assert-E2E ((Get-E2ESetting StyleLayers) -eq $guide) "House Style uses the new guide (got: $(Get-E2ESetting StyleLayers))"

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
<p>Please click here to learn more.</p>
</body></html>
'@
Send-E2E open $topic | Out-Null
Invoke-Ribbon "Lint Topic"
$p = Wait-Until { $s = Wait-PaneDone; if ($s.pane.panel) { $s.pane.panel } } 180 "the Lint Topic result"
Assert-E2E ($p.status -like "*Acme Help*") "the status names the guide (status: $($p.status))"
Assert-E2E ($p.status -like "*Google's rules are turned off in this guide.*") "the status says Google's rules are off (status: $($p.status))"
Assert-E2E (@($p.rows | Where-Object { $_.source -eq "Google" }).Count -eq 0) "no issue comes from Google"

Remove-Item $guide -Recurse -Force -ErrorAction SilentlyContinue

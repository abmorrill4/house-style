# With every model box on Default, House Style picks the model: gpt-6-luna on a gateway that allows it, Claude Haiku with an
# Anthropic key. The review of a second topic reads the style guide from the provider's cache.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Ai -Force -Settings @{ Model = ""; FastModel = ""; DeepModel = "" }
$log = Join-Path $run.Hook "appdata\diag.log"
$provider = (Get-Content (Join-Path $run.AppData "settings.json") -Raw | ConvertFrom-Json).Provider
$expected = if ($provider -eq 1) { "openai/gpt-6-luna" } else { "claude-haiku-5-5" }
function Reviews { @(Select-String -Path $log -Pattern "review: (\S+)/\w+ in=(\d+) cached=(\d+)" -ErrorAction SilentlyContinue | ForEach-Object { $_.Matches[0] }) }

$cached = @()
foreach ($t in "Content\billpay\faq.htm", "Content\alerts\settings.htm") {
    $before = @(Reviews).Count
    Send-E2E open (Join-Path $run.Project $t) | Out-Null
    Start-Sleep -Seconds 1
    Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules and AI Review"
    Wait-Until { @(Reviews).Count -gt $before } 300 "the AI review of $t" | Out-Null
    Wait-PaneDone 300 | Out-Null
    $new = @(Reviews)[$before]
    Assert-E2E ($new.Groups[1].Value -eq $expected) "$t was reviewed by $expected (log: $($new.Value))"
    $cached += [int]$new.Groups[3].Value
}
Assert-E2E ($cached[1] -gt 0) "the second topic's review read the style guide from the cache (cached tokens: $($cached -join ', '))"
Save-E2EScreenshot "ai-default-model"

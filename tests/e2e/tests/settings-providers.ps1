# The AI tab of Settings for each provider: the sentence names it, the dialog stays put, Test connection says in plain
# words what is wrong, a typed model name is kept, and a key saved for a Custom server is never sent to another address.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
function Dialog { (Get-E2EState).dialogs | Where-Object { $_.title -like "*Settings" } }
$o = @{ title = "Settings" }
function Click([string]$b) { Send-E2E dialogClick $b -Extra $o | Out-Null }
function Put([string]$name, [string]$value) { Send-E2E dialogType $value -Extra @{ title = "Settings"; name = $name } | Out-Null }
function Box([string]$name) { (@((Dialog).boxes | Where-Object { $_.name -eq $name }) | Select-Object -First 1).text }
function Shows([string]$like) { @((Dialog).text | Where-Object { $_ -like $like }).Count -gt 0 }
function SaveButton { (Send-E2E dialogBounds "Save" -Extra $o).value }
function Test-Says([string]$like, [string]$when) {
    Click "Test connection"
    Wait-Until { Shows $like } 60 "$when to say $like" | Out-Null
    Write-Host "  $when : $(@((Dialog).text | Where-Object { $_ -like $like }) -join ' ')"
}
function Open-Settings { Send-E2E command settings -NoWait; Wait-Until { Dialog } 30 "Settings" | Out-Null }

# A server on this computer that refuses every request and notes the key header it was sent.
function Start-Server([int]$port, [string]$log) {
    Set-Content $log ""
    Start-Job -ArgumentList $port, $log -ScriptBlock {
        param($port, $log)
        $l = New-Object Net.HttpListener
        $l.Prefixes.Add("http://localhost:$port/")
        $l.Start()
        while ($true) {
            $wait = $l.BeginGetContext($null, $null)
            while (-not $wait.AsyncWaitHandle.WaitOne(300)) { }   # in slices, so Stop-Job can end the job
            $c = $l.EndGetContext($wait)
            Add-Content $log ("request " + $c.Request.Url.AbsolutePath + " auth=[" + $c.Request.Headers["Authorization"] + "]")
            $bytes = [Text.Encoding]::UTF8.GetBytes('{"error":{"message":"bad key"}}')
            $c.Response.StatusCode = 401
            $c.Response.OutputStream.Write($bytes, 0, $bytes.Length)
            $c.Response.Close()
        }
    }
}

Open-Settings
Click "My own API key"
$at = SaveButton
$sends = @{ "Anthropic" = "*text to Anthropic.*"; "OpenAI" = "*text to OpenAI.*"; "Google Gemini" = "*text to Google Gemini.*"
    "Azure OpenAI" = "*text to Azure OpenAI.*"; "Amazon Bedrock" = "*text to Amazon Bedrock.*"; "Mistral" = "*text to Mistral.*"
    "xAI" = "*text to xAI.*"; "Custom" = "*text to the server at this address.*" }
foreach ($p in $sends.Keys) {
    Put "Provider" $p
    Assert-E2E (Shows $sends[$p]) "$p is named in the sentence about where text goes"
    Assert-E2E (@((Get-E2EState).clipped).Count -eq 0) "nothing is cut off with $p"
    $now = SaveButton
    Assert-E2E ($now.x -eq $at.x -and $now.y -eq $at.y) "the buttons stay put with $p"
    if ($p -in "Azure OpenAI", "Custom") { Test-Says "Enter the server address*" "$p with no address" }
    else { Test-Says "Add the API key first*" "$p with no key" }
}

Put "Provider" "OpenAI"
Assert-E2E ((Box "Standard model") -like "Default (*") "OpenAI's standard model starts as the default"
Put "Standard model" "my-own-model"
Put "Provider" "Mistral"
Put "Provider" "OpenAI"
Assert-E2E ((Box "Standard model") -eq "my-own-model") "a typed model name is still there after looking at another provider"

Put "Provider" "Custom"
Put "Base URL" "https://nowhere.invalid/v1"
Put "Standard model" "some-model"
Test-Says "*nowhere.invalid*" "an address nobody answers"

$logA = Join-Path $run.Dir "server-a.log"; $logB = Join-Path $run.Dir "server-b.log"
$jobs = @((Start-Server 48231 $logA), (Start-Server 48232 $logB))
try {
    Start-Sleep -Seconds 2
    Put "Base URL" "http://localhost:48231/v1"
    Put "API key" "not-a-real-key"
    Test-Says "*rejected the key*" "a wrong key"
    Assert-E2E ((Get-Content $logA -Raw) -like "*auth=?Bearer not-a-real-key*") "the typed key went to the address it was typed for"
    Click "Save"
    Wait-Until { -not (Dialog) } 15 "Settings to close" | Out-Null

    Open-Settings
    Assert-E2E (Shows "A key is stored*") "the key is stored"
    Put "Base URL" "http://localhost:48232/v1"
    Test-Says "*rejected the key*" "the new address, no key typed"
    $b = Get-Content $logB -Raw
    Assert-E2E ($b -like "*request*" -and $b -like "*auth=??*" -and $b -notlike "*not-a-real-key*") "the stored key did not go to the new address"
    Click "Save"
    Wait-Until { -not (Dialog) } 15 "Settings to close" | Out-Null
    Open-Settings
    Assert-E2E (Shows "No key yet*") "saving a new address drops the old address's key"
    $diag = (Get-ChildItem $run.AppData -Recurse -Filter diag.log | Get-Content -Raw) -join "`n"
    Assert-E2E ($diag.Length -gt 0) "the diagnostics log was written"
    Assert-E2E ($diag -notlike "*not-a-real-key*") "the diagnostics log holds no key"
}
finally { $jobs | Stop-Job -PassThru | Remove-Job }

# Tab goes down the page.
$order = @()
foreach ($i in 1..14) {
    [System.Windows.Forms.SendKeys]::SendWait("{TAB}"); Start-Sleep -Milliseconds 300
    $order += (Dialog).focus
}
Write-Host "  tab order: $($order -join ' > ')"
Save-E2EScreenshot "settings-providers"
Click "Cancel"

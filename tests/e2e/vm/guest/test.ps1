# One test through the harness's own runner.
$before = @(Get-ChildItem C:\HouseStyle\e2e -Directory -ErrorAction SilentlyContinue | ForEach-Object FullName)
$mode = @(if ($a.fresh) { "-FreshEach" } else { "-KeptFile", "$HsRoot\kept.json" })   # one item must stay a list: a string splats as its letters
if ($a.PSObject.Properties["live"] -and $a.live) { $mode += "-Live" }
try {
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$Tree\tests\e2e\Run-FlareE2E.ps1" -Test $a.test -OutDir "$HsRoot\out\$($a.test)" @mode
    $code = $LASTEXITCODE
}
finally {
    Get-ChildItem C:\HouseStyle\e2e -Directory -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.FullName } | ForEach-Object { Add-Content "$HsRoot\rundirs.txt" $_.FullName }
}
exit $code

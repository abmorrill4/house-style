# One test through the harness's own runner, with the update notice dismissed while it runs.
$watch = Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$Tree\tests\e2e\vm\guest\dismiss-update.ps1`" -ParentPid $PID"
$before = @(Get-ChildItem C:\HouseStyle\e2e -Directory -ErrorAction SilentlyContinue | ForEach-Object FullName)
try {
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$Tree\tests\e2e\Run-FlareE2E.ps1" -Test $a.test -OutDir "$HsRoot\out\$($a.test)"
    $code = $LASTEXITCODE
}
finally {
    Stop-Process -Id $watch.Id -Force -ErrorAction SilentlyContinue
    Get-ChildItem C:\HouseStyle\e2e -Directory -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.FullName } | ForEach-Object { Add-Content "$HsRoot\rundirs.txt" $_.FullName }
}
exit $code

' The release job's launcher: no window, and Task Scheduler gets the real exit code (as tests\e2e\vm\health.vbs).
WScript.Quit CreateObject("WScript.Shell").Run("powershell.exe -NoProfile -ExecutionPolicy Bypass -File """ & WScript.Arguments(0) & """", 0, True)

' The daily health task's launcher: no window, and Task Scheduler gets the real exit code. conhost --headless, which the
' guest jobs use, returns 0 whatever happens, and powershell -WindowStyle Hidden shows a Windows Terminal window.
WScript.Quit CreateObject("WScript.Shell").Run("powershell.exe -NoProfile -ExecutionPolicy Bypass -File """ & WScript.Arguments(0) & """ health", 0, True)

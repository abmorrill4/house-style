# A real mouse and keyboard, and ffmpeg recording of the desktop with an event log. Windows PowerShell 5.1 in the VM's
# desktop session. With Set-InputPace -Human the pointer glides and typing has a rhythm a viewer can follow; without it
# both are immediate, for screenshots.
Set-StrictMode -Version 2
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Windows.Forms
if (-not ("HsInput" -as [type])) {
    Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public static class HsInput {
  [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
  [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public MOUSEINPUT mi; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
  const uint MOVE = 0x0001, LEFTDOWN = 0x0002, LEFTUP = 0x0004, ABSOLUTE = 0x8000;
  static void Send(uint flags, int x, int y) {
    var i = new INPUT[1]; i[0].type = 0; i[0].mi.dwFlags = flags; i[0].mi.dx = x; i[0].mi.dy = y;
    if (SendInput(1, i, Marshal.SizeOf(typeof(INPUT))) != 1) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
  }
  public static void MoveTo(int x, int y) {
    int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
    Send(MOVE | ABSOLUTE, (int)Math.Round(x * 65535.0 / (w - 1)), (int)Math.Round(y * 65535.0 / (h - 1)));
  }
  public static void Down() { Send(LEFTDOWN, 0, 0); }
  public static void Up() { Send(LEFTUP, 0, 0); }
}
"@
}

$script:Human = $false
$script:Take = $null   # the recording in progress: Clock, Log, Ffmpeg

function Set-InputPace([switch]$Human) { $script:Human = [bool]$Human }

function Get-CursorXY { $p = New-Object HsInput+POINT; [void][HsInput]::GetCursorPos([ref]$p); , @($p.X, $p.Y) }

# Moves the pointer to (x, y): at once, or over 400 to 800 ms with ease in and out along a slight arc.
function Move-Pointer([int]$X, [int]$Y) {
    $from = Get-CursorXY
    $dx = $X - $from[0]; $dy = $Y - $from[1]
    $dist = [math]::Sqrt($dx * $dx + $dy * $dy)
    if ($script:Human -and $dist -ge 3) {
        $ms = [int][math]::Min(800, [math]::Max(400, 300 + 110 * [math]::Log($dist / 50 + 1, 2)))
        $cx = $from[0] + $dx / 2 - $dy * 0.06; $cy = $from[1] + $dy / 2 + $dx * 0.06
        $sw = [Diagnostics.Stopwatch]::StartNew()
        while ($sw.Elapsed.TotalMilliseconds -lt $ms) {
            $u = $sw.Elapsed.TotalMilliseconds / $ms
            $e = $u * $u * $u * ($u * ($u * 6 - 15) + 10)
            $px = (1 - $e) * (1 - $e) * $from[0] + 2 * (1 - $e) * $e * $cx + $e * $e * $X
            $py = (1 - $e) * (1 - $e) * $from[1] + 2 * (1 - $e) * $e * $cy + $e * $e * $Y
            [HsInput]::MoveTo([int][math]::Round($px), [int][math]::Round($py))
            Start-Sleep -Milliseconds 12
        }
    }
    [HsInput]::MoveTo($X, $Y)
}

# Clicks the middle of a rectangle (x, y, width, height). For a viewer it rests there first, so hover shows.
function Invoke-PointerClick($Rect) {
    Move-Pointer ([int]($Rect[0] + $Rect[2] / 2)) ([int]($Rect[1] + $Rect[3] / 2))
    Start-Sleep -Milliseconds $(if ($script:Human) { 400 } else { 100 })
    [HsInput]::Down(); Start-Sleep -Milliseconds 80; [HsInput]::Up()
    Start-Sleep -Milliseconds $(if ($script:Human) { 500 } else { 300 })
}

# Presses at one point, moves to another and lets go.
function Invoke-PointerDrag([int]$FromX, [int]$FromY, [int]$ToX, [int]$ToY) {
    Move-Pointer $FromX $FromY
    Start-Sleep -Milliseconds 200
    [HsInput]::Down()
    foreach ($i in 1..12) { [HsInput]::MoveTo([int]($FromX + ($ToX - $FromX) * $i / 12), [int]($FromY + ($ToY - $FromY) * $i / 12)); Start-Sleep -Milliseconds 30 }
    Start-Sleep -Milliseconds 200
    [HsInput]::Up()
    Start-Sleep -Milliseconds 400
}

# Types text into whatever has the focus, one character at a time for a viewer.
function Send-Text([string]$Text) {
    foreach ($c in $Text.ToCharArray()) {
        $k = if ("+^%~(){}[]".IndexOf($c) -ge 0) { "{$c}" } else { "$c" }
        [System.Windows.Forms.SendKeys]::SendWait($k)
        if ($script:Human) { Start-Sleep -Milliseconds 55 }
    }
    Start-Sleep -Milliseconds 200
}

function Get-TakeSeconds { if ($script:Take -and $script:Take.Clock) { [math]::Round($script:Take.Clock.Elapsed.TotalSeconds, 3) } else { 0 } }

function Write-TakeEvent([string]$Type, [string]$Text = "") {
    if (-not $script:Take) { return }
    $line = ([ordered]@{ t = (Get-TakeSeconds); type = $Type; text = $Text } | ConvertTo-Json -Compress) + "`n"
    [IO.File]::AppendAllText($script:Take.Log, $line, (New-Object Text.UTF8Encoding $false))
}

# Records the whole screen with the pointer. The clock starts when ffmpeg has written its first frame.
function Start-Take([Parameter(Mandatory)][string]$Dir, [Parameter(Mandatory)][string]$Ffmpeg) {
    New-Item -ItemType Directory -Force $Dir | Out-Null
    $video = Join-Path $Dir "take.mkv"; $progress = Join-Path $Dir "ffmpeg-progress.txt"
    $b = [Windows.Forms.SystemInformation]::VirtualScreen
    $a = "-hide_banner -y -f gdigrab -framerate 30 -draw_mouse 1 -offset_x 0 -offset_y 0 -video_size $($b.Width)x$($b.Height) -i desktop " +
         "-vf format=yuv420p -c:v libx264 -preset ultrafast -crf 14 -progress `"$progress`" -nostats `"$video`""
    $psi = New-Object Diagnostics.ProcessStartInfo $Ffmpeg
    $psi.Arguments = $a
    $psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $p = [Diagnostics.Process]::Start($psi)
    $err = $p.StandardError.ReadToEndAsync()
    $until = (Get-Date).AddSeconds(20)
    while (-not ((Test-Path $progress) -and ((Get-Content $progress -ErrorAction SilentlyContinue) -match '^frame=([1-9]\d*)'))) {
        if ($p.HasExited) { throw "ffmpeg exited at start: $($err.Result)" }
        if ((Get-Date) -ge $until) { $p.Kill(); throw "ffmpeg wrote no frame in 20 s" }
        Start-Sleep -Milliseconds 20
    }
    $script:Take = [pscustomobject]@{ Log = (Join-Path $Dir "events.jsonl"); Ffmpeg = $p; Err = $err; Clock = [Diagnostics.Stopwatch]::StartNew(); Dir = $Dir }
}

function Stop-Take {
    if (-not $script:Take) { return }
    $p = $script:Take.Ffmpeg
    Write-TakeEvent "end"
    try { $p.StandardInput.WriteLine("q"); $p.StandardInput.Flush() } catch { }   # q closes the file properly
    if (-not $p.WaitForExit(30000)) { $p.Kill() }
    Set-Content (Join-Path $script:Take.Dir "ffmpeg.log") $script:Take.Err.Result
    $script:Take = $null
}

Export-ModuleMember -Function Set-InputPace, Get-CursorXY, Move-Pointer, Invoke-PointerClick, Invoke-PointerDrag, Send-Text, Get-TakeSeconds, Write-TakeEvent, Start-Take, Stop-Take

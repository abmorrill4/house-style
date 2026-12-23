# A PNG of the desktop (or of Flare's main window) in the job's folder.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace Hs -Name Rect -MemberDefinition @"
[StructLayout(LayoutKind.Sequential)] public struct R { public int Left, Top, Right, Bottom; }
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out R r);
"@
$area = [System.Windows.Forms.SystemInformation]::VirtualScreen
if ($a.window) {
    $flare = Get-Process Flare -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
    if (-not $flare) { throw "Flare has no window." }
    $r = New-Object Hs.Rect+R
    $null = [Hs.Rect]::GetWindowRect($flare.MainWindowHandle, [ref]$r)
    $area = [System.Drawing.Rectangle]::Intersect($area, [System.Drawing.Rectangle]::FromLTRB($r.Left, $r.Top, $r.Right, $r.Bottom))
}
$bmp = New-Object System.Drawing.Bitmap $area.Width, $area.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($area.Location, [System.Drawing.Point]::Empty, $area.Size)
$bmp.Save((Join-Path $JobDir "shot.png"), [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

# Captures one Unity Editor window (found by its title) to a PNG with Win32 PrintWindow.
# Sends no input and does not bring the window to the front.
# Use it for windows that crash Unity when read with GUIView.GrabPixels (the Inspector, 2026-11-28).
# Open and size the window first with Tools/Invoke-OmniOpenEditorCommand.ps1 -Command docs-... (OmniDocsScreenCapture.cs).
# ASCII only on purpose: Windows PowerShell 5.1 reads BOM-less files as cp932.
param(
    [Parameter(Mandatory)][int]$ProcessId,
    [Parameter(Mandatory)][string]$Title,
    [Parameter(Mandatory)][string]$OutPath
)
Add-Type -AssemblyName System.Drawing
if (-not ('OmniEditorWindowCapture' -as [type])) {
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class OmniEditorWindowCapture {
    public delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr p);
    [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    public static List<IntPtr> Find(int pid, string title) {
        var list = new List<IntPtr>();
        EnumWindows((h, p) => {
            int owner; GetWindowThreadProcessId(h, out owner);
            if (owner != pid || !IsWindowVisible(h)) return true;
            var sb = new StringBuilder(256); GetWindowText(h, sb, 256);
            if (sb.ToString() == title) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
"@
}
$found = [OmniEditorWindowCapture]::Find($ProcessId, $Title)
if ($found.Count -ne 1) { throw "Expected one window titled '$Title' in process $ProcessId, found $($found.Count)." }
$handle = $found[0]
$rect = New-Object OmniEditorWindowCapture+RECT
[void][OmniEditorWindowCapture]::GetWindowRect($handle, [ref]$rect)
$width = $rect.R - $rect.L
$height = $rect.B - $rect.T
$bitmap = New-Object System.Drawing.Bitmap $width, $height
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$dc = $graphics.GetHdc()
# 2 = PW_RENDERFULLCONTENT (reads the composed window, also when it is covered).
$ok = [OmniEditorWindowCapture]::PrintWindow($handle, $dc, 2)
$graphics.ReleaseHdc($dc)
$graphics.Dispose()
if (-not $ok) { $bitmap.Dispose(); throw "PrintWindow failed for '$Title'." }
$bitmap.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bitmap.Dispose()
"Captured '$Title' to $OutPath (${width}x${height})"

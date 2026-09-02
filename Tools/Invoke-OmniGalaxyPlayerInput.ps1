param(
    [string]$PlayerPath = 'G:\Unity\6.5\Omni\Temp\OmniPerformance\Players\Galaxy\OmniPerformanceGalaxy.exe',
    [string]$OutputDirectory,
    [ValidateRange(10, 300)]
    [int]$TimeoutSeconds = 90
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not ('OmniGalaxyPlayerInput.NativeInput' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace OmniGalaxyPlayerInput
{
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left; public int Top; public int Right; public int Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MouseInput
    {
        public int Dx; public int Dy; public uint MouseData; public uint Flags; public uint Time; public UIntPtr ExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)] public struct KeyboardInput
    {
        public ushort VirtualKey; public ushort ScanCode; public uint Flags; public uint Time; public UIntPtr ExtraInfo;
    }
    [StructLayout(LayoutKind.Explicit)] public struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }
    [StructLayout(LayoutKind.Sequential)] public struct Input { public uint Type; public InputUnion Union; }

    public static class NativeInput
    {
        private const uint InputMouse = 0;
        private const uint InputKeyboard = 1;
        private const uint LeftDown = 0x0002;
        private const uint LeftUp = 0x0004;
        private const uint Wheel = 0x0800;
        private const uint KeyUp = 0x0002;
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr handle, out Rect rect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr handle, ref Point point);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
        [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);

        public static string Send(IntPtr handle, uint expectedProcessId, string kind, float x, float y)
        {
            if (handle == IntPtr.Zero) return "Player has no main window handle.";
            BringWindowToTop(handle);
            SetForegroundWindow(handle);
            System.Threading.Thread.Sleep(120);
            if (GetForegroundWindow() != handle) return "Player window did not become foreground.";
            Rect rect;
            if (!GetClientRect(handle, out rect)) return "GetClientRect failed.";
            Point point = new Point
            {
                X = (int)Math.Round((rect.Right - rect.Left) * x),
                Y = (int)Math.Round((rect.Bottom - rect.Top) * y)
            };
            if (!ClientToScreen(handle, ref point)) return "ClientToScreen failed.";
            IntPtr atPoint = WindowFromPoint(point);
            uint owner;
            GetWindowThreadProcessId(atPoint, out owner);
            if (owner != expectedProcessId) return "Requested point is not owned by the Player process.";
            if (!SetCursorPos(point.X, point.Y)) return "SetCursorPos failed.";

            int size = Marshal.SizeOf(typeof(Input));
            if (string.Equals(kind, "click", StringComparison.OrdinalIgnoreCase))
            {
                if (SendInput(2, new[] { Mouse(LeftDown, 0), Mouse(LeftUp, 0) }, size) != 2)
                    return "Mouse click SendInput was incomplete.";
            }
            else if (string.Equals(kind, "wheel", StringComparison.OrdinalIgnoreCase))
            {
                if (SendInput(1, new[] { Mouse(Wheel, unchecked((uint)120)) }, size) != 1)
                    return "Mouse wheel SendInput was incomplete.";
            }
            else if (string.Equals(kind, "focus", StringComparison.OrdinalIgnoreCase))
            {
                if (SendInput(2, new[] { Key(0x46, 0), Key(0x46, KeyUp) }, size) != 2)
                    return "F key SendInput was incomplete.";
            }
            else return "Unknown input kind: " + kind;
            return null;
        }

        private static Input Mouse(uint flags, uint data)
        {
            Input input = new Input(); input.Type = InputMouse;
            input.Union.Mouse = new MouseInput { Flags = flags, MouseData = data };
            return input;
        }

        private static Input Key(ushort key, uint flags)
        {
            Input input = new Input(); input.Type = InputKeyboard;
            input.Union.Keyboard = new KeyboardInput { VirtualKey = key, Flags = flags };
            return input;
        }
    }
}
'@
}

$projectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
    $OutputDirectory = Join-Path $projectRoot "TestResults\GalaxyFull\$runId-player-input"
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) {
    throw "OutputDirectory already exists: $OutputDirectory"
}
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null

$logPath = Join-Path $OutputDirectory 'Player.log'
$requestPath = Join-Path $OutputDirectory 'request.json'
$resultPath = Join-Path $OutputDirectory 'result.json'
$events = [Collections.Generic.List[object]]::new()
$player = $null
$succeeded = $false
try {
    $arguments = @(
        '-omni-galaxy-player-input-acceptance',
        '-omni-galaxy-player-input-output', $OutputDirectory,
        '-omni-galaxy-player-input-timeout', [string]$TimeoutSeconds,
        '-force-d3d12',
        '-screen-fullscreen', '0',
        '-screen-width', '1920',
        '-screen-height', '1080',
        '-logFile', $logPath)
    $player = Start-Process -FilePath $PlayerPath -ArgumentList $arguments -PassThru -WindowStyle Normal
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds + 30)
    $lastRevision = 0
    while ([DateTime]::UtcNow -lt $deadline) {
        if (Test-Path -LiteralPath $resultPath -PathType Leaf) { break }
        if ($player.HasExited) { throw "Player exited before result.json (exit=$($player.ExitCode))." }
        if (Test-Path -LiteralPath $requestPath -PathType Leaf) {
            try {
                $request = Get-Content -Raw -Encoding UTF8 -LiteralPath $requestPath | ConvertFrom-Json
                if ([int]$request.revision -gt $lastRevision) {
                    if ([int]$request.processId -ne $player.Id) {
                        throw "Handshake PID mismatch: request=$($request.processId), launched=$($player.Id)."
                    }
                    $player.Refresh()
                    $handle = $player.MainWindowHandle
                    if ($handle -eq [IntPtr]::Zero) { throw 'Player MainWindowHandle is zero.' }
                    $failure = [OmniGalaxyPlayerInput.NativeInput]::Send(
                        $handle, [uint32]$player.Id, [string]$request.inputKind,
                        [float]$request.normalizedX, [float]$request.normalizedY)
                    if (-not [string]::IsNullOrEmpty($failure)) { throw $failure }
                    $events.Add([pscustomobject][ordered]@{
                        revision = [int]$request.revision
                        nonce = [string]$request.nonce
                        inputKind = [string]$request.inputKind
                        processId = $player.Id
                        mainWindowHandle = $handle.ToInt64()
                        sentUtc = [DateTime]::UtcNow.ToString('o')
                    })
                    $lastRevision = [int]$request.revision
                }
            } catch [System.Management.Automation.PipelineStoppedException] { throw }
              catch [System.Management.Automation.RuntimeException] { throw }
              catch { }
        }
        Start-Sleep -Milliseconds 50
    }

    if (-not (Test-Path -LiteralPath $resultPath -PathType Leaf)) {
        throw "Timed out waiting for Player result: $resultPath"
    }
    $result = Get-Content -Raw -Encoding UTF8 -LiteralPath $resultPath | ConvertFrom-Json
    if ([string]$result.status -ne 'completed') {
        throw "Player acceptance failed: $($result.failure)"
    }
    if ($events.Count -ne 3 -or -not $result.clickReceived -or
        -not $result.wheelReceived -or -not $result.focusReceived) {
        throw "Input evidence is incomplete: events=$($events.Count)."
    }

    $hashes = foreach ($name in $result.screenshots) {
        $path = Join-Path $OutputDirectory ([string]$name)
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Screenshot is missing: $path"
        }
        (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash
    }
    if (($hashes | Select-Object -Unique).Count -lt 3) {
        throw 'GPU screenshots did not change across the external input sequence.'
    }

    $manifestPath = Join-Path $OutputDirectory 'external-input-result.json'
    [pscustomobject][ordered]@{
        schemaVersion = 1
        status = 'completed'
        playerPath = [IO.Path]::GetFullPath($PlayerPath)
        outputDirectory = $OutputDirectory
        inputEvents = $events
        screenshotSha256 = $hashes
        playerResult = $result
    } | ConvertTo-Json -Depth 10 | Set-Content -Encoding UTF8 -LiteralPath $manifestPath
    $succeeded = $true
    [pscustomobject]@{
        Succeeded = $true
        OutputDirectory = $OutputDirectory
        ResultPath = $manifestPath
    }
} finally {
    if ($null -ne $player -and -not $player.HasExited) {
        if (-not $player.WaitForExit(5000)) { Stop-Process -Id $player.Id -Force }
    }
    if (-not $succeeded) {
        $events | ConvertTo-Json -Depth 8 | Set-Content -Encoding UTF8 -LiteralPath (
            Join-Path $OutputDirectory 'external-input-events.json')
    }
}

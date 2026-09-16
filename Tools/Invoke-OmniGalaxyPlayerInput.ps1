param(
    [string]$PlayerPath = 'G:\Unity\6.6\Omni\Temp\OmniPerformance\Players\Galaxy\OmniPerformanceGalaxy.exe',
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
    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    public static class NativeInput
    {
        private const uint InputMouse = 0;
        private const uint InputKeyboard = 1;
        private const uint MouseMove = 0x0001;
        private const uint LeftDown = 0x0002;
        private const uint LeftUp = 0x0004;
        private const uint RightDown = 0x0008;
        private const uint RightUp = 0x0010;
        private const uint Wheel = 0x0800;
        private const uint KeyUp = 0x0002;
        private const ushort KeyF = 0x46;
        private const ushort KeyW = 0x57;

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr handle, out Rect rect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr handle, ref Point point);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
        [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);

        public static string Send(IntPtr handle, uint expectedProcessId, string kind, float normalizedX, float normalizedY)
        {
            if (handle == IntPtr.Zero) return "Player has no main window handle.";
            BringWindowToTop(handle);
            SetForegroundWindow(handle);
            System.Threading.Thread.Sleep(120);
            if (GetForegroundWindow() != handle) return "Player window did not become foreground.";
            if (!GetClientRect(handle, out Rect rect)) return "GetClientRect failed.";

            float x = Math.Max(0.0f, Math.Min(1.0f, normalizedX));
            float y = Math.Max(0.0f, Math.Min(1.0f, normalizedY));
            Point point = new Point
            {
                X = (int)Math.Round((rect.Right - rect.Left) * x),
                Y = (int)Math.Round((rect.Bottom - rect.Top) * (1.0f - y))
            };
            if (!ClientToScreen(handle, ref point)) return "ClientToScreen failed.";
            IntPtr atPoint = WindowFromPoint(point);
            GetWindowThreadProcessId(atPoint, out uint owner);
            if (owner != expectedProcessId) return "Requested point is not owned by the Player process.";
            if (!SetCursorPos(point.X, point.Y)) return "SetCursorPos failed.";

            int size = Marshal.SizeOf(typeof(Input));
            if (string.Equals(kind, "click", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kind, "miss", StringComparison.OrdinalIgnoreCase))
            {
                return SendInput(2, new[] { Mouse(LeftDown, 0), Mouse(LeftUp, 0) }, size) == 2
                    ? null
                    : "Mouse click SendInput was incomplete.";
            }
            if (string.Equals(kind, "wheel-forward", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kind, "wheel-reverse", StringComparison.OrdinalIgnoreCase))
            {
                uint wheelDelta = string.Equals(kind, "wheel-forward", StringComparison.OrdinalIgnoreCase)
                    ? 120U
                    : unchecked((uint)-120);
                return SendInput(1, new[] { Mouse(Wheel, wheelDelta) }, size) == 1
                    ? null
                    : "Mouse wheel SendInput was incomplete.";
            }
            if (string.Equals(kind, "focus", StringComparison.OrdinalIgnoreCase))
            {
                return SendInput(2, new[] { Key(KeyF, 0), Key(KeyF, KeyUp) }, size) == 2
                    ? null
                    : "F key SendInput was incomplete.";
            }
            if (string.Equals(kind, "right-drag", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kind, "right-drag-w", StringComparison.OrdinalIgnoreCase))
            {
                return SendRightDrag(handle, expectedProcessId, point, size,
                    string.Equals(kind, "right-drag-w", StringComparison.OrdinalIgnoreCase));
            }
            return "Unknown input kind: " + kind;
        }

        private static string SendRightDrag(
            IntPtr handle, uint expectedProcessId, Point start, int size, bool withW)
        {
            if (SendInput(1, new[] { Mouse(RightDown, 0) }, size) != 1)
                return "Right-button down SendInput was incomplete.";
            System.Threading.Thread.Sleep(60);
            if (withW && SendInput(1, new[] { Key(KeyW, 0) }, size) != 1)
                return "W key down SendInput was incomplete.";
            System.Threading.Thread.Sleep(60);
            if (SendInput(2, new[] { MouseMove(80, -28), MouseMove(45, 12) }, size) != 2)
                return "Right-drag movement SendInput was incomplete.";
            System.Threading.Thread.Sleep(70);
            if (withW && SendInput(1, new[] { Key(KeyW, KeyUp) }, size) != 1)
                return "W key up SendInput was incomplete.";
            System.Threading.Thread.Sleep(60);
            if (SendInput(1, new[] { Mouse(RightUp, 0) }, size) != 1)
                return "Right-button up SendInput was incomplete.";

            if (!GetCursorPos(out Point current)) return "GetCursorPos failed after right-drag.";
            IntPtr atPoint = WindowFromPoint(current);
            GetWindowThreadProcessId(atPoint, out uint owner);
            return owner == expectedProcessId
                ? null
                : "Right-drag left the Player process window.";
        }

        private static Input Mouse(uint flags, uint data)
        {
            Input input = new Input { Type = InputMouse };
            input.Union.Mouse = new MouseInput { Flags = flags, MouseData = data };
            return input;
        }

        private static Input MouseMove(int dx, int dy)
        {
            Input input = new Input { Type = InputMouse };
            input.Union.Mouse = new MouseInput { Dx = dx, Dy = dy, Flags = MouseMove };
            return input;
        }

        private static Input Key(ushort key, uint flags)
        {
            Input input = new Input { Type = InputKeyboard };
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
$PlayerPath = [IO.Path]::GetFullPath($PlayerPath)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-Path -LiteralPath $PlayerPath -PathType Leaf)) {
    throw "Player was not found: $PlayerPath"
}
if (Test-Path -LiteralPath $OutputDirectory) {
    throw "OutputDirectory already exists: $OutputDirectory"
}
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null

$logPath = Join-Path $OutputDirectory 'Player.log'
$requestPath = Join-Path $OutputDirectory 'request.json'
$resultPath = Join-Path $OutputDirectory 'result.json'
$events = [Collections.Generic.List[object]]::new()
$player = $null
$startedByRunner = $false
$succeeded = $false
$manifestPath = Join-Path $OutputDirectory 'external-input-result.json'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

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
    $startedByRunner = $true
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds + 30)
    $lastRevision = 0
    $requestNonce = $null
    while ([DateTime]::UtcNow -lt $deadline) {
        if (Test-Path -LiteralPath $resultPath -PathType Leaf) { break }
        if ($player.HasExited) {
            throw "Player exited before result.json (exit=$($player.ExitCode))."
        }
        if (Test-Path -LiteralPath $requestPath -PathType Leaf) {
            $request = Get-Content -Raw -Encoding UTF8 -LiteralPath $requestPath | ConvertFrom-Json
            if ([int]$request.revision -gt $lastRevision) {
                if ($null -eq $requestNonce) { $requestNonce = [string]$request.nonce }
                if ([string]$request.nonce -ne $requestNonce) {
                    throw 'Input request nonce changed during one Player acceptance run.'
                }
                if ([int]$request.processId -ne $player.Id) {
                    throw "Handshake PID mismatch: request=$($request.processId), launched=$($player.Id)."
                }
                if ([int]$request.screenWidth -ne 1920 -or [int]$request.screenHeight -ne 1080) {
                    throw "Input request resolution mismatch: $($request.screenWidth)x$($request.screenHeight)."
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
                    normalizedX = [float]$request.normalizedX
                    normalizedY = [float]$request.normalizedY
                    processId = $player.Id
                    mainWindowHandle = $handle.ToInt64()
                    sentUtc = [DateTime]::UtcNow.ToString('o')
                })
                $lastRevision = [int]$request.revision
            }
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
    if ($events.Count -ne 7 -or -not $result.clickReceived -or -not $result.clickHit -or
        -not $result.missReceived -or $result.missHit -or
        -not $result.wheelForwardReceived -or -not $result.wheelReverseReceived -or
        -not $result.focusReceived -or -not $result.rightDragReceived -or
        -not $result.rightDragWReceived) {
        throw "Input evidence is incomplete: events=$($events.Count)."
    }
    if ($null -eq $result.inputEvidence -or $result.inputEvidence.Count -ne 7) {
        throw 'Runtime input evidence did not contain exactly seven observed transitions.'
    }
    foreach ($evidence in $result.inputEvidence) {
        if ([string]::IsNullOrWhiteSpace([string]$evidence.logicalEye) -or
            [string]::IsNullOrWhiteSpace([string]$evidence.selectionId) -or
            [float]$evidence.cameraDistance -le 0.0) {
            throw 'Runtime input evidence lacks a logical eye, selection ID, or camera distance.'
        }
    }

    $hashes = foreach ($name in $result.screenshots) {
        $path = Join-Path $OutputDirectory ([string]$name)
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Screenshot is missing: $path"
        }
        (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash
    }
    if (($hashes | Select-Object -Unique).Count -lt 5) {
        throw 'GPU screenshots did not change across the real input sequence.'
    }

    [IO.File]::WriteAllText($manifestPath, ([pscustomobject][ordered]@{
        schemaVersion = 2
        status = 'completed'
        playerPath = $PlayerPath
        outputDirectory = $OutputDirectory
        inputEvents = $events
        screenshotSha256 = $hashes
        playerResult = $result
    } | ConvertTo-Json -Depth 12), $utf8NoBom)
    $succeeded = $true
    [pscustomobject]@{ Succeeded = $true; OutputDirectory = $OutputDirectory; ResultPath = $manifestPath }
}
finally {
    if ($null -ne $player -and $startedByRunner -and -not $player.HasExited) {
        if (-not $player.WaitForExit(5000)) {
            # Only the PID started above is eligible for cleanup.
            Stop-Process -Id $player.Id -Force
        }
    }
    if (-not $succeeded) {
        [IO.File]::WriteAllText(
            (Join-Path $OutputDirectory 'external-input-events.json'),
            ($events | ConvertTo-Json -Depth 10),
            $utf8NoBom)
    }
}

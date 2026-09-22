param(
    [Parameter(Mandatory = $true)]
    [string]$Command,

    [int]$TimeoutSeconds = 300,
    [ValidateRange(1, 30)]
    [int]$MouseDownObservationTimeoutSeconds = 3,
    [switch]$CompileOnly,
    [switch]$PassThru
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Keep new embedded C# comments ASCII-compatible. Windows PowerShell 5.1 and its
# legacy CodeDOM compiler can misdecode some UTF-8 sequences and consume declarations.
if (-not ('OmniGalaxyExternalInput.NativeInput' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace OmniGalaxyExternalInput
{
    public enum InputKind
    {
        MouseDown,
        MouseUp,
        MouseClick,
        MouseMove,
        MouseRightDrag,
        MouseWheel,
        KeyDown,
        KeyUp,
        CaptureSceneView,
        MouseLeftDrag,
        MouseMiddleDrag,
        MouseAltRightDragAcrossBoundary,
        MouseDoubleClick
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X; public int Y; }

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

    public sealed class Result
    {
        public long ForegroundWindow;
        public bool ForegroundOwnedByUnity;
        public long WindowAtPoint;
        public long FocusedWindow;
        public bool PointOwnedByUnity;
        public int RequestedStartX;
        public int RequestedStartY;
        public int CursorX;
        public int CursorY;
        public int CursorSettleAttempts;
        public int CursorReleaseAttempts;
        public uint SentInputCount;
        public bool MouseDownObserved;
        public int DragObservedCount;
        public string Failure;
    }

    public static class NativeInput
    {
        private const uint InputMouse = 0;
        private const uint InputKeyboard = 1;
        private const uint MouseLeftDown = 0x0002;
        private const uint MouseLeftUp = 0x0004;
        private const uint MouseRightDown = 0x0008;
        private const uint MouseRightUp = 0x0010;
        private const uint MouseMiddleDown = 0x0020;
        private const uint MouseMiddleUp = 0x0040;
        private const uint MouseMove = 0x0001;
        private const uint MouseWheel = 0x0800;
        private const uint MouseVirtualDesk = 0x4000;
        private const uint MouseAbsolute = 0x8000;
        private const uint KeyUp = 0x0002;
        private const int ShowRestore = 9;
        private const int VirtualScreenX = 76;
        private const int VirtualScreenY = 77;
        private const int VirtualScreenWidth = 78;
        private const int VirtualScreenHeight = 79;
        // Deliver a real gesture in three substantial segments. A heavily-rendering Scene View
        // can coalesce OS move messages between editor updates; 40px-class segments still prove
        // the requested rotation when only one segment reaches IMGUI, while three segments keep
        // the segmentation-independence contract exercised.
        private const int RightDragMoveSteps = 3;
        private const int RightDragMoveDelayMilliseconds = 1000;
        private const int RightDragHeldKeyMoveDelayMilliseconds = 500;
        private const int RightDragPreFirstMoveDelayMilliseconds = 250;
        private const int RightDragPreMouseUpDelayMilliseconds = 1000;
        private const int RightDragObservationTimeoutMilliseconds = 3000;
        private const int LeftDragMoveSteps = 3;
        private const int LeftDragMoveDelayMilliseconds = 80;
        private const int CursorSettleAttempts = 12;
        private const int CursorSettleDelayMilliseconds = 40;
        private const int CursorSettleRequiredStableSamples = 2;
        private const int CursorReleaseAttempts = 2;
        private const int FocusTargetAttempts = 3;
        public const uint RightDragExpectedInputCount = RightDragMoveSteps + 2;
        private const int RightDragPreDragKeyHoldMilliseconds = 400;
        public const uint RightDragWithPreDragKeyExpectedInputCount = RightDragMoveSteps + 4;
        public const uint AltRightBoundaryDragExpectedInputCount =
            (RightDragMoveSteps * 3) + 4;
        public const uint LeftDragExpectedInputCount = LeftDragMoveSteps + 2;
        public const uint MiddleDragExpectedInputCount = LeftDragMoveSteps + 2;

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetFocus();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(
            IntPtr handle, out uint processId);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(
            uint attach, uint attachTo, bool attachInput);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

        public static Result Send(
            long mainWindow,
            int x,
            int y,
            InputKind kind,
            int virtualKey,
            int wheelDelta)
        {
            var result = new Result();
            result.RequestedStartX = x;
            result.RequestedStartY = y;
            IntPtr main = new IntPtr(mainWindow);
            if (kind == InputKind.MouseUp)
            {
                return SendMouseUpWithoutReposition(main, result);
            }
            ActivateUnityWindow(main);
            IntPtr foreground = GetForegroundWindow();
            result.ForegroundWindow = foreground.ToInt64();
            if (foreground != main)
            {
                result.Failure = "Unity main window is not foreground.";
                return result;
            }

            bool pointerInput =
                kind == InputKind.MouseDown ||
                kind == InputKind.MouseClick || kind == InputKind.MouseDoubleClick ||
                kind == InputKind.MouseMove ||
                kind == InputKind.MouseWheel;
            Point targetPoint = new Point { X = x, Y = y };
            Point cursor;
            // Unity's Scene View shortcuts use the window under the physical cursor as their
            // Shortcut context even after the requested child HWND has received keyboard focus.
            // Position every injected gesture over the verified Scene View point before focus and
            // SendInput; otherwise KeyDown reaches beforeSceneGui but Frame Selected is not invoked.
            if (!SetCursorPos(x, y))
            {
                result.Failure = "SetCursorPos failed.";
                return result;
            }

            GetCursorPos(out cursor);
            if (Math.Abs(cursor.X - x) > 1 || Math.Abs(cursor.Y - y) > 1)
            {
                result.Failure = "Cursor was moved by another owner before SendInput.";
                return result;
            }
            result.CursorX = cursor.X;
            result.CursorY = cursor.Y;

            IntPtr atPoint = WindowFromPoint(targetPoint);
            result.WindowAtPoint = atPoint.ToInt64();
            result.PointOwnedByUnity =
                atPoint == main || IsChild(main, atPoint) ||
                IsOwnedBySameProcess(main, atPoint);
            if (!result.PointOwnedByUnity)
            {
                result.Failure = "WindowFromPoint is not owned by the requested Unity window.";
                return result;
            }

            result.FocusedWindow = FocusTargetWindow(atPoint).ToInt64();
            if (kind != InputKind.MouseDoubleClick &&
                result.FocusedWindow != atPoint.ToInt64())
            {
                result.Failure = "The Unity child window at the input point did not receive OS focus.";
                return result;
            }

            int inputSize = Marshal.SizeOf(typeof(Input));
            int settleAttempts = 0;
            int releaseAttempts = 0;
            string preparationFailure = null;
            bool pointerPrepared = true;
            if (pointerInput && kind == InputKind.MouseDoubleClick)
            {
                // A bare RMB-up is useful for recovering a stale Scene View FPS clutch, but the
                // Hierarchy interprets it as a context-menu gesture. A double click is an isolated
                // left-button operation, so only settle the cursor here.
                pointerPrepared = TrySettleCursor(
                    x,
                    y,
                    out cursor,
                    out settleAttempts);
                if (!pointerPrepared)
                {
                    preparationFailure =
                        "Cursor did not converge at the hierarchy double-click target; " +
                        "settleAttempts=" + settleAttempts +
                        ", cursor=(" + cursor.X + "," + cursor.Y + ").";
                }
            }
            else if (pointerInput)
            {
                pointerPrepared = TryPreparePointerAfterFocus(
                    x,
                    y,
                    inputSize,
                    out cursor,
                    out settleAttempts,
                    out releaseAttempts,
                    out preparationFailure);
            }
            if (pointerInput && !pointerPrepared)
            {
                result.CursorSettleAttempts = settleAttempts;
                result.CursorReleaseAttempts = releaseAttempts;
                result.CursorX = cursor.X;
                result.CursorY = cursor.Y;
                result.Failure = preparationFailure;
                return result;
            }
            if (pointerInput)
            {
                result.CursorSettleAttempts = settleAttempts;
                result.CursorReleaseAttempts = releaseAttempts;
                result.CursorX = cursor.X;
                result.CursorY = cursor.Y;
            }

            if (kind == InputKind.MouseMove)
            {
                // SetCursorPos above runs before the Scene View child receives focus. Move one
                // physical pixel after focus so Unity initializes its local hover position before
                // the absolute target move. Without this, a later click can surface as a drag from
                // the default (0,0) position on a slow Scene View frame.
                SetCursorPos(x > 0 ? x - 1 : x + 1, y);
                System.Threading.Thread.Sleep(80);
            }

            Input input = new Input();
            if (kind == InputKind.MouseDown || kind == InputKind.MouseUp ||
                kind == InputKind.MouseClick ||
                kind == InputKind.MouseDoubleClick ||
                kind == InputKind.MouseMove ||
                kind == InputKind.MouseWheel)
            {
                uint flags;
                int absoluteX = 0;
                int absoluteY = 0;
                if (kind == InputKind.MouseClick || kind == InputKind.MouseDoubleClick)
                {
                    flags = MouseLeftDown;
                }
                else if (kind == InputKind.MouseDown)
                {
                    flags = MouseMove | MouseAbsolute | MouseVirtualDesk | MouseLeftDown;
                    absoluteX = NormalizeVirtualDesktopCoordinate(
                        x, GetSystemMetrics(VirtualScreenX),
                        GetSystemMetrics(VirtualScreenWidth));
                    absoluteY = NormalizeVirtualDesktopCoordinate(
                        y, GetSystemMetrics(VirtualScreenY),
                        GetSystemMetrics(VirtualScreenHeight));
                }
                else if (kind == InputKind.MouseUp)
                {
                    flags = MouseLeftUp;
                }
                else if (kind == InputKind.MouseWheel)
                {
                    flags = MouseWheel;
                }
                else
                {
                    flags = MouseMove | MouseAbsolute | MouseVirtualDesk;
                    absoluteX = NormalizeVirtualDesktopCoordinate(
                        x, GetSystemMetrics(VirtualScreenX),
                        GetSystemMetrics(VirtualScreenWidth));
                    absoluteY = NormalizeVirtualDesktopCoordinate(
                        y, GetSystemMetrics(VirtualScreenY),
                        GetSystemMetrics(VirtualScreenHeight));
                }

                input.Type = InputMouse;
                input.Union.Mouse = new MouseInput
                {
                    Dx = absoluteX,
                    Dy = absoluteY,
                    Flags = flags,
                    MouseData = kind == InputKind.MouseWheel
                        ? unchecked((uint)wheelDelta)
                        : 0u,
                };
            }
            else
            {
                input.Type = InputKeyboard;
                input.Union.Keyboard = new KeyboardInput
                {
                    VirtualKey = checked((ushort)virtualKey),
                    Flags = kind == InputKind.KeyUp ? KeyUp : 0u,
                };
            }

            uint expectedInputCount = 1u;
            if (kind == InputKind.MouseClick)
            {
                uint downCount = SendInput(1u, new[] { input }, inputSize);
                System.Threading.Thread.Sleep(120);
                input.Union.Mouse.Flags = MouseLeftUp;
                uint upCount = SendInput(1u, new[] { input }, inputSize);
                result.SentInputCount = downCount + upCount;
                expectedInputCount = 2u;
            }
            else if (kind == InputKind.MouseDoubleClick)
            {
                uint accepted = 0u;
                for (int click = 0; click < 2; click++)
                {
                    input.Union.Mouse.Flags = MouseLeftDown;
                    accepted += SendInput(1u, new[] { input }, inputSize);
                    System.Threading.Thread.Sleep(60);
                    input.Union.Mouse.Flags = MouseLeftUp;
                    accepted += SendInput(1u, new[] { input }, inputSize);
                    if (click == 0)
                    {
                        System.Threading.Thread.Sleep(80);
                    }
                }
                result.SentInputCount = accepted;
                expectedInputCount = 4u;
            }
            else
            {
                result.SentInputCount = SendInput(1u, new[] { input }, inputSize);
            }
            if (result.SentInputCount != expectedInputCount)
            {
                result.Failure = "SendInput did not accept the complete input gesture.";
            }
            return result;
        }

        private static Result SendMouseUpWithoutReposition(IntPtr main, Result result)
        {
            // A release must not refocus or reposition while Unity owns the pressed button.
            // Always send the Up first so an ownership diagnostic cannot leave a stuck button.
            IntPtr foreground = GetForegroundWindow();
            result.ForegroundWindow = foreground.ToInt64();
            Point cursor;
            bool hasCursor = GetCursorPos(out cursor);
            if (hasCursor)
            {
                result.CursorX = cursor.X;
                result.CursorY = cursor.Y;
                IntPtr atPoint = WindowFromPoint(cursor);
                result.WindowAtPoint = atPoint.ToInt64();
                result.FocusedWindow = atPoint.ToInt64();
                result.PointOwnedByUnity = atPoint == main || IsChild(main, atPoint);
            }

            Input input = new Input { Type = InputMouse };
            input.Union.Mouse = new MouseInput { Flags = MouseLeftUp };
            int inputSize = Marshal.SizeOf(typeof(Input));
            result.SentInputCount = SendInput(1u, new[] { input }, inputSize);
            if (result.SentInputCount != 1u)
            {
                result.Failure = "SendInput did not accept the mouse release.";
            }
            else if (foreground != main && foreground != IntPtr.Zero)
            {
                result.Failure = "Unity main window lost foreground before mouse release.";
            }
            else if (!hasCursor || !result.PointOwnedByUnity)
            {
                result.Failure = "Mouse release point is not owned by the requested Unity window.";
            }
            return result;
        }

        public static Result SendRightDrag(
            long mainWindow,
            int startX,
            int startY,
            int endX,
            int endY,
            int sceneViewRight,
            bool traverseOutsideAndReturn,
            int preDragVirtualKey,
            bool holdVirtualKeyDuringDrag,
            bool releaseMouseBeforeKey,
            string observationPath,
            string requestId)
        {
            var result = new Result();
            result.RequestedStartX = startX;
            result.RequestedStartY = startY;
            IntPtr main = new IntPtr(mainWindow);
            ActivateUnityWindow(main);
            IntPtr foreground = GetForegroundWindow();
            result.ForegroundWindow = foreground.ToInt64();
            if (foreground != main)
            {
                result.Failure = "Unity main window is not foreground.";
                return result;
            }
            if (!SetCursorPos(startX, startY))
            {
                result.Failure = "SetCursorPos failed.";
                return result;
            }

            Point cursor;
            GetCursorPos(out cursor);
            result.CursorX = cursor.X;
            result.CursorY = cursor.Y;
            if (Math.Abs(cursor.X - startX) > 1 || Math.Abs(cursor.Y - startY) > 1)
            {
                result.Failure = "Cursor was moved by another owner before RMB drag.";
                return result;
            }

            IntPtr atPoint = WindowFromPoint(cursor);
            result.WindowAtPoint = atPoint.ToInt64();
            result.PointOwnedByUnity = atPoint == main || IsChild(main, atPoint) ||
                IsOwnedBySameProcess(main, atPoint);
            if (!result.PointOwnedByUnity)
            {
                result.Failure = "WindowFromPoint is not owned by the requested Unity window.";
                return result;
            }

            // Floating Scene Views are top-level windows, not children of the main host.
            // Activate only the already validated same-process root, never another app.
            IntPtr targetRoot = GetAncestor(atPoint, 2u);
            if (targetRoot != main)
            {
                if (!IsOwnedBySameProcess(main, targetRoot))
                {
                    result.Failure = "RMB target root is not owned by the requested Unity process.";
                    return result;
                }
                ActivateUnityWindow(targetRoot);
                result.ForegroundWindow = GetForegroundWindow().ToInt64();
                if (GetForegroundWindow() != targetRoot)
                {
                    result.Failure = "Floating Unity Scene View did not become foreground.";
                    return result;
                }
            }
            // Record ownership while the target exists. A lifecycle test may close it
            // before the response is serialized; a dead HWND cannot be queried again.
            result.ForegroundOwnedByUnity = IsOwnedBySameProcess(main, GetForegroundWindow());
            result.FocusedWindow = FocusTargetWindow(atPoint).ToInt64();
            if (result.FocusedWindow != atPoint.ToInt64())
            {
                result.Failure = "The Unity child window at the RMB drag point did not receive OS focus.";
                return result;
            }

            int inputSize = Marshal.SizeOf(typeof(Input));
            int settleAttempts;
            int releaseAttempts;
            string preparationFailure;
            if (!TryPreparePointerAfterFocus(
                    startX,
                    startY,
                    inputSize,
                    out cursor,
                    out settleAttempts,
                    out releaseAttempts,
                    out preparationFailure))
            {
                result.CursorSettleAttempts = settleAttempts;
                result.CursorReleaseAttempts = releaseAttempts;
                result.CursorX = cursor.X;
                result.CursorY = cursor.Y;
                result.Failure = preparationFailure;
                return result;
            }
            result.CursorSettleAttempts = settleAttempts;
            result.CursorReleaseAttempts = releaseAttempts;
            result.CursorX = cursor.X;
            result.CursorY = cursor.Y;

            uint rightDownAccepted = 0u;
            uint keyDownAccepted = 0u;
            uint keyUpAccepted = 0u;
            uint cleanupKeyUpAccepted = 0u;
            uint dragAccepted = 0u;
            uint rightUpAccepted = 0u;
            uint cleanupRightUpAccepted = 0u;
            uint accepted = 0u;
            bool rightDownSent = false;
            bool rightUpSent = false;
            bool keyDownSent = false;
            bool keyUpSent = false;
            int observedSequence = 0;
            // Observe MouseDown before the native clutch enters its modal loop.
            // A normal RMB drag only synchronizes the first managed MouseDrag;
            // waiting for every drag would prevent MouseUp and deadlock the two sides.
            // Alt+RMB boundary traversal is different because its gesture router keeps
            // publishing observations from the modal loop, so every step is synchronized.
            bool synchronizeDragObservation = traverseOutsideAndReturn;
            bool canSendMoves = false;

            try
            {
                if (traverseOutsideAndReturn && preDragVirtualKey != 0)
                {
                    Input keyInput = new Input { Type = InputKeyboard };
                    keyInput.Union.Keyboard = new KeyboardInput
                    {
                        VirtualKey = checked((ushort)preDragVirtualKey),
                        Flags = 0u,
                    };
                    keyDownAccepted = SendInput(1u, new[] { keyInput }, inputSize);
                    accepted += keyDownAccepted;
                    keyDownSent = keyDownAccepted == 1u;
                    if (!keyDownSent)
                    {
                        result.Failure = "SendInput did not accept Alt down before RMB down.";
                    }
                }

                Input input = new Input { Type = InputMouse };
                input.Union.Mouse = new MouseInput { Flags = MouseRightDown };
                rightDownAccepted = SendInput(1u, new[] { input }, inputSize);
                accepted += rightDownAccepted;
                rightDownSent = rightDownAccepted == 1u;
                if (!rightDownSent)
                {
                    result.Failure = "SendInput did not accept RMB down.";
                }

                result.MouseDownObserved = rightDownSent && WaitForObservation(
                        observationPath,
                        requestId,
                        "MouseDown",
                        0,
                        false,
                        RightDragObservationTimeoutMilliseconds,
                        out observedSequence);
                canSendMoves = rightDownSent && result.MouseDownObserved;
                if (rightDownSent && !result.MouseDownObserved)
                {
                    result.Failure = "Unity did not observe RMB MouseDown before the bounded timeout.";
                }

                if (canSendMoves && preDragVirtualKey != 0 && !keyDownSent)
                {
                    Input keyInput = new Input { Type = InputKeyboard };
                    keyInput.Union.Keyboard = new KeyboardInput
                    {
                        VirtualKey = checked((ushort)preDragVirtualKey),
                        Flags = 0u,
                    };
                    keyDownAccepted = SendInput(1u, new[] { keyInput }, inputSize);
                    accepted += keyDownAccepted;
                    keyDownSent = keyDownAccepted == 1u;
                    if (!keyDownSent)
                    {
                        result.Failure = "SendInput did not accept the pre-drag key down.";
                    }
                    else if (!holdVirtualKeyDuringDrag)
                    {
                        System.Threading.Thread.Sleep(RightDragPreDragKeyHoldMilliseconds);
                        keyInput.Union.Keyboard = new KeyboardInput
                        {
                            VirtualKey = checked((ushort)preDragVirtualKey),
                            Flags = KeyUp,
                        };
                        keyUpAccepted = SendInput(1u, new[] { keyInput }, inputSize);
                        accepted += keyUpAccepted;
                        keyUpSent = keyUpAccepted == 1u;
                        if (!keyUpSent)
                        {
                            result.Failure = "SendInput did not accept the pre-drag key up.";
                        }
                    }
                }

                if (canSendMoves && !synchronizeDragObservation)
                {
                    // Give managed Scene GUI time to receive MouseDown before the first
                    // move. Do not wait on a file here; always finish the bounded sequence.
                    System.Threading.Thread.Sleep(RightDragPreFirstMoveDelayMilliseconds);
                }

                int sentX = 0;
                int sentY = 0;
                int[] targetXs = traverseOutsideAndReturn
                    ? new[] { sceneViewRight + 40, sceneViewRight + 140, endX }
                    : new[] { endX };
                int[] targetYs = traverseOutsideAndReturn
                    ? new[] { startY, startY, endY }
                    : new[] { endY };
                int observationStep = 0;
                for (int segment = 0;
                     canSendMoves &&
                     String.IsNullOrEmpty(result.Failure) &&
                     segment < targetXs.Length;
                     segment++)
                {
                    int segmentStartX = sentX;
                    int segmentStartY = sentY;
                    int segmentTargetX = targetXs[segment] - startX;
                    int segmentTargetY = targetYs[segment] - startY;
                    for (int step = 1;
                         String.IsNullOrEmpty(result.Failure) &&
                         step <= RightDragMoveSteps;
                         step++)
                    {
                        int cumulativeX = segmentStartX + (int)Math.Round(
                            (segmentTargetX - segmentStartX) *
                            (step / (double)RightDragMoveSteps));
                        int cumulativeY = segmentStartY + (int)Math.Round(
                            (segmentTargetY - segmentStartY) *
                            (step / (double)RightDragMoveSteps));
                        input.Union.Mouse = new MouseInput
                        {
                            Dx = cumulativeX - sentX,
                            Dy = cumulativeY - sentY,
                            Flags = MouseMove,
                        };
                        if (!traverseOutsideAndReturn)
                        {
                            // Request coordinates are physical pixels, not accelerated mouse
                            // counts. Keep the observed gesture on the validated canvas path.
                            input.Union.Mouse = new MouseInput
                            {
                                Dx = NormalizeVirtualDesktopCoordinate(
                                    startX + cumulativeX,
                                    GetSystemMetrics(VirtualScreenX),
                                    GetSystemMetrics(VirtualScreenWidth)),
                                Dy = NormalizeVirtualDesktopCoordinate(
                                    startY + cumulativeY,
                                    GetSystemMetrics(VirtualScreenY),
                                    GetSystemMetrics(VirtualScreenHeight)),
                                Flags = MouseMove | MouseAbsolute | MouseVirtualDesk,
                            };
                        }
                        uint moveAccepted = SendInput(1u, new[] { input }, inputSize);
                        accepted += moveAccepted;
                        dragAccepted += moveAccepted;
                        sentX = cumulativeX;
                        sentY = cumulativeY;
                        observationStep++;
                        bool observed = true;
                        bool observeThisMove =
                            synchronizeDragObservation || observationStep == 1;
                        if (observeThisMove)
                        {
                            observed = WaitForObservation(
                                observationPath,
                                requestId,
                                "MouseDrag",
                                observationStep,
                                synchronizeDragObservation,
                                RightDragObservationTimeoutMilliseconds,
                                out observedSequence);
                            result.DragObservedCount = Math.Max(
                                result.DragObservedCount, observedSequence);
                        }
                        if (!observed)
                        {
                            result.Failure =
                                "Unity did not observe RMB MouseDrag step " +
                                observationStep + " before the bounded timeout.";
                            break;
                        }
                        System.Threading.Thread.Sleep(holdVirtualKeyDuringDrag
                            ? RightDragHeldKeyMoveDelayMilliseconds
                            : RightDragMoveDelayMilliseconds);
                        if (!traverseOutsideAndReturn &&
                            (!GetCursorPos(out cursor) ||
                             Math.Abs(cursor.X - (startX + cumulativeX)) > 1 ||
                             Math.Abs(cursor.Y - (startY + cumulativeY)) > 1))
                        {
                            result.Failure = "RMB cursor left the requested physical-pixel path at step " + step + ".";
                            break;
                        }
                    }
                }

                if (canSendMoves && !synchronizeDragObservation &&
                    dragAccepted > 0u)
                {
                    // Let managed code consume the final move before MouseUp so the
                    // complete sequence cannot collapse into a click.
                    System.Threading.Thread.Sleep(RightDragPreMouseUpDelayMilliseconds);
                }

                if (holdVirtualKeyDuringDrag && releaseMouseBeforeKey)
                {
                    input = new Input { Type = InputMouse };
                    input.Union.Mouse = new MouseInput { Flags = MouseRightUp };
                    rightUpAccepted = SendInput(1u, new[] { input }, inputSize);
                    accepted += rightUpAccepted;
                    rightUpSent = rightUpAccepted == 1u;
                    if (!rightUpSent && String.IsNullOrEmpty(result.Failure))
                    {
                        result.Failure = "SendInput did not accept RMB up before key up.";
                    }
                }

                if (preDragVirtualKey != 0 && holdVirtualKeyDuringDrag)
                {
                    Input keyInput = new Input { Type = InputKeyboard };
                    keyInput.Union.Keyboard = new KeyboardInput
                    {
                        VirtualKey = checked((ushort)preDragVirtualKey),
                        Flags = KeyUp,
                    };
                    keyUpAccepted = SendInput(1u, new[] { keyInput }, inputSize);
                    accepted += keyUpAccepted;
                    keyUpSent = keyUpAccepted == 1u;
                    if (!keyUpSent && String.IsNullOrEmpty(result.Failure))
                    {
                        result.Failure = "SendInput did not accept held key up.";
                    }
                }
                else if (preDragVirtualKey != 0)
                {
                    // A redundant uncounted KeyUp prevents a pre-drag test from leaking input.
                    Input keyInput = new Input { Type = InputKeyboard };
                    keyInput.Union.Keyboard = new KeyboardInput
                    {
                        VirtualKey = checked((ushort)preDragVirtualKey),
                        Flags = KeyUp,
                    };
                    cleanupKeyUpAccepted = SendInput(1u, new[] { keyInput }, inputSize);
                    if (cleanupKeyUpAccepted != 1u && String.IsNullOrEmpty(result.Failure))
                    {
                        result.Failure = "SendInput did not accept the cleanup key up.";
                    }
                }

                if (!rightUpSent)
                {
                    input = new Input { Type = InputMouse };
                    input.Union.Mouse = new MouseInput { Flags = MouseRightUp };
                    rightUpAccepted = SendInput(1u, new[] { input }, inputSize);
                    accepted += rightUpAccepted;
                    rightUpSent = rightUpAccepted == 1u;
                    if (!rightUpSent && String.IsNullOrEmpty(result.Failure))
                    {
                        result.Failure = "SendInput did not accept RMB up.";
                    }
                }

                result.SentInputCount = accepted;
                GetCursorPos(out cursor);
                result.CursorX = cursor.X;
                result.CursorY = cursor.Y;
                uint expectedInputCount = traverseOutsideAndReturn
                    ? AltRightBoundaryDragExpectedInputCount
                    : preDragVirtualKey == 0
                        ? RightDragExpectedInputCount
                        : RightDragWithPreDragKeyExpectedInputCount;
                if (accepted != expectedInputCount)
                {
                    result.Failure =
                        "SendInput count mismatch for RMB drag gesture: " +
                        "rightDown=" + rightDownAccepted +
                        ", keyDown=" + keyDownAccepted +
                        ", keyUp=" + keyUpAccepted +
                        ", drag=" + dragAccepted +
                        ", cleanupKeyUp=" + cleanupKeyUpAccepted +
                        ", rightUp=" + rightUpAccepted +
                        ", expected=" + expectedInputCount +
                        ", actual=" + accepted + ".";
                }
            }
            finally
            {
                // Always release both devices after a partial or failed test gesture.
                if (keyDownSent && !keyUpSent)
                {
                    Input cleanupKey = new Input { Type = InputKeyboard };
                    cleanupKey.Union.Keyboard = new KeyboardInput
                    {
                        VirtualKey = checked((ushort)preDragVirtualKey),
                        Flags = KeyUp,
                    };
                    cleanupKeyUpAccepted = SendInput(1u, new[] { cleanupKey }, inputSize);
                    if (cleanupKeyUpAccepted != 1u && String.IsNullOrEmpty(result.Failure))
                    {
                        result.Failure = "SendInput did not accept final held key cleanup.";
                    }
                }
                if (rightDownSent && !rightUpSent)
                {
                    Input cleanupMouse = new Input { Type = InputMouse };
                    cleanupMouse.Union.Mouse = new MouseInput { Flags = MouseRightUp };
                    cleanupRightUpAccepted = SendInput(
                        1u, new[] { cleanupMouse }, inputSize);
                    if (cleanupRightUpAccepted != 1u && String.IsNullOrEmpty(result.Failure))
                    {
                        result.Failure = "SendInput did not accept final RMB cleanup.";
                    }
                }
                if (!String.IsNullOrEmpty(result.Failure))
                {
                    // A failed Scene View native clutch may remain modal after RMB Up.
                    // Keep the failure result, but send a bounded Escape cleanup after
                    // reactivating the main window and allowing release processing.
                    System.Threading.Thread.Sleep(500);
                    ActivateUnityWindow(main);
                    System.Threading.Thread.Sleep(150);
                    Input escape = new Input { Type = InputKeyboard };
                    escape.Union.Keyboard = new KeyboardInput
                    {
                        VirtualKey = 0x1B,
                        Flags = 0u,
                    };
                    uint escapeDown = SendInput(1u, new[] { escape }, inputSize);
                    // Hold Escape as long as the normal QA key path. This is failure
                    // cleanup only and never changes the acceptance result.
                    System.Threading.Thread.Sleep(500);
                    escape.Union.Keyboard = new KeyboardInput
                    {
                        VirtualKey = 0x1B,
                        Flags = KeyUp,
                    };
                    uint escapeUp = SendInput(1u, new[] { escape }, inputSize);
                    if (escapeDown != 1u || escapeUp != 1u)
                    {
                        result.Failure += " Escape recovery was not fully accepted.";
                    }
                }
            }

            return result;
        }
        private static bool WaitForObservation(
            string path,
            string requestId,
            string kind,
            int minimumSequence,
            bool requireGestureActive,
            int timeoutMilliseconds,
            out int sequence)
        {
            sequence = 0;
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        string text = File.ReadAllText(path);
                        int parsedSequence = ReadObservationSequence(text);
                        if (text.IndexOf(requestId, StringComparison.Ordinal) >= 0 &&
                            text.IndexOf(kind, StringComparison.Ordinal) >= 0 &&
                            (!requireGestureActive ||
                             (text.IndexOf("gestureActive", StringComparison.Ordinal) >= 0 &&
                              text.IndexOf("true", StringComparison.Ordinal) >= 0)) &&
                            parsedSequence >= minimumSequence)
                        {
                            sequence = parsedSequence;
                            return true;
                        }
                        sequence = Math.Max(sequence, parsedSequence);
                    }
                }
                catch (IOException)
                {
                    // Unity atomically replaces the observation file.
                }
                System.Threading.Thread.Sleep(10);
            }
            return false;
        }

        private static int ReadObservationSequence(string text)
        {
            /* Legacy malformed literal retained only inside this comment.
            const string property = "\sequence\";
            int propertyIndex = text.IndexOf(property, StringComparison.Ordinal);
            */
            const string property = "sequence";
            int propertyIndex = text.IndexOf(property, StringComparison.Ordinal);
            if (propertyIndex < 0)
            {
                return 0;
            }
            int colonIndex = text.IndexOf(':', propertyIndex + property.Length);
            if (colonIndex < 0)
            {
                return 0;
            }
            int index = colonIndex + 1;
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }
            int start = index;
            while (index < text.Length && char.IsDigit(text[index]))
            {
                index++;
            }
            int value;
            return index > start && int.TryParse(text.Substring(start, index - start), out value)
                ? value
                : 0;
        }

        public static Result SendLeftDrag(
            long mainWindow,
            int startX,
            int startY,
            int endX,
            int endY)
        {
            var result = new Result();
            result.RequestedStartX = startX;
            result.RequestedStartY = startY;
            IntPtr main = new IntPtr(mainWindow);
            ActivateUnityWindow(main);
            IntPtr foreground = GetForegroundWindow();
            result.ForegroundWindow = foreground.ToInt64();
            if (foreground != main)
            {
                result.Failure = "Unity main window is not foreground.";
                return result;
            }
            if (!SetCursorPos(startX, startY))
            {
                result.Failure = "SetCursorPos failed.";
                return result;
            }

            Point cursor;
            GetCursorPos(out cursor);
            result.CursorX = cursor.X;
            result.CursorY = cursor.Y;
            if (Math.Abs(cursor.X - startX) > 1 || Math.Abs(cursor.Y - startY) > 1)
            {
                result.Failure = "Cursor was moved by another owner before LMB drag.";
                return result;
            }

            IntPtr atPoint = WindowFromPoint(cursor);
            result.WindowAtPoint = atPoint.ToInt64();
            result.PointOwnedByUnity = atPoint == main || IsChild(main, atPoint);
            if (!result.PointOwnedByUnity)
            {
                result.Failure = "WindowFromPoint is not owned by the requested Unity window.";
                return result;
            }

            result.FocusedWindow = FocusTargetWindow(atPoint).ToInt64();
            if (result.FocusedWindow != atPoint.ToInt64())
            {
                result.Failure = "The Unity child window at the LMB drag point did not receive OS focus.";
                return result;
            }

            int inputSize = Marshal.SizeOf(typeof(Input));
            int settleAttempts;
            int releaseAttempts;
            string preparationFailure;
            if (!TryPreparePointerAfterFocus(
                    startX,
                    startY,
                    inputSize,
                    out cursor,
                    out settleAttempts,
                    out releaseAttempts,
                    out preparationFailure))
            {
                result.CursorSettleAttempts = settleAttempts;
                result.CursorReleaseAttempts = releaseAttempts;
                result.CursorX = cursor.X;
                result.CursorY = cursor.Y;
                result.Failure = preparationFailure;
                return result;
            }
            result.CursorSettleAttempts = settleAttempts;
            result.CursorReleaseAttempts = releaseAttempts;
            result.CursorX = cursor.X;
            result.CursorY = cursor.Y;

            Input input = new Input { Type = InputMouse };
            input.Union.Mouse = new MouseInput { Flags = MouseLeftDown };
            uint accepted = SendInput(1u, new[] { input }, inputSize);
            System.Threading.Thread.Sleep(120);

            int sentX = 0;
            int sentY = 0;
            int totalX = endX - startX;
            int totalY = endY - startY;
            for (int step = 1; step <= LeftDragMoveSteps; step++)
            {
                int cumulativeX = (int)Math.Round(totalX * (step / (double)LeftDragMoveSteps));
                int cumulativeY = (int)Math.Round(totalY * (step / (double)LeftDragMoveSteps));
                input.Union.Mouse = new MouseInput
                {
                    Dx = cumulativeX - sentX,
                    Dy = cumulativeY - sentY,
                    Flags = MouseMove,
                };
                accepted += SendInput(1u, new[] { input }, inputSize);
                sentX = cumulativeX;
                sentY = cumulativeY;
                System.Threading.Thread.Sleep(LeftDragMoveDelayMilliseconds);
            }

            input.Union.Mouse = new MouseInput { Flags = MouseLeftUp };
            accepted += SendInput(1u, new[] { input }, inputSize);
            result.SentInputCount = accepted;
            GetCursorPos(out cursor);
            result.CursorX = cursor.X;
            result.CursorY = cursor.Y;
            if (accepted != LeftDragExpectedInputCount)
            {
                result.Failure = "SendInput did not accept the complete LMB drag gesture.";
            }
            return result;
        }

        public static Result SendMiddleDrag(
            long mainWindow,
            int startX,
            int startY,
            int endX,
            int endY)
        {
            var result = new Result();
            result.RequestedStartX = startX;
            result.RequestedStartY = startY;
            IntPtr main = new IntPtr(mainWindow);
            ActivateUnityWindow(main);
            IntPtr foreground = GetForegroundWindow();
            result.ForegroundWindow = foreground.ToInt64();
            if (foreground != main)
            {
                result.Failure = "Unity main window is not foreground.";
                return result;
            }
            if (!SetCursorPos(startX, startY))
            {
                result.Failure = "SetCursorPos failed.";
                return result;
            }

            Point cursor;
            GetCursorPos(out cursor);
            result.CursorX = cursor.X;
            result.CursorY = cursor.Y;
            if (Math.Abs(cursor.X - startX) > 1 || Math.Abs(cursor.Y - startY) > 1)
            {
                result.Failure = "Cursor was moved by another owner before MMB drag.";
                return result;
            }

            IntPtr atPoint = WindowFromPoint(cursor);
            result.WindowAtPoint = atPoint.ToInt64();
            result.PointOwnedByUnity = atPoint == main || IsChild(main, atPoint);
            if (!result.PointOwnedByUnity)
            {
                result.Failure = "WindowFromPoint is not owned by the requested Unity window.";
                return result;
            }

            result.FocusedWindow = FocusTargetWindow(atPoint).ToInt64();
            if (result.FocusedWindow != atPoint.ToInt64())
            {
                result.Failure = "The Unity child window at the MMB drag point did not receive OS focus.";
                return result;
            }

            int inputSize = Marshal.SizeOf(typeof(Input));
            int settleAttempts;
            int releaseAttempts;
            string preparationFailure;
            if (!TryPreparePointerAfterFocus(
                    startX,
                    startY,
                    inputSize,
                    out cursor,
                    out settleAttempts,
                    out releaseAttempts,
                    out preparationFailure))
            {
                result.CursorSettleAttempts = settleAttempts;
                result.CursorReleaseAttempts = releaseAttempts;
                result.CursorX = cursor.X;
                result.CursorY = cursor.Y;
                result.Failure = preparationFailure;
                return result;
            }
            result.CursorSettleAttempts = settleAttempts;
            result.CursorReleaseAttempts = releaseAttempts;
            result.CursorX = cursor.X;
            result.CursorY = cursor.Y;

            Input input = new Input { Type = InputMouse };
            input.Union.Mouse = new MouseInput { Flags = MouseMiddleDown };
            uint accepted = SendInput(1u, new[] { input }, inputSize);
            System.Threading.Thread.Sleep(120);

            int totalX = endX - startX;
            int totalY = endY - startY;
            for (int step = 1; step <= LeftDragMoveSteps; step++)
            {
                int cumulativeX = (int)Math.Round(totalX * (step / (double)LeftDragMoveSteps));
                int cumulativeY = (int)Math.Round(totalY * (step / (double)LeftDragMoveSteps));
                input.Union.Mouse = new MouseInput
                {
                    Dx = NormalizeVirtualDesktopCoordinate(
                        startX + cumulativeX,
                        GetSystemMetrics(VirtualScreenX),
                        GetSystemMetrics(VirtualScreenWidth)),
                    Dy = NormalizeVirtualDesktopCoordinate(
                        startY + cumulativeY,
                        GetSystemMetrics(VirtualScreenY),
                        GetSystemMetrics(VirtualScreenHeight)),
                    Flags = MouseMove | MouseAbsolute | MouseVirtualDesk,
                };
                accepted += SendInput(1u, new[] { input }, inputSize);
                System.Threading.Thread.Sleep(LeftDragMoveDelayMilliseconds);
            }

            input.Union.Mouse = new MouseInput { Flags = MouseMiddleUp };
            accepted += SendInput(1u, new[] { input }, inputSize);
            result.SentInputCount = accepted;
            GetCursorPos(out cursor);
            result.CursorX = cursor.X;
            result.CursorY = cursor.Y;
            if (accepted != MiddleDragExpectedInputCount)
            {
                result.Failure = "SendInput did not accept the complete MMB drag gesture.";
            }
            return result;
        }

        private static bool TryPreparePointerAfterFocus(
            int targetX,
            int targetY,
            int inputSize,
            out Point cursor,
            out int attempts,
            out int releaseAttempts,
            out string failure)
        {
            cursor = default(Point);
            attempts = 0;
            releaseAttempts = 0;
            failure = null;

            // Unity can process an RMB Up one editor frame after the external process sent it.
            // A successful gesture can therefore leave the standard FPS clutch owning one more
            // cursor warp. Retry the same release once, with a fixed bound, before classifying the
            // run as infrastructure failure. Preflight releases are excluded from SentInputCount.
            for (int releaseAttempt = 1;
                 releaseAttempt <= CursorReleaseAttempts;
                 releaseAttempt++)
            {
                releaseAttempts = releaseAttempt;
                Input preflightRelease = new Input { Type = InputMouse };
                preflightRelease.Union.Mouse = new MouseInput { Flags = MouseRightUp };
                if (SendInput(1u, new[] { preflightRelease }, inputSize) != 1u)
                {
                    failure =
                        "Could not release a stale Unity RMB clutch before pointer input; " +
                        "releaseAttempts=" + releaseAttempts + ".";
                    return false;
                }
                System.Threading.Thread.Sleep(120);

                // Do not mix an OS cursor warp during focus with the measured gesture.
                // Require consecutive stable samples with a finite retry count.
                System.Threading.Thread.Sleep(80);
                int cycleAttempts;
                bool settled = TrySettleCursor(
                    targetX,
                    targetY,
                    out cursor,
                    out cycleAttempts);
                attempts += cycleAttempts;
                if (settled)
                {
                    return true;
                }
            }

            failure =
                "Cursor did not converge at the pointer start after focus; " +
                "releaseAttempts=" + releaseAttempts +
                ", settleAttempts=" + attempts +
                ", cursor=(" + cursor.X + "," + cursor.Y + ").";
            return false;
        }

        private static bool TrySettleCursor(
            int targetX,
            int targetY,
            out Point cursor,
            out int attempts)
        {
            cursor = default(Point);
            attempts = 0;
            int stableSamples = 0;
            bool needsSet = true;
            for (int attempt = 1; attempt <= CursorSettleAttempts; attempt++)
            {
                attempts = attempt;
                if (needsSet && !SetCursorPos(targetX, targetY))
                {
                    return false;
                }

                System.Threading.Thread.Sleep(CursorSettleDelayMilliseconds);
                if (!GetCursorPos(out cursor))
                {
                    stableSamples = 0;
                    needsSet = true;
                    continue;
                }

                bool atTarget =
                    Math.Abs(cursor.X - targetX) <= 1 &&
                    Math.Abs(cursor.Y - targetY) <= 1;
                if (!atTarget)
                {
                    stableSamples = 0;
                    needsSet = true;
                    continue;
                }

                stableSamples++;
                needsSet = false;
                if (stableSamples >= CursorSettleRequiredStableSamples)
                {
                    return true;
                }
            }
            return false;
        }

        private static int NormalizeVirtualDesktopCoordinate(
            int value, int origin, int extent)
        {
            if (extent <= 1)
            {
                return 0;
            }

            long relative = Math.Max(0L, Math.Min((long)extent - 1L, (long)value - origin));
            return (int)Math.Round(relative * 65535.0 / (extent - 1.0));
        }

        private static IntPtr FocusTargetWindow(IntPtr target)
        {
            uint ignored;
            uint targetThread = GetWindowThreadProcessId(target, out ignored);
            uint currentThread = GetCurrentThreadId();
            bool attached = targetThread != 0u && targetThread != currentThread &&
                AttachThreadInput(currentThread, targetThread, true);
            try
            {
                IntPtr focused = IntPtr.Zero;
                for (int attempt = 0; attempt < FocusTargetAttempts; attempt++)
                {
                    SetFocus(target);
                    System.Threading.Thread.Sleep(40);
                    focused = GetFocus();
                    if (focused == target)
                    {
                        break;
                    }
                }
                return focused;
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(currentThread, targetThread, false);
                }
            }
        }

        private static bool IsOwnedBySameProcess(IntPtr expectedWindow, IntPtr candidate)
        {
            if (expectedWindow == IntPtr.Zero || candidate == IntPtr.Zero)
            {
                return false;
            }

            uint expectedProcess;
            uint candidateProcess;
            GetWindowThreadProcessId(expectedWindow, out expectedProcess);
            GetWindowThreadProcessId(candidate, out candidateProcess);
            return expectedProcess != 0u && expectedProcess == candidateProcess;
        }

        private static void ActivateUnityWindow(IntPtr main)
        {
            // SW_RESTORE also unmaximizes a window and moves its client origin between
            // Down and Up. Restore only minimized windows to avoid accidental drags.
            if (IsIconic(main))
            {
                ShowWindow(main, ShowRestore);
            }
            SetForegroundWindow(main);
            System.Threading.Thread.Sleep(80);
            IntPtr foreground = GetForegroundWindow();
            if (foreground == main)
            {
                return;
            }

            uint ignored;
            uint foregroundThread = GetWindowThreadProcessId(foreground, out ignored);
            uint currentThread = GetCurrentThreadId();
            bool attached = foregroundThread != 0u &&
                foregroundThread != currentThread &&
                AttachThreadInput(currentThread, foregroundThread, true);
            try
            {
                BringWindowToTop(main);
                SetForegroundWindow(main);
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(currentThread, foregroundThread, false);
                }
            }
            System.Threading.Thread.Sleep(120);
        }
    }
}
'@
}

if ($CompileOnly) {
    [void][OmniGalaxyExternalInput.NativeInput]
    'External input embedded C# compilation: PASS'
    exit 0
}

function Write-ExternalInputResponse {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)]$Response
    )

    $directory = Split-Path -Parent $Path
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    $temporaryPath = "$Path.tmp"
    $Response | ConvertTo-Json -Depth 4 |
        Set-Content -LiteralPath $temporaryPath -Encoding UTF8
    Move-Item -LiteralPath $temporaryPath -Destination $Path -Force
}

function Invoke-ExternalInputRequest {
    param(
        [Parameter(Mandatory = $true)]$Request,
        [Parameter(Mandatory = $true)][string]$ProjectRoot
    )

    if ($Request.protocolVersion -ne 1 -or
        [string]$Request.requestId -notmatch '^[A-Fa-f0-9]{32}$') {
        throw 'External input request contract is invalid.'
    }

    $unity = Get-Process -Id ([int]$Request.processId)
    if (-not [string]::Equals(
            [System.IO.Path]::GetFileName($unity.Path),
            'Unity.exe',
            [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'External input target process is not Unity.exe.'
    }
    if ($unity.MainWindowHandle.ToInt64() -ne [long]$Request.mainWindowHandle) {
        throw 'Unity main window handle does not match the request.'
    }

    $processRecord = Get-CimInstance Win32_Process `
        -Filter "ProcessId=$($Request.processId)"
    $normalRoot = [System.IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\')
    $normalCommandLine = ([string]$processRecord.CommandLine).Replace('/', '\')
    if ($normalCommandLine.IndexOf(
            $normalRoot,
            [System.StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw 'Unity process does not own the requested project.'
    }

    if ([int]$Request.sceneViewRight -le [int]$Request.sceneViewLeft -or
        [int]$Request.sceneViewBottom -le [int]$Request.sceneViewTop -or
        [int]$Request.screenX -lt [int]$Request.sceneViewLeft -or
        [int]$Request.screenX -ge [int]$Request.sceneViewRight -or
        [int]$Request.screenY -lt [int]$Request.sceneViewTop -or
        [int]$Request.screenY -ge [int]$Request.sceneViewBottom) {
        throw 'Input target is outside the Scene View rectangle.'
    }

    $kind = [System.Enum]::Parse(
        [OmniGalaxyExternalInput.InputKind], [string]$Request.kind, $false)
    # RMB is captured at its validated start and uses relative motion beyond the viewport.
    if ((($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseLeftDrag) -or
         ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseMiddleDrag)) -and
        ([int]$Request.screenEndX -lt [int]$Request.sceneViewLeft -or
         [int]$Request.screenEndX -ge [int]$Request.sceneViewRight -or
         [int]$Request.screenEndY -lt [int]$Request.sceneViewTop -or
         [int]$Request.screenEndY -ge [int]$Request.sceneViewBottom)) {
        throw 'LMB drag end is outside the Scene View rectangle.'
    }

    $mouseDownObserved = $false
    $dragObservedCount = 0
    if ($kind -eq [OmniGalaxyExternalInput.InputKind]::CaptureSceneView) {
        $outputPath = [System.IO.Path]::GetFullPath([string]$Request.outputPath)
        $normalRootWithSeparator = $normalRoot + [System.IO.Path]::DirectorySeparatorChar
        if (-not $outputPath.StartsWith(
                $normalRootWithSeparator,
                [System.StringComparison]::OrdinalIgnoreCase) -or
            -not [string]::Equals(
                [System.IO.Path]::GetExtension($outputPath),
                '.png',
                [System.StringComparison]::OrdinalIgnoreCase)) {
            throw 'Scene View capture output must be a PNG inside the project root.'
        }

        $native = [OmniGalaxyExternalInput.NativeInput]::Send(
            [long]$Request.mainWindowHandle,
            [int]$Request.screenX,
            [int]$Request.screenY,
            [OmniGalaxyExternalInput.InputKind]::MouseMove,
            0,
            0)
        if ([string]::IsNullOrEmpty([string]$native.Failure) -and
            $native.PointOwnedByUnity -and
            $native.ForegroundWindow -eq [long]$Request.mainWindowHandle) {
            Add-Type -AssemblyName System.Drawing
            $width = [int]$Request.sceneViewRight - [int]$Request.sceneViewLeft
            $height = [int]$Request.sceneViewBottom - [int]$Request.sceneViewTop
            $directory = [System.IO.Path]::GetDirectoryName($outputPath)
            [System.IO.Directory]::CreateDirectory($directory) | Out-Null
            $temporaryPath = $outputPath + '.tmp.png'
            $bitmap = New-Object System.Drawing.Bitmap($width, $height)
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.CopyFromScreen(
                    [int]$Request.sceneViewLeft,
                    [int]$Request.sceneViewTop,
                    0,
                    0,
                    $bitmap.Size,
                    [System.Drawing.CopyPixelOperation]::SourceCopy)
                $bitmap.Save(
                    $temporaryPath,
                    [System.Drawing.Imaging.ImageFormat]::Png)
            } finally {
                $graphics.Dispose()
                $bitmap.Dispose()
            }
            Move-Item -LiteralPath $temporaryPath -Destination $outputPath -Force
        }
    } elseif (($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseRightDrag) -or
              ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseAltRightDragAcrossBoundary)) {
        $native = [OmniGalaxyExternalInput.NativeInput]::SendRightDrag(
            [long]$Request.mainWindowHandle,
            [int]$Request.screenX,
            [int]$Request.screenY,
            [int]$Request.screenEndX,
            [int]$Request.screenEndY,
            [int]$Request.sceneViewRight,
            ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseAltRightDragAcrossBoundary),
            [int]$Request.virtualKey,
            [bool]$Request.holdVirtualKeyDuringDrag,
            [bool]$Request.releaseMouseBeforeKey,
            [string]$inputRightDragObservedPath,
            [string]$Request.requestId)
        $mouseDownObserved = [bool]$native.MouseDownObserved
        $dragObservedCount = [int]$native.DragObservedCount
    } elseif ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseLeftDrag) {
        $native = [OmniGalaxyExternalInput.NativeInput]::SendLeftDrag(
            [long]$Request.mainWindowHandle,
            [int]$Request.screenX,
            [int]$Request.screenY,
            [int]$Request.screenEndX,
            [int]$Request.screenEndY)
    } elseif ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseMiddleDrag) {
        $native = [OmniGalaxyExternalInput.NativeInput]::SendMiddleDrag(
            [long]$Request.mainWindowHandle,
            [int]$Request.screenX,
            [int]$Request.screenY,
            [int]$Request.screenEndX,
            [int]$Request.screenEndY)
    } elseif ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseClick) {
        $down = [OmniGalaxyExternalInput.NativeInput]::Send(
            [long]$Request.mainWindowHandle,
            [int]$Request.screenX,
            [int]$Request.screenY,
            [OmniGalaxyExternalInput.InputKind]::MouseDown,
            0,
            0)
        $observationDeadline = [DateTime]::UtcNow.AddSeconds(
            $MouseDownObservationTimeoutSeconds)
        while ([DateTime]::UtcNow -lt $observationDeadline) {
            if (Test-Path -LiteralPath $inputMouseDownObservedPath -PathType Leaf) {
                try {
                    $observation = Get-Content -Raw -Encoding UTF8 `
                        -LiteralPath $inputMouseDownObservedPath | ConvertFrom-Json
                    if ([int]$observation.protocolVersion -eq 1 -and
                        [string]$observation.requestId -eq [string]$Request.requestId -and
                        [string]$observation.kind -eq 'MouseDown') {
                        $mouseDownObserved = $true
                        break
                    }
                } catch {
                    # Unity may still be atomically replacing the observation file.
                }
            }
            Start-Sleep -Milliseconds 10
        }

        $up = [OmniGalaxyExternalInput.NativeInput]::Send(
            [long]$Request.mainWindowHandle,
            [int]$Request.screenX,
            [int]$Request.screenY,
            [OmniGalaxyExternalInput.InputKind]::MouseUp,
            0,
            0)
        $native = $up
        $native.SentInputCount = [uint32]($down.SentInputCount + $up.SentInputCount)
        # The product handler is allowed to consume MouseDown before this late
        # diagnostic observer runs. SendInput acceptance plus the verified
        # Unity window ownership proves delivery; product acceptance is checked
        # separately by SelectionClickApplied and the resulting GPU evidence.
        # Keep mouseDownObserved in the response as diagnostic evidence, but do
        # not turn a correctly-consumed product event into an infrastructure
        # failure here.
        if (-not [string]::IsNullOrEmpty([string]$down.Failure)) {
            $native.Failure = [string]$down.Failure
        }
    } else {
        $native = [OmniGalaxyExternalInput.NativeInput]::Send(
            [long]$Request.mainWindowHandle,
            [int]$Request.screenX,
            [int]$Request.screenY,
            $kind,
            [int]$Request.virtualKey,
            [int]$Request.wheelDelta)
    }

    $expectedInputCount = if ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseClick) {
        2
    } elseif ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseDoubleClick) {
        4
    } elseif ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseRightDrag) {
        if ([int]$Request.virtualKey -eq 0) {
            [OmniGalaxyExternalInput.NativeInput]::RightDragExpectedInputCount
        } else {
            [OmniGalaxyExternalInput.NativeInput]::RightDragWithPreDragKeyExpectedInputCount
        }
    } elseif ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseAltRightDragAcrossBoundary) {
        [OmniGalaxyExternalInput.NativeInput]::AltRightBoundaryDragExpectedInputCount
    } elseif ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseLeftDrag) {
        [OmniGalaxyExternalInput.NativeInput]::LeftDragExpectedInputCount
    } elseif ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseMiddleDrag) {
        [OmniGalaxyExternalInput.NativeInput]::MiddleDragExpectedInputCount
    } else {
        1
    }
    return [ordered]@{
        protocolVersion = 1
        requestId = [string]$Request.requestId
        succeeded = [bool]($native.SentInputCount -eq $expectedInputCount -and
            $native.PointOwnedByUnity -and
            ($native.ForegroundWindow -eq [long]$Request.mainWindowHandle -or
             ($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseRightDrag -and
              $native.ForegroundOwnedByUnity) -or
             (($kind -eq [OmniGalaxyExternalInput.InputKind]::MouseClick -or
               $kind -eq [OmniGalaxyExternalInput.InputKind]::MouseDoubleClick) -and
              $native.ForegroundWindow -eq 0)) -and
            [string]::IsNullOrEmpty([string]$native.Failure))
        failure = [string]$native.Failure
        requestedMainWindowHandle = [long]$Request.mainWindowHandle
        foregroundWindowHandle = [long]$native.ForegroundWindow
        foregroundOwnedByUnityAtStart = [bool]$native.ForegroundOwnedByUnity
        windowAtPointHandle = [long]$native.WindowAtPoint
        focusedWindowHandle = [long]$native.FocusedWindow
        pointOwnedByUnity = [bool]$native.PointOwnedByUnity
        requestedStartX = [int]$native.RequestedStartX
        requestedStartY = [int]$native.RequestedStartY
        cursorX = [int]$native.CursorX
        cursorY = [int]$native.CursorY
        cursorSettleAttempts = [int]$native.CursorSettleAttempts
        cursorReleaseAttempts = [int]$native.CursorReleaseAttempts
        sentInputCount = [uint32]$native.SentInputCount
        mouseDownObserved = [bool]$mouseDownObserved
        dragObservedCount = [int]$dragObservedCount
    }
}

$projectRoot = Split-Path -Parent $PSScriptRoot
$automationDirectory = Join-Path $projectRoot 'Temp\OmniOpenEditorAutomation'
$requestPath = Join-Path $automationDirectory 'request.txt'
$responsePath = Join-Path $automationDirectory 'response.txt'
$inputDirectory = Join-Path $projectRoot 'Temp\OmniGalaxyExternalInput'
$inputRequestPath = Join-Path $inputDirectory 'request.json'
$inputResponsePath = Join-Path $inputDirectory 'response.json'
$inputMouseDownObservedPath = Join-Path $inputDirectory 'mouse-down-observed.json'
$inputRightDragObservedPath = Join-Path $inputDirectory 'right-drag-observed.json'
$inputRunnerStatusPath = Join-Path $inputDirectory 'runner-status.json'
$requestId = [Guid]::NewGuid().ToString('N')
$lastInputRequestId = ''

New-Item -ItemType Directory -Force -Path $automationDirectory | Out-Null
New-Item -ItemType Directory -Force -Path $inputDirectory | Out-Null
$runnerStatus = [ordered]@{
    protocolVersion = 1
    launchSucceeded = $true
    processId = $PID
    command = $Command
    requestId = $requestId
    startedUtc = [DateTime]::UtcNow.ToString('o')
}
[System.IO.File]::WriteAllText(
    $inputRunnerStatusPath,
    ($runnerStatus | ConvertTo-Json -Depth 4),
    [System.Text.UTF8Encoding]::new($false))
if (Test-Path -LiteralPath $responsePath) {
    Remove-Item -LiteralPath $responsePath -Force
}
if (Test-Path -LiteralPath $inputRequestPath) {
    Remove-Item -LiteralPath $inputRequestPath -Force
}
if (Test-Path -LiteralPath $inputResponsePath) {
    Remove-Item -LiteralPath $inputResponsePath -Force
}
if (Test-Path -LiteralPath $inputMouseDownObservedPath) {
    Remove-Item -LiteralPath $inputMouseDownObservedPath -Force
}
if (Test-Path -LiteralPath $inputRightDragObservedPath) {
    Remove-Item -LiteralPath $inputRightDragObservedPath -Force
}

Set-Content -LiteralPath $requestPath -Value "$requestId|$Command" -Encoding UTF8
$deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
while ([DateTime]::UtcNow -lt $deadline) {
    if (Test-Path -LiteralPath $inputRequestPath -PathType Leaf) {
        $inputRequest = $null
        try {
            $inputRequest = Get-Content -Raw -Encoding UTF8 `
                -LiteralPath $inputRequestPath | ConvertFrom-Json
            if ([string]$inputRequest.requestId -ne $lastInputRequestId) {
                $inputResponse = Invoke-ExternalInputRequest `
                    -Request $inputRequest `
                    -ProjectRoot $projectRoot
                Write-ExternalInputResponse `
                    -Path $inputResponsePath `
                    -Response $inputResponse
                $lastInputRequestId = [string]$inputRequest.requestId
            }
        } catch {
            $failedId = if ($null -ne $inputRequest) {
                [string]$inputRequest.requestId
            } else {
                ''
            }
            $failureResponse = [ordered]@{
                protocolVersion = 1
                requestId = $failedId
                succeeded = $false
                failure = $_.Exception.Message
                requestedMainWindowHandle = 0
                foregroundWindowHandle = 0
                windowAtPointHandle = 0
                focusedWindowHandle = 0
                pointOwnedByUnity = $false
                requestedStartX = 0
                requestedStartY = 0
                cursorX = 0
                cursorY = 0
                cursorSettleAttempts = 0
                cursorReleaseAttempts = 0
                sentInputCount = 0
                mouseDownObserved = $false
            }
            Write-ExternalInputResponse `
                -Path $inputResponsePath `
                -Response $failureResponse
            $lastInputRequestId = $failedId
        }
    }

    if (Test-Path -LiteralPath $responsePath -PathType Leaf) {
        $response = Get-Content -Raw -Encoding UTF8 -LiteralPath $responsePath
        if ($response.StartsWith("$requestId|")) {
            $lineBreak = $response.IndexOf("`n")
            $status = if ($lineBreak -ge 0) {
                $response.Substring(0, $lineBreak)
            } else {
                $response
            }
            $body = if ($lineBreak -ge 0) {
                $response.Substring($lineBreak + 1)
            } else {
                ''
            }
            $succeeded = $status -eq "$requestId|OK"
            if ($PassThru) {
                [pscustomobject]@{
                    RequestId = $requestId
                    Succeeded = $succeeded
                    Body = $body
                }
                return
            }
            $response
            if ($succeeded) { exit 0 }
            exit 1
        }
    }

    Start-Sleep -Milliseconds 50
}

throw "Unity Editor external-input automation timed out: $Command"

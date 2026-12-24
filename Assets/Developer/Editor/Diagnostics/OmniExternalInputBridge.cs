#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Omni.Editor.SceneViewNavigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Diagnostics
{
    /// <summary>Unityプロセス外の入力送信プロセスへ要求する入力種別です。</summary>
    internal enum OmniExternalInputKind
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
        MouseDoubleClick,
    }

    /// <summary>
    /// Galaxyと段階Sceneの実入力検証で、外部Windowsプロセスへ渡す単発入力要求です。
    /// </summary>
    [Serializable]
    internal sealed class OmniExternalInputRequest
    {
        public int protocolVersion;
        public string requestId;
        public int processId;
        public long mainWindowHandle;
        public int sceneViewLeft;
        public int sceneViewTop;
        public int sceneViewRight;
        public int sceneViewBottom;
        public int screenX;
        public int screenY;
        public int screenEndX;
        public int screenEndY;
        public string kind;
        public int virtualKey;
        public bool holdVirtualKeyDuringDrag;
        public bool releaseMouseBeforeKey;
        public int wheelDelta;
        public string outputPath;
    }

    /// <summary>外部入力送信プロセスがUnityへ返す実行証拠です。</summary>
    [Serializable]
    internal sealed class OmniExternalInputResponse
    {
        public int protocolVersion;
        public string requestId;
        public bool succeeded;
        public string failure;
        public long requestedMainWindowHandle;
        public long foregroundWindowHandle;
        public bool foregroundOwnedByUnityAtStart;
        public long windowAtPointHandle;
        public long focusedWindowHandle;
        public bool pointOwnedByUnity;
        public int requestedStartX;
        public int requestedStartY;
        public int cursorX;
        public int cursorY;
        public int cursorSettleAttempts;
        public int cursorReleaseAttempts;
        public uint sentInputCount;
        public bool mouseDownObserved;
        public int dragObservedCount;
    }

    /// <summary>外部入力の 1 要求が完了した時点で分かった、Unity の前面についての記録です。</summary>
    internal readonly struct OmniExternalInputCompletionRecord
    {
        internal OmniExternalInputCompletionRecord(
            bool succeeded,
            bool lostForeground,
            bool ownedForeground,
            bool foregroundRefused,
            string detail)
        {
            Succeeded = succeeded;
            LostForeground = lostForeground;
            OwnedForeground = ownedForeground;
            ForegroundRefused = foregroundRefused;
            Detail = detail ?? string.Empty;
        }

        /// <summary>要求の成否です（要求の間の前面の喪失で失敗へ倒した後の値）。</summary>
        internal bool Succeeded { get; }

        /// <summary>要求の間に、Unity がアプリのフォーカスを失った場合は true です（成否によりません）。</summary>
        internal bool LostForeground { get; }

        /// <summary>
        /// 要求が成功し、外部ランナーの応答で前面のウィンドウが要求した Unity のウィンドウ（または Unity の
        /// プロセス）だった場合は true です。前面の観測窓の開始点に使います。
        /// </summary>
        internal bool OwnedForeground { get; }

        /// <summary>
        /// 外部ランナーが Unity を前面にできずに要求が失敗し、完了の時点でも Unity がアクティブでなかった場合は
        /// true です。他のアプリが前面を持っていたことを表し、製品の失敗の証拠になりません。
        /// </summary>
        internal bool ForegroundRefused { get; }

        /// <summary>人が読む補足です。</summary>
        internal string Detail { get; }
    }

    [Serializable]
    internal sealed class OmniExternalInputObservation
    {
        public int protocolVersion;
        public string requestId;
        public string kind;
        public int sequence;
        public bool gestureActive;
        public int hotControl;
    }

    /// <summary>
    /// 生きているScene Viewの物理座標を確定し、外部PowerShellプロセスとのJSON
    /// ハンドシェイクで実Windows入力を一件ずつ送ります。
    /// </summary>
    /// <remarks>
    /// <para>
    /// Unity内の<see cref="EditorWindow.SendEvent"/>やP/Invokeを合格証拠には使いません。
    /// 入力送信は<c>Tools/Invoke-OmniOpenEditorCommand.ps1</c>が別プロセスで行います。
    /// </para>
    /// <para>
    /// Galaxy、S02、S05のEditor専用検証でだけ使用し、Runtime公開APIや毎フレーム経路には
    /// 参加しません。
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniExternalInputBridge
    {
        internal const int ProtocolVersion = 1;

        /// <summary>
        /// Unityのアプリフォーカス喪失（<see cref="EditorApplication.focusChanged"/>がfalse）の累計です。
        /// 実入力の検証中に他のアプリ（他セッションのEditor／Playerなど）が前面を奪うと、Omniは設計どおり
        /// RMB／MMBの操作を中断し診断情報を消すので、その実行は検証として無効です。テストは前後の差で
        /// 「この間にフォーカスを失ったか」を判定します。
        /// </summary>
        internal static int ForegroundLossCount { get; private set; }

        /// <summary>直近のフォーカス喪失の時点で前面にあったウィンドウ（奪った相手）の記述です。</summary>
        internal static string LastForegroundLossDescription { get; private set; } = "none";

        private static int s_ForegroundLossAtBegin;

        static OmniExternalInputBridge()
        {
            EditorApplication.focusChanged -= OnApplicationFocusChanged;
            EditorApplication.focusChanged += OnApplicationFocusChanged;
        }

        private static void OnApplicationFocusChanged(bool focused)
        {
            if (focused)
            {
                return;
            }

            ForegroundLossCount++;
            LastForegroundLossDescription = DescribeForegroundWindow();
        }

        /// <summary>前面のウィンドウのプロセス名・クラス・タイトルを返します（Windows以外や失敗時は理由を返します）。</summary>
        private static string DescribeForegroundWindow()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor)
            {
                return "unsupported-platform";
            }

            try
            {
                IntPtr window = GetForegroundWindow();
                if (window == IntPtr.Zero)
                {
                    return "<no foreground window>";
                }

                GetWindowThreadProcessId(window, out uint processId);
                string processName = "?";
                try
                {
                    processName = System.Diagnostics.Process.GetProcessById((int)processId).ProcessName;
                }
                catch (Exception)
                {
                    // 既に終了した場合などは"?"のままにします。
                }

                var className = new StringBuilder(80);
                var title = new StringBuilder(160);
                GetClassName(window, className, className.Capacity);
                GetWindowText(window, title, title.Capacity);
                return $"process={processName}(pid={processId}), class='{className}', title='{title}'";
            }
            catch (Exception exception)
            {
                return "describe-failed: " + exception.Message;
            }
        }
        private const string UnityContainerWindowClass = "UnityContainerWndClass";
        private const uint OwnerWindowCommand = 4u;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeWindowRect
        {
            internal int Left;
            internal int Top;
            internal int Right;
            internal int Bottom;
        }

        private delegate bool NativeEnumWindowsProc(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(NativeEnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder className, int capacity);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeWindowRect rect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
        private const double ResponseTimeoutSeconds = 10.0;
        private static readonly string DirectoryPath = Path.GetFullPath(
            Path.Combine(Application.dataPath, "..", "Temp", "OmniGalaxyExternalInput"));
        private static readonly string RequestPath = Path.Combine(DirectoryPath, "request.json");
        private static readonly string ResponsePath = Path.Combine(DirectoryPath, "response.json");
        private static readonly string MouseDownObservedPath = Path.Combine(
            DirectoryPath, "mouse-down-observed.json");
        private static readonly string RightDragObservedPath = Path.Combine(
            DirectoryPath, "right-drag-observed.json");
        private static readonly string RunnerStatusPath = Path.Combine(
            DirectoryPath, "runner-status.json");

        private static SceneView s_SceneView;
        private static VisualElement s_InputPanelRoot;
        private static Vector2 s_GuiPosition;
        private static Vector2 s_GuiEndPosition;
        private static OmniExternalInputKind s_Kind;
        private static int s_VirtualKey;
        private static bool s_HoldVirtualKeyDuringDrag;
        private static bool s_ReleaseMouseBeforeKey;
        private static int s_WheelDelta;
        private static string s_OutputPath;
        private static string s_RequestId;
        private static double s_Deadline;
        private static Action<bool, string> s_Completion;
        private static bool s_WaitingForScreenRect;
        private static int s_ScreenRectAttemptCount;
        private static int s_PublishAttemptCount;
        private static int s_RightDragObservationSequence;
        private static bool s_MouseUpObserved;
        private static int s_MiddleDownCount;
        private static int s_MiddleDragCount;
        private static string s_LastRightDragObservationKind;
        private static string s_LastPublishedRequestJson;
        private static bool s_RequestPublished;
        private static Vector2Int s_LastPublishedCapturePixel;
        private static bool s_HasLastPublishedCapturePixel;
        private static RectInt s_LastPublishedCaptureScreenRect;
        private static bool s_UseAbsoluteScreenPosition;
        private static Rect s_AbsoluteAllowedScreenRect;
        private static Vector2 s_AbsoluteScreenPosition;
        private const int MaximumScreenRectAttempts = 8;
        private const int MaximumPublishAttempts = 30;
        private const float ScreenRectTolerance = 16.0f;

        internal static bool IsPending => s_Completion != null;
        internal static string EvidenceDirectory { get; set; }
        internal static OmniExternalInputResponse LastResponse { get; private set; }
        internal static int LastObservedDragCount { get; private set; }
        internal static bool LastMouseUpObserved { get; private set; }

        /// <summary>
        /// 要求が完了するたびに、完了 callback より前に呼ばれます。前面の観測窓
        /// （<see cref="OmniExternalInputObservationWindow"/>）が購読するので、観測者ごとの callback に
        /// 記録の呼び出しを書かなくても、窓の間に完了した全要求が数えられます。
        /// </summary>
        internal static event Action<OmniExternalInputCompletionRecord> CompletionRecorded;

        /// <summary>
        /// 応答と Unity の状態から完了の記録を作ります。前面の拒否は、外部ランナーの成否の判定と同じ規則
        /// （メインウィンドウが前面、RMB では Unity のプロセスが前面、クリックでは前面のウィンドウ無しも可）で
        /// Unity が前面に無く、かつ完了の時点で Unity がアクティブでない場合だけです。前面が Unity 自身の別の
        /// ウィンドウ（モーダルなど）だった失敗は、製品の失敗の可能性があるので拒否に含めません。
        /// </summary>
        internal static OmniExternalInputCompletionRecord CreateCompletionRecord(
            bool succeeded,
            bool lostForeground,
            OmniExternalInputResponse response,
            OmniExternalInputKind kind,
            bool applicationActive,
            string lossDescription)
        {
            bool runnerSawUnityForeground = response != null &&
                (response.foregroundOwnedByUnityAtStart ||
                 (response.foregroundWindowHandle != 0 &&
                  response.foregroundWindowHandle == response.requestedMainWindowHandle));
            bool ownedForeground = succeeded && runnerSawUnityForeground;
            bool clickWithoutForegroundWindow =
                (kind == OmniExternalInputKind.MouseClick ||
                 kind == OmniExternalInputKind.MouseDoubleClick) &&
                response != null && response.foregroundWindowHandle == 0;
            bool foregroundRefused = !succeeded && response != null &&
                response.requestedMainWindowHandle != 0 &&
                !runnerSawUnityForeground && !clickWithoutForegroundWindow &&
                !applicationActive;

            var detail = new StringBuilder();
            if (lostForeground)
            {
                detail.Append("request-foreground-lost (taken by ")
                    .Append(lossDescription ?? "unknown").Append(')');
            }
            if (foregroundRefused)
            {
                if (detail.Length > 0)
                {
                    detail.Append("; ");
                }
                detail.Append("foreground-refused (kind=").Append(kind)
                    .Append(", main=").Append(response.requestedMainWindowHandle)
                    .Append(", foreground=").Append(response.foregroundWindowHandle)
                    .Append(", failure=").Append(response.failure ?? string.Empty).Append(')');
            }

            return new OmniExternalInputCompletionRecord(
                succeeded, lostForeground, ownedForeground, foregroundRefused, detail.ToString());
        }

        /// <summary>
        /// 完了callbackを呼ぶ前に保留状態を解放する契約を、Scene ViewやJSON I/Oなしで
        /// 回帰検証します。callback例外は呼び出し元へ伝播し、保留状態へ戻しません。
        /// </summary>
        internal static void CompleteForTesting(Action<bool, string> completion)
        {
            if (completion == null)
            {
                throw new ArgumentNullException(nameof(completion));
            }
            if (IsPending)
            {
                throw new InvalidOperationException(
                    "Cannot start a completion contract test while input is pending.");
            }

            s_Completion = completion;
            Complete(true, "test completion");
        }

        /// <summary>
        /// 外部ランナーの応答を受けた完了を、Scene View や JSON I/O なしで再現します。完了の記録
        /// （<see cref="CompletionRecorded"/>）が完了 callback より前に発行される契約を回帰検証します。
        /// </summary>
        internal static void CompleteForTesting(
            Action<bool, string> completion,
            OmniExternalInputResponse response,
            OmniExternalInputKind kind)
        {
            if (completion == null)
            {
                throw new ArgumentNullException(nameof(completion));
            }
            if (response == null)
            {
                throw new ArgumentNullException(nameof(response));
            }
            if (IsPending)
            {
                throw new InvalidOperationException(
                    "Cannot start a completion contract test while input is pending.");
            }

            s_Completion = completion;
            s_Kind = kind;
            s_ForegroundLossAtBegin = ForegroundLossCount;
            LastResponse = response;
            Complete(response.succeeded, "test completion");
        }

        /// <summary>
        /// Scene View上のGUI座標へ、外部プロセスから単発入力を送ります。
        /// </summary>
        /// <param name="sceneView">入力対象の生きているScene View。</param>
        /// <param name="guiPosition">Scene View左上を原点とするGUI座標。</param>
        /// <param name="kind">送信するマウスまたはキー入力種別。</param>
        /// <param name="virtualKey">KeyDown/KeyUpで渡すWindows Virtual-Key。その他は0。</param>
        /// <param name="wheelDelta">MouseWheelで渡すWindows wheel delta。その他は0。</param>
        /// <param name="completion">外部入力証拠を受け取ったとき一度だけ呼ばれる完了処理。</param>
        internal static void Request(
            SceneView sceneView,
            Vector2 guiPosition,
            OmniExternalInputKind kind,
            int virtualKey,
            int wheelDelta,
            Action<bool, string> completion)
        {
            RequestCore(
                sceneView,
                guiPosition,
                guiPosition,
                kind,
                virtualKey,
                wheelDelta,
                null,
                completion);
        }

        /// <summary>
        /// HierarchyなどScene View外のEditorウィンドウ上へ、外部Windowsプロセスから
        /// 左ボタンの物理ダブルクリックを一要求で送ります。
        /// </summary>
        internal static void RequestEditorWindowDoubleClick(
            SceneView synchronizationSceneView,
            Rect allowedScreenRect,
            Vector2 screenPosition,
            Action<bool, string> completion)
        {
            if (IsPending)
            {
                throw new InvalidOperationException(
                    "An external input request is already pending.");
            }
            if (!IsFinite(allowedScreenRect) || allowedScreenRect.width <= 0.0f ||
                allowedScreenRect.height <= 0.0f ||
                !allowedScreenRect.Contains(screenPosition))
            {
                throw new ArgumentOutOfRangeException(nameof(screenPosition));
            }

            s_UseAbsoluteScreenPosition = true;
            s_AbsoluteAllowedScreenRect = allowedScreenRect;
            s_AbsoluteScreenPosition = screenPosition;
            try
            {
                RequestCore(
                    synchronizationSceneView,
                    Vector2.zero,
                    Vector2.zero,
                    OmniExternalInputKind.MouseDoubleClick,
                    0,
                    0,
                    null,
                    completion,
                    focusSceneViewBeforeSending: false);
            }
            catch
            {
                s_UseAbsoluteScreenPosition = false;
                s_AbsoluteAllowedScreenRect = default;
                s_AbsoluteScreenPosition = default;
                throw;
            }
        }

        /// <summary>
        /// 外部Windowsプロセスで、前面にあるScene Viewカメラ領域の最終合成画像をPNGへ保存します。
        /// Camera単体RenderRequestには含まれないEditor境界面・線の実提示証拠専用です。
        /// </summary>
        internal static void RequestSceneViewCapture(
            SceneView sceneView,
            string outputPath,
            Action<bool, string> completion)
        {
            string fullPath = string.IsNullOrWhiteSpace(outputPath)
                ? string.Empty
                : Path.GetFullPath(outputPath);
            RequestCore(
                sceneView,
                new Vector2(
                    sceneView?.camera?.pixelWidth * 0.5f ?? 0.0f,
                    sceneView?.camera?.pixelHeight * 0.5f ?? 0.0f),
                Vector2.zero,
                OmniExternalInputKind.CaptureSceneView,
                0,
                0,
                fullPath,
                completion);
        }

        /// <summary>
        /// Scene View上の始点から終点へ、外部Windowsプロセスで実RMBドラッグを送ります。
        /// MouseDown／Drag／MouseUpを一つのOS入力列として送り、製品側APIは直接呼びません。
        /// </summary>
        internal static void RequestRightDrag(
            SceneView sceneView,
            Vector2 startGuiPosition,
            Vector2 endGuiPosition,
            Action<bool, string> completion,
            bool focusSceneViewBeforeSending = true)
        {
            RequestCore(
                sceneView,
                startGuiPosition,
                endGuiPosition,
                OmniExternalInputKind.MouseRightDrag,
                0,
                0,
                null,
                completion,
                focusSceneViewBeforeSending);
        }

        /// <summary>
        /// RMBを保持したまま指定キーを先に押して離し、その後の実ドラッグが並進を戻さないか検証します。
        /// </summary>
        internal static void RequestRightDragAfterKeyPress(
            SceneView sceneView,
            Vector2 startGuiPosition,
            Vector2 endGuiPosition,
            int preDragVirtualKey,
            Action<bool, string> completion,
            bool focusSceneViewBeforeSending = true)
        {
            RequestCore(
                sceneView,
                startGuiPosition,
                endGuiPosition,
                OmniExternalInputKind.MouseRightDrag,
                preDragVirtualKey,
                0,
                null,
                completion,
                focusSceneViewBeforeSending);
        }

        /// <summary>
        /// Scene ViewでRMBと指定キーを同時に保持し、指定順序で解放する実Windows入力を送ります。
        /// Unity標準Fly Modeのクラッチ終了順を検証するEditorテスト専用です。
        /// </summary>
        internal static void RequestRightDragWithHeldKey(
            SceneView sceneView,
            Vector2 startGuiPosition,
            Vector2 endGuiPosition,
            int virtualKey,
            bool releaseMouseBeforeKey,
            Action<bool, string> completion,
            bool focusSceneViewBeforeSending = true)
        {
            RequestCore(
                sceneView,
                startGuiPosition,
                endGuiPosition,
                OmniExternalInputKind.MouseRightDrag,
                virtualKey,
                0,
                null,
                completion,
                focusSceneViewBeforeSending,
                true,
                releaseMouseBeforeKey);
        }

        /// <summary>
        /// Scene View内でAlt+RMBを開始し、境界外・さらに外側・Scene View内への復帰を
        /// 一つの実Windows入力列として送ります。
        /// </summary>
        internal static void RequestAltRightDragAcrossBoundary(
            SceneView sceneView,
            Vector2 startGuiPosition,
            Vector2 returnGuiPosition,
            Action<bool, string> completion,
            bool focusSceneViewBeforeSending = true)
        {
            const int VirtualKeyMenu = 0x12;
            RequestCore(
                sceneView,
                startGuiPosition,
                returnGuiPosition,
                OmniExternalInputKind.MouseAltRightDragAcrossBoundary,
                VirtualKeyMenu,
                0,
                null,
                completion,
                focusSceneViewBeforeSending,
                true,
                true);
        }
        /// <summary>
        /// Scene View上の始点から終点へ、外部Windowsプロセスで実LMBドラッグを送ります。
        /// Move/Rotate/Scaleギズモの検証では製品APIを直接呼ばず、この物理入力列だけを使います。
        /// </summary>
        internal static void RequestLeftDrag(
            SceneView sceneView,
            Vector2 startGuiPosition,
            Vector2 endGuiPosition,
            Action<bool, string> completion)
        {
            RequestCore(
                sceneView,
                startGuiPosition,
                endGuiPosition,
                OmniExternalInputKind.MouseLeftDrag,
                0,
                0,
                null,
                completion);
        }

        /// <summary>
        /// Scene View上の始点から終点へ、外部Windowsプロセスで実MMBドラッグを送ります。
        /// </summary>
        internal static void RequestMiddleDrag(
            SceneView sceneView,
            Vector2 startGuiPosition,
            Vector2 endGuiPosition,
            Action<bool, string> completion)
        {
            RequestCore(
                sceneView,
                startGuiPosition,
                endGuiPosition,
                OmniExternalInputKind.MouseMiddleDrag,
                0,
                0,
                null,
                completion);
        }

        private static void RequestCore(
            SceneView sceneView,
            Vector2 guiPosition,
            Vector2 guiEndPosition,
            OmniExternalInputKind kind,
            int virtualKey,
            int wheelDelta,
            string outputPath,
            Action<bool, string> completion,
            bool focusSceneViewBeforeSending = true,
            bool holdVirtualKeyDuringDrag = false,
            bool releaseMouseBeforeKey = false)
        {
            if (IsPending)
            {
                throw new InvalidOperationException("An external input request is already pending.");
            }
            if (sceneView == null || sceneView.camera == null)
            {
                throw new ArgumentNullException(nameof(sceneView));
            }
            if (completion == null)
            {
                throw new ArgumentNullException(nameof(completion));
            }

            s_SceneView = sceneView;
            s_InputPanelRoot = sceneView.rootVisualElement.panel?.visualTree;
            s_GuiPosition = guiPosition;
            s_GuiEndPosition = guiEndPosition;
            s_Kind = kind;
            s_VirtualKey = virtualKey;
            s_HoldVirtualKeyDuringDrag = holdVirtualKeyDuringDrag;
            s_ReleaseMouseBeforeKey = releaseMouseBeforeKey;
            s_WheelDelta = wheelDelta;
            s_OutputPath = outputPath;
            s_RequestId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            s_Completion = completion;
            s_WaitingForScreenRect = true;
            s_ScreenRectAttemptCount = 0;
            s_PublishAttemptCount = 0;
            s_LastPublishedCapturePixel = default;
            s_HasLastPublishedCapturePixel = false;
            s_LastPublishedCaptureScreenRect = default;
            s_LastRightDragObservationKind = "unobserved";
            s_MouseUpObserved = false;
            LastResponse = null;
            LastObservedDragCount = 0;
            LastMouseUpObserved = false;
            s_LastPublishedRequestJson = string.Empty;
            s_RequestPublished = false;
            s_ForegroundLossAtBegin = ForegroundLossCount;

            Directory.CreateDirectory(DirectoryPath);
            _ = TryDeleteIfExists(RequestPath);
            _ = TryDeleteIfExists(ResponsePath);
            _ = TryDeleteIfExists(MouseDownObservedPath);
            _ = TryDeleteIfExists(RightDragObservedPath);
            SceneView.beforeSceneGui -= ObserveMouseDown;
            SceneView.beforeSceneGui -= ObserveRightDrag;
            OmniSceneNavigationGestureRouter.GestureInputObserved -= ObserveMiddleDrag;
            OmniSceneNavigationGestureRouter.GestureInputObserved -=
                ObserveNavigationGestureInput;
            sceneView.rootVisualElement.UnregisterCallback<PointerDownEvent>(
                ObservePointerDown, TrickleDown.TrickleDown);
            sceneView.rootVisualElement.UnregisterCallback<IMGUIEvent>(
                ObserveImguiEvent, TrickleDown.TrickleDown);
            s_InputPanelRoot?.UnregisterCallback<PointerDownEvent>(
                ObservePointerDown, TrickleDown.TrickleDown);
            s_InputPanelRoot?.UnregisterCallback<IMGUIEvent>(
                ObserveImguiEvent, TrickleDown.TrickleDown);
            if (kind == OmniExternalInputKind.MouseClick)
            {
                SceneView.beforeSceneGui += ObserveMouseDown;
                sceneView.rootVisualElement.RegisterCallback<PointerDownEvent>(
                    ObservePointerDown, TrickleDown.TrickleDown);
                sceneView.rootVisualElement.RegisterCallback<IMGUIEvent>(
                    ObserveImguiEvent, TrickleDown.TrickleDown);
                s_InputPanelRoot?.RegisterCallback<PointerDownEvent>(
                    ObservePointerDown, TrickleDown.TrickleDown);
                s_InputPanelRoot?.RegisterCallback<IMGUIEvent>(
                    ObserveImguiEvent, TrickleDown.TrickleDown);
            }
            else if (kind == OmniExternalInputKind.MouseRightDrag)
            {
                s_RightDragObservationSequence = 0;
                SceneView.beforeSceneGui += ObserveRightDrag;
            }
            else if (kind == OmniExternalInputKind.MouseMiddleDrag)
            {
                ResetMiddleDragObservation();
                OmniSceneNavigationGestureRouter.GestureInputObserved += ObserveMiddleDrag;
            }
            else if (kind == OmniExternalInputKind.MouseAltRightDragAcrossBoundary)
            {
                s_RightDragObservationSequence = 0;
                OmniSceneNavigationGestureRouter.GestureInputObserved +=
                    ObserveNavigationGestureInput;
            }
            SceneView.duringSceneGui -= CaptureAndPublishRequest;
            SceneView.duringSceneGui += CaptureAndPublishRequest;
            if (focusSceneViewBeforeSending)
            {
                sceneView.Focus();
            }
            sceneView.Repaint();
        }

        /// <summary>保留要求を失敗として終了し、Scene GUI購読と一時要求を解放します。</summary>
        internal static void Cancel(string reason)
        {
            if (!IsPending)
            {
                return;
            }

            Complete(false, string.IsNullOrWhiteSpace(reason) ? "External input cancelled." : reason);
        }

        /// <summary>
        /// 所有側の検証が既に失敗処理へ入ったとき、完了callbackを再入させずに
        /// 保留中の外部入力だけを解放します。
        /// </summary>
        internal static void CancelWithoutCallback()
        {
            if (!IsPending)
            {
                return;
            }

            // Keep the pending request/runner response even when its owner is aborting or reloading.
            // The callback is deliberately detached before Complete archives and releases the request.
            s_Completion = null;
            Complete(false, "External input cancelled by its owner; completion callback suppressed.");
        }

        internal static bool ValidateRequestForTesting(
            OmniExternalInputRequest request, out string reason)
        {
            reason = null;
            if (request == null)
            {
                reason = "request is null";
                return false;
            }
            if (request.protocolVersion != ProtocolVersion)
            {
                reason = "protocolVersion does not match";
                return false;
            }
            if (!IsNonce(request.requestId))
            {
                reason = "requestId is not a 32 digit hexadecimal nonce";
                return false;
            }
            if (request.processId <= 0 || request.mainWindowHandle <= 0)
            {
                reason = "Unity process or main window is invalid";
                return false;
            }
            if (request.sceneViewRight <= request.sceneViewLeft ||
                request.sceneViewBottom <= request.sceneViewTop)
            {
                reason = "Scene View rectangle is invalid";
                return false;
            }
            if (request.screenX < request.sceneViewLeft ||
                request.screenX >= request.sceneViewRight ||
                request.screenY < request.sceneViewTop ||
                request.screenY >= request.sceneViewBottom)
            {
                reason = "input target is outside the Scene View rectangle";
                return false;
            }
            if (!Enum.TryParse(request.kind, false, out OmniExternalInputKind kind))
            {
                reason = "input kind is unknown";
                return false;
            }
            if (kind != OmniExternalInputKind.MouseRightDrag &&
                kind != OmniExternalInputKind.MouseAltRightDragAcrossBoundary &&
                (request.holdVirtualKeyDuringDrag || request.releaseMouseBeforeKey))
            {
                reason = "key hold flags require a right mouse drag";
                return false;
            }

            switch (kind)
            {
                case OmniExternalInputKind.MouseDown:
                case OmniExternalInputKind.MouseUp:
                case OmniExternalInputKind.MouseClick:
                case OmniExternalInputKind.MouseDoubleClick:
                case OmniExternalInputKind.MouseMove:
                    if (request.virtualKey != 0 || request.wheelDelta != 0)
                    {
                        reason = "mouse button payload is invalid";
                        return false;
                    }
                    break;
                case OmniExternalInputKind.MouseRightDrag:
                    if (request.virtualKey < 0 ||
                        request.virtualKey > ushort.MaxValue ||
                        request.wheelDelta != 0 ||
                        (request.holdVirtualKeyDuringDrag && request.virtualKey == 0) ||
                        (request.releaseMouseBeforeKey && !request.holdVirtualKeyDuringDrag))
                    {
                        reason = "right mouse drag payload is invalid";
                        return false;
                    }
                    // RMBはScene View内で開始し、ビューポートの外で終えてもかまいません。ただし絶対座標で
                    // 送るので、終点は画面内に限ります（相対移動で境界を越えるのはAlt+RMBの横断だけです）。
                    break;
                case OmniExternalInputKind.MouseAltRightDragAcrossBoundary:
                    if (request.virtualKey != 0x12 ||
                        request.wheelDelta != 0 ||
                        !request.holdVirtualKeyDuringDrag ||
                        !request.releaseMouseBeforeKey ||
                        request.screenEndX < request.sceneViewLeft ||
                        request.screenEndX >= request.sceneViewRight ||
                        request.screenEndY < request.sceneViewTop ||
                        request.screenEndY >= request.sceneViewBottom)
                    {
                        reason = "Alt+RMB boundary drag payload is invalid";
                        return false;
                    }
                    break;
                case OmniExternalInputKind.MouseLeftDrag:
                case OmniExternalInputKind.MouseMiddleDrag:
                    if (request.virtualKey != 0 || request.wheelDelta != 0)
                    {
                        reason = "mouse drag payload is invalid";
                        return false;
                    }
                    if (request.screenEndX < request.sceneViewLeft ||
                        request.screenEndX >= request.sceneViewRight ||
                        request.screenEndY < request.sceneViewTop ||
                        request.screenEndY >= request.sceneViewBottom)
                    {
                        reason = "mouse drag end is outside the Scene View rectangle";
                        return false;
                    }
                    break;
                case OmniExternalInputKind.MouseWheel:
                    if (request.virtualKey != 0 || request.wheelDelta == 0)
                    {
                        reason = "mouse wheel payload is invalid";
                        return false;
                    }
                    break;
                case OmniExternalInputKind.KeyDown:
                case OmniExternalInputKind.KeyUp:
                    if (request.virtualKey <= 0 || request.virtualKey > byte.MaxValue ||
                        request.wheelDelta != 0)
                    {
                        reason = "keyboard payload is invalid";
                        return false;
                    }
                    break;
                case OmniExternalInputKind.CaptureSceneView:
                    if (request.virtualKey != 0 || request.wheelDelta != 0 ||
                        !IsSafeCapturePath(request.outputPath))
                    {
                        reason = "Scene View capture payload or output path is invalid";
                        return false;
                    }
                    break;
                default:
                    reason = "input kind is unsupported";
                    return false;
            }

            return true;
        }

        private static bool IsSafeCapturePath(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                return false;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(outputPath);
            }
            catch (Exception)
            {
                return false;
            }
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            return fullPath.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    Path.GetExtension(fullPath), ".png", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool ValidateResponseForTesting(
            OmniExternalInputResponse response, string expectedRequestId, out string reason)
        {
            reason = null;
            if (response == null)
            {
                reason = "response is null";
                return false;
            }
            if (response.protocolVersion != ProtocolVersion)
            {
                reason = "response protocolVersion does not match";
                return false;
            }
            if (!string.Equals(response.requestId, expectedRequestId, StringComparison.Ordinal))
            {
                reason = "response requestId does not match the pending request";
                return false;
            }
            return true;
        }

        private static void CaptureAndPublishRequest(SceneView sceneView)
        {
            if (!IsPending || !s_WaitingForScreenRect ||
                !ReferenceEquals(sceneView, s_SceneView) || Event.current == null ||
                Event.current.type != EventType.Repaint)
            {
                return;
            }

            // s_GuiPositionはcamera-local GUI point座標です。pixel座標の呼出元は変換が必要です。一方、
            // GUIToScreenPoint(Vector2.zero)はUnity 6.5のSceneGUIでは上部Toolbarを含む
            // EditorWindow原点を返します。camera rectのUI Toolkitオフセットを加えないと、
            // 実SendInputだけが約Toolbar高さぶん上をクリックします。
            IMGUIContainer cameraRect = sceneView.rootVisualElement.Q<IMGUIContainer>(
                "unity-scene-view-camera-rect");
            if (cameraRect == null)
            {
                s_ScreenRectAttemptCount++;
                if (s_ScreenRectAttemptCount >= MaximumScreenRectAttempts)
                {
                    Complete(false, "Scene View camera IMGUIContainer was unavailable.");
                    return;
                }

                sceneView.Repaint();
                return;
            }

            Vector2 guiScreenOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero);
            Vector2 cameraPanelOffset = cameraRect.worldBound.position;
            Vector2 topLeft = s_UseAbsoluteScreenPosition
                ? s_AbsoluteAllowedScreenRect.min
                : ConvertCameraGuiToScreenForTesting(
                    guiScreenOrigin, cameraPanelOffset, Vector2.zero);
            Vector2 bottomRight = s_UseAbsoluteScreenPosition
                ? s_AbsoluteAllowedScreenRect.max
                : ConvertCameraGuiToScreenForTesting(
                    guiScreenOrigin,
                    cameraPanelOffset,
                    cameraRect.worldBound.size);
            // Unity 6.5ではcamera rectのreported worldBoundがEditorWindow.positionより
            // 右/下へわずかに張り出すことがあります。入力targetは変えず、許可矩形だけを
            // 実EditorWindow境界へ交差させます。原点やtargetの破損は後段検証で引き続き失敗します。
            if (!s_UseAbsoluteScreenPosition)
            {
                bottomRight = new Vector2(
                    Mathf.Min(bottomRight.x, sceneView.position.xMax),
                    Mathf.Min(bottomRight.y, sceneView.position.yMax));
            }
            Vector2 target = s_UseAbsoluteScreenPosition
                ? s_AbsoluteScreenPosition
                : ConvertCameraGuiToScreenForTesting(
                    guiScreenOrigin, cameraPanelOffset, s_GuiPosition);
            Vector2 endTarget = s_UseAbsoluteScreenPosition
                ? s_AbsoluteScreenPosition
                : ConvertCameraGuiToScreenForTesting(
                    guiScreenOrigin, cameraPanelOffset, s_GuiEndPosition);
            string geometryReason = null;
            bool geometryValid = s_UseAbsoluteScreenPosition
                ? IsFinite(s_AbsoluteAllowedScreenRect) &&
                  s_AbsoluteAllowedScreenRect.Contains(target) &&
                  s_AbsoluteAllowedScreenRect.Contains(endTarget)
                : IsConvertedScreenRectPlausibleForTesting(
                    sceneView.position,
                    topLeft,
                    bottomRight,
                    target,
                    out geometryReason) &&
                  (s_Kind == OmniExternalInputKind.MouseRightDrag ||
                   s_Kind == OmniExternalInputKind.MouseAltRightDragAcrossBoundary ||
                   IsConvertedScreenRectPlausibleForTesting(
                       sceneView.position,
                       topLeft,
                       bottomRight,
                       endTarget,
                       out geometryReason));
            if (!geometryValid)
            {
                s_ScreenRectAttemptCount++;
                if (s_ScreenRectAttemptCount >= MaximumScreenRectAttempts)
                {
                    Complete(
                        false,
                        "External input target geometry remained invalid: " +
                        geometryReason);
                    return;
                }

                sceneView.Repaint();
                return;
            }
            var request = new OmniExternalInputRequest
            {
                protocolVersion = ProtocolVersion,
                requestId = s_RequestId,
                processId = System.Diagnostics.Process.GetCurrentProcess().Id,
                mainWindowHandle = ResolveTargetWindowHandle(topLeft, bottomRight),
                sceneViewLeft = Mathf.RoundToInt(Mathf.Min(topLeft.x, bottomRight.x)),
                sceneViewTop = Mathf.RoundToInt(Mathf.Min(topLeft.y, bottomRight.y)),
                sceneViewRight = Mathf.RoundToInt(Mathf.Max(topLeft.x, bottomRight.x)),
                sceneViewBottom = Mathf.RoundToInt(Mathf.Max(topLeft.y, bottomRight.y)),
                screenX = Mathf.RoundToInt(target.x),
                screenY = Mathf.RoundToInt(target.y),
                screenEndX = Mathf.RoundToInt(endTarget.x),
                screenEndY = Mathf.RoundToInt(endTarget.y),
                kind = s_Kind.ToString(),
                virtualKey = s_VirtualKey,
                holdVirtualKeyDuringDrag = s_HoldVirtualKeyDuringDrag,
                releaseMouseBeforeKey = s_ReleaseMouseBeforeKey,
                wheelDelta = s_WheelDelta,
                outputPath = s_OutputPath,
            };
            if (!ValidateRequestForTesting(request, out string reason))
            {
                Complete(false, "External input request validation failed: " + reason);
                return;
            }

            if (OmniSpaceLookDriver.s_EnableFocusDiagnosticsForTesting &&
                IsRightDragKind(s_Kind))
            {
                Debug.Log(
                    "[OmniExternalInputBridge][DIAG] publishing RMB drag request " +
                    $"focusedWindow={(EditorWindow.focusedWindow != null ? EditorWindow.focusedWindow.GetType().Name : "<none>")} " +
                    $"mouseOverIsSceneView={ReferenceEquals(SceneView.mouseOverWindow, sceneView)} " +
                    $"viewTool={Tools.viewTool}");
            }

            if (s_Kind == OmniExternalInputKind.CaptureSceneView)
            {
                s_LastPublishedCapturePixel =
                    ConvertRequestTargetToCapturePixelForTesting(request);
                s_LastPublishedCaptureScreenRect = new RectInt(
                    request.sceneViewLeft,
                    request.sceneViewTop,
                    request.sceneViewRight - request.sceneViewLeft,
                    request.sceneViewBottom - request.sceneViewTop);
                s_HasLastPublishedCapturePixel = true;
            }

            try
            {
                string temporaryPath = RequestPath + ".tmp";
                if (!TryDeleteIfExists(temporaryPath))
                {
                    RetryRequestPublication(sceneView, temporaryPath);
                    return;
                }
                string requestJson = JsonUtility.ToJson(request, true);
                File.WriteAllText(temporaryPath, requestJson);
                if (!TryDeleteIfExists(RequestPath))
                {
                    RetryRequestPublication(sceneView, RequestPath);
                    return;
                }
                File.Move(temporaryPath, RequestPath);
                s_LastPublishedRequestJson = requestJson;
                s_RequestPublished = true;
            }
            catch (Exception exception)
            {
                Complete(false, "Could not publish external input request: " + exception.Message);
                return;
            }

            s_WaitingForScreenRect = false;
            double responseTimeout = IsRightDragKind(s_Kind)
                ? ResponseTimeoutSeconds * 2.0
                : ResponseTimeoutSeconds;
            s_Deadline = EditorApplication.timeSinceStartup + responseTimeout;
            SceneView.duringSceneGui -= CaptureAndPublishRequest;
            EditorApplication.update -= PollResponse;
            EditorApplication.update += PollResponse;
        }

        private static void RetryRequestPublication(SceneView sceneView, string lockedPath)
        {
            s_PublishAttemptCount++;
            if (s_PublishAttemptCount >= MaximumPublishAttempts)
            {
                Complete(
                    false,
                    "External input request file remained locked after " +
                    $"{s_PublishAttemptCount} publication attempts: {lockedPath}");
                return;
            }

            // 外部PowerShellが前要求を読み終える瞬間と重なった場合だけ、次のScene GUIで
            // 再試行します。updateを占有するsleepや無限ポーリングは行いません。
            sceneView.Repaint();
        }

        /// <summary>
        /// 入力先にするUnityのトップレベル窓を返します。<see cref="System.Diagnostics.Process.MainWindowHandle"/>は
        /// 「その瞬間に最前面にある、所有者のない可視の窓」を返すので、長い同期処理の間に出る処理中の一時的な窓を拾い、
        /// 入力送信側の照合が「Unity main window handle does not match」で失敗していました（2026-10-10、
        /// 送った窓は照合の時点で消えていた）。自プロセスの所有者のない可視の<c>UnityContainerWndClass</c>の窓のうち、
        /// Scene Viewの画面矩形の全体を含むものを選びます。見つからないとき（Windows以外を含む）は従来の値を返します。
        /// </summary>
        private static long ResolveTargetWindowHandle(Vector2 sceneViewTopLeft, Vector2 sceneViewBottomRight)
        {
            long fallback = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle.ToInt64();
            if (Application.platform != RuntimePlatform.WindowsEditor)
            {
                return fallback;
            }

            uint currentProcess = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            int left = Mathf.FloorToInt(Mathf.Min(sceneViewTopLeft.x, sceneViewBottomRight.x));
            int top = Mathf.FloorToInt(Mathf.Min(sceneViewTopLeft.y, sceneViewBottomRight.y));
            int right = Mathf.CeilToInt(Mathf.Max(sceneViewTopLeft.x, sceneViewBottomRight.x));
            int bottom = Mathf.CeilToInt(Mathf.Max(sceneViewTopLeft.y, sceneViewBottomRight.y));
            long found = 0;
            var className = new StringBuilder(64);
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint owner);
                if (owner != currentProcess || !IsWindowVisible(window) ||
                    GetWindow(window, OwnerWindowCommand) != IntPtr.Zero)
                {
                    return true;
                }

                className.Clear();
                GetClassName(window, className, className.Capacity);
                if (!string.Equals(className.ToString(), UnityContainerWindowClass, StringComparison.Ordinal) ||
                    !GetWindowRect(window, out NativeWindowRect rect) ||
                    rect.Left > left || rect.Top > top || rect.Right < right || rect.Bottom < bottom)
                {
                    return true;
                }

                found = window.ToInt64();
                return false;
            }, IntPtr.Zero);
            return found != 0 ? found : fallback;
        }

        internal static Vector2 ConvertCameraGuiToScreenForTesting(
            Vector2 guiScreenOrigin,
            Vector2 cameraPanelOffset,
            Vector2 cameraGuiPosition)
        {
            return guiScreenOrigin + cameraPanelOffset + cameraGuiPosition;
        }

        /// <summary>
        /// 外部CopyFromScreenで作るPNGの左上を原点とした実ターゲット画素を返します。
        /// Scene View上部Toolbarの高さを画像中心へ暗黙に足さず、公開済みrequestの物理矩形から
        /// 同じ座標を引くことが重要です。
        /// </summary>
        internal static Vector2Int ConvertRequestTargetToCapturePixelForTesting(
            OmniExternalInputRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            return new Vector2Int(
                request.screenX - request.sceneViewLeft,
                request.screenY - request.sceneViewTop);
        }

        internal static bool TryGetLastPublishedCapturePixel(out Vector2Int pixel)
        {
            pixel = s_LastPublishedCapturePixel;
            return s_HasLastPublishedCapturePixel;
        }

        /// <summary>
        /// 直前に公開した撮影要求の、外部 CopyFromScreen が写す矩形です。座標は request と同じ画面座標
        /// （<see cref="EditorWindow.position"/> と同じ空間）で、PNG の左上がこの矩形の左上に対応します。
        /// </summary>
        internal static bool TryGetLastPublishedCaptureScreenRect(out RectInt rect)
        {
            rect = s_LastPublishedCaptureScreenRect;
            return s_HasLastPublishedCapturePixel;
        }

        /// <summary>
        /// camera-local GUI座標で最前面のUI Toolkit要素を調べ、物理入力がScene canvasへ
        /// 到達する点だけを許可します。GPU/Unity Pickingが空でもOverlay上ならMissではありません。
        /// </summary>
        internal static bool IsCameraGuiPointOnSceneCanvas(
            SceneView sceneView,
            Vector2 cameraGuiPosition,
            out string diagnostic)
        {
            diagnostic = "scene-view-unavailable";
            if (sceneView == null)
            {
                return false;
            }

            IMGUIContainer cameraRect = sceneView.rootVisualElement.Q<IMGUIContainer>(
                "unity-scene-view-camera-rect");
            IPanel panel = cameraRect?.panel;
            if (cameraRect == null || panel == null)
            {
                diagnostic = "camera-rect-or-panel-unavailable";
                return false;
            }

            Vector2 panelPosition = cameraRect.LocalToWorld(cameraGuiPosition);
            VisualElement hit = panel.Pick(panelPosition);
            bool isCanvas = IsSceneCanvasHitForTesting(hit, cameraRect);
            diagnostic =
                $"panel={panelPosition}, hit={DescribeVisualElement(hit)}, canvas={isCanvas}";
            return isCanvas;
        }

        internal static bool IsSceneCanvasHitForTesting(
            VisualElement hit,
            VisualElement cameraRect)
        {
            if (hit == null || cameraRect == null)
            {
                return false;
            }

            for (VisualElement current = hit; current != null; current = current.parent)
            {
                if (ReferenceEquals(current, cameraRect))
                {
                    return true;
                }
            }
            return false;
        }

        private static void PollResponse() => _ = PumpPendingResponse();

        /// <summary>
        /// 既に公開済みの外部応答をownerのwatchdogより先に確定します。
        /// </summary>
        /// <returns>この呼出しで保留要求を成功または失敗として完了した場合はtrue。</returns>
        internal static bool PumpPendingResponse()
        {
            if (!IsPending)
            {
                EditorApplication.update -= PollResponse;
                return false;
            }
            if (s_WaitingForScreenRect)
            {
                // request.jsonは次のScene View Repaintで原子的に公開され、その時点で初めて
                // s_Deadlineが設定されます。常駐owner watchdogがRepaintより先に走っても、
                // 未公開状態（deadline=0）をresponse timeoutとして完了してはいけません。
                return false;
            }

            string responseDiagnostic = "response-file-missing";
            if (File.Exists(ResponsePath))
            {
                OmniExternalInputResponse response = null;
                string reason = "response-invalid";
                try
                {
                    response = JsonUtility.FromJson<OmniExternalInputResponse>(
                        File.ReadAllText(ResponsePath));
                }
                catch (Exception exception)
                {
                    // ConvertTo-Json/Set-Contentの書き込み途中なら期限まで再読します。
                    responseDiagnostic = "response-read-pending: " + exception.Message;
                }

                if (response != null &&
                    ValidateResponseForTesting(response, s_RequestId, out reason))
                {
                    string evidence =
                        $"requestId={response.requestId}, kind={s_Kind}, " +
                        $"succeeded={response.succeeded}, " +
                        $"main={response.requestedMainWindowHandle}, foreground=" +
                        $"{response.foregroundWindowHandle}, pointWindow={response.windowAtPointHandle}, " +
                        $"focusedWindow={response.focusedWindowHandle}, " +
                        $"observedDown={response.mouseDownObserved}, " +
                        $"observedDrag={response.dragObservedCount}, " +
                        $"owned={response.pointOwnedByUnity}, requestedStart=" +
                        $"({response.requestedStartX},{response.requestedStartY}), cursor=" +
                        $"({response.cursorX},{response.cursorY}), settleAttempts=" +
                        $"{response.cursorSettleAttempts}, releaseAttempts=" +
                        $"{response.cursorReleaseAttempts}, " +
                        $"sent={response.sentInputCount}, failure={response.failure}";
                    // 有効な応答が既に存在する場合は、Editor主スレッド停止中にdeadlineを
                    // 越えていても応答を優先します。callbackはJSON読込のcatch外で実行します。
                    LastResponse = response;
                    Complete(response.succeeded, evidence);
                    return true;
                }

                if (response != null)
                {
                    responseDiagnostic = reason;
                }
            }

            if (EditorApplication.timeSinceStartup >= s_Deadline)
            {
                Complete(
                    false,
                    "External input response timed out for requestId=" + s_RequestId +
                    "; requestPublished=" + s_RequestPublished +
                    "; requestJson=" + NormalizeDiagnosticText(s_LastPublishedRequestJson) +
                    "; runnerStatus=" + DescribeExternalRunnerStatus() +
                    "; lastObserved=" + s_LastRightDragObservationKind +
                    "; lastSequence=" + s_RightDragObservationSequence +
                    "; responseExists=" + File.Exists(ResponsePath) +
                    "; " + responseDiagnostic);
                return true;
            }

            return false;
        }

        private static void Complete(bool succeeded, string message)
        {
            // 要求の間にUnityがフォーカスを失った場合、Omniは設計どおり操作を中断するため、入力は有効に届いていません。
            // 成功を装わず、奪った相手つきの失敗として返します（呼び出し側の再試行の対象になります）。
            bool lostForeground = ForegroundLossCount != s_ForegroundLossAtBegin;
            if (succeeded && lostForeground)
            {
                succeeded = false;
                message += $"; foreground-lost={ForegroundLossCount - s_ForegroundLossAtBegin} " +
                    $"(taken by {LastForegroundLossDescription}); the gesture is not valid, retry";
            }

            LastObservedDragCount = s_RightDragObservationSequence;
            LastMouseUpObserved = s_MouseUpObserved;
            if (IsRightDragKind(s_Kind))
                message += $"; editorDrags={LastObservedDragCount}; editorMouseUp={LastMouseUpObserved}";
            if (s_Kind == OmniExternalInputKind.MouseMiddleDrag)
                message += "; " + DescribeMiddleDragObservation();
            if (!string.IsNullOrEmpty(EvidenceDirectory) && !string.IsNullOrEmpty(s_RequestId))
            {
                try
                {
                    string archive = Path.Combine(EvidenceDirectory, s_RequestId);
                    Directory.CreateDirectory(archive);
                    File.WriteAllText(Path.Combine(archive, "request.json"), s_LastPublishedRequestJson ?? "");
                    File.WriteAllText(Path.Combine(archive, "completion.txt"), message);
                    foreach (string path in new[] { ResponsePath, MouseDownObservedPath,
                        RightDragObservedPath, RunnerStatusPath })
                    {
                        if (File.Exists(path)) File.Copy(path, Path.Combine(archive, Path.GetFileName(path)), true);
                    }
                }
                catch (Exception exception)
                {
                    succeeded = false;
                    message += "; input-evidence-save-failed=" + exception.Message;
                }
            }
            // 要求の種類は ReleasePendingState で消えるので、その前に記録を作ります。callback が同期的に観測を
            // 終える場合があるため、記録の発行は callback より前です。
            OmniExternalInputCompletionRecord record = CreateCompletionRecord(
                succeeded,
                lostForeground,
                LastResponse,
                s_Kind,
                UnityEditorInternal.InternalEditorUtility.isApplicationActive,
                LastForegroundLossDescription);
            Action<bool, string> completion = ReleasePendingState();
            CompletionRecorded?.Invoke(record);
            completion?.Invoke(succeeded, message);
        }

        private static Action<bool, string> ReleasePendingState()
        {
            Action<bool, string> completion = s_Completion;
            SceneView.duringSceneGui -= CaptureAndPublishRequest;
            SceneView.beforeSceneGui -= ObserveMouseDown;
            SceneView.beforeSceneGui -= ObserveRightDrag;
            OmniSceneNavigationGestureRouter.GestureInputObserved -= ObserveMiddleDrag;
            OmniSceneNavigationGestureRouter.GestureInputObserved -=
                ObserveNavigationGestureInput;
            if (s_SceneView != null)
            {
                s_SceneView.rootVisualElement.UnregisterCallback<PointerDownEvent>(
                    ObservePointerDown, TrickleDown.TrickleDown);
                s_SceneView.rootVisualElement.UnregisterCallback<IMGUIEvent>(
                    ObserveImguiEvent, TrickleDown.TrickleDown);
            }
            s_InputPanelRoot?.UnregisterCallback<PointerDownEvent>(
                ObservePointerDown, TrickleDown.TrickleDown);
            s_InputPanelRoot?.UnregisterCallback<IMGUIEvent>(
                ObserveImguiEvent, TrickleDown.TrickleDown);
            EditorApplication.update -= PollResponse;
            // 外部プロセスがちょうど旧要求を読んでいる場合、Windowsではdelete sharingが
            // 無いため削除できません。状態解放と完了callbackは必ず進め、次要求の原子的な
            // 公開処理で有限回だけ再試行します。
            _ = TryDeleteIfExists(RequestPath);
            _ = TryDeleteIfExists(MouseDownObservedPath);
            _ = TryDeleteIfExists(RightDragObservedPath);
            s_SceneView = null;
            s_InputPanelRoot = null;
            s_GuiPosition = default;
            s_GuiEndPosition = default;
            s_Kind = default;
            s_VirtualKey = 0;
            s_HoldVirtualKeyDuringDrag = false;
            s_ReleaseMouseBeforeKey = false;
            s_WheelDelta = 0;
            s_OutputPath = null;
            s_RequestId = null;
            s_Deadline = 0.0;
            s_Completion = null;
            s_WaitingForScreenRect = false;
            s_ScreenRectAttemptCount = 0;
            s_PublishAttemptCount = 0;
            s_RightDragObservationSequence = 0;
            s_LastRightDragObservationKind = null;
            s_LastPublishedRequestJson = null;
            s_RequestPublished = false;
            s_UseAbsoluteScreenPosition = false;
            s_AbsoluteAllowedScreenRect = default;
            s_AbsoluteScreenPosition = default;
            return completion;
        }

        private static bool IsFinite(Rect rect)
        {
            return float.IsFinite(rect.x) && float.IsFinite(rect.y) &&
                float.IsFinite(rect.width) && float.IsFinite(rect.height);
        }

        // MMBドラッグは送りっぱなしなので、効かなかった回の切り分け用に、ルーターがPanとして
        // 受理したMouseDownと適用したMouseDragの数を残します（成否は変えません）。
        // MMBはルーターがbeforeSceneGuiより前に消費するため、beforeSceneGuiでは観測できません。
        private static void ResetMiddleDragObservation()
        {
            s_MiddleDownCount = 0;
            s_MiddleDragCount = 0;
        }

        private static void ObserveMiddleDrag(
            SceneView sceneView,
            OmniNavigationGestureKind kind,
            EventType type)
        {
            if (!IsPending || s_Kind != OmniExternalInputKind.MouseMiddleDrag ||
                !ReferenceEquals(sceneView, s_SceneView) ||
                kind != OmniNavigationGestureKind.Pan)
            {
                return;
            }

            if (type == EventType.MouseDown)
            {
                s_MiddleDownCount++;
            }
            else if (type == EventType.MouseDrag)
            {
                s_MiddleDragCount++;
            }
        }

        private static string DescribeMiddleDragObservation()
        {
            string router = s_SceneView != null &&
                OmniSceneNavigationGestureRouter.TryGetDiagnostics(s_SceneView, out string diagnostic)
                    ? diagnostic
                    : "none";
            return $"routerPan=down:{s_MiddleDownCount} drag:{s_MiddleDragCount}; router={router}";
        }

        private static void ObserveRightDrag(SceneView sceneView)
        {
            Event current = Event.current;
            if (!IsPending || !IsRightDragKind(s_Kind) ||
                !ReferenceEquals(sceneView, s_SceneView) || current == null ||
                current.button != 1)
            {
                return;
            }

            EventType type = current.rawType;
            if (type != EventType.MouseDown && type != EventType.MouseDrag && type != EventType.MouseUp)
            {
                type = current.type;
            }
            if (type == EventType.MouseDown)
            {
                PublishRightDragObservation(sceneView, "MouseDown", 0);
            }
            else if (type == EventType.MouseDrag)
            {
                s_RightDragObservationSequence++;
                PublishRightDragObservation(
                    sceneView, "MouseDrag", s_RightDragObservationSequence);
            }
            else if (type == EventType.MouseUp)
            {
                s_MouseUpObserved = true;
            }
        }

        private static void ObserveNavigationGestureInput(
            SceneView sceneView,
            OmniNavigationGestureKind kind,
            EventType type)
        {
            if (!IsPending ||
                s_Kind != OmniExternalInputKind.MouseAltRightDragAcrossBoundary ||
                !ReferenceEquals(sceneView, s_SceneView) ||
                kind != OmniNavigationGestureKind.Dolly)
            {
                return;
            }

            if (type == EventType.MouseDown)
            {
                PublishRightDragObservation(sceneView, "MouseDown", 0);
            }
            else if (type == EventType.MouseDrag)
            {
                s_RightDragObservationSequence++;
                PublishRightDragObservation(
                    sceneView, "MouseDrag", s_RightDragObservationSequence);
            }
        }

        private static bool IsRightDragKind(OmniExternalInputKind kind)
        {
            return kind == OmniExternalInputKind.MouseRightDrag ||
                kind == OmniExternalInputKind.MouseAltRightDragAcrossBoundary;
        }

        private static void PublishRightDragObservation(
            SceneView sceneView,
            string kind,
            int sequence)
        {
            s_LastRightDragObservationKind = kind;
            s_RightDragObservationSequence = Math.Max(
                s_RightDragObservationSequence, sequence);
            var observation = new OmniExternalInputObservation
            {
                protocolVersion = ProtocolVersion,
                requestId = s_RequestId,
                kind = kind,
                sequence = sequence,
                gestureActive =
                    OmniSceneNavigationGestureRouter.IsGestureActive(sceneView),
                hotControl = GUIUtility.hotControl,
            };
            try
            {
                string temporaryPath = RightDragObservedPath + ".tmp";
                if (!TryDeleteIfExists(temporaryPath))
                {
                    throw new IOException(
                        "Right-drag observation temporary file is locked: " + temporaryPath);
                }
                File.WriteAllText(temporaryPath, JsonUtility.ToJson(observation, true));
                if (!TryDeleteIfExists(RightDragObservedPath))
                {
                    throw new IOException(
                        "Right-drag observation file is locked: " + RightDragObservedPath);
                }
                File.Move(temporaryPath, RightDragObservedPath);
            }
            catch (Exception exception)
            {
                Complete(false, "Could not publish right-drag observation: " + exception.Message);
            }
        }

        private static string DescribeExternalRunnerStatus()
        {
            if (!File.Exists(RunnerStatusPath))
            {
                return "missing";
            }

            try
            {
                return NormalizeDiagnosticText(File.ReadAllText(RunnerStatusPath));
            }
            catch (Exception exception)
            {
                return "unreadable:" + exception.GetType().Name + ":" + exception.Message;
            }
        }

        private static string NormalizeDiagnosticText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "<empty>";
            }

            return value.Replace("\r", string.Empty).Replace("\n", " ");
        }

        internal static bool IsConvertedScreenRectPlausibleForTesting(
            Rect editorWindowRect,
            Vector2 topLeft,
            Vector2 bottomRight,
            Vector2 target,
            out string reason)
        {
            reason = null;
            if (editorWindowRect.width <= 0.0f || editorWindowRect.height <= 0.0f ||
                bottomRight.x <= topLeft.x || bottomRight.y <= topLeft.y)
            {
                reason = "non-positive Editor/converted rectangle";
                return false;
            }

            Rect allowed = new Rect(
                editorWindowRect.xMin - ScreenRectTolerance,
                editorWindowRect.yMin - ScreenRectTolerance,
                editorWindowRect.width + ScreenRectTolerance * 2.0f,
                editorWindowRect.height + ScreenRectTolerance * 2.0f);
            if (!allowed.Contains(topLeft) ||
                !allowed.Contains(new Vector2(
                    bottomRight.x - Mathf.Epsilon,
                    bottomRight.y - Mathf.Epsilon)) ||
                !allowed.Contains(target))
            {
                reason =
                    $"window={editorWindowRect}, converted={topLeft}->{bottomRight}, " +
                    $"target={target}";
                return false;
            }
            return true;
        }

        private static void ObserveMouseDown(SceneView sceneView)
        {
            if (!IsPending || s_Kind != OmniExternalInputKind.MouseClick ||
                !ReferenceEquals(sceneView, s_SceneView) || Event.current == null ||
                (Event.current.type != EventType.MouseDown &&
                 Event.current.rawType != EventType.MouseDown))
            {
                return;
            }

            PublishMouseDownObservation();
        }

        private static void ObservePointerDown(PointerDownEvent pointerEvent)
        {
            if (!IsPending || s_Kind != OmniExternalInputKind.MouseClick ||
                pointerEvent == null || pointerEvent.button != 0)
            {
                return;
            }

            PublishMouseDownObservation();
        }

        private static void ObserveImguiEvent(IMGUIEvent imguiEvent)
        {
            Event source = imguiEvent?.imguiEvent;
            if (!IsPending || s_Kind != OmniExternalInputKind.MouseClick ||
                source == null || source.button != 0 ||
                (source.type != EventType.MouseDown &&
                 source.rawType != EventType.MouseDown))
            {
                return;
            }

            PublishMouseDownObservation();
        }

        private static void PublishMouseDownObservation()
        {
            SceneView.beforeSceneGui -= ObserveMouseDown;
            if (s_SceneView != null)
            {
                s_SceneView.rootVisualElement.UnregisterCallback<PointerDownEvent>(
                    ObservePointerDown, TrickleDown.TrickleDown);
                s_SceneView.rootVisualElement.UnregisterCallback<IMGUIEvent>(
                    ObserveImguiEvent, TrickleDown.TrickleDown);
            }
            s_InputPanelRoot?.UnregisterCallback<PointerDownEvent>(
                ObservePointerDown, TrickleDown.TrickleDown);
            s_InputPanelRoot?.UnregisterCallback<IMGUIEvent>(
                ObserveImguiEvent, TrickleDown.TrickleDown);
            var observation = new OmniExternalInputObservation
            {
                protocolVersion = ProtocolVersion,
                requestId = s_RequestId,
                kind = OmniExternalInputKind.MouseDown.ToString(),
            };
            try
            {
                string temporaryPath = MouseDownObservedPath + ".tmp";
                if (!TryDeleteIfExists(temporaryPath))
                {
                    throw new IOException(
                        "MouseDown observation temporary file is locked: " + temporaryPath);
                }
                File.WriteAllText(temporaryPath, JsonUtility.ToJson(observation, true));
                if (!TryDeleteIfExists(MouseDownObservedPath))
                {
                    throw new IOException(
                        "MouseDown observation file is locked: " + MouseDownObservedPath);
                }
                File.Move(temporaryPath, MouseDownObservedPath);
            }
            catch (Exception exception)
            {
                Complete(false, "Could not publish MouseDown observation: " + exception.Message);
            }
        }

        internal static bool TryDeleteIfExistsForTesting(string path)
        {
            return TryDeleteIfExists(path);
        }

        private static bool TryDeleteIfExists(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static bool IsNonce(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 32)
            {
                return false;
            }
            for (int index = 0; index < value.Length; index++)
            {
                char character = value[index];
                bool hexadecimal = character >= '0' && character <= '9' ||
                    character >= 'a' && character <= 'f' ||
                    character >= 'A' && character <= 'F';
                if (!hexadecimal)
                {
                    return false;
                }
            }
            return true;
        }

        private static string DescribeVisualElement(VisualElement element)
        {
            return element == null
                ? "<none>"
                : $"{element.GetType().Name}#{element.name ?? string.Empty}";
        }
    }
}
#endif

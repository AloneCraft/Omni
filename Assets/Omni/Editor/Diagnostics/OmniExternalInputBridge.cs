#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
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
        public int wheelDelta;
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
        public long windowAtPointHandle;
        public long focusedWindowHandle;
        public bool pointOwnedByUnity;
        public int requestedStartX;
        public int requestedStartY;
        public int cursorX;
        public int cursorY;
        public int cursorSettleAttempts;
        public uint sentInputCount;
        public bool mouseDownObserved;
    }

    [Serializable]
    internal sealed class OmniExternalInputObservation
    {
        public int protocolVersion;
        public string requestId;
        public string kind;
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
    internal static class OmniExternalInputBridge
    {
        internal const int ProtocolVersion = 1;
        private const double ResponseTimeoutSeconds = 10.0;
        private static readonly string DirectoryPath = Path.GetFullPath(
            Path.Combine("Temp", "OmniGalaxyExternalInput"));
        private static readonly string RequestPath = Path.Combine(DirectoryPath, "request.json");
        private static readonly string ResponsePath = Path.Combine(DirectoryPath, "response.json");
        private static readonly string MouseDownObservedPath = Path.Combine(
            DirectoryPath, "mouse-down-observed.json");

        private static SceneView s_SceneView;
        private static VisualElement s_InputPanelRoot;
        private static Vector2 s_GuiPosition;
        private static Vector2 s_GuiEndPosition;
        private static OmniExternalInputKind s_Kind;
        private static int s_VirtualKey;
        private static int s_WheelDelta;
        private static string s_RequestId;
        private static double s_Deadline;
        private static Action<bool, string> s_Completion;
        private static bool s_WaitingForScreenRect;
        private static int s_ScreenRectAttemptCount;
        private const int MaximumScreenRectAttempts = 8;
        private const float ScreenRectTolerance = 16.0f;

        internal static bool IsPending => s_Completion != null;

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
            Action<bool, string> completion)
        {
            RequestCore(
                sceneView,
                startGuiPosition,
                endGuiPosition,
                OmniExternalInputKind.MouseRightDrag,
                0,
                0,
                completion);
        }

        private static void RequestCore(
            SceneView sceneView,
            Vector2 guiPosition,
            Vector2 guiEndPosition,
            OmniExternalInputKind kind,
            int virtualKey,
            int wheelDelta,
            Action<bool, string> completion)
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
            s_WheelDelta = wheelDelta;
            s_RequestId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            s_Completion = completion;
            s_WaitingForScreenRect = true;
            s_ScreenRectAttemptCount = 0;

            Directory.CreateDirectory(DirectoryPath);
            DeleteIfExists(RequestPath);
            DeleteIfExists(ResponsePath);
            DeleteIfExists(MouseDownObservedPath);
            SceneView.beforeSceneGui -= ObserveMouseDown;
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
            SceneView.duringSceneGui -= CaptureAndPublishRequest;
            SceneView.duringSceneGui += CaptureAndPublishRequest;
            sceneView.Focus();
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

            ReleasePendingState();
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

            switch (kind)
            {
                case OmniExternalInputKind.MouseDown:
                case OmniExternalInputKind.MouseUp:
                case OmniExternalInputKind.MouseClick:
                case OmniExternalInputKind.MouseMove:
                    if (request.virtualKey != 0 || request.wheelDelta != 0)
                    {
                        reason = "mouse button payload is invalid";
                        return false;
                    }
                    break;
                case OmniExternalInputKind.MouseRightDrag:
                    if (request.virtualKey != 0 || request.wheelDelta != 0)
                    {
                        reason = "right mouse drag payload is invalid";
                        return false;
                    }
                    if (request.screenEndX < request.sceneViewLeft ||
                        request.screenEndX >= request.sceneViewRight ||
                        request.screenEndY < request.sceneViewTop ||
                        request.screenEndY >= request.sceneViewBottom)
                    {
                        reason = "right mouse drag end is outside the Scene View rectangle";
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
                default:
                    reason = "input kind is unsupported";
                    return false;
            }

            return true;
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

            // s_GuiPositionはGPU Pickerと同じcamera pixel座標です。一方、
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
            Vector2 topLeft = ConvertCameraGuiToScreenForTesting(
                guiScreenOrigin, cameraPanelOffset, Vector2.zero);
            Vector2 bottomRight = ConvertCameraGuiToScreenForTesting(
                guiScreenOrigin,
                cameraPanelOffset,
                cameraRect.worldBound.size);
            // Unity 6.5ではcamera rectのreported worldBoundがEditorWindow.positionより
            // 右/下へわずかに張り出すことがあります。入力targetは変えず、許可矩形だけを
            // 実EditorWindow境界へ交差させます。原点やtargetの破損は後段検証で引き続き失敗します。
            bottomRight = new Vector2(
                Mathf.Min(bottomRight.x, sceneView.position.xMax),
                Mathf.Min(bottomRight.y, sceneView.position.yMax));
            Vector2 target = ConvertCameraGuiToScreenForTesting(
                guiScreenOrigin, cameraPanelOffset, s_GuiPosition);
            Vector2 endTarget = ConvertCameraGuiToScreenForTesting(
                guiScreenOrigin, cameraPanelOffset, s_GuiEndPosition);
            if (!IsConvertedScreenRectPlausibleForTesting(
                    sceneView.position,
                    topLeft,
                    bottomRight,
                    target,
                    out string geometryReason) ||
                !IsConvertedScreenRectPlausibleForTesting(
                    sceneView.position,
                    topLeft,
                    bottomRight,
                    endTarget,
                    out geometryReason))
            {
                s_ScreenRectAttemptCount++;
                if (s_ScreenRectAttemptCount >= MaximumScreenRectAttempts)
                {
                    Complete(
                        false,
                        "Scene View GUI-to-screen conversion remained invalid: " +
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
                mainWindowHandle = System.Diagnostics.Process.GetCurrentProcess()
                    .MainWindowHandle.ToInt64(),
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
                wheelDelta = s_WheelDelta,
            };
            if (!ValidateRequestForTesting(request, out string reason))
            {
                Complete(false, "External input request validation failed: " + reason);
                return;
            }

            try
            {
                string temporaryPath = RequestPath + ".tmp";
                DeleteIfExists(temporaryPath);
                File.WriteAllText(temporaryPath, JsonUtility.ToJson(request, true));
                DeleteIfExists(RequestPath);
                File.Move(temporaryPath, RequestPath);
            }
            catch (Exception exception)
            {
                Complete(false, "Could not publish external input request: " + exception.Message);
                return;
            }

            s_WaitingForScreenRect = false;
            s_Deadline = EditorApplication.timeSinceStartup + ResponseTimeoutSeconds;
            SceneView.duringSceneGui -= CaptureAndPublishRequest;
            EditorApplication.update -= PollResponse;
            EditorApplication.update += PollResponse;
        }

        internal static Vector2 ConvertCameraGuiToScreenForTesting(
            Vector2 guiScreenOrigin,
            Vector2 cameraPanelOffset,
            Vector2 cameraGuiPosition)
        {
            return guiScreenOrigin + cameraPanelOffset + cameraGuiPosition;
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

        private static void PollResponse()
        {
            if (!IsPending)
            {
                EditorApplication.update -= PollResponse;
                return;
            }
            if (EditorApplication.timeSinceStartup >= s_Deadline)
            {
                Complete(false, "External input response timed out for requestId=" + s_RequestId);
                return;
            }
            if (!File.Exists(ResponsePath))
            {
                return;
            }

            OmniExternalInputResponse response;
            try
            {
                response = JsonUtility.FromJson<OmniExternalInputResponse>(
                    File.ReadAllText(ResponsePath));
            }
            catch (Exception)
            {
                // ConvertTo-Json/Set-Contentの書き込み途中なら次updateで再読します。
                return;
            }

            if (!ValidateResponseForTesting(response, s_RequestId, out string reason))
            {
                // 前回要求の応答や書き込み途中は、期限まで待ちます。
                return;
            }

            string evidence =
                $"requestId={response.requestId}, kind={s_Kind}, " +
                $"succeeded={response.succeeded}, " +
                $"main={response.requestedMainWindowHandle}, foreground=" +
                $"{response.foregroundWindowHandle}, pointWindow={response.windowAtPointHandle}, " +
                $"focusedWindow={response.focusedWindowHandle}, " +
                $"observedDown={response.mouseDownObserved}, " +
                $"owned={response.pointOwnedByUnity}, requestedStart=" +
                $"({response.requestedStartX},{response.requestedStartY}), cursor=" +
                $"({response.cursorX},{response.cursorY}), settleAttempts=" +
                $"{response.cursorSettleAttempts}, " +
                $"sent={response.sentInputCount}, failure={response.failure}";
            // 完了callbackはJSON読込のcatch外で実行します。callback内の製品・検証例外を
            // 「書き込み途中」と誤認して握り潰すと、所有側state machineが永久停止します。
            Complete(response.succeeded, evidence);
        }

        private static void Complete(bool succeeded, string message)
        {
            Action<bool, string> completion = ReleasePendingState();
            completion?.Invoke(succeeded, message);
        }

        private static Action<bool, string> ReleasePendingState()
        {
            Action<bool, string> completion = s_Completion;
            SceneView.duringSceneGui -= CaptureAndPublishRequest;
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
            EditorApplication.update -= PollResponse;
            DeleteIfExists(RequestPath);
            DeleteIfExists(MouseDownObservedPath);
            s_SceneView = null;
            s_InputPanelRoot = null;
            s_GuiPosition = default;
            s_GuiEndPosition = default;
            s_Kind = default;
            s_VirtualKey = 0;
            s_WheelDelta = 0;
            s_RequestId = null;
            s_Deadline = 0.0;
            s_Completion = null;
            s_WaitingForScreenRect = false;
            s_ScreenRectAttemptCount = 0;
            return completion;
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
                DeleteIfExists(temporaryPath);
                File.WriteAllText(temporaryPath, JsonUtility.ToJson(observation, true));
                DeleteIfExists(MouseDownObservedPath);
                File.Move(temporaryPath, MouseDownObservedPath);
            }
            catch (Exception exception)
            {
                Complete(false, "Could not publish MouseDown observation: " + exception.Message);
            }
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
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

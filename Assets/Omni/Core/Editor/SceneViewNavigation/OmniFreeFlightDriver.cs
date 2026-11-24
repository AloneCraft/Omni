using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Diagnostics;
using Omni.Editor.Overlay;
using Omni.Editor.State;
using Omni.Localization;
using Omni.Editor.Viewport;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity標準Fly Navigation(RMB+WASD)の並進を、固定小数点の正本基準の独自並進へ置き換えます。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>速度は完全手動・対数ホイール段階です。</b>対象までの距離やHit判定には一切依存しません
    /// （「速度が勝手に変わること自体」がユーザーの最大の不満だったため）。
    /// </para>
    /// <para>
    /// <b>回転は<see cref="OmniSpaceLookDriver"/>が担当します。</b>Unity標準のRMBクラッチ、
    /// hotControl、MouseJumping、WASDショートカットは維持し、MouseDragの姿勢計算だけを
    /// 設定済みのWorld／View回転基準へ置き換えます。Overlay非表示時はUnity標準Lookへ戻ります。
    /// </para>
    /// <para>
    /// <b>Fly中かどうかは<c>UnityEditor.Tools.viewTool</c>で判定します。</b>RMBのDown/Upを
    /// <c>Event.current</c>で読む案は、WASDと同じ<c>CameraFlyModeContext</c>ショートカット機構の
    /// トリガーであるため、WASDと同様にEventへ届かない懸念があり採用しません。
    /// </para>
    /// <para>
    /// <b>並進は入力があるときだけ、Layoutごとに1回反映します。</b>
    /// <see cref="Omni.Logical.SceneViewViewportController.TryTranslateCamera"/>は
    /// 入力が無いフレームでは呼ばず、0入力時にUnity標準飛行の再構築/再描画を増やさないための最適化です。
    /// </para>
    /// <para>
    /// <b>回転由来のUnity側delta吸収（旧<c>rotationOnlyDelta</c>）は不要です。</b>正本
    /// （<see cref="ViewState.Pivot"/>相当）は我々の計算した並進だけを積み、物理ピボットは
    /// 正本から作り直すため、Unity側のpivotの生の値を一切読み書きの基準にしません。
    /// </para>
    /// </remarks>
    internal static class OmniFreeFlightDriver
    {
        [Flags]
        internal enum HeldFlightKeyMask
        {
            None = 0,
            Forward = 1 << 0,
            Backward = 1 << 1,
            Left = 1 << 2,
            Right = 1 << 3,
            Down = 1 << 4,
            Up = 1 << 5,
        }

        private static readonly Dictionary<SceneView, HeldFlightState> HeldInputs = new();
        private static bool s_LastRmbHeld;
        private static HeldFlightKeyMask s_LastHeldKeys;
        private static bool s_LastShiftHeld;
        private static OmniSceneNavigationInputBridge.SceneNavigationInputState s_LastInputState;
        private static Vector3 s_LastInputDirection;
        private static bool s_LastWantsFly;
        private static bool s_LastAppliedTranslation;

        /// <summary>自由飛行処理がこのフレームで担った責務です。</summary>
        internal enum FreeFlightFrameResult
        {
            /// <summary>FPSモードではない、または対象Scene View上の操作ではありません。</summary>
            Inactive,
            /// <summary>入力Bridgeが利用不能なためUnity標準飛行へ委譲しました。</summary>
            NativeFallback,
            /// <summary>Bridgeは利用可能ですが、論理並進は適用していません。</summary>
            ObserveNative,
            /// <summary>非ゼロ入力を論理カメラへ適用しました。</summary>
            AppliedTranslation,
        }

        static OmniFreeFlightDriver()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.quitting -= Dispose;
            EditorApplication.quitting += Dispose;
        }

        /// <summary>
        /// このScene Viewの自由飛行を1回ぶん処理します。
        /// </summary>
        /// <returns>
        /// このフレームの責務を示す<see cref="FreeFlightFrameResult"/>。論理並進を適用した場合だけ
        /// <see cref="FreeFlightFrameResult.AppliedTranslation"/>になります。
        /// </returns>
        internal static FreeFlightFrameResult TryDrive(SceneView sceneView, OmniViewState viewState)
        {
            TryDrive(sceneView, viewState, out FreeFlightFrameResult result);
            return result;
        }

        internal static bool TryDrive(
            SceneView sceneView, OmniViewState viewState, out FreeFlightFrameResult result)
        {
            result = FreeFlightFrameResult.Inactive;
            if (sceneView == null || viewState == null)
            {
                return false;
            }

            using var freeFlightScope = OmniPerformanceMarkers.SceneViewFreeFlight.Auto();
            Event current = Event.current;
            EventType type = current != null ? current.type : EventType.Ignore;

            HeldFlightState heldInput = ObserveHeldInput(sceneView, current);
            bool rmbHeld = heldInput != null && heldInput.RmbHeld;
            s_LastRmbHeld = rmbHeld;
            s_LastHeldKeys = heldInput != null ? heldInput.Keys : HeldFlightKeyMask.None;
            s_LastShiftHeld = heldInput != null && heldInput.ShiftHeld;
            // UnityがRMB MouseDownのコールバック後にViewToolをFPSへ切り替えることがある。
            // Scene View側で保持したRMBを直ちにFPSとして扱い、最初のキー入力を失わない。
            bool viewToolIsFly = Tools.viewTool == ViewTool.FPS || rmbHeld;
            OmniSceneNavigationInputBridge.SceneNavigationInputSample inputSample =
                new OmniSceneNavigationInputBridge.SceneNavigationInputSample(Vector3.zero);
            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState =
                OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle;
            if (viewToolIsFly)
            {
                inputState = OmniSceneNavigationInputBridge.TrySample(out inputSample)
                    ? (inputSample.IsZero
                        ? OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle
                        : OmniSceneNavigationInputBridge.SceneNavigationInputState.Active)
                    : OmniSceneNavigationInputBridge.SceneNavigationInputState.Unavailable;
            }

            // Unity 6.5ではcurrentInputVectorの更新より1コールバック早くW/A/S/Dが届くことがある。
            // Scene ViewのRMB保持中は、こちらで保持したキー状態を優先する。
            if (inputState != OmniSceneNavigationInputBridge.SceneNavigationInputState.Active &&
                rmbHeld &&
                heldInput != null &&
                heldInput.Keys != HeldFlightKeyMask.None)
            {
                Vector3 heldDirection = ComputeHeldFlightDirection(heldInput.Keys);
                if (heldDirection != Vector3.zero)
                {
                    inputSample = new OmniSceneNavigationInputBridge.SceneNavigationInputSample(
                        heldDirection);
                    inputState = OmniSceneNavigationInputBridge.SceneNavigationInputState.Active;
                }
            }
            s_LastInputState = inputState;
            s_LastInputDirection = inputSample.LocalDirection;

            // ブリッジが取れない状態では、速度抑止を解除してUnity標準飛行へ委譲する。
            if (inputState == OmniSceneNavigationInputBridge.SceneNavigationInputState.Unavailable)
            {
                if (viewState.NativeFlySuppressed)
                {
                    OmniNativeFlySuppressor.Restore(sceneView);
                    viewState.NativeFlySuppressed = false;
                }

                if (viewState.FlightWasFlying)
                {
                    EndFlight(viewState);
                }

                result = FreeFlightFrameResult.NativeFallback;
                return false;
            }

            if (viewToolIsFly)
            {
                // Native速度の抑止は、マウス位置とは無関係にTools.viewToolだけで生死を決めます。
                // Tools.viewToolは一度でもRMBフライトを使うと、以後アイドルでも
                // ViewTool.FPSのまま固定されるUnityの既知の挙動です。
                OmniNativeFlySuppressor.Suppress(sceneView);
                viewState.NativeFlySuppressed = true;
            }
            else if (viewState.NativeFlySuppressed)
            {
                OmniNativeFlySuppressor.Restore(sceneView);
                viewState.NativeFlySuppressed = false;
            }

            // Orthographicは対象外です。Pan / Dolly / Wheelは統一Routerが所有します。
            bool perspectiveEligible = sceneView.camera != null && !sceneView.camera.orthographic;
            if (!perspectiveEligible)
            {
                if (viewState.FlightWasFlying)
                {
                    EndFlight(viewState);
                }

                result = FreeFlightFrameResult.Inactive;
                return false;
            }

            // OSフォーカスやカーソル移動中はmouseOverWindowが古いことがある。
            // RMBを受け付けたScene ViewがMouseUpまで飛行を所有し、Unityのクラッチ動作に合わせる。
            bool wantsFly = viewToolIsFly && rmbHeld;
            s_LastWantsFly = wantsFly;
            if (wantsFly && !viewState.FlightWasFlying)
            {
                BeginFlight(viewState);
            }
            else if (!wantsFly && viewState.FlightWasFlying)
            {
                EndFlight(viewState);
            }

            if (!wantsFly)
            {
                result = viewToolIsFly
                    ? FreeFlightFrameResult.ObserveNative
                    : FreeFlightFrameResult.Inactive;
                return false;
            }

            bool scrollHandled = false;
            if (current != null && type == EventType.ScrollWheel)
            {
                UpdateSpeedStep(sceneView, viewState, current);
                scrollHandled = true;
            }

            bool appliedTranslation = false;
            if (type == EventType.Layout)
            {
                appliedTranslation = ApplyFrameMovement(
                    sceneView, viewState, inputState, inputSample, s_LastShiftHeld);
            }
            s_LastAppliedTranslation = appliedTranslation;

            result = appliedTranslation
                ? FreeFlightFrameResult.AppliedTranslation
                : FreeFlightFrameResult.ObserveNative;
            return appliedTranslation || scrollHandled;
        }

        private static void BeginFlight(OmniViewState viewState)
        {
            viewState.FlightAccelerationTarget = 0f;
            viewState.FlightWasFlying = true;
            viewState.FlightLastFrameTime = EditorApplication.timeSinceStartup;
        }

        /// <summary>
        /// Omniによる並進の適用だけを終了します。Native速度の抑止解除はここでは行いません
        /// （<see cref="TryDrive"/>冒頭の<c>viewToolIsFly</c>ブロックが、<c>Tools.viewTool</c>
        /// が<c>ViewTool.FPS</c>でなくなったときだけ独立して行います）。
        /// </summary>
        private static void EndFlight(OmniViewState viewState)
        {
            viewState.FlightAccelerationTarget = 0f;
            viewState.FlightWasFlying = false;
        }

        /// <summary>ホイールによる速度段の変更を処理し、イベントを消費します。</summary>
        private static void UpdateSpeedStep(SceneView sceneView, OmniViewState viewState, Event current)
        {
            current.Use();

            // 速度を変えたことが分かるよう、Scene Viewにゲージを一定時間出します。
            viewState.FlightSpeedGaugeUntil = EditorApplication.timeSinceStartup + SpeedGaugeSeconds;
            viewState.FlightSpeedGaugeLatched = true;
            sceneView.Repaint();

            // 何も選択していないときは、Unity標準の飛行中ホイールと同じく標準の速度設定そのものを変えます
            // （SceneViewMotion.HandleScrollWheel: speedNormalized -= delta.y * 0.01）。
            if (Selection.activeObject == null)
            {
                sceneView.cameraSettings.speedNormalized -=
                    current.delta.y * OmniNavigationMath.StandardFlightWheelSpeedNormalizedPerDelta;
                return;
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            int steps = OmniNavigationMath.ResolveScrollSteps(
                viewState.FlightScrollAccumulator - current.delta.y,
                settings.NavigationScrollStepThreshold, settings.NavigationScrollStepMaxPerEvent,
                out double remaining);
            viewState.FlightScrollAccumulator = remaining;

            bool faster = steps > 0;
            bool slower = steps < 0;
            int step = viewState.FlightSpeedStep;
            for (int i = 0; i < Mathf.Abs(steps); i++)
            {
                step = OmniNavigationMath.AdvanceSpeedStep(
                    step, faster, slower, settings.FlightSpeedStepRatio);
            }

            viewState.FlightSpeedStep = step;
        }

        /// <summary>RMB+ホイールで速度を変えたあと、Scene Viewにゲージを出す秒数です。</summary>
        private const double SpeedGaugeSeconds = 1.5;

        /// <summary>選択ありの速度段をゲージ（0〜1）へ写すときの片側の段数です（段 -N〜+N）。</summary>
        internal const int SpeedGaugeStepRange = 10;

        /// <summary>
        /// 飛行速度の係数をゲージ用に返します。未選択はUnity標準の速度設定(speedNormalized)、
        /// 選択ありはOmniの速度段（2^段）を0〜1へ写した値です。<paramref name="text"/>は現在の速度(m/s)です。
        /// </summary>
        internal static void GetSpeedGauge(
            SceneView sceneView, OmniViewState viewState, out float normalized, out string text)
        {
            // Overlay生成の時点ではScene Viewのカメラがまだ無いことがあります（cameraDistanceが例外になる）。
            // 速度(m/s)は求められないので、係数の位置だけ返します。
            bool cameraReady = sceneView.camera != null;
            Omni.Logical.Scalar speed = cameraReady
                ? ResolveFlightSpeed(sceneView, viewState, 1.0)
                : Omni.Logical.Scalar.Zero;
            string speedText = cameraReady ? OmniLengthFormat.FormatWithUnit(speed, "m/s") : string.Empty;
            if (Selection.activeObject == null)
            {
                normalized = Mathf.Clamp01(sceneView.cameraSettings.speedNormalized);
                text = speedText;
                return;
            }

            int step = viewState.FlightSpeedStep;
            normalized = Mathf.Clamp01((step + SpeedGaugeStepRange) / (2f * SpeedGaugeStepRange));
            text = step == 0 ? speedText : speedText + "  (x2^" + step + ")";
        }

        /// <summary>ゲージの値（0〜1）から飛行速度の係数を設定します（<see cref="GetSpeedGauge"/>の逆）。</summary>
        internal static void SetSpeedGauge(SceneView sceneView, OmniViewState viewState, float normalized)
        {
            normalized = Mathf.Clamp01(normalized);
            if (Selection.activeObject == null)
            {
                sceneView.cameraSettings.speedNormalized = normalized;
            }
            else
            {
                viewState.FlightSpeedStep =
                    Mathf.RoundToInt(normalized * 2f * SpeedGaugeStepRange - SpeedGaugeStepRange);
            }
        }

        /// <summary>
        /// 現在の飛行速度を、計算式と実際の数値つきで返します（Overlayとゲージの表示用）。
        /// 未選択はUnity標準の速度設定、選択ありは距離に比例する速度と標準の速度のうち速い方です。
        /// </summary>
        internal static string DescribeFlightSpeed(SceneView sceneView, OmniViewState viewState)
        {
            if (sceneView == null || viewState == null || sceneView.camera == null)
            {
                return string.Empty;
            }

            var settings = sceneView.cameraSettings;
            string speedText = OmniLengthFormat.FormatWithUnit(
                ResolveFlightSpeed(sceneView, viewState, 1.0), "m/s");
            if (Selection.activeObject == null)
            {
                float speed = Mathf.Lerp(
                    settings.speedMin, settings.speedMax, Mathf.Clamp01(settings.speedNormalized));
                return OmniL10n.Tr(
                    "Flight speed = Speed x 9 = {0} x 9 = {1}",
                    speed.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), speedText);
            }

            Omni.Logical.Scalar distance = ResolveSpeedReferenceDistance(sceneView, viewState, 1.0);
            return OmniL10n.Tr(
                "Flight speed = (distance / time + minimum) x 2^step = ({0} / {1} s + {2}) x 2^{3} = {4}",
                OmniLengthFormat.FormatWithUnit(distance, "m"),
                OmniEditorSettings.instance.FlightAutoSpeedSeconds.ToString(
                    "0.###", System.Globalization.CultureInfo.InvariantCulture),
                OmniLengthFormat.FormatWithUnit(
                    ResolveMinimumFlightSpeed(
                        ResolveStandardFlightSpeed(sceneView, viewState, false, 0.0, false),
                        OmniEditorSettings.instance.FlightAutoSpeedSeconds), "m/s"),
                viewState.FlightSpeedStep,
                speedText);
        }

        private static GUIStyle s_SpeedGaugeStyle;

        /// <summary>直近（0.5秒以内）に通り抜け防止が働いていれば、その内容を返します。</summary>
        internal static string DescribeSurfaceGuard(OmniViewState viewState)
        {
            if (viewState == null ||
                EditorApplication.timeSinceStartup - viewState.FlightSurfaceGuardTime > 0.5)
            {
                return string.Empty;
            }

            return (SurfaceGuard)viewState.FlightSurfaceGuard switch
            {
                SurfaceGuard.Stopped => OmniL10n.Tr("Stopped at the selected object's surface (sliding along it)"),
                SurfaceGuard.Inside => OmniL10n.Tr("Inside the selected object: not limited so you can get out"),
                SurfaceGuard.SphereFallback => OmniL10n.Tr("Too many vertices: limited by the bounding sphere"),
                _ => string.Empty,
            };
        }

        /// <summary>RMB+ホイールで速度を変えた直後、現在の速度とゲージをScene View下部に表示します。</summary>
        internal static void DrawSpeedGauge(SceneView sceneView, OmniViewState viewState)
        {
            // RMBを離したらラッチを解除します。ラッチ中はRMBを離すまで、そうでなければ最後の操作から一定時間表示します。
            bool rmbHeld = IsRmbHeld(sceneView);
            if (!rmbHeld)
            {
                viewState.FlightSpeedGaugeLatched = false;
                viewState.FlightSpeedGaugeUntil = 0.0;
            }

            bool latched = viewState.FlightSpeedGaugeLatched && rmbHeld;
            if (!latched && EditorApplication.timeSinceStartup >= viewState.FlightSpeedGaugeUntil)
            {
                return;
            }

            if (s_SpeedGaugeStyle == null)
            {
                s_SpeedGaugeStyle = new GUIStyle(EditorStyles.helpBox)
                {
                    fontSize = 18,
                    wordWrap = true,
                    alignment = TextAnchor.UpperCenter,
                    padding = new RectOffset(16, 16, 8, 8),
                };
                s_SpeedGaugeStyle.normal.textColor = Color.white;
            }

            GetSpeedGauge(sceneView, viewState, out float normalized, out string text);
            Rect view = sceneView.position;
            float width = Mathf.Clamp(view.width * 0.7f, 240f, 760f);
            // 1行目は現在の速度、2行目は計算式と数値です。ゲージ分（バーと余白）を下に足します。
            string guardText = DescribeSurfaceGuard(viewState);
            var content = new GUIContent(
                OmniL10n.Tr("Flight speed") + "  " + text + "\n" + DescribeFlightSpeed(sceneView, viewState) +
                (string.IsNullOrEmpty(guardText) ? string.Empty : "\n" + guardText));
            float height = s_SpeedGaugeStyle.CalcHeight(content, width) + 20f;
            var rect = new Rect((view.width - width) * 0.5f, view.height * 0.74f - height * 0.5f, width, height);
            var bar = new Rect(rect.x + 16f, rect.yMax - 18f, rect.width - 32f, 8f);

            Handles.BeginGUI();
            Color previous = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.92f);
            GUI.Box(rect, content, s_SpeedGaugeStyle);
            GUI.backgroundColor = previous;
            Color color = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.25f);
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = new Color(0.4f, 0.8f, 1f, 1f);
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * normalized, bar.height), Texture2D.whiteTexture);
            GUI.color = color;
            Handles.EndGUI();

            // 表示期限が切れるまで再描画し、期限後に確実に消す。
            sceneView.Repaint();
        }

        /// <summary>入力がActiveのときだけ論理並進を適用することを固定します。</summary>
        internal static bool ShouldApplyTranslation(
            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState)
        {
            return inputState == OmniSceneNavigationInputBridge.SceneNavigationInputState.Active;
        }

        internal static Vector3 ComputeHeldFlightDirectionForTesting(HeldFlightKeyMask keys)
        {
            return ComputeHeldFlightDirection(keys);
        }

        internal static string GetInputDiagnosticForTesting()
        {
            return $"rmb={s_LastRmbHeld}, keys={s_LastHeldKeys}, " +
                $"shift={s_LastShiftHeld}, " +
                $"inputState={s_LastInputState}, input={s_LastInputDirection}, " +
                $"wantsFly={s_LastWantsFly}, applied={s_LastAppliedTranslation}, " +
                $"trackedViews={HeldInputs.Count}";
        }

        private static Vector3 ComputeHeldFlightDirection(HeldFlightKeyMask keys)
        {
            Vector3 direction = Vector3.zero;
            if ((keys & HeldFlightKeyMask.Forward) != 0) direction += Vector3.forward;
            if ((keys & HeldFlightKeyMask.Backward) != 0) direction += Vector3.back;
            if ((keys & HeldFlightKeyMask.Left) != 0) direction += Vector3.left;
            if ((keys & HeldFlightKeyMask.Right) != 0) direction += Vector3.right;
            if ((keys & HeldFlightKeyMask.Down) != 0) direction += Vector3.down;
            if ((keys & HeldFlightKeyMask.Up) != 0) direction += Vector3.up;
            return direction;
        }

        /// <summary>このScene ViewがRMBを保持していると観測しているかを返します（状態は変更しません）。</summary>
        internal static bool IsRmbHeld(SceneView sceneView)
        {
            return sceneView != null &&
                HeldInputs.TryGetValue(sceneView, out HeldFlightState state) &&
                state.RmbHeld;
        }

        private static HeldFlightState ObserveHeldInput(SceneView sceneView, Event current)
        {
            if (sceneView == null)
            {
                return null;
            }

            if (current == null)
            {
                return HeldInputs.TryGetValue(sceneView, out HeldFlightState existing)
                    ? existing
                    : null;
            }

            bool mouseDown = IsEvent(current, EventType.MouseDown);
            bool mouseUp = IsEvent(current, EventType.MouseUp);
            bool keyDown = IsEvent(current, EventType.KeyDown);
            bool keyUp = IsEvent(current, EventType.KeyUp);
            if (!mouseDown && !mouseUp && !keyDown && !keyUp)
            {
                if (!HeldInputs.TryGetValue(sceneView, out HeldFlightState existing))
                {
                    return null;
                }

                // Layout/Repaintにも現在の修飾キーが載るため、Scene View外でShiftのKeyUpを
                // 取り逃しても倍速が残留しないよう保持状態を同期します。
                if (existing.RmbHeld)
                {
                    existing.ShiftHeld = current.shift;
                }
                return existing;
            }

            if (!HeldInputs.TryGetValue(sceneView, out HeldFlightState state))
            {
                state = new HeldFlightState();
                HeldInputs.Add(sceneView, state);
            }

            Camera camera = sceneView.camera;
            bool insideViewport = camera != null &&
                float.IsFinite(current.mousePosition.x) &&
                float.IsFinite(current.mousePosition.y) &&
                current.mousePosition.x >= 0.0f &&
                current.mousePosition.x < camera.pixelWidth &&
                current.mousePosition.y >= 0.0f &&
                current.mousePosition.y < camera.pixelHeight;

            if (mouseDown && current.button == 1 && !current.alt && insideViewport)
            {
                state.RmbHeld = true;
                state.ShiftHeld = current.shift;
            }

            if (mouseUp && current.button == 1)
            {
                state.RmbHeld = false;
                state.Keys = HeldFlightKeyMask.None;
                state.ShiftHeld = false;
            }

            if ((keyDown || keyUp) &&
                (current.keyCode == KeyCode.LeftShift || current.keyCode == KeyCode.RightShift))
            {
                state.ShiftHeld = keyDown;
            }

            if ((keyDown || keyUp) && TryResolveHeldFlightKey(current.keyCode, out HeldFlightKeyMask key))
            {
                // KeyDownがUnityのViewTool更新より先に届くことがある。
                // Native MouseDownをUnityが消費した場合も、FPS状態を復旧シグナルとして扱う。
                if (state.RmbHeld || Tools.viewTool == ViewTool.FPS)
                {
                    if (keyDown)
                    {
                        state.Keys |= key;
                        if (Tools.viewTool == ViewTool.FPS)
                        {
                            state.RmbHeld = true;
                        }
                    }
                    else
                    {
                        state.Keys &= ~key;
                    }
                }
            }

            return state;
        }

        private static bool IsEvent(Event current, EventType type)
        {
            return current.type == type || current.rawType == type;
        }

        private static bool TryResolveHeldFlightKey(
            KeyCode keyCode, out HeldFlightKeyMask key)
        {
            key = keyCode switch
            {
                KeyCode.W or KeyCode.UpArrow => HeldFlightKeyMask.Forward,
                KeyCode.S or KeyCode.DownArrow => HeldFlightKeyMask.Backward,
                KeyCode.A or KeyCode.LeftArrow => HeldFlightKeyMask.Left,
                KeyCode.D or KeyCode.RightArrow => HeldFlightKeyMask.Right,
                KeyCode.Q => HeldFlightKeyMask.Down,
                KeyCode.E => HeldFlightKeyMask.Up,
                _ => HeldFlightKeyMask.None,
            };
            return key != HeldFlightKeyMask.None;
        }

        /// <summary>1フレーム分の論理並進を計算し、正本へ適用します。</summary>
        private static bool ApplyFrameMovement(
            SceneView sceneView,
            OmniViewState viewState,
            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState,
            OmniSceneNavigationInputBridge.SceneNavigationInputSample inputSample,
            bool shiftHeld)
        {
            double now = EditorApplication.timeSinceStartup;
            double previous = viewState.FlightLastFrameTime;

            // 何も入力がないなら、正本から物理pivotを再構築しない。
            // 時刻だけは次の入力の基準として更新し、アイドル時間を移動量へ持ち越さない。
            if (!ShouldApplyTranslation(inputState))
            {
                viewState.FlightLastFrameTime = now;
                viewState.FlightAccelerationTarget = 0f;
                return false;
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            double deltaTime = OmniNavigationMath.ResolveDeltaTime(
                now, previous, settings.FlightMaxFrameDeltaSeconds);
            viewState.FlightLastFrameTime = now;

            Omni.Logical.Scalar speed;
            if (Selection.activeObject == null)
            {
                // 何も選択していないときはUnity標準の飛行と同じ速度（標準の速度設定・Shift・加速）です。
                speed = ResolveStandardFlightSpeed(sceneView, viewState, shiftHeld, deltaTime, true);
            }
            else
            {
                speed = ResolveFlightSpeed(sceneView, viewState);
                speed = ResolveShiftAdjustedSpeed(speed, shiftHeld);
            }

            Omni.Logical.Vector3 translation = ComputeFlightTranslation(
                inputSample.LocalDirection,
                sceneView.rotation,
                speed,
                deltaTime);

            // 選択対象があるときは、どれだけ速くても対象の見えている表面を通り抜けないようにします。
            // 速度はホイールで何倍にもなり、1フレームで対象を飛び越え得るためです。表面の手前で止まり、
            // 残りの移動は面に沿って滑らせます。
            if (translation != Omni.Logical.Vector3.Zero &&
                Selection.activeGameObject != null &&
                OmniSelectionTargetCache.TryGet(Selection.activeGameObject, out OmniNavigationTarget flightTarget) &&
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 flightEye) &&
                OmniSceneNavigationGestureRouter.ResolveWheelNearClipClearance(sceneView)
                    .TryToFloat(out float clearance))
            {
                // 余白が0に潰れても通り抜けないよう、対象の大きさに相対した下限（直径の1万分の1）を持たせます。
                // 絶対値の下限だと、mm級の対象では余白が大きすぎ、巨大な対象では小さすぎます。
                float sizeFloor = flightTarget.Diameter.TryToFloat(out float diameterMetres) &&
                    float.IsFinite(diameterMetres) && diameterMetres > 0f
                        ? diameterMetres * 1e-4f
                        : 0f;
                translation = ClampTranslationBeforeSurface(
                    Selection.activeGameObject, in flightTarget, in flightEye, in translation,
                    Mathf.Max(clearance, sizeFloor, float.Epsilon), out SurfaceGuard guard);
                if (guard != SurfaceGuard.None)
                {
                    viewState.FlightSurfaceGuard = (int)guard;
                    viewState.FlightSurfaceGuardTime = now;
                }
            }

            if (translation == Omni.Logical.Vector3.Zero)
            {
                return false;
            }

            // 非ゼロ入力のときだけ論理カメラを更新し、Commit/Repaintを抑止します。
            if (!Omni.Logical.SceneViewViewportController.TryTranslateCamera(
                    sceneView, translation))
            {
                return false;
            }

            // 飛行で動いたら、RMBを離すまで速度のゲージを出し続けます。
            viewState.FlightSpeedGaugeLatched = true;
            sceneView.Repaint();

            // RMB MouseDown時のEyeを使う遅延Lookが、この並進を古い位置へ戻さないようにする。
            // 論理正本へのCommitが成功した後だけ、同じ差分をLookの適用基準へ合成する。
            OmniSpaceLookDriver.NotifyTranslation(sceneView, translation);
            return true;
        }

        /// <summary>現在の自由飛行速度をLogical速度(m/s)として求めます。</summary>
        internal static Omni.Logical.Scalar ResolveFlightSpeed(SceneView sceneView, OmniViewState viewState)
        {
            return ResolveFlightSpeed(sceneView, viewState, ReferenceUpdateIntervalSeconds);
        }

        /// <summary>
        /// <paramref name="referenceIntervalSeconds"/>は、選択が無いときの基準距離を取り直す最短間隔です。
        /// 表示だけが目的のOverlayは、飛行中の0.1秒より長い間隔を渡して走査を減らします。
        /// </summary>
        internal static Omni.Logical.Scalar ResolveFlightSpeed(
            SceneView sceneView, OmniViewState viewState, double referenceIntervalSeconds)
        {
            if (Selection.activeObject == null)
            {
                return ResolveStandardFlightSpeed(sceneView, viewState, false, 0.0, false);
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            Omni.Logical.Scalar fallbackSpeed = ResolveStandardFlightSpeed(sceneView, viewState, false, 0.0, false);
            if (!(fallbackSpeed > Omni.Logical.Scalar.Zero))
            {
                return Omni.Logical.Scalar.Zero;
            }

            Omni.Logical.Scalar referenceDistance = ResolveSpeedReferenceDistance(
                sceneView, viewState, referenceIntervalSeconds);
            Omni.Logical.Scalar baseSpeed = OmniNavigationMath.ResolveAutoFlightSpeed(
                referenceDistance, settings.FlightAutoSpeedSeconds, fallbackSpeed);

            // 距離に比例するだけだと、近づくほど遅くなり続けて対象に届きません（距離が指数的に減る）。
            // 対象の大きさに相対した最小の速度を足して止まらないようにします（スケールに依存しない）。
            // この下限も後で2^段が掛かるので、ホイールで速度を上げるほど、近い所でも速くなって対象に届きます。
            if (referenceDistance > Omni.Logical.Scalar.Zero &&
                Omni.Logical.Scalar.TryAdd(
                    baseSpeed,
                    ResolveMinimumFlightSpeed(fallbackSpeed, settings.FlightAutoSpeedSeconds),
                    out Omni.Logical.Scalar withMinimum))
            {
                baseSpeed = withMinimum;
            }

            float multiplier = OmniNavigationMath.ResolveSpeedMultiplier(
                viewState.FlightSpeedStep, settings.FlightSpeedStepRatio);
            if (!Omni.Logical.Scalar.TryFromFloat(multiplier, out Omni.Logical.Scalar logicalMultiplier) ||
                !Omni.Logical.Scalar.TryMultiply(
                    baseSpeed, logicalMultiplier, out Omni.Logical.Scalar speed) ||
                !(speed > Omni.Logical.Scalar.Zero))
            {
                return fallbackSpeed;
            }

            return speed;
        }

        /// <summary>選択対象を通り抜けないための制限が、そのフレームで何をしたかです。</summary>
        internal enum SurfaceGuard
        {
            None = 0,
            /// <summary>表面の手前で止めた（残りは面に沿って滑らせた）。</summary>
            Stopped = 1,
            /// <summary>目が対象の内側にいるので制限しなかった（外へ出られるように）。</summary>
            Inside = 2,
            /// <summary>頂点数が多すぎるので外接球で制限した。</summary>
            SphereFallback = 3,
        }

        /// <summary>
        /// 飛行の並進を、選択対象のメッシュ表面の手前（<paramref name="clearance"/>）で止め、
        /// 残りの移動から面の法線成分を除いて面に沿って滑らせます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 内側判定は距離のしきい値ではなく、最初に当たる面が裏側かどうかで行います。ただし「裏側＝内側」と
        /// 決めつけるのは、移動方向の反対向きのレイも裏側に当たる（閉じた殻に囲まれている）ときだけです。
        /// 開いた面（Quad・葉・地形）や反転した面の裏側から近づく場合は、表側と同じように面の手前で止めます。
        /// </para>
        /// <para>
        /// 評価できない対象（MeshFilterを持たない描画、頂点数が多すぎる）は外接球で制限します。
        /// 方向・長さはLogicalのまま扱い、1e-9 mでも1e12 mでも同じ挙動です。
        /// 計算できないときは通り抜けを避けるため並進をゼロにします。
        /// </para>
        /// </remarks>
        internal static Omni.Logical.Vector3 ClampTranslationBeforeSurface(
            GameObject target,
            in OmniNavigationTarget navigationTarget,
            in Omni.Logical.Position3 eye,
            in Omni.Logical.Vector3 translation,
            float clearance,
            out SurfaceGuard guard)
        {
            guard = SurfaceGuard.None;
            if (translation == Omni.Logical.Vector3.Zero)
            {
                return translation;
            }

            if (!OmniApproachDriver.TryUnitDirection(translation, out Vector3 direction) ||
                !Omni.Logical.Vector3.TryLength(translation, out Omni.Logical.Scalar lengthScalar) ||
                !lengthScalar.TryToFloat(out float length) ||
                !float.IsFinite(length) || !(length > 0f))
            {
                return Omni.Logical.Vector3.Zero;
            }

            // 移動が外接球に届かないなら、メッシュを調べるまでもなく通り抜けない。
            if (Omni.Logical.Position3.TryDifference(navigationTarget.Position, eye, out Omni.Logical.Vector3 toCentre) &&
                Omni.Logical.Vector3.TryLength(toCentre, out Omni.Logical.Scalar centreDistance) &&
                centreDistance.TryToFloat(out float centreMetres) &&
                navigationTarget.Diameter.TryToFloat(out float diameterMetres) &&
                centreMetres - diameterMetres * 0.5f > length + clearance)
            {
                return translation;
            }

            OmniApproachDriver.SurfaceHitStatus status = OmniApproachDriver.TryResolveSurfaceHit(
                target, eye, direction, out float hitDistance, out Vector3 normal);
            switch (status)
            {
                case OmniApproachDriver.SurfaceHitStatus.Miss:
                    return translation;
                case OmniApproachDriver.SurfaceHitStatus.TooComplex:
                case OmniApproachDriver.SurfaceHitStatus.Unavailable:
                {
                    // 評価できない対象は、通り抜けを避けるため外接球で制限する（球の内側は制限しない）。
                    Omni.Logical.Vector3 limited = Omni.Logical.Scalar.TryFromFloat(
                            clearance, out Omni.Logical.Scalar logicalClearance)
                        ? ClampTranslationOutsideSphere(
                            in eye, in translation, navigationTarget.Position, navigationTarget.Diameter,
                            logicalClearance)
                        : Omni.Logical.Vector3.Zero;
                    if (limited != translation)
                    {
                        guard = SurfaceGuard.SphereFallback;
                    }

                    return limited;
                }
                case OmniApproachDriver.SurfaceHitStatus.BackHit:
                {
                    // 反対向きのレイも裏側なら、閉じた殻の内側にいる（外へ出られるよう制限しない）。
                    // そうでなければ、開いた面・反転した面の裏側なので、表側と同じように止める。
                    OmniApproachDriver.SurfaceHitStatus reverse = OmniApproachDriver.TryResolveSurfaceHit(
                        target, eye, -direction, out _, out _);
                    if (reverse == OmniApproachDriver.SurfaceHitStatus.BackHit)
                    {
                        guard = SurfaceGuard.Inside;
                        return translation;
                    }

                    normal = -normal;
                    break;
                }
            }

            float allowed = hitDistance - clearance;
            if (length <= allowed)
            {
                return translation;
            }

            guard = SurfaceGuard.Stopped;
            float stop = Mathf.Max(0f, allowed);
            Vector3 first = direction * stop;
            Vector3 rest = direction * (length - stop);
            Vector3 slide = rest - normal * Vector3.Dot(rest, normal);

            // 滑る向きにも別の面があれば、その手前で止める（1回だけ）。しきい値は移動量に対する相対値です。
            float slideLength = slide.magnitude;
            if (slideLength > length * 1e-6f &&
                Omni.Logical.Vector3.TryFromFloat3(new float3(first.x, first.y, first.z), out Omni.Logical.Vector3 firstLogical) &&
                Omni.Logical.Position3.TryAdd(eye, firstLogical, out Omni.Logical.Position3 stoppedEye))
            {
                Vector3 slideDirection = slide / slideLength;
                OmniApproachDriver.SurfaceHitStatus slideHit = OmniApproachDriver.TryResolveSurfaceHit(
                    target, stoppedEye, slideDirection, out float slideHitDistance, out _);
                if (slideHit == OmniApproachDriver.SurfaceHitStatus.TooComplex ||
                    slideHit == OmniApproachDriver.SurfaceHitStatus.Unavailable)
                {
                    slide = Vector3.zero;
                }
                else if (slideHit != OmniApproachDriver.SurfaceHitStatus.Miss &&
                    slideHitDistance - clearance < slideLength)
                {
                    slide = slideDirection * Mathf.Max(0f, slideHitDistance - clearance);
                }
            }
            else
            {
                slide = Vector3.zero;
            }

            Vector3 total = first + slide;
            return Omni.Logical.Vector3.TryFromFloat3(new float3(total.x, total.y, total.z), out Omni.Logical.Vector3 result)
                ? result
                : Omni.Logical.Vector3.Zero;
        }

        /// <summary>
        /// 飛行の並進が、選択対象の外接球（中心<paramref name="centre"/>・直径<paramref name="diameter"/>）の
        /// 内側へ入らないよう制限した並進を返します。目が球の外にあるとき、移動後の位置が球の表面＋
        /// <paramref name="clearance"/>より内側になるなら、その表面の上へ押し戻します（接線方向の移動は残るので、
        /// 表面に沿って滑ります）。すでに内側にいる場合（大きな外接球の中など）は制限しません。
        /// 計算できないときは、貫通を避けるため並進をゼロにします。
        /// </summary>
        internal static Omni.Logical.Vector3 ClampTranslationOutsideSphere(
            in Omni.Logical.Position3 eye,
            in Omni.Logical.Vector3 translation,
            in Omni.Logical.Position3 centre,
            in Omni.Logical.Scalar diameter,
            in Omni.Logical.Scalar clearance)
        {
            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(diameter, -1, out Omni.Logical.Scalar radius) ||
                !Omni.Logical.Scalar.TryAdd(radius, clearance, out Omni.Logical.Scalar limit) ||
                !Omni.Logical.Position3.TryDifference(eye, centre, out Omni.Logical.Vector3 fromCentre) ||
                !Omni.Logical.Vector3.TryLength(fromCentre, out Omni.Logical.Scalar currentDistance))
            {
                return translation;
            }

            // すでに球の内側にいるときは、出入りを妨げない。判定は余白を含まない半径で行い、
            // 押し戻した直後の丸め（表面＋余白よりわずかに内側）で内側扱いにならないようにする。
            if (currentDistance < radius)
            {
                return translation;
            }

            if (!Omni.Logical.Vector3.TryAdd(fromCentre, translation, out Omni.Logical.Vector3 nextFromCentre) ||
                !Omni.Logical.Vector3.TryLength(nextFromCentre, out Omni.Logical.Scalar nextDistance))
            {
                return Omni.Logical.Vector3.Zero;
            }

            if (!(nextDistance < limit))
            {
                return translation;
            }

            // 内側へ入る移動は、中心から見た同じ方向の「表面＋余白」の上へ押し戻す。
            Omni.Logical.Vector3 direction;
            if (!(nextDistance > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Vector3.TryNormalize(nextFromCentre, out direction))
            {
                if (!Omni.Logical.Vector3.TryNormalize(fromCentre, out direction))
                {
                    return Omni.Logical.Vector3.Zero;
                }
            }

            return Omni.Logical.Vector3.TryScale(direction, limit, out Omni.Logical.Vector3 onSurface) &&
                Omni.Logical.Vector3.TrySubtract(onSurface, fromCentre, out Omni.Logical.Vector3 clamped)
                ? clamped
                : Omni.Logical.Vector3.Zero;
        }

        /// <summary>選択ありの飛行速度に足す最小速度の割合です（距離が0に近くても止まらないための値）。</summary>
        internal const float MinimumSpeedFraction = 0.01f;

        /// <summary>
        /// 選択ありの飛行速度に足す最小速度を返します。
        /// 選択対象の直径 ÷ 時間 × <see cref="MinimumSpeedFraction"/> で、対象の大きさに相対します
        /// （mm級の部品でも、巨大な対象でも、表面の直前で同じ割合に遅くなる）。直径が取れない（点のような）
        /// 対象では、標準速度の<see cref="MinimumSpeedFraction"/>へ縮退します。
        /// </summary>
        internal static Omni.Logical.Scalar ResolveMinimumFlightSpeed(
            in Omni.Logical.Scalar standardSpeed, double autoSpeedSeconds)
        {
            if (!Omni.Logical.Scalar.TryFromFloat(MinimumSpeedFraction, out Omni.Logical.Scalar fraction))
            {
                return Omni.Logical.Scalar.Zero;
            }

            if (OmniSelectionTargetCache.TryGet(Selection.activeGameObject, out OmniNavigationTarget target) &&
                target.Diameter > Omni.Logical.Scalar.Zero &&
                double.IsFinite(autoSpeedSeconds) && autoSpeedSeconds > 0.0 &&
                Omni.Logical.Scalar.TryFromFloat((float)autoSpeedSeconds, out Omni.Logical.Scalar seconds) &&
                Omni.Logical.Scalar.TryDivide(target.Diameter, seconds, out Omni.Logical.Scalar sizePerSecond) &&
                Omni.Logical.Scalar.TryMultiply(sizePerSecond, fraction, out Omni.Logical.Scalar sizeMinimum) &&
                sizeMinimum > Omni.Logical.Scalar.Zero)
            {
                return sizeMinimum;
            }

            return Omni.Logical.Scalar.TryMultiply(standardSpeed, fraction, out Omni.Logical.Scalar standardMinimum)
                ? standardMinimum
                : Omni.Logical.Scalar.Zero;
        }

        /// <summary>
        /// Unity標準のScene View飛行と同じ速度(m/s)を返します（SceneViewMotion.GetMovementDirection）:
        /// 標準の速度設定 × 9 × (Shift中は速度倍率) × (加速が有効なら押し続けた時間に応じた加速)。
        /// OmniNativeFlySuppressorが飛行中に0へ書き換えるのは実際の速度欄(m_Speed)だけで、
        /// 元の値(speedMin/speedMax/speedNormalized)は残っているのでUnityと同じ式で復元して使います。
        /// </summary>
        internal static Omni.Logical.Scalar ResolveStandardFlightSpeed(
            SceneView sceneView, OmniViewState viewState, bool shiftHeld, double deltaTime, bool advanceAcceleration)
        {
            var settings = sceneView.cameraSettings;
            float speed = Mathf.Lerp(
                settings.speedMin, settings.speedMax, Mathf.Clamp01(settings.speedNormalized));
            if (shiftHeld)
            {
                speed *= settings.speedModifier;
            }

            float target = OmniNavigationMath.StandardFlightSpeedFactor;
            if (advanceAcceleration && viewState != null)
            {
                if (settings.accelerationEnabled)
                {
                    float growth = settings.accelerationSpeed + 1f;
                    target = viewState.FlightAccelerationTarget < float.Epsilon
                        ? OmniNavigationMath.StandardFlightSpeedFactor
                        : viewState.FlightAccelerationTarget * Mathf.Pow(growth, (float)deltaTime);
                }

                viewState.FlightAccelerationTarget = target;
            }

            return Omni.Logical.Scalar.TryFromFloat(target * speed, out Omni.Logical.Scalar logicalSpeed) &&
                logicalSpeed > Omni.Logical.Scalar.Zero
                ? logicalSpeed
                : Omni.Logical.Scalar.Zero;
        }

        /// <summary>Shift保持中だけ自由飛行速度を正確に2倍へ上げます。</summary>
        internal static Omni.Logical.Scalar ResolveShiftAdjustedSpeed(
            in Omni.Logical.Scalar speed, bool shiftHeld)
        {
            if (!shiftHeld || !(speed > Omni.Logical.Scalar.Zero))
            {
                return speed;
            }

            return Omni.Logical.Scalar.TryScaleByPowerOfTwo(speed, 1, out Omni.Logical.Scalar doubled)
                ? doubled
                : speed;
        }

        /// <summary>基準速度の算出に使う距離を選択対象の表面までのLogical距離として求めます。</summary>
        private static Omni.Logical.Scalar ResolveSpeedReferenceDistance(
            SceneView sceneView, OmniViewState viewState, double referenceIntervalSeconds)
        {
            // 選択対象の見えている表面（目から対象中心への線上で最初に当たるメッシュ面）までの距離を優先します。
            // 外接球の表面距離では、細長い・大きい対象で表面の直前でも遅くならなかったためです。
            if (TryResolveMeshReferenceDistance(
                    sceneView, referenceIntervalSeconds, out Omni.Logical.Scalar meshDistance))
            {
                return meshDistance;
            }

            if (OmniSelectionTargetCache.TryGet(
                    Selection.activeGameObject, out OmniNavigationTarget target) &&
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 eye) &&
                Omni.Logical.Position3.TryDifference(
                    target.Position, eye, out Omni.Logical.Vector3 toFocus) &&
                Omni.Logical.Vector3.TryLength(toFocus, out Omni.Logical.Scalar centreDistance) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    centreDistance, 1, out Omni.Logical.Scalar doubledCentreDistance) &&
                Omni.Logical.Scalar.TrySubtract(
                    doubledCentreDistance, target.Diameter,
                    out Omni.Logical.Scalar doubledSurfaceDistance) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    doubledSurfaceDistance, -1,
                    out Omni.Logical.Scalar surfaceDistance) &&
                surfaceDistance > Omni.Logical.Scalar.Zero &&
                !OmniNavigationMath.IsSurfaceDistanceNegligibleForDiameter(
                    in surfaceDistance, in target.Diameter))
            {
                return surfaceDistance;
            }

            // 選択が無い、目が選択対象の内側、または大きな外接球の表面に張り付いているときは、表示しているオブジェクト群の最寄りの表面距離から決めます。
            if (TryResolveVisibleReferenceDistance(
                    sceneView, viewState, referenceIntervalSeconds,
                    out Omni.Logical.Scalar visibleDistance))
            {
                return visibleDistance;
            }

            return Omni.Logical.Scalar.TryFromFloat(
                sceneView.cameraDistance, out Omni.Logical.Scalar cameraDistance) &&
                cameraDistance > Omni.Logical.Scalar.Zero
                ? cameraDistance
                : Omni.Logical.Scalar.Zero;
        }

        private struct MeshReference
        {
            internal double Time;
            internal GameObject Target;
            internal bool Ok;
            internal float Distance;
        }

        private static readonly Dictionary<SceneView, MeshReference> s_MeshReferences = new();

        /// <summary>
        /// 選択対象のメッシュ面までの距離を、<paramref name="intervalSeconds"/>ごとに取り直して返します
        /// （毎フレームの全三角形走査を避けるため）。目が対象の内側・当たらない・頂点数が多すぎるときはfalseです。
        /// </summary>
        private static bool TryResolveMeshReferenceDistance(
            SceneView sceneView, double intervalSeconds, out Omni.Logical.Scalar distance)
        {
            distance = Omni.Logical.Scalar.Zero;
            GameObject selected = Selection.activeGameObject;
            if (sceneView == null || selected == null)
            {
                return false;
            }

            double now = EditorApplication.timeSinceStartup;
            if (!s_MeshReferences.TryGetValue(sceneView, out MeshReference cached) ||
                !ReferenceEquals(cached.Target, selected) ||
                now - cached.Time >= intervalSeconds || now < cached.Time)
            {
                cached = new MeshReference { Time = now, Target = selected };
                if (OmniSelectionTargetCache.TryGet(selected, out OmniNavigationTarget target) &&
                    Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                        sceneView, out Omni.Logical.Position3 eye) &&
                    Omni.Logical.Position3.TryDifference(target.Position, eye, out Omni.Logical.Vector3 toCentre) &&
                    OmniApproachDriver.TryUnitDirection(toCentre, out Vector3 direction))
                {
                    cached.Ok = OmniApproachDriver.TryResolveSurfaceHit(
                            selected, eye, direction, out float hitDistance, out _) ==
                        OmniApproachDriver.SurfaceHitStatus.FrontHit &&
                        hitDistance > 0f;
                    cached.Distance = hitDistance;
                }

                s_MeshReferences[sceneView] = cached;
            }

            return cached.Ok && Omni.Logical.Scalar.TryFromFloat(cached.Distance, out distance) &&
                distance > Omni.Logical.Scalar.Zero;
        }

        /// <summary>基準距離を更新する間隔（秒）。毎フレーム全Rendererを走査しないための間引きです。</summary>
        private const double ReferenceUpdateIntervalSeconds = 0.1;

        /// <summary>基準距離の指数平滑の時定数（秒）。物が視野へ出入りしても飛行速度が段差にならないようにします。</summary>
        private const double ReferenceSmoothingSeconds = 0.3;

        /// <summary>Rendererの一覧を取り直す間隔（秒）。</summary>
        private const double RendererListIntervalSeconds = 1.0;

        private static Renderer[] s_VisibleRenderers = System.Array.Empty<Renderer>();
        private static double s_VisibleRenderersTime = double.NegativeInfinity;
        private static readonly List<OmniNavigationTarget> s_VisibleCandidates = new List<OmniNavigationTarget>();

        /// <summary>
        /// 選択が無いときの自由飛行の基準距離（メートル）を、表示しているオブジェクト群から求めます。
        /// 0.1秒ごとに最寄りの表面距離（視錐台に入るものを優先）を求め、対数領域で平滑化した値を返します。
        /// </summary>
        internal static readonly Unity.Profiling.ProfilerMarker VisibleReferenceMarker =
            new("Omni.Nav.VisibleReference");

        internal static int VisibleReferenceScanCount;

        // Rendererごとの外接球（Logical位置と全直径）です。姿勢・親・局所Bounds・論理値の世代が
        // 同じ間は結果が変わらないため、0.1秒ごとの走査で毎回作り直さず再利用します
        // （GardenSceneの約4,000 Rendererで構築だけで約300msかかっていました）。
        /// <summary>Rendererの外接球と、候補の絞り込みに使う倍精度の近似です。</summary>
        private struct NavigationTargetValue
        {
            internal OmniNavigationTarget Target;
            internal double X;
            internal double Y;
            internal double Z;
            internal double Radius;
        }

        // 鍵の比較・破棄は共有キャッシュに任せ、ここは計算（外接球の構築）だけを持ちます。
        // 計算はRendererのtransform・局所Bounds・物理安全域設定だけに依存する純関数です。
        private static readonly OmniRendererDerivedCache<NavigationTargetValue> s_TargetCache = new(
            ComputeNavigationTarget,
            static (a, b) => a.Target.Position.Equals(b.Target.Position) &&
                a.Target.Diameter.Equals(b.Target.Diameter));

        private static readonly List<double> s_VisibleApproximate = new List<double>();
        private static readonly List<OmniNavigationTarget> s_PrunedScratch = new List<OmniNavigationTarget>();

        private static bool ComputeNavigationTarget(
            Renderer renderer, in Bounds localBounds, out NavigationTargetValue value)
        {
            value = default;
            if (!OmniApproachDriver.TryResolveRendererTarget(renderer, out OmniNavigationTarget target))
            {
                return false;
            }

            value.Target = target;
            // 倍精度の近似は候補の絞り込みにだけ使います。変換できなければ半径0（無効）にして、
            // 絞り込みでは常に正確な判定へ回します。
            if (target.Position.Value.X.TryToDouble(out value.X) &&
                target.Position.Value.Y.TryToDouble(out value.Y) &&
                target.Position.Value.Z.TryToDouble(out value.Z) &&
                target.Diameter.TryToDouble(out double diameter))
            {
                value.Radius = diameter * 0.5;
            }

            return true;
        }

        private static bool TryGetCachedNavigationTarget(
            Renderer renderer, out NavigationTargetValue value)
        {
            value = default;
            return OmniApproachDriver.TryGetAuthoringLocalBounds(renderer, out Bounds localBounds) &&
                s_TargetCache.TryGet(renderer, in localBounds, out value);
        }

        /// <summary>
        /// 近くの物まで、今の飛行速度で何秒以上かかるなら「飛行が小さすぎる」とヒントを出すかの基準です(1 時間)。
        /// 通常の Scene では出ず、宇宙の大きさ(CosmicHierarchy で、座標が 10¹⁴ m、飛行速度が 16 m/s など)で出ます。
        /// </summary>
        internal const double SlowFlightHintSeconds = 3600.0;

        /// <summary>
        /// 目から一番近い物までの距離を、今の速度で<paramref name="seconds"/>秒以内に飛べないかを返します。
        /// 距離と速度は Logical のまま比べます(10²³ m でも溢れません)。速度が 0 以下のときは false です(飛行しない設定なので)。
        /// </summary>
        internal static bool IsFlightTooSlowToReach(
            in Omni.Logical.Scalar speed, in Omni.Logical.Scalar distance, double seconds)
        {
            if (!(speed > Omni.Logical.Scalar.Zero) || !(distance > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Scalar.TryFromDouble(seconds, out Omni.Logical.Scalar logicalSeconds) ||
                !Omni.Logical.Scalar.TryMultiply(speed, logicalSeconds, out Omni.Logical.Scalar reachable))
            {
                return false;
            }

            return distance > reachable;
        }

        /// <summary>
        /// 何も選んでいないときの飛行は Unity 標準の速度(Scene View のカメラ設定の Speed)で、物の距離に合いません。
        /// 宇宙の大きさでは、WASD で飛んでも座標がほとんど動かないので、その理由と対処をヒントとして返します
        /// (2026-11-24、CosmicHierarchy で WASD の座標が動かなかった)。ヒントが要らないときは false です。
        /// </summary>
        internal static bool TryDescribeSlowFlightHint(SceneView sceneView, OmniViewState viewState, out string hint)
        {
            hint = null;
            if (sceneView == null || viewState == null || sceneView.camera == null || sceneView.camera.orthographic ||
                Selection.activeObject != null)
            {
                return false;
            }

            Omni.Logical.Scalar speed = ResolveStandardFlightSpeed(sceneView, viewState, false, 0.0, false);
            if (!TryResolveVisibleReferenceDistance(sceneView, viewState, 1.0, out Omni.Logical.Scalar distance) ||
                !IsFlightTooSlowToReach(in speed, in distance, SlowFlightHintSeconds))
            {
                return false;
            }

            hint = OmniL10n.Tr(
                "The nearest object is {0} away, but the flight speed is only {1}. Select an object and the flight speed follows the distance (press F after selecting to move closer).",
                OmniLengthFormat.FormatOverlay(distance), OmniLengthFormat.FormatOverlay(speed, "m/s"));
            return true;
        }

        private static bool TryResolveVisibleReferenceDistance(
            SceneView sceneView, OmniViewState viewState, double referenceIntervalSeconds,
            out Omni.Logical.Scalar distance)
        {
            distance = Omni.Logical.Scalar.Zero;
            if (sceneView == null || viewState == null)
            {
                return false;
            }

            double now = EditorApplication.timeSinceStartup;
            float cached = viewState.FlightReferenceDistance;
            double elapsed = now - viewState.FlightReferenceLastUpdate;
            if (cached > 0f && elapsed >= 0d && elapsed < referenceIntervalSeconds)
            {
                return Omni.Logical.Scalar.TryFromFloat(cached, out distance) &&
                    distance > Omni.Logical.Scalar.Zero;
            }

            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 eye))
            {
                return false;
            }

            using var scanScope = VisibleReferenceMarker.Auto();
            VisibleReferenceScanCount++;
            if (now - s_VisibleRenderersTime >= RendererListIntervalSeconds)
            {
                s_VisibleRenderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                    FindObjectsInactive.Exclude);
                s_VisibleRenderersTime = now;
            }

            s_TargetCache.TrimTo(s_VisibleRenderers.Length);

            s_VisibleCandidates.Clear();
            s_VisibleApproximate.Clear();
            for (int index = 0; index < s_VisibleRenderers.Length; index++)
            {
                Renderer renderer = s_VisibleRenderers[index];
                if (renderer != null && renderer.enabled &&
                    TryGetCachedNavigationTarget(renderer, out NavigationTargetValue entry))
                {
                    s_VisibleCandidates.Add(entry.Target);
                    s_VisibleApproximate.Add(entry.X);
                    s_VisibleApproximate.Add(entry.Y);
                    s_VisibleApproximate.Add(entry.Z);
                    s_VisibleApproximate.Add(entry.Radius);
                }
            }

            Camera camera = sceneView.camera;
            float halfDiagonal = 0f;
            if (camera != null && !camera.orthographic)
            {
                float tanVertical = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float tanHorizontal = tanVertical * Mathf.Max(camera.aspect, 0.1f);
                halfDiagonal = Mathf.Atan(Mathf.Sqrt((tanVertical * tanVertical) + (tanHorizontal * tanHorizontal)));
            }

            if (!OmniNavigationMath.TryResolveVisibleReferenceDistancePruned(
                    s_VisibleCandidates, s_VisibleApproximate, in eye,
                    sceneView.rotation * Vector3.forward,
                    halfDiagonal, s_PrunedScratch, out Omni.Logical.Scalar nearest) ||
                !nearest.TryToFloat(out float target))
            {
                return false;
            }

            float smoothed = OmniNavigationMath.SmoothReferenceDistance(
                cached, target, cached > 0f ? elapsed : 0d, ReferenceSmoothingSeconds);
            viewState.FlightReferenceDistance = smoothed;
            viewState.FlightReferenceLastUpdate = now;
            return Omni.Logical.Scalar.TryFromFloat(smoothed, out distance) &&
                distance > Omni.Logical.Scalar.Zero;
        }

        /// <summary>Unity入力方向・回転・Logical速度・経過秒から1フレーム分のLogical並進量を求めます。</summary>
        internal static Omni.Logical.Vector3 ComputeFlightTranslation(
            Vector3 localDirectionUnity,
            Quaternion rotation,
            in Omni.Logical.Scalar speed,
            double deltaTime)
        {
            if (localDirectionUnity == Vector3.zero || !(speed > Omni.Logical.Scalar.Zero) ||
                !double.IsFinite(deltaTime) || !(deltaTime > 0d))
            {
                return Omni.Logical.Vector3.Zero;
            }

            Vector3 worldDirectionUnity = rotation * localDirectionUnity.normalized;
            return Omni.Logical.Vector3.TryFromFloat3(
                    new float3(
                        worldDirectionUnity.x,
                        worldDirectionUnity.y,
                        worldDirectionUnity.z),
                    out Omni.Logical.Vector3 logicalDirection) &&
                Omni.Logical.Scalar.TryFromFloat(
                    (float)deltaTime, out Omni.Logical.Scalar logicalDeltaTime) &&
                Omni.Logical.Scalar.TryMultiply(
                    speed, logicalDeltaTime, out Omni.Logical.Scalar magnitude) &&
                Omni.Logical.Vector3.TryScale(
                    logicalDirection, magnitude, out Omni.Logical.Vector3 translation)
                ? translation
                : Omni.Logical.Vector3.Zero;
        }

        /// <summary>
        /// Overlay非表示や入力取消時に、Omniが保持していた自由飛行状態だけを即時解放します。
        /// Unity標準のRMB自由飛行を使える状態へ戻すため、抑止したNative速度もここで復元します。
        /// </summary>
        internal static void Cancel(SceneView sceneView, OmniViewState viewState)
        {
            if (viewState == null)
            {
                return;
            }

            if (viewState.NativeFlySuppressed)
            {
                OmniNativeFlySuppressor.Restore(sceneView);
                viewState.NativeFlySuppressed = false;
            }

            viewState.FlightWasFlying = false;
            if (sceneView != null)
            {
                HeldInputs.Remove(sceneView);
            }
        }

        private static void Dispose()
        {
            OmniNativeFlySuppressor.RestoreAll();
            HeldInputs.Clear();
            s_LastRmbHeld = false;
            s_LastHeldKeys = HeldFlightKeyMask.None;
            s_LastShiftHeld = false;
            s_LastInputState = OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle;
            s_LastInputDirection = Vector3.zero;
            s_LastWantsFly = false;
            s_LastAppliedTranslation = false;
        }

        private sealed class HeldFlightState
        {
            internal bool RmbHeld;
            internal HeldFlightKeyMask Keys;
            internal bool ShiftHeld;
        }
    }
}

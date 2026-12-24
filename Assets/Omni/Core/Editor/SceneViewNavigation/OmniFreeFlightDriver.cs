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
using UnityEditor.AnimatedValues;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Scene Viewの飛行(RMB+WASD、矢印キー)を、固定小数点の正本へ直接積む並進として動かします。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>標準の飛行を始めさせません。</b><c>beforeSceneGui</c>で、RMBを押している間のドラッグ・飛行キー・離す操作を
    /// 使い切ります。押し下げだけは使い切りません（クリックだけのとき、標準のメニューを開くため）。飛行中は公開の
    /// <c>GUIUtility.hotControl</c>を持ちます。持たないと、窓の外で離したことが届きません。失ったら飛行をやめ、
    /// 押したキーの記録を消します（フォーカスが移るとKeyUpは届きません）。
    /// </para>
    /// <para>
    /// <b>矢印キーだけの飛行は、標準が始めた後に引き取ります。</b>矢印キーは他の道具も使うので、先に使い切れません。
    /// 標準が飛行を始めた次のLayoutで<c>hotControl</c>を取ると、標準の並進は一度も適用されません。
    /// </para>
    /// <para>
    /// <b>Omniの重ね表示を隠している間は、標準と同じ感触で動かします。</b>速度・Shift・加速・減速はUnityの設定に従います。
    /// </para>
    /// <para>
    /// <b>回転は<see cref="OmniSpaceLookDriver"/>が担当します。</b>
    /// </para>
    /// <para>
    /// <b>並進は入力があるときだけ、Layoutごとに1回反映します。</b>
    /// <see cref="Omni.Logical.SceneViewViewportController.TryTranslateCamera"/>は
    /// 入力が無いフレームでは呼びません。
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
            ArrowForward = 1 << 6,
            ArrowBackward = 1 << 7,
            ArrowLeft = 1 << 8,
            ArrowRight = 1 << 9,
            Arrows = ArrowForward | ArrowBackward | ArrowLeft | ArrowRight,
        }

        private static readonly int FlightControlId = "OmniSceneViewFlight".GetHashCode();

        /// <summary>Unityの飛行キーの割り当てです。利用者が変えた割り当てにも従います。</summary>
        private static readonly (string Id, KeyCode Default, HeldFlightKeyMask Key)[] FlightShortcuts =
        {
            ("3D Viewport/Fly Mode Forward", KeyCode.W, HeldFlightKeyMask.Forward),
            ("3D Viewport/Fly Mode Backward", KeyCode.S, HeldFlightKeyMask.Backward),
            ("3D Viewport/Fly Mode Left", KeyCode.A, HeldFlightKeyMask.Left),
            ("3D Viewport/Fly Mode Right", KeyCode.D, HeldFlightKeyMask.Right),
            ("3D Viewport/Fly Mode Down", KeyCode.Q, HeldFlightKeyMask.Down),
            ("3D Viewport/Fly Mode Up", KeyCode.E, HeldFlightKeyMask.Up),
            ("3D Viewport/Fly Mode Forward (Alt)", KeyCode.UpArrow, HeldFlightKeyMask.ArrowForward),
            ("3D Viewport/Fly Mode Backward (Alt)", KeyCode.DownArrow, HeldFlightKeyMask.ArrowBackward),
            ("3D Viewport/Fly Mode Left (Alt)", KeyCode.LeftArrow, HeldFlightKeyMask.ArrowLeft),
            ("3D Viewport/Fly Mode Right (Alt)", KeyCode.RightArrow, HeldFlightKeyMask.ArrowRight),
        };

        private static readonly Dictionary<SceneView, HeldFlightState> HeldInputs = new();
        private static Dictionary<KeyCode, HeldFlightKeyMask> s_FlightKeys;
        private static bool s_LastWantsFly;
        private static bool s_LastAppliedTranslation;

        /// <summary>自由飛行処理がこのフレームで担った責務です。</summary>
        internal enum FreeFlightFrameResult
        {
            /// <summary>飛行の操作をしていません。</summary>
            Inactive,
            /// <summary>飛行の操作中ですが、このイベントでは並進を適用していません。</summary>
            Held,
            /// <summary>論理カメラを動かしました。</summary>
            AppliedTranslation,
        }

        static OmniFreeFlightDriver()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.quitting -= Dispose;
            EditorApplication.quitting += Dispose;
            EditorApplication.focusChanged += focused =>
            {
                if (!focused) ReleaseAll();
            };
            ShortcutManager.instance.shortcutBindingChanged += _ => s_FlightKeys = null;
            ShortcutManager.instance.activeProfileChanged += _ => s_FlightKeys = null;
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
            HeldInputs.TryGetValue(sceneView, out HeldFlightState held);
            bool wantsFly = held != null && held.IsFlying;
            s_LastWantsFly = wantsFly;
            s_LastAppliedTranslation = false;

            if (wantsFly && !viewState.FlightWasFlying)
            {
                BeginFlight(viewState);
            }
            else if (!wantsFly && viewState.FlightWasFlying)
            {
                EndFlight(viewState);
            }

            // 重ね表示を隠しているときは、離した後も標準と同じように減速しながら止まります。
            if (held == null || (!wantsFly && !held.IsCoasting))
            {
                return false;
            }

            if (wantsFly && type == EventType.ScrollWheel)
            {
                UpdateSpeedStep(sceneView, viewState, current);
                result = FreeFlightFrameResult.Held;
                return true;
            }

            if (type == EventType.Repaint && held.Engaged && !held.ArrowFlight)
            {
                EditorGUIUtility.AddCursorRect(
                    new Rect(0f, 0f, sceneView.position.width, sceneView.position.height), MouseCursor.FPS);
            }

            bool overlayVisible = OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView);
            Vector3 direction = ResolveHeldDirection(sceneView, held, overlayVisible);
            if (type == EventType.Layout)
            {
                s_LastAppliedTranslation = ApplyFrameMovement(
                    sceneView, viewState, held, direction, overlayVisible);
            }

            result = s_LastAppliedTranslation ? FreeFlightFrameResult.AppliedTranslation
                : wantsFly ? FreeFlightFrameResult.Held : FreeFlightFrameResult.Inactive;
            return s_LastAppliedTranslation;
        }

        /// <summary>
        /// 飛行の入力を、Unityの標準処理より前に受け取ります。<see cref="OmniSpaceLookDriver"/>が視線のドラッグを
        /// 処理した後に、同じイベントで呼びます。
        /// </summary>
        internal static void HandleInput(SceneView sceneView, OmniViewState viewState)
        {
            Event current = Event.current;
            if (sceneView == null || sceneView.camera == null || viewState == null || current == null)
            {
                return;
            }

            HeldInputs.TryGetValue(sceneView, out HeldFlightState state);
            if (IsEvent(current, EventType.MouseDown) && current.button == 1)
            {
                if (state != null) EndGesture(state);
                bool owned = OmniSpaceLookDriver.IsPointerEventOwnedBySceneViewForTesting(
                        EventType.MouseDown, current.button, current.alt, current.mousePosition,
                        sceneView.camera.pixelWidth, sceneView.camera.pixelHeight) &&
                    OmniSpaceLookDriver.IsRotationEligibleForTesting(sceneView.in2DMode, sceneView.isRotationLocked) &&
                    GUIUtility.hotControl == 0;
                if (!owned) return;
                state = GetOrCreateState(sceneView);
                state.RmbHeld = true;
                state.SuppressMenu = false;
                state.ShiftHeld = current.shift;
                return; // クリックだけのとき、標準のメニューを開くため使い切らない。
            }

            if (state == null)
            {
                if (IsEvent(current, EventType.KeyDown) &&
                    TryResolveFlightKey(current.keyCode, out HeldFlightKeyMask first) &&
                    (first & HeldFlightKeyMask.Arrows) != 0)
                {
                    ObserveArrow(GetOrCreateState(sceneView), first, viewState);
                }
                return;
            }

            if (state.RmbHeld)
            {
                HandleRmbInput(sceneView, viewState, state, current);
                return;
            }

            if (current.type == EventType.ContextClick && state.SuppressMenu)
            {
                current.Use();
                return;
            }

            HandleArrowInput(sceneView, viewState, state, current);
        }

        private static void HandleRmbInput(
            SceneView sceneView, OmniViewState viewState, HeldFlightState state, Event current)
        {
            if (current.type == EventType.MouseMove)
            {
                // ボタンを押している間はMouseDragが届く。MouseMoveなら、離した通知を受け取り損ねている。
                OmniSpaceLookDriver.Cancel(sceneView);
                EndGesture(state);
                return;
            }

            if (state.OwnsControl && GUIUtility.hotControl != FlightControlId)
            {
                // 別の窓や操作へ移った。以後のKeyUpは届かないので、離すまで何もしない。
                OmniSpaceLookDriver.Cancel(sceneView);
                state.OwnsControl = false;
                Suspend(state);
            }

            state.ShiftHeld = current.shift;
            if (IsEvent(current, EventType.MouseUp) && current.button == 1)
            {
                bool consume = state.Engaged && !state.NativeStarted;
                EndGesture(state);
                state.SuppressMenu = consume;
                sceneView.Repaint();
                if (consume && current.type != EventType.Used) current.Use();
                return;
            }

            if (current.type == EventType.MouseDrag && current.button == 1)
            {
                // 移動量0や操作の取り消し後のドラッグも渡さない。渡すと標準の飛行が始まる。
                current.Use();
                return;
            }

            if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape && state.Engaged)
            {
                Suspend(state);
                return;
            }

            if (IsEvent(current, EventType.KeyDown) || IsEvent(current, EventType.KeyUp))
            {
                if (current.keyCode is KeyCode.LeftShift or KeyCode.RightShift)
                {
                    state.ShiftHeld = IsEvent(current, EventType.KeyDown);
                    return;
                }

                if (!TryResolveFlightKey(current.keyCode, out HeldFlightKeyMask key)) return;
                // Ctrl+Sのような組み合わせは飛行ではない。離した通知は、記録を残さないため受け取る。
                if (IsEvent(current, EventType.KeyDown) && (current.control || current.command || current.alt)) return;
                if (!state.Suspended)
                {
                    if (IsEvent(current, EventType.KeyDown)) Press(state, key, viewState);
                    else Release(state, key);
                    if (state.Keys != HeldFlightKeyMask.None) Engage(sceneView);
                    sceneView.Repaint();
                }
                if (current.type != EventType.Used) current.Use();
            }
        }

        private static void HandleArrowInput(
            SceneView sceneView, OmniViewState viewState, HeldFlightState state, Event current)
        {
            if (IsEvent(current, EventType.KeyDown) || IsEvent(current, EventType.KeyUp))
            {
                if (TryResolveFlightKey(current.keyCode, out HeldFlightKeyMask key) &&
                    (key & HeldFlightKeyMask.Arrows) != 0)
                {
                    if (IsEvent(current, EventType.KeyDown)) ObserveArrow(state, key, viewState);
                    else Release(state, key);
                }
            }

            if (state.Keys == HeldFlightKeyMask.None || EditorWindow.focusedWindow != sceneView)
            {
                if (state.ArrowFlight || state.ArrowRequested) EndGesture(state);
                return;
            }

            state.ShiftHeld = current.shift;
            if (current.type != EventType.Layout) return;
            if (state.ArrowRequested)
            {
                state.ArrowRequested = false;
                if (Tools.viewTool != ViewTool.FPS)
                {
                    // 他の道具が矢印キーを使ったか、標準が飛行を始めなかった。
                    if (!state.ArrowFlight) EndGesture(state);
                    return;
                }
                GUIUtility.hotControl = 0;
                state.ArrowFlight = true;
            }

            // 標準は、矢印キーを1つ離すたびにhotControlを0へ戻す。残りのキーで飛び続けるため取り直す。
            if (state.ArrowFlight && GUIUtility.hotControl == 0)
            {
                GUIUtility.hotControl = FlightControlId;
                state.OwnsControl = true;
                state.Engaged = true;
                OmniSceneViewMotionBridge.ReleaseLock(sceneView);
            }
        }

        private static void ObserveArrow(HeldFlightState state, HeldFlightKeyMask key, OmniViewState viewState)
        {
            if ((state.Keys & key) != 0) return; // キーの自動繰り返し
            Press(state, key, viewState);
            state.ArrowRequested = true;
        }

        /// <summary>RMBの操作がクリックではなく視線か飛行だと確定したとき、入力の所有権を取ります。</summary>
        internal static void Engage(SceneView sceneView)
        {
            HeldFlightState state = GetOrCreateState(sceneView);
            if (state.Engaged) return;
            state.Engaged = true;
            state.RmbHeld = true;
            // 押し下げを受け取り損ねて標準の飛行が先に始まったときは、離す操作も標準へ渡す。
            state.NativeStarted = Tools.viewTool == ViewTool.FPS;
            if (!state.NativeStarted && GUIUtility.hotControl == 0)
            {
                GUIUtility.hotControl = FlightControlId;
                state.OwnsControl = true;
            }
            OmniSceneViewMotionBridge.ReleaseLock(sceneView);
        }

        private static HeldFlightState GetOrCreateState(SceneView sceneView)
        {
            if (!HeldInputs.TryGetValue(sceneView, out HeldFlightState state))
            {
                state = new HeldFlightState();
                HeldInputs.Add(sceneView, state);
                EditorApplication.update -= ReleaseClosedViews;
                EditorApplication.update += ReleaseClosedViews;
            }
            return state;
        }

        private static void Press(HeldFlightState state, HeldFlightKeyMask key, OmniViewState viewState)
        {
            if ((state.Keys & key) != 0) return;
            if (state.Keys == HeldFlightKeyMask.None && !state.IsCoasting)
                viewState.FlightLastFrameTime = EditorApplication.timeSinceStartup;
            state.Keys |= key;
            state.LastPressed = (state.LastPressed & ~OppositeOf(key)) | key;
        }

        private static void Release(HeldFlightState state, HeldFlightKeyMask key)
        {
            state.Keys &= ~key;
            state.LastPressed &= ~key;
        }

        /// <summary>離すまで、視線も飛行も動かさず、入力だけを使い切ります。</summary>
        private static void Suspend(HeldFlightState state)
        {
            state.Suspended = true;
            state.Keys = HeldFlightKeyMask.None;
            state.LastPressed = HeldFlightKeyMask.None;
        }

        private static void EndGesture(HeldFlightState state)
        {
            if (state.OwnsControl && GUIUtility.hotControl == FlightControlId) GUIUtility.hotControl = 0;
            state.OwnsControl = false;
            state.RmbHeld = false;
            state.Engaged = false;
            state.NativeStarted = false;
            state.Suspended = false;
            state.ArrowFlight = false;
            state.ArrowRequested = false;
            state.ShiftHeld = false;
            state.Keys = HeldFlightKeyMask.None;
            state.LastPressed = HeldFlightKeyMask.None;
        }

        private static void ReleaseAll()
        {
            foreach (HeldFlightState state in HeldInputs.Values) EndGesture(state);
            HeldInputs.Clear();
            EditorApplication.update -= ReleaseClosedViews;
        }

        /// <summary>飛行中に閉じられたScene Viewの所有権を返します。返さないと、他の窓の操作が効きません。</summary>
        private static void ReleaseClosedViews()
        {
            List<SceneView> closed = null;
            foreach (KeyValuePair<SceneView, HeldFlightState> pair in HeldInputs)
            {
                if (pair.Key != null) continue;
                EndGesture(pair.Value);
                (closed ??= new List<SceneView>()).Add(pair.Key);
            }
            if (closed != null)
            {
                foreach (SceneView view in closed) HeldInputs.Remove(view);
            }
            if (HeldInputs.Count == 0) EditorApplication.update -= ReleaseClosedViews;
        }

        private static void BeginFlight(OmniViewState viewState)
        {
            viewState.FlightAccelerationTarget = 0f;
            viewState.FlightWasFlying = true;
            viewState.FlightLastFrameTime = EditorApplication.timeSinceStartup;
        }

        /// <summary>
        /// 並進の適用を終了します。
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
            // WindowsはShiftを押したホイールを横方向として送ります。
            float standardDelta = current.shift && current.delta.y == 0f ? current.delta.x : current.delta.y;
            if (!OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                SceneView.CameraSettings camera = sceneView.cameraSettings;
                camera.speedNormalized -=
                    standardDelta * OmniNavigationMath.StandardFlightWheelSpeedNormalizedPerDelta;
                sceneView.ShowNotification(new GUIContent(
                    camera.speed.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) +
                    (camera.accelerationEnabled ? "x" : string.Empty)), 0.5);
                return;
            }

            // 速度を変えたことが分かるよう、Scene Viewにゲージを一定時間出します。
            viewState.FlightSpeedGaugeUntil = EditorApplication.timeSinceStartup + SpeedGaugeSeconds;
            viewState.FlightSpeedGaugeLatched = true;
            sceneView.Repaint();

            // 何も選択していないときは、Unity標準の飛行中ホイールと同じく標準の速度設定そのものを変えます
            // （SceneViewMotion.HandleScrollWheel: speedNormalized -= delta.y * 0.01）。
            if (Selection.activeObject == null)
            {
                sceneView.cameraSettings.speedNormalized -=
                    standardDelta * OmniNavigationMath.StandardFlightWheelSpeedNormalizedPerDelta;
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

        internal static string GetInputDiagnosticForTesting()
        {
            string views = string.Empty;
            foreach (HeldFlightState state in HeldInputs.Values)
            {
                views += $"[rmb={state.RmbHeld}, keys={state.Keys}, shift={state.ShiftHeld}, engaged={state.Engaged}, " +
                    $"arrow={state.ArrowFlight}, suspended={state.Suspended}]";
            }
            return $"views={views}, wantsFly={s_LastWantsFly}, applied={s_LastAppliedTranslation}, " +
                $"trackedViews={HeldInputs.Count}";
        }

        /// <summary>
        /// 押しているキーから移動の向きを求めます。反対向きのキーを両方押しているときは、標準と同じく
        /// 後から押した方へ動きます。2Dと正投影では、矢印の上下は標準と同じく画面の上下です。
        /// </summary>
        internal static Vector3 ComputeHeldFlightDirection(
            HeldFlightKeyMask keys, HeldFlightKeyMask lastPressed, bool planarArrows)
        {
            return new Vector3(
                Axis(HeldFlightKeyMask.Right | HeldFlightKeyMask.ArrowRight,
                    HeldFlightKeyMask.Left | HeldFlightKeyMask.ArrowLeft),
                Axis(HeldFlightKeyMask.Up | (planarArrows ? HeldFlightKeyMask.ArrowForward : 0),
                    HeldFlightKeyMask.Down | (planarArrows ? HeldFlightKeyMask.ArrowBackward : 0)),
                Axis(HeldFlightKeyMask.Forward | (planarArrows ? 0 : HeldFlightKeyMask.ArrowForward),
                    HeldFlightKeyMask.Backward | (planarArrows ? 0 : HeldFlightKeyMask.ArrowBackward)));

            float Axis(HeldFlightKeyMask positive, HeldFlightKeyMask negative)
            {
                bool plus = (keys & positive) != 0;
                bool minus = (keys & negative) != 0;
                if (plus && minus) return (lastPressed & positive) != 0 ? 1f : -1f;
                return plus ? 1f : minus ? -1f : 0f;
            }
        }

        /// <summary>後から押したキーを優先するため、同じ軸の反対向きを返します。</summary>
        private static HeldFlightKeyMask OppositeOf(HeldFlightKeyMask key) => key switch
        {
            HeldFlightKeyMask.Forward or HeldFlightKeyMask.ArrowForward =>
                HeldFlightKeyMask.Backward | HeldFlightKeyMask.ArrowBackward,
            HeldFlightKeyMask.Backward or HeldFlightKeyMask.ArrowBackward =>
                HeldFlightKeyMask.Forward | HeldFlightKeyMask.ArrowForward,
            HeldFlightKeyMask.Left or HeldFlightKeyMask.ArrowLeft =>
                HeldFlightKeyMask.Right | HeldFlightKeyMask.ArrowRight,
            HeldFlightKeyMask.Right or HeldFlightKeyMask.ArrowRight =>
                HeldFlightKeyMask.Left | HeldFlightKeyMask.ArrowLeft,
            HeldFlightKeyMask.Down => HeldFlightKeyMask.Up,
            HeldFlightKeyMask.Up => HeldFlightKeyMask.Down,
            _ => HeldFlightKeyMask.None,
        };

        private static Vector3 ResolveHeldDirection(SceneView sceneView, HeldFlightState held, bool overlayVisible)
        {
            if (!held.IsFlying) return Vector3.zero;
            bool planar = sceneView.in2DMode || sceneView.orthographic;
            // 重ね表示を出した正投影では、Pan / Dolly / Wheelを統一Routerが所有し、RMB+WASDでは動かしません。
            if (planar && overlayVisible && held.RmbHeld) return Vector3.zero;
            return ComputeHeldFlightDirection(held.Keys, held.LastPressed, planar);
        }

        /// <summary>このScene Viewで、RMBの視線・飛行の操作が続いているかを返します（状態は変更しません）。</summary>
        internal static bool IsRmbHeld(SceneView sceneView)
        {
            return sceneView != null &&
                HeldInputs.TryGetValue(sceneView, out HeldFlightState state) &&
                state.RmbHeld && !state.Suspended;
        }

        /// <summary>このScene Viewで、Omniが飛行の入力を持っているかを返します（状態は変更しません）。</summary>
        internal static bool OwnsFlight(SceneView sceneView)
        {
            return sceneView != null &&
                HeldInputs.TryGetValue(sceneView, out HeldFlightState state) &&
                (state.RmbHeld || state.ArrowFlight);
        }

        /// <summary>このScene Viewで、Omniが今受け取っている移動の向きです（状態は変更しません）。</summary>
        internal static bool TryGetHeldDirection(SceneView sceneView, out Vector3 localDirection)
        {
            localDirection = Vector3.zero;
            if (sceneView == null || !HeldInputs.TryGetValue(sceneView, out HeldFlightState held)) return false;
            localDirection = ResolveHeldDirection(
                sceneView, held, OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView));
            return localDirection != Vector3.zero;
        }

        private static bool IsEvent(Event current, EventType type)
        {
            return current.type == type || current.rawType == type;
        }

        private static bool TryResolveFlightKey(KeyCode keyCode, out HeldFlightKeyMask key)
        {
            if (s_FlightKeys == null)
            {
                s_FlightKeys = new Dictionary<KeyCode, HeldFlightKeyMask>();
                foreach ((string id, KeyCode fallback, HeldFlightKeyMask mask) in FlightShortcuts)
                {
                    KeyCode bound = fallback;
                    try
                    {
                        bound = KeyCode.None;
                        foreach (KeyCombination combination in
                                 ShortcutManager.instance.GetShortcutBinding(id).keyCombinationSequence)
                        {
                            bound = combination.keyCode;
                            break;
                        }
                    }
                    catch (ArgumentException)
                    {
                        // この版のUnityに無い名前なら、標準の割り当てを使う。
                        bound = fallback;
                    }
                    if (bound != KeyCode.None) s_FlightKeys[bound] = mask;
                }
            }

            return s_FlightKeys.TryGetValue(keyCode, out key);
        }

        /// <summary>1フレーム分の論理並進を計算し、正本へ適用します。</summary>
        private static bool ApplyFrameMovement(
            SceneView sceneView,
            OmniViewState viewState,
            HeldFlightState held,
            Vector3 direction,
            bool overlayVisible)
        {
            double now = EditorApplication.timeSinceStartup;
            double deltaTime = OmniNavigationMath.ResolveDeltaTime(
                now, viewState.FlightLastFrameTime, OmniEditorSettings.instance.FlightMaxFrameDeltaSeconds);
            // 時刻は入力がなくても更新し、アイドル時間を次の移動量へ持ち越さない。
            viewState.FlightLastFrameTime = now;
            bool moving = direction != Vector3.zero;
            if (!moving) viewState.FlightAccelerationTarget = 0f;
            if (!moving && !held.IsCoasting) return false;
            // 移動量が0のフレームでも、押している間は次のLayoutを呼ぶ。
            sceneView.Repaint();

            Omni.Logical.Scalar speed;
            if (!overlayVisible)
            {
                float target = 0f;
                if (moving)
                    ResolveStandardFlightSpeed(sceneView, viewState, held.ShiftHeld, deltaTime, true)
                        .TryToFloat(out target);
                Vector3 velocity = held.Ease(direction.normalized * target, sceneView.cameraSettings);
                direction = velocity;
                if (!Omni.Logical.Scalar.TryFromFloat(velocity.magnitude, out speed)) return false;
            }
            else if (Selection.activeObject == null)
            {
                // 何も選択していないときはUnity標準の飛行と同じ速度（標準の速度設定・Shift・加速）です。
                speed = ResolveStandardFlightSpeed(sceneView, viewState, held.ShiftHeld, deltaTime, true);
            }
            else
            {
                speed = ResolveFlightSpeed(sceneView, viewState);
                speed = ResolveShiftAdjustedSpeed(speed, held.ShiftHeld);
            }

            Omni.Logical.Vector3 translation = ComputeFlightTranslation(
                direction,
                sceneView.rotation,
                speed,
                deltaTime);

            // 選択対象があるときは、どれだけ速くても対象の見えている表面を通り抜けないようにします。
            // 速度はホイールで何倍にもなり、1フレームで対象を飛び越え得るためです。表面の手前で止まり、
            // 残りの移動は面に沿って滑らせます。
            if (overlayVisible &&
                translation != Omni.Logical.Vector3.Zero &&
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
            viewState.FlightSpeedGaugeLatched = overlayVisible;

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
        /// 重ね表示の切り替えやSceneの切り替えのとき、保持していた飛行の状態を捨てます。
        /// </summary>
        internal static void Cancel(SceneView sceneView, OmniViewState viewState)
        {
            if (viewState == null)
            {
                return;
            }

            viewState.FlightWasFlying = false;
            if (sceneView != null && HeldInputs.TryGetValue(sceneView, out HeldFlightState state))
            {
                EndGesture(state);
                HeldInputs.Remove(sceneView);
            }
        }

        private static void Dispose()
        {
            ReleaseAll();
            s_LastWantsFly = false;
            s_LastAppliedTranslation = false;
        }

        private sealed class HeldFlightState
        {
            internal bool RmbHeld;
            /// <summary>クリックではなく、視線か飛行の操作だと確定したか。</summary>
            internal bool Engaged;
            internal bool OwnsControl;
            internal bool NativeStarted;
            internal bool Suspended;
            internal bool SuppressMenu;
            internal bool ArrowRequested;
            internal bool ArrowFlight;
            internal HeldFlightKeyMask Keys;
            internal HeldFlightKeyMask LastPressed;
            internal bool ShiftHeld;
            private AnimVector3 m_Velocity;

            internal bool IsFlying => !Suspended && (RmbHeld || ArrowFlight);

            internal bool IsCoasting => m_Velocity != null && (m_Velocity.isAnimating || m_Velocity.value != Vector3.zero);

            /// <summary>標準と同じ部品と設定で、速度の変化をなめらかにします。</summary>
            internal Vector3 Ease(Vector3 target, SceneView.CameraSettings settings)
            {
                m_Velocity ??= new AnimVector3(Vector3.zero);
                if (settings.easingEnabled)
                {
                    m_Velocity.speed = 1f / settings.easingDuration;
                    m_Velocity.target = target;
                }
                else
                {
                    m_Velocity.value = target;
                }
                return m_Velocity.value;
            }
        }
    }
}

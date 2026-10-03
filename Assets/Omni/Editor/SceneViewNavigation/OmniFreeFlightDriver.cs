using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Diagnostics;
using Omni.Editor.State;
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
                UpdateSpeedStep(viewState, current);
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
            viewState.FlightWasFlying = false;
        }

        /// <summary>ホイールによる速度段の変更を処理し、イベントを消費します。</summary>
        private static void UpdateSpeedStep(OmniViewState viewState, Event current)
        {
            current.Use();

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
                return false;
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            double deltaTime = OmniNavigationMath.ResolveDeltaTime(
                now, previous, settings.FlightMaxFrameDeltaSeconds);
            viewState.FlightLastFrameTime = now;

            Omni.Logical.Scalar speed = ResolveFlightSpeed(sceneView, viewState);
            speed = ResolveShiftAdjustedSpeed(speed, shiftHeld);
            Omni.Logical.Vector3 translation = ComputeFlightTranslation(
                inputSample.LocalDirection,
                sceneView.rotation,
                speed,
                deltaTime);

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
            OmniEditorSettings settings = OmniEditorSettings.instance;
            Omni.Logical.Scalar fallbackSpeed = settings.FlightSpeedBase;
            if (!(fallbackSpeed > Omni.Logical.Scalar.Zero))
            {
                return Omni.Logical.Scalar.Zero;
            }

            Omni.Logical.Scalar referenceDistance = ResolveSpeedReferenceDistance(
                sceneView, viewState, referenceIntervalSeconds);
            Omni.Logical.Scalar baseSpeed = OmniNavigationMath.ResolveAutoFlightSpeed(
                referenceDistance, settings.FlightAutoSpeedSeconds, fallbackSpeed);
            float multiplier = OmniNavigationMath.ResolveSpeedMultiplier(
                viewState.FlightSpeedStep, settings.FlightSpeedStepRatio);
            bool nothingSelected = Selection.activeObject == null;
            if (!Omni.Logical.Scalar.TryFromFloat(multiplier, out Omni.Logical.Scalar logicalMultiplier) ||
                !Omni.Logical.Scalar.TryMultiply(
                    baseSpeed, logicalMultiplier, out Omni.Logical.Scalar speed) ||
                !(speed > Omni.Logical.Scalar.Zero))
            {
                return OmniNavigationMath.ApplyUnselectedFlightSpeed(in fallbackSpeed, nothingSelected);
            }

            return OmniNavigationMath.ApplyUnselectedFlightSpeed(in speed, nothingSelected);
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

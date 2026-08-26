using System;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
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
    /// <b>回転には触れません。</b>Unity標準のRMB Lookをそのまま使います
    /// （<see cref="OmniSceneNavigationInputBridge"/>のdocのとおり、Unity 6のFly Modeキーは
    /// <c>Event.Use()</c>等では止められないため、そもそも横取りできません）。
    /// </para>
    /// <para>
    /// <b>Fly中かどうかは<c>UnityEditor.Tools.viewTool</c>で判定します。</b>RMBのDown/Upを
    /// <c>Event.current</c>で読む案は、WASDと同じ<c>CameraFlyModeContext</c>ショートカット機構の
    /// トリガーであるため、WASDと同様にEventへ届かない懸念があり採用しません。
    /// </para>
    /// <para>
    /// <b>並進は毎フレーム、正本からの再構築で置き換えます。</b>
    /// <see cref="SceneViewLogicalViewportController.TryTranslateLogicalCamera"/>を
    /// WASD入力の有無に関わらず<see cref="EventType.Layout"/>のたびに必ず呼びます。
    /// これにより<c>ApplyLogicalViewportPhysicalState</c>（物理ピボットの再構築）が
    /// 飛行中も毎フレーム走り、物理ピボットが常にfloat32の安全域に留まります
    /// （float32のulpが粗くなる領域まで一度も到達しないため、この経路由来の振動は
    /// 構造的に発生しません）。
    /// </para>
    /// <para>
    /// <b>回転由来のUnity側delta吸収（旧<c>rotationOnlyDelta</c>）は不要です。</b>正本
    /// （<see cref="ViewState.LogicalPivot"/>相当）は毎フレーム我々の計算した並進だけを積み、
    /// 物理ピボットは毎フレーム正本から作り直すため、Unity側のpivotの生の値を一切読み書きの
    /// 基準にしません。旧実装が持っていた<c>FlightAnchor</c>（前フレームの回転・距離・
    /// 書き込み済みpivotの記録）はこの設計では不要です。
    /// </para>
    /// </remarks>
    internal static class OmniFreeFlightDriver
    {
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
        /// 飛行中でこのクラスが正本を書き換えた場合はtrue。呼び出し側
        /// （<see cref="SceneViewLogicalViewportController"/>）はこのフレームの標準の
        /// 差分吸収をスキップしてください。
        /// </returns>
        internal static bool TryDrive(SceneView sceneView, OmniViewState viewState)
        {
            if (sceneView == null || viewState == null)
            {
                return false;
            }

            // Native速度の抑止は、マウス位置とは無関係にTools.viewToolだけで生死を決めます。
            // Tools.viewToolは一度でもRMBフライトを使うと、以後アイドルでも
            // ViewTool.FPSのまま固定されるUnityの既知の挙動です（Panと同型、
            // unity-scene-view-pan-internalsの調査でPanについては確認済み）。
            //
            // 以前は下のwantsFly（マウスがこのScene View上にあるかまで見る）で抑止の生死も
            // 一緒に決めていました。マウスがHierarchy等Scene View外へ出ただけでwantsFlyが
            // falseへ倒れ、抑止解除(Restore)が呼ばれてUnity純正の速度が非ゼロへ戻る一方、
            // Tools.viewToolはFPSのまま残るため、Unity純正のFPS分岐がユーザー入力なしに
            // pivotへ書き込み続け、固定小数点の正本が1フレームごとに数百万m規模で
            // 暴走していました（実機で確認済み。Stable without input/Move within bound
            // 不変条件が検出していた不具合の直接原因）。
            //
            // 毎フレーム掛け直すのも同じ理由です。SceneViewMotion.HandleScrollWheel
            // （飛行中のホイール）とSceneViewCameraWindow.Draw（カメラ設定ポップアップ）が
            // set_speedを呼んで抑止を壊すため、一度書いて終わりにはできません。
            bool viewToolIsFly = Tools.viewTool == ViewTool.FPS;
            if (viewToolIsFly)
            {
                OmniNativeFlySuppressor.Suppress(sceneView);
                viewState.NativeFlySuppressed = true;
            }
            else if (viewState.NativeFlySuppressed)
            {
                OmniNativeFlySuppressor.Restore(sceneView);
                viewState.NativeFlySuppressed = false;
            }

            // Orthographicは対象外です。Pan / Dolly / Wheelは統一Routerが所有し、
            // 直交投影中にRMB+WASDの自由飛行へ切り替える必要はありません。
            bool perspectiveEligible = sceneView.camera != null && !sceneView.camera.orthographic;
            if (!perspectiveEligible)
            {
                if (viewState.FlightWasFlying)
                {
                    EndFlight(viewState);
                }

                return false;
            }

            bool wantsFly = viewToolIsFly && SceneView.mouseOverWindow == sceneView;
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
                return false;
            }

            Event current = Event.current;
            EventType type = current != null ? current.type : EventType.Ignore;

            if (current != null && type == EventType.ScrollWheel)
            {
                UpdateSpeedStep(viewState, current);
            }

            if (type == EventType.Layout)
            {
                ApplyFrameMovement(sceneView, viewState);
            }

            return true;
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

        /// <summary>1フレーム分の論理並進を計算し、正本へ適用します。</summary>
        private static void ApplyFrameMovement(SceneView sceneView, OmniViewState viewState)
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            double now = EditorApplication.timeSinceStartup;
            double deltaTime = OmniNavigationMath.ResolveDeltaTime(
                now, viewState.FlightLastFrameTime, settings.FlightMaxFrameDeltaSeconds);
            viewState.FlightLastFrameTime = now;

            LogicalVector3 translation = LogicalVector3.Zero;
            if (OmniSceneNavigationInputBridge.TryGetInputVector(out Vector3 localDirectionUnity))
            {
                LogicalScalar speed = ResolveFlightSpeed(sceneView, viewState);
                translation = ComputeFlightTranslation(
                    localDirectionUnity, sceneView.rotation, speed, deltaTime);
            }

            // 0移動でも正本から物理pivotを再構築し、float安全域へ留め続けます。
            SceneViewLogicalViewportController.TryTranslateLogicalCamera(sceneView, translation);
        }

        /// <summary>
        /// 現在の自由飛行速度をLogical速度(m/s)として求めます。
        /// </summary>
        internal static LogicalScalar ResolveFlightSpeed(SceneView sceneView, OmniViewState viewState)
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            LogicalScalar fallbackSpeed = settings.FlightSpeedBase;
            if (!(fallbackSpeed > LogicalScalar.Zero))
            {
                return LogicalScalar.Zero;
            }

            LogicalScalar referenceDistance = ResolveSpeedReferenceDistance(sceneView);
            LogicalScalar baseSpeed = OmniNavigationMath.ResolveAutoFlightSpeed(
                referenceDistance, settings.FlightAutoSpeedSeconds, fallbackSpeed);
            float multiplier = OmniNavigationMath.ResolveSpeedMultiplier(
                viewState.FlightSpeedStep, settings.FlightSpeedStepRatio);
            if (!LogicalScalar.TryFromFloat(multiplier, out LogicalScalar logicalMultiplier) ||
                !LogicalScalar.TryMultiply(
                    baseSpeed, logicalMultiplier, out LogicalScalar speed) ||
                !(speed > LogicalScalar.Zero))
            {
                return fallbackSpeed;
            }

            return speed;
        }

        /// <summary>
        /// 基準速度の算出に使う距離を、選択対象の表面までのLogical距離として求めます。
        /// </summary>
        private static LogicalScalar ResolveSpeedReferenceDistance(SceneView sceneView)
        {
            if (OmniApproachDriver.TryResolveApproachFocus(
                    Selection.activeGameObject, out LogicalPosition3 focus, out LogicalScalar radius) &&
                SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    sceneView, out LogicalPosition3 eye) &&
                LogicalPosition3.TryDifference(focus, eye, out LogicalVector3 toFocus) &&
                LogicalVector3.TryLength(toFocus, out LogicalScalar centreDistance) &&
                LogicalScalar.TrySubtract(
                    centreDistance, radius, out LogicalScalar surfaceDistance) &&
                surfaceDistance > LogicalScalar.Zero)
            {
                return surfaceDistance;
            }

            return LogicalScalar.TryFromFloat(
                sceneView.cameraDistance, out LogicalScalar cameraDistance) &&
                cameraDistance > LogicalScalar.Zero
                ? cameraDistance
                : LogicalScalar.Zero;
        }

        /// <summary>
        /// Unity入力方向・回転・Logical速度・経過秒から、1フレーム分のLogical並進量を求めます。
        /// </summary>
        /// <remarks>
        /// 入力方向と回転はUnity境界のfloat、経過秒だけは時間としてdoubleです。
        /// </remarks>
        internal static LogicalVector3 ComputeFlightTranslation(
            Vector3 localDirectionUnity,
            Quaternion rotation,
            in LogicalScalar speed,
            double deltaTime)
        {
            if (localDirectionUnity == Vector3.zero || !(speed > LogicalScalar.Zero) ||
                !double.IsFinite(deltaTime) || !(deltaTime > 0d))
            {
                return LogicalVector3.Zero;
            }

            Vector3 worldDirectionUnity = rotation * localDirectionUnity.normalized;
            return LogicalVector3.TryFromFloat3(
                    new float3(
                        worldDirectionUnity.x,
                        worldDirectionUnity.y,
                        worldDirectionUnity.z),
                    out LogicalVector3 logicalDirection) &&
                LogicalScalar.TryFromFloat(
                    (float)deltaTime, out LogicalScalar logicalDeltaTime) &&
                LogicalScalar.TryMultiply(
                    speed, logicalDeltaTime, out LogicalScalar magnitude) &&
                LogicalVector3.TryScale(
                    logicalDirection, magnitude, out LogicalVector3 translation)
                ? translation
                : LogicalVector3.Zero;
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
        }

        private static void Dispose()
        {
            OmniNativeFlySuppressor.RestoreAll();
        }
    }
}

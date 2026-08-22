using System;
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

            // Orthographicは対象外です。OrthoSceneViewDriverがホイールでsceneView.pivotを
            // 加算しており、飛行中は標準の差分吸収を丸ごとスキップするため、その加算を
            // 取りこぼします。直交投影は別途扱います。
            bool perspectiveEligible = sceneView.camera != null && !sceneView.camera.orthographic;
            if (!perspectiveEligible)
            {
                if (viewState.FlightWasFlying)
                {
                    EndFlight(sceneView, viewState);
                }

                return false;
            }

            bool wantsFly = Tools.viewTool == ViewTool.FPS && SceneView.mouseOverWindow == sceneView;
            if (wantsFly && !viewState.FlightWasFlying)
            {
                BeginFlight(sceneView, viewState);
            }
            else if (!wantsFly && viewState.FlightWasFlying)
            {
                EndFlight(sceneView, viewState);
            }

            if (!wantsFly)
            {
                return false;
            }

            // 毎フレーム掛け直します。SceneViewMotion.HandleScrollWheel（飛行中のホイール）と
            // SceneViewCameraWindow.Draw（カメラ設定ポップアップ）がset_speedを呼んで
            // 抑止を壊すため、一度書いて終わりにはできません。
            OmniNativeFlySuppressor.Suppress(sceneView);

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

        private static void BeginFlight(SceneView sceneView, OmniViewState viewState)
        {
            viewState.FlightWasFlying = true;
            viewState.FlightLastFrameTime = EditorApplication.timeSinceStartup;
            OmniNativeFlySuppressor.Suppress(sceneView);
        }

        private static void EndFlight(SceneView sceneView, OmniViewState viewState)
        {
            // 抑止を掛けた当人が必ず戻します。掛ける側と戻す側を別クラスへ分けると、
            // 片方だけが呼ばれる経路が生まれます（OmniNavigationLifecycleのdoc参照）。
            OmniNativeFlySuppressor.Restore(sceneView);
            viewState.FlightWasFlying = false;
        }

        /// <summary>
        /// ホイールによる速度段の変更を処理します。イベントを消費します。
        /// </summary>
        /// <remarks>
        /// Unity標準のホイール処理（<c>SceneViewMotion.HandleScrollWheel</c>）は飛行中の
        /// カメラ速度を変更するだけで、その値は<see cref="OmniNativeFlySuppressor"/>が
        /// 毎フレーム打ち消しているため、横取りしても既存操作を壊しません。
        /// </remarks>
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
            for (int i = 0; i < Math.Abs(steps); i++)
            {
                step = OmniNavigationMath.AdvanceSpeedStep(
                    step, faster, slower, settings.FlightSpeedStepRatio);
            }

            viewState.FlightSpeedStep = step;
        }

        /// <summary>
        /// 1フレーム分の並進を計算し、正本へ適用します。WASD入力が無くても必ず呼びます。
        /// </summary>
        private static void ApplyFrameMovement(SceneView sceneView, OmniViewState viewState)
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;
            double now = EditorApplication.timeSinceStartup;
            double deltaTime = OmniNavigationMath.ResolveDeltaTime(
                now, viewState.FlightLastFrameTime, settings.FlightMaxFrameDeltaSeconds);
            viewState.FlightLastFrameTime = now;

            double3 translation = double3.zero;
            if (OmniSceneNavigationInputBridge.TryGetInputVector(out Vector3 localDirectionUnity))
            {
                double speed = settings.FlightSpeedBase * OmniNavigationMath.ResolveSpeedMultiplier(
                    viewState.FlightSpeedStep, settings.FlightSpeedStepRatio);
                translation = ComputeFlightTranslation(
                    localDirectionUnity, sceneView.rotation, speed, deltaTime);
            }

            // 移動量が0でも必ず呼びます。ApplyLogicalViewportPhysicalStateを毎フレーム
            // 走らせることが、この設計の核心（物理ピボットをfloat32の安全域に留め続ける）です。
            SceneViewLogicalViewportController.TryTranslateLogicalCamera(sceneView, translation);
        }

        /// <summary>
        /// カメラローカルの入力ベクトル・現在の向き・速度・経過秒から、1フレーム分の
        /// 論理並進量を求める純粋な計算です。
        /// </summary>
        /// <remarks>
        /// <c>SceneView</c>/リフレクションへ触れないため、EditModeテストで直接検証できます。
        /// 距離・Hit判定には一切依存しません（「速度が勝手に変わること自体」への回答）。
        /// </remarks>
        internal static double3 ComputeFlightTranslation(
            Vector3 localDirectionUnity, Quaternion rotation, double speed, double deltaTime)
        {
            if (localDirectionUnity == Vector3.zero || !double.IsFinite(speed) || speed <= 0.0 ||
                !double.IsFinite(deltaTime) || deltaTime <= 0.0)
            {
                return double3.zero;
            }

            Vector3 worldDirectionUnity = rotation * localDirectionUnity.normalized;
            double magnitude = speed * deltaTime;
            return new double3(
                worldDirectionUnity.x, worldDirectionUnity.y, worldDirectionUnity.z) * magnitude;
        }

        private static void Dispose()
        {
            OmniNativeFlySuppressor.RestoreAll();
        }
    }
}

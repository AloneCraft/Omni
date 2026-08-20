using System.Collections.Generic;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// 段階0: Unity標準Fly Navigationの並進をNavigation Scale基準の並進へ置き換えます。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>回転には触れません。</b>仕様上、視点回転の感度はNavigation Scaleに依存させず一定に
    /// 保つ必要がありますが、Unity標準のRMB Lookは元々スケールに依存しないので、そのまま
    /// 使います（<see cref="OmniSceneNavigationInputBridge"/>のdocが明記するとおり、Unity 6の
    /// Fly Modeは<c>Event.Use()</c>等では止められないため、そもそも横取りできません）。
    /// </para>
    /// <para>
    /// <b>Fly中かどうかは<c>UnityEditor.Tools.viewTool</c>で判定します。</b>RMBのDown/Upを
    /// <c>Event.current</c>で読む案は、WASDと同じ<c>CameraFlyModeContext</c>ショートカット機構の
    /// トリガーであるため、WASDと同様にEventへ届かない懸念があり採用しません。
    /// <c>Tools.viewTool</c>はUnity自身がFPS Fly Navigation中に<c>ViewTool.FPS</c>を設定する
    /// public APIで、Eventの到達性に依存しません。複数Scene View環境で「どのビューが実際に
    /// フライ中か」を絞り込むため、<c>SceneView.mouseOverWindow == sceneView</c>を併用します。
    /// </para>
    /// <para>
    /// <b>並進は毎フレーム、正本からの再構築で置き換えます。</b>duringSceneGuiが呼ばれる時点で、
    /// Unity標準のFly Navigation（回転＋並進の両方）は既に<c>sceneView.pivot</c>へ反映済みです。
    /// 直前フレームからの回転変化だけがピボットへ与えたはずの量（<c>rotationDelta</c>）を
    /// <see cref="SceneViewCameraSyncMath.ComputePivotOffset"/>の差分として計算し、
    /// Navigation Scale基準の独自並進（<c>ourTranslation</c>）とあわせて
    /// <see cref="SceneViewLogicalViewportController.TryApplyFlightTranslation"/>へ渡します。
    /// 同メソッドは<c>sceneView.pivot</c>の現在値（Unityの並進が乗った値）を一切読まず、
    /// 論理ピボットの正本へ加算してから毎回組み直すため、Unity標準の並進はそもそも結果へ
    /// 混ざりません（「打ち消す」のではなく「最初から採用しない」）。
    /// </para>
    /// <para>
    /// <b>回転・距離の基準は自前で追跡します。</b>
    /// <see cref="SceneViewLogicalViewportController"/>の<c>ViewportState.Rotation</c>等は
    /// privateで読めないため、Fly中だけ有効な独自のスナップショット（<see cref="FlightAnchor"/>）を
    /// このクラス自身が持ちます。
    /// </para>
    /// </remarks>
    internal static class OmniNavigationDriver
    {
        private sealed class FlightAnchor
        {
            internal Quaternion LastRotation;
            internal float LastDistance;

            /// <summary>
            /// 前フレームに<see cref="SceneViewLogicalViewportController.TryApplyFlightTranslation"/>が
            /// 書き終えた直後の<c>sceneView.pivot</c>です。
            /// </summary>
            /// <remarks>
            /// これと今フレームの<c>sceneView.pivot</c>の差から回転由来の分を引けば、
            /// Unity標準の飛行がどれだけ漏れているかを実測できます
            /// （<see cref="OmniNativeFlySuppressor"/>が効いていれば0になります）。
            /// </remarks>
            internal Vector3 LastWrittenPivot;
        }

        /// <summary>Domain Reload明け等で異常に大きくならないよう、フレーム時間の上限を秒で定めます。</summary>
        private const double MaximumFrameDeltaSeconds = 0.25;

        private static readonly Dictionary<EntityId, FlightAnchor> s_Anchors = new();

        static OmniNavigationDriver()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.quitting -= Dispose;
            EditorApplication.quitting += Dispose;
        }

        /// <summary>
        /// このScene Viewのナビゲーションを1回ぶん処理します。
        /// </summary>
        /// <returns>
        /// Fly Navigation中でこのクラスがピボットを書き換えた場合はtrue。呼び出し側
        /// （<see cref="SceneViewLogicalViewportController"/>）はこのフレームの標準の
        /// 差分吸収をスキップしてください。
        /// </returns>
        internal static bool TryDrive(SceneView sceneView, OmniViewState viewState)
        {
            if (sceneView == null || viewState == null)
            {
                return false;
            }

            OmniNavigationState navigation = viewState.Navigation;
            Event current = Event.current;
            EventType type = current != null ? current.type : EventType.Ignore;

            bool perspectiveEligible =
                sceneView.camera != null && !sceneView.camera.orthographic;

            if (!OmniEditorSettings.instance.NavigationEnabled || !perspectiveEligible)
            {
                if (navigation.IsFlying)
                {
                    EndFlight(sceneView, navigation);
                }

                return false;
            }

            UpdateFlyState(sceneView, navigation);

            if (!navigation.IsFlying)
            {
                return false;
            }

            // 毎回書き戻します。SceneViewMotion.HandleScrollWheel（飛行中のホイール）と
            // SceneViewCameraWindow.Draw（カメラ設定ポップアップ）がset_speedを呼んで
            // 抑止を壊すため、一度書いて終わりにはできません。
            OmniNativeFlySuppressor.Suppress(sceneView);

            if (type == EventType.Layout)
            {
                navigation.AdvanceFrameClock(
                    EditorApplication.timeSinceStartup, MaximumFrameDeltaSeconds);
                ApplyFrameMovement(sceneView, navigation);
            }

            return true;
        }

        /// <summary>
        /// Unity自身がFPS Fly Navigation中に設定する<c>Tools.viewTool</c>でFly状態を判定します。
        /// </summary>
        private static void UpdateFlyState(SceneView sceneView, OmniNavigationState navigation)
        {
            bool wantsFly =
                Tools.viewTool == ViewTool.FPS && SceneView.mouseOverWindow == sceneView;

            if (wantsFly && !navigation.IsFlying)
            {
                BeginFlight(sceneView, navigation);
            }
            else if (!wantsFly && navigation.IsFlying)
            {
                EndFlight(sceneView, navigation);
            }
        }

        private static void BeginFlight(SceneView sceneView, OmniNavigationState navigation)
        {
            Vector3 eulerAngles = sceneView.rotation.eulerAngles;
            navigation.BeginFly(eulerAngles.y, eulerAngles.x);

            EntityId id = sceneView.GetEntityId();
            s_Anchors[id] = new FlightAnchor
            {
                LastRotation = sceneView.rotation,
                LastDistance = sceneView.cameraDistance,
                LastWrittenPivot = sceneView.pivot,
            };

            OmniNativeFlySuppressor.Suppress(sceneView);
        }

        private static void EndFlight(SceneView sceneView, OmniNavigationState navigation)
        {
            // 抑止を掛けた当人が必ず戻します。OmniNavigationLifecycleのdocが明記するとおり、
            // 掴む側と離す側を別クラスへ分けると片方だけ呼ばれる経路が生まれます。
            OmniNativeFlySuppressor.Restore(sceneView);
            navigation.EndFly();
            s_Anchors.Remove(sceneView.GetEntityId());
        }

        private static void ApplyFrameMovement(SceneView sceneView, OmniNavigationState navigation)
        {
            EntityId id = sceneView.GetEntityId();
            if (!s_Anchors.TryGetValue(id, out FlightAnchor anchor))
            {
                anchor = new FlightAnchor
                {
                    LastRotation = sceneView.rotation,
                    LastDistance = sceneView.cameraDistance,
                    LastWrittenPivot = sceneView.pivot,
                };
                s_Anchors[id] = anchor;
            }

            Quaternion currentRotation = sceneView.rotation;
            float currentDistance = sceneView.cameraDistance;

            Vector3 rotationDeltaUnity =
                SceneViewCameraSyncMath.ComputePivotOffset(currentRotation, currentDistance) -
                SceneViewCameraSyncMath.ComputePivotOffset(anchor.LastRotation, anchor.LastDistance);
            double3 rotationOnlyDelta =
                new double3(rotationDeltaUnity.x, rotationDeltaUnity.y, rotationDeltaUnity.z);

            // 前フレームに書いた値からの差のうち、回転で説明できない分がUnity標準の飛行の漏れです。
            // 抑止が効いていれば0になります。ここで測っておくとOverlayで目視確認できます。
            Vector3 nativeLeak = sceneView.pivot - anchor.LastWrittenPivot - rotationDeltaUnity;

            bool hasOwnTranslation =
                TryComputeOwnTranslation(sceneView, navigation, out double3 ownTranslation);
            if (!hasOwnTranslation)
            {
                ownTranslation = double3.zero;
            }

            SceneViewLogicalViewportController.TryApplyFlightTranslation(
                sceneView, rotationOnlyDelta, ownTranslation);

            double frameDeltaTime = navigation.FrameDeltaTime;
            double appliedSpeed = 0.0;
            double leakSpeed = 0.0;
            if (frameDeltaTime > 0.0)
            {
                if (hasOwnTranslation)
                {
                    appliedSpeed = math.length(ownTranslation) / frameDeltaTime;
                }

                leakSpeed = nativeLeak.magnitude / frameDeltaTime;
            }

            navigation.SetLastAppliedSpeed(appliedSpeed);
            navigation.SetLastNativeLeakSpeed(leakSpeed);

            anchor.LastRotation = currentRotation;
            anchor.LastDistance = currentDistance;
            anchor.LastWrittenPivot = sceneView.pivot;
        }

        /// <summary>
        /// WASD由来の独自並進を計算します。
        /// </summary>
        /// <remarks>
        /// WASDの押下状態は自前で読みません。<see cref="OmniSceneNavigationInputBridge"/>のdocの
        /// とおり、Unity 6のFly Modeキーはショートカット経由でEventに乗らないため、Unityが既に
        /// 算出した<c>currentInputVector</c>（カメラローカル、X=右・Y=上・Z=前）を読みます。
        /// キー割り当てをユーザーが変更していても自動的に追従する利点もあります。
        /// </remarks>
        private static bool TryComputeOwnTranslation(
            SceneView sceneView, OmniNavigationState navigation, out double3 translation)
        {
            translation = double3.zero;

            if (!OmniSceneNavigationInputBridge.TryGetInputVector(out Vector3 localDirectionUnity) ||
                localDirectionUnity == Vector3.zero)
            {
                return false;
            }

            Vector3 worldDirectionUnity = sceneView.rotation * localDirectionUnity.normalized;
            double3 worldDirection = new double3(
                worldDirectionUnity.x, worldDirectionUnity.y, worldDirectionUnity.z);

            OmniEditorSettings settings = OmniEditorSettings.instance;
            double speedMultiplier = navigation.ResolveSpeedMultiplier(settings.NavigationSpeedStepRatio);

            if (!OmniNavigationMath.TryResolveScaledDirection(
                    worldDirection, double3.zero, false,
                    navigation.Current, navigation.Current, out double3 scaledDirection))
            {
                return false;
            }

            return OmniNavigationMath.TryResolveFrameTranslation(
                scaledDirection, settings.NavigationSpeedRatio, speedMultiplier,
                1.0, navigation.FrameDeltaTime, out translation);
        }

        private static void Dispose()
        {
            OmniNativeFlySuppressor.RestoreAll();
            s_Anchors.Clear();
        }
    }
}

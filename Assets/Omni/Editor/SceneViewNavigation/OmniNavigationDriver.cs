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

        /// <summary>
        /// 現在押されている速度変更キーです。オートリピートで多段進むのを防ぎます。
        /// </summary>
        /// <remarks>
        /// Scene View 単位ではなく静的に持ちます。物理的なキーボードは1つしかなく、
        /// 押下状態はビューごとに分かれないためです。
        /// </remarks>
        private static KeyCode s_SpeedKeyHeld = KeyCode.None;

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

            // Orthographicは対象外です。OrthoSceneViewDriverがホイールで
            // sceneView.pivotを加算しており（OrthoSceneViewDriver.cs:127）、飛行中は
            // 標準の差分吸収を丸ごとスキップするため、その加算を取りこぼします。
            // 直交投影のNavigation Scaleは別途扱います。
            bool perspectiveEligible =
                sceneView.camera != null && !sceneView.camera.orthographic;

            if (!perspectiveEligible || !OmniEditorSettings.instance.NavigationEnabled)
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

            UpdateSpeedStep(navigation, current, type);

            if (type == EventType.Layout)
            {
                navigation.AdvanceFrameClock(
                    EditorApplication.timeSinceStartup, MaximumFrameDeltaSeconds);
                UpdateCurrentScale(sceneView, viewState, navigation);
                ApplyFrameMovement(sceneView, navigation);
            }

            OmniFlyCrosshair.Draw(sceneView, navigation);

            return true;
        }

        /// <summary>
        /// 今フレームのNavigation Scaleを決めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Perspectiveは画面中央Rayが捉えた表面までの論理距離</b>を即時反映します。
        /// 平滑化しません。小さい物体が一瞬中央に入った場合もCurrentの更新自体は遅らせない、
        /// というのが仕様です（接近判定用の平滑化は<c>SmoothedLog</c>が別に持ちます）。
        /// </para>
        /// <para>
        /// <b>Hitが無いときはCurrentを変更しません。</b>移動時間や移動距離による自動拡大も
        /// 行いません。何もない空間ではスケールが勝手に変わらないことが、この機能の
        /// 「同じ操作感」という目的そのものだからです。
        /// </para>
        /// <para>
        /// <b>接近アンカーもここで維持します。</b>アンカーが未設定ならHit距離をそのまま採用し、
        /// 既存のアンカーを一定倍率（<see cref="ReanchorGrowthFactor"/>）を超えて上回った場合だけ
        /// 再アンカーします。表面の凹凸等による小さな増減で毎フレーム再アンカーされると、
        /// 「接近開始時点の距離を基準に一定秒数で寄り切る」という
        /// <see cref="OmniNavigationMath.TryResolveApproachRate"/>の前提が壊れるためです。
        /// </para>
        /// </remarks>
        private static void UpdateCurrentScale(
            SceneView sceneView, OmniViewState viewState, OmniNavigationState navigation)
        {
            bool hasHit = OmniSurfaceRaycast.TryRaycastCentre(sceneView, viewState, out SurfaceHit hit);
            navigation.SetCentreHit(hasHit, hit.TargetName, hit.Kind, hit.CandidateCount);
            if (!hasHit)
            {
                return;
            }

            navigation.SetCurrentFromSurface(hit.Distance);

            double anchor = navigation.ApproachAnchorDistance;
            if (anchor <= 0.0 || hit.Distance > anchor * ReanchorGrowthFactor)
            {
                navigation.SetApproachAnchorDistance(hit.Distance);
            }
        }

        /// <summary>
        /// 接近アンカーを再設定する、Hit距離のアンカーに対する増加倍率です。
        /// </summary>
        /// <remarks>
        /// 表面の凹凸で中央Rayの当たり点が前後するだけの小さな増加では再アンカーせず、
        /// 別の遠い対象へ視点を切り替えたと判断できる大きな増加のときだけ再アンカーします。
        /// </remarks>
        private const double ReanchorGrowthFactor = 1.5;

        /// <summary>
        /// Z / C による速度倍率の段送りを処理します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Z / C は<c>Event</c>に届きます。</b>WASD と違いショートカットに割り当てられて
        /// いないためです（WASD が届かない理由は<see cref="OmniSceneNavigationInputBridge"/>の
        /// doc を参照）。届かない環境では倍率が変わらないだけで、他の挙動は壊れません。
        /// </para>
        /// <para>
        /// <b>KeyDown だけを見て、1回につき1段だけ進めます。</b>OS のオートリピートは
        /// <c>KeyDown</c> を連続で送ってくるので、押しっぱなしで倍率が走り続けないよう
        /// <c>Event.current.keyCode</c> の立ち上がりを自前で覚えます。
        /// </para>
        /// <para>
        /// <b>イベントは消費しません（<c>Use()</c>しません）。</b>Z / C に別のショートカットが
        /// 割り当てられている可能性があり、こちらが横取りすると既存の操作を壊します。
        /// 速度倍率は表示だけの副作用なので、共存させる方が安全です。
        /// </para>
        /// </remarks>
        private static void UpdateSpeedStep(
            OmniNavigationState navigation, Event current, EventType type)
        {
            if (current == null)
            {
                return;
            }

            if (type == EventType.KeyUp)
            {
                if (current.keyCode == KeyCode.C || current.keyCode == KeyCode.Z)
                {
                    s_SpeedKeyHeld = KeyCode.None;
                }

                return;
            }

            if (type != EventType.KeyDown)
            {
                return;
            }

            KeyCode key = current.keyCode;
            if (key != KeyCode.C && key != KeyCode.Z)
            {
                return;
            }

            // オートリピートで同じキーが連続して届いても、離すまでは1段のままにします。
            if (s_SpeedKeyHeld == key)
            {
                return;
            }

            s_SpeedKeyHeld = key;
            navigation.AdvanceSpeedStep(
                key == KeyCode.C, key == KeyCode.Z,
                OmniEditorSettings.instance.NavigationSpeedStepRatio);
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
            s_SpeedKeyHeld = KeyCode.None;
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
            double speedRatio = ResolveEffectiveSpeedRatio(navigation, settings);

            if (!OmniNavigationMath.TryResolveScaledDirection(
                    worldDirection, double3.zero, false,
                    navigation.Current, navigation.Current, out double3 scaledDirection))
            {
                return false;
            }

            return OmniNavigationMath.TryResolveFrameTranslation(
                scaledDirection, speedRatio, speedMultiplier,
                1.0, navigation.FrameDeltaTime, out translation);
        }

        /// <summary>
        /// 速度式の比率項を求めます。接近アンカーが有効ならそこから逆算した係数を、
        /// 無ければ固定の<see cref="OmniEditorSettings.NavigationSpeedRatio"/>を使います。
        /// </summary>
        /// <remarks>
        /// Z/Cの倍率（<see cref="OmniNavigationState.ResolveSpeedMultiplier"/>）はどちらの場合も
        /// 別途そのまま乗算されるため、自動計算された基準速度に対する追加の手動調整として
        /// 引き続き機能します。
        /// </remarks>
        private static double ResolveEffectiveSpeedRatio(
            OmniNavigationState navigation, OmniEditorSettings settings)
        {
            if (OmniNavigationMath.TryResolveApproachRate(
                    navigation.ApproachAnchorDistance,
                    settings.NavigationApproachTargetResidualMetres,
                    settings.NavigationApproachTargetSeconds,
                    out double rate))
            {
                return rate;
            }

            return settings.NavigationSpeedRatio;
        }

        private static void Dispose()
        {
            OmniNativeFlySuppressor.RestoreAll();
            s_SpeedKeyHeld = KeyCode.None;
            s_Anchors.Clear();
        }
    }
}

using Omni.Editor.Viewport;
using System.Collections;
using Omni.Editor.State;
using Omni.Editor.Overlay;
using Omni;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewRadial
{
    /// <summary>
    /// Scene View 描画時のワープ元を <see cref="RadialGlobalRenderSystem"/> へ供給します。
    /// <para>
    /// 選択したRadialCameraから設定を毎描画で読みます。探索時はScene Viewごとの
    /// 隠しアンカーをワープ中心にし、観察時は選択した実カメラをワープ中心にします。
    /// 設定元が未選択または失効している場合はUnity標準描画へ戻します。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class RadialGlobalEditorDriver
    {
        static RadialGlobalEditorDriver()
        {
            RadialGlobalRenderSystem.SceneViewDriverProvider = ResolveDriver;
            RadialGlobalRenderSystem.SceneViewContextProvider =
                Omni.Logical.SceneViewViewportController.ResolveRenderContext;
            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider =
                OmniEditorSpatialBoundary.ResolveProjectionFarRequirement;
            RadialGlobalRenderSystem.EffectiveProjectionSink =
                OmniEditorSpatialBoundary.RecordEffectiveProjection;
            ExternalDrawPaths.StandardComparisonProvider = DrawsStandardComparison;
        }

        // 外部描画経路（Earth2 の地表など）に、変形前を Shading で描くよう頼むか。Omni の変形前の代わりの物（LinearReferenceMeshRenderer）と同じ条件です。
        private static bool DrawsStandardComparison(Camera camera)
        {
            if (!TryResolveSceneView(camera, out SceneView sceneView))
                return false;
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            return state != null && !state.OverlayHidden && state.IsRadialSceneViewActive &&
                !state.ExploreFromSceneView &&
                state.StandardDisplayMode == OmniMeshDisplayMode.Shading &&
                Omni.Logical.WarpCameraSelection.ResolveRadialCamera(state) != null;
        }

        private static RadialWarpSource ResolveDriver(Camera camera)
        {
            if (camera == null || camera.cameraType != CameraType.SceneView)
                return RadialWarpSource.None;

            // Play 中は Game カメラと Scene View が同一フレーム内で両方描画されるため、
            // カメラ非依存グローバルである Renderer.forceRenderingOff を Scene View が触ると
            // Game View の描画を壊しうる。Scene View はカメラ単位にスコープされる
            // cullingMatrix だけを使い、シェルカリングは実カメラ（RadialCamera を自身に持つ側）へ譲る。
            // ※ 以前はここで Application.isPlaying を見て丸ごと return しており、Play 中だけ
            //    UI（放射レンダリング/基準カメラ）と実際の描画が乖離していた。ガードを戻さないこと。
            bool allowShellCulling = !Application.isPlaying;

            if (!TryResolveSceneView(camera, out SceneView sceneView))
                return RadialWarpSource.None;

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state == null) return RadialWarpSource.None;

            // Omniオーバーレイを非表示にした間はUnity標準描画へ戻す。設定元と探索状態は
            // 書き換えないため、再表示すると直前の
            // 対数レンダリング設定へそのまま復帰する（OmniSceneOverlay.OnDisplayedChanged参照）。
            if (state.OverlayHidden) return RadialWarpSource.None;

            RadialCamera selectedDriver =
                Omni.Logical.WarpCameraSelection.ResolveRadialCamera(state);
            if (selectedDriver == null)
            {
                return RadialWarpSource.None;
            }

            if (!state.ExploreFromSceneView)
            {
                // 基準カメラの RadialCamera を返します。Scene View比較ではRadial Shadingの
                // 実物URP Rendererを表示するため、RenderSystem側でObserverカリングをfail-open
                // にします。シェルカリングは外部Observerと同じ理由でスキップします。
                return RadialWarpSource.Observer(
                    selectedDriver,
                    includeUnwarpedCullingVolume: true);
            }

            // SceneView カメラ自身が中心 → 隠しアンカーを追従させる
            // （ワープ中心＝描画中カメラ自身の位置なので、カリング行列の上書きは妥当。
            // ただしシェルカリングは Edit モード限定で、Play 中は Game カメラへ譲る）。
            // 設定は選択したRadialCameraから描画のたびに読み、中心だけをScene View自身へ置く。
            var settings = RadialSettings.FromDriver(selectedDriver);
            // 比較サンプルの論理Nearは設定元の値を使い、主観で移動しても比較用カーブを保ちます。
            bool comparison = Omni.Logical.WarpCameraSelection.IsTransientComparisonCamera(selectedDriver.GetComponent<Camera>());
            RadialCamera anchorDriver = RadialGlobalEditorAnchor.Update(
                camera, camera.transform.position, camera.nearClipPlane,
                comparison ? selectedDriver.EffectiveNearClip : state.NearClip, settings);
            return RadialWarpSource.SelfCentered(anchorDriver, allowShellCulling);
        }

        internal static RadialWarpSource ResolveDriverForTesting(Camera camera)
        {
            return ResolveDriver(camera);
        }

        /// <summary>
        /// このScene View Cameraの描画でRenderSystemが使うRadial曲線を返します。
        /// 探索中はScene Viewのnearと論理Nearから決まる倍率Mを持つアンカーの曲線です。
        /// </summary>
        /// <remarks>
        /// 選択RadialCameraの曲線（<c>RadialSettings.FromDriver(selected)</c>）とはMが異なります。
        /// 安全域の補助描画はシーンと同じ曲線を使わなければ、深度の単位が食い違います。
        /// </remarks>
        internal static bool TryResolveSceneCurve(Camera camera, out RadialSettings curve)
        {
            RadialWarpSource source = ResolveDriver(camera);
            if (!source.HasDriver)
            {
                curve = RadialSettings.Default;
                return false;
            }

            curve = RadialSettings.FromDriver(source.Driver);
            return true;
        }

        /// <summary>
        /// レンダリング中のScene Viewカメラに対応するウィンドウを取得します。
        /// <para>
        /// <see cref="SceneView.currentDrawingSceneView"/>は<see cref="SceneView.duringSceneGui"/>
        /// の外では未設定になり得ます。URPのカメラ描画コールバックからも基準カメラの
        /// 設定を取得できるよう、開いているScene Viewをカメラ参照で照合します。
        /// </para>
        /// </summary>
        /// <param name="camera">描画中のScene Viewカメラ。nullの場合は一致なしです。</param>
        /// <param name="sceneView">一致したScene View。見つからない場合はnullです。</param>
        /// <returns>描画カメラに対応するScene Viewを取得できた場合はtrue。</returns>
        internal static bool TryResolveSceneView(Camera camera, out SceneView sceneView)
        {
            sceneView = SceneView.currentDrawingSceneView;
            if (sceneView != null && sceneView.camera == camera)
                return true;

            ArrayList sceneViews = SceneView.sceneViews;
            for (int i = 0; i < sceneViews.Count; i++)
            {
                if (sceneViews[i] is SceneView candidate && candidate.camera == camera)
                {
                    sceneView = candidate;
                    return true;
                }
            }

            sceneView = null;
            return false;
        }
    }
}

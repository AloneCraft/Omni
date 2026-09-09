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
    /// 基準カメラが選ばれていればその RadialCamera を返し、
    /// 選ばれていなければ SceneView カメラ自身に追従する隠しアンカーを返します。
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

            // Omniオーバーレイを非表示にした間はUnity標準描画へ戻す。ComparisonMode/
            // SceneViewModeの設定値そのものは書き換えないため、再表示すると直前の
            // 対数レンダリング設定へそのまま復帰する（OmniSceneOverlay.OnDisplayedChanged参照）。
            if (state.OverlayHidden) return RadialWarpSource.None;

            if (state.ComparisonMode)
            {
                // 基準カメラの RadialCamera を返します。Scene View比較ではRadial Shadingの
                // 実物URP Rendererを表示するため、RenderSystem側でObserverカリングをfail-open
                // にします。シェルカリングは外部Observerと同じ理由でスキップします。
                Camera warpCam = state.WarpCameraOverride;
                if (warpCam != null && warpCam.TryGetComponent(out RadialCamera overrideDriver) && overrideDriver.enabled)
                    return RadialWarpSource.Observer(
                        overrideDriver,
                        includeUnwarpedCullingVolume: true);

                // WarpCameraOverride が無効ならランク付けから解決
                return RadialWarpSource.Observer(
                    Omni.Logical.WarpCameraSelection.ResolveRadialCamera(state),
                    includeUnwarpedCullingVolume: true);
            }

            // 「シーンビュー(標準)」選択時はワープしない。HasDriver=falseのRadialWarpSource.None
            // を返すだけで済む（RadialGlobalRenderSystem側の既存の恒等経路が
            // カリング行列・Far Clip上書きの復元も含めて処理する）。隠しアンカーも
            // 触らない（不要なため）。
            if (state.SceneViewMode == SceneViewWarpMode.Unity)
            {
                return RadialWarpSource.None;
            }

            // SceneView カメラ自身が中心 → 隠しアンカーを追従させる
            // （ワープ中心＝描画中カメラ自身の位置なので、カリング行列の上書きは妥当。
            // ただしシェルカリングは Edit モード限定で、Play 中は Game カメラへ譲る）。
            // カーブは LogicalWarpCameraSelection.ResolveSceneViewCurve に一元化されている
            // （グリッド・ステータス表示と同じ判定。以前はここだけ常に既定値を使っていて食い違っていた）。
            var settings = Omni.Logical.WarpCameraSelection.ResolveSceneViewCurve(state);
            Omni.Logical.SceneViewViewportController.UpdateAutomaticNear(sceneView);
            RadialCamera anchorDriver = RadialGlobalEditorAnchor.Update(
                camera.transform.position, Omni.Logical.SceneViewViewportController.RadialFixedCameraNearClip,
                settings, state.NearClip);
            return RadialWarpSource.SelfCentered(anchorDriver, allowShellCulling);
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

using Omni.Editor.State;
using Omni.Editor.Overlay;
using ScaleSpace;
using ScaleSpace.Render;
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
        }

        private static RadialCamera ResolveDriver(Camera camera)
        {
            if (camera == null || camera.cameraType != CameraType.SceneView)
                return null;

            if (Application.isPlaying)
                return null;

            SceneView sceneView = SceneView.currentDrawingSceneView;
            if (sceneView == null || sceneView.camera != camera)
                return null;

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state == null) return null;

            // 放射レンダリング OFF → ワープなし
            if (!state.RadialRenderingEnabled) return null;

            if (state.UseGameCameraAsWarpCenter)
            {
                // 基準カメラの RadialCamera を返す
                Camera warpCam = state.WarpCameraOverride;
                if (warpCam != null && warpCam.TryGetComponent(out RadialCamera driver) && driver.enabled)
                    return driver;

                // WarpCameraOverride が無効ならランク付けから解決
                return LogicalWarpCameraSelection.ResolveRadialCamera(state);
            }

            // SceneView カメラ自身が中心 → 隠しアンカーを追従させる
            var settings = OmniEditorSettings.instance.DefaultRadialSettings;
            return RadialGlobalEditorAnchor.Update(camera.transform.position, settings);
        }
    }
}

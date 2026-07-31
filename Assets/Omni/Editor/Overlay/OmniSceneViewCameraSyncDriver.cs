using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 「Sync to Camera」トグルの実体です。有効な間、Scene Viewカメラの位置・回転を
    /// このScene Viewの基準カメラへ継続的に同期します。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniSceneViewCameraSyncDriver
    {
        static OmniSceneViewCameraSyncDriver()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null)
            {
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (!state.SyncViewToCamera)
            {
                return;
            }

            Camera warpCamera = LogicalWarpCameraSelection.Resolve(state);
            if (warpCamera == null)
            {
                return;
            }

            Transform camT = warpCamera.transform;
            if (sceneView.pivot != camT.position || sceneView.rotation != camT.rotation)
            {
                sceneView.pivot = camT.position;
                sceneView.rotation = camT.rotation;
                sceneView.Repaint();
            }
        }
    }
}

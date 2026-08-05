using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 「Sync to Camera」トグルの実体です。有効な間、Scene Viewカメラの位置・回転を
    /// このScene Viewの基準カメラへ継続的に同期します。トグルを外した直後は、
    /// 同期中に貼り付けていた回転の傾きが残らないよう、Yaw以外を1回だけ水平へ戻します
    /// （<see cref="OmniViewState.PendingLevelReset"/>参照）。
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

            if (state.PendingLevelReset)
            {
                state.PendingLevelReset = false;
                ResetPitchAndRoll(sceneView);
            }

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

        /// <summary>
        /// Scene Viewの回転から、水平方向の向き（Yaw）だけを残してピッチ・ロールを取り除きます。
        /// Yawとロールを分けて抽出するのは一意ではないため、「傾きの無い水平な姿勢に戻す」という
        /// 明確な目標を優先し、ロールも一緒にゼロへ戻します。
        /// </summary>
        private static void ResetPitchAndRoll(SceneView sceneView)
        {
            float yaw = sceneView.rotation.eulerAngles.y;
            sceneView.rotation = Quaternion.Euler(0f, yaw, 0f);
            sceneView.Repaint();
        }
    }
}

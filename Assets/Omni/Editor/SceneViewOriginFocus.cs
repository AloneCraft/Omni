using Omni.Core;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// Scene View カメラを注視点として、Edit Mode でも Float Origin を自動リベースします。
    /// <para>
    /// <see cref="FloatOriginFocus"/>/<see cref="LogicalOriginFocus"/>はどちらも自分の
    /// <c>transform</c>を読む MonoBehaviour で、Scene View カメラはシーン内の GameObject
    /// ではないため使えません。「どちらを使うか」ではなく、こちらが3つ目の兄弟（Editor 専用、
    /// MonoBehaviourではない静的クラス）です。共通ロジックへ寄せて統合すると、
    /// <see cref="LogicalTransform"/>有無の実行時分岐が必要になり、
    /// <see cref="OriginFocus"/>が型で分けることで避けている設計をわざわざ壊すことになるため、
    /// 統合はしません。
    /// </para>
    /// <para>
    /// <see cref="LogicalFloatOriginRebaseSystem.Focus"/>には触れません（<c>null</c>のまま残します）。
    /// Scene View カメラはシーンの GameObject ではなく <c>HideFlags.DontSave</c> 相当でシフト対象外
    /// のため、触れると<c>VerifyFocusIsShiftable</c>のE2判定に弾かれて
    /// <see cref="LogicalFloatOrigin.Suspended"/>が立ってしまいます。ここでの暴走防止は
    /// 「視点自身をこちらでシフトへ追従させる」設計（<see cref="SceneViewOriginPivotTracker"/>、
    /// 構造上「世界だけが飛び去る」が起き得ない）で担保します。
    /// </para>
    /// <para>
    /// Play 中は動かしません（Origin は Game カメラ側の <see cref="OriginFocus"/> が持ちます）。
    /// 複数の Scene View が開いている場合は<see cref="SceneView.lastActiveSceneView"/>1つだけを
    /// 注視点にします。<see cref="LogicalFloatOrigin.Origin"/>はプロセス全体で共有される
    /// 静的状態なので、複数ビューが同時に注視点を主張すると毎フレーム奪い合って振動します。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class SceneViewOriginFocus
    {
        static SceneViewOriginFocus()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            // トグルOFF中にTryRebaseIfNeededへ進むと、Originのbookkeepingだけが動いて
            // OnOriginChanged側（EditModeRebaseArmedがfalse）がTransformシフトを拒否し、
            // 世界が分裂する。ここで手前から止める。
            if (Application.isPlaying || !EditModeOriginGuard.IsEnabled)
            {
                return;
            }

            if (sceneView == null || sceneView.camera == null ||
                sceneView != SceneView.lastActiveSceneView)
            {
                return;
            }

            Vector3 unityPos = sceneView.camera.transform.position;
            if (!LogicalFloatOrigin.TryUnityToLogical(
                    new double3(unityPos.x, unityPos.y, unityPos.z), out LogicalPosition3 logicalFocus))
            {
                return;
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            double maxLocalRange = settings.EditModeOriginMaxLocalRange;
            double anchorGridSize = LogicalFloatOrigin.NormalizeShiftQuantum(
                settings.EditModeOriginAnchorGridSize);

            LogicalFloatOrigin.TryRebaseIfNeeded(
                logicalFocus, maxLocalRange, anchorGridSize, anchorGridSize);
        }
    }
}

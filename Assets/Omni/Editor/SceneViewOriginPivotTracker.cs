using System.Collections;
using Omni;
using Omni.Editor.SceneViewLogical;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// Float Origin のリベースで世界がシフトしたとき、開いている全 Scene View の
    /// <see cref="SceneView.pivot"/>も同じ量だけ動かして追従させます。
    /// <para>
    /// 購読するのは<see cref="LogicalFloatOriginRebaseSystem.RootsShifted"/>で、
    /// Cinemachine のワールドシフト補正（<c>OmniCinemachineOriginBridge</c>）が既に使っている
    /// フックと同じものです。これが無いと、リベースのたびに世界だけが動いて
    /// Scene View の視点が置き去りになります。Play 中・Edit Mode 中のどちらで発火した
    /// リベースにも同じように追従します（Origin シフトは常にワールド全体へ及ぶため、
    /// モードで区別する理由がありません）。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class SceneViewOriginPivotTracker
    {
        static SceneViewOriginPivotTracker()
        {
            LogicalFloatOriginRebaseSystem.RootsShifted += OnRootsShifted;
        }

        private static void OnRootsShifted(Vector3 delta)
        {
            ArrayList views = SceneView.sceneViews;
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i] is SceneView sceneView)
                {
                    sceneView.pivot += delta;

                    // pivotを動かしただけでは、次のAbsorbViewportDeltaがこの移動をユーザー操作と
                    // 誤認し、リベース量を正本へもう一度加算してしまいます（実機で確認済みの
                    // 不具合。NotifyOriginShiftedのdoc参照）。
                    SceneViewLogicalViewportController.NotifyOriginShifted(sceneView, delta);

                    sceneView.Repaint();
                }
            }
        }
    }
}

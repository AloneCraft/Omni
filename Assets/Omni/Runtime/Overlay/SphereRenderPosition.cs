using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Overlay
{
    /// <summary>
    /// Float/Logical、どちらの経路で生成された球でも、レンダー空間(Unityのfloat座標系)での
    /// ワールド位置を取得します。
    /// </summary>
    /// <remarks>
    /// <see cref="LogicalTransform"/>を持つ球は、Play中は<see cref="LogicalTransform.SyncUnityTransform"/>
    /// が何もしないため<c>transform.position</c>を信用できません。必ず
    /// <see cref="LogicalTransform.TryGetWorldLogicalTrs"/>で論理座標を取得し、
    /// <see cref="LogicalFloatOrigin.LogicalToUnity"/>でレンダー空間へ変換する必要があります。
    /// </remarks>
    public static class SphereRenderPosition
    {
        /// <summary>球のレンダー空間ワールド座標を取得します。</summary>
        public static bool TryGetRenderPosition(Transform sphere, out double3 world)
        {
            world = default;
            if (sphere == null)
            {
                return false;
            }

            if (sphere.TryGetComponent(out LogicalTransform logicalTransform))
            {
                if (!logicalTransform.TryGetWorldLogicalTrs(
                        out double3 logicalWorld, out quaternion _, out double3 _))
                {
                    return false;
                }

                world = LogicalFloatOrigin.LogicalToUnity(logicalWorld);
                return true;
            }

            Vector3 position = sphere.position;
            world = new double3(position.x, position.y, position.z);
            return true;
        }
    }
}

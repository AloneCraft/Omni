using UnityEngine;

namespace Omni.Core
{
    /// <summary>
    /// カメラ（点、またはカメラ可動範囲を表す Bounds）と実空間の外接球から、
    /// 放射距離（カメラからの Euclidean 距離）の範囲を求める共有数学です。
    /// <para>
    /// GPU側の RadialWarp が再写像するのはこの放射距離であり、Unity標準のカリングが
    /// 使う視線方向Z深度とは異なります（画面周辺では最大 1/cos(半画角) 倍ズレる）。
    /// RadialGlobalRenderSystem.UpdateCullingMatrix の near側補正、RadialCullingSystem の
    /// 厳密シェル判定、RadialBaker のベイク時距離帯分類が、この計算を共通の土台にします。
    /// </para>
    /// </summary>
    public static class RadialDistanceBounds
    {
        /// <summary>
        /// カメラ位置（点）から外接球（中心 <paramref name="center"/>、半径 <paramref name="radius"/>）
        /// までの放射距離の範囲を返します。カメラが球の内側にあるときは minDistance=0 になります。
        /// 毎フレーム呼ばれる想定の軽量版です。
        /// </summary>
        public static void GetRange(
            Vector3 cameraPosition, Vector3 center, float radius,
            out float minDistance, out float maxDistance)
        {
            float centerDistance = Vector3.Distance(cameraPosition, center);
            minDistance = Mathf.Max(0f, centerDistance - radius);
            maxDistance = centerDistance + radius;
        }

        /// <summary>
        /// カメラ可動範囲（<paramref name="cameraRegion"/>）から外接球（中心 <paramref name="center"/>、
        /// 半径 <paramref name="radius"/>）までの放射距離の範囲を返します。範囲内のどのカメラ位置
        /// からでも成り立つ保守的な（安全側の）範囲です。ベイク時の距離帯分類に使います。
        /// </summary>
        public static void GetRangeFromRegion(
            Bounds cameraRegion, Vector3 center, float radius,
            out float minDistance, out float maxDistance)
        {
            Vector3 closest = cameraRegion.ClosestPoint(center);
            minDistance = Mathf.Max(0f, Vector3.Distance(closest, center) - radius);

            Vector3 farthest = FarthestPointOnBounds(cameraRegion, center);
            maxDistance = Vector3.Distance(farthest, center) + radius;
        }

        /// <summary>Bounds のうち、指定した点から最も遠い頂点を返します。</summary>
        private static Vector3 FarthestPointOnBounds(Bounds bounds, Vector3 point)
        {
            Vector3 min = bounds.min;
            Vector3 max = bounds.max;
            return new Vector3(
                point.x < (min.x + max.x) * 0.5f ? max.x : min.x,
                point.y < (min.y + max.y) * 0.5f ? max.y : min.y,
                point.z < (min.z + max.z) * 0.5f ? max.z : min.z);
        }
    }
}

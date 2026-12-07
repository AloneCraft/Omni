using Unity.Mathematics;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// 製品ShaderやPickerに依存しない、検証表示とCPU参照用の最小数学です。
    /// D01～D04の断面表示とray/triangle正解値だけに使用します。
    /// </summary>
    public static class DepthVerificationMath
    {
        /// <summary>
        /// RadialSettingsの正本を使い、カメラ相対点を描画空間へ写像します。
        /// </summary>
        /// <param name="settings">基準カメラと同じR、S、View Scaleを持つ設定です。</param>
        /// <param name="cameraPosition">基準カメラのUnity位置です。</param>
        /// <param name="worldPosition">可視化対象のUnity位置です。</param>
        /// <returns>写像できない場合は入力位置を返します。</returns>
        public static Vector3 MapWorldPoint(
            in RadialSettings settings,
            Vector3 cameraPosition,
            Vector3 worldPosition)
        {
            float3 relative = (float3)(worldPosition - cameraPosition);
            if (!Omni.Logical.Vector3.TryFromFloat3(relative, out Omni.Logical.Vector3 logical) ||
                !settings.TryMap(in logical, out float3 mapped) ||
                !math.all(math.isfinite(mapped)))
            {
                return worldPosition;
            }

            return cameraPosition + (Vector3)mapped;
        }

        /// <summary>
        /// Möller–Trumbore法で論理空間のrayと三角形の交点距離を求めます。
        /// </summary>
        /// <param name="origin">rayの始点です。</param>
        /// <param name="direction">正規化済みray方向です。</param>
        /// <param name="a">三角形の第1頂点です。</param>
        /// <param name="b">三角形の第2頂点です。</param>
        /// <param name="c">三角形の第3頂点です。</param>
        /// <param name="distance">成功時の正のray距離です。</param>
        /// <returns>前方で三角形内部と交差した場合にtrueです。</returns>
        public static bool TryIntersectRayTriangle(
            Vector3 origin,
            Vector3 direction,
            Vector3 a,
            Vector3 b,
            Vector3 c,
            out float distance)
        {
            const float epsilon = 1.0e-6f;
            distance = 0f;
            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 p = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1, p);
            if (Mathf.Abs(determinant) <= epsilon)
            {
                return false;
            }

            float inverse = 1f / determinant;
            Vector3 t = origin - a;
            float u = Vector3.Dot(t, p) * inverse;
            if (u < 0f || u > 1f)
            {
                return false;
            }

            Vector3 q = Vector3.Cross(t, edge1);
            float v = Vector3.Dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f)
            {
                return false;
            }

            distance = Vector3.Dot(edge2, q) * inverse;
            return distance > epsilon && float.IsFinite(distance);
        }
    }
}

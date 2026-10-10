using Unity.Mathematics;
using UnityEngine;

namespace Omni.Lighting
{
    /// <summary>
    /// 巨大Logical座標と、Reflection Probe・APV・Lightmapが扱う有限ベイク空間を対応付けます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class OmniLightingSpace : MonoBehaviour
    {
        [SerializeField] private Omni.Logical.Transform logicalOrigin;
        [SerializeField] private global::UnityEngine.Transform lightingSpaceRoot;

        /// <summary>Logical原点として使うTransformです。</summary>
        public Omni.Logical.Transform LogicalOrigin => logicalOrigin;

        /// <summary>有限ベイク空間の原点です。</summary>
        public global::UnityEngine.Transform LightingSpaceRoot =>
            lightingSpaceRoot != null ? lightingSpaceRoot : transform;

        /// <summary>検証シーン生成時に照明空間の対応を設定します。</summary>
        public void Configure(
            Omni.Logical.Transform logicalOriginTransform,
            global::UnityEngine.Transform finiteLightingRoot)
        {
            logicalOrigin = logicalOriginTransform;
            lightingSpaceRoot = finiteLightingRoot;
        }

        /// <summary>
        /// 巨大な絶対値をfloatへ変換せず、Logical原点との差を取ってから有限座標へ変換します。
        /// </summary>
        public bool TryToLightingPosition(
            in Omni.Logical.Position3 logicalPosition,
            out Vector3 lightingPosition)
        {
            lightingPosition = default;
            if (!TryGetLogicalOrigin(out Omni.Logical.Position3 origin) ||
                !Omni.Logical.Position3.TryDifference(
                    logicalPosition, origin, out Omni.Logical.Vector3 relative) ||
                !relative.TryToFloat3(out float3 finiteRelative))
            {
                return false;
            }

            Vector3 local = new Vector3(
                finiteRelative.x, finiteRelative.y, finiteRelative.z);
            lightingPosition = LightingSpaceRoot.TransformPoint(local);
            return IsFinite(lightingPosition);
        }

        /// <summary>有限ベイク空間の位置をLogical位置へ戻します。</summary>
        public bool TryToLogicalPosition(
            Vector3 lightingPosition,
            out Omni.Logical.Position3 logicalPosition)
        {
            logicalPosition = Omni.Logical.Position3.Zero;
            if (!IsFinite(lightingPosition) ||
                !TryGetLogicalOrigin(out Omni.Logical.Position3 origin))
            {
                return false;
            }

            Vector3 local = LightingSpaceRoot.InverseTransformPoint(lightingPosition);
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(local.x, local.y, local.z),
                    out Omni.Logical.Vector3 offset))
            {
                return false;
            }

            return Omni.Logical.Position3.TryAdd(origin, offset, out logicalPosition);
        }

        private bool TryGetLogicalOrigin(out Omni.Logical.Position3 origin)
        {
            origin = Omni.Logical.Position3.Zero;
            return logicalOrigin != null &&
                logicalOrigin.TryGetWorldTrs(
                    out origin,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 _);
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) &&
            float.IsFinite(value.y) &&
            float.IsFinite(value.z);
    }
}

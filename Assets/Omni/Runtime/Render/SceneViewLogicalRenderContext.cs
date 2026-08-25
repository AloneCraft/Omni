using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 1台のScene Viewが描画中に使う仮想論理視点です。
    /// Editor側がカメラ単位で供給し、Runtimeの描画処理はUnityのグローバルFloat Originを
    /// 動かさずにオブジェクト相対座標を作ります。
    /// </summary>
    public readonly struct SceneViewLogicalRenderContext
    {
        /// <summary>無効なコンテキストです。</summary>
        public static readonly SceneViewLogicalRenderContext None = default;

        /// <summary>仮想論理視点が有効かどうかです。</summary>
        public readonly bool IsActive;

        /// <summary>Scene Viewピボットの固定小数点論理位置です。</summary>
        public readonly LogicalPosition3 LogicalPivot;

        /// <summary>描画用の物理ピボットです。現行のUnity Scene Viewとの互換用に保持します。</summary>
        public readonly Vector3 PhysicalPivot;

        /// <summary>比較モード中かどうかです。</summary>
        public readonly bool IsComparisonMode;

        /// <summary>
        /// Scene Viewの仮想論理視点を構築します。
        /// </summary>
        public SceneViewLogicalRenderContext(
            in LogicalPosition3 logicalPivot, Vector3 physicalPivot, bool isComparisonMode)
        {
            IsActive = true;
            LogicalPivot = logicalPivot;
            PhysicalPivot = physicalPivot;
            IsComparisonMode = isComparisonMode;
        }

        /// <summary>
        /// 指定Transformの原点を、仮想論理ピボットからのHi/Lo相対座標へ変換します。
        /// </summary>
        /// <param name="target">描画対象Transform。nullなら失敗します。</param>
        /// <param name="relativeHi">float化した相対座標の上位値です。</param>
        /// <param name="relativeLo">上位値からこぼれた残差です。</param>
        /// <param name="precisionGuaranteed">論理位置プロバイダーを使えた場合はtrueです。</param>
        /// <returns>有限な相対座標を構築できた場合はtrueです。</returns>
        public bool TryGetObjectRelativeHiLo(
            Transform target, out Vector3 relativeHi, out Vector3 relativeLo, out bool precisionGuaranteed)
        {
            relativeHi = Vector3.zero;
            relativeLo = Vector3.zero;
            precisionGuaranteed = false;
            if (!IsActive || target == null)
            {
                return false;
            }

            double3 relative;
            if (target.TryGetComponent(out LogicalTransform logicalTransform) &&
                logicalTransform.TryGetWorldLogicalExact(
                    out LogicalPosition3 logicalPosition,
                    out LogicalQuaternion _, out LogicalScalar _) &&
                LogicalPosition3.TryDifference(logicalPosition, LogicalPivot, out LogicalVector3 exactDifference))
            {
                relative = new double3(
                    exactDifference.X.ToDouble(), exactDifference.Y.ToDouble(), exactDifference.Z.ToDouble());
                precisionGuaranteed = true;
            }
            else
            {
                // LogicalTransformが無い対象は、既にfloatへ丸められた位置からの互換経路です。
                // 形状はローカル頂点のまま保てますが、失われた原点の下位ビットは復元できません。
                Vector3 position = target.position;
                if (!LogicalFloatOrigin.TryUnityToLogical(
                        new double3(position.x, position.y, position.z), out LogicalPosition3 logical) ||
                    !LogicalPosition3.TryDifference(logical, LogicalPivot, out LogicalVector3 relativeVector))
                {
                    return false;
                }

                relative = relativeVector.ToDouble3();
            }

            if (!math.all(math.isfinite(relative)))
            {
                return false;
            }

            relativeHi = new Vector3((float)relative.x, (float)relative.y, (float)relative.z);
            double3 residual = relative - new double3(relativeHi.x, relativeHi.y, relativeHi.z);
            relativeLo = new Vector3((float)residual.x, (float)residual.y, (float)residual.z);
            return IsFinite(relativeHi) && IsFinite(relativeLo);
        }

        /// <summary>
        /// カメラ位置をScene Viewピボットの論理位置へ加えた、実際の仮想論理視点を返します。
        /// </summary>
        public bool TryGetLogicalCameraPosition(
            Transform cameraTransform, out LogicalPosition3 logicalCameraPosition)
        {
            logicalCameraPosition = LogicalPivot;
            if (!IsActive || cameraTransform == null)
            {
                return false;
            }

            Vector3 offset = cameraTransform.position - PhysicalPivot;
            if (!LogicalScalar.TryFromDouble(offset.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(offset.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(offset.z, out LogicalScalar z))
            {
                return false;
            }

            return LogicalPosition3.TryAdd(
                LogicalPivot, new LogicalVector3(x, y, z), out logicalCameraPosition);
        }

        private static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);
    }
}

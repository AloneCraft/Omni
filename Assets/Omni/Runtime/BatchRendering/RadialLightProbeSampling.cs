using Omni.Lighting;
using UnityEngine;

namespace Omni.BatchRendering
{
    /// <summary>
    /// BRGとEditor診断で共有するLight Probeサンプル位置の解決規約です。
    /// </summary>
    internal static class RadialLightProbeSampling
    {
        /// <summary>
        /// RendererがUnityのLight Probe補間へ渡す有限な物理位置を解決します。
        /// </summary>
        /// <param name="renderer">BRGで描画するRendererです。nullは失敗として扱います。</param>
        /// <param name="objectToWorld">Resident instanceを構築した表示空間の行列です。</param>
        /// <param name="samplePosition">成功時のLight Probeベイク空間上の位置です。</param>
        /// <param name="reason">失敗理由です。成功時は空文字列です。</param>
        /// <returns>有限なサンプル位置を解決できた場合はtrueです。</returns>
        internal static bool TryResolve(
            MeshRenderer renderer,
            in Matrix4x4 objectToWorld,
            out Vector3 samplePosition,
            out string reason)
        {
            samplePosition = default;
            reason = string.Empty;
            if (renderer == null)
            {
                reason = "Light Probeサンプル位置を解決するRendererがnullです。";
                return false;
            }

            if (renderer.probeAnchor != null)
            {
                Vector3 anchorPosition = renderer.probeAnchor.position;
                if (!IsFinite(anchorPosition))
                {
                    reason = "明示されたprobeAnchorの位置が有限ではありません。";
                    return false;
                }

                samplePosition = anchorPosition;
                return true;
            }

            Vector3 displayPosition = (Vector3)objectToWorld.GetColumn(3);
            if (!IsFinite(displayPosition))
            {
                reason = "BRG objectToWorldから得たLight Probeサンプル位置が有限ではありません。";
                return false;
            }

            OmniLightProbeSpace space =
                renderer.GetComponentInParent<OmniLightProbeSpace>();
            if (space == null)
            {
                samplePosition = displayPosition;
                return true;
            }

            if (!space.TryToBakedPosition(displayPosition, out Vector3 bakedPosition))
            {
                reason = "OmniLightProbeSpaceがBRGサンプル位置を有限なベイク空間へ変換できませんでした。";
                return false;
            }

            samplePosition = bakedPosition;
            return true;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) &&
            float.IsFinite(value.y) &&
            float.IsFinite(value.z);
    }
}

using UnityEngine;

namespace Omni.Lighting
{
    /// <summary>
    /// URP APVのworldOffsetで表現できる、表示空間から焼成空間への平行移動を検証します。
    /// </summary>
    internal static class OmniAdaptiveProbeVolumeSpaceContract
    {
        private const float BasisTolerance = 1.0e-5f;
        private const float MinimumDeterminant = 1.0e-12f;

        internal static bool TryEvaluate(
            Matrix4x4 display,
            bool hasBakedRoot,
            Matrix4x4 baked,
            int activeMappingCount,
            out Vector3 worldOffset,
            out string reason)
        {
            worldOffset = default;
            reason = string.Empty;
            if (activeMappingCount != 1)
            {
                reason = activeMappingCount > 1
                    ? "APV worldOffset cannot represent multiple active mappings."
                    : "An active APV space mapping is required.";
                return false;
            }

            Matrix4x4 bakedMatrix = hasBakedRoot ? baked : Matrix4x4.identity;
            if (!IsFinite(display) || !IsFinite(bakedMatrix) ||
                Mathf.Abs(display.determinant) < MinimumDeterminant ||
                Mathf.Abs(bakedMatrix.determinant) < MinimumDeterminant)
            {
                reason = "APV display or baked-space matrix is non-finite or singular.";
                return false;
            }

            for (int column = 0; column < 3; column++)
            {
                Vector4 displayBasis = display.GetColumn(column);
                Vector4 bakedBasis = bakedMatrix.GetColumn(column);
                if (Mathf.Abs(displayBasis.x - bakedBasis.x) > BasisTolerance ||
                    Mathf.Abs(displayBasis.y - bakedBasis.y) > BasisTolerance ||
                    Mathf.Abs(displayBasis.z - bakedBasis.z) > BasisTolerance)
                {
                    reason = "APV worldOffset requires matching display and baked-space basis.";
                    return false;
                }
            }

            Vector4 displayOrigin = display.GetColumn(3);
            Vector4 bakedOrigin = bakedMatrix.GetColumn(3);
            worldOffset = new Vector3(
                displayOrigin.x - bakedOrigin.x,
                displayOrigin.y - bakedOrigin.y,
                displayOrigin.z - bakedOrigin.z);
            if (!IsFinite(worldOffset))
            {
                reason = "APV worldOffset is non-finite.";
                return false;
            }

            return true;
        }

        private static bool IsFinite(Matrix4x4 matrix)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!float.IsFinite(matrix[row, column]))
                        return false;
                }
            }
            return true;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) &&
            float.IsFinite(value.y) &&
            float.IsFinite(value.z);
    }
}

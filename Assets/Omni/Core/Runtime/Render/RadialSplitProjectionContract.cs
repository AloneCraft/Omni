using System;
using UnityEngine;

namespace Omni
{
    // Validates the projection pair and encodes its camera-scoped depth contract.
    internal readonly struct RadialSplitProjectionContract
    {
        internal readonly Vector4 MappedCpuDepthRow;
        internal readonly double PhysicalNear;
        internal readonly double PhysicalFar;
        internal readonly double MappedNear;
        internal readonly double MappedFar;

        internal bool PhysicalFrustumContainsMappedFrustum =>
            PhysicalNear <= MappedNear && PhysicalFar >= MappedFar;

        private RadialSplitProjectionContract(Vector4 mappedDepthRow,
            double physicalNear, double physicalFar, double mappedNear, double mappedFar)
        {
            MappedCpuDepthRow = mappedDepthRow;
            PhysicalNear = physicalNear;
            PhysicalFar = physicalFar;
            MappedNear = mappedNear;
            MappedFar = mappedFar;
        }

        // Unity's CPU Camera projection uses NDC Z = -1 at near and +1 at far.
        // The caller separately owns GPU conversion and the camera's projection mode.
        internal static bool TryCreate(in Matrix4x4 physicalProjection, in Matrix4x4 mappedProjection,
            out RadialSplitProjectionContract contract)
        {
            contract = default;
            if (!TryGetDepthRange(in physicalProjection, out double physicalNear, out double physicalFar) ||
                !TryGetDepthRange(in mappedProjection, out double mappedNear, out double mappedFar) ||
                !HaveSameScreenProjection(in physicalProjection, in mappedProjection))
                return false;

            contract = new RadialSplitProjectionContract(
                new Vector4(0, 0, mappedProjection.m22, mappedProjection.m23),
                physicalNear, physicalFar, mappedNear, mappedFar);
            return true;
        }

        internal static bool TryGetGpuDepthRow(in Matrix4x4 physicalProjection, in Matrix4x4 mappedProjection,
            out Vector4 row)
        {
            row = default;
            if (!TryCreate(in physicalProjection, in mappedProjection, out _))
                return false;

            Matrix4x4 physicalBackbuffer = GL.GetGPUProjectionMatrix(physicalProjection, false);
            Matrix4x4 mappedBackbuffer = GL.GetGPUProjectionMatrix(mappedProjection, false);
            Matrix4x4 physicalTexture = GL.GetGPUProjectionMatrix(physicalProjection, true);
            Matrix4x4 mappedTexture = GL.GetGPUProjectionMatrix(mappedProjection, true);
            return TryGetTargetIndependentGpuDepthRow(
                in physicalBackbuffer, in mappedBackbuffer, in physicalTexture, in mappedTexture, out row);
        }

        // The zero value disables both paths. Publish as a single camera-scoped shader vector.
        internal static bool TryPackGpuDepthRow(in Vector4 row, bool physicalRaster, out Vector4 packet)
        {
            packet = default;
            if (row.x != 0 || row.y != 0 || !float.IsFinite(row.z) ||
                !float.IsFinite(row.w) || row.w == 0)
                return false;

            packet = new Vector4(1, physicalRaster ? 1 : 0, row.z, row.w);
            return true;
        }

        // Only row Z is published. Unity can choose either target orientation for the draw.
        internal static bool TryGetTargetIndependentGpuDepthRow(in Matrix4x4 physicalBackbuffer,
            in Matrix4x4 mappedBackbuffer, in Matrix4x4 physicalTexture, in Matrix4x4 mappedTexture,
            out Vector4 row)
        {
            row = default;
            if (!HaveSameGpuScreenProjection(in physicalBackbuffer, in mappedBackbuffer) ||
                !HaveSameGpuScreenProjection(in physicalTexture, in mappedTexture) ||
                !HaveSameGpuDepthRow(in mappedBackbuffer, in mappedTexture))
                return false;

            row = new Vector4(0, 0, mappedBackbuffer.m22, mappedBackbuffer.m23);
            return true;
        }

        private static bool HaveSameGpuScreenProjection(in Matrix4x4 physical, in Matrix4x4 mapped)
        {
            if (physical.m30 != 0 || physical.m31 != 0 || physical.m32 != -1 || physical.m33 != 0 ||
                mapped.m30 != 0 || mapped.m31 != 0 || mapped.m32 != -1 || mapped.m33 != 0 ||
                physical.m20 != 0 || physical.m21 != 0 || mapped.m20 != 0 || mapped.m21 != 0 ||
                !float.IsFinite(physical.m22) || !float.IsFinite(physical.m23) || physical.m23 == 0 ||
                !float.IsFinite(mapped.m22) || !float.IsFinite(mapped.m23) || mapped.m23 == 0)
                return false;

            return HaveSameScreenRows(in physical, in mapped);
        }

        private static bool HaveSameGpuDepthRow(in Matrix4x4 first, in Matrix4x4 second)
        {
            return first.m22 == second.m22 && first.m23 == second.m23;
        }

        private static bool TryGetDepthRange(in Matrix4x4 projection, out double near, out double far)
        {
            near = 0;
            far = 0;
            if (projection.m20 != 0 || projection.m21 != 0 ||
                projection.m30 != 0 || projection.m31 != 0 || projection.m32 != -1 || projection.m33 != 0 ||
                !float.IsFinite(projection.m22) || !float.IsFinite(projection.m23) ||
                !(projection.m22 < -1) || !(projection.m23 < 0))
                return false;

            near = projection.m23 / ((double)projection.m22 - 1);
            far = projection.m23 / ((double)projection.m22 + 1);
            return near > 0 && far > near && double.IsFinite(far);
        }

        private static bool HaveSameScreenProjection(in Matrix4x4 physical, in Matrix4x4 mapped)
        {
            if (!(physical.m00 > 0) || !(physical.m11 > 0) ||
                physical.m01 != 0 || physical.m10 != 0 || physical.m03 != 0 || physical.m13 != 0)
                return false;

            return HaveSameScreenRows(in physical, in mapped);
        }

        private static bool HaveSameScreenRows(in Matrix4x4 physical, in Matrix4x4 mapped)
        {
            for (int row = 0; row < 2; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    float physicalValue = physical[row, column];
                    if (!float.IsFinite(physicalValue) || physicalValue != mapped[row, column])
                        return false;
                }
            }

            return true;
        }
    }
}

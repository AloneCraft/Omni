using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;

namespace Omni.Development.DotsRadial
{
    /// <summary>Logical姿勢をRadial shader packetと有限culling proxyへ変換します。</summary>
    internal static class DotsRadialPacketUtility
    {
        // Galleryの超遠距離確認物(12000)をScene ViewのFで観察したときも、
        // Pickingの細いfrustumがResearch Camera基準のproxyをcullしない有限半径です。
        // 適用対象は9件の静的Entities Graphics展示だけで、負荷Entityには適用しません。
        internal const float GalleryObservationWorldExtent = 32768.0f;

        /// <summary>非一様ScaleからLogical basisを作ります。</summary>
        internal static bool TryCreateBasis(
            UnityEngine.Vector3 scale,
            out Omni.Logical.Matrix3x3 basis)
        {
            basis = Omni.Logical.Matrix3x3.Identity;
            if (!Omni.Logical.Scalar.TryFromFloat(scale.x, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryFromFloat(scale.y, out Omni.Logical.Scalar y) ||
                !Omni.Logical.Scalar.TryFromFloat(scale.z, out Omni.Logical.Scalar z))
            {
                return false;
            }

            basis = new Omni.Logical.Matrix3x3(
                x, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero,
                Omni.Logical.Scalar.Zero, y, Omni.Logical.Scalar.Zero,
                Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, z);
            return true;
        }

        /// <summary>MeshのローカルBoundsとLogical scaleから外接球の全直径を作ります。</summary>
        internal static bool TryCreateLogicalBounds(
            Mesh mesh,
            UnityEngine.Vector3 logicalScale,
            out DotsRadialLogicalBounds bounds)
        {
            bounds = default;
            if (mesh == null)
            {
                return false;
            }

            UnityEngine.Vector3 extents = mesh.bounds.extents;
            var scaledExtents = new UnityEngine.Vector3(
                Mathf.Abs(extents.x * logicalScale.x),
                Mathf.Abs(extents.y * logicalScale.y),
                Mathf.Abs(extents.z * logicalScale.z));
            float diameter = 2f * scaledExtents.magnitude;
            if (!(diameter > 0f) || !float.IsFinite(diameter))
            {
                return false;
            }

            bounds = new DotsRadialLogicalBounds { Diameter = diameter };
            return true;
        }

        /// <summary>Camera非依存のzero-origin object packetを構築します。</summary>
        internal static bool TryCreateDrawTransform(
            in Omni.Logical.Position3 position,
            in Omni.Logical.Matrix3x3 basis,
            out Omni.Rendering.Radial.DrawTransform draw)
        {
            draw = default;
            return Omni.Logical.RenderPose.TryCreate(
                       position, basis, true, out Omni.Logical.RenderPose pose) &&
                   Omni.Rendering.Radial.DrawTransform.TryCreate(
                       Omni.Logical.Position3.Zero, in pose, out draw);
        }

        /// <summary>prototypeへ11個のRadial MaterialPropertyを追加します。</summary>
        internal static void AddMaterialProperties(
            EntityManager manager,
            Entity entity,
            in Omni.Rendering.Radial.DrawTransform draw)
        {
            manager.AddComponentData(entity, new DotsRadialUseTransform { Value = 1f });
            manager.AddComponentData(entity, new DotsRadialTransformRelative());
            manager.AddComponentData(entity, new DotsRadialTransformExponents());
            manager.AddComponentData(entity, new DotsRadialBasisRow0());
            manager.AddComponentData(entity, new DotsRadialBasisRow1());
            manager.AddComponentData(entity, new DotsRadialBasisRow2());
            manager.AddComponentData(entity, new DotsRadialNormalRow0());
            manager.AddComponentData(entity, new DotsRadialNormalRow1());
            manager.AddComponentData(entity, new DotsRadialNormalRow2());
            manager.AddComponentData(entity, new DotsRadialUseRigidAnchor { Value = 0f });
            manager.AddComponentData(entity, new DotsRadialLabelVisible { Value = 1f });
            WriteMaterialProperties(manager, entity, in draw);
        }

        /// <summary>既存EntityへDrawTransform packetを書き込みます。</summary>
        internal static void WriteMaterialProperties(
            EntityManager manager,
            Entity entity,
            in Omni.Rendering.Radial.DrawTransform draw)
        {
            UnityEngine.Vector3 relative = draw.RelativePositionMantissa;
            manager.SetComponentData(entity, new DotsRadialUseTransform { Value = 1f });
            manager.SetComponentData(entity, new DotsRadialTransformRelative
            {
                Value = new float4(relative.x, relative.y, relative.z, 0f),
            });
            manager.SetComponentData(entity, new DotsRadialTransformExponents
            {
                Value = new float4(
                    draw.RelativePositionExponent,
                    draw.BasisExponent,
                    0f,
                    draw.PrecisionGuaranteed ? 1f : 0f),
            });
            manager.SetComponentData(entity, new DotsRadialBasisRow0
            {
                Value = ToFloat4(draw.BasisRow0),
            });
            manager.SetComponentData(entity, new DotsRadialBasisRow1
            {
                Value = ToFloat4(draw.BasisRow1),
            });
            manager.SetComponentData(entity, new DotsRadialBasisRow2
            {
                Value = ToFloat4(draw.BasisRow2),
            });
            manager.SetComponentData(entity, new DotsRadialNormalRow0
            {
                Value = ToFloat4(draw.NormalRow0),
            });
            manager.SetComponentData(entity, new DotsRadialNormalRow1
            {
                Value = ToFloat4(draw.NormalRow1),
            });
            manager.SetComponentData(entity, new DotsRadialNormalRow2
            {
                Value = ToFloat4(draw.NormalRow2),
            });
            manager.SetComponentData(entity, new DotsRadialUseRigidAnchor { Value = 0f });
            manager.SetComponentData(entity, new DotsRadialLabelVisible { Value = 1f });
        }

        /// <summary>Logical中心を有限なRadial culling proxyへ写像します。</summary>
        internal static bool TryCreateProxy(
            in Omni.Logical.Position3 position,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.RadialSettings settings,
            UnityEngine.Vector3 physicalWarpCenter,
            UnityEngine.Vector3 logicalScale,
            out LocalToWorld localToWorld)
        {
            localToWorld = new LocalToWorld { Value = float4x4.identity };
            float3 physicalCenter = new float3(
                physicalWarpCenter.x,
                physicalWarpCenter.y,
                physicalWarpCenter.z);
            if (!Omni.Logical.Position3.TryDifference(
                    position, cameraPosition, out Omni.Logical.Vector3 relative) ||
                !settings.TryMap(in relative, out float3 mapped) ||
                !math.all(math.isfinite(physicalCenter)))
            {
                return false;
            }

            float3 proxyPosition = physicalCenter + mapped;
            float proxyScale = EstimateProxyScale(relative, mapped, logicalScale);
            float3 safeScale = new float3(
                math.max(0.01f, math.abs(logicalScale.x) * proxyScale),
                math.max(0.01f, math.abs(logicalScale.y) * proxyScale),
                math.max(0.01f, math.abs(logicalScale.z) * proxyScale));
            if (!math.all(math.isfinite(proxyPosition)) ||
                !math.all(math.isfinite(safeScale)))
            {
                return false;
            }

            localToWorld = new LocalToWorld
            {
                Value = float4x4.TRS(proxyPosition, quaternion.identity, safeScale),
            };
            return true;
        }

        /// <summary>
        /// 静的展示を複数Cameraから観察するときに、有限のworld半径を維持するlocal Boundsを作ります。
        /// </summary>
        internal static bool TryCreateGalleryObservationBounds(
            in LocalToWorld localToWorld,
            out RenderBounds renderBounds)
        {
            renderBounds = default;
            float3 scale = new float3(
                math.length(localToWorld.Value.c0.xyz),
                math.length(localToWorld.Value.c1.xyz),
                math.length(localToWorld.Value.c2.xyz));
            if (!math.all(math.isfinite(scale)) || math.any(scale < 1.0e-6f))
            {
                return false;
            }

            float3 localExtents = GalleryObservationWorldExtent / scale;
            if (!math.all(math.isfinite(localExtents)))
            {
                return false;
            }

            renderBounds = new RenderBounds
            {
                Value = new AABB
                {
                    Center = float3.zero,
                    Extents = localExtents,
                },
            };
            return true;
        }

        /// <summary>明示3D/2D custom passへobject packetを書きます。</summary>
        internal static void WritePropertyBlock(
            MaterialPropertyBlock block,
            in Omni.Rendering.Radial.DrawTransform draw)
        {
            UnityEngine.Vector3 relative = draw.RelativePositionMantissa;
            block.Clear();
            block.SetFloat("_RadialGlobal_UseRadialTransform", 1f);
            block.SetVector("_RadialGlobal_RadialTransformRelative",
                new UnityEngine.Vector4(relative.x, relative.y, relative.z, 0f));
            block.SetVector("_RadialGlobal_RadialTransformExponents",
                new UnityEngine.Vector4(
                    draw.RelativePositionExponent,
                    draw.BasisExponent,
                    0f,
                    draw.PrecisionGuaranteed ? 1f : 0f));
            block.SetVector("_RadialGlobal_RadialTransformBasisRow0", draw.BasisRow0);
            block.SetVector("_RadialGlobal_RadialTransformBasisRow1", draw.BasisRow1);
            block.SetVector("_RadialGlobal_RadialTransformBasisRow2", draw.BasisRow2);
            block.SetVector("_RadialGlobal_RadialTransformNormalRow0", draw.NormalRow0);
            block.SetVector("_RadialGlobal_RadialTransformNormalRow1", draw.NormalRow1);
            block.SetVector("_RadialGlobal_RadialTransformNormalRow2", draw.NormalRow2);
            block.SetFloat("_RadialGlobal_UseRigidAnchor", 0f);
            block.SetFloat("_RadialGlobal_LabelVisible", 1f);
        }

        private static float4 ToFloat4(UnityEngine.Vector4 value)
        {
            return new float4(value.x, value.y, value.z, value.w);
        }

        private static float EstimateProxyScale(
            in Omni.Logical.Vector3 relative,
            in float3 mapped,
            UnityEngine.Vector3 logicalScale)
        {
            float maximumScale = math.max(
                math.abs(logicalScale.x),
                math.max(math.abs(logicalScale.y), math.abs(logicalScale.z)));
            if (!relative.TryToFloat3(out float3 finiteRelative))
            {
                return math.max(1f, maximumScale);
            }

            float sourceDistance = math.length(finiteRelative);
            float mappedDistance = math.length(mapped);
            if (!(sourceDistance > 1.0e-5f) || !float.IsFinite(mappedDistance))
            {
                return 1f;
            }

            // 非線形曲線の厳密boundsではなく、有限ギャラリーの保守的な接線近似です。
            return math.max(0.01f, mappedDistance / sourceDistance * 1.5f);
        }
    }
}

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

        private static readonly int RadialScaleId = Shader.PropertyToID("_RadialGlobal_RadialScale");
        private static readonly int ModeId = Shader.PropertyToID("_RadialGlobal_Mode");
        private static readonly int LinearRadiusId = Shader.PropertyToID("_RadialGlobal_LinearRadius");
        private static readonly int Log2ViewScaleId = Shader.PropertyToID("_RadialGlobal_Log2ViewScale");
        private static readonly int EyeRelativeId = Shader.PropertyToID("_RadialGlobal_EyeRelative");
        private static readonly int EyeRelativeExponentId =
            Shader.PropertyToID("_RadialGlobal_EyeRelativeExponent");
        private static readonly int ViewRow0Id = Shader.PropertyToID("_RadialGlobal_ViewRow0");
        private static readonly int ViewRow1Id = Shader.PropertyToID("_RadialGlobal_ViewRow1");
        private static readonly int ViewRow2Id = Shader.PropertyToID("_RadialGlobal_ViewRow2");

        /// <summary>
        /// 明示3D/2D描画へ、描画中Cameraの共有packetを基準にしたobject packetと
        /// Camera側の曲線・eye・View行を同じblockへ書き、物理照明用の描画行列を返します。
        /// </summary>
        /// <remarks>
        /// 明示描画はnon-DOTSのprecise分岐を通り、eye・View行・曲線もMaterial値から読みます。
        /// 生成Materialの既定値は「eye原点・単位View行」なので、これを書かないと描画Camera
        /// の位置と姿勢が抜け、世界原点から見た像になります。packetの対応付けは製品の
        /// <c>RadialGlobalRenderSystem.WriteWarpParameters</c>と同じです。
        /// ラスタ位置と法線はblockから作られますが、Light・Shadow・Probe・Fogの物理world位置は
        /// <c>TransformObjectToWorld</c>で作られます。identityでは世界原点付近で照明されるため、
        /// Logical姿勢の有限な物理行列を<paramref name="physicalObjectToWorld"/>で返し、作れない
        /// 展示は物理照明を注入できないのでfalseにします。
        /// </remarks>
        internal static bool TryWriteCameraRelativePropertyBlock(
            MaterialPropertyBlock block,
            in Omni.Logical.Position3 position,
            in Omni.Logical.Matrix3x3 basis,
            in Omni.Logical.Position3 logicalCenter,
            UnityEngine.Vector4 state,
            UnityEngine.Vector4 curve,
            UnityEngine.Vector4 eye,
            UnityEngine.Vector4 viewRow0,
            UnityEngine.Vector4 viewRow1,
            UnityEngine.Vector4 viewRow2,
            out Matrix4x4 physicalObjectToWorld)
        {
            physicalObjectToWorld = Matrix4x4.identity;
            if (block == null ||
                !TryCreateFiniteMatrix(in position, in basis, out physicalObjectToWorld) ||
                !Omni.Logical.RenderPose.TryCreate(
                    position, basis, true, out Omni.Logical.RenderPose pose) ||
                !Omni.Rendering.Radial.DrawTransform.TryCreate(
                    logicalCenter, in pose, out Omni.Rendering.Radial.DrawTransform draw))
            {
                return false;
            }

            WritePropertyBlock(block, in draw);
            block.SetFloat(RadialScaleId, curve.x);
            block.SetFloat(ModeId, curve.y);
            block.SetFloat(LinearRadiusId, curve.z);
            block.SetFloat(Log2ViewScaleId, curve.w);
            block.SetVector(EyeRelativeId,
                new UnityEngine.Vector4(eye.x, eye.y, eye.z, state.z));
            block.SetFloat(EyeRelativeExponentId, eye.w);
            block.SetVector(ViewRow0Id, viewRow0);
            block.SetVector(ViewRow1Id, viewRow1);
            block.SetVector(ViewRow2Id, viewRow2);
            WriteRendererEquivalentLighting(block);
            return true;
        }

        private static readonly int LightDataId = Shader.PropertyToID("unity_LightData");
        private static readonly int RenderingLayerId = Shader.PropertyToID("unity_RenderingLayer");
        private static readonly UnityEngine.Rendering.SphericalHarmonicsL2[] s_AmbientProbe =
            new UnityEngine.Rendering.SphericalHarmonicsL2[1];

        /// <summary>
        /// CommandBuffer.DrawMeshは、Rendererに対してUnityが渡す物体ごとの照明データを持ちません。
        /// Light Probeを使わない既定Rendering LayerのMeshRendererと同じ値をblockへ書きます。
        /// </summary>
        /// <remarks>
        /// 渡さない場合、URPの<c>GetMainLight</c>は<c>unity_LightData.z</c>=0でメインライトを
        /// 無効化し、環境光SHも0になるため、Lit系の明示展示が黒くなります。
        /// 値はGameObject版（lightProbeUsage=Off、renderingLayerMask=1）と一致させます。
        /// </remarks>
        internal static void WriteRendererEquivalentLighting(MaterialPropertyBlock block)
        {
            // x=追加Light開始位置、y=追加Light数（Forward+ではcluster loopを使用）、
            // z=メインLightがculling maskで除外されていないこと。
            block.SetVector(LightDataId, new UnityEngine.Vector4(0f, 0f, 1f, 0f));
            block.SetVector(RenderingLayerId, new UnityEngine.Vector4(
                math.asfloat(1u), 0f, 0f, 0f));
            s_AmbientProbe[0] = RenderSettings.ambientProbe;
            block.CopySHCoefficientArraysFrom(s_AmbientProbe);
        }

        /// <summary>
        /// 製品が描画中Cameraへ公開した共有packetから明示描画のblockを書きます。
        /// Radial無効、またはLogical中心のないpacketでは書かずにfalseを返します。
        /// </summary>
        internal static bool TryWriteCameraRelativePropertyBlock(
            MaterialPropertyBlock block,
            in Omni.Logical.Position3 position,
            in Omni.Logical.Matrix3x3 basis,
            in Omni.RadialGlobalRenderSystem.SharedCameraPacket packet,
            out Matrix4x4 physicalObjectToWorld)
        {
            physicalObjectToWorld = Matrix4x4.identity;
            return packet.Enabled && packet.HasLogicalCenter &&
                   TryWriteCameraRelativePropertyBlock(
                       block,
                       in position,
                       in basis,
                       packet.LogicalCenter,
                       packet.State,
                       packet.Curve,
                       packet.EyeRelative,
                       packet.ViewRow0,
                       packet.ViewRow1,
                       packet.ViewRow2,
                       out physicalObjectToWorld);
        }

        /// <summary>
        /// 有限なLogical姿勢を、Unityの物理object-to-world行列へ変換します。Radial無効Cameraの
        /// 描画行列と、Radial描画の物理照明位置の両方に使います。
        /// </summary>
        internal static bool TryCreateFiniteMatrix(
            in Omni.Logical.Position3 position,
            in Omni.Logical.Matrix3x3 basis,
            out Matrix4x4 matrix)
        {
            matrix = Matrix4x4.identity;
            if (!position.TryToFloat3(out float3 finitePosition) ||
                !basis.M00.TryToFloat(out float m00) ||
                !basis.M01.TryToFloat(out float m01) ||
                !basis.M02.TryToFloat(out float m02) ||
                !basis.M10.TryToFloat(out float m10) ||
                !basis.M11.TryToFloat(out float m11) ||
                !basis.M12.TryToFloat(out float m12) ||
                !basis.M20.TryToFloat(out float m20) ||
                !basis.M21.TryToFloat(out float m21) ||
                !basis.M22.TryToFloat(out float m22))
            {
                return false;
            }

            matrix.SetRow(0, new UnityEngine.Vector4(m00, m01, m02, finitePosition.x));
            matrix.SetRow(1, new UnityEngine.Vector4(m10, m11, m12, finitePosition.y));
            matrix.SetRow(2, new UnityEngine.Vector4(m20, m21, m22, finitePosition.z));
            matrix.SetRow(3, new UnityEngine.Vector4(0f, 0f, 0f, 1f));
            return float.IsFinite(matrix.determinant) &&
                   Mathf.Abs(matrix.determinant) > 1.0e-10f;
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

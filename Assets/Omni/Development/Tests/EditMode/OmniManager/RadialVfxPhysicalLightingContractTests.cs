using System.IO;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// VFX の注入シェーダー（<c>RadialVfxInject.hlsl</c>）が、メッシュの Radial Lit と同じ空間の約束を守ることを固定します。
    /// ラスタ（clip・view・前フレームの clip）は写像後の位置、照明（<c>TransformPositionVFXToWorld</c> → <c>VFX_VARYING_POSWS</c>
    /// → URP の <c>VFXLit.hlsl</c>）は物理 world 位置です。以前は照明に写像後のカメラ相対の位置が入っていました。
    /// </summary>
    public sealed class RadialVfxPhysicalLightingContractTests
    {
        private const string InjectPath = "Assets/Omni/Core/Runtime/Sharders/RadialVfxInject.hlsl";

        private static string Source => File.ReadAllText(InjectPath);

        [Test]
        public void World_照明用の物理world位置を返す()
        {
            string source = Source;
            StringAssert.Contains(
                "#define TransformPositionVFXToWorld(positionVFX) OmniVfxTransformPositionVFXToLightingWorld(positionVFX)", source);
            StringAssert.Contains("#define OMNI_RADIAL_VFX_PHYSICAL_LIGHTING 1", source);
            string lighting = FunctionBody(source, "float3 OmniVfxTransformPositionVFXToLightingWorld(float3 positionVFX)");
            // 写像（RadialSample / RadialMap / 写像後のカメラ相対）を通らないこと。
            Assert.That(lighting, Does.Not.Contain("OmniVfxRelativeToCameraRelative"));
            Assert.That(lighting, Does.Not.Contain("OmniVfxTransformPositionVFXToMappedCameraRelative"));
            Assert.That(lighting, Does.Not.Contain("OmniVfxAnchoredToCameraRelative("));
            Assert.That(lighting, Does.Not.Contain("RadialSample"));
            string anchored = FunctionBody(source, "float3 OmniVfxAnchoredToPhysicalCameraRelative(int slot, float3 positionOS)");
            Assert.That(anchored, Does.Not.Contain("RadialSample"));
            Assert.That(anchored, Does.Not.Contain("RadialMap"));
        }

        [Test]
        public void Raster_写像後の位置で描く()
        {
            string source = Source;
            foreach (string signature in new[]
                     {
                         "float4 OmniVfxTransformPositionVFXToClip(float3 positionVFX)",
                         "float3 OmniVfxTransformPositionVFXToView(float3 positionVFX)",
                         "float4 OmniVfxTransformPositionVFXToNonJitteredClip(float3 positionVFX)",
                     })
            {
                string body = FunctionBody(source, signature);
                StringAssert.Contains("OmniVfxTransformPositionVFXToMappedCameraRelative", body, signature);
                Assert.That(body, Does.Not.Contain("LightingWorld"), signature);
            }
        }

        /// <summary>
        /// シーン深度から作る処理は、写像後の深度を物理の距離へ戻してから、物理の距離（薄める距離、worldToDecal）と比べる。
        /// Soft Particle は VFXSampleDepth を「この粒子の深度 + 物理の差」へ置き換え、Decal は ComputeWorldSpacePosition を逆写像で置き換える。
        /// Decal の出力も体積の頂点を写像する（受け面は物理へ戻すので、体積を写像後の画面に合わせる）。
        /// </summary>
        [Test]
        public void SceneDepth_写像後の深度を物理へ戻して比べる()
        {
            string source = Source;
            StringAssert.Contains("#define VFXSampleDepth(posSS) OmniVfxSampleDepthForSoftParticle(posSS)", source);
            string soft = FunctionBody(source, "float OmniVfxSampleDepthForSoftParticle(float4 posSS)");
            StringAssert.Contains("RadialUnmapDistance", soft);
            StringAssert.Contains("OmniVfxSceneDepthIsEyeCentered", soft);
            StringAssert.Contains("#define ComputeWorldSpacePosition(positionSS, depth, inverseViewProjection)", source);
            string decal = FunctionBody(source,
                "float3 OmniVfxDecalComputeWorldSpacePosition(float2 positionSS, float depth, float4x4 inverseViewProjection)");
            StringAssert.Contains("OmniRadialReconstructProjectorWorldPosition", decal);
            string warp = FunctionBody(source, "bool OmniVfxUsesPresentationWarp()");
            Assert.That(warp, Does.Not.Contain("OMNI_RADIAL_VFX_DECAL_OUTPUT"));
        }

        /// <summary>視線は URP の本来の計算（物理 world 位置とカメラの位置）。写像後の -positionWS で置き換えない。</summary>
        [Test]
        public void ViewDirection_URPの本来の計算のまま()
        {
            Assert.That(Source, Does.Not.Match(@"#define\s+GetWorldSpaceNormalizeViewDir"));
        }

        private static string FunctionBody(string source, string signature)
        {
            int start = source.IndexOf(signature, System.StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), signature);
            int open = source.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0) return source.Substring(open, i - open + 1);
            }
            Assert.Fail("関数の終わりが見つかりません: " + signature);
            return null;
        }
    }
}

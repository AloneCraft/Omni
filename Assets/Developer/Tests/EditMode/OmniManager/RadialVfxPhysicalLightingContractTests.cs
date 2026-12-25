using System.IO;
using UnityEditor;
using UnityEngine;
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

        private static string Source
        {
            get
            {
                if (File.Exists(InjectPath)) return File.ReadAllText(InjectPath);
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.alonecraft.omni/package.json");
                Assert.That(package, Is.Not.Null, "Core source/package is required");
                return File.ReadAllText(Path.Combine(package.resolvedPath, "Runtime/Sharders/RadialVfxInject.hlsl"));
            }
        }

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

        /// <summary>
        /// Decal の体積の背面は ZTest Greater で描く。補間した頂点の深度は受け面と比べられないので、頂点の投影の入口は
        /// どちらも far 面へ固定する。VFX Graph の六面体の出力は world の入口を使う（片方だけでは対数カメラで見えない）。
        /// </summary>
        [TestCase("float4 OmniVfxTransformPositionVFXToClip(float3 positionVFX)")]
        [TestCase("float4 OmniVfxTransformPositionWorldToClip(float3 positionWS)")]
        public void Decal_体積の頂点をfar面へ固定する(string projection)
        {
            StringAssert.Contains("OmniVfxDecalVolumeToFarPlane", FunctionBody(Source, projection));
            StringAssert.Contains("UNITY_RAW_FAR_CLIP_VALUE",
                FunctionBody(Source, "float4 OmniVfxDecalVolumeToFarPlane(float4 mappedClip)"));
        }

        /// <summary>視線は URP の本来の計算（物理 world 位置とカメラの位置）。写像後の -positionWS で置き換えない。</summary>
        [Test]
        public void ViewDirection_URPの本来の計算のまま()
        {
            Assert.That(Source, Does.Not.Match(@"#define\s+GetWorldSpaceNormalizeViewDir"));
        }


        /// <summary>実際のPass判定関数をコンパイルして描画し、記号的PassでもShadow/Meta除外と通常描画を保つ。</summary>
        [TestCase("SHADERPASS_SHADOWS", true, true, false)]
        [TestCase("SHADERPASS_DEPTHNORMALSONLY", false, true, true)]
        [TestCase("SHADERPASS_FORWARD", false, true, true)]
        [TestCase("SHADERPASS_SHADOWCASTER", false, true, false)]
        [TestCase("SHADERPASS_META", false, true, false)]
        [TestCase("SHADERPASS_DEPTHONLY", false, true, true)]
        [TestCase("SHADERPASS_MOTION_VECTORS", false, true, true)]
        [TestCase("SHADERPASS_FORWARD", false, false, false)]
        public void PassRouting_CompilesSymbolicPassAndPreservesWarpPolicy(
            string pass, bool shadowDepth, bool cameraEnabled, bool expectedWarp)
        {
            string function = "bool OmniVfxUsesPresentationWarp()\n" + FunctionBody(Source, "bool OmniVfxUsesPresentationWarp()");
            string shaderSource = "Shader \"Hidden/Omni/Tests/VfxPass_" + System.Guid.NewGuid().ToString("N")
                + "\" { SubShader { Pass { Cull Off ZWrite Off ZTest Always\nHLSLPROGRAM\n"
                + "#pragma target 4.5\n#pragma vertex vert_img\n#pragma fragment TestFragment\n#include \"UnityCG.cginc\"\n"
                + "#define SHADERPASS " + pass + "\n#define SHADERPASS_FORWARD 0\n#define SHADERPASS_DEPTHONLY 2\n"
                + "#define SHADERPASS_SHADOWCASTER 3\n#define SHADERPASS_META 4\n#define SHADERPASS_MOTION_VECTORS 6\n"
                + "#define VFX_PASSDEPTH_SHADOW 2\n#define VFX_PASSDEPTH " + (shadowDepth ? "2" : "0") + "\n"
                + "#define OMNI_RADIAL_DIAGNOSTIC_GEOMETRY 1\n"
                + "static const float4 _OmniRadialCamera_State=float4(" + (cameraEnabled ? "1" : "0") + ",0,0,0);\n"
                + "bool OmniRadialDiagnosticFeatureEnabled(int feature){return true;}\n" + function
                + "\nfloat4 TestFragment(v2f_img input):SV_Target{return OmniVfxUsesPresentationWarp()?float4(1,1,1,1):float4(0,0,0,1);}\nENDHLSL\n}}}";
            Shader shader = null;
            Material material = null;
            RenderTexture target = null;
            Texture2D pixels = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                shader = ShaderUtil.CreateShaderAsset(shaderSource);
                Assert.That(shader, Is.Not.Null);
                material = new Material(shader);
                ShaderUtil.CompilePass(material, 0, true);
                Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, "A symbolic pass must not become an undeclared HLSL identifier: " + pass);
                target = RenderTexture.GetTemporary(4, 4, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                RenderTexture.active = target;
                GL.Clear(false, true, Color.magenta); // 黒を期待するPassも、未描画の背景と一致して合格しないようにする。
                Graphics.Blit(Texture2D.blackTexture, target, material);
                RenderTexture.active = target;
                pixels = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
                pixels.ReadPixels(new Rect(0, 0, 4, 4), 0, 0);
                pixels.Apply();
                Color pixel = pixels.GetPixel(2, 2);
                float expected = expectedWarp ? 1f : 0f;
                Assert.That(pixel.r, Is.EqualTo(expected).Within(0.01f), pass);
                Assert.That(pixel.g, Is.EqualTo(expected).Within(0.01f), pass);
                Assert.That(pixel.b, Is.EqualTo(expected).Within(0.01f), pass);
            }
            finally
            {
                RenderTexture.active = previous;
                if (target != null) RenderTexture.ReleaseTemporary(target);
                if (pixels != null) UnityEngine.Object.DestroyImmediate(pixels);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
                if (shader != null) UnityEngine.Object.DestroyImmediate(shader);
            }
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

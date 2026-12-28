using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 対数用の VFX の写しに足す部品（<c>OmniVfxCopyBlock.hlsl</c> など）が、対数の投影と照明の約束を守ることを固定します。
    /// 写しに入った後の形は OmniVfxCopyLightingTests と OmniVfxCopyBuilderTests が確かめます。
    /// </summary>
    public sealed class OmniVfxCopyBlockContractTests
    {
        private static string Read(string relative)
        {
            string path = "Assets/Omni/Core/" + relative;
            if (File.Exists(path)) return File.ReadAllText(path);
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.alonecraft.omni/package.json");
            Assert.That(package, Is.Not.Null, "Core source/package is required");
            return File.ReadAllText(Path.Combine(package.resolvedPath, relative));
        }

        private static string Shader(string name) => Read("Runtime/Sharders/" + name);

        private static float[] Numbers(string text) => Regex.Matches(text, @"-?\d+(?:\.\d+)?")
            .Cast<Match>().Select(x => float.Parse(x.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

        [Test]
        public void 定数はRadialの変換なしの値にする()
        {
            var constants = new Dictionary<string, float[]>();
            foreach (Match match in Regex.Matches(Shader("OmniVfxCopyBlock.hlsl"),
                         @"static const float4? (_RadialGlobal_\w+) = (?:float4)?\(?([^;]+?)\)?;"))
                constants.Add(match.Groups[1].Value, Numbers(match.Groups[2].Value));

            // 材質に値が無い VFX は、Radial の変換を持たない物として描きます。-1 は「共通の値を使う」です。
            Assert.That(constants["_RadialGlobal_UseRadialTransform"], Is.EqualTo(new[] { -1f }));
            Assert.That(constants["_RadialGlobal_UseRigidAnchor"], Is.EqualTo(new[] { 0f }));
            foreach (string prefix in new[] { "_RadialGlobal_RadialTransform", "_RadialGlobal_PreviousRadialTransform" })
            {
                Assert.That(constants[prefix + "Relative"], Is.EqualTo(new float[4]), prefix);
                Assert.That(constants[prefix + "Exponents"], Is.EqualTo(new float[4]), prefix);
                for (int row = 0; row < 3; row++)
                {
                    var identity = new float[4];
                    identity[row] = 1f;
                    Assert.That(constants[prefix + "BasisRow" + row], Is.EqualTo(identity), prefix);
                    if (prefix.EndsWith("_RadialTransform"))
                        Assert.That(constants[prefix + "NormalRow" + row], Is.EqualTo(identity), prefix);
                }
            }
        }

        [Test]
        public void 同じフォルダーの部品だけを読み込む()
        {
            // 製品は Assets の下にもパッケージにも置かれるので、自分の部品を絶対パスで読むと片方で壊れます。
            StringAssert.Contains("#include \"RadialVfxInject.hlsl\"", Shader("OmniVfxCopyBlock.hlsl"));
            StringAssert.Contains("#include \"OmniVfxCopyBlock.hlsl\"", Shader("OmniVfxCopyBlockDecal.hlsl"));
            foreach (string name in new[] { "OmniVfxCopyBlock.hlsl", "OmniVfxCopyBlockDecal.hlsl", "OmniVfxSceneEye.hlsl" })
                Assert.That(Shader(name), Does.Not.Match("#include \"(?:Assets/|Packages/com\\.omni)"), name);
        }

        [Test]
        public void デカールの印は本体より先に付ける()
        {
            string source = Shader("OmniVfxCopyBlockDecal.hlsl");
            int marker = source.IndexOf("#define OMNI_RADIAL_VFX_DECAL_OUTPUT 1", System.StringComparison.Ordinal);
            int body = source.IndexOf("#include \"OmniVfxCopyBlock.hlsl\"", System.StringComparison.Ordinal);
            Assert.That(marker, Is.GreaterThanOrEqualTo(0));
            Assert.That(body, Is.GreaterThan(marker));
        }

        [TestCase("OmniVfxCopyBlock.hlsl", "void OmniRadialVfx(inout VFXAttributes attributes)")]
        [TestCase("OmniVfxCopyBlockDecal.hlsl", "void OmniRadialVfxDecal(inout VFXAttributes attributes)")]
        [TestCase("OmniVfxSceneEye.hlsl", "void OmniSceneEye_float(float4 UV, float Eye, out float Out)")]
        [TestCase("OmniVfxSceneEye.hlsl", "void OmniSceneEye_half(half4 UV, half Eye, out half Out)")]
        public void 写しが名前で呼ぶ入口がある(string file, string signature)
        {
            StringAssert.Contains(signature, Shader(file));
        }

        [Test]
        public void 奥行きの読み替えは本体にある関数を呼ぶ()
        {
            const string function = "float OmniVfxGraphSceneEyeDepth(float2 uv)";
            StringAssert.Contains(function + ";", Shader("OmniVfxSceneEye.hlsl"));
            StringAssert.Contains(function, Shader("RadialVfxInject.hlsl"));
        }

        [Test]
        public void 動きの情報は今と前の両方の位置を対数の投影へ回す()
        {
            string block = Shader("OmniVfxCopyBlock.hlsl");
            StringAssert.Contains("#define _NonJitteredViewProjMatrix (float4x4)0, (float4)0) + OmniVfxCopyCurrentClip(0", block);
            StringAssert.Contains("#define _PrevViewProjMatrix (float4x4)0, (float4)0) + OmniVfxCopyPreviousClip(0", block);
            StringAssert.Contains("float4 OmniVfxCopyCurrentClip(int unused, float4 positionWS)", block);
            StringAssert.Contains("float4 OmniVfxCopyPreviousClip(int unused, float4 previousPositionWS)", block);

            // 部品は URP のこの書き方に頼ります。変わると、エラーなしで動きの情報だけがずれます。
            string urp = File.ReadAllText(Path.GetFullPath(
                "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/MotionVectorPass.hlsl"));
            StringAssert.Contains("mul(_NonJitteredViewProjMatrix, float4(currentFrameMvData.positionWS, 1.0f))", urp);
            StringAssert.Contains("mul(_PrevViewProjMatrix, float4(previousPositionWS, 1.0f))", urp);
        }

        [Test]
        public void ShaderGraphの出力も画素ごとの深度を書く()
        {
            string block = Shader("OmniVfxCopyBlock.hlsl");
            StringAssert.Contains("#define TransformWorldToHClip(positionWS) OmniVfxCopyGraphToClip(positionWS)", block);
            StringAssert.Contains("#define SV_Target0 SV_Target0, out float omniDepth : SV_Depth", block);
            StringAssert.Contains("#define frag(input) frag(input, out float omniDepth : SV_Depth)", block);
            StringAssert.Contains("#define frag(a, b) frag(a, b, out float omniDepth : SV_Depth)", block);

            // 部品は URP のこの書き方に頼ります。変わると、エラーなしで深度が頂点の補間に戻ります。
            foreach ((string file, string entry) in new[]
                     {
                         ("PBRForwardPass", ", out half4 outColor : SV_Target0"), ("UnlitPass", ", out half4 outColor : SV_Target0"),
                         ("SixWayForwardPass", ", out half4 outColor : SV_Target0"),
                         ("DepthNormalsOnlyPass", ", out half4 outNormalWS : SV_Target0"),
                         ("DepthOnlyPass", "half4 frag(PackedVaryings packedInput)"),
                         ("SelectionPickingPass", "half4 frag(PackedVaryings packedInput)"),
                         ("PBRGBufferPass", "GBufferFragOutput frag(PackedVaryings packedInput)"),
                         ("UnlitGBufferPass", "GBufferFragOutput frag(PackedVaryings packedInput)"),
                     })
            {
                string urp = ReadUrpPass(file);
                StringAssert.Contains(entry, urp, file);
                StringAssert.Contains("UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(unpacked);", urp, file);
            }
            string motion = ReadUrpPass("MotionVectorPass");
            StringAssert.Contains("PackedVaryings packedInput) : SV_Target", motion);
            StringAssert.Contains("Varyings input = UnpackVaryings(packedInput);", motion);
            StringAssert.Contains("CalcNdcMotionVectorFromCsPositions(mvInput.positionCSNoJitter, mvInput.previousPositionCSNoJitter)", motion);
        }

        private static string ReadUrpPass(string name) => File.ReadAllText(Path.GetFullPath(
            "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/" + name + ".hlsl"));
    }
}

using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>BRGが描画を拒否するパス間の材質定数バッファ不一致を検出します。</summary>
    public sealed class SurfaceMaterialLayoutTests{
        private const string SourceShaderPath="Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/ProceduralSurface.shader";

        [TestCase(false)]
        [TestCase(true)]
        public void EveryPass_HasIdenticalMaterialConstantLayout(bool generated){
            string path=generated?GeneratedShaderPath():SourceShaderPath;
            var blocks=Regex.Matches(File.ReadAllText(path),@"CBUFFER_START\(UnityPerMaterial\)(.*?)CBUFFER_END",RegexOptions.Singleline)
                .Cast<Match>().Select(m=>Regex.Replace(m.Groups[1].Value,@"\s+","")).ToArray();
            Assert.That(blocks.Length,Is.EqualTo(4),"Forward/Shadow/Depth/DepthNormalsをすべて検証します。");
            Assert.That(blocks.Distinct().Count(),Is.EqualTo(1),"同じ材質のCBUFFERは全パスで同じフィールド順序・型・サイズが必要です。");
        }

        [Test]
        public void ForwardLit_LunarWeightAttenuatesIndirectOcclusionOnly(){
            string shader=File.ReadAllText("Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/ProceduralSurface.shader");
            StringAssert.Contains("float _SurfaceLunarLightingWeight;",shader);
            const string attenuation="occlusion *= lerp(1.0h, 0.12h, saturate(_SurfaceLunarLightingWeight));";
            Assert.That(Regex.Matches(shader,Regex.Escape(attenuation)).Count,Is.EqualTo(1),
                "月面ウェイトはForward PBRの間接光occlusionへ一度だけ適用します。");
            foreach(Match block in Regex.Matches(shader,@"CBUFFER_START\(UnityPerMaterial\)(.*?)CBUFFER_END",
                RegexOptions.Singleline)){
                StringAssert.DoesNotContain("_SurfaceLunarLightingWeight",block.Groups[1].Value,
                    "距離ウェイトをMaterial定数へ入れると、BRG材質ごとに固定されて実行時遷移できません。");
            }
        }

        [Test]
        public void ForwardLit_UsesDeterministicDetailAlbedoInSourceAndGeneratedShader(){
            string include=File.ReadAllText("Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceDetail.hlsl");
            StringAssert.Contains(
                "float slope = saturate((0.94 - roughness) * 10.0);",include,
                "GPUの微細カラーはCPU評価器と同じroughnessから傾斜を復元します。");
            StringAssert.Contains(
                "float slopeMultiplier = lerp(1.0, 1.0 - 0.03 * slope, saturate(blend));",include,
                "微細カラーはNASA低周波カラーを最大3%だけ変化させます。");
            const string modulation=
                "color.rgb *= SurfaceDetailAlbedoMultiplier(detailRoughness, detailBlend, microGrain);";
            string[] paths={SourceShaderPath,GeneratedShaderPath()};
            foreach(string path in paths){
                string shader=File.ReadAllText(path);
                Assert.That(Regex.Matches(shader,Regex.Escape(modulation)).Count,Is.EqualTo(1),
                    $"{path} のForward描画へ微細カラーを一度だけ適用します。");
            }
        }

        [Test]
        public void CloseUpMicroDetail_IsSeededPeriodicAndPixelFiltered(){
            string include=File.ReadAllText("Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceDetail.hlsl");
            StringAssert.Contains("SurfaceMicroDetail",include);
            Assert.That(SurfacePatchBuilder.MicroPeriodMeters,Is.EqualTo(8192f));
            StringAssert.Contains("int periods[3] = { 262144, 1048576, 4194304 };",include,
                "各noise帯のセル数×スケールがCPU頂点座標と同じ8192m周期になります。");
            StringAssert.Contains("fwidth",include,"画素より細かい帯域を減衰してWebGPUのちらつきを防ぎます。");
            string shader=File.ReadAllText("Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/ProceduralSurface.shader");
            StringAssert.Contains("_SurfaceMicroSeed",shader,
                "seedはMaterial定数としてSRP BatcherとBRGの両経路へ渡します。");
            StringAssert.Contains("float3 microPosition : TEXCOORD1;",shader);
            Assert.That(Regex.Matches(shader,"SurfaceMicroDetail\\(").Count,Is.EqualTo(2),
                "ForwardとDepthNormalsへ同じ微細法線を適用します。");
        }

        [Test]
        public void RadialShadows_UseTheSameLinearCameraRelativeLogicalPositionForCasterAndReceiver(){
            string inject=File.ReadAllText("Assets/Omni/Runtime/Sharders/RadialInject.hlsl");
            StringAssert.Contains("OmniRadialObjectToLogicalCameraRelative",inject,
                "巨大な絶対座標やRadial warp後座標を影行列へ渡してはいけません。");
            string[] paths={SourceShaderPath,GeneratedShaderPath()};
            foreach(string path in paths){
                string shader=File.ReadAllText(path);
                Assert.That(Regex.Matches(shader,"OmniRadialObjectToLogicalCameraRelative\\(").Count,
                    Is.GreaterThanOrEqualTo(2),
                    $"{path} のForward receiverとShadowCasterを同じ線形Logical座標へ揃えます。");
                StringAssert.Contains("ApplyShadowBias",shader,
                    $"{path} のShadowCasterはURPの標準shadow biasを適用します。");
            }
        }

        /// <summary>BRG Shaderは追跡しない生成物なので、以前の生成が残っている前提にせず、ここで作ります。</summary>
        internal static string GeneratedShaderPath(){
            Shader source=AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            Assert.That(source,Is.Not.Null);
            Assert.That(Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.TryEnsureBrgShader(
                source,out Shader generated,out string reason),Is.True,reason);
            return AssetDatabase.GetAssetPath(generated);
        }
    }
}

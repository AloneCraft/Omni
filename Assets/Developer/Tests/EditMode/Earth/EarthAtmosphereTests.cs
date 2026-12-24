using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Earth.Editor;

namespace Omni.Earth.Tests{
    /// <summary>
    /// 地球の大気: C# の参照実装とシェーダーが同じ定数を使うこと、参照実装が物理的に妥当な値を返すこと、
    /// シェーダーがブラウザ版(WebGPU)で動かない機能と、分割投影を考慮しない深度の戻し方を使わないことを確かめる。
    /// </summary>
    public sealed class EarthAtmosphereTests{
        private const string CommonPath=EarthSceneBuilder.Folder+"/Shaders/Common/EarthAtmosphere.hlsl";
        private const double Ground=EarthDefinition.RadiusMeters*0.001;

        private static string Read(string path)=>File.ReadAllText(path);

        private static double[] ShaderVector(string source,string name){
            Match m=Regex.Match(source,@"static const float3 "+name+@"\s*=\s*float3\(([^)]*)\)");
            Assert.That(m.Success,Is.True,name+" がシェーダーにありません。");
            string[] parts=m.Groups[1].Value.Split(',');
            return new[]{Parse(parts[0]),Parse(parts[1]),Parse(parts[2])};
        }

        private static double ShaderScalar(string source,string name){
            Match m=Regex.Match(source,@"static const float "+name+@"\s*=\s*([-0-9.eE]+)");
            Assert.That(m.Success,Is.True,name+" がシェーダーにありません。");
            return Parse(m.Groups[1].Value);
        }

        private static double Parse(string text)=>double.Parse(text.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture);

        [Test]
        public void ShaderConstants_MatchTheReferenceModel(){
            string source=Read(CommonPath);
            Assert.That(ShaderVector(source,"EarthRayleighScattering"),Is.EqualTo(EarthAtmosphereModel.RayleighScattering).Within(1e-12));
            Assert.That(ShaderVector(source,"EarthOzoneAbsorption"),Is.EqualTo(EarthAtmosphereModel.OzoneAbsorption).Within(1e-12));
            Assert.That(ShaderScalar(source,"EarthMieScattering"),Is.EqualTo(EarthAtmosphereModel.MieScattering).Within(1e-12));
            Assert.That(ShaderScalar(source,"EarthMieAbsorption"),Is.EqualTo(EarthAtmosphereModel.MieAbsorption).Within(1e-12));
            StringAssert.Contains("#define EARTH_TRANSMITTANCE_WIDTH "+EarthAtmosphereModel.TransmittanceWidth,source);
            StringAssert.Contains("#define EARTH_TRANSMITTANCE_HEIGHT "+EarthAtmosphereModel.TransmittanceHeight,source);
            StringAssert.Contains("#define EARTH_SKYVIEW_WIDTH "+EarthAtmosphereModel.SkyViewWidth,source);
            StringAssert.Contains("#define EARTH_SKYVIEW_HEIGHT "+EarthAtmosphereModel.SkyViewHeight,source);
            StringAssert.Contains("#define EARTH_MULTISCATTERING_SIZE "+EarthSkyRenderer.MultiScatteringSize,source);
            StringAssert.Contains("#define EARTH_IRRADIANCE_WIDTH "+EarthSkyRenderer.SkyIrradianceWidth,source);
        }

        // 真上の太陽は、地表で青が最も弱まり、赤が最も残る。値は Rayleigh の光学的厚さ(係数 × 8 km)から見積もれる範囲に入る。
        [Test]
        public void Transmittance_AtTheZenith_IsReddenedWithinThePhysicalRange(){
            double[] t=EarthAtmosphereModel.Transmittance(Ground,Ground,1);
            Assert.That(t[0],Is.GreaterThan(t[1]));
            Assert.That(t[1],Is.GreaterThan(t[2]));
            Assert.That(t[0],Is.InRange(0.90,0.97),"赤");
            Assert.That(t[2],Is.InRange(0.70,0.80),"青");
        }

        // 太陽が低いほど、光は弱く、赤くなる(夕焼け)。地平線より下は 0。
        [Test]
        public void Transmittance_FallsAndReddensTowardTheHorizon(){
            double[] high=EarthAtmosphereModel.Transmittance(Ground,Ground,1);
            double[] low=EarthAtmosphereModel.Transmittance(Ground,Ground,Math.Cos(85*Math.PI/180));
            double[] horizon=EarthAtmosphereModel.Transmittance(Ground,Ground,Math.Cos(89.9*Math.PI/180));
            Assert.That(EarthAtmosphereModel.Luminance(low),Is.LessThan(EarthAtmosphereModel.Luminance(high)));
            Assert.That(EarthAtmosphereModel.Luminance(horizon),Is.LessThan(EarthAtmosphereModel.Luminance(low)));
            Assert.That(low[2]/low[0],Is.LessThan(high[2]/high[0]),"低い太陽ほど青が赤より弱まる");
            double[] below=EarthAtmosphereModel.Transmittance(Ground,Ground,-0.1);
            Assert.That(below,Is.EqualTo(new double[]{0,0,0}));
        }

        // 大気の外から太陽を見る向きが大気を通らなければ、弱まらない。地球の裏側は 0。
        [Test]
        public void SunTransmittance_OutsideTheAtmosphere(){
            double far=Ground+20000;
            Assert.That(EarthAtmosphereModel.SunTransmittance(Ground,far,0,0,1,0,0),Is.EqualTo(new double[]{1,1,1}));
            double[] behind=EarthAtmosphereModel.SunTransmittance(Ground,-(Ground+0.5),0,0,1,0,0);
            Assert.That(behind,Is.EqualTo(new double[]{0,0,0}));
        }

        // ブラウザ版(WebGPU)で動かない機能を使わない。
        [Test]
        public void EarthShaders_AvoidFeaturesUnavailableOnWebGpu(){
            foreach(string path in Directory.GetFiles(EarthSceneBuilder.Folder+"/Shaders","*",SearchOption.AllDirectories)){
                if(!path.EndsWith(".shader",StringComparison.Ordinal)&&!path.EndsWith(".hlsl",StringComparison.Ordinal)){continue;}
                string code=StripComments(Read(path));
                StringAssert.DoesNotContain("use_dxc",code,path);
                StringAssert.DoesNotContain("#pragma kernel",code,path);
                StringAssert.DoesNotContain("StructuredBuffer",code,path);
                StringAssert.DoesNotContain("SHADER_API_WEBGPU",code,path);
            }
            // LUT は 16 bit 浮動小数(32 bit 浮動小数は WebGPU で補間できない)。
            string renderer=StripComments(Read(EarthSceneBuilder.Folder+"/Runtime/Sky/EarthSkyRenderer.cs"));
            StringAssert.DoesNotContain("R32G32B32A32_SFloat",renderer);
        }

        // 深度バッファから位置を戻すときは、本体と同じ手順(分割投影を考慮する OmniRadialResolveMappedView)を通す。
        // カメラの逆行列だけで戻すと、Radial の分割投影で距離が短く出る。
        [Test]
        public void SkyComposite_ReconstructsDepthThroughTheSplitProjectionPath(){
            const string depthInclude="Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthAttachmentDepth.hlsl";
            StringAssert.Contains("#include \""+depthInclude+"\"",StripComments(Read(EarthSceneBuilder.SkyShaderPath)));
            string code=StripComments(Read(depthInclude));
            StringAssert.Contains("OmniRadialResolveMappedView",code);
            StringAssert.Contains("OmniRadialSplitProjectionEnabled",code);
            StringAssert.Contains("OmniRadialScreenToPhysicalCameraRelative",code);
        }

        private static string StripComments(string source){
            source=Regex.Replace(source,@"/\*.*?\*/","",RegexOptions.Singleline);
            return Regex.Replace(source,@"//[^\n]*","");
        }
    }
}

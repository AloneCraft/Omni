using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using Omni.VersionedConversion;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 写像後の位置のままで照明を計算する自作のシェーダーを断り、位置を使わない照明と、変換ずみの照明は通すことを検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniUnconvertedLightingTests
    {
        private const string Folder = "Assets/__OmniUnconvertedLighting";
        private const string ShaderPath = Folder + "/Custom.shader";
        private const string Urp = "Packages/com.unity.render-pipelines.universal/";

        private const string Varyings = @"
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };
            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = p.positionCS;
                output.positionWS = p.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }";

        private const string PbrFragment = @"
            half4 frag(Varyings input) : SV_Target
            {
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                SurfaceData surfaceData = (SurfaceData)0;
                return UniversalFragmentPBR(inputData, surfaceData);
            }";

        private const string PointLightFragment = @"
            half4 frag(Varyings input) : SV_Target
            {
                Light light = GetAdditionalLight(0, input.positionWS);
                return half4(light.color * light.distanceAttenuation, 1);
            }";

        private const string UnlitFragment = "half4 frag(Varyings input) : SV_Target { return 1; }";

        [Test]
        public void LightingInTheShaderText_IsRejectedWithTheReason()
        {
            string error = Reject(Shader(Pass(Varyings + PbrFragment)));
            StringAssert.Contains("Forward", error);
            StringAssert.Contains("UniversalFragmentPBR", error);
            StringAssert.Contains(ShaderPath, error);
        }

        [Test]
        public void LightingInAnIncludedFile_IsRejectedWithItsPath()
        {
            string error = Reject(
                Shader(Pass("#include \"Lighting/Outer.hlsl\"\n" + Varyings + UnlitFragment.Replace("return 1;", "return Shade(input.positionWS);"))),
                (Folder + "/Lighting/Outer.hlsl", "#include \"Inner.hlsl\"\nhalf4 Shade(float3 p) { return Inner(p); }"),
                (Folder + "/Lighting/Inner.hlsl", "half4 Inner(float3 p) { return GetAdditionalLight(0, p).color.rgbb; }"));
            StringAssert.Contains(Folder + "/Lighting/Inner.hlsl", error);
            StringAssert.Contains("GetAdditionalLight", error);
        }

        [Test]
        public void LocalFileNamedLikeTheUrpPass_IsRejected()
        {
            StringAssert.Contains(Folder + "/LitForwardPass.hlsl", Reject(
                Shader(Pass("#include \"LitForwardPass.hlsl\"")),
                (Folder + "/LitForwardPass.hlsl", Varyings + PbrFragment)));
        }

        [Test]
        public void HandwrittenPassNextToAUrpPass_IsRejected()
        {
            StringAssert.Contains("Custom", Reject(Shader(LitPass() + Pass(Varyings + PbrFragment, "Custom"))));
        }

        [Test]
        public void UrpLitPassReadThroughAnOwnFile_IsRejected()
        {
            StringAssert.Contains("LitForwardPass.hlsl", Reject(
                Shader(Pass("#include \"Own.hlsl\"", vertex: "LitPassVertex", fragment: "LitPassFragment")),
                (Folder + "/Own.hlsl", $"#include \"{Urp}Shaders/LitInput.hlsl\"\n#include \"{Urp}Shaders/LitForwardPass.hlsl\"")));
        }

        [Test]
        public void UnityGrassPasses_AreRejectedBecauseTheirLightingIsNotConverted()
        {
            string path = Urp + "Shaders/Terrain/WavingGrass.shader";
            string source = File.ReadAllText(Omni.Converter.UnityAssetPathResolver.GetFullPath(path))
                .Replace("Shader \"Hidden/", "Shader \"Custom/");
            StringAssert.Contains("WavingGrassPasses.hlsl", Reject(source));
        }

        [TestCase("GetMainLight(TransformWorldToShadowCoord(input.positionWS))")]
        [TestCase("GetMainLight(float4(input.positionWS, 1))")]
        [TestCase("GetAdditionalLight(0, input.positionWS)")]
        public void LightThatUsesThePosition_IsRejected(string light)
        {
            Reject(Shader(Pass(Varyings + LightFragment(light))));
        }

        [Test]
        public void LightingBehindAMacro_IsRejected()
        {
            StringAssert.Contains("GetAdditionalLight", Reject(Shader(Pass(
                "#define OWN_LIGHT(p) GetAdditionalLight(0, p)\n" + Varyings + LightFragment("OWN_LIGHT(input.positionWS)")))));
        }

        [Test]
        public void DirectionalLightWithoutShadows_IsAccepted()
        {
            Accept(Shader(Pass(Varyings + LightFragment("GetMainLight()"))));
        }

        [Test]
        public void LightingThatNoEntryReaches_IsAccepted()
        {
            Accept(Shader(Pass(
                    "#include \"Library.hlsl\"\n// UniversalFragmentPBR(inputData, surfaceData)\n" + Varyings + UnlitFragment)),
                (Folder + "/Library.hlsl", "half3 Unused(float3 p) { return GetAdditionalLight(0, p).color; }"));
        }

        [Test]
        public void OwnFunctionWithAUrpName_IsJudgedByItsBody()
        {
            Accept(Shader(Pass(
                "half3 VertexLighting(float3 p) { return 1; }\n" + Varyings +
                UnlitFragment.Replace("return 1;", "return VertexLighting(input.positionWS).rgbb;"))));
        }

        [Test]
        public void UrpLitPass_IsAccepted()
        {
            Accept(Shader(LitPass()));
        }

        [Test]
        public void OwnFragmentOnTheConvertedUrpInput_IsAccepted()
        {
            // Unity Toon と同じ形です。位置は、変換ずみの LitForwardPass の InitializeInputData から受け取ります。
            Accept(Shader(Pass(
                $"#include \"{Urp}Shaders/LitInput.hlsl\"\n#include \"{Urp}Shaders/LitForwardPass.hlsl\"\n#include \"Own.hlsl\"",
                vertex: "LitPassVertex")),
                (Folder + "/Own.hlsl",
                    "half4 frag(Varyings input) : SV_Target { InputData inputData; InitializeInputData(input, 0, inputData);" +
                    " return GetAdditionalLight(0, inputData.positionWS).color.rgbb; }"));
        }

        [Test]
        public void RejectedShader_IsStaleEvenWhenAnOldCopyRemains()
        {
            string output = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(ShaderPath);
            try
            {
                Directory.CreateDirectory(Folder);
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                string source = Shader(Pass(Varyings + PointLightFragment));
                File.WriteAllText(ShaderPath, source);
                File.WriteAllText(output, OmniShaderGenerator.PatchForGeneration(source, ShaderPath).Text);

                Assert.IsTrue(OmniShaderGenerator.IsGeneratedShaderStale(ShaderPath, out string reason));
                StringAssert.Contains("GetAdditionalLight", reason);
            }
            finally
            {
                UnityEditor.AssetDatabase.DeleteAsset(output);
                File.Delete(output);
                File.Delete(output + ".meta");
                Directory.Delete(Folder, true);
                File.Delete(Folder + ".meta");
                string outputFolder = Path.GetDirectoryName(output);
                if (Directory.GetFileSystemEntries(outputFolder).Length == 0)
                {
                    Directory.Delete(outputFolder);
                    File.Delete(outputFolder + ".meta");
                }
            }
        }

        private static string LightFragment(string light) =>
            "half4 frag(Varyings input) : SV_Target { Light light = " + light + "; return half4(light.color, 1); }";

        private static string LitPass() => Pass(
            $"#include \"{Urp}Shaders/LitInput.hlsl\"\n#include \"{Urp}Shaders/LitForwardPass.hlsl\"",
            "Lit", "LitPassVertex", "LitPassFragment");

        private static string Pass(string body, string name = "Forward", string vertex = "vert", string fragment = "frag") => $@"
        Pass
        {{
            Name ""{name}""
            Tags {{ ""LightMode"" = ""UniversalForward"" }}
            HLSLPROGRAM
            #pragma vertex {vertex}
            #pragma fragment {fragment}
            #include ""{Urp}ShaderLibrary/Core.hlsl""
            #include ""{Urp}ShaderLibrary/Lighting.hlsl""
            {body}
            ENDHLSL
        }}";

        private static string Shader(string passes) => @"Shader ""Tests/UnconvertedLighting""
{
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" }" + passes + @"
    }
}";

        private static string Reject(string source, params (string Path, string Text)[] files)
        {
            Assert.IsFalse(Validate(source, files, out string error), "断られるべきシェーダーが通りました。");
            StringAssert.Contains("URP Lit Shader", error);
            return error;
        }

        private static void Accept(string source, params (string Path, string Text)[] files)
        {
            Assert.IsTrue(Validate(source, files, out string error), error);
        }

        private static bool Validate(string source, (string Path, string Text)[] files, out string error)
        {
            var fs = new OverlayFileSystem(files);
            ShaderConversionResult patched = new VersionedShaderConverter().Patch(source, ShaderPath, "Tests/Custom", fs);
            Assert.IsTrue(patched.Parsed);
            return OmniShaderPipelineValidator.TryValidateContract(source, ShaderPath, patched, out error, fs);
        }

        private sealed class OverlayFileSystem : IShaderFileSystem, IShaderSourceAccess
        {
            private readonly UnityShaderFileSystem _project = new UnityShaderFileSystem();
            private readonly Dictionary<string, string> _files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            internal OverlayFileSystem((string Path, string Text)[] files)
            {
                foreach ((string path, string text) in files) _files[path] = text;
            }

            public bool Exists(string path) => _files.ContainsKey(path) || _project.Exists(path);
            public string ReadAllText(string path) =>
                _files.TryGetValue(path, out string text) ? text : _project.ReadAllText(path);
            public bool IsEngineInclude(string path) => _project.IsEngineInclude(path);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 元シェーダーのフォルダ基準でしか解決できない入れ子の include を、複製先でも解決できる形へ直します
    /// （Unity Toon Shader の <c>BuiltIn/BuiltInToonMode.hlsl</c> が <c>BuiltIn/UCTS_ShadingGradeMap.cginc</c> を書く例）。
    /// </summary>
    [TestFixture]
    public sealed class HlslShaderRelativeIncludeForkTests
    {
        private const string Shader = "Packages/com.test.toon/Runtime/Shaders/Toon.shader";

        private sealed class FakeFileSystem : IShaderFileSystem
        {
            internal readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public bool Exists(string logicalPath) => logicalPath != null && Files.ContainsKey(logicalPath);
            public string ReadAllText(string logicalPath) =>
                logicalPath != null && Files.TryGetValue(logicalPath, out string text) ? text : null;
            public bool IsEngineInclude(string rawIncludePath) => false;
        }

        private static FakeFileSystem ToonFiles()
        {
            var fs = new FakeFileSystem();
            fs.Files["Packages/com.test.toon/Runtime/Shaders/BuiltIn/Mode.hlsl"] =
                "#include \"BuiltIn/Grade.cginc\"\n#include \"Own.cginc\"\n";
            fs.Files["Packages/com.test.toon/Runtime/Shaders/BuiltIn/Grade.cginc"] = "// grade\n";
            fs.Files["Packages/com.test.toon/Runtime/Shaders/BuiltIn/Own.cginc"] = "// own\n";
            fs.Files["Packages/com.test.toon/Runtime/Shaders/Plain.hlsl"] = "#include \"BuiltIn/Own.cginc\"\n";
            return fs;
        }

        [Test]
        public void Apply_ForksFileWhoseIncludeIsRelativeToTheShaderFolder()
        {
            FakeFileSystem fs = ToonFiles();
            string patched = "#include \"Packages/com.test.toon/Runtime/Shaders/BuiltIn/Mode.hlsl\"\n";

            HlslShaderRelativeIncludeFork.Result result = HlslShaderRelativeIncludeFork.Apply(patched, Shader, fs);

            string sidecarPath = HlslSidecarMaterializer.DestinationPathFor(
                "Packages/com.test.toon/Runtime/Shaders/BuiltIn/Mode.hlsl");
            Assert.That(result.Text, Does.Contain(sidecarPath), "シェーダー本文はsidecarを参照します");
            Assert.That(result.Sidecars.Count, Is.EqualTo(1));
            string sidecar = result.Sidecars.Single().Value;
            Assert.That(sidecar, Does.Contain("\"Packages/com.test.toon/Runtime/Shaders/BuiltIn/Grade.cginc\""),
                "シェーダー基準のincludeは論理パスへ直す");
            Assert.That(sidecar, Does.Contain("\"Packages/com.test.toon/Runtime/Shaders/BuiltIn/Own.cginc\""),
                "自身のフォルダ基準だったincludeも、複製先から解決できるよう論理パスへ揃える");
        }

        [Test]
        public void Apply_LeavesFilesWithoutShaderRelativeIncludesUntouched()
        {
            FakeFileSystem fs = ToonFiles();
            string patched = "#include \"Packages/com.test.toon/Runtime/Shaders/Plain.hlsl\"\n";

            HlslShaderRelativeIncludeFork.Result result = HlslShaderRelativeIncludeFork.Apply(patched, Shader, fs);

            Assert.That(result.Text, Is.EqualTo(patched));
            Assert.That(result.Sidecars, Is.Empty);
        }

        [Test]
        public void Apply_DoesNotWalkUrpOwnedFiles()
        {
            var fs = new FakeFileSystem();
            fs.Files["Packages/com.unity.render-pipelines.universal/Shaders/A.hlsl"] = "#include \"B.hlsl\"\n";
            string patched = "#include \"Packages/com.unity.render-pipelines.universal/Shaders/A.hlsl\"\n";

            HlslShaderRelativeIncludeFork.Result result = HlslShaderRelativeIncludeFork.Apply(
                patched, "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader", fs);

            Assert.That(result.Text, Is.EqualTo(patched));
            Assert.That(result.Sidecars, Is.Empty);
        }

        [Test]
        public void Apply_ForksLegacyClearCoatForwardWithSeparateLightingPosition()
        {
            const string pass = "Assets/Coat/Shaders/LitForwardPass.hlsl";
            var fs = new FakeFileSystem();
            fs.Files[pass] = LegacyClearCoatPass;
            fs.Files["Assets/Coat/ShaderLibrary/Lighting.hlsl"] = "// lighting\n";
            var result = HlslShaderRelativeIncludeFork.Apply(
                "#include \"" + pass + "\"\n", "Assets/Coat/Shaders/Lit.shader", fs);

            Assert.That(result.FailureReason, Is.Null);
            var sidecar = result.Sidecars.Single();
            Assert.That(result.Text, Does.Contain(sidecar.Key));
            Assert.That(sidecar.Value, Does.Contain("\"Assets/Coat/ShaderLibrary/Lighting.hlsl\""));
            Assert.That(sidecar.Value, Does.Contain("OmniGetLogicalViewDirection(input.positionOS.xyz)"));
            Assert.That(sidecar.Value, Does.Contain("lightingInput.positionWS = _OmniRadialTrueWS"));
            Assert.That(sidecar.Value, Does.Contain("VertexLighting(lightingInput.positionWS"));
            Assert.That(sidecar.Value, Does.Contain("output.positionWS = lightingInput.positionWS;"));
            Assert.That(sidecar.Value, Does.Contain("float omniFogClipZ = vertexInput.positionCS.z;"));
            Assert.That(sidecar.Value, Does.Contain("omniFogClipZ = TransformWorldToHClip(lightingInput.positionWS).z;"));
            Assert.That(sidecar.Value, Does.Contain("ComputeFogFactor(omniFogClipZ)"));
            Assert.That(sidecar.Value, Does.Contain("GetShadowCoord(lightingInput)"));
            Assert.That(sidecar.Value, Does.Contain("output.positionCS = vertexInput.positionCS;"));
        }

        [Test]
        public void Apply_RejectsChangedClearCoatLightingAnchorWithoutPublishingSidecars()
        {
            const string pass = "Assets/Coat/Shaders/LitForwardPass.hlsl";
            var fs = new FakeFileSystem();
            fs.Files[pass] = LegacyClearCoatPass.Replace("output.positionWS = vertexInput.positionWS;",
                "output.positionWS = SomeOtherPosition();");
            fs.Files["Assets/Coat/ShaderLibrary/Lighting.hlsl"] = "// lighting\n";
            var result = HlslShaderRelativeIncludeFork.Apply(
                "#include \"" + pass + "\"\n", "Assets/Coat/Shaders/Lit.shader", fs);

            Assert.That(result.FailureReason, Does.Contain("forward lighting contract changed"));
            Assert.That(result.Sidecars, Is.Empty);
            Assert.That(result.Text, Is.Null);
        }

        private const string UnityToonRoot = "Packages/com.unity.toonshader/Runtime/Shaders/";
        private const string UnityToonBody = UnityToonRoot + "URP/UniversalToonBody.hlsl";
        private const string ToonFeather = "UniversalToonBodyDoubleShadeWithFeather.hlsl";
        private const string ToonGrade = "UniversalToonBodyShadingGradeMap.hlsl";

        [Test]
        public void Apply_UnityToonFacePlaneUsesLocalDxcValuesAndPreservesFallback()
        {
            var files = UnityToonFiles();
            string input = ToonShader(patchedFacePlane: true) + ToonShader(patchedFacePlane: false);
            input = "Shader \"Fixture/Toon\" {\n" + input + "\n}";

            var result = HlslShaderRelativeIncludeFork.Apply(input, UnityToonRoot + "UnityToon.shader", files);

            Assert.That(result.FailureReason, Is.Null);
            Assert.That(result.Sidecars.Count, Is.EqualTo(3));
            Assert.That(result.Text.Split(new[] { "#include \"" + UnityToonBody + "\"" }, StringSplitOptions.None).Length, Is.EqualTo(2),
                "The standard SubShader must continue to include the authored body.");
            Assert.That(result.Text, Does.Contain("#pragma use_dxc"));
            var root = result.Sidecars.Single(x => x.Key.EndsWith("/UniversalToonBody.hlsl", StringComparison.Ordinal));
            Assert.That(result.Text, Does.Contain(root.Key));
            Assert.That(root.Value, Does.Contain("o.pos = TransformObjectToHClip(v.vertex.xyz);"));
            Assert.That(root.Value, Does.Contain("o.uv0 *= o.omniUvWeight;"));
            Assert.That(root.Value, Does.Contain("o.omniToonDepthPositionOS = OmniRadialInvariantDepthPosition(v.vertex.xyz);"));
            foreach (var variant in result.Sidecars.Where(x => x.Key != root.Key))
            {
                Assert.That(root.Value, Does.Contain(variant.Key));
                Assert.That(variant.Value, Does.Contain("input.omniDepthPositionOS = i.omniToonDepthPositionOS;"));
                Assert.That(variant.Value, Does.Contain("inout float2 omniShadeSteps"));
                Assert.That(variant.Value, Does.Contain("omniShadeSteps = saturate(omniShadeSteps + _StepOffset);"));
                Assert.That(variant.Value, Does.Contain("!USE_CLUSTER_LIGHT_LOOP && !USE_FORWARD_PLUS"));
                Assert.That(variant.Value, Does.Contain("omniShadeSteps.y;"));
                Assert.That(variant.Value, Does.Contain("i.uv0 *= invUvWeight;"));
                Assert.That(variant.Value, Does.Contain("float omniMatCapRotation = _Rotate_MatCapUV;"));
                Assert.That(variant.Value, Does.Contain("omniMatCapRotation = -1 * omniMatCapRotation;"));
                Assert.That(variant.Value, Does.Contain("float3 emissive = 0;"));
                Assert.That(variant.Value, Does.Contain(UnityToonRoot + "UTSLighting.hlsl"));
                Assert.That(variant.Value, Does.Not.Contain("_Rotate_MatCapUV ="));
            }
        }

        [Test]
        public void Apply_UnityToonWithoutFacePlaneLeavesAuthoredBody()
        {
            var input = "Shader \"Fixture/Toon\" {\n" + ToonShader(patchedFacePlane: false) + "\n}";
            var result = HlslShaderRelativeIncludeFork.Apply(input, UnityToonRoot + "UnityToon.shader", UnityToonFiles());
            Assert.That(result.Text, Is.EqualTo(input));
            Assert.That(result.Sidecars, Is.Empty);
        }

        [TestCase("raster")]
        [TestCase("lighting")]
        public void Apply_UnityToonWithUnrecognizedProjectionOrLightingPublishesNoSidecars(string changed)
        {
            var fs = UnityToonFiles();
            if (changed == "raster")
                fs.Files[UnityToonBody] = fs.Files[UnityToonBody].Replace("UnityObjectToClipPos(v.vertex)", "CustomProjection(v.vertex)");
            else
            {
                string grade = UnityToonRoot + "URP/" + ToonGrade;
                fs.Files[grade] = fs.Files[grade].Replace("InitializeInputData(", "InitializeCustomInputData(");
            }
            var shader = "Shader \"Fixture/Toon\" {\n" + ToonShader(patchedFacePlane: true) + "\n}";
            var result = HlslShaderRelativeIncludeFork.Apply(shader, UnityToonRoot + "UnityToon.shader", fs);
            Assert.That(result.FailureReason, Is.Not.Empty);
            Assert.That(result.Text, Is.Null);
            Assert.That(result.Sidecars, Is.Empty);
        }

        private static string ToonShader(bool patchedFacePlane)
        {
            string face = patchedFacePlane
                ? HlslRadialFacePlaneRewrite.ProgramPragmas + "#include \"" +
                  HlslRadialFacePlaneRewrite.DestinationPathFor(
                      "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl") + "\"\n"
                : "";
            return "SubShader { Pass {\nHLSLPROGRAM\n" + face +
                "#include \"" + UnityToonBody + "\"\nENDHLSL\n} }\n";
        }

        private static FakeFileSystem UnityToonFiles()
        {
            var files = new FakeFileSystem();
            files.Files[UnityToonRoot + "UTSLighting.hlsl"] = "// shared code";
            files.Files[UnityToonBody] = "struct VertexOutput { float4 pos : SV_POSITION; };\n" +
                "void vert() { o.pos = UnityObjectToClipPos(v.vertex); }\n#if _SHADINGGRADEMAP\n#include \"" + ToonGrade +
                "\"\n#else\n#include \"" + ToonFeather + "\"\n#endif\n";
            const string variant = "#include \"../../Shaders/UTSLighting.hlsl\"\n" +
                "float3 frag() {\n" +
                "    const float2 Set_UV0 = i.uv0;\n" +
                "    InitializeInputData(input, surfaceData.normalTS, inputData);\n" +
                "    float3 _Right_Axis = cross(_Camera_Front, _Up_Unit);\n" +
                "    _Rotate_MatCapUV = -1 * _Rotate_MatCapUV;\n" +
                "    float rotation = (_Rotate_MatCapUV * 3.141592654);\n" +
                "#ifdef _EMISSIVE_SIMPLE\n    emissive = 1;\n#endif\n    return emissive;\n}\n";
            string WithAdditionalLights(bool grade)
            {
                string fn = grade ? "ProcessAdditionalLightSG" : "ProcessAdditionalLight";
                string steps = grade
                    ? "float firstShadeColorStep = saturate(_1st_ShadeColor_Step + _StepOffset);\n" +
                      "float secondShadeColorStep = saturate(_2nd_ShadeColor_Step + _StepOffset);"
                    : "float baseColorStep = saturate(_BaseColor_Step + _StepOffset);\n" +
                      "float shadeColorStep = saturate(_ShadeColor_Step + _StepOffset);";
                string call = $"float3 perLightContribution = {fn}(index);";
                return $"float3 {fn}(uint index) {{\n{steps}\nreturn 0;\n}}\n" +
                    variant.Replace("float3 frag() {", "float3 frag() {\nfloat3 pointLightColor = 0;\n" +
                        "#if USE_CLUSTER_LIGHT_LOOP\n" + call + "\n#endif\n{\n" + call + "\n}");
            }

            files.Files[UnityToonRoot + "URP/" + ToonFeather] = WithAdditionalLights(false);
            files.Files[UnityToonRoot + "URP/" + ToonGrade] = WithAdditionalLights(true);
            return files;
        }


        private const string LegacyClearCoatPass =
            "#ifndef LIGHTWEIGHT_FORWARD_LIT_PASS_INCLUDED\n" +
            "#include \"../ShaderLibrary/Lighting.hlsl\"\n" +
            "Varyings LitPassVertex(Attributes input) {\n" +
            "    half3 viewDirWS = GetCameraPositionWS() - vertexInput.positionWS;\n" +
            "    half3 vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS);\n" +
            "    half fogFactor = ComputeFogFactor(vertexInput.positionCS.z);\n" +
            "    output.positionWS = vertexInput.positionWS;\n" +
            "    output.shadowCoord = GetShadowCoord(vertexInput);\n" +
            "    output.positionCS = vertexInput.positionCS;\n" +
            "}\nSurfaceDataAdvanced surfaceData;\n" +
            "half4 color = LightweightFragmentAdvanced(inputData, surfaceData);\n";
    }
}

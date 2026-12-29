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
        public void Apply_LegacyClearCoatWritesTheSameFragmentDepthAsStandardLit()
        {
            const string pass = "Assets/Coat/Shaders/LitForwardPass.hlsl";
            var fs = new FakeFileSystem();
            fs.Files[pass] = LegacyClearCoatPass;
            fs.Files["Assets/Coat/ShaderLibrary/Lighting.hlsl"] = "// lighting\n";
            string SubShader(string tags) => "SubShader { " + tags + " Pass { HLSLPROGRAM\n#include \"" + pass +
                "\"\nENDHLSL } }\n";
            var result = HlslShaderRelativeIncludeFork.Apply("Shader \"Fixture/Coat\" {\n" +
                SubShader("Tags { \"OmniRadialDepth\" = \"FacePlane\" }") + SubShader("Tags { \"OmniRadial\" = \"True\" }") + "}",
                "Assets/Coat/Shaders/Lit.shader", fs);

            Assert.That(result.FailureReason, Is.Null);
            var sidecar = result.Sidecars.Single();
            Assert.That(sidecar.Value, Does.Contain("out float outputDepth : SV_Depth"));
            Assert.That(sidecar.Value, Does.Contain("outputDepth = OmniFacePlaneDepth(omniHit);"));
            Assert.That(sidecar.Value, Does.Contain(HlslRadialDepthRewrite.FragmentDepthAssignment));
            // 画面座標と奥行き用の位置は同じ倍率にする。片方だけだと三角形の途中で位置がずれる。
            Assert.That(sidecar.Value, Does.Contain("output.positionCS *= omniScale;"));
            Assert.That(sidecar.Value, Does.Contain("output.omniDepthPositionOS *= omniScale;"));
            // 交点の計算は、交点方式の SubShader だけで使う。
            Assert.That(result.Text.Split(new[] { "OMNI_LEGACY_LIT_FACE_PLANE" }, StringSplitOptions.None).Length, Is.EqualTo(2));
            Assert.That(result.Text.IndexOf("OMNI_LEGACY_LIT_FACE_PLANE", StringComparison.Ordinal),
                Is.LessThan(result.Text.LastIndexOf("SubShader", StringComparison.Ordinal)));
        }

        [Test]
        public void Apply_RejectsChangedClearCoatFragmentWithoutPublishingSidecars()
        {
            const string pass = "Assets/Coat/Shaders/LitForwardPass.hlsl";
            var fs = new FakeFileSystem();
            fs.Files[pass] = LegacyClearCoatPass.Replace("half4 LitPassFragment(Varyings input) : SV_Target",
                "half4 LitPassFragment(Varyings input, bool front : SV_IsFrontFace) : SV_Target");
            fs.Files["Assets/Coat/ShaderLibrary/Lighting.hlsl"] = "// lighting\n";
            var result = HlslShaderRelativeIncludeFork.Apply(
                "#include \"" + pass + "\"\n", "Assets/Coat/Shaders/Lit.shader", fs);

            Assert.That(result.FailureReason, Does.Contain("forward depth contract changed"));
            Assert.That(result.Sidecars, Is.Empty);
            Assert.That(result.Text, Is.Null);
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
            Assert.That(root.Value, Does.Contain(
                "o.pos = OmniFacePlaneRasterClip(OmniRadialLogicalNearRasterClip(TransformObjectToHClip(v.vertex.xyz)));"));
            Assert.That(root.Value, Does.Contain("nointerpolation float4 omniFacePosition : TEXCOORD13;"));
            Assert.That(root.Value, Does.Contain("o.uv0 *= o.omniUvWeight;"));
            Assert.That(root.Value, Does.Contain("o.omniToonDepthPositionOS = OmniRadialInvariantDepthPosition(v.vertex.xyz);"));
            // 画面座標と位置の補間の重みがずれると、影の縁が動く。
            Assert.That(root.Value, Does.Contain("o.pos *= omniScale;"));
            Assert.That(root.Value, Does.Contain("o.omniToonDepthPositionOS *= omniScale;"));
            foreach (var variant in result.Sidecars.Where(x => x.Key != root.Key))
            {
                Assert.That(root.Value, Does.Contain(variant.Key));
                Assert.That(variant.Value, Does.Contain("input.omniDepthPositionOS = i.omniToonDepthPositionOS;"));
                // 深度を先書きする設定で色が消えないよう、DepthNormals と同じ深度を書く。
                Assert.That(variant.Value, Does.Contain("out float omniOutputDepth : SV_Depth"));
                Assert.That(variant.Value, Does.Contain("omniOutputDepth = OmniFacePlaneDepth(omniHit);"));
                Assert.That(variant.Value, Does.Contain("inout float2 omniShadeSteps"));
                Assert.That(variant.Value, Does.Contain("omniShadeSteps = saturate(omniShadeSteps + _StepOffset);"));
                // 標準の描画は Forward+ でも境界値を引き継ぐ。
                Assert.That(variant.Value, Does.Not.Contain("!USE_CLUSTER_LIGHT_LOOP"));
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

        // DXC は材質の値への代入を受け付けない。輪郭線の頂点と画素は局所値だけを書き換える。
        [Test]
        public void Apply_UnityToonOutlineDoesNotWriteMaterialValues()
        {
            FakeFileSystem files = UnityToonFiles();
            files.Files[UnityToonOutline] = OutlineSource;

            var result = HlslShaderRelativeIncludeFork.Apply(OutlineShader(false), UnityToonRoot + "UnityToon.shader", files);

            Assert.That(result.FailureReason, Is.Null);
            string outline = result.Sidecars.Single(x => x.Key.EndsWith("/UniversalToonOutline.hlsl", StringComparison.Ordinal)).Value;
            Assert.That(outline, Does.Not.Match(@"(?m)^\s*(_Offset_Z|_Color)\s*="));
            Assert.That(outline, Does.Contain("float omniOffsetZ = _Offset_Z * -0.01;"));
            Assert.That(outline, Does.Contain("float omniOffsetZ = _Offset_Z * 0.01;"));
            Assert.That(outline.Split(new[] { "OmniToonOutlineProjection(outlinePositionOS, omniOffsetZ, _ClipCameraPos.z, " },
                StringSplitOptions.None).Length, Is.EqualTo(3));
        }

        // 色が交点の深度を書く SubShader だけで、輪郭も同じ深度を書く。片方だけだと輪郭が本体を覆う。
        [TestCase(true)]
        [TestCase(false)]
        public void Apply_UnityToonOutlineWritesFaceDepthOnlyWithFacePlaneColor(bool facePlane)
        {
            FakeFileSystem files = UnityToonFiles();
            files.Files[UnityToonOutline] = OutlineSource;

            var result = HlslShaderRelativeIncludeFork.Apply(OutlineShader(facePlane), UnityToonRoot + "UnityToon.shader", files);

            Assert.That(result.FailureReason, Is.Null);
            Assert.That(result.Text.Contains("#define OMNI_TOON_OUTLINE_DEPTH 1"), Is.EqualTo(facePlane));
            Assert.That(result.Text.Contains("#pragma use_dxc"), Is.EqualTo(facePlane));
            string outline = result.Sidecars.Single(x => x.Key.EndsWith("/UniversalToonOutline.hlsl", StringComparison.Ordinal)).Value;
            Assert.That(outline, Does.Contain("#if defined(OMNI_TOON_OUTLINE_DEPTH)\n    , out float omniOutputDepth : SV_Depth\n#endif"));
            Assert.That(outline, Does.Contain("omniOutputDepth = OmniFacePlaneDepth(omniHit);"));
        }

        [Test]
        public void Apply_UnityToonOutlineWithUnrecognizedOffsetPublishesNoSidecars()
        {
            FakeFileSystem files = UnityToonFiles();
            files.Files[UnityToonOutline] = OutlineSource.Replace("_Offset_Z * -0.01;", "_Offset_Z * -0.02;");

            var result = HlslShaderRelativeIncludeFork.Apply(OutlineShader(false), UnityToonRoot + "UnityToon.shader", files);

            Assert.That(result.FailureReason, Is.Not.Empty);
            Assert.That(result.Text, Is.Null);
            Assert.That(result.Sidecars, Is.Empty);
        }

        private const string UnityToonOutline = UnityToonRoot + "URP/UniversalToonOutline.hlsl";
        private const string OutlineSource =
            "#include \"../../Shaders/UTSLighting.hlsl\"\nstruct VertexOutput {\n    float3 bitangentDir : TEXCOORD3;\n};\n" +
            "VertexOutput vert(VertexInput v) {\n    VertexOutput o = (VertexOutput)0;\n" +
            "#if defined(UNITY_REVERSED_Z)\n    _Offset_Z = _Offset_Z * -0.01;\n#else\n    _Offset_Z = _Offset_Z * 0.01;\n#endif\n" +
            "#ifdef _OUTLINE_NML\n    o.pos = UnityObjectToClipPos(a);\n#else\n    o.pos = UnityObjectToClipPos(b);\n#endif\n" +
            "    o.pos.z = o.pos.z + _Offset_Z * _ClipCameraPos.z;\n    return o;\n}\n" +
            "float4 frag(VertexOutput i) : SV_Target {\n    _Color = _BaseColor;\n    return _BaseColor;\n}\n";

        private static string OutlineShader(bool facePlane) =>
            "Shader \"Fixture/Toon\" {\nSubShader { " + (facePlane ? "Tags { \"OmniRadialDepth\" = \"FacePlane\" } " : "") + "Pass {\nHLSLPROGRAM\n#include \"" +
            OmniProductPaths.Combine("Runtime/Sharders/RadialVertexInject.hlsl") + "\"\n#include \"" + UnityToonOutline + "\"\nENDHLSL\n} }\n}";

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
                "void frag(VertexOutput i, out float4 finalRGBA : SV_Target0) {\n" +
                "    const float3 normalDir = normalize(i.normalDir);\n" +
                "    const float2 Set_UV0 = i.uv0;\n" +
                "    InitializeInputData(input, surfaceData.normalTS, inputData);\n" +
                "    float3 _Right_Axis = cross(_Camera_Front, _Up_Unit);\n" +
                "    _Rotate_MatCapUV = -1 * _Rotate_MatCapUV;\n" +
                "    float rotation = (_Rotate_MatCapUV * 3.141592654);\n" +
                "#ifdef _EMISSIVE_SIMPLE\n    emissive = 1;\n#endif\n    finalRGBA = float4(emissive, 1);\n}\n";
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
                    variant.Replace("normalize(i.normalDir);\n", "normalize(i.normalDir);\nfloat3 pointLightColor = 0;\n" +
                        "#if USE_CLUSTER_LIGHT_LOOP\n" + call + "\n#endif\n{\n" + call + "\n}");
            }

            files.Files[UnityToonRoot + "URP/" + ToonFeather] = WithAdditionalLights(false);
            files.Files[UnityToonRoot + "URP/" + ToonGrade] = WithAdditionalLights(true);
            return files;
        }


        private const string LegacyClearCoatPass =
            "#ifndef LIGHTWEIGHT_FORWARD_LIT_PASS_INCLUDED\n" +
            "#include \"../ShaderLibrary/Lighting.hlsl\"\n" +
            "struct Varyings {\n    float4 positionCS               : SV_POSITION;\n};\n" +
            "Varyings LitPassVertex(Attributes input) {\n" +
            "    half3 viewDirWS = GetCameraPositionWS() - vertexInput.positionWS;\n" +
            "    half3 vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS);\n" +
            "    half fogFactor = ComputeFogFactor(vertexInput.positionCS.z);\n" +
            "    output.positionWS = vertexInput.positionWS;\n" +
            "    output.shadowCoord = GetShadowCoord(vertexInput);\n" +
            "    output.positionCS = vertexInput.positionCS;\n" +
            "}\nhalf4 LitPassFragment(Varyings input) : SV_Target\n{\n" +
            "    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);\nSurfaceDataAdvanced surfaceData;\n" +
            "half4 color = LightweightFragmentAdvanced(inputData, surfaceData);\n}\n";
    }
}

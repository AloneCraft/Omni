using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.ShaderLab;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    public sealed class RadialDepthTargetTests
    {
        [TestCase(GraphicsFormat.D24_UNorm, true)]
        [TestCase(GraphicsFormat.D24_UNorm_S8_UInt, true)]
        [TestCase(GraphicsFormat.D32_SFloat, false)]
        [TestCase(GraphicsFormat.D32_SFloat_S8_UInt, false)]
        [TestCase(GraphicsFormat.D16_UNorm, false)]
        [TestCase(GraphicsFormat.R32_SFloat, false)]
        public void CameraLinearDepth_RequiresD24Attachment(GraphicsFormat format, bool linear)
        {
            Assert.That(OmniCameraDepthSampling.IsLinearAttachmentFormat(format), Is.EqualTo(linear));
        }

        [TestCase(1f, 0f, 0.01f, 1.01f)]
        [TestCase(0f, 1f, -1.01f, -1.01f)]
        [TestCase(-1f, 1f, -1.02f, -2.02f)]
        public void CameraLinearRange_UsesEffectivePerspectiveEndpoints(
            float nearNdc, float farNdc, float projectionZ, float projectionW)
        {
            // Near 1 m、Far 101 m の透視投影を 3 種類の GPU 深度規約で表します。
            var row = new Vector4(0f, 0f, projectionZ, projectionW);
            Assert.That(OmniCameraDepthSampling.TryGetLinearRange(row, nearNdc, farNdc, out Vector4 range), Is.True);
            Assert.That(range.x, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(range.y, Is.EqualTo(101f).Within(2e-4f));
            Assert.That(range.z * range.w, Is.EqualTo(1f).Within(1e-6f));
            Assert.That((51f - range.x) * range.w, Is.EqualTo(0.5f).Within(2e-6f));
        }

        [Test]
        public void CameraLinearRange_RejectsObliqueOrInfiniteFarProjection()
        {
            Assert.That(OmniCameraDepthSampling.TryGetLinearRange(
                new Vector4(0.2f, 0f, 0.01f, 1.01f), 1f, 0f, out _), Is.False);
            Assert.That(OmniCameraDepthSampling.TryGetLinearRange(
                new Vector4(0f, 0f, 0f, 1f), 1f, 0f, out _), Is.False);
        }

        [Test]
        public void Scanner_TargetsIgnoreCommentsAndRetainConditionalVersions()
        {
            const string source="// #pragma target 1.0\n/*\n#pragma target 2.0\n*/\n#pragma target 3.5\n#pragma target 5.0 FEATURE\n";
            var scan=HlslDirectiveScanner.Scan(source,0,source.Length,null,Array.Empty<string>());
            Assert.That(scan.Targets.Select(t=>t.Version),Is.EqualTo(new[]{3.5f,5.0f}));
            Assert.That(source.Substring(scan.Targets[0].Start,scan.Targets[0].End-scan.Targets[0].Start),Is.EqualTo("3.5"));
        }

        [TestCase("2.0")]
        [TestCase("3.5")]
        [TestCase("5.0")]
        public void LitCameraDepthPasses_RaiseExistingTargetsAndPreserveHigherRequirements(string sourceTarget)
        {
            const string path="Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
            var fs=new UnityShaderFileSystem();
            string source=fs.ReadAllText(path).Replace("#pragma target 2.0","#pragma target "+sourceTarget);
            var patched=OmniShaderGenerator.PatchText(source,path);
            Assert.That(patched.Parsed,Is.True);
            Assert.That(ShaderLabParser.TryParse(patched.Text,out var document,out _,out _),Is.True);
            int checkedPasses=0;
            foreach(var sub in document.Shader.SubShaders)
            foreach(var pass in sub.Passes)
            foreach(var program in pass.Programs)
            {
                string body=patched.Text.Substring(program.Body.Start,program.Body.End-program.Body.Start);
                if(!body.Contains("Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/")) continue;
                var scan=HlslDirectiveScanner.Scan(patched.Text,program.Body.Start,program.Body.End,null,Array.Empty<string>());
                Assert.That(scan.Targets.Count,Is.GreaterThan(0));
                Assert.That(scan.Targets.All(t=>t.Version>=4.5f),Is.True,body);
                if(sourceTarget=="5.0") Assert.That(scan.Targets.Any(t=>t.Version==5f),Is.True);
                checkedPasses++;
            }
            Assert.That(checkedPasses,Is.EqualTo(3));
            StringAssert.Contains("#include_with_pragmas \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl\"",patched.Text);
        }
    }
    public sealed class RadialInlineDepthTests
    {
        private const string Source = @"Shader ""DepthFixture"" {
SubShader { Pass { HLSLPROGRAM
#pragma vertex vert
#pragma fragment frag
#include ""Assets/Omni/Core/Runtime/Sharders/RadialVertexInject.hlsl""
struct Attributes { float4 positionOS : POSITION; };
struct Varyings { float4 positionHCS : SV_POSITION; };
Varyings vert(Attributes IN) {
    Varyings OUT;
    OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
    return OUT;
}
half4 frag() : SV_Target { return 1; }
ENDHLSL
} } }";

        [Test]
        public void InlineDepth_RewritesOnceAndRecognizesItsOwnOutput()
        {
            string result = HlslInlineDepthRewrite.Apply(Source);
            Assert.That(result, Does.Contain("OmniRadialInvariantDepthPosition(IN.positionOS.xyz)"));
            Assert.That(result, Does.Contain("OmniRadialResolveFragmentDepth(omniDepthInput.omniCustomDepthOS"));
            Assert.That(HlslInlineDepthRewrite.FindUnverified(Source, result), Is.Empty);
            Assert.That(HlslInlineDepthRewrite.Apply(result), Is.EqualTo(result));
            Assert.That(HlslInlineDepthRewrite.FindUnverified(result, result), Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InlineDepth_OffersMatchingFacePlaneOnlyForSingleVisiblePass(bool mixed)
        {
            // 手書きのマスクは固定機能の深度テストとステンシルを両方使います。
            const string renderState = "ZTest LEqual Stencil { Ref 15 Comp Always Pass Replace ZFail Keep }";
            string source = Source.Replace("\r\n", "\n")
                .Replace("Pass { HLSLPROGRAM", "Pass { " + renderState + " HLSLPROGRAM");
            if (mixed)
                source = source.Replace("ENDHLSL\n} } }", "ENDHLSL\n} Pass { Name \"OtherVisiblePass\" } } }");

            string fallback = HlslInlineDepthRewrite.Apply(source, out string shader);
            Assert.That(fallback, Is.EqualTo(HlslInlineDepthRewrite.Apply(source)));
            Assert.That(fallback, Does.Contain("omniDepthOutput = OmniRadialResolveFragmentDepth"));
            if (mixed)
            {
                Assert.That(shader, Is.EqualTo(fallback));
                return;
            }

            Assert.That(shader, Does.Contain("\"OmniRadialDepth\" = \"FacePlane\""));
            Assert.That(shader, Does.Contain("#pragma require barycentrics"));
            Assert.That(shader, Does.Contain("omniDepthOutput = OmniFacePlaneDepth(hit);"));
            Assert.That(shader, Does.Contain(renderState));
            Assert.That(shader, Does.Contain(fallback.Substring(fallback.IndexOf("SubShader", StringComparison.Ordinal))));
            Assert.That(HlslInlineDepthRewrite.FindUnverified(source, fallback), Is.Empty);
        }

        // CustomShaderAiPrompt.md が求める普通の URP の手書き Pass の形（インスタンシング／ステレオのマクロ、
        // GetVertexPositionInputs、Frag(Varyings input)）です。
        private static readonly string UrpSource = @"Shader ""UrpDepthFixture"" {
SubShader { Pass { HLSLPROGRAM
#pragma vertex Vert
#pragma fragment Frag
#pragma multi_compile_instancing
#include ""Assets/Omni/Core/Runtime/Sharders/RadialVertexInject.hlsl""
struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };
Varyings Vert(Attributes input) {
    Varyings output = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    output.positionCS = GetVertexPositionInputs(input.positionOS.xyz).positionCS;
    output.uv = input.uv;
    return output;
}
half4 Frag(Varyings input) : SV_Target {
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    return half4(input.uv, 0, 1);
}
ENDHLSL
} } }".Replace("\r\n", "\n");

        [TestCase("urp")]
        [TestCase("transform-object")]
        [TestCase("fragment-without-input")]
        [TestCase("inputs-local")]
        [TestCase("world-read")]
        public void InlineDepth_RewritesOrdinaryUrpPass(string kind)
        {
            string source = UrpSource;
            if (kind == "transform-object") source = source.Replace("GetVertexPositionInputs(input.positionOS.xyz).positionCS", "TransformObjectToHClip(input.positionOS.xyz)");
            // URP の Unlit と同じ2行の書き方。
            if (kind == "inputs-local") source = source.Replace("output.positionCS = GetVertexPositionInputs(input.positionOS.xyz).positionCS;",
                "VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n    output.positionCS = vertexInput.positionCS;\n    output.uv += vertexInput.positionNDC.xy;");
            // ワールド位置への読み取りは位置を書き換えない。
            if (kind == "world-read") source = source.Replace("output.uv = input.uv;", "output.uv = input.uv + TransformObjectToWorld(input.positionOS.xyz).xz;");
            if (kind == "fragment-without-input") source = source.Replace("half4 Frag(Varyings input) : SV_Target {\n    UNITY_SETUP_INSTANCE_ID(input);\n    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);\n    return half4(input.uv, 0, 1);", "half4 Frag() : SV_Target {\n    return 1;");
            if (kind != "urp") Assert.That(source, Is.Not.EqualTo(UrpSource), "the case must change its base source");
            string result = HlslInlineDepthRewrite.Apply(source);
            Assert.That(result, Does.Contain("float4 omniCustomDepthOS : TEXCOORD1;"));
            Assert.That(result, Does.Contain("output.omniCustomDepthOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);\nreturn output;"));
            if (kind == "fragment-without-input")
            {
                Assert.That(result, Does.Contain("Frag(Varyings omniDepthInput, out float omniDepthOutput : SV_Depth)"));
                Assert.That(result, Does.Contain("OmniRadialResolveFragmentDepth(omniDepthInput.omniCustomDepthOS, omniDepthInput.positionCS.z)"));
            }
            else
            {
                // 既存の引数を使い、深度は fragment の先頭（利用者の処理より前）で元の値から求める。
                Assert.That(result, Does.Contain("Frag(Varyings input, out float omniDepthOutput : SV_Depth) : SV_Target {\nomniDepthOutput = OmniRadialResolveFragmentDepth(input.omniCustomDepthOS, input.positionCS.z);\n"));
            }
            Assert.That(HlslInlineDepthRewrite.FindUnverified(source, result), Is.Empty);
            Assert.That(HlslInlineDepthRewrite.Apply(result), Is.EqualTo(result));
            Assert.That(HlslInlineDepthRewrite.FindUnverified(result, result), Is.Empty);
        }

        [TestCase("macro")]
        [TestCase("position")]
        [TestCase("existing-depth")]
        [TestCase("marker")]
        [TestCase("urp-position")]
        [TestCase("urp-position-read")]
        [TestCase("urp-position-unknown-call")]
        [TestCase("urp-inputs-local-clip-written")]
        [TestCase("urp-inputs-local-passed")]
        [TestCase("urp-inputs-local-other-position")]
        [TestCase("urp-unknown-struct-macro")]
        [TestCase("urp-redefined-struct-macro")]
        [TestCase("urp-redefined-call-macro")]
        [TestCase("urp-input-passed")]
        [TestCase("urp-output-passed")]
        [TestCase("urp-clip-modified")]
        [TestCase("urp-clip-other")]
        [TestCase("urp-conditional")]
        [TestCase("urp-fragment-type")]
        [TestCase("urp-fragment-semantic")]
        [TestCase("urp-fragment-inout")]
        public void InlineDepth_ReportsUnverifiedInsteadOfPretendingToRewrite(string kind)
        {
            string source = Source;
            if (kind.StartsWith("urp-", StringComparison.Ordinal)) source = UrpSource;
            if (kind == "macro") source = source.Replace("struct Varyings", "#define EXTRA float4 hidden : TEXCOORD0;\nstruct Varyings")
                .Replace("float4 positionHCS : SV_POSITION;", "float4 positionHCS : SV_POSITION; EXTRA");
            if (kind == "position") source = source.Replace("return OUT;", "IN.positionOS.xyz += float3(1,0,0); return OUT;");
            if (kind == "existing-depth") source = source.Replace("frag() : SV_Target", "frag(out float other : SV_Depth) : SV_Target");
            if (kind == "marker") source = source.Replace("float4 positionHCS : SV_POSITION;", "float4 positionHCS : SV_POSITION; float4 omniCustomDepthOS : TEXCOORD7; // OmniRadialResolveFragmentDepth\n");
            // 位置を書き換える、または位置の読み取りが2回目になる。
            if (kind == "urp-position") source = source.Replace("output.uv = input.uv;", "output.uv = input.uv; input.positionOS.xyz += float3(1,0,0);");
            if (kind == "urp-position-read") source = source.Replace("output.uv = input.uv;", "output.uv = input.positionOS.xy;");
            if (kind == "urp-position-unknown-call") source = source.Replace("output.uv = input.uv;", "output.uv = Wobble(input.positionOS.xyz).xz;");
            // VertexPositionInputs の変数は1回だけ宣言し、positionCS は clip への代入の1回だけ。
            const string inputsLocal = "VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n    output.positionCS = vertexInput.positionCS;";
            if (kind == "urp-inputs-local-clip-written") source = source.Replace("output.positionCS = GetVertexPositionInputs(input.positionOS.xyz).positionCS;",
                inputsLocal.Replace("\n    output.positionCS", "\n    vertexInput.positionCS.z *= 0.5;\n    output.positionCS"));
            if (kind == "urp-inputs-local-passed") source = source.Replace("output.positionCS = GetVertexPositionInputs(input.positionOS.xyz).positionCS;",
                inputsLocal + "\n    Wobble(vertexInput);");
            if (kind == "urp-inputs-local-other-position") source = source.Replace("output.positionCS = GetVertexPositionInputs(input.positionOS.xyz).positionCS;",
                inputsLocal.Replace("GetVertexPositionInputs(input.positionOS.xyz)", "GetVertexPositionInputs(input.positionOS.xyz * 2)"));
            // 既知の2つ以外の裸のマクロ、または既知のマクロや関数の再定義。
            if (kind == "urp-unknown-struct-macro") source = source.Replace("UNITY_VERTEX_OUTPUT_STEREO };", "UNITY_VERTEX_OUTPUT_STEREO MY_EXTRA_MEMBERS };");
            if (kind == "urp-redefined-struct-macro") source = source.Replace("struct Attributes", "#define UNITY_VERTEX_OUTPUT_STEREO float4 hidden : TEXCOORD1;\nstruct Attributes");
            if (kind == "urp-redefined-call-macro") source = source.Replace("struct Attributes", "#define UNITY_SETUP_INSTANCE_ID(v) v.positionOS.x += 1\nstruct Attributes");
            // 入力や出力を丸ごと未知の関数へ渡すと、位置や clip を書き換えうる。
            if (kind == "urp-input-passed") source = source.Replace("output.uv = input.uv;", "output.uv = Wobble(input);");
            if (kind == "urp-output-passed") source = source.Replace("output.uv = input.uv;", "output.uv = input.uv; Wobble(output);");
            if (kind == "urp-clip-modified") source = source.Replace("output.uv = input.uv;", "output.uv = input.uv; output.positionCS.z *= 0.5;");
            if (kind == "urp-clip-other") source = source.Replace("GetVertexPositionInputs(input.positionOS.xyz).positionCS", "TransformWorldToHClip(input.positionOS.xyz)");
            if (kind == "urp-conditional") source = source.Replace("output.uv = input.uv;", "#if defined(FLIP)\noutput.uv = input.uv;\n#endif");
            // fragment の引数は頂点の出力型そのもので、修飾子もセマンティックも無いものだけ。
            if (kind == "urp-fragment-type") source = source.Replace("half4 Frag(Varyings input)", "half4 Frag(Attributes input)");
            if (kind == "urp-fragment-semantic") source = source.Replace("half4 Frag(Varyings input)", "half4 Frag(Varyings input : TEXCOORD5)");
            if (kind == "urp-fragment-inout") source = source.Replace("half4 Frag(Varyings input)", "half4 Frag(inout Varyings input)");
            Assert.That(source, Is.Not.EqualTo(Source).And.Not.EqualTo(UrpSource), "the case must change its base source");
            string result = HlslInlineDepthRewrite.Apply(source);
            Assert.That(result, Is.EqualTo(source));
            Assert.That(HlslInlineDepthRewrite.FindUnverified(source, result).Count, Is.EqualTo(1));
        }

        [Test]
        public void InlineDepth_IncludeOnlyPassIsNotClaimedByInlineAnalysis()
        {
            const string source = "Shader \"IncludeOnly\" { SubShader { Pass { HLSLPROGRAM\n" +
                "#pragma vertex vert\n#pragma fragment frag\n#include \"RadialVertexInject.hlsl\"\n" +
                "#include \"OtherPass.hlsl\"\nENDHLSL\n} } }";
            Assert.That(HlslInlineDepthRewrite.FindUnverified(source, source), Is.Empty);
        }

        [Test]
        public void InlineDepth_DiagnosticSurvivesVersionBoundary()
        {
            var result = new OmniShaderPatcher.PatchResult();
            result.Diagnostics.Add(new OmniShaderPatcher.PassDiagnostic {
                SubShaderIndex = 1, PassIndex = 2, PassLabel = "Forward",
                Outcome = OmniShaderPatcher.InjectionOutcome.UnsupportedInlineDepthUnverified,
                Detail = "Unverified depth"
            });
            var contract = VersionedShaderConverter.ToContract(result);
            Assert.That(contract.Diagnostics.Count, Is.EqualTo(1));
            Assert.That(contract.Diagnostics[0].Outcome.ToString(), Is.EqualTo("UnsupportedInlineDepthUnverified"));
            Assert.That(contract.Diagnostics[0].IsNoteworthy, Is.True);
            Assert.That(contract.Diagnostics[0].PassLabel, Is.EqualTo("Forward"));
        }
    }

    /// <summary>
    /// 変換器が書き換えた手書き inline Pass を Radial で描き、深度バッファを読み出して比べます。
    /// 普通の URP の形（インスタンシングのマクロ、GetVertexPositionInputs、Frag(Varyings input)）が、
    /// 最小の形と同じ深度を書き、対象物が描画されることを確かめます。書き換えられない対照は
    /// 深度が違うことを示し、この比較が深度の取り違えを検出できることを確かめます。
    /// </summary>
    public sealed class RadialInlineDepthGpuTests
    {
        private const int Size = 192;
        private const string Folder = "Temp/OmniRadialInlineDepthGpu";

        private const string Structs =
            "struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };\n" +
            "struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };\n";

        private const string UrpVertexHead =
            "Varyings Vert(Attributes input) {\n    Varyings output = (Varyings)0;\n    UNITY_SETUP_INSTANCE_ID(input);\n" +
            "    UNITY_TRANSFER_INSTANCE_ID(input, output);\n    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);\n";

        private const string UrpFragment =
            "half4 Frag(Varyings input) : SV_Target {\n    UNITY_SETUP_INSTANCE_ID(input);\n" +
            "    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);\n    return _BaseColor;\n}\n";

        private static readonly (string Name, string Body, bool Rewritten)[] Cases =
        {
            ("Minimal",
                "struct Attributes { float4 positionOS : POSITION; };\nstruct Varyings { float4 positionCS : SV_POSITION; };\n" +
                "Varyings Vert(Attributes input) {\n    Varyings output = (Varyings)0;\n" +
                "    output.positionCS = TransformObjectToHClip(input.positionOS.xyz);\n    return output;\n}\n" +
                "half4 Frag() : SV_Target { return _BaseColor; }\n", true),
            ("Urp",
                Structs + UrpVertexHead +
                "    output.positionCS = GetVertexPositionInputs(input.positionOS.xyz).positionCS;\n    return output;\n}\n" + UrpFragment, true),
            ("UrpInputsLocal",
                Structs + UrpVertexHead +
                "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                "    output.positionCS = vertexInput.positionCS;\n    return output;\n}\n" + UrpFragment, true),
            // 対照: fragment の #if で fail closed になり、深度は書き換えられずラスタの深度のまま。
            ("UrpUnrewritten",
                Structs + UrpVertexHead +
                "    output.positionCS = GetVertexPositionInputs(input.positionOS.xyz).positionCS;\n    return output;\n}\n" +
                UrpFragment.Replace("    return _BaseColor;", "#if defined(OMNI_TEST_NEVER_DEFINED)\n    return 0;\n#endif\n    return _BaseColor;"), false),
        };

        private static string Source(string name, string body)
        {
            return "Shader \"Tests/OmniInlineDepthGpu/" + name + "\" {\nProperties { _BaseColor(\"Base Color\", Color) = (0.2, 0.8, 0.4, 1) }\n" +
                "SubShader { Tags { \"RenderType\" = \"Opaque\" \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                "Pass { Name \"ForwardUnlit\" Tags { \"LightMode\" = \"UniversalForward\" }\nHLSLPROGRAM\n#pragma target 4.5\n" +
                "#pragma vertex Vert\n#pragma fragment Frag\n#pragma multi_compile_instancing\n" +
                "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
                "CBUFFER_START(UnityPerMaterial)\n    half4 _BaseColor;\nCBUFFER_END\n" + body + "ENDHLSL\n} } }\n";
        }

        [Test]
        public void ConvertedUrpPassesWriteTheMinimalFormDepthAndStayVisible()
        {
            Directory.CreateDirectory(Folder);
            var blitShader = ShaderUtil.CreateShaderAsset(
                "Shader \"Hidden/Omni/Tests/InlineDepthToColor\" { SubShader { Pass { ZTest Always ZWrite Off Cull Off\nHLSLPROGRAM\n" +
                "#pragma vertex V\n#pragma fragment F\nTexture2D<float> _OmniTestDepth;\n" +
                "float4 V(uint id : SV_VertexID) : SV_POSITION { float2 uv = float2((id << 1) & 2, id & 2); return float4(uv * 2 - 1, 0, 1); }\n" +
                "float F(float4 p : SV_POSITION) : SV_Target { return _OmniTestDepth.Load(int3(p.xy, 0)); }\nENDHLSL\n} } }", false);
            var blit = new Material(blitShader);
            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            var shaders = new List<Shader>();
            var materials = new List<Material>();
            bool async = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                Assert.That(ShaderUtil.ShaderHasError(blitShader), Is.False);
                Matrix4x4 model = Matrix4x4.TRS(new Vector3(0.1f, -0.05f, 2.4f), Quaternion.Euler(35, 40, 0), Vector3.one * 1.2f);
                var depths = new Dictionary<string, float[]>();
                var colors = new Dictionary<string, Color32[]>();
                foreach (var (name, body, rewritten) in Cases)
                {
                    string source = Source(name, body);
                    OmniShaderPatcher.PatchResult patched = OmniShaderGenerator.PatchText(source, "Assets/Tests/OmniInlineDepthGpu/" + name + ".shader");
                    bool unverified = patched.Diagnostics.Any(d => d.Outcome == OmniShaderPatcher.InjectionOutcome.UnsupportedInlineDepthUnverified);
                    Assert.That(unverified, Is.EqualTo(!rewritten), name);
                    Assert.That(patched.Text.Contains("out float omniDepthOutput : SV_Depth"), Is.EqualTo(rewritten), name);
                    File.WriteAllText($"{Folder}/{name}.patched.shader", patched.Text);
                    Shader shader = ShaderUtil.CreateShaderAsset(patched.Text, false);
                    shaders.Add(shader);
                    Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, name);
                    var material = new Material(shader);
                    materials.Add(material);
                    int pass = material.FindPass("ForwardUnlit");
                    Assert.That(pass, Is.GreaterThanOrEqualTo(0), name);
                    ShaderUtil.CompilePass(material, pass, true);
                    foreach (bool radial in new[] { false, true })
                    {
                        string key = name + (radial ? "/radial" : "/standard");
                        depths[key] = Render(material, pass, blit, mesh, model, radial, key, out Color32[] color);
                        colors[key] = color;
                    }
                }

                float background = depths["Minimal/radial"][0];
                foreach (string mode in new[] { "standard", "radial" })
                {
                    float[] reference = depths["Minimal/" + mode];
                    int referenceCovered = reference.Count(d => d != background);
                    string evidence = $"{mode}: minimal covered={referenceCovered}";
                    Assert.That(referenceCovered, Is.GreaterThan(Size * Size / 20), evidence + ": 対象物が描画されていません");
                    foreach (var (name, _, rewritten) in Cases)
                    {
                        if (name == "Minimal") continue;
                        float[] actual = depths[name + "/" + mode];
                        int covered = actual.Count(d => d != background);
                        int visible = colors[name + "/" + mode].Count(c => c.g > 100);
                        int both = 0;
                        double maxDifference = 0;
                        for (int i = 0; i < actual.Length; i++)
                        {
                            if (actual[i] == background || reference[i] == background) continue;
                            both++;
                            maxDifference = Math.Max(maxDifference, Math.Abs(actual[i] - (double)reference[i]));
                        }
                        string line = $"{name} {mode} covered={covered} visible={visible} both={both} maxDepthDifference={maxDifference:R}";
                        File.AppendAllText(Folder + "/metrics.txt", line + Environment.NewLine);
                        evidence += "; " + line;
                        Assert.That(visible, Is.GreaterThan(referenceCovered * 9 / 10), line + ": 色が描画されていません");
                        Assert.That(Math.Abs(covered - referenceCovered), Is.LessThan(referenceCovered / 50 + 8), line);
                        if (rewritten || mode == "standard")
                            Assert.That(maxDifference, Is.LessThan(1.0e-6), line + ": 最小の形と深度が違います");
                        else
                            // 2026-11-11 の実測: 書き換えた形は差 0、対照（ラスタの深度のまま）は差 9.0e-5。
                            Assert.That(maxDifference, Is.GreaterThan(1.0e-5), line + ": 対照の深度の違いを検出できません");
                    }
                    TestContext.WriteLine(evidence);
                }
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = async;
                foreach (Material material in materials) Object.DestroyImmediate(material);
                foreach (Shader shader in shaders) Object.DestroyImmediate(shader);
                Object.DestroyImmediate(blit);
                Object.DestroyImmediate(blitShader);
                Object.DestroyImmediate(mesh);
            }
        }

        private static float[] Render(Material material, int pass, Material blit, Mesh mesh, Matrix4x4 model, bool radial, string label, out Color32[] color)
        {
            var target = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            target.depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat;
            var depthColor = new RenderTexture(Size, Size, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
            var readColor = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            var readDepth = new Texture2D(Size, Size, TextureFormat.RFloat, false, true);
            var command = new CommandBuffer();
            RenderTexture previous = RenderTexture.active;
            Matrix4x4 previousView = Shader.GetGlobalMatrix("unity_MatrixV");
            Matrix4x4 previousProjection = Shader.GetGlobalMatrix("glstate_matrix_projection");
            Matrix4x4 previousViewProjection = Shader.GetGlobalMatrix("unity_MatrixVP");
            Vector4 previousCamera = Shader.GetGlobalVector("_WorldSpaceCameraPos");
            Vector4 previousOrtho = Shader.GetGlobalVector("unity_OrthoParams");
            Vector4 previousScreen = Shader.GetGlobalVector("_ScaledScreenParams");
            int previousDiagnostic = Shader.GetGlobalInt("_OmniRadialDiagnosticEnabled");
            try
            {
                target.Create();
                depthColor.Create();
                command.SetRenderTarget(target);
                command.SetViewport(new Rect(0, 0, Size, Size));
                command.SetViewProjectionMatrices(Matrix4x4.Scale(new Vector3(1, 1, -1)), Matrix4x4.Perspective(55, 1, 0.01f, 100));
                command.ClearRenderTarget(true, true, Color.black, 1);
                command.SetGlobalVector("unity_OrthoParams", Vector4.zero);
                command.SetGlobalVector("_ScaledScreenParams", new Vector4(Size, Size, 1f + 1f / Size, 1f + 1f / Size));
                command.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
                command.SetGlobalInt("_OmniRadialDiagnosticEnabled", 0);
                // HandwrittenRadialVaryingGpuTests と同じ Radial の状態（View Scale 10、視点は原点）。
                var block = new MaterialPropertyBlock();
                block.SetFloat("_RadialGlobal_UseRadialTransform", radial ? 1 : 0);
                block.SetFloat("_RadialGlobal_Mode", 0);
                block.SetFloat("_RadialGlobal_RadialScale", 1);
                block.SetFloat("_RadialGlobal_Log2ViewScale", 3.321928f);
                block.SetVector("_RadialGlobal_RadialTransformRelative", model.GetColumn(3));
                block.SetVector("_RadialGlobal_RadialTransformExponents", Vector4.zero);
                block.SetVector("_RadialGlobal_EyeRelative", Vector4.zero);
                block.SetFloat("_RadialGlobal_EyeRelativeExponent", 0);
                for (int row = 0; row < 3; row++)
                {
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow" + row, model.GetRow(row));
                    block.SetVector("_RadialGlobal_RadialTransformNormalRow" + row, model.GetRow(row));
                }
                block.SetVector("_RadialGlobal_ViewRow0", new Vector4(1, 0, 0, 0));
                block.SetVector("_RadialGlobal_ViewRow1", new Vector4(0, 1, 0, 0));
                block.SetVector("_RadialGlobal_ViewRow2", new Vector4(0, 0, -1, 0));
                command.DrawMesh(mesh, model, material, 0, pass, block);
                command.SetGlobalTexture("_OmniTestDepth", target, RenderTextureSubElement.Depth);
                command.SetRenderTarget(depthColor);
                command.DrawProcedural(Matrix4x4.identity, blit, 0, MeshTopology.Triangles, 3);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = target;
                readColor.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                readColor.Apply();
                RenderTexture.active = depthColor;
                readDepth.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                readDepth.Apply();
                File.WriteAllBytes($"{Folder}/{label.Replace('/', '_')}.png", readColor.EncodeToPNG());
                color = readColor.GetPixels32();
                return readDepth.GetPixels().Select(c => c.r).ToArray();
            }
            finally
            {
                Shader.SetGlobalMatrix("unity_MatrixV", previousView);
                Shader.SetGlobalMatrix("glstate_matrix_projection", previousProjection);
                Shader.SetGlobalMatrix("unity_MatrixVP", previousViewProjection);
                Shader.SetGlobalVector("_WorldSpaceCameraPos", previousCamera);
                Shader.SetGlobalVector("unity_OrthoParams", previousOrtho);
                Shader.SetGlobalVector("_ScaledScreenParams", previousScreen);
                Shader.SetGlobalInt("_OmniRadialDiagnosticEnabled", previousDiagnostic);
                RenderTexture.active = previous;
                command.Dispose();
                target.Release();
                depthColor.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(depthColor);
                Object.DestroyImmediate(readColor);
                Object.DestroyImmediate(readDepth);
            }
        }
    }
}

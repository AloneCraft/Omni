using System;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.ShaderLab;

namespace Omni.Editor.Manager.Tests
{
    public sealed class RadialDepthTargetTests
    {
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

        [TestCase("macro")]
        [TestCase("position")]
        [TestCase("existing-depth")]
        [TestCase("marker")]
        public void InlineDepth_ReportsUnverifiedInsteadOfPretendingToRewrite(string kind)
        {
            string source = Source;
            if (kind == "macro") source = source.Replace("struct Varyings", "#define EXTRA float4 hidden : TEXCOORD0;\nstruct Varyings")
                .Replace("float4 positionHCS : SV_POSITION;", "float4 positionHCS : SV_POSITION; EXTRA");
            if (kind == "position") source = source.Replace("return OUT;", "IN.positionOS.xyz += float3(1,0,0); return OUT;");
            if (kind == "existing-depth") source = source.Replace("frag() : SV_Target", "frag(out float other : SV_Depth) : SV_Target");
            if (kind == "marker") source = source.Replace("float4 positionHCS : SV_POSITION;", "float4 positionHCS : SV_POSITION; float4 omniCustomDepthOS : TEXCOORD7; // OmniRadialResolveFragmentDepth\n");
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

}

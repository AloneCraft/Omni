using System;
using Omni.Localization;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// URP 標準 Forward family の Mapped raster と Physical lighting を分離します。
    /// 各置換は導入済み URP の完全一致アンカーを要求し、上流差分を部分適用しません。
    /// </summary>
    internal static class HlslForwardFamilyRewrite
    {
        internal static HlslRewriteRules.RuleResult Apply(
            string logicalPath,
            string source)
        {
            string path = (logicalPath ?? string.Empty).Replace('\\', '/');
            if (path.EndsWith("/SimpleLitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplySimpleLit(source);
            if (path.EndsWith("/BakedLitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyBakedLit(source);
            if (path.EndsWith("/UnlitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyUnlit(source);
            return new HlslRewriteRules.RuleResult { Text = source };
        }

        private static HlslRewriteRules.RuleResult ApplySimpleLit(string source)
        {
            const string completionMarker =
                "inputData.positionWS = omniFragmentPositionWSTrue;";
            if (source.Contains(completionMarker, StringComparison.Ordinal) &&
                source.Contains("output.omniLogicalViewDirectionWS =", StringComparison.Ordinal) &&
                source.Contains("OmniGetFragmentShadowCoordTrue", StringComparison.Ordinal))
            {
                return new HlslRewriteRules.RuleResult { Text = source };
            }

            string text = source;
            int matches = 0;
            if (!ReplaceOne(ref text,
                    "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"",
                    "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"\n" +
                    "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialShadowSpace.hlsl") + "\"",
                    out int count))
                return Fail("SimpleLit Lighting include anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    float4 positionCS                  : SV_POSITION;",
                    "    half3 omniLogicalViewDirectionWS : TEXCOORD10;\n\n" +
                    "    float4 positionCS                  : SV_POSITION;",
                    out count))
                return Fail("SimpleLit Varyings.positionCS anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    inputData.positionWS = input.positionWS;",
                    "    float3 omniFragmentPositionWSTrue =\n" +
                    "        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);\n" +
                    "    inputData.positionWS = omniFragmentPositionWSTrue;",
                    out count))
                return Fail("SimpleLit fragment physical position anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "        half3 viewDirWS = GetWorldSpaceNormalizeViewDir(inputData.positionWS);",
                    "        half3 viewDirWS = input.omniLogicalViewDirectionWS;",
                    out count))
                return Fail("SimpleLit fragment view direction anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "        inputData.shadowCoord = input.shadowCoord;",
                    "        inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                    "            omniFragmentPositionWSTrue, input.positionCS);",
                    out count))
                return Fail("SimpleLit interpolated shadow anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "        inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);",
                    "        inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                    "            omniFragmentPositionWSTrue, input.positionCS);",
                    out count))
                return Fail("SimpleLit fragment shadow anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                    "    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);",
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                    "    VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs(\n" +
                    "        input.normalOS, input.tangentOS);\n" +
                    "    output.omniLogicalViewDirectionWS =\n" +
                    "        OmniGetLogicalViewDirection(input.positionOS.xyz);",
                    out count))
                return Fail("SimpleLit vertex physical-input anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    output.positionWS.xyz = vertexInput.positionWS;",
                    "    output.positionWS.xyz = _OmniRadialTrueWS;",
                    out count))
                return Fail("SimpleLit positionWS output anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    half3 viewDirWS = GetWorldSpaceViewDir(vertexInput.positionWS);",
                    "    half3 viewDirWS = output.omniLogicalViewDirectionWS;",
                    out count))
                return Fail("SimpleLit tangent view anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    OUTPUT_SH4(vertexInput.positionWS, output.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.vertexSH, output.probeOcclusion);",
                    "    OUTPUT_SH4(_OmniRadialTrueWS, output.normalWS.xyz, output.omniLogicalViewDirectionWS, output.vertexSH, output.probeOcclusion);",
                    out count))
                return Fail("SimpleLit SH anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "        half3 vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS);",
                    "        half3 vertexLight = VertexLighting(_OmniRadialTrueWS, normalInput.normalWS);",
                    out count))
                return Fail("SimpleLit vertex lighting anchor changed.");
            matches += count;

            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static HlslRewriteRules.RuleResult ApplyBakedLit(string source)
        {
            const string completionMarker =
                "inputData.positionWS = omniFragmentPositionWSTrue;";
            if (source.Contains(completionMarker, StringComparison.Ordinal) &&
                source.Contains("output.omniLogicalViewDirectionWS =", StringComparison.Ordinal))
            {
                return new HlslRewriteRules.RuleResult { Text = source };
            }

            string text = source;
            int matches = 0;
            if (!ReplaceOne(ref text,
                    "    #ifdef USE_APV_PROBE_OCCLUSION\n" +
                    "    float4 probeOcclusion : TEXCOORD6;\n" +
                    "    #endif",
                    "    #ifdef USE_APV_PROBE_OCCLUSION\n" +
                    "    float4 probeOcclusion : TEXCOORD6;\n" +
                    "    #endif\n\n" +
                    "    half3 omniLogicalViewDirectionWS : TEXCOORD7;",
                    out int count))
                return Fail("BakedLit Varyings anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    #if defined(DEBUG_DISPLAY)\n" +
                    "    inputData.positionWS = input.positionWS;\n" +
                    "    inputData.positionCS = input.positionCS;\n" +
                    "    inputData.viewDirectionWS = input.viewDirWS;\n" +
                    "    #else\n" +
                    "    inputData.positionWS = float3(0, 0, 0);\n" +
                    "    inputData.viewDirectionWS = half3(0, 0, 1);\n" +
                    "    #endif",
                    "    float3 omniFragmentPositionWSTrue =\n" +
                    "        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);\n" +
                    "    inputData.positionWS = omniFragmentPositionWSTrue;\n" +
                    "    inputData.viewDirectionWS = input.omniLogicalViewDirectionWS;\n" +
                    "    #if defined(DEBUG_DISPLAY)\n" +
                    "    inputData.positionCS = input.positionCS;\n" +
                    "    #endif",
                    out count))
                return Fail("BakedLit fragment physical-input anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                    "    output.positionCS = vertexInput.positionCS;",
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                    "    output.omniLogicalViewDirectionWS =\n" +
                    "        OmniGetLogicalViewDirection(input.positionOS.xyz);\n" +
                    "    output.positionCS = vertexInput.positionCS;",
                    out count))
                return Fail("BakedLit vertex view anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);",
                    "    VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs(\n" +
                    "        input.normalOS, input.tangentOS);",
                    out count))
                return Fail("BakedLit normal anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    OUTPUT_SH4(vertexInput.positionWS, output.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.vertexSH, output.probeOcclusion);",
                    "    OUTPUT_SH4(_OmniRadialTrueWS, output.normalWS.xyz, output.omniLogicalViewDirectionWS, output.vertexSH, output.probeOcclusion);",
                    out count))
                return Fail("BakedLit SH anchor changed.");
            matches += count;

            if (!ReplaceOne(ref text,
                    "    output.positionWS = vertexInput.positionWS;\n" +
                    "    output.viewDirWS = GetWorldSpaceViewDir(vertexInput.positionWS);",
                    "    output.positionWS = _OmniRadialTrueWS;\n" +
                    "    output.viewDirWS = output.omniLogicalViewDirectionWS;",
                    out count))
                return Fail("BakedLit debug/APV physical inputs anchor changed.");
            matches += count;

            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static HlslRewriteRules.RuleResult ApplyUnlit(string source)
        {
            if (source.Contains("output.positionWS = _OmniRadialTrueWS;", StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };

            string text = source;
            if (!ReplaceOne(ref text,
                    "    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);\n" +
                    "    half3 viewDirWS = GetWorldSpaceViewDir(vertexInput.positionWS);",
                    "    VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs(\n" +
                    "        input.normalOS, input.tangentOS);\n" +
                    "    half3 viewDirWS = OmniGetLogicalViewDirection(input.positionOS.xyz);",
                    out int count))
                return Fail("Unlit debug-input anchor changed.");
            if (!ReplaceOne(ref text,
                    "    output.positionWS = vertexInput.positionWS;",
                    "    output.positionWS = _OmniRadialTrueWS;",
                    out int second))
                return Fail("Unlit debug position anchor changed.");
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = count + second };
        }

        private static bool ReplaceOne(
            ref string text,
            string oldValue,
            string newValue,
            out int count)
        {
            count = 0;
            int first = text.IndexOf(oldValue, StringComparison.Ordinal);
            if (first < 0)
                return false;
            if (text.IndexOf(oldValue, first + oldValue.Length, StringComparison.Ordinal) >= 0)
                return false;
            text = text.Substring(0, first) + newValue +
                text.Substring(first + oldValue.Length);
            count = 1;
            return true;
        }

        private static HlslRewriteRules.RuleResult Fail(string reason) =>
            new HlslRewriteRules.RuleResult
            {
                Failed = true,
                FailureReason = OmniL10n.Tr(reason),
            };
    }
}

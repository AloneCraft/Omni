using System;
using Omni.Localization;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// URP 17.x SpeedTree 7/8 の専用varyingを、Radial rasterとPhysical lightingへ分離します。
    /// 完全一致アンカーを要求し、上流差分では部分生成しません。
    /// </summary>
    internal static class HlslSpeedTreeFamilyRewrite
    {
        private const string SpeedTree7UvRead = "    half2 uv = input.uvHueVariation.xy;";
        private const string SpeedTree7BillboardUvRead =
            "    half2 uv = input.uvHueVariation.xy / max(input.omniDepthPositionOS.w, 1.0e-30f);";

        internal static HlslRewriteRules.RuleResult Apply(string logicalPath, string source)
        {
            string path = (logicalPath ?? string.Empty).Replace('\\', '/');
            if (path.EndsWith("/SpeedTree7CommonPasses.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplySpeedTree7Common(source);
            if (path.EndsWith("/SpeedTree7Passes.hlsl", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/SpeedTree7BillboardPasses.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplySpeedTree7Vertex(
                    source,
                    path.EndsWith("/SpeedTree7BillboardPasses.hlsl", StringComparison.OrdinalIgnoreCase));
            if (path.EndsWith("/SpeedTree8Passes.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplySpeedTree8(source);
            return new HlslRewriteRules.RuleResult { Text = source };
        }

        private static HlslRewriteRules.RuleResult ApplySpeedTree7Common(string source)
        {
            if (source.Contains("outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS", StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };

            string text = source;
            int matches = 0;
            if (!ReplaceOne(ref text,
                    "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"",
                    "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"\n" +
                    "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialShadowSpace.hlsl") + "\"",
                    ref matches))
                return Fail("SpeedTree7 Lighting include anchor changed.");
            if (!ReplaceOne(ref text,
                    "    float3 positionWS               : TEXCOORD7;\n" +
                    "    DECLARE_LIGHTMAP_OR_SH(lightmapUV, vertexSH, 8);\n" +
                    "    float4 clipPos                  : SV_POSITION;",
                    "    float3 positionWS               : TEXCOORD7;\n" +
                    "    DECLARE_LIGHTMAP_OR_SH(lightmapUV, vertexSH, 8);\n" +
                    "    float4 omniDepthPositionOS      : TEXCOORD13;\n" +
                    "    float4 clipPos                  : SV_POSITION;",
                    ref matches))
                return Fail("SpeedTree7 forward varying anchor changed.");
            if (!ReplaceOne(ref text,
                    "    half3 viewDirWS                 : TEXCOORD1;\n" +
                    "    float4 clipPos                  : SV_POSITION;",
                    "    half3 viewDirWS                 : TEXCOORD1;\n" +
                    "    float4 omniDepthPositionOS      : TEXCOORD13;\n" +
                    "    float4 clipPos                  : SV_POSITION;",
                    ref matches))
                return Fail("SpeedTree7 depth varying anchor changed.");
            if (!ReplaceOne(ref text,
                    "    half3 uvHueVariation            : TEXCOORD0;\n" +
                    "    float4 clipPos                  : SV_POSITION;",
                    "    half3 uvHueVariation            : TEXCOORD0;\n" +
                    "    float4 omniDepthPositionOS      : TEXCOORD13;\n" +
                    "    float4 clipPos                  : SV_POSITION;",
                    ref matches))
                return Fail("SpeedTree7 depth-normal varying anchor changed.");
            if (!ReplaceOne(ref text,
                    "    inputData.positionWS = input.positionWS.xyz;",
                    "    float3 omniFragmentPositionWSTrue =\n" +
                    "        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);\n" +
                    "    inputData.positionWS = omniFragmentPositionWSTrue;",
                    ref matches))
                return Fail("SpeedTree7 physical position anchor changed.");
            if (text.Contains("ShadowCoordInterpolatorAvailable()", StringComparison.Ordinal))
            {
                if (!RewriteModernFragment(ref text, "input", ref matches))
                    return Fail("SpeedTree7 URP 17.7 fragment shadow or distance fog anchor changed.");
            }
            else
            {
                if (!ReplaceOne(ref text,
                        "        inputData.shadowCoord = input.shadowCoord;",
                        "        inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                        "            omniFragmentPositionWSTrue, input.clipPos);",
                        ref matches) ||
                    !ReplaceOne(ref text,
                        "        inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);",
                        "        inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                        "            omniFragmentPositionWSTrue, input.clipPos);",
                        ref matches))
                    return Fail("SpeedTree7 fragment shadow anchor changed.");
                if (!ReplaceOne(ref text,
                        "inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0)",
                        "inputData.fogCoord = InitializeInputDataFog(float4(omniFragmentPositionWSTrue, 1.0)",
                        ref matches))
                    return Fail("SpeedTree7 fog position anchor changed.");
            }

            if (!ReplaceOne(ref text,
                    "GBufferFragOutput SpeedTree7Frag(SpeedTreeVertexOutput input)",
                    "GBufferFragOutput SpeedTree7Frag(SpeedTreeVertexOutput input, out float outputDepth : SV_Depth)",
                    ref matches) ||
                !ReplaceOne(ref text,
                    "half4 SpeedTree7Frag(SpeedTreeVertexOutput input) : SV_Target",
                    "half4 SpeedTree7Frag(SpeedTreeVertexOutput input, out float outputDepth : SV_Depth) : SV_Target",
                    ref matches))
                return Fail("SpeedTree7 forward fragment signature changed.");
            if (!InsertAfterSetup(ref text, "SpeedTree7Frag(",
                    "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "        input.omniDepthPositionOS, input.clipPos.z);", ref matches))
                return Fail("SpeedTree7 forward fragment setup changed.");

            if (!ReplaceOne(ref text,
                    "half4 SpeedTree7FragDepth(SpeedTreeVertexDepthOutput input) : SV_Target",
                    "half4 SpeedTree7FragDepth(SpeedTreeVertexDepthOutput input, out float outputDepth : SV_Depth) : SV_Target",
                    ref matches) ||
                !InsertAfterSetup(ref text, "SpeedTree7FragDepth(",
                    "\n#if defined(SHADOW_CASTER)\n" +
                    "    outputDepth = input.clipPos.z;\n#else\n" +
                    "    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "        input.omniDepthPositionOS, input.clipPos.z);\n#endif", ref matches))
                return Fail("SpeedTree7 depth fragment contract changed.");
            if (!ReplaceOne(ref text,
                    "half4 SpeedTree7FragDepthNormal(SpeedTreeVertexDepthNormalOutput input) : SV_Target",
                    "half4 SpeedTree7FragDepthNormal(SpeedTreeVertexDepthNormalOutput input, out float outputDepth : SV_Depth) : SV_Target",
                    ref matches) ||
                !InsertAfterSetup(ref text, "SpeedTree7FragDepthNormal(",
                    "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "        input.omniDepthPositionOS, input.clipPos.z);", ref matches))
                return Fail("SpeedTree7 depth-normal fragment contract changed.");

            const string texcoord = "    half3 uvHueVariation            : TEXCOORD0;";
            if (!ReplaceAll(ref text, texcoord,
                    "#if defined(UNIVERSAL_SPEEDTREE7BILLBOARD_PASSES_INCLUDED)\n" +
                    "    float3 uvHueVariation           : TEXCOORD0;\n#else\n" + texcoord + "\n#endif", 3, ref matches) ||
                !ReplaceAll(ref text, SpeedTree7UvRead,
                    "#if defined(UNIVERSAL_SPEEDTREE7BILLBOARD_PASSES_INCLUDED) && !defined(SHADOW_CASTER)\n" +
                    SpeedTree7BillboardUvRead + "\n#else\n" + SpeedTree7UvRead + "\n#endif", 3, ref matches) ||
                !ReplaceOne(ref text, "SETUP_DEBUG_TEXTURE_DATA(inputData, input.uvHueVariation.xy);",
                    "SETUP_DEBUG_TEXTURE_DATA(inputData, uv);", ref matches))
                return Fail("SpeedTree7 billboard UV anchors changed.");

            text = "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"\n" + text;
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static HlslRewriteRules.RuleResult ApplySpeedTree7Vertex(
            string source, bool billboard)
        {
            if (source.Contains("output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.vertex.xyz);", StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };

            string text = source;
            int matches = 0;
            if (billboard && (!ReplaceOne(ref text,
                    "void InitializeData(inout SpeedTreeVertexInput input, out half2 outUV, out half outHueVariation)",
                    "float _OmniSpeedTree7NativeBillboardVertices;\n\n" +
                    "void InitializeData(inout SpeedTreeVertexInput input, out float2 outUV, out float outHueVariation)", ref matches) ||
                !ReplaceAll(ref text,
                    "    InitializeData(input, output.uvHueVariation.xy, output.uvHueVariation.z);",
                    "    float3 omniBillboardInputCenter = input.vertex.xyz;\n" +
                    "    InitializeData(input, output.uvHueVariation.xy, output.uvHueVariation.z);\n" +
                    "#if !defined(SHADOW_CASTER)\n" +
                    "    if (_OmniSpeedTree7NativeBillboardVertices > 0.5 && OmniRadialUsesAnyTransform())\n" +
                    "        input.vertex.xyz -= omniBillboardInputCenter;\n" +
                    "#endif", 3, ref matches)))
                return Fail("SpeedTree7 billboard center anchors changed.");
            if (!ReplaceAll(ref text,
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.vertex.xyz);",
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.vertex.xyz);\n" +
                    "    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.vertex.xyz);",
                    3, ref matches))
                return Fail("SpeedTree7 vertex position anchors changed.");
            ReplaceAllOptional(ref text,
                "VertexLighting(vertexInput.positionWS, normalWS)",
                "VertexLighting(_OmniRadialTrueWS, normalWS)", ref matches);
            ReplaceAllOptional(ref text,
                "GetWorldSpaceNormalizeViewDir(vertexInput.positionWS)",
                "OmniRadialObjectToLogicalViewDirection(input.vertex.xyz)", ref matches);
            ReplaceAllOptional(ref text,
                "output.positionWS = vertexInput.positionWS;",
                "output.positionWS = _OmniRadialTrueWS;", ref matches);
            if (text.Contains("#if USE_VERTEX_SHADOW_COORD_INTERPOLATOR", StringComparison.Ordinal))
            {
                if (!ReplaceOne(ref text, "GetShadowCoord(vertexInput, IsSurfaceTypeTransparent())",
                        "OmniGetShadowCoordTrue(vertexInput, IsSurfaceTypeTransparent())", ref matches))
                    return Fail("SpeedTree URP 17.7 vertex shadow anchor changed.");
            }
            else
            {
                ReplaceAllOptional(ref text,
                    "GetShadowCoord(vertexInput)",
                    "OmniGetShadowCoordTrue(vertexInput)", ref matches);
            }
            ReplaceAllOptional(ref text,
                "OUTPUT_SH4(vertexInput.positionWS,",
                "OUTPUT_SH4(_OmniRadialTrueWS,", ref matches);
            if (billboard)
            {
                const string depthPosition = "    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.vertex.xyz);";
                // 深度と同じ重みで、切り抜きに使う UV の物理空間の透視補間を保ちます。
                if (!ReplaceAll(ref text, depthPosition,
                        depthPosition + "\n#if !defined(SHADOW_CASTER)\n" +
                        "    output.uvHueVariation.xy *= output.omniDepthPositionOS.w;\n#endif", 3, ref matches) ||
                    !ReplaceOne(ref text, SpeedTree7UvRead, SpeedTree7BillboardUvRead, ref matches))
                    return Fail("SpeedTree7 billboard UV interpolation anchors changed.");
                if (!ReplaceOne(ref text,
                        "half4 SpeedTree7FragDepthNormalBillboard(SpeedTreeVertexDepthNormalOutput input) : SV_Target",
                        "half4 SpeedTree7FragDepthNormalBillboard(SpeedTreeVertexDepthNormalOutput input, out float outputDepth : SV_Depth) : SV_Target",
                        ref matches) ||
                    !InsertAfterSetup(ref text, "SpeedTree7FragDepthNormalBillboard(",
                        "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                        "        input.omniDepthPositionOS, input.clipPos.z);", ref matches))
                    return Fail("SpeedTree7 billboard depth-normal fragment contract changed.");
            }
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static HlslRewriteRules.RuleResult ApplySpeedTree8(string source)
        {
            if (source.Contains("outputDepth = OmniRadialResolveFragmentDepth(\n        input.interpolated.omniDepthPositionOS", StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };

            string text = source;
            int matches = 0;
            if (!ReplaceOne(ref text,
                    "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"",
                    "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"\n" +
                    "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialShadowSpace.hlsl") + "\"",
                    ref matches))
                return Fail("SpeedTree8 Lighting include anchor changed.");
            if (!ReplaceAll(ref text,
                    "    float4 clipPos                  : SV_POSITION;",
                    "    float4 omniDepthPositionOS      : TEXCOORD13;\n" +
                    "    float4 clipPos                  : SV_POSITION;",
                    3, ref matches))
                return Fail("SpeedTree8 varying anchors changed.");
            if (!ReplaceAll(ref text,
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.vertex.xyz);",
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.vertex.xyz);\n" +
                    "    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.vertex.xyz);",
                    3, ref matches))
                return Fail("SpeedTree8 vertex position anchors changed.");
            ReplaceAllOptional(ref text,
                "VertexLighting(vertexInput.positionWS, normalWS)",
                "VertexLighting(_OmniRadialTrueWS, normalWS)", ref matches);
            ReplaceAllOptional(ref text,
                "GetWorldSpaceNormalizeViewDir(vertexInput.positionWS)",
                "OmniRadialObjectToLogicalViewDirection(input.vertex.xyz)", ref matches);
            if (!ReplaceOne(ref text,
                    "    output.positionWS = vertexInput.positionWS;",
                    "    output.positionWS = _OmniRadialTrueWS;", ref matches))
                return Fail("SpeedTree8 physical vertex position anchor changed.");
            if (text.Contains("#if USE_VERTEX_SHADOW_COORD_INTERPOLATOR", StringComparison.Ordinal))
            {
                if (!ReplaceOne(ref text, "GetShadowCoord(vertexInput, IsSurfaceTypeTransparent())",
                        "OmniGetShadowCoordTrue(vertexInput, IsSurfaceTypeTransparent())", ref matches))
                    return Fail("SpeedTree URP 17.7 vertex shadow anchor changed.");
            }
            else
            {
                ReplaceAllOptional(ref text,
                    "GetShadowCoord(vertexInput)",
                    "OmniGetShadowCoordTrue(vertexInput)", ref matches);
            }
            ReplaceAllOptional(ref text,
                "OUTPUT_SH4(vertexInput.positionWS,",
                "OUTPUT_SH4(_OmniRadialTrueWS,", ref matches);

            if (!ReplaceOne(ref text,
                    "    inputData.positionWS = input.interpolated.positionWS.xyz;",
                    "    float3 omniFragmentPositionWSTrue =\n" +
                    "        OmniRadialReconstructPhysicalWorldPosition(\n" +
                    "            input.interpolated.omniDepthPositionOS);\n" +
                    "    inputData.positionWS = omniFragmentPositionWSTrue;", ref matches))
                return Fail("SpeedTree8 fragment physical position anchor changed.");
            if (text.Contains("ShadowCoordInterpolatorAvailable()", StringComparison.Ordinal))
            {
                if (!RewriteModernFragment(ref text, "input.interpolated", ref matches))
                    return Fail("SpeedTree8 URP 17.7 fragment shadow or distance fog anchor changed.");
            }
            else
            {
                if (!ReplaceOne(ref text,
                        "        inputData.shadowCoord = input.interpolated.shadowCoord;",
                        "        inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                        "            omniFragmentPositionWSTrue, input.interpolated.clipPos);", ref matches) ||
                    !ReplaceOne(ref text,
                        "        inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);",
                        "        inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                        "            omniFragmentPositionWSTrue, input.interpolated.clipPos);", ref matches))
                    return Fail("SpeedTree8 fragment shadow anchors changed.");
                if (!ReplaceOne(ref text,
                        "InitializeInputDataFog(float4(input.interpolated.positionWS, 1.0)",
                        "InitializeInputDataFog(float4(omniFragmentPositionWSTrue, 1.0)", ref matches))
                    return Fail("SpeedTree8 fog position anchor changed.");
            }

            if (!ReplaceOne(ref text,
                    "GBufferFragOutput SpeedTree8Frag(SpeedTreeFragmentInput input)",
                    "GBufferFragOutput SpeedTree8Frag(SpeedTreeFragmentInput input, out float outputDepth : SV_Depth)", ref matches) ||
                !ReplaceOne(ref text,
                    "half4 SpeedTree8Frag(SpeedTreeFragmentInput input) : SV_Target",
                    "half4 SpeedTree8Frag(SpeedTreeFragmentInput input, out float outputDepth : SV_Depth) : SV_Target", ref matches) ||
                !InsertAfterSetup(ref text, "SpeedTree8Frag(",
                    "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "        input.interpolated.omniDepthPositionOS, input.interpolated.clipPos.z);", ref matches))
                return Fail("SpeedTree8 forward fragment contract changed.");
            if (!ReplaceOne(ref text,
                    "half4 SpeedTree8FragDepth(SpeedTreeVertexDepthOutput input) : SV_Target",
                    "half4 SpeedTree8FragDepth(SpeedTreeVertexDepthOutput input, out float outputDepth : SV_Depth) : SV_Target", ref matches) ||
                !InsertAfterSetup(ref text, "SpeedTree8FragDepth(",
                    "\n#if defined(SHADOW_CASTER)\n" +
                    "    outputDepth = input.clipPos.z;\n#else\n" +
                    "    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "        input.omniDepthPositionOS, input.clipPos.z);\n#endif", ref matches))
                return Fail("SpeedTree8 depth fragment contract changed.");
            if (!ReplaceOne(ref text,
                    "half4 SpeedTree8FragDepthNormal(SpeedTreeDepthNormalFragmentInput input) : SV_Target",
                    "half4 SpeedTree8FragDepthNormal(SpeedTreeDepthNormalFragmentInput input, out float outputDepth : SV_Depth) : SV_Target", ref matches) ||
                !InsertAfterSetup(ref text, "SpeedTree8FragDepthNormal(",
                    "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "        input.interpolated.omniDepthPositionOS, input.interpolated.clipPos.z);", ref matches))
                return Fail("SpeedTree8 depth-normal fragment contract changed.");

            text = "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"\n" + text;
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static bool RewriteModernFragment(ref string text, string varying, ref int matches)
        {
            const string native = "TransformWorldToShadowCoord(inputData.positionWS, IsSurfaceTypeTransparent())";
            string shadow = "OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, " +
                varying + ".clipPos, IsSurfaceTypeTransparent())";
            return ReplaceOne(ref text,
                    "ShadowCoordInterpolatorAvailable() ? " + varying + ".shadowCoord : " + native,
                    shadow, ref matches) &&
                ReplaceOne(ref text, "MainLightShadowsAvailable() ? " + native,
                    "MainLightShadowsAvailable() ? " + shadow, ref matches) &&
                ReplaceOne(ref text, "BlendDistanceFog(color.rgb, " + varying + ".clipPos)",
                    "BlendDistanceFogFromEyeDepth(color.rgb, -TransformWorldToView(inputData.positionWS).z)",
                    ref matches);
        }

        private static bool InsertAfterSetup(
            ref string text, string functionMarker, string insertion, ref int matches)
        {
            int function = text.IndexOf(functionMarker, StringComparison.Ordinal);
            if (function < 0) return false;
            const string setup = "UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(";
            int start = text.IndexOf(setup, function, StringComparison.Ordinal);
            if (start < 0) return false;
            int end = text.IndexOf(';', start);
            if (end < 0) return false;
            text = text.Insert(end + 1, insertion);
            matches++;
            return true;
        }

        private static bool ReplaceOne(
            ref string text, string oldValue, string newValue, ref int matches)
        {
            int first = text.IndexOf(oldValue, StringComparison.Ordinal);
            if (first < 0 || text.IndexOf(oldValue, first + oldValue.Length, StringComparison.Ordinal) >= 0)
                return false;
            text = text.Substring(0, first) + newValue + text.Substring(first + oldValue.Length);
            matches++;
            return true;
        }

        private static bool ReplaceAll(
            ref string text, string oldValue, string newValue, int expected, ref int matches)
        {
            int count = Count(text, oldValue);
            if (count != expected) return false;
            text = text.Replace(oldValue, newValue);
            matches += count;
            return true;
        }

        private static void ReplaceAllOptional(
            ref string text, string oldValue, string newValue, ref int matches)
        {
            int count = Count(text, oldValue);
            if (count == 0) return;
            text = text.Replace(oldValue, newValue);
            matches += count;
        }

        private static int Count(string text, string value)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }

        private static HlslRewriteRules.RuleResult Fail(string reason) =>
            new HlslRewriteRules.RuleResult
            {
                Failed = true,
                FailureReason = OmniL10n.Tr(reason),
            };
    }
}

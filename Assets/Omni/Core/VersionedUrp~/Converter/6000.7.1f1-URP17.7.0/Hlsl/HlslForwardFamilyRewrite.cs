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
            if (source.Contains("#if USE_VERTEX_SHADOW_COORD_INTERPOLATOR", StringComparison.Ordinal) &&
                source.Contains("ShadowCoordInterpolatorAvailable()", StringComparison.Ordinal))
                return ApplyUrp177SimpleLit(source);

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

        private static HlslRewriteRules.RuleResult ApplyUrp177SimpleLit(string source)
        {
            if (source.Contains("inputData.positionWS = omniFragmentPositionWSTrue;", StringComparison.Ordinal) &&
                source.Contains("OmniGetLogicalVertexNormalInputs(", StringComparison.Ordinal) &&
                source.Contains("SampleProbeSHVertex(_OmniRadialTrueWS,", StringComparison.Ordinal) &&
                source.Contains("OmniGetFragmentShadowCoordTrue(", StringComparison.Ordinal) &&
                source.Contains(HlslRewriteRules.Urp177PhysicalFog, StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };

            var included = HlslRewriteRules.InsertShadowSpaceInclude(source);
            if (included.Failed) return included;
            string text = included.Text;
            int matches = included.MatchCount;
            var edits = new (string Before, string After, int Count)[]
            {
                ("    inputData.positionWS = input.positionWS;",
                 "    float3 omniFragmentPositionWSTrue = OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);\n    inputData.positionWS = omniFragmentPositionWSTrue;", 1),
                ("half3(input.normalWS.w, input.tangentWS.w, input.bitangentWS.w)",
                 "(half3)OmniRadialReconstructLogicalViewDirection(input.omniDepthPositionOS)", 1),
                ("GetWorldSpaceNormalizeViewDir(inputData.positionWS)",
                 "(half3)OmniRadialReconstructLogicalViewDirection(input.omniDepthPositionOS)", 1),
                ("ShadowCoordInterpolatorAvailable() ? input.shadowCoord : TransformWorldToShadowCoord(inputData.positionWS, IsSurfaceTypeTransparent())",
                 "OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS, IsSurfaceTypeTransparent())", 1),
                ("MainLightShadowsAvailable() ? TransformWorldToShadowCoord(inputData.positionWS, IsSurfaceTypeTransparent())",
                 "MainLightShadowsAvailable() ? OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS, IsSurfaceTypeTransparent())", 1),
                ("GetVertexNormalInputs(input.normalOS, input.tangentOS)",
                 "OmniGetLogicalVertexNormalInputs(input.normalOS, input.tangentOS)", 1),
                ("output.positionWS.xyz = vertexInput.positionWS;",
                 "output.positionWS.xyz = _OmniRadialTrueWS;", 1),
                ("GetWorldSpaceViewDir(vertexInput.positionWS)",
                 "(half3)OmniGetLogicalViewDirection(input.positionOS.xyz)", 1),
                ("SampleProbeSHVertex(vertexInput.positionWS, output.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS)",
                 "SampleProbeSHVertex(_OmniRadialTrueWS, output.normalWS.xyz, (half3)OmniGetLogicalViewDirection(input.positionOS.xyz)", 2),
                ("VertexLighting(vertexInput.positionWS, normalInput.normalWS)",
                 "VertexLighting(_OmniRadialTrueWS, normalInput.normalWS)", 1),
                ("GetShadowCoord(vertexInput, IsSurfaceTypeTransparent())",
                 "OmniGetShadowCoordTrue(vertexInput, IsSurfaceTypeTransparent())", 1),
                (HlslRewriteRules.Urp177ScreenFog, HlslRewriteRules.Urp177PhysicalFog, 1),
            };
            foreach (var edit in edits)
            {
                int count = 0;
                int start = 0;
                while ((start = text.IndexOf(edit.Before, start, StringComparison.Ordinal)) >= 0)
                {
                    count++;
                    start += edit.Before.Length;
                }
                if (count != edit.Count) return Fail("URP 17.7 SimpleLit anchor mismatch: " + edit.Before);
                text = text.Replace(edit.Before, edit.After);
                matches += count;
            }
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

            bool useDistanceFog = text.Contains("ShaderLibrary/DistanceFog.hlsl", StringComparison.Ordinal);
            if (useDistanceFog)
            {
                // 17.7 uses explicit vertex SH branches with and without APV probe occlusion.
                const string native = "SampleProbeSHVertex(vertexInput.positionWS, output.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS)";
                const string physical = "SampleProbeSHVertex(_OmniRadialTrueWS, output.normalWS.xyz, output.omniLogicalViewDirectionWS";
                if (!ReplaceOne(ref text, native + ", output.probeOcclusion);",
                        physical + ", output.probeOcclusion);", out count))
                    return Fail("BakedLit URP 17.7 APV SH anchor changed.");
                matches += count;
                if (!ReplaceOne(ref text, native + ");", physical + ");", out count))
                    return Fail("BakedLit URP 17.7 vertex SH anchor changed.");
            }
            else if (!ReplaceOne(ref text,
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

            if (!useDistanceFog)
            {
                // URP 17.6 は頂点の positionVS.z（Omni では写像後）を霧の奥行きにする。
                // 標準と同じ濃さにするため、画素ごとに復元した物理の位置から奥行きを求める。
                if (!ReplaceOne(ref text, "    inputData.fogCoord = input.uv0AndFogCoord.z;",
                        "    inputData.fogCoord = TransformWorldToView(omniFragmentPositionWSTrue).z;",
                        out count))
                    return Fail("BakedLit fragment fog anchor changed.");
                matches += count;
            }

            if (useDistanceFog)
            {
                if (!ReplaceOne(ref text, "    giParams.positionWS = input.positionWS;",
                        "    giParams.positionWS = inputData.positionWS;", out count))
                    return Fail("BakedLit URP 17.7 fragment APV position anchor changed.");
                matches += count;
                if (!ReplaceOne(ref text, "    giParams.viewDirWS = input.viewDirWS;",
                        "    giParams.viewDirWS = inputData.viewDirectionWS;", out count))
                    return Fail("BakedLit URP 17.7 fragment APV view anchor changed.");
                matches += count;
                if (!ReplaceOne(ref text, "BlendDistanceFog(finalColor.rgb, input.positionCS)",
                        "BlendDistanceFogFromEyeDepth(finalColor.rgb, -TransformWorldToView(inputData.positionWS).z)",
                        out count))
                    return Fail("BakedLit URP 17.7 distance fog anchor changed.");
                matches += count;
            }

            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static HlslRewriteRules.RuleResult ApplyUnlit(string source)
        {
            bool useDistanceFog = source.Contains("ShaderLibrary/DistanceFog.hlsl", StringComparison.Ordinal);
            const string physicalFog = "BlendDistanceFogColorFromEyeDepth(finalColor.rgb, " +
                "-TransformWorldToView(OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)).z, " +
                "unity_FogColor.rgb * inputData.preExposureMultiplier)";
            if (source.Contains("output.positionWS = _OmniRadialTrueWS;", StringComparison.Ordinal) &&
                (!useDistanceFog || source.Contains(physicalFog, StringComparison.Ordinal)))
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
            int fog = 0;
            if (useDistanceFog)
            {
                // The Unlit surface color is already pre-exposed. Only the fog color needs the multiplier.
                if (!ReplaceOne(ref text,
                        "BlendDistanceFogExposed(finalColor.rgb, input.positionCS, inputData.preExposureMultiplier)",
                        physicalFog, out fog))
                    return Fail("Unlit URP 17.7 distance fog anchor changed.");
            }
            else
            {
                // URP 17.6 は頂点の positionVS.z（Omni では写像後）を霧の奥行きにする。
                // 標準と同じ濃さにするため、画素ごとに復元した物理の位置から奥行きを求める（Lit と同じ）。
                if (!ReplaceOne(ref text,
                        "        float viewZ = -input.fogCoord;",
                        "        float viewZ = -TransformWorldToView(\n" +
                        "            OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)).z;",
                        out fog))
                    return Fail("Unlit fragment fog anchor changed.");
            }

            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = count + second + fog };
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

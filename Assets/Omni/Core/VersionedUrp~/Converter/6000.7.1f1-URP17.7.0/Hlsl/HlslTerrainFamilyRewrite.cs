using System;
using Omni.Localization;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>URP TerrainLit surfaceのForward照明とcamera depthをRadial契約へ接続します。</summary>
    internal static class HlslTerrainFamilyRewrite
    {
        internal static HlslRewriteRules.RuleResult Apply(string logicalPath, string source)
        {
            string path = (logicalPath ?? string.Empty).Replace('\\', '/');
            if (path.EndsWith("/Terrain/TerrainLitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyDepthNormals(source);
            if (!path.EndsWith("/Terrain/TerrainLitPasses.hlsl", StringComparison.OrdinalIgnoreCase))
                return new HlslRewriteRules.RuleResult { Text = source };
            if (source.Contains("inputData.positionWS = omniFragmentPositionWSTrue;", StringComparison.Ordinal) &&
                source.Contains("outputDepth = OmniRadialResolveFragmentDepth(", StringComparison.Ordinal))
                return AddPatchSurfaceNormals(source, 0, depthNormals: false);

            string text = source;
            int matches = 0;
            if (!ReplaceOne(ref text,
                    "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"",
                    "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"\n" +
                    "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialShadowSpace.hlsl") + "\"", ref matches))
                return Fail("TerrainLit Lighting include anchor changed.");
            if (!ReplaceOne(ref text,
                    "    float4 clipPos                  : SV_POSITION;\n" +
                    "    UNITY_VERTEX_OUTPUT_STEREO",
                    "    half3 omniLogicalViewDirectionWS : TEXCOORD11;\n" +
                    "    float4 omniDepthPositionOS        : TEXCOORD13;\n" +
                    "    float4 clipPos                    : SV_POSITION;\n" +
                    "    UNITY_VERTEX_OUTPUT_STEREO", ref matches))
                return Fail("TerrainLit forward varying anchor changed.");
            if (!ReplaceOne(ref text,
                    "    float4 clipPos      : SV_POSITION;\n" +
                    "    float2 texcoord     : TEXCOORD0;",
                    "    float4 clipPos             : SV_POSITION;\n" +
                    "    float2 texcoord            : TEXCOORD0;\n" +
                    "    float4 omniDepthPositionOS : TEXCOORD13;", ref matches))
                return Fail("TerrainLit lean varying anchor changed.");

            if (!ReplaceOne(ref text,
                    "    inputData.positionWS = IN.positionWS;",
                    "    float3 omniFragmentPositionWSTrue =\n" +
                    "        OmniRadialReconstructPhysicalWorldPosition(IN.omniDepthPositionOS);\n" +
                    "    inputData.positionWS = omniFragmentPositionWSTrue;", ref matches))
                return Fail("TerrainLit physical fragment position anchor changed.");
            bool modern = source.Contains("ShaderLibrary/DistanceFog.hlsl", StringComparison.Ordinal);
            if (modern)
            {
                if (!RewriteModernFragment(ref text, ref matches))
                    return Fail("TerrainLit URP 17.7 fragment view, shadow or distance fog anchor changed.");
            }
            else
            {
                if (!ReplaceAll(ref text,
                        "GetWorldSpaceNormalizeViewDir(IN.positionWS)",
                        "IN.omniLogicalViewDirectionWS", 2, ref matches))
                    return Fail("TerrainLit fragment view anchors changed.");
                if (!ReplaceOne(ref text,
                        "        inputData.shadowCoord = IN.shadowCoord;",
                        "        inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                        "            omniFragmentPositionWSTrue, IN.clipPos);", ref matches) ||
                    !ReplaceOne(ref text,
                        "        inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);",
                        "        inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                        "            omniFragmentPositionWSTrue, IN.clipPos);", ref matches))
                    return Fail("TerrainLit fragment shadow anchors changed.");
                ReplaceAllOptional(ref text,
                    "InitializeInputDataFog(float4(IN.positionWS, 1.0)",
                    "InitializeInputDataFog(float4(omniFragmentPositionWSTrue, 1.0)", ref matches);
            }

            if (!ReplaceOne(ref text,
                    "    VertexPositionInputs Attributes = GetVertexPositionInputs(v.positionOS.xyz);",
                    "    VertexPositionInputs Attributes = GetVertexPositionInputs(v.positionOS.xyz);\n" +
                    "    o.omniDepthPositionOS = OmniRadialInvariantDepthPosition(v.positionOS.xyz);\n" +
                    "    o.omniLogicalViewDirectionWS =\n" +
                    "        OmniRadialObjectToLogicalViewDirection(v.positionOS.xyz);", ref matches))
                return Fail("TerrainLit vertex position anchor changed.");
            string dynamicLightmap = modern ? "USE_DYNAMICLIGHTMAP_UV_INTERPOLATOR" : "defined(DYNAMICLIGHTMAP_ON)";
            if (!ReplaceOne(ref text,
                    "    o.clipPos = Attributes.positionCS;",
                    "    o.clipPos = Attributes.positionCS;" + WeightUvs(dynamicLightmap), ref matches))
                return Fail("TerrainLit vertex texture coordinate anchor changed.");
            ReplaceAllOptional(ref text,
                "GetWorldSpaceNormalizeViewDir(Attributes.positionWS)",
                "o.omniLogicalViewDirectionWS", ref matches);
            if (!ReplaceOne(ref text,
                    "VertexLighting(Attributes.positionWS, o.normal.xyz)",
                    "VertexLighting(_OmniRadialTrueWS, o.normal.xyz)", ref matches))
                return Fail("TerrainLit vertex lighting anchor changed.");
            if (!ReplaceOne(ref text,
                    "    o.positionWS = Attributes.positionWS;",
                    "    o.positionWS = _OmniRadialTrueWS;", ref matches))
                return Fail("TerrainLit physical vertex position anchor changed.");
            if (!ReplaceOne(ref text,
                    modern ? "GetShadowCoord(Attributes, IsSurfaceTypeTransparent())"
                        : "o.shadowCoord = GetShadowCoord(Attributes);",
                    modern ? "OmniGetShadowCoordTrue(Attributes, IsSurfaceTypeTransparent())"
                        : "o.shadowCoord = OmniGetShadowCoordTrue(Attributes);", ref matches))
                return Fail("TerrainLit vertex shadow anchor changed.");
            if (!ReplaceOne(ref text,
                    "OUTPUT_SH4(Attributes.positionWS,",
                    "OUTPUT_SH4(_OmniRadialTrueWS,", ref matches))
                return Fail("TerrainLit SH position anchor changed.");

            if (!ReplaceOne(ref text,
                    "GBufferFragOutput SplatmapFragment(Varyings IN)",
                    "GBufferFragOutput SplatmapFragment(Varyings IN, out float outputDepth : SV_Depth)", ref matches) ||
                !ReplaceOne(ref text,
                    "#ifdef _WRITE_RENDERING_LAYERS\n" +
                    "    , out uint outRenderingLayers : SV_Target1\n" +
                    "#endif\n" +
                    "    )",
                    "#ifdef _WRITE_RENDERING_LAYERS\n" +
                    "    , out uint outRenderingLayers : SV_Target1\n" +
                    "#endif\n" +
                    "    , out float outputDepth : SV_Depth\n" +
                    "    )", ref matches))
                return Fail("TerrainLit forward fragment signature changed.");
            if (!InsertAfter(ref text, "SplatmapFragment(",
                    "UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);",
                    "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "        IN.omniDepthPositionOS, IN.clipPos.z);" + UnweightUvs(dynamicLightmap), ref matches))
                return Fail("TerrainLit forward fragment setup changed.");

            // ShadowCasterはRadial写像を掛けず、caster位置だけを影受けと同じ物理world位置へ揃えます。
            if (!ReplaceOne(ref text,
                    "    float3 positionWS = TransformObjectToWorld(v.position.xyz);\n" +
                    "    float3 normalWS = TransformObjectToWorldNormal(v.normalOS);",
                    "    float3 positionWS = OmniRadialShadowPhysicalPosition(v.position.xyz);\n" +
                    "    float3 normalWS = OmniRadialUsesAnyTransform()\n" +
                    "        ? OmniRadialObjectToLogicalNormal(v.normalOS)\n" +
                    "        : TransformObjectToWorldNormal(v.normalOS);", ref matches))
                return Fail("TerrainLit shadow caster position anchor changed.");
            if (!ReplaceOne(ref text,
                    "    o.clipPos = clipPos;\n\n" +
                    "    o.texcoord = v.texcoord;",
                    "    o.clipPos = clipPos;\n" +
                    "    o.omniDepthPositionOS = float4(v.position.xyz, 1.0f);\n\n" +
                    "    o.texcoord = v.texcoord;", ref matches))
                return Fail("TerrainLit shadow varying anchor changed.");
            if (!ReplaceOne(ref text,
                    "    o.clipPos = TransformObjectToHClip(v.position.xyz);\n" +
                    "    o.texcoord = v.texcoord;",
                    "    o.clipPos = TransformObjectToHClip(v.position.xyz);\n" +
                    "    o.omniDepthPositionOS = OmniRadialInvariantDepthPosition(v.position.xyz);\n" +
                    "    o.texcoord = v.texcoord * o.omniDepthPositionOS.w;", ref matches))
                return Fail("TerrainLit depth vertex anchor changed.");
            if (!ReplaceOne(ref text,
                    "half4 DepthOnlyFragment(VaryingsLean IN) : SV_TARGET",
                    "half4 DepthOnlyFragment(VaryingsLean IN, out float outputDepth : SV_Depth) : SV_TARGET", ref matches))
                return Fail("TerrainLit depth fragment signature changed.");
            if (!InsertAfter(ref text, "DepthOnlyFragment(", "{",
                    "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "        IN.omniDepthPositionOS, IN.clipPos.z);\n" +
                    "    IN.texcoord /= max(IN.omniDepthPositionOS.w, 1.0e-30f);", ref matches))
                return Fail("TerrainLit depth fragment setup changed.");

            text = "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"\n" + text;
            return AddPatchSurfaceNormals(text, matches, depthNormals: false);
        }

        /// <summary>
        /// TerrainLitのDepthNormals Passを、Forward／DepthOnlyと同じRadial深度へ揃えます。Depth Priming（Forced）では
        /// このPassが深度prepassになり、色PassはZTest Equalで比較するため、補正が無いと色が落ちます。
        /// TerrainInstancingで書き換えた後の頂点位置を、ForwardのSplatmapVertと同じく深度の入力にします。
        /// </summary>
        private static HlslRewriteRules.RuleResult ApplyDepthNormals(string source)
        {
            if (source.Contains("outputDepth = OmniRadialResolveFragmentDepth(", StringComparison.Ordinal))
                return AddPatchSurfaceNormals(source, 0, depthNormals: true);

            string text = source;
            int matches = 0;
            if (!ReplaceOne(ref text,
                    "    float4 clipPos                  : SV_POSITION;\n" +
                    "    UNITY_VERTEX_OUTPUT_STEREO",
                    "    float4 omniDepthPositionOS      : TEXCOORD13;\n" +
                    "    float4 clipPos                  : SV_POSITION;\n" +
                    "    UNITY_VERTEX_OUTPUT_STEREO", ref matches))
                return Fail("TerrainLit depth-normals varying anchor changed.");
            if (!ReplaceOne(ref text,
                    "    o.clipPos = attributes.positionCS;\n    return o;",
                    "    o.clipPos = attributes.positionCS;\n" +
                    "    o.omniDepthPositionOS = OmniRadialInvariantDepthPosition(v.positionOS.xyz);" +
                    WeightUvs(null) + "\n    return o;", ref matches))
                return Fail("TerrainLit depth-normals vertex anchor changed.");
            if (!ReplaceOne(ref text,
                    "void DepthNormalOnlyFragment(\n    VaryingsDepthNormal IN\n",
                    "void DepthNormalOnlyFragment(\n    VaryingsDepthNormal IN\n" +
                    "    , out float outputDepth : SV_Depth\n", ref matches))
                return Fail("TerrainLit depth-normals fragment signature changed.");
            if (!InsertAfter(ref text, "DepthNormalOnlyFragment(", "{",
                    "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "        IN.omniDepthPositionOS, IN.clipPos.z);" + UnweightUvs(null), ref matches))
                return Fail("TerrainLit depth-normals fragment setup changed.");

            text = "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"\n" + text;
            return AddPatchSurfaceNormals(text, matches, depthNormals: true);
        }

        private static HlslRewriteRules.RuleResult AddPatchSurfaceNormals(string text, int matches, bool depthNormals)
        {
            const string includeName = "Runtime/Sharders/RadialTerrainPatchNormals.hlsl";
            if (text.Contains(includeName, StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };

            string fragment = depthNormals ? "void DepthNormalOnlyFragment(" : "void InitializeInputData(";
            const string vertexBasis = "half3x3(-IN.tangent.xyz, IN.bitangent.xyz, IN.normal.xyz)";
            string assignment = depthNormals ? "half3 normalWS = " : "inputData.normalWS = ";
            const string legacyNormal = "IN.normal";
            const string modernNormal = "IN.normal.xyz";
            string legacyFallback = assignment + legacyNormal + ";";
            string modernFallback = assignment + modernNormal + ";";
            // 両系列で代入先は同じです。元の法線の型を保ち、未知の形や複数の候補は拒否します。
            int legacyMatches = Count(text, legacyFallback);
            int modernMatches = Count(text, modernFallback);
            if (legacyMatches + modernMatches != 1)
                return Fail("TerrainLit patch normal anchors changed.");
            string normal = modernMatches == 1 ? modernNormal : legacyNormal;
            if (!ReplaceOne(ref text, fragment,
                    "#include \"" + OmniProductPaths.Combine(includeName) + "\"\n\n" + fragment, ref matches) ||
                !ReplaceOne(ref text, vertexBasis,
                    "OmniTerrainPatchTangentToWorld(IN.uvMainAndLM.xy, " + vertexBasis + ")", ref matches) ||
                !ReplaceOne(ref text, assignment + normal + ";",
                    assignment + "OmniTerrainPatchBaseNormal(IN.uvMainAndLM.xy, " + normal + ");", ref matches))
                return Fail("TerrainLit patch normal anchors changed.");
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        // 写像した頂点では、三角形の途中のテクスチャ座標が元の透視とずれます。Lit と同じ重みを掛けて補間し、画素で割り戻します。
        private static string WeightUvs(string dynamicLightmap) => ScaleUvs("o", "*= o.omniDepthPositionOS.w;", dynamicLightmap);

        private static string UnweightUvs(string dynamicLightmap) =>
            ScaleUvs("IN", "/= max(IN.omniDepthPositionOS.w, 1.0e-30f);", dynamicLightmap);

        private static string ScaleUvs(string varyings, string operation, string dynamicLightmap)
        {
            string text = "\n    " + varyings + ".uvMainAndLM " + operation +
                "\n#ifndef TERRAIN_SPLAT_BASEPASS" +
                "\n    " + varyings + ".uvSplat01 " + operation +
                "\n    " + varyings + ".uvSplat23 " + operation +
                "\n#endif";
            return dynamicLightmap == null
                ? text
                : text + "\n#if " + dynamicLightmap + "\n    " + varyings + ".dynamicLightmapUV " + operation + "\n#endif";
        }

        private static bool RewriteModernFragment(ref string text, ref int matches)
        {
            const string nativeShadow = "TransformWorldToShadowCoord(inputData.positionWS, IsSurfaceTypeTransparent())";
            const string physicalShadow =
                "OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, IN.clipPos, IsSurfaceTypeTransparent())";
            return ReplaceOne(ref text, "GetWorldSpaceNormalizeViewDir(IN.positionWS)",
                    "IN.omniLogicalViewDirectionWS", ref matches) &&
                ReplaceOne(ref text, "ShadowCoordInterpolatorAvailable() ? IN.shadowCoord : " + nativeShadow,
                    physicalShadow, ref matches) &&
                ReplaceOne(ref text, "MainLightShadowsAvailable() ? " + nativeShadow,
                    "MainLightShadowsAvailable() ? " + physicalShadow, ref matches) &&
                ReplaceOne(ref text, "SplatmapFinalColor(inout URP_LIGHT_ACCUM4 color, float4 positionCS)",
                    "SplatmapFinalColor(inout URP_LIGHT_ACCUM4 color, float linearEyeDepth)", ref matches) &&
                ReplaceOne(ref text, "BlendDistanceFogColor(color.rgb, positionCS, half3(0,0,0))",
                    "BlendDistanceFogColorFromEyeDepth(color.rgb, linearEyeDepth, half3(0,0,0))", ref matches) &&
                ReplaceOne(ref text, "BlendDistanceFog(color.rgb, positionCS)",
                    "BlendDistanceFogFromEyeDepth(color.rgb, linearEyeDepth)", ref matches) &&
                ReplaceAll(ref text, "SplatmapFinalColor(color, IN.clipPos);",
                    "SplatmapFinalColor(color, -TransformWorldToView(inputData.positionWS).z);", 2, ref matches);
        }

        private static bool InsertAfter(
            ref string text, string function, string marker, string insertion, ref int matches)
        {
            int start = text.IndexOf(function, StringComparison.Ordinal);
            if (start < 0) return false;
            int at = text.IndexOf(marker, start, StringComparison.Ordinal);
            if (at < 0) return false;
            at += marker.Length;
            text = text.Insert(at, insertion);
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

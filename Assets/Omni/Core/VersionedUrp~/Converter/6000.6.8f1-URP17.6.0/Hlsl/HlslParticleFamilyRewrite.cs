using System;
using Omni.Localization;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// URP Particle family の共有 varying、Forward、Depth、DepthNormals を
    /// Omni の Mapped raster / Physical lighting / Physical depth 契約へ揃えます。
    /// </summary>
    internal static class HlslParticleFamilyRewrite
    {
        internal static HlslRewriteRules.RuleResult Apply(string logicalPath, string source,
            ShaderConversionAnnotations annotations = null)
        {
            string path = (logicalPath ?? string.Empty).Replace('\\', '/');
            if (path.EndsWith("/ParticlesInput.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyInput(source);
            if (path.EndsWith("/ParticlesLitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyForward(source, lit: true, unlit: false, annotations);
            if (path.EndsWith("/ParticlesSimpleLitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyForward(source, lit: false, unlit: false, annotations);
            if (path.EndsWith("/ParticlesUnlitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyForward(source, lit: false, unlit: true, annotations);
            if (path.EndsWith("/ParticlesDepthOnlyPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyDepthOnly(source);
            if (path.EndsWith("/ParticlesDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyDepthNormals(source);
            if (path.EndsWith("/ParticlesEditorPass.hlsl", StringComparison.OrdinalIgnoreCase))
                return ApplyEditorPass(source);
            return new HlslRewriteRules.RuleResult { Text = source };
        }

        /// <summary>
        /// ParticleのScene PickingでもEntities Graphicsが供給するEntity IDを返します。
        /// Scene Picking pass側のDOTS includeが非DOTS時のGameObject IDとの互換も担うため、
        /// ここでは返却値だけを一意に置換します。
        /// </summary>
        private static HlslRewriteRules.RuleResult ApplyEditorPass(string source)
        {
            const string legacyReturn = "    return _SelectionID;";
            const string entityReturn = "    return unity_SelectionID;";
            string text = source;
            // 選択・PickingもForwardと同じRadialのラスタ位置で描きます。
            if (!UseHookedVertexPosition(ref text, "input.positionOS.xyz", out int matches))
                return Fail("Particle Editor vertex position anchor changed.");
            int legacyCount = Count(text, legacyReturn);
            int entityCount = Count(text, entityReturn);

            if (legacyCount == 0 && entityCount == 1)
                return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
            if (legacyCount != 1 || entityCount != 0)
                return Fail("Particle Editor picking selection ID anchor changed.");

            if (!ReplaceOne(ref text, legacyReturn, entityReturn, out int count))
                return Fail("Particle Editor picking selection ID anchor changed.");
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches + count };
        }

        /// <summary>
        /// URP 17.6のParticle PassはGetParticleVertexPositionInputsを使います。この関数は
        /// ParticlesInstancing.hlslでRadialの頂点フック（GetVertexPositionInputsのマクロ）より前に定義されるため、
        /// そのままでは深度・選択のPassだけがRadial変換されないラスタ位置になります。Depth Priming（Forced）では
        /// 色PassのZTest Equalが一致せず、Omni側のParticleがほぼ描かれませんでした。ApplyForwardと同じく、
        /// フック済みのGetVertexPositionInputsへ揃えます（旧URPの呼び出しはそのまま受け入れます）。
        /// </summary>
        private static bool UseHookedVertexPosition(ref string text, string argument, out int count)
        {
            string particleCall = "GetParticleVertexPositionInputs(" + argument + ")";
            string hookedCall = "GetVertexPositionInputs(" + argument + ")";
            count = 0;
            int particleCalls = Count(text, particleCall);
            if (particleCalls == 1)
            {
                text = text.Replace(particleCall, hookedCall);
                count = 1;
                return true;
            }
            return particleCalls == 0 && Count(text, hookedCall) == 1;
        }

        private static HlslRewriteRules.RuleResult ApplyInput(string source)
        {
            if (Count(source, "float4 omniDepthPositionOS") == 3)
                return new HlslRewriteRules.RuleResult { Text = source };

            string text = source;
            int matches = 0;
            if (!ReplaceOne(ref text,
                    "    float4 clipPos                  : SV_POSITION;",
                    "    float4 clipPos                  : SV_POSITION;\n" +
                    "    float4 omniDepthPositionOS      : TEXCOORD13;",
                    out int count))
                return Fail("ParticlesInput VaryingsParticle anchor changed.");
            matches += count;
            if (!ReplaceOne(ref text,
                    "struct VaryingsDepthOnlyParticle\n{\n" +
                    "    float4 clipPos                      : SV_POSITION;\n\n" +
                    "    #if defined(_ALPHATEST_ON)",
                    "struct VaryingsDepthOnlyParticle\n{\n" +
                    "    float4 clipPos                      : SV_POSITION;\n" +
                    "    float4 omniDepthPositionOS          : TEXCOORD13;\n\n" +
                    "    #if defined(_ALPHATEST_ON)",
                    out count))
                return Fail("ParticlesInput VaryingsDepthOnlyParticle anchor changed.");
            matches += count;
            if (!ReplaceOne(ref text,
                    "struct VaryingsDepthNormalsParticle\n{\n" +
                    "    float4 clipPos                      : SV_POSITION;\n\n" +
                    "    #if defined(_ALPHATEST_ON)\n" +
                    "        half4 color",
                    "struct VaryingsDepthNormalsParticle\n{\n" +
                    "    float4 clipPos                      : SV_POSITION;\n" +
                    "    float4 omniDepthPositionOS          : TEXCOORD13;\n\n" +
                    "    #if defined(_ALPHATEST_ON)\n" +
                    "        half4 color",
                    out count))
                return Fail("ParticlesInput VaryingsDepthNormalsParticle anchor changed.");
            matches += count;
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static HlslRewriteRules.RuleResult ApplyForward(
            string source, bool lit, bool unlit, ShaderConversionAnnotations annotations = null)
        {
            if (source.Contains(
                    "particleParams.positionWS.xyz = omniFragmentPositionWSTrue;",
                    StringComparison.Ordinal) &&
                source.Contains("OmniRadialResolveFragmentDepth(", StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };

            string text = source;
            int matches = 0;
            if (!text.StartsWith(
                    "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"",
                    StringComparison.Ordinal))
            {
                text = "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"\n" + text;
                matches++;
            }

            if (!unlit)
            {
                if (!ReplaceOne(ref text,
                        "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"",
                        "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"\n" +
                        "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialShadowSpace.hlsl") + "\"",
                        out int includeCount))
                    return Fail("Particle Lighting include anchor changed.");
                matches += includeCount;
            }

            if (!ReplaceOne(ref text,
                    "    inputData.positionWS = input.positionWS.xyz;",
                    "    float3 omniFragmentPositionWSTrue =\n" +
                    "        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);\n" +
                    "    inputData.positionWS = omniFragmentPositionWSTrue;",
                    out int count))
                return Fail("Particle fragment physical position anchor changed.");
            matches += count;

            // URP 17.7 uses the fragment eye depth directly for distance fog.
            bool useDistanceFog = Count(text, "ShaderLibrary/DistanceFog.hlsl") == 1;
            if (useDistanceFog)
            {
                const string eyeDepth = "-TransformWorldToView(inputData.positionWS).z";
                string oldFog = unlit
                    ? "BlendDistanceFogExposed(finalColor.rgb, input.clipPos, inputData.preExposureMultiplier)"
                    : "BlendDistanceFog(color.rgb, input.clipPos)";
                string newFog = unlit
                    ? "BlendDistanceFogColorFromEyeDepth(finalColor.rgb, " + eyeDepth +
                      ", unity_FogColor.rgb * inputData.preExposureMultiplier)"
                    : "BlendDistanceFogFromEyeDepth(color.rgb, " + eyeDepth + ")";
                if (!ReplaceOne(ref text, oldFog, newFog, out count))
                    return Fail("Particle distance fog anchor changed.");
            }
            else if (!ReplaceOne(ref text,
                    "    inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS.xyz, 1.0), input.positionWS.w);",
                    "    inputData.fogCoord = InitializeInputDataFog(float4(inputData.positionWS, 1.0), input.positionWS.w);",
                    out count))
                return Fail("Particle physical fog position anchor changed.");
            matches += count;

            if (!unlit && useDistanceFog)
            {
                const string shadow = "OmniGetFragmentShadowCoordTrue(" +
                    "omniFragmentPositionWSTrue, input.clipPos, IsSurfaceTypeTransparent())";
                const string native = "TransformWorldToShadowCoord(inputData.positionWS, IsSurfaceTypeTransparent())";
                if (!ReplaceOne(ref text, "ShadowCoordInterpolatorAvailable() ? input.shadowCoord : " + native,
                        shadow, out count))
                    return Fail("Particle URP 17.7 interpolated shadow anchor changed.");
                matches += count;
                if (!ReplaceOne(ref text, "MainLightShadowsAvailable() ? " + native,
                        "MainLightShadowsAvailable() ? " + shadow, out count))
                    return Fail("Particle URP 17.7 fragment shadow anchor changed.");
                matches += count;
                if (!ReplaceOne(ref text, "GetShadowCoord(vertexInput, IsSurfaceTypeTransparent())",
                        "OmniGetShadowCoordTrue(vertexInput, IsSurfaceTypeTransparent())", out count))
                    return Fail("Particle URP 17.7 vertex shadow anchor changed.");
                matches += count;
            }
            else if (!unlit)
            {
                if (!ReplaceOne(ref text,
                        "    inputData.shadowCoord = input.shadowCoord;",
                        "    inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                        "        omniFragmentPositionWSTrue, input.clipPos);",
                        out count))
                    return Fail("Particle interpolated shadow anchor changed.");
                matches += count;
                if (!ReplaceOne(ref text,
                        "    inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);",
                        "    inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(\n" +
                        "        omniFragmentPositionWSTrue, input.clipPos);",
                        out count))
                    return Fail("Particle fragment shadow anchor changed.");
                matches += count;
            }

            string vertexAnchor = unlit
                ? "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                  "    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);"
                : (lit
                    ? "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                      "    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);\n\n" +
                      "    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);"
                    : "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                      "    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);\n" +
                      "    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);");
            // URP 17.6でGetVertexPositionInputs/GetVertexNormalInputsの呼び出しが、GPU Particle
            // Instancing対応のGetParticleVertexPositionInputs/GetParticleVertexNormalInputsへ
            // 置き換わった（Instancing未使用時は同じGetVertexPositionInputs/GetVertexNormalInputsへ
            // 委譲するだけの後方互換ラッパー、ParticlesInstancing.hlsl）。新旧どちらのURPでも
            // 変換できるよう両方のanchorを試す。
            string particleVertexAnchor = vertexAnchor
                .Replace(
                    "GetVertexPositionInputs(input.positionOS.xyz)",
                    "GetParticleVertexPositionInputs(input.positionOS.xyz)")
                .Replace(
                    "GetVertexNormalInputs(input.normalOS, input.tangentOS)",
                    "GetParticleVertexNormalInputs(input.normalOS, input.tangentOS)");
            string vertexReplacement =
                "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                "    VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs(\n" +
                "        input.normalOS, input.tangentOS);" +
                (unlit ? string.Empty : "\n\n    half3 viewDirWS = OmniGetLogicalViewDirection(input.positionOS.xyz);");
            if (!ReplaceOne(ref text, particleVertexAnchor, vertexReplacement, out count) &&
                !ReplaceOne(ref text, vertexAnchor, vertexReplacement, out count))
                return Fail("Particle vertex logical normal/view anchor changed.");
            matches += count;

            if (unlit)
            {
                if (!ReplaceOne(ref text,
                        "    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);",
                        "    half3 viewDirWS = OmniGetLogicalViewDirection(input.positionOS.xyz);",
                        out count))
                    return Fail("Unlit Particle logical view anchor changed.");
                matches += count;
            }
            else
            {
                if (!ReplaceOne(ref text,
                        "    OUTPUT_SH4(vertexInput.positionWS, output.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.vertexSH, output.probeOcclusion);",
                        "    OUTPUT_SH4(_OmniRadialTrueWS, output.normalWS.xyz, viewDirWS, output.vertexSH, output.probeOcclusion);",
                        out count))
                    return Fail("Particle SH anchor changed.");
                matches += count;
            }

            if (lit)
            {
                string vertexLightType = useDistanceFog ? "URP_LIGHT_ACCUM3" : "half3";
                if (!ReplaceOne(ref text,
                        "    " + vertexLightType + " vertexLight = VertexLighting(vertexInput.positionWS, half3(normalInput.normalWS));",
                        "    " + vertexLightType + " vertexLight = VertexLighting(_OmniRadialTrueWS, half3(normalInput.normalWS));",
                        out count))
                    return Fail("Lit Particle vertex lighting anchor changed.");
                matches += count;
            }

            string mappedPosition = lit || unlit
                ? "    output.positionWS.xyz = vertexInput.positionWS;"
                : "    output.positionWS.xyz = vertexInput.positionWS.xyz;";
            if (!ReplaceOne(ref text, mappedPosition,
                    "    output.positionWS.xyz = _OmniRadialTrueWS;", out count))
                return Fail("Particle positionWS output anchor changed.");
            matches += count;

            string vertexDepth = "    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);\n";
            if (unlit)
            {
                // 深度用の同次 weight を使い、写像後も物理カメラと同じ透視補間でテクスチャを読みます。
                vertexDepth +=
                    "    output.texcoord *= output.omniDepthPositionOS.w;\n" +
                    "#if defined(_FLIPBOOKBLENDING_ON)\n" +
                    "    output.texcoord2AndBlend *= output.omniDepthPositionOS.w;\n" +
                    "#endif\n";
            }
            if (!ReplaceOne(ref text, "    return output;", vertexDepth + "    return output;",
                    out count))
                return Fail("Particle vertex depth transport anchor changed.");
            matches += count;

            string fragmentName = unlit ? "fragParticleUnlit" : "ParticlesLitFragment";
            if (!ReplaceOne(ref text,
                    $"half4 {fragmentName}(VaryingsParticle input) : SV_Target",
                    $"half4 {fragmentName}(VaryingsParticle input, out float outputDepth : SV_Depth) : SV_Target",
                    out count))
                return Fail("Particle fragment signature anchor changed.");
            matches += count;

            int fragmentStart = text.IndexOf(fragmentName + "(", StringComparison.Ordinal);
            int setup = text.IndexOf(
                "UNITY_SETUP_INSTANCE_ID(input);", fragmentStart, StringComparison.Ordinal);
            if (fragmentStart < 0 || setup < 0)
                return Fail("Particle fragment setup anchor changed.");
            setup += "UNITY_SETUP_INSTANCE_ID(input);".Length;
            text = text.Insert(setup,
                "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                "        input.omniDepthPositionOS, input.clipPos.z);");
            matches++;

            const string initParticleParams = "    InitParticleParams(input, particleParams);";
            string fragmentUv = unlit
                ? "    float omniParticleUvInvWeight = rcp(max(input.omniDepthPositionOS.w, 1.0e-30f));\n" +
                  "    input.texcoord *= omniParticleUvInvWeight;\n" +
                  "#if defined(_FLIPBOOKBLENDING_ON)\n" +
                  "    input.texcoord2AndBlend *= omniParticleUvInvWeight;\n" +
                  "#endif\n"
                : string.Empty;
            if (!ReplaceOne(ref text, initParticleParams,
                    fragmentUv + initParticleParams + "\n" +
                    "    float3 omniFragmentPositionWSTrue =\n" +
                    "        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);\n" +
                    "    particleParams.positionWS.xyz = omniFragmentPositionWSTrue;",
                    out count))
                return Fail("ParticleParams physical position anchor changed.");
            matches += count;

            if (annotations != null)
            {
                const string version = ShaderConversionAnnotations.Unreleased;
                const string uvReason = "Preserve perspective-correct UV interpolation after radial projection.";
                const string physicalReason = "Supply the reconstructed physical position to particle shading.";
                const string fogReason = "Calculate particle fog from the reconstructed physical position.";
                annotations.Track(text, version, "Use physical particle positions for shading, fog, and radial depth.");
                annotations.DescribeRemovedLine("inputData.positionWS = input.positionWS.xyz;", "0.1.0", physicalReason);
                annotations.DescribeAddedLine("float3 omniFragmentPositionWSTrue =", "0.1.0", physicalReason);
                annotations.DescribeAddedLine("OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);",
                    "0.1.0", physicalReason);
                annotations.DescribeAddedLine("inputData.positionWS = omniFragmentPositionWSTrue;", "0.1.0", physicalReason);
                annotations.DescribeAddedLine("particleParams.positionWS.xyz = omniFragmentPositionWSTrue;", "0.1.0", physicalReason);
                annotations.DescribeRemovedLine(
                    "inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS.xyz, 1.0), input.positionWS.w);",
                    "0.1.0", fogReason);
                annotations.DescribeAddedLine(
                    "inputData.fogCoord = InitializeInputDataFog(float4(inputData.positionWS, 1.0), input.positionWS.w);",
                    "0.1.0", fogReason);
                annotations.DescribeAddedLine(
                    "output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);",
                    version, "Carry the position needed to reconstruct fragment depth.");
                annotations.DescribeAddedLine("output.texcoord *= output.omniDepthPositionOS.w;", version, uvReason);
                annotations.DescribeAddedLine("output.texcoord2AndBlend *= output.omniDepthPositionOS.w;", version, uvReason);
                annotations.DescribeAddedLine("float omniParticleUvInvWeight = rcp(max(input.omniDepthPositionOS.w, 1.0e-30f));",
                    version, uvReason);
                annotations.DescribeAddedLine("input.texcoord *= omniParticleUvInvWeight;", version, uvReason);
                annotations.DescribeAddedLine("input.texcoord2AndBlend *= omniParticleUvInvWeight;", version, uvReason);
            }
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static HlslRewriteRules.RuleResult ApplyDepthOnly(string source)
        {
            if (source.Contains("OmniRadialResolveFragmentDepth(", StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };
            string text = IncludeRadial(source);
            int matches = 1;
            if (!UseHookedVertexPosition(ref text, "input.vertex.xyz", out int count))
                return Fail("Particle DepthOnly vertex position anchor changed.");
            matches += count;
            if (!ReplaceOne(ref text, "    return output;",
                    "    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.vertex.xyz);\n" +
                    "    return output;", out count))
                return Fail("Particle DepthOnly vertex anchor changed.");
            matches += count;
            if (!ReplaceOne(ref text,
                    "half DepthOnlyFragment(VaryingsDepthOnlyParticle input) : SV_TARGET",
                    "half DepthOnlyFragment(VaryingsDepthOnlyParticle input, out float outputDepth : SV_Depth) : SV_TARGET",
                    out count))
                return Fail("Particle DepthOnly fragment signature changed.");
            matches += count;
            if (!InsertFragmentDepth(ref text, "DepthOnlyFragment", out count))
                return Fail("Particle DepthOnly fragment setup changed.");
            matches += count;
            if (!ReplaceOne(ref text, "    return input.clipPos.z;", "    return outputDepth;", out count))
                return Fail("Particle DepthOnly return anchor changed.");
            matches += count;
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static HlslRewriteRules.RuleResult ApplyDepthNormals(string source)
        {
            if (source.Contains("OmniRadialResolveFragmentDepth(", StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };
            string text = IncludeRadial(source);
            int matches = 1;
            string depthNormalsVertexAnchor =
                "    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normal, input.tangent);\n\n" +
                "    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);";
            // ApplyForwardと同じURP 17.6のGetParticleVertexNormalInputsへの置き換えに追従します。
            string depthNormalsParticleVertexAnchor = depthNormalsVertexAnchor.Replace(
                "GetVertexNormalInputs(input.normal, input.tangent)",
                "GetParticleVertexNormalInputs(input.normal, input.tangent)");
            string depthNormalsVertexReplacement =
                "    VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs(\n" +
                "        input.normal, input.tangent);\n\n" +
                "    half3 viewDirWS = OmniGetLogicalViewDirection(input.vertex.xyz);";
            if (!ReplaceOne(ref text, depthNormalsParticleVertexAnchor, depthNormalsVertexReplacement, out int count) &&
                !ReplaceOne(ref text, depthNormalsVertexAnchor, depthNormalsVertexReplacement, out count))
                return Fail("Particle DepthNormals logical normal/view anchor changed.");
            matches += count;
            if (!UseHookedVertexPosition(ref text, "input.vertex.xyz", out count))
                return Fail("Particle DepthNormals vertex position anchor changed.");
            matches += count;
            if (!ReplaceOne(ref text, "    return output;",
                    "    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.vertex.xyz);\n" +
                    "    return output;", out count))
                return Fail("Particle DepthNormals vertex depth anchor changed.");
            matches += count;
            if (!ReplaceOne(ref text,
                    "half4 DepthNormalsFragment(VaryingsDepthNormalsParticle input) : SV_TARGET",
                    "half4 DepthNormalsFragment(VaryingsDepthNormalsParticle input, out float outputDepth : SV_Depth) : SV_TARGET",
                    out count))
                return Fail("Particle DepthNormals fragment signature changed.");
            matches += count;
            if (!InsertFragmentDepth(ref text, "DepthNormalsFragment", out count))
                return Fail("Particle DepthNormals fragment setup changed.");
            matches += count;
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }

        private static bool InsertFragmentDepth(ref string text, string fragmentName, out int count)
        {
            count = 0;
            int fragmentStart = text.IndexOf(fragmentName + "(", StringComparison.Ordinal);
            int setup = text.IndexOf(
                "UNITY_SETUP_INSTANCE_ID(input);", fragmentStart, StringComparison.Ordinal);
            if (fragmentStart < 0 || setup < 0)
                return false;
            setup += "UNITY_SETUP_INSTANCE_ID(input);".Length;
            text = text.Insert(setup,
                "\n    outputDepth = OmniRadialResolveFragmentDepth(\n" +
                "        input.omniDepthPositionOS, input.clipPos.z);");
            count = 1;
            return true;
        }

        private static string IncludeRadial(string source) =>
            "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"\n" + source;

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

        private static bool ReplaceOne(
            ref string text, string oldValue, string newValue, out int count)
        {
            count = 0;
            int first = text.IndexOf(oldValue, StringComparison.Ordinal);
            if (first < 0 ||
                text.IndexOf(oldValue, first + oldValue.Length, StringComparison.Ordinal) >= 0)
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

using System;
using Omni.Localization;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// URP SSAOのdepth reconstructionをRadialのmapped raster / physical AO契約へ
    /// 書き換えます。URPソース形状が変わった場合は部分適用せずFail Closedします。
    /// </summary>
    internal static class HlslSsaoFamilyRewrite
    {
        internal const string SourcePath =
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SSAO.hlsl";
        internal const string CommonInclude =
            "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/SSAOCommon.hlsl\"";
        internal const string CommonSourcePath =
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SSAOCommon.hlsl";
        private const string ModernCenter =
            "float centerEyeDepth = GetGTAOCenterEyeDepth(config, positionSS, centerRawDepth);";
        internal static readonly string RuntimeInclude =
            OmniProductPaths.Combine("Runtime/Sharders/RadialScreenSpace.hlsl");

        internal static bool UsesModernGtao(string source) =>
            source.Contains(ModernCenter, StringComparison.Ordinal);

        internal static HlslRewriteRules.RuleResult Apply(
            string logicalPath,
            string source)
        {
            string normalized = (logicalPath ?? string.Empty).Replace('\\', '/');
            if (!string.Equals(normalized, SourcePath, StringComparison.OrdinalIgnoreCase))
                return new HlslRewriteRules.RuleResult { Text = source };
            if (source.Contains(RuntimeInclude, StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };

            bool modern = UsesModernGtao(source);
            string depth = modern ? "eyeDepth" : "linearDepth";
            string centerDepth = modern ? "centerEyeDepth" : "centerLinearDepth";
            string text = source;
            int matches = 0;
            if (!ReplaceExpected(ref text,
                    "float4 _CameraViewZExtent[2];",
                    "float4 _CameraViewZExtent[2];\n\n" +
                    "#include \"" + RuntimeInclude + "\"\n" +
                    $"float3 ReconstructViewPos(float2 uv, float {depth});",
                    1, out int count))
                return Fail("URP SSAO camera reconstruction declarations changed.");
            matches += count;

            if (!ReplaceExpected(ref text,
                    "    return GetLinearEyeDepth(rawDepth);",
                    "    float standardLinearDepth = GetLinearEyeDepth(rawDepth);\n" +
                    "    return OmniRadialScreenPhysicalLinearEyeDepth(\n" +
                    "        ReconstructViewPos(uv, standardLinearDepth),\n" +
                    "        standardLinearDepth);",
                    1, out count))
                return Fail("URP SSAO neighbour depth reconstruction changed.");
            matches += count;

            if (!ReplaceExpected(ref text,
                    $"float3 ReconstructViewPos(float2 uv, float {depth})\n{{",
                    $"float3 ReconstructViewPos(float2 uv, float {depth})\n{{\n" +
                    "    float2 omniRasterUV = uv;",
                    1, out count))
                return Fail("URP SSAO ReconstructViewPos signature changed.");
            matches += count;

            if (!ReplaceExpected(ref text,
                    "    // Screen is y-inverted.",
                    "    if (OmniRadialScreenEnabled())\n" +
                    $"        {depth} = GetLinearEyeDepth(SampleDepth(omniRasterUV, DOWNSAMPLE));\n\n" +
                    "    // Screen is y-inverted.",
                    1, out count))
                return Fail("URP SSAO ReconstructViewPos body changed.");
            matches += count;

            if (!ReplaceExpected(ref text,
                    "    return viewPos;",
                    "    return OmniRadialScreenToPhysicalCameraRelative(viewPos);",
                    1, out count))
                return Fail("URP SSAO ReconstructViewPos return changed.");
            matches += count;

            if (!ReplaceExpected(ref text,
                    $"float {centerDepth} = GetLinearEyeDepth(centerRawDepth);",
                    "float centerStandardLinearDepth = GetLinearEyeDepth(centerRawDepth);\n" +
                    $"    float {centerDepth} = OmniRadialScreenPhysicalLinearEyeDepth(\n" +
                    "        ReconstructViewPos(uv, centerStandardLinearDepth),\n" +
                    "        centerStandardLinearDepth);",
                    modern ? 1 : 2, out count))
                return Fail("URP SSAO center depth anchors changed.");
            matches += count;

            if (!ReplaceExpected(ref text,
                    "        half3 vpos_s1 = half3(centerViewPos + v_s1);\n" +
                    "        half2 spos_s1 = half2(\n" +
                    "            camTransform000102.x * vpos_s1.x + camTransform000102.y * vpos_s1.y + camTransform000102.z * vpos_s1.z,\n" +
                    "            camTransform101112.x * vpos_s1.x + camTransform101112.y * vpos_s1.y + camTransform101112.z * vpos_s1.z\n" +
                    "        );",
                    "        half3 vpos_s1 = half3(centerViewPos + v_s1);\n" +
                    "        half3 omniMappedVpos_s1 = half3(\n" +
                    "            OmniRadialScreenToMappedCameraRelative(vpos_s1));\n" +
                    "        half2 spos_s1 = half2(\n" +
                    "            camTransform000102.x * omniMappedVpos_s1.x + camTransform000102.y * omniMappedVpos_s1.y + camTransform000102.z * omniMappedVpos_s1.z,\n" +
                    "            camTransform101112.x * omniMappedVpos_s1.x + camTransform101112.y * omniMappedVpos_s1.y + camTransform101112.z * omniMappedVpos_s1.z\n" +
                    "        );",
                    1, out count))
                return Fail("URP SSAO physical sample reprojection changed.");
            matches += count;

            if (!ReplaceExpected(ref text,
                    "            zDist = half(-dot(UNITY_MATRIX_V[2].xyz, vpos_s1));\n" +
                    "            uv_s1_01 = saturate(half2(spos_s1 * rcp(zDist) + HALF_ONE) * HALF_HALF);",
                    "            zDist = half(-dot(UNITY_MATRIX_V[2].xyz, vpos_s1));\n" +
                    "            half omniMappedZDist = half(-dot(\n" +
                    "                UNITY_MATRIX_V[2].xyz, omniMappedVpos_s1));\n" +
                    "            uv_s1_01 = saturate(half2(\n" +
                    "                spos_s1 * rcp(omniMappedZDist) + HALF_ONE) * HALF_HALF);",
                    1, out count))
                return Fail("URP SSAO radial projection divisor changed.");
            matches += count;

            if (!ReplaceExpected(ref text,
                    $"float {depth}_s = GetLinearEyeDepth(rawDepth_s);",
                    "float standardLinearDepth_s = GetLinearEyeDepth(rawDepth_s);\n" +
                    $"        float {depth}_s = OmniRadialScreenPhysicalLinearEyeDepth(\n" +
                    "            ReconstructViewPos(uv_s1_01, standardLinearDepth_s),\n" +
                    "            standardLinearDepth_s);",
                    1, out count))
                return Fail("URP SSAO sample depth anchor changed.");
            matches += count;

            if (modern)
            {
                if (!RewriteModernGtao(ref text, out count))
                    return Fail("URP 17.7 GTAO eye-depth reconstruction changed.");
            }
            else if (!ReplaceExpected(ref text,
                    "float3 positionVS = GetPositionVS(positionSS, centerRawDepth, config.depthToViewParams);",
                    "float3 standardPositionVS = GetPositionVS(\n" +
                    "        positionSS, centerRawDepth, config.depthToViewParams);\n" +
                    "    float3 positionVS = OmniRadialScreenPositionVS(\n" +
                    "        standardPositionVS,\n" +
                    "        ReconstructViewPos(uv, centerStandardLinearDepth));",
                    1, out count))
                return Fail("URP GTAO view position anchor changed.");
            matches += count;

            text = System.Text.RegularExpressions.Regex.Replace(
                text, @"\bGetLinearEyeDepth\(", "OmniExperimentSsaoEyeDepth(");
            string includeLine = "#include \"" + RuntimeInclude + "\"\n";
            if (!ReplaceExpected(ref text, includeLine, includeLine +
                "float OmniExperimentSsaoEyeDepth(float rawDepth)\n" +
                "{\n" +
                "    if (OmniRadialSplitProjectionEnabled())\n" +
                "        return OmniRadialDecodePerspectiveEyeDepth(rawDepth, OmniRadialMappedProjectionDepthRow());\n" +
                "    return GetLinearEyeDepth(rawDepth);\n" +
                "}\n", 1, out _))
                return Fail("Omni SSAO depth include missing.");
            return new HlslRewriteRules.RuleResult
            {
                Text = text,
                MatchCount = matches,
            };
        }

        private static bool RewriteModernGtao(ref string text, out int matches)
        {
            matches = 0;
            if (!ReplaceExpected(ref text,
                    "    float3 positionVS = GetPositionVSFromEyeDepth(positionSS, centerEyeDepth, config.depthToViewParams);\n",
                    string.Empty, 1, out int positionCount) ||
                !ReplaceExpected(ref text, ModernCenter,
                    "float centerMappedEyeDepth = GetGTAOCenterEyeDepth(config, positionSS, centerRawDepth);\n" +
                    "    float3 positionVS = GetPositionVSFromEyeDepth(positionSS, centerMappedEyeDepth, config.depthToViewParams);\n" +
                    "    float centerEyeDepth = positionVS.z;",
                    1, out int centerCount) ||
                !ReplaceExpected(ref text,
                    "    half centerRawEyeDepth = half(GetLinearEyeDepth(centerRawDepth));",
                    "    half centerRawEyeDepth = half(GetPositionVSFromEyeDepth(\n" +
                    "        positionSS, GetLinearEyeDepth(centerRawDepth), config.depthToViewParams).z);",
                    1, out int rawCount))
                return false;
            matches = positionCount + centerCount + rawCount;
            return true;
        }

        internal static HlslRewriteRules.RuleResult ApplyModernCommon(string source)
        {
            const string signature = "float3 GetPositionVSFromEyeDepth(float2 positionSS, float eyeDepth, float4 depthToViewParams)";
            string text = source;
            const string eyeDepthSignature = "float GetLinearEyeDepth(float rawDepth)";
            if (!ReplaceExpected(ref text, eyeDepthSignature,
                    "#include \"" + RuntimeInclude + "\"\n\n" + eyeDepthSignature, 1, out int includeCount) ||
                !ReplaceExpected(ref text,
                    "    return LinearEyeDepth(rawDepth, _ZBufferParams);",
                    "    if (OmniRadialSplitProjectionEnabled())\n" +
                    "        return OmniRadialDecodePerspectiveEyeDepth(rawDepth, OmniRadialMappedProjectionDepthRow());\n" +
                    "    return LinearEyeDepth(rawDepth, _ZBufferParams);",
                    1, out int decodeCount) ||
                !ReplaceExpected(ref text, signature,
                    "float3 OmniGtaoPhysicalPosition(float3 mappedPosition)\n" +
                    "{\n" +
                    "    if (!OmniRadialScreenEnabled()) return mappedPosition;\n" +
                    "    // URP GTAO stores positive eye depth as view Z.\n" +
                    "    float3 mappedCameraRelative = _OmniRadialCamera_ViewRow0.xyz * mappedPosition.x +\n" +
                    "        _OmniRadialCamera_ViewRow1.xyz * mappedPosition.y -\n" +
                    "        _OmniRadialCamera_ViewRow2.xyz * mappedPosition.z;\n" +
                    "    float3 physicalCameraRelative = OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative);\n" +
                    "    float3 physicalPosition = OmniRadialScreenPositionVS(mappedPosition, physicalCameraRelative);\n" +
                    "    return float3(physicalPosition.xy, -physicalPosition.z);\n" +
                    "}\n\n" + signature,
                    1, out int functionCount) ||
                !ReplaceExpected(ref text,
                    "    return float3(positionSS * depthToViewParams.xy - depthToViewParams.zw, eyeDepth);",
                    "    return OmniGtaoPhysicalPosition(float3(positionSS * depthToViewParams.xy - depthToViewParams.zw, eyeDepth));",
                    1, out int orthoCount) ||
                !ReplaceExpected(ref text,
                    "    return float3((positionSS * depthToViewParams.xy - depthToViewParams.zw) * eyeDepth, eyeDepth);",
                    "    return OmniGtaoPhysicalPosition(float3((positionSS * depthToViewParams.xy - depthToViewParams.zw) * eyeDepth, eyeDepth));",
                    1, out int perspectiveCount))
                return Fail("URP 17.7 GTAO shared view position contract changed.");
            return new HlslRewriteRules.RuleResult
            {
                Text = text,
                MatchCount = includeCount + decodeCount + functionCount + orthoCount + perspectiveCount,
            };
        }

        private static bool ReplaceExpected(
            ref string text,
            string oldValue,
            string newValue,
            int expectedCount,
            out int count)
        {
            count = Count(text, oldValue);
            if (count != expectedCount)
                return false;
            text = text.Replace(oldValue, newValue);
            return true;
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

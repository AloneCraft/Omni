using System;
using Omni.Localization;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>URP Spatial MappingのZWrite passへRadial fragment depthを接続します。</summary>
    internal static class HlslSpatialMappingFamilyRewrite
    {
        internal static HlslRewriteRules.RuleResult Apply(
            string logicalPath, string source)
        {
            string path = (logicalPath ?? string.Empty).Replace('\\', '/');
            if (path.EndsWith(
                    "/Shaders/SpatialMappingOcclusion.shader",
                    StringComparison.OrdinalIgnoreCase))
            {
                return ApplyOcclusion(source);
            }

            if (path.EndsWith(
                    "/Shaders/SpatialMappingWireframe.shader",
                    StringComparison.OrdinalIgnoreCase))
            {
                return ApplyWireframe(source);
            }

            return new HlslRewriteRules.RuleResult { Text = source };
        }

        private static HlslRewriteRules.RuleResult ApplyOcclusion(string source)
        {
            if (source.Contains(
                    "outputDepth = OmniRadialResolveFragmentDepth(",
                    StringComparison.Ordinal))
            {
                return new HlslRewriteRules.RuleResult { Text = source };
            }

            string text = source;
            int matches = 0;
            if (!ReplaceOne(ref text,
                    "            #pragma fragment frag",
                    "            #pragma fragment frag\n            #pragma target 3.5",
                    ref matches) ||
                !ReplaceOne(ref text,
                    "                float4 vertex  : SV_POSITION;",
                    "                float4 vertex : SV_POSITION;\n" +
                    "                float4 omniDepthPositionOS : TEXCOORD13;",
                    ref matches) ||
                !ReplaceOne(ref text,
                    "                output.vertex = vertexInput.positionCS;",
                    "                output.vertex = vertexInput.positionCS;\n" +
                    "                output.omniDepthPositionOS =\n" +
                    "                    OmniRadialInvariantDepthPosition(input.positionOS.xyz);",
                    ref matches) ||
                !ReplaceOne(ref text,
                    "            half4 frag(Varyings input) : SV_Target",
                    "            half4 frag(\n" +
                    "                Varyings input, out float outputDepth : SV_Depth) : SV_Target",
                    ref matches) ||
                !ReplaceOne(ref text,
                    "                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);\n\n" +
                    "                return half4(0,0,0,0);",
                    "                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);\n" +
                    "                outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "                    input.omniDepthPositionOS, input.vertex.z);\n\n" +
                    "                return half4(0,0,0,0);",
                    ref matches))
            {
                return Fail("SpatialMappingOcclusion anchors changed.");
            }

            return new HlslRewriteRules.RuleResult
            {
                Text = text,
                MatchCount = matches,
            };
        }

        private static HlslRewriteRules.RuleResult ApplyWireframe(string source)
        {
            if (source.Contains(
                    "outputDepth = OmniRadialResolveFragmentDepth(",
                    StringComparison.Ordinal))
            {
                return new HlslRewriteRules.RuleResult { Text = source };
            }

            string text = source;
            int matches = 0;
            if (!ReplaceOne(ref text,
                    "            #pragma fragment frag",
                    "            #pragma fragment frag\n            #pragma target 4.5",
                    ref matches) ||
                !ReplaceOne(ref text,
                    "                float4 worldSpacePosition : TEXCOORD1;",
                    "                float4 worldSpacePosition : TEXCOORD1;\n" +
                    "                float4 omniDepthPositionOS : TEXCOORD2;",
                    ref matches) ||
                !ReplaceOne(ref text,
                    "                output.worldSpacePosition = mul(UNITY_MATRIX_M, input.positionOS);",
                    "                output.worldSpacePosition = float4(_OmniRadialTrueWS, 1.0f);\n" +
                    "                output.omniDepthPositionOS =\n" +
                    "                    OmniRadialInvariantDepthPosition(input.positionOS.xyz);",
                    ref matches) ||
                !ReplaceOne(ref text,
                    "                float4 dist : TEXCOORD1;",
                    "                float4 dist : TEXCOORD1;\n" +
                    "                float4 omniDepthPositionOS : TEXCOORD2;",
                    ref matches))
            {
                return Fail("SpatialMappingWireframe varying anchors changed.");
            }

            for (int vertex = 0; vertex < 3; vertex++)
            {
                string worldAssignment =
                    $"                o.worldSpacePosition = i[{vertex}].worldSpacePosition;";
                string depthAssignment = worldAssignment + "\n" +
                    $"                o.omniDepthPositionOS = i[{vertex}].omniDepthPositionOS;";
                if (!ReplaceOne(
                        ref text, worldAssignment, depthAssignment, ref matches))
                {
                    return Fail("SpatialMappingWireframe geometry append anchors changed.");
                }
            }

            if (!ReplaceOne(ref text,
                    "            half4 frag(g2f i) : SV_Target",
                    "            half4 frag(\n" +
                    "                g2f i, out float outputDepth : SV_Depth) : SV_Target",
                    ref matches) ||
                !ReplaceOne(ref text,
                    "            {\n                float minDistanceToEdge",
                    "            {\n" +
                    "                outputDepth = OmniRadialResolveFragmentDepth(\n" +
                    "                    i.omniDepthPositionOS, i.projectionSpaceVertex.z);\n" +
                    "                float minDistanceToEdge",
                    ref matches))
            {
                return Fail("SpatialMappingWireframe fragment anchors changed.");
            }

            return new HlslRewriteRules.RuleResult
            {
                Text = text,
                MatchCount = matches,
            };
        }

        private static bool ReplaceOne(
            ref string text, string oldValue, string newValue, ref int matches)
        {
            int first = text.IndexOf(oldValue, StringComparison.Ordinal);
            if (first < 0 ||
                text.IndexOf(oldValue, first + oldValue.Length, StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            text = text.Substring(0, first) + newValue +
                text.Substring(first + oldValue.Length);
            matches++;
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

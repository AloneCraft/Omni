using System;
using System.Text.RegularExpressions;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// URP の TerrainDetailLitPasses（インスタンスを使わない Vertex Lit の小物）の照明、影、霧、深度を Radial の契約へつなぎます。
    /// URP 17.7 の形だけに当たります。1 つでも当たる数が違えば、何も書き換えずに失敗します。
    /// </summary>
    internal static class HlslTerrainDetailRewrite
    {
        internal static HlslRewriteRules.RuleResult Apply(string source)
        {
            string text = (source ?? string.Empty).Replace("\r\n", "\n");
            string failure = null;
            int matches = 0;
            void Replace(string anchor, string replacement, int expected)
            {
                if (failure != null) return;
                int count = 0;
                for (int at = text.IndexOf(anchor, StringComparison.Ordinal); at >= 0;
                     at = text.IndexOf(anchor, at + anchor.Length, StringComparison.Ordinal)) count++;
                if (count != expected) { failure = "TerrainDetailLit anchor changed: " + anchor; return; }
                text = text.Replace(anchor, replacement);
                matches += count;
            }

            string includes =
                "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"\n" +
                "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialShadowSpace.hlsl") + "\"\n";
            const string shadow =
                "OmniGetFragmentShadowCoordTrue(OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS), input.PositionCS";

            Replace("struct Attributes\n", includes + "\nstruct Attributes\n", 1);
            var position = new Regex(@"float4\s+PositionCS\s*: SV_POSITION;[^\n]*");
            if (failure == null && position.Matches(text).Count != 1) failure = "TerrainDetailLit varying anchor changed.";
            if (failure == null)
            {
                text = position.Replace(text, m => m.Value + "\n    float4 omniDepthPositionOS : TEXCOORD13;", 1);
                matches++;
            }

            Replace("inputData.positionWS = input.PositionWS;",
                "inputData.positionWS = OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);", 1);
            Replace("output.PositionWS = vertexInput.positionWS;", "output.PositionWS = _OmniRadialTrueWS;", 1);
            Replace("GetAdditionalLight(i, vertexInput.positionWS)", "GetAdditionalLight(i, _OmniRadialTrueWS)", 1);
            Replace("output.PositionCS = vertexInput.positionCS;",
                "output.PositionCS = OmniRadialLogicalNearRasterClip(vertexInput.positionCS);\n" +
                "    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.PositionOS.xyz);", 1);
            Replace("ShadowCoordInterpolatorAvailable() ? input.ShadowCoords : TransformWorldToShadowCoord(input.PositionWS, IsSurfaceTypeTransparent())",
                shadow + ", IsSurfaceTypeTransparent())", 1);
            Replace("TransformWorldToShadowCoord(input.PositionWS, IsSurfaceTypeTransparent())",
                shadow + ", IsSurfaceTypeTransparent())", 1);
            Replace("GetShadowCoord(vertexInput, IsSurfaceTypeTransparent())",
                "OmniGetShadowCoordTrue(vertexInput, IsSurfaceTypeTransparent())", 1);
            Replace("SampleProbeSHVertex(vertexInput.positionWS, NormalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS)",
                "SampleProbeSHVertex(_OmniRadialTrueWS, NormalWS.xyz, (half3)OmniGetLogicalViewDirection(input.PositionOS.xyz)", 2);
            Replace("BlendDistanceFog(color.rgb, input.PositionCS)",
                "BlendDistanceFogFromEyeDepth(color.rgb, -TransformWorldToView(inputData.positionWS).z)", 1);
            Replace("half4 TerrainLitForwardFragment(Varyings input) : SV_Target\n{\n",
                "half4 TerrainLitForwardFragment(Varyings input, out float outputDepth : SV_Depth) : SV_Target\n{\n" +
                "    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.PositionCS.z, 1.0f, true);\n", 1);

            return failure != null
                ? new HlslRewriteRules.RuleResult { Failed = true, FailureReason = failure, Text = source }
                : new HlslRewriteRules.RuleResult { Text = text, MatchCount = matches };
        }
    }
}

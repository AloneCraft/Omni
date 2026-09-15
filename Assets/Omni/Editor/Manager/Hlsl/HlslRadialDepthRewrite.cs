using System;
using System.Text.RegularExpressions;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>URPの色・深度・法線パスへ同じピクセル深度契約を生成します。</summary>
    internal static class HlslRadialDepthRewrite
    {
        internal static HlslSidecarMaterializer.MaterializeResult Apply(string source, string path)
        {
            string fragment;
            string position;
            if (path.EndsWith("/LitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
            { fragment = "LitPassFragment"; position = "input.positionOS.xyz"; }
            else if (path.EndsWith("/SimpleLitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
            { fragment = "LitPassFragmentSimple"; position = "input.positionOS.xyz"; }
            else if (path.EndsWith("/BakedLitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
            { fragment = "BakedLitForwardPassFragment"; position = "input.positionOS.xyz"; }
            else if (path.EndsWith("/UnlitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase))
            { fragment = "UnlitPassFragment"; position = "input.positionOS.xyz"; }
            else if (path.EndsWith("/DepthOnlyPass.hlsl", StringComparison.OrdinalIgnoreCase))
            { fragment = "DepthOnlyFragment"; position = "input.position.xyz"; }
            else if (path.EndsWith("/LitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase))
            { fragment = "DepthNormalsFragment"; position = "input.positionOS.xyz"; }
            else return new() { Text = source };
            const string varyingDeclaration =
                "float4 omniDepthPositionOS : TEXCOORD13;";
            const string vertexAssignment =
                "output.omniDepthPositionOS = OmniRadialDepthPosition(";
            const string fragmentResolve =
                "OmniRadialResolveFragmentDepth(input.omniDepthPositionOS";

            bool hasVaryingDeclaration = source.Contains(varyingDeclaration);
            bool hasVertexAssignment = source.Contains(vertexAssignment);
            bool hasFragmentResolve = source.Contains(fragmentResolve);
            if (hasVaryingDeclaration && hasVertexAssignment && hasFragmentResolve)
                return new() { Text = source };

            // A lighting rewrite may legitimately reference omniDepthPositionOS before this
            // pass adds the transport contract.  A bare identifier is therefore not an
            // idempotence marker.  Conversely, a partially injected transport contract must
            // fail closed instead of duplicating fields or silently emitting invalid HLSL.
            if (hasVaryingDeclaration || hasVertexAssignment || hasFragmentResolve)
            {
                return new()
                {
                    Failed = true,
                    FailureReason =
                        "Radial depth rewrite found a partial omniDepthPositionOS transport contract.",
                };
            }
            try
            {
                source = Replace(source, @"float4\s+positionCS\s*:\s*SV_POSITION;",
                    "float4 positionCS : SV_POSITION;\n    float4 omniDepthPositionOS : TEXCOORD13;");
                source = Replace(source, @"return output;",
                    "output.omniDepthPositionOS = OmniRadialDepthPosition(" + position + ");\n    return output;");
                if (fragment == "DepthOnlyFragment")
                    source = Replace(source, @"half DepthOnlyFragment\(Varyings input\) : SV_TARGET",
                        "half DepthOnlyFragment(Varyings input, out float outputDepth : SV_Depth) : SV_TARGET");
                else
                    source = Replace(source, @"void " + fragment + @"\(\s*Varyings input",
                        "void " + fragment + "(\n    Varyings input, out float outputDepth : SV_Depth");
                int start = source.IndexOf(fragment + "(", StringComparison.Ordinal);
                int setup = source.IndexOf("UNITY_SETUP_INSTANCE_ID(input);", start, StringComparison.Ordinal);
                if (setup < 0) throw new InvalidOperationException("Missing fragment instance setup: " + fragment);
                setup += "UNITY_SETUP_INSTANCE_ID(input);".Length;
                source = source.Insert(setup,
                    "\n    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z);");
                if (fragment == "DepthOnlyFragment")
                    source = Replace(source, @"return input.positionCS.z;", "return outputDepth;");
                return new() { Text = "#include \"Assets/Omni/Runtime/Sharders/RadialInject.hlsl\"\n" + source };
            }
            catch (InvalidOperationException error)
            {
                return new() { Failed = true, FailureReason = error.Message };
            }
        }

        private static string Replace(string text, string pattern, string replacement)
        {
            if (Regex.Matches(text, pattern).Count != 1)
                throw new InvalidOperationException("Radial depth rewrite requires exactly one anchor: " + pattern);
            return Regex.Replace(text, pattern, _ => replacement);
        }
    }
}

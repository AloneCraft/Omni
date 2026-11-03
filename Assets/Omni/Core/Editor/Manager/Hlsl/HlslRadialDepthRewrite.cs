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
            else if (IsDepthNormalsPass(path))
            { fragment = "DepthNormalsFragment"; position = "input.positionOS.xyz"; }
            else return new() { Text = source };
            const string varyingDeclaration =
                "float4 omniDepthPositionOS : TEXCOORD13;";
            const string vertexAssignment =
                "output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(";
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
                    "output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(" + position + ");\n    return output;");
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
                return new() { Text = "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"\n" + source };
            }
            catch (InvalidOperationException error)
            {
                return new() { Failed = true, FailureReason = error.Message };
            }
        }

        /// <summary>
        /// Depth Priming（Forced）の深度prepassになるDepthNormals系Passです。Lit以外（BakedLit、SimpleLit、
        /// Unlit、共通DepthNormalsPass）も、色PassのSV_Depthと同じ深度を書かないとZTest Equalで色が落ちます。
        /// </summary>
        private static bool IsDepthNormalsPass(string path)
        {
            return path.EndsWith("/LitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/BakedLitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/SimpleLitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/UnlitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/Shaders/DepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase);
        }

        private static string Replace(string text, string pattern, string replacement)
        {
            if (Regex.Matches(text, pattern).Count != 1)
                throw new InvalidOperationException("Radial depth rewrite requires exactly one anchor: " + pattern);
            return Regex.Replace(text, pattern, _ => replacement);
        }
    }

    /// <summary>
    /// Radial の mapped clip-W で補間される Lit UV を、物理 clip-W の補間へ戻します。
    /// 深度・物理位置と同じ同次重みを使うため、Base/Normal と Lightmap の UV は
    /// View Scale によらず同じ物理面上の点を参照します。
    /// </summary>
    internal static class HlslRadialSurfaceUvRewrite
    {
        internal static HlslSidecarMaterializer.MaterializeResult Apply(string source, string path)
        {
            bool forward = path.EndsWith("/LitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase);
            bool depthOnly = path.EndsWith("/DepthOnlyPass.hlsl", StringComparison.OrdinalIgnoreCase);
            bool depthNormals = path.EndsWith("/LitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase);
            if (!forward && !depthOnly && !depthNormals)
                return new() { Text = source };

            const string vertexMarker = "output.uv *= output.omniDepthPositionOS.w;";
            const string fragmentMarker =
                "input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);";
            bool hasVertex = source.Contains(vertexMarker);
            bool hasFragment = source.Contains(fragmentMarker);
            bool staticVertex = source.Contains(
                "output.staticLightmapUV *= output.omniDepthPositionOS.w;");
            bool staticFragment = source.Contains(
                "input.staticLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f);");
            bool dynamicVertex = source.Contains(
                "output.dynamicLightmapUV *= output.omniDepthPositionOS.w;");
            bool dynamicFragment = source.Contains(
                "input.dynamicLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f);");
            bool hasLightmapContract = !forward ||
                staticVertex && staticFragment && dynamicVertex && dynamicFragment;
            bool hasAnyLightmapCorrection =
                staticVertex || staticFragment || dynamicVertex || dynamicFragment;
            if (hasVertex && hasFragment && hasLightmapContract)
                return new() { Text = source };
            if (hasVertex || hasFragment || hasAnyLightmapCorrection)
                return Failure("partial surface UV interpolation contract");

            string position = depthOnly ? "input.position.xyz" : "input.positionOS.xyz";
            string vertexAnchor =
                "output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(" + position + ");";
            const string fragmentAnchor =
                "outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z);";
            if (Count(source, vertexAnchor) != 1 || Count(source, fragmentAnchor) != 1)
                return Failure("missing or ambiguous Radial depth anchors");

            string uvGuard = forward ? null : depthOnly
                ? "_ALPHATEST_ON" : "REQUIRES_UV_INTERPOLATOR";
            string vertexUv = "\n    " + vertexMarker;
            string fragmentUv = "\n    " + fragmentMarker;
            if (uvGuard != null)
            {
                vertexUv = "\n#if defined(" + uvGuard + ")" + vertexUv + "\n#endif";
                fragmentUv = "\n#if defined(" + uvGuard + ")" + fragmentUv + "\n#endif";
            }
            if (forward)
            {
                vertexUv +=
                    "\n#if defined(LIGHTMAP_ON)" +
                    "\n    output.staticLightmapUV *= output.omniDepthPositionOS.w;" +
                    "\n#endif" +
                    "\n#if defined(DYNAMICLIGHTMAP_ON)" +
                    "\n    output.dynamicLightmapUV *= output.omniDepthPositionOS.w;" +
                    "\n#endif";
                fragmentUv +=
                    "\n#if defined(LIGHTMAP_ON)" +
                    "\n    input.staticLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f);" +
                    "\n#endif" +
                    "\n#if defined(DYNAMICLIGHTMAP_ON)" +
                    "\n    input.dynamicLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f);" +
                    "\n#endif";
            }

            return new()
            {
                Text = source.Replace(vertexAnchor, vertexAnchor + vertexUv)
                    .Replace(fragmentAnchor, fragmentAnchor + fragmentUv),
            };
        }

        private static int Count(string source, string value)
        {
            return source.Split(new[] { value }, StringSplitOptions.None).Length - 1;
        }

        private static HlslSidecarMaterializer.MaterializeResult Failure(string reason)
        {
            return new()
            {
                Failed = true,
                FailureReason = "Radial surface UV rewrite found " + reason + ".",
            };
        }
    }
}

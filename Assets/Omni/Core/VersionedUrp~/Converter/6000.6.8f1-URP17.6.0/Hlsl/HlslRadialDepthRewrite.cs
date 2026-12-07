using System;
using System.Text.RegularExpressions;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>URPの色・深度・法線パスへ同じピクセル深度契約を生成します。</summary>
    internal static class HlslRadialDepthRewrite
    {
        internal const string FragmentDepthAssignment =
            "outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true);";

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
            const string rasterAssignment =
                "output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);";

            bool hasVaryingDeclaration = source.Contains(varyingDeclaration);
            bool hasVertexAssignment = source.Contains(vertexAssignment);
            bool hasFragmentResolve = source.Contains(fragmentResolve);
            bool hasRasterAssignment = source.Contains(rasterAssignment);
            if (hasVaryingDeclaration && hasVertexAssignment && hasRasterAssignment &&
                source.Contains(FragmentDepthAssignment))
                return new() { Text = source };

            // A lighting rewrite may legitimately reference omniDepthPositionOS before this
            // pass adds the transport contract.  A bare identifier is therefore not an
            // idempotence marker.  Conversely, a partially injected transport contract must
            // fail closed instead of duplicating fields or silently emitting invalid HLSL.
            if (hasVaryingDeclaration || hasVertexAssignment || hasFragmentResolve || hasRasterAssignment)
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
                    "output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(" + position + ");\n    " +
                    rasterAssignment + "\n    return output;");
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
                source = source.Insert(setup, "\n    " + FragmentDepthAssignment);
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
            const string fragmentAnchor = HlslRadialDepthRewrite.FragmentDepthAssignment;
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

namespace Omni.Editor.Manager.Hlsl
{
using System;
using System.Collections.Generic;
using System.Linq;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.ShaderLab;
internal static class HlslInlineDepthRewrite
{
    private sealed class Insert { internal int Position; internal string Text; }
    internal sealed class DepthDiagnostic
    {
        internal int SubShaderIndex;
        internal int PassIndex;
        internal string PassLabel;
        internal string LightMode;
    }

    // Recognize our own previous output only if removing all four exact insertions
    // and running the guarded rewrite again reproduces the entire shader byte for byte.
    private static bool IsCanonicalPreviousRewrite(string source)
    {
        string[] patterns = {
            @"\nfloat4 omniCustomDepthOS : TEXCOORD[0-7];\n",
            @"[A-Za-z_][A-Za-z_0-9]*\.omniCustomDepthOS = OmniRadialInvariantDepthPosition\([A-Za-z_][A-Za-z_0-9]*\.[A-Za-z_][A-Za-z_0-9]*\.xyz\);\n",
            // The type and name are inserted only when the fragment had no parameter.
            @"(?:[A-Za-z_][A-Za-z_0-9]* omniDepthInput)?, out float omniDepthOutput : SV_Depth",
            @"\nomniDepthOutput = OmniRadialResolveFragmentDepth\(([A-Za-z_][A-Za-z_0-9]*)\.omniCustomDepthOS, \1\.[A-Za-z_][A-Za-z_0-9]*\.z\);\n"
        };
        string restored = source;
        int count = -1;
        foreach (string pattern in patterns)
        {
            var regex = new System.Text.RegularExpressions.Regex(pattern);
            int found = regex.Matches(restored).Count;
            if (found == 0 || (count >= 0 && found != count)) return false;
            count = found;
            restored = regex.Replace(restored, "");
        }
        return Apply(restored) == source;
    }

    // Report only passes containing inline functions. Include-only passes are handled
    // by their own conversion route and must not be claimed as verified here.
    internal static List<DepthDiagnostic> FindUnverified(string before, string after)
    {
        var found = new List<DepthDiagnostic>();
        if (!ShaderLabParser.TryParse(before, out ShaderLabDocument first, out _, out _) ||
            !ShaderLabParser.TryParse(after, out ShaderLabDocument second, out _, out _))
            throw new InvalidOperationException("Cannot inspect inline Radial depth diagnostics.");
        bool priorCanonical = IsCanonicalPreviousRewrite(before);
        foreach (SubShaderNode sub in first.Shader.SubShaders)
        {
            if (sub.Index < 0 || sub.Index >= second.Shader.SubShaders.Count)
                throw new InvalidOperationException("SubShader changed during inline depth rewrite.");
            SubShaderNode rewrittenSub = second.Shader.SubShaders[sub.Index];
            foreach (PassNode pass in sub.Passes)
            {
                if (pass.Index < 0 || pass.Index >= rewrittenSub.Passes.Count)
                    throw new InvalidOperationException("Pass changed during inline depth rewrite.");
                if (pass.Programs.Count != 1 ||
                    pass.Programs[0].IsCgFamily ||
                    string.Equals(pass.LightMode, "ShadowCaster", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pass.LightMode, "Meta", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pass.LightMode, "Picking", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pass.LightMode, "SceneSelectionPass", StringComparison.OrdinalIgnoreCase)) continue;
                ProgramNode program = pass.Programs[0];
                if (!program.Body.Of(before).Contains("RadialVertexInject.hlsl")) continue;
                HlslDocument hlsl = HlslIslandParser.Parse(before, program.Body.Start, program.Body.End);
                if (!hlsl.Malformed && !hlsl.Items.OfType<FunctionDecl>().Any()) continue;
                PassNode rewrittenPass = rewrittenSub.Passes[pass.Index];
                if (rewrittenPass.Programs.Count != 1)
                    throw new InvalidOperationException("Program changed during inline depth rewrite.");
                string body = rewrittenPass.Programs[0].Body.Of(after);
                if ((body != program.Body.Of(before) || priorCanonical) && body.Contains("omniCustomDepthOS") &&
                    body.Contains("OmniRadialResolveFragmentDepth")) continue;
                found.Add(new DepthDiagnostic { SubShaderIndex = sub.Index, PassIndex = pass.Index,
                    PassLabel = pass.Label, LightMode = pass.LightMode });
            }
        }
        return found;
    }

    // Bare struct macros that URP passes commonly use. Their expansions use SV_InstanceID,
    // SV_RenderTargetArrayIndex or BLENDINDICES0, never a TEXCOORD slot this rewrite may take.
    private static readonly string[] KnownStructMacros = { "UNITY_VERTEX_INPUT_INSTANCE_ID", "UNITY_VERTEX_OUTPUT_STEREO" };
    // Macros whose only allowed use is the exact call shape checked in HasOnlyKnownUses.
    private static readonly string[] KnownCallMacros = {
        "UNITY_SETUP_INSTANCE_ID", "UNITY_TRANSFER_INSTANCE_ID", "UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO",
        "UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX", "TransformObjectToHClip", "GetVertexPositionInputs",
        "VertexPositionInputs", "TransformObjectToWorld"
    };

    private static bool HasUnknownOpaqueTokens(string source, StructDecl structure)
    {
        return structure.Members.OfType<OpaqueSpanNode>().Any(node =>
            HlslLexer.Tokenize(source, node.FullSpan.Start, node.FullSpan.End)
                .Any(token => token.Kind != HlslTokenKind.EndOfFile &&
                    (token.Kind != HlslTokenKind.Identifier || !KnownStructMacros.Contains(token.Span.Of(source)))));
    }

    // A fragment parameter must be exactly "Type name": no in/out/inout and no semantic.
    private static bool IsPlainParameter(ParamDecl parameter)
    {
        return parameter.FullSpan.Start == parameter.TypeSpan.Start && parameter.FullSpan.End == parameter.NameSpan.End;
    }

    private static bool Is(List<HlslToken> tokens, int index, HlslTokenKind kind)
    {
        return index >= 0 && index < tokens.Count && tokens[index].Kind == kind;
    }

    private static string IdentifierAt(string source, List<HlslToken> tokens, int index)
    {
        if (!Is(tokens, index, HlslTokenKind.Identifier)) return null;
        return tokens[index].Span.Of(source);
    }

    // True when tokens[index] is argument argIndex of "macro(a, b, ...)" with argCount single-identifier arguments.
    private static bool IsMacroArgument(string source, List<HlslToken> tokens, int index, string macro, int argIndex, int argCount)
    {
        int start = index - 2 - 2 * argIndex;
        if (IdentifierAt(source, tokens, start) != macro || !Is(tokens, start + 1, HlslTokenKind.ParenOpen)) return false;
        for (int a = 0; a < argCount; a++)
        {
            HlslTokenKind separator = HlslTokenKind.Comma;
            if (a == argCount - 1) separator = HlslTokenKind.ParenClose;
            if (!Is(tokens, start + 2 + 2 * a, HlslTokenKind.Identifier) || !Is(tokens, start + 3 + 2 * a, separator)) return false;
        }
        return true;
    }

    // The vertex input and output variables may be touched only through ".member" or the known
    // instancing/stereo macros. Handing a whole variable to any other function or macro could
    // rewrite the object position or the clip position behind this analysis, so it fails closed.
    private static bool HasOnlyKnownUses(string source, List<HlslToken> vt, string inputName, string outputType, string local)
    {
        for (int i = 0; i < vt.Count; i++)
        {
            string name = IdentifierAt(source, vt, i);
            if (name == null || (name != inputName && name != local)) continue;
            if (Is(vt, i + 1, HlslTokenKind.Dot) && Is(vt, i + 2, HlslTokenKind.Identifier)) continue;
            if (name == inputName)
            {
                if (IsMacroArgument(source, vt, i, "UNITY_SETUP_INSTANCE_ID", 0, 1)) continue;
                if (IsMacroArgument(source, vt, i, "UNITY_TRANSFER_INSTANCE_ID", 0, 2) && IdentifierAt(source, vt, i + 2) == local) continue;
                return false;
            }
            if (IdentifierAt(source, vt, i - 1) == outputType) continue;
            if (IdentifierAt(source, vt, i - 1) == "return" && Is(vt, i + 1, HlslTokenKind.Semicolon)) continue;
            if (IsMacroArgument(source, vt, i, "UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO", 0, 1)) continue;
            if (IsMacroArgument(source, vt, i, "UNITY_TRANSFER_INSTANCE_ID", 1, 2) && IdentifierAt(source, vt, i - 2) == inputName) continue;
            return false;
        }
        return true;
    }

    // True when the identifier at index is P in "TransformObjectToWorld(input.P.xyz)", a read that cannot write P.
    private static bool IsWorldPositionRead(string source, List<HlslToken> vt, int index, string inputName)
    {
        return IdentifierAt(source, vt, index - 4) == "TransformObjectToWorld" && Is(vt, index - 3, HlslTokenKind.ParenOpen) &&
            IdentifierAt(source, vt, index - 2) == inputName && Is(vt, index - 1, HlslTokenKind.Dot) &&
            Is(vt, index + 1, HlslTokenKind.Dot) && IdentifierAt(source, vt, index + 2) == "xyz" && Is(vt, index + 3, HlslTokenKind.ParenClose);
    }

    // "VertexPositionInputs name = GetVertexPositionInputs(input.P.xyz);" declared once. The clip may come from
    // name.positionCS only when that is its single use and name is otherwise read through ".member" alone.
    private static bool IsVertexInputsLocal(string source, List<HlslToken> vt, string name, string objectPosition)
    {
        int declarations = 0, clipReads = 0;
        for (int i = 0; i < vt.Count; i++)
        {
            if (IdentifierAt(source, vt, i) != name) continue;
            if (IdentifierAt(source, vt, i - 1) == "VertexPositionInputs" && Is(vt, i + 1, HlslTokenKind.Equals))
            {
                var initializer = new System.Text.StringBuilder();
                int j = i + 2;
                for (; j < vt.Count && !Is(vt, j, HlslTokenKind.Semicolon) && !Is(vt, j, HlslTokenKind.EndOfFile); j++)
                    initializer.Append(vt[j].Span.Of(source));
                if (!Is(vt, j, HlslTokenKind.Semicolon) || initializer.ToString() != "GetVertexPositionInputs(" + objectPosition + ")") return false;
                declarations++;
                continue;
            }
            if (!Is(vt, i + 1, HlslTokenKind.Dot) || !Is(vt, i + 2, HlslTokenKind.Identifier)) return false;
            if (IdentifierAt(source, vt, i + 2) == "positionCS") clipReads++;
        }
        return declarations == 1 && clipReads == 1;
    }

    private static IEnumerable<string> DefinedNames(string source, List<HlslToken> tokens)
    {
        foreach (HlslToken token in tokens)
        {
            if (token.Kind != HlslTokenKind.Directive ||
                (token.DirectiveKind != HlslDirectiveKind.Define && token.DirectiveKind != HlslDirectiveKind.Undef)) continue;
            string text = token.ConditionSpan.Of(source).TrimStart();
            int end = 0;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) end++;
            if (end > 0) yield return text.Substring(0, end);
        }
    }

    internal static string Apply(string source) => Apply(source, false, out _);

    internal static string Apply(string source, out string facePlaneShader) => Apply(source, true, out facePlaneShader);

    private static bool IsAuxiliaryPass(PassNode pass) =>
        string.Equals(pass.LightMode, "ShadowCaster", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(pass.LightMode, "Meta", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(pass.LightMode, "Picking", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(pass.LightMode, "SceneSelectionPass", StringComparison.OrdinalIgnoreCase);

    private static string Apply(string source, bool addFacePlane, out string facePlaneShader)
    {
        facePlaneShader = source;
        if (!ShaderLabParser.TryParse(source, out ShaderLabDocument shader, out _, out _)) return source;
        if (shader.Shader.IncludeBlocks.Count != 0) return source;
        var edits = new List<Insert>();
        var facePlaneSubShaders = new List<Insert>();
        foreach (SubShaderNode sub in shader.Shader.SubShaders)
        {
            if (sub.IncludeBlocks.Count != 0) continue;
            foreach (PassNode pass in sub.Passes)
            {
                if (pass.Programs.Count != 1 || pass.IncludeBlocks.Count != 0 || IsAuxiliaryPass(pass)) continue;
                ProgramNode program = pass.Programs[0];
                if (program.IsCgFamily) continue;
                string body = program.Body.Of(source);
                if (!body.Contains("RadialVertexInject.hlsl") || body.Contains("SV_Depth") ||
                    body.Contains("omniCustomDepthOS") || body.Contains("#pragma geometry") ||
                    body.Contains("#pragma hull") || body.Contains("#pragma domain")) continue;
                List<HlslToken> tokens = HlslLexer.Tokenize(source, program.Body.Start, program.Body.End);
                string vertex = null, fragment = null;
                bool uncertain = false;
                foreach (HlslToken token in tokens.Where(t => t.Kind == HlslTokenKind.Directive))
                {
                    if (token.DirectiveKind == HlslDirectiveKind.If || token.DirectiveKind == HlslDirectiveKind.Ifdef ||
                        token.DirectiveKind == HlslDirectiveKind.Ifndef) uncertain = true;
                    if (token.DirectiveKind != HlslDirectiveKind.Pragma) continue;
                    string[] parts = token.ConditionSpan.Of(source).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 2) continue;
                    if (parts[0] == "vertex") { if (vertex != null) uncertain = true; vertex = parts[1]; }
                    if (parts[0] == "fragment") { if (fragment != null) uncertain = true; fragment = parts[1]; }
                }
                if (uncertain || vertex == null || fragment == null) continue;
                HlslDocument hlsl = HlslIslandParser.Parse(source, program.Body.Start, program.Body.End);
                if (hlsl.Malformed) continue;
                FunctionDecl[] vf = hlsl.Items.OfType<FunctionDecl>().Where(f => f.NameSpan.Of(source) == vertex).ToArray();
                FunctionDecl[] ff = hlsl.Items.OfType<FunctionDecl>().Where(f => f.NameSpan.Of(source) == fragment).ToArray();
                if (vf.Length != 1 || ff.Length != 1 || !vf[0].ParameterListUnderstood || vf[0].Params.Count != 1 ||
                    !ff[0].ParameterListUnderstood || ff[0].Params.Count > 1 ||
                    !ff[0].ReturnSemanticSpan.Of(source).StartsWith("SV_Target", StringComparison.OrdinalIgnoreCase)) continue;
                FunctionDecl v = vf[0], f = ff[0];
                string inputType = v.Params[0].TypeSpan.Of(source), inputName = v.Params[0].NameSpan.Of(source);
                string outputType = v.ReturnTypeSpan.Of(source);
                // Frag(Varyings input) keeps its own parameter; it must be the vertex output type.
                if (f.Params.Count == 1 && (f.Params[0].TypeSpan.Of(source) != outputType || !IsPlainParameter(f.Params[0]))) continue;
                StructDecl[] input = hlsl.Items.OfType<StructDecl>().Where(s => s.NameSpan.Of(source) == inputType).ToArray();
                StructDecl[] output = hlsl.Items.OfType<StructDecl>().Where(s => s.NameSpan.Of(source) == outputType).ToArray();
                if (input.Length != 1 || output.Length != 1) continue;
                if (HasUnknownOpaqueTokens(source, input[0]) || HasUnknownOpaqueTokens(source, output[0]) ||
                    input[0].Members.OfType<DirectiveSyntaxNode>().Any() || output[0].Members.OfType<DirectiveSyntaxNode>().Any() ||
                    input[0].Members.OfType<StructMember>().Any(m => m.IsMacroMember) || output[0].Members.OfType<StructMember>().Any(m => m.IsMacroMember)) continue;
                StructMember[] positions = input[0].Members.OfType<StructMember>().Where(m => m.HasSemantic &&
                    m.SemanticSpan.Of(source).Equals("POSITION", StringComparison.OrdinalIgnoreCase)).ToArray();
                StructMember[] clips = output[0].Members.OfType<StructMember>().Where(m => m.HasSemantic &&
                    m.SemanticSpan.Of(source).Equals("SV_POSITION", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (positions.Length != 1 || clips.Length != 1 || positions[0].TypeSpan.Of(source) != "float4" ||
                    clips[0].TypeSpan.Of(source) != "float4") continue;
                string position = positions[0].NameSpan.Of(source), clip = clips[0].NameSpan.Of(source);
                string[] used = output[0].Members.OfType<StructMember>().Where(m => m.HasSemantic)
                    .Select(m => m.SemanticSpan.Of(source)).ToArray();
                int slot = Enumerable.Range(0, 8).Where(n => !used.Contains("TEXCOORD" + n, StringComparer.OrdinalIgnoreCase)).DefaultIfEmpty(-1).First();
                if (slot < 0) continue;
                List<HlslToken> vt = HlslLexer.Tokenize(source, v.OpenBrace.End, v.CloseBrace.Start);
                // Besides TransformObjectToWorld reads, the object position appears exactly once: in the clip
                // computation checked below. Any other use could rewrite it before the depth copy.
                if (Enumerable.Range(0, vt.Count).Count(i => IdentifierAt(source, vt, i) == position &&
                    !IsWorldPositionRead(source, vt, i, inputName)) != 1) continue;
                HlslToken[] returns = vt.Where(t => t.Kind == HlslTokenKind.Identifier && t.Span.Of(source) == "return").ToArray();
                if (returns.Length != 1) continue;
                int ri = vt.FindIndex(t => t.Span.Start == returns[0].Span.Start);
                if (ri < 0 || ri + 3 >= vt.Count || vt[ri + 1].Kind != HlslTokenKind.Identifier || vt[ri + 2].Kind != HlslTokenKind.Semicolon ||
                    vt[ri + 3].Kind != HlslTokenKind.EndOfFile) continue;
                string local = vt[ri + 1].Span.Of(source);
                if (local == inputName || !HasOnlyKnownUses(source, vt, inputName, outputType, local)) continue;
                // The clip position is written exactly once and never touched again (no ".z *= ..." afterwards).
                int clipUses = Enumerable.Range(0, vt.Count).Count(i => IdentifierAt(source, vt, i) == local &&
                    Is(vt, i + 1, HlslTokenKind.Dot) && IdentifierAt(source, vt, i + 2) == clip);
                if (clipUses != 1) continue;
                AssignStmt[] clipWrites = v.Statements.OfType<AssignStmt>().Where(a =>
                    a.Lhs.Parts.Count == 2 && a.Lhs.Parts[0].Of(source) == local && a.Lhs.Parts[1].Of(source) == clip).ToArray();
                if (clipWrites.Length != 1) continue;
                string rhs = string.Concat(HlslLexer.Tokenize(source, clipWrites[0].RhsSpan.Start, clipWrites[0].RhsSpan.End)
                    .Where(t => t.Kind != HlslTokenKind.EndOfFile).Select(t => t.Span.Of(source)));
                string objectPosition = inputName + "." + position + ".xyz";
                // TransformObjectToHClip and GetVertexPositionInputs (directly or through one VertexPositionInputs
                // local) are rewritten by RadialVertexHooks.hlsl to the Radial clip of the same object position,
                // which OmniRadialInvariantDepthPosition below receives unchanged.
                bool viaInputsLocal = rhs.EndsWith(".positionCS", StringComparison.Ordinal) &&
                    IsVertexInputsLocal(source, vt, rhs.Substring(0, rhs.Length - ".positionCS".Length), objectPosition);
                if (rhs != "TransformObjectToHClip(" + objectPosition + ")" &&
                    rhs != "GetVertexPositionInputs(" + objectPosition + ").positionCS" && !viaInputsLocal) continue;
                List<HlslToken> signature = HlslLexer.Tokenize(source, f.NameSpan.End, f.OpenBrace.Start);
                var guarded = new HashSet<string>(KnownStructMacros.Concat(KnownCallMacros));
                guarded.UnionWith(vt.Concat(signature).Where(t => t.Kind == HlslTokenKind.Identifier).Select(t => t.Span.Of(source)));
                if (DefinedNames(source, tokens).Any(guarded.Contains)) continue;
                string fragmentInput;
                int fragmentInsert;
                string fragmentParameter;
                if (f.Params.Count == 0)
                {
                    if (signature.Count < 3 || signature[0].Kind != HlslTokenKind.ParenOpen || signature[1].Kind != HlslTokenKind.ParenClose) continue;
                    fragmentInput = "omniDepthInput";
                    fragmentInsert = signature[0].Span.End;
                    fragmentParameter = outputType + " omniDepthInput, out float omniDepthOutput : SV_Depth";
                }
                else
                {
                    fragmentInput = f.Params[0].NameSpan.Of(source);
                    fragmentInsert = f.Params[0].FullSpan.End;
                    fragmentParameter = ", out float omniDepthOutput : SV_Depth";
                }
                int passEditStart = edits.Count;
                edits.Add(new Insert { Position = output[0].CloseBrace.Start, Text = "\nfloat4 omniCustomDepthOS : TEXCOORD" + slot + ";\n" });
                edits.Add(new Insert { Position = returns[0].Span.Start, Text = local + ".omniCustomDepthOS = OmniRadialInvariantDepthPosition(" + objectPosition + ");\n" });
                edits.Add(new Insert { Position = fragmentInsert, Text = fragmentParameter });
                edits.Add(new Insert { Position = f.OpenBrace.End, Text = "\nomniDepthOutput = OmniRadialResolveFragmentDepth(" + fragmentInput + ".omniCustomDepthOS, " + fragmentInput + "." + clip + ".z);\n" });
                // 同じ可視面を後から描く深度テストでは、Lit と同じ交点から深度を求めます。
                // 可視パスが一つの SubShader に限り、全可視パスで深度方式が揃うことを保証します。
                if (!addFacePlane || sub.Programs.Count != 0 || sub.Leaves.Count != 0 ||
                    sub.Tags?.Find(HlslRadialFacePlaneRewrite.FacePlaneTagName) != null ||
                    sub.Passes.Count(candidate => !IsAuxiliaryPass(candidate)) != 1) continue;
                int[] faceSlots = Enumerable.Range(0, 8)
                    .Where(n => n != slot && !used.Contains("TEXCOORD" + n, StringComparer.OrdinalIgnoreCase))
                    .Take(2).ToArray();
                if (faceSlots.Length != 2) continue;

                var faceEdits = edits.Skip(passEditStart).Take(3)
                    .Select(edit => new Insert { Position = edit.Position, Text = edit.Text }).ToList();
                faceEdits[0].Text += "nointerpolation float4 omniFacePosition : TEXCOORD" + faceSlots[0] + ";\n" +
                                     "nointerpolation float4 omniFaceRelative : TEXCOORD" + faceSlots[1] + ";\n";
                faceEdits[1].Text += "OmniFacePlaneVertex omniFace = OmniFacePlaneVertexValues(" + objectPosition + ");\n" +
                                     local + ".omniFacePosition = omniFace.positionOS;\n" +
                                     local + ".omniFaceRelative = omniFace.relative;\n" +
                                     local + "." + clip + " = OmniFacePlaneRasterClip(OmniRadialLogicalNearRasterClip(" +
                                     local + "." + clip + "));\n";
                string pixelClip = fragmentInput + "." + clip;
                string facePosition = fragmentInput + ".omniFacePosition";
                string faceRelative = fragmentInput + ".omniFaceRelative";
                faceEdits.Add(new Insert {
                    Position = f.OpenBrace.End,
                    Text = "\nomniDepthOutput = OmniRadialResolveFragmentDepth(" + fragmentInput +
                           ".omniCustomDepthOS, " + pixelClip + ".z, 1.0f, true);\n" +
                           "if (OmniFacePlaneActive())\n{\n" +
                           "    OmniFacePlaneHit hit = OmniFacePlaneReadHit(\n" +
                           "        GetAttributeAtVertex(" + facePosition + ", 0), GetAttributeAtVertex(" + facePosition + ", 1), GetAttributeAtVertex(" + facePosition + ", 2),\n" +
                           "        GetAttributeAtVertex(" + faceRelative + ", 0), GetAttributeAtVertex(" + faceRelative + ", 1), GetAttributeAtVertex(" + faceRelative + ", 2),\n" +
                           "        " + pixelClip + ");\n" +
                           "    if (!hit.valid) clip(-1.0f);\n" +
                           "    omniDepthOutput = OmniFacePlaneDepth(hit);\n}\n"
                });
                int includeEnd = source.IndexOf('\n', source.IndexOf("RadialVertexInject.hlsl", program.Body.Start,
                    program.Body.Length, StringComparison.Ordinal));
                if (includeEnd < 0 || includeEnd >= program.Body.End) continue;
                faceEdits.Add(new Insert {
                    Position = includeEnd,
                    Text = "\n" + HlslRadialFacePlaneRewrite.ProgramPragmas + HlslRadialFacePlaneRewrite.IncludeLine
                });
                string tag = "\n\"" + HlslRadialFacePlaneRewrite.FacePlaneTagName + "\" = \"" +
                             HlslRadialFacePlaneRewrite.FacePlaneTagValue + "\"\n";
                faceEdits.Add(new Insert {
                    Position = (sub.Tags?.OpenBrace ?? sub.OpenBrace) + 1,
                    Text = sub.Tags != null ? tag : "\nTags {" + tag + "}\n"
                });
                int subStart = source.LastIndexOf("SubShader", sub.OpenBrace, StringComparison.Ordinal);
                if (subStart < 0) continue;
                string face = source.Substring(subStart, sub.CloseBrace + 1 - subStart);
                foreach (Insert edit in faceEdits.OrderByDescending(e => e.Position))
                    face = face.Insert(edit.Position - subStart, edit.Text);
                facePlaneSubShaders.Add(new Insert {
                    Position = subStart,
                    Text = HlslRadialFacePlaneRewrite.WithFacePlanePicking(face) + "\n\n"
                });
            }
        }
        facePlaneShader = source;
        foreach (Insert edit in edits.Concat(facePlaneSubShaders).OrderByDescending(e => e.Position))
            facePlaneShader = facePlaneShader.Insert(edit.Position, edit.Text);
        foreach (Insert edit in edits.OrderByDescending(e => e.Position)) source = source.Insert(edit.Position, edit.Text);
        return source;
    }
}

}

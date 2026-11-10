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
            @"[A-Za-z_][A-Za-z_0-9]* omniDepthInput, out float omniDepthOutput : SV_Depth",
            @"\nomniDepthOutput = OmniRadialResolveFragmentDepth\(omniDepthInput\.omniCustomDepthOS, omniDepthInput\.[A-Za-z_][A-Za-z_0-9]*\.z\);\n"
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

    private static bool HasOpaqueTokens(string source, StructDecl structure)
    {
        return structure.Members.OfType<OpaqueSpanNode>().Any(node =>
            HlslLexer.Tokenize(source, node.FullSpan.Start, node.FullSpan.End)
                .Any(token => token.Kind != HlslTokenKind.EndOfFile));
    }
    internal static string Apply(string source)
    {
        if (!ShaderLabParser.TryParse(source, out ShaderLabDocument shader, out _, out _)) return source;
        if (shader.Shader.IncludeBlocks.Count != 0) return source;
        var edits = new List<Insert>();
        foreach (SubShaderNode sub in shader.Shader.SubShaders)
        {
            if (sub.IncludeBlocks.Count != 0) continue;
            foreach (PassNode pass in sub.Passes)
            {
                if (pass.Programs.Count != 1 || pass.IncludeBlocks.Count != 0 ||
                    string.Equals(pass.LightMode, "ShadowCaster", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pass.LightMode, "Meta", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pass.LightMode, "Picking", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pass.LightMode, "SceneSelectionPass", StringComparison.OrdinalIgnoreCase)) continue;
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
                    !ff[0].ParameterListUnderstood || ff[0].Params.Count != 0 ||
                    !ff[0].ReturnSemanticSpan.Of(source).StartsWith("SV_Target", StringComparison.OrdinalIgnoreCase)) continue;
                FunctionDecl v = vf[0], f = ff[0];
                string inputType = v.Params[0].TypeSpan.Of(source), inputName = v.Params[0].NameSpan.Of(source);
                string outputType = v.ReturnTypeSpan.Of(source);
                StructDecl[] input = hlsl.Items.OfType<StructDecl>().Where(s => s.NameSpan.Of(source) == inputType).ToArray();
                StructDecl[] output = hlsl.Items.OfType<StructDecl>().Where(s => s.NameSpan.Of(source) == outputType).ToArray();
                if (input.Length != 1 || output.Length != 1) continue;
                if (HasOpaqueTokens(source, input[0]) || HasOpaqueTokens(source, output[0]) ||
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
                if (vt.Count(t => t.Kind == HlslTokenKind.Identifier && t.Span.Of(source) == inputName) != 1 ||
                    vt.Count(t => t.Kind == HlslTokenKind.Identifier && t.Span.Of(source) == position) != 1) continue;
                HlslToken[] returns = vt.Where(t => t.Kind == HlslTokenKind.Identifier && t.Span.Of(source) == "return").ToArray();
                if (returns.Length != 1) continue;
                int ri = vt.FindIndex(t => t.Span.Start == returns[0].Span.Start);
                if (ri < 0 || ri + 3 >= vt.Count || vt[ri + 1].Kind != HlslTokenKind.Identifier || vt[ri + 2].Kind != HlslTokenKind.Semicolon ||
                    vt[ri + 3].Kind != HlslTokenKind.EndOfFile) continue;
                string local = vt[ri + 1].Span.Of(source);
                AssignStmt[] clipWrites = v.Statements.OfType<AssignStmt>().Where(a =>
                    a.Lhs.Parts.Count == 2 && a.Lhs.Parts[0].Of(source) == local && a.Lhs.Parts[1].Of(source) == clip).ToArray();
                if (clipWrites.Length != 1 || !HlslIslandParser.TryParseCallExpr(source, clipWrites[0].RhsSpan, out CallExpr call) ||
                    call.Callee.Parts.Count != 1 || call.Callee.Parts[0].Of(source) != "TransformObjectToHClip" || call.Args.Count != 1 ||
                    string.Concat(call.Args[0].Of(source).Where(c => !char.IsWhiteSpace(c))) != inputName + "." + position + ".xyz") continue;
                List<HlslToken> signature = HlslLexer.Tokenize(source, f.NameSpan.End, f.OpenBrace.Start);
                if (signature.Count < 3 || signature[0].Kind != HlslTokenKind.ParenOpen || signature[1].Kind != HlslTokenKind.ParenClose) continue;
                edits.Add(new Insert { Position = output[0].CloseBrace.Start, Text = "\nfloat4 omniCustomDepthOS : TEXCOORD" + slot + ";\n" });
                edits.Add(new Insert { Position = returns[0].Span.Start, Text = local + ".omniCustomDepthOS = OmniRadialInvariantDepthPosition(" + inputName + "." + position + ".xyz);\n" });
                edits.Add(new Insert { Position = signature[0].Span.End, Text = outputType + " omniDepthInput, out float omniDepthOutput : SV_Depth" });
                edits.Add(new Insert { Position = f.OpenBrace.End, Text = "\nomniDepthOutput = OmniRadialResolveFragmentDepth(omniDepthInput.omniCustomDepthOS, omniDepthInput." + clip + ".z);\n" });
            }
        }
        foreach (Insert edit in edits.OrderByDescending(e => e.Position)) source = source.Insert(edit.Position, edit.Text);
        return source;
    }
}

}

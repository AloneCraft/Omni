using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Editor.Manager.ShaderLab;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// Radial の奥行き・照明の位置・模様を、補間した位置ではなく「面と視線の交点」から作る写し(交点方式)を作ります。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-1500-radial-face-plane-depth.md(段階 2)。
    /// <para>
    /// 奥行き対数補間は頂点の位置を GPU に三角形の中で補間させ、画素で位置を戻して奥行き(SV_Depth)を書きます。式は正しいが、
    /// 三角形が長い(例: 500 km のケーブルの途中、横 12 m から見る)と補間の桁が足りず、奥行きが崩れて手前の物の上に描かれます。
    /// 交点方式は、頂点の値を補間なし(nointerpolation)で渡し、画素シェーダーが 3 頂点の値を読んで(GetAttributeAtVertex)交点を求めます
    /// (<c>RadialFacePlane.hlsl</c>)。DXC と Shader Model 6.1 の barycentrics が要ります。
    /// </para>
    /// <para>
    /// 目印は、深度の書き換え(<see cref="HlslRadialDepthRewrite"/>)が自分で入れた行です(<c>omniDepthPositionOS</c> の宣言・代入、
    /// <c>OmniRadialLogicalNearRasterClip</c>、<c>OmniRadialResolveFragmentDepth</c>)。元の URP の書き方には頼りません。
    /// 目印が見つからない写しは失敗にします(黙って奥行き対数補間に戻さない)。
    /// </para>
    /// <para>
    /// 写しは別のパス(<see cref="DestinationPathFor"/>)へ置き、<see cref="AddFacePlaneSubShaders"/> が Radial 用シェーダーの
    /// SubShader を複製して、先頭の SubShader だけがこの写しを読むようにします。3 頂点の値を読めない環境(WebGPU、古い GPU)では
    /// Unity が先頭の SubShader を使えないので、2 つ目(奥行き対数補間)が選ばれます。
    /// </para>
    /// </summary>
    internal static class HlslRadialFacePlaneRewrite
    {
        /// <summary>交点方式の写しを作る元(第 1 弾: 上の階層の 10 個)。</summary>
        internal static readonly string[] TargetPassFiles =
        {
            "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/BakedLitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitDepthNormalsPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/BakedLitDepthNormalsPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/UnlitDepthNormalsPass.hlsl",
        };

        /// <summary>写しを置く場所(<c>Assets/Radial/Hlsl/FacePlane/</c> の下に元のパスを写す)。</summary>
        internal const string FacePlaneRoot = Omni.Converter.OmniGeneratedAssetPaths.UserHlslRoot + "/FacePlane";

        /// <summary>交点方式の SubShader に付けるタグ(名前と値)。</summary>
        internal const string FacePlaneTagName = "OmniRadialDepth";
        internal const string FacePlaneTagValue = "FacePlane";

        private static readonly Regex s_SubShaderTags = new Regex(@"\bTags\s*\{");

        /// <summary>交点方式の SubShader のプログラムに足す指定(DXC と barycentrics)。</summary>
        /// <remarks>
        /// WebGPU などで交点方式の SubShader を選ばせないのは、この指定ではなく、ビルドの時に取り除く <c>OmniFacePlaneShaderStripper</c> が行う。
        /// <c>require barycentrics</c>・<c>require geometry</c>・<c>only_renderers</c>・<c>exclude_renderers</c> のどれでも、WebGPU で
        /// 交点方式の SubShader が選ばれ、画面が真っ黒になった(2026-11-14、D07 の WebGPU 版で確認)。
        /// </remarks>
        internal const string ProgramPragmas = "#pragma use_dxc\n            #pragma require barycentrics\n            ";

        /// <summary>補間なしで 3 頂点の値を渡し、交点の重心座標で作り直す値(宣言があるものだけ)。</summary>
        private static readonly string[] s_Members = { "uv", "normalWS", "tangentWS" };

        // 交点方式の SubShader では、選択と表示に同じ深度を使います。
        internal static string WithFacePlanePicking(string subShader) =>
            Regex.Replace(subShader, @"#include\s+""[^""]*RadialPickingPass\.hlsl""",
                match => "#define OMNI_FACE_PLANE_PICKING 1\n            " + ProgramPragmas + match.Value);

        internal static bool IsTarget(string logicalPath)
        {
            string normalized = (logicalPath ?? string.Empty).Replace('\\', '/');
            return TargetPassFiles.Any(target => string.Equals(target, normalized, StringComparison.OrdinalIgnoreCase));
        }

        internal static string DestinationPathFor(string logicalPath) =>
            HlslSidecarMaterializer.DestinationPathFor(logicalPath, FacePlaneRoot);

        internal static string IncludeLine =>
            "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialFacePlane.hlsl") + "\"";

        private static readonly Regex s_DepthMember = new Regex(
            @"^(?<indent>[ \t]*)float4 omniDepthPositionOS\s*:\s*TEXCOORD(?<index>\d+)\s*;[^\n]*\n", RegexOptions.Multiline);
        private static readonly Regex s_DepthAssignment = new Regex(
            @"output\.omniDepthPositionOS\s*=\s*OmniRadialInvariantDepthPosition\((?<position>[^;]+)\)\s*;");
        private static readonly Regex s_RasterClip = new Regex(
            @"^(?<indent>[ \t]*)output\.positionCS\s*=\s*OmniRadialLogicalNearRasterClip\(output\.positionCS\)\s*;[^\n]*\n", RegexOptions.Multiline);
        private static readonly Regex s_FragmentDepth = new Regex(
            @"^(?<indent>[ \t]*)outputDepth\s*=\s*OmniRadialResolveFragmentDepth\(input\.omniDepthPositionOS,[^;]*\)\s*;[^\n]*\n", RegexOptions.Multiline);
        private static readonly Regex s_Unpack = new Regex(
            @"^[ \t]*input\.\w+(?:\.\w+)?\s*/=\s*max\(input\.omniDepthPositionOS\.w,[^;]*\)\s*;[^\n]*\n|^[ \t]*#[ \t]*(?:if|ifdef|ifndef|elif|else|endif)\b[^\n]*\n", RegexOptions.Multiline);
        private static readonly Regex s_ReconstructPosition = new Regex(
            @"OmniRadialReconstructPhysicalWorldPosition\(\s*input\.omniDepthPositionOS\s*\)");
        private static readonly Regex s_ReconstructView = new Regex(
            @"OmniRadialReconstructLogicalViewDirection\(\s*input\.omniDepthPositionOS\s*\)");

        /// <summary>奥行き対数補間の写し(深度の書き換えまで済んだもの)から、交点方式の写しを作ります。対象外はそのまま返します。</summary>
        internal static HlslSidecarMaterializer.MaterializeResult Apply(string source, string logicalPath)
        {
            if (!IsTarget(logicalPath)) return new HlslSidecarMaterializer.MaterializeResult { Text = source };
            string text = source.Replace("\r\n", "\n");

            // 1. Varyings: 補間しない値を足す。
            int structStart = text.IndexOf("struct Varyings", StringComparison.Ordinal);
            int structEnd = structStart < 0 ? -1 : text.IndexOf("};", structStart, StringComparison.Ordinal);
            if (structStart < 0 || structEnd < 0) return Failed(logicalPath, "struct Varyings が見つからない");
            string block = text.Substring(structStart, structEnd - structStart);
            Match depthMember = s_DepthMember.Match(block);
            if (!depthMember.Success) return Failed(logicalPath, "omniDepthPositionOS の宣言が見つからない");
            int next = Regex.Matches(block, @"TEXCOORD(\d+)").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max() + 1;
            string indent = depthMember.Groups["indent"].Value;
            var members = new List<string>();
            var memberIndex = new Dictionary<string, int>();
            string newBlock = block.Insert(depthMember.Index + depthMember.Length,
                indent + "nointerpolation float4 omniFacePosition : TEXCOORD" + next + ";\n" +
                indent + "nointerpolation float4 omniFaceRelative : TEXCOORD" + (next + 1) + ";\n");
            next += 2;
            foreach (string member in s_Members)
            {
                var declaration = new Regex(@"^(?<indent>[ \t]*)(?<type>(?:half|float)[234]?)\s+" + member + @"\s*:\s*TEXCOORD\d+\s*;[^\n]*\n", RegexOptions.Multiline);
                MatchCollection found = declaration.Matches(newBlock);
                if (found.Count == 0) continue;
                // #if／#else の両方で宣言する値(SimpleLit の normalWS)は、どちらか一方だけが有効なので同じ番号を使う。
                memberIndex[member] = next++;
                members.Add(member);
                for (int i = found.Count - 1; i >= 0; i--)
                {
                    Match m = found[i];
                    newBlock = newBlock.Insert(m.Index + m.Length,
                        m.Groups["indent"].Value + "nointerpolation " + m.Groups["type"].Value + " omniFace_" + member +
                        " : TEXCOORD" + memberIndex[member] + ";\n#define OMNI_FACE_HAS_" + member + " 1\n");
                }
            }
            text = text.Substring(0, structStart) + newBlock + text.Substring(structEnd);

            // 2. 共通の計算と、画素シェーダーで使う交点の置き場(Varyings の前)。
            text = text.Insert(text.IndexOf("struct Varyings", StringComparison.Ordinal),
                "// Omni face plane: 奥行き・照明の位置・模様を面と視線の交点から作る(HlslRadialFacePlaneRewrite)。\n" +
                IncludeLine + "\nstatic bool omniFaceValid = false;\nstatic OmniFacePlaneHit omniFaceHit = (OmniFacePlaneHit)0;\n\n");

            // 3. 頂点シェーダー: 補間しない値を書き、ラスタの奥行きを固定する。
            Match assignment = s_DepthAssignment.Match(text);
            MatchCollection rasterClips = s_RasterClip.Matches(text);
            if (!assignment.Success || s_DepthAssignment.Matches(text).Count != 1 || rasterClips.Count != 1)
                return Failed(logicalPath, "頂点シェーダーの深度の代入とラスタの切り取りが 1 つずつではない");
            Match raster = rasterClips[0];
            string vi = raster.Groups["indent"].Value;
            var vertex = new StringBuilder();
            vertex.Append(vi).Append("{\n");
            vertex.Append(vi).Append("    OmniFacePlaneVertex omniFace = OmniFacePlaneVertexValues(").Append(assignment.Groups["position"].Value.Trim()).Append(");\n");
            vertex.Append(vi).Append("    output.omniFacePosition = omniFace.positionOS;\n");
            vertex.Append(vi).Append("    output.omniFaceRelative = omniFace.relative;\n");
            foreach (string member in members)
            {
                vertex.Append("#if defined(OMNI_FACE_HAS_").Append(member).Append(")\n");
                vertex.Append(vi).Append("    output.omniFace_").Append(member).Append(" = output.").Append(member).Append(";\n");
                // 奥行き対数補間が同次の重みを掛けた値は、重みで割って元へ戻す(交点方式は自分で重心座標を掛ける)。
                foreach (Match pack in Regex.Matches(text, @"output\." + member + @"(?<swizzle>\.\w+)?\s*\*=\s*output\.omniDepthPositionOS\.w\s*;"))
                {
                    vertex.Append(vi).Append("    output.omniFace_").Append(member).Append(pack.Groups["swizzle"].Value)
                        .Append(" /= max(output.omniDepthPositionOS.w, 1.0e-30f);\n");
                }
                vertex.Append("#endif\n");
            }
            vertex.Append(vi).Append("}\n");
            text = text.Substring(0, raster.Index) + vertex + raster.Value +
                vi + "output.positionCS = OmniFacePlaneRasterClip(output.positionCS);\n" +
                text.Substring(raster.Index + raster.Length);

            // 4. 画素シェーダー: 交点から奥行きを書き、照明の位置・視線・模様・法線を作り直す。
            MatchCollection depths = s_FragmentDepth.Matches(text);
            if (depths.Count != 1) return Failed(logicalPath, "画素シェーダーの深度の代入が 1 つではない");
            Match depth = depths[0];
            string fi = depth.Groups["indent"].Value;
            string hit =
                fi + "if (OmniFacePlaneActive())\n" + fi + "{\n" +
                fi + "    omniFaceHit = OMNI_FACE_PLANE_READ_HIT(input);\n" +
                fi + "    if (!omniFaceHit.valid) clip(-1.0f);\n" +
                fi + "    omniFaceValid = true;\n" +
                fi + "    outputDepth = OmniFacePlaneDepth(omniFaceHit);\n" +
                fi + "}\n";
            int after = depth.Index + depth.Length;
            // 奥行き対数補間の同次の値を戻す行(と、それを囲む #if)の後ろに、作り直しを置く。
            // #if の内側へ入れないよう、#if と #endif の数が釣り合う位置までにする。
            int cursor = after, level = 0;
            while (true)
            {
                Match unpack = s_Unpack.Match(text, cursor);
                if (!unpack.Success || unpack.Index != cursor) break;
                string line = unpack.Value.TrimStart();
                if (line.StartsWith("#", StringComparison.Ordinal))
                {
                    string directive = line.Substring(1).TrimStart();
                    if (directive.StartsWith("if", StringComparison.Ordinal)) level++;
                    else if (directive.StartsWith("endif", StringComparison.Ordinal)) level--;
                }
                cursor = unpack.Index + unpack.Length;
                if (level == 0) after = cursor;
                if (level < 0) break;
            }
            var rebuild = new StringBuilder();
            if (members.Count > 0)
            {
                rebuild.Append(fi).Append("if (omniFaceValid)\n").Append(fi).Append("{\n");
                foreach (string member in members)
                {
                    rebuild.Append("#if defined(OMNI_FACE_HAS_").Append(member).Append(")\n");
                    rebuild.Append(fi).Append("    input.").Append(member).Append(" = OMNI_FACE_PLANE_LERP(input, omniFace_").Append(member)
                        .Append(", omniFaceHit.barycentric);\n");
                    rebuild.Append("#endif\n");
                }
                rebuild.Append(fi).Append("}\n");
            }
            // The fallback can clip a valid hit and would encode the same pixel twice.
            text = text.Substring(0, depth.Index) + hit + fi + "else\n" + fi + "{\n" +
                depth.Value + fi + "}\n" + text.Substring(depth.Index + depth.Length, after - depth.Index - depth.Length) +
                rebuild + text.Substring(after);

            // 5. 照明の位置と視線(InitializeInputData など)。
            text = s_ReconstructPosition.Replace(text,
                "(omniFaceValid ? OmniFacePlanePhysicalPosition(omniFaceHit) : OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS))");
            text = s_ReconstructView.Replace(text,
                "(omniFaceValid ? OmniFacePlaneViewDirection(omniFaceHit) : OmniRadialReconstructLogicalViewDirection(input.omniDepthPositionOS))");

            return new HlslSidecarMaterializer.MaterializeResult
            {
                Text = "// Omni face plane sidecar (generated by HlslRadialFacePlaneRewrite). Do not edit.\n" + text,
            };
        }

        private static HlslSidecarMaterializer.MaterializeResult Failed(string path, string reason) =>
            new HlslSidecarMaterializer.MaterializeResult
            {
                Failed = true,
                FailureReason = "Face plane rewrite failed for " + path + ": " + reason,
            };

        /// <summary>
        /// 交点方式の写しを読む SubShader を、元の SubShader の前に足します(元の SubShader は奥行き対数補間のまま残す)。
        /// 対象の写しを読まない SubShader は複製しません。複製した SubShader のプログラムには、DXC と barycentrics の指定を足します。
        /// </summary>
        internal static string AddFacePlaneSubShaders(string shaderText)
        {
            if (string.IsNullOrEmpty(shaderText)) return shaderText;
            var replacements = TargetPassFiles.ToDictionary(
                target => HlslSidecarMaterializer.DestinationPathFor(target),
                target => DestinationPathFor(target),
                StringComparer.OrdinalIgnoreCase);
            if (!replacements.Keys.Any(path => shaderText.IndexOf(path, StringComparison.OrdinalIgnoreCase) >= 0)) return shaderText;
            if (shaderText.IndexOf(FacePlaneRoot, StringComparison.OrdinalIgnoreCase) >= 0) return shaderText;
            if (!ShaderLabParser.TryParse(shaderText, out ShaderLabDocument document, out _, out _)) return shaderText;

            var inserts = new List<(int at, string text)>();
            foreach (SubShaderNode subShader in document.Shader.SubShaders)
            {
                int keyword = shaderText.LastIndexOf("SubShader", subShader.OpenBrace, StringComparison.Ordinal);
                if (keyword < 0) continue;
                int lineStart = shaderText.LastIndexOf('\n', keyword) + 1;
                string original = shaderText.Substring(lineStart, subShader.CloseBrace + 1 - lineStart);
                string copy = original;
                bool changed = false;
                foreach (KeyValuePair<string, string> pair in replacements)
                {
                    string include = "#include \"" + pair.Key + "\"";
                    if (copy.IndexOf(include, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    copy = Regex.Replace(copy, Regex.Escape(include),
                        ProgramPragmas + "#include \"" + pair.Value + "\"", RegexOptions.IgnoreCase);
                    changed = true;
                }
                if (!changed) continue;
                // 選択(Picking・SceneSelection)も、見えている描画と同じ交点から奥行きを作る(表示と選択は同じ空間の約束を満たす)。
                copy = WithFacePlanePicking(copy);
                copy = copy.Replace("#pragma target 2.0", "#pragma target 4.5");
                // 非対応の Vulkan では Forward だけが消え、Shadow 等が残ると補間側へ切り替わらない。
                // 面交点側の全 Pass に同じ機能要件を付ける。DXC は交点を計算する Pass だけで使う。
                copy = Regex.Replace(copy, @"(?ms)^(?<start>[ \t]*HLSLPROGRAM\b)(?<body>.*?^[ \t]*ENDHLSL\b)",
                    program => Regex.IsMatch(program.Value, @"(?m)^[ \t]*#pragma\s+require\s+barycentrics\b")
                        ? program.Value
                        : program.Groups["start"].Value + "\n            #pragma require barycentrics" + program.Groups["body"].Value);
                // 目印のタグ。GPU ピッカーは、これを見て同じ方式のピッカー(Hidden/Omni/RadialGpuPickerFacePlane)を選ぶ。
                copy = s_SubShaderTags.Replace(copy, match => match.Value + "\n        \"" + FacePlaneTagName + "\" = \"" + FacePlaneTagValue + "\"", 1);
                inserts.Add((lineStart,
                    "    // Omni face plane: 3 頂点の値を読める環境(DX12)では、奥行き・照明の位置・模様を面と視線の交点から作る。\n" +
                    "    // 読めない環境では、この SubShader は使えないので、次の SubShader(奥行き対数補間)が選ばれる。\n" +
                    copy + "\n\n"));
            }
            if (inserts.Count == 0) return shaderText;
            var output = new StringBuilder(shaderText);
            foreach ((int at, string text) in inserts.OrderByDescending(item => item.at)) output.Insert(at, text);
            return output.ToString();
        }
    }
}

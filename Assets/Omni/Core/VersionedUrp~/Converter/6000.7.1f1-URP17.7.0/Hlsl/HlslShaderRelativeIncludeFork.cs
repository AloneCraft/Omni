using System;
using System.Collections.Generic;
using System.Text;
using Omni.Editor.Manager.ShaderLab;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// 元シェーダーのフォルダ基準でしか解決できない入れ子の <c>#include</c> を、複製先でも解決できる形にします。
    /// <para>
    /// ShaderLab は <c>#include "X"</c> を、まず include を書いたファイルのフォルダ、次に<b>メインのシェーダーのフォルダ</b>
    /// から探します。生成物は別のフォルダに置かれるため、入れ子のファイルがメインのシェーダー基準で書いた
    /// 指定（例: <c>BuiltIn/BuiltInToonMode.hlsl</c> の <c>BuiltIn/UCTS_ShadingGradeMap.cginc</c>）は、
    /// 複製先では見つからなくなります。<see cref="HlslIncludeGraph"/> の対象外のURP標準ファイルなどは触らず、
    /// 同じパッケージ／フォルダ内で、該当する include だけを論理パスへ書き換えた複製（sidecar）へ差し替えます。
    /// </para>
    /// </summary>
    internal static class HlslShaderRelativeIncludeFork
    {
        internal sealed class Result
        {
            internal string Text;
            internal string FailureReason;
            /// <summary>生成先の論理パスと、その内容です。</summary>
            internal readonly List<KeyValuePair<string, string>> Sidecars = new List<KeyValuePair<string, string>>();
        }

        private static readonly string[] EmptySymbols = new string[0];

        /// <summary>
        /// 変換後のシェーダー本文の include を辿り、必要な入れ子のファイルだけsidecarへ差し替えます。
        /// 副作用（ファイル出力）はありません。
        /// </summary>
        /// <param name="patchedText">変換後（相対includeを論理パスへ書き換え済み）の本文。</param>
        /// <param name="sourcePath">元シェーダーの論理パス。基準フォルダになります。</param>
        internal static Result Apply(string patchedText, string sourcePath, IShaderFileSystem fs,
            ShaderConversionAnnotations annotations = null)
        {
            var result = new Result { Text = patchedText };
            string shaderDir = HlslIncludeResolver.DirectoryOf(sourcePath);
            if (string.IsNullOrEmpty(patchedText) || string.IsNullOrEmpty(shaderDir)) return result;
            string root = PackageOrAssetRoot(shaderDir);
            // URP・Core自身のファイルは論理パスで書かれていて、この問題を持ちません。巨大な標準includeを辿らない。
            if (root.StartsWith("Packages/com.unity.render-pipelines.", StringComparison.OrdinalIgnoreCase)) return result;

            var memo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var edits = new List<(int Start, int End, string Text)>();
            HlslScanResult scan = HlslDirectiveScanner.Scan(patchedText, 0, patchedText.Length, null, EmptySymbols);
            foreach (HlslInclude include in scan.Includes)
            {
                string target = ResolveAbsolute(include.RawPath);
                if (target == null || !IsInside(target, root) || !fs.Exists(target)) continue;
                string forked = Fork(target, shaderDir, root, fs, memo, active, result, annotations != null);
                if (result.FailureReason != null)
                {
                    result.Text = null;
                    result.Sidecars.Clear();
                    return result;
                }
                if (string.Equals(forked, target, StringComparison.OrdinalIgnoreCase)) continue;
                if (TryRawRange(patchedText, include, out int start, out int end)) edits.Add((start, end, forked));
            }

            result.Text = ApplyEdits(patchedText, edits);
            annotations?.Track(result.Text, ShaderConversionAnnotations.Unreleased, ShaderConversionAnnotations.RelativeIncludes);
            ApplyUnityToonDxc(result, sourcePath, fs, annotations);
            if (result.Text != null && sourcePath == UnityToonRoot + "UnityToon.shader")
                ApplyUnityToonOutline(result, fs, annotations);
            return result;
        }

        private const string UnityToonRoot = "Packages/com.unity.toonshader/Runtime/Shaders/";
        private const string UnityToonBody = UnityToonRoot + "URP/UniversalToonBody.hlsl";

        private static void ApplyUnityToonDxc(Result result, string sourcePath, IShaderFileSystem fs,
            ShaderConversionAnnotations annotations)
        {
            if (!string.Equals(sourcePath.Replace('\\', '/'), UnityToonRoot + "UnityToon.shader",
                               StringComparison.OrdinalIgnoreCase) ||
                !ShaderLabParser.TryParse(result.Text, out ShaderLabDocument document, out _, out _))
                return;

            string facePlaneForward = HlslRadialFacePlaneRewrite.DestinationPathFor(
                "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl");
            var edits = new List<(int Start, int End, string Text)>();
            string bodySidecar = ToonDxcPath(UnityToonBody);
            foreach (SubShaderNode subShader in document.Shader.SubShaders)
            foreach (PassNode pass in subShader.Passes)
            foreach (ProgramNode program in pass.Programs)
            {
                if (program.IsIncludeBlock ||
                    result.Text.IndexOf("#pragma use_dxc", program.Body.Start, program.Body.Length,
                        StringComparison.Ordinal) < 0)
                    continue;

                HlslScanResult scan = HlslDirectiveScanner.Scan(result.Text, program.Body.Start,
                    program.Body.End, null, EmptySymbols);
                if (!scan.Includes.Exists(include => include.RawPath == facePlaneForward)) continue;
                foreach (HlslInclude include in scan.Includes)
                {
                    if (include.RawPath == UnityToonBody &&
                        TryRawRange(result.Text, include, out int start, out int end))
                        edits.Add((start, end, bodySidecar));
                }
            }
            if (edits.Count == 0) return;

            // Unity Toon 0.15.1-preview の2形式。DXCで読み取り専用になるグローバルへの
            // 書き込みを各フラグメントの局所値に移し、元の非DXC経路はそのまま使います。
            string body = fs.ReadAllText(UnityToonBody);
            if (string.IsNullOrEmpty(body))
            {
                FailUnityToonDxc(result, UnityToonBody);
                return;
            }
            string originalBody = body;
            // Toon の UnityObjectToClipPos は独自の行列積で、Radial の頂点フックを通らない。
            // Lit の照明初期化には同じ頂点の物理位置を復元できる補間値も渡す。
            if (body.Contains("TEXCOORD12") || !TryReplaceOnce(ref body, "float4 pos : SV_POSITION;",
                    "float4 pos : SV_POSITION;\n    float4 omniToonDepthPositionOS : TEXCOORD11;\n    float omniUvWeight : TEXCOORD12;") ||
                !TryReplaceOnce(ref body, "o.pos = UnityObjectToClipPos(v.vertex);",
                    "o.pos = TransformObjectToHClip(v.vertex.xyz);\n" +
                    "    o.omniToonDepthPositionOS = OmniRadialInvariantDepthPosition(v.vertex.xyz);\n" +
                    "    float authoredW = UnityObjectToClipPos(v.vertex).w;\n" +
                    // 同次座標をまとめて拡縮し、UV に加えて法線や接線の補間にも元の透視重みを使う。
                    "    if (OmniRadialUsesSharedUnityTransform() && unity_OrthoParams.w < 0.5 &&\n" +
                    "        OmniRadialUseRigidAnchorValue() < 0.5 && OmniRadialCurveValue().y >= -0.5 &&\n" +
                    "        authoredW > 1e-6 && o.pos.w > 1e-6)\n" +
                    "        o.pos *= authoredW / o.pos.w;\n" +
                    "    o.omniUvWeight = abs(authoredW) > 1e-6 ? o.pos.w / authoredW : 1.0;\n" +
                    "    o.uv0 *= o.omniUvWeight;\n#if defined(_IS_ANGELRING_ON)\n    o.uv1 *= o.omniUvWeight;\n#endif\n"))
            {
                FailUnityToonDxc(result, UnityToonBody);
                return;
            }
            foreach (string variant in new[]
                 { "UniversalToonBodyDoubleShadeWithFeather.hlsl", "UniversalToonBodyShadingGradeMap.hlsl" })
            {
                string path = UnityToonRoot + "URP/" + variant;
                string sidecar = ToonDxcPath(path);
                string text = fs.ReadAllText(path);
                string original = text;
                const string axis = "    float3 _Right_Axis = cross(_Camera_Front, _Up_Unit);";
                const string emissive = "#ifdef _EMISSIVE_SIMPLE";
                if (string.IsNullOrEmpty(text) ||
                    !TryReplaceOnce(ref text, "const float2 Set_UV0 = i.uv0;",
                        "float invUvWeight = abs(i.omniUvWeight) > 1e-6 ? rcp(i.omniUvWeight) : 1.0;\n" +
                        "    i.uv0 *= invUvWeight;\n#if defined(_IS_ANGELRING_ON)\n    i.uv1 *= invUvWeight;\n#endif\n" +
                        "    const float2 Set_UV0 = i.uv0;") ||
                    !TryReplaceOnce(ref text, "InitializeInputData(input, surfaceData.normalTS, inputData);",
                        "input.omniDepthPositionOS = i.omniToonDepthPositionOS;\n    InitializeInputData(input, surfaceData.normalTS, inputData);") ||
                    !TryReplaceOnce(ref body, "#include \"" + variant + "\"", "#include \"" + sidecar + "\"") ||
                    !TryReplaceOnce(ref text, "#include \"../../Shaders/UTSLighting.hlsl\"",
                        "#include \"" + UnityToonRoot + "UTSLighting.hlsl\"") ||
                    !TryReplaceOnce(ref text, axis, axis + "\n    float omniMatCapRotation = _Rotate_MatCapUV;") ||
                    !TryReplaceOnce(ref text, "_Rotate_MatCapUV = -1 * _Rotate_MatCapUV;",
                        "omniMatCapRotation = -1 * omniMatCapRotation;") ||
                    !TryReplaceOnce(ref text, "(_Rotate_MatCapUV * 3.141592654)", "(omniMatCapRotation * 3.141592654)") ||
                    !PreserveToonForwardSteps(ref text, variant == "UniversalToonBodyShadingGradeMap.hlsl") ||
                    !TryReplaceOnce(ref text, emissive, "    float3 emissive = 0;\n" + emissive))
                {
                    FailUnityToonDxc(result, path);
                    return;
                }
                if (annotations != null)
                    text = AnnotateFork(original, text, "Supply the lighting position and use fragment-local values for the Unity Toon DXC variant.");
                result.Sidecars.Add(new KeyValuePair<string, string>(sidecar, text));
            }

            if (annotations != null)
                body = AnnotateFork(originalBody, body, "Project the Toon mesh and pass its lighting position to the DXC fragments.");
            result.Sidecars.Add(new KeyValuePair<string, string>(bodySidecar, body));
            result.Text = ApplyEdits(result.Text, edits);
            annotations?.Track(result.Text, ShaderConversionAnnotations.Unreleased, "Select the Unity Toon include that compiles with DXC.");
        }

        // Unity Toon 0.15.1-preview の標準 Forward では、2灯目以降の境界値にも
        // 直前の灯の StepOffset が残る。DXC でも画素内の列挙順で同じ値を渡す。
        private static bool PreserveToonForwardSteps(ref string text, bool grade)
        {
            string function = grade ? "ProcessAdditionalLightSG(" : "ProcessAdditionalLight(";
            string first = grade ? "_1st_ShadeColor_Step" : "_BaseColor_Step";
            string second = grade ? "_2nd_ShadeColor_Step" : "_ShadeColor_Step";
            string firstLocal = grade ? "firstShadeColorStep" : "baseColorStep";
            string secondLocal = grade ? "secondShadeColorStep" : "shadeColorStep";
            const string start = "float3 pointLightColor = 0;";
            string call = "float3 perLightContribution = " + function;
            string a = $"float {firstLocal} = saturate({first} + _StepOffset);";
            string b = $"float {secondLocal} = saturate({second} + _StepOffset);";
            if (!text.Contains(function) && !text.Contains("_StepOffset")) return true;
            if (text.Contains("omniShadeSteps") || text.Split(new[] { call }, StringSplitOptions.None).Length != 3 ||
                !TryReplaceOnce(ref text, "float3 " + function, "float3 " + function + "inout float2 omniShadeSteps,") ||
                !TryReplaceOnce(ref text, start, start + $"\n    float2 omniShadeSteps = float2({first}, {second});") ||
                !TryReplaceOnce(ref text, a,
                    "#if defined(SHADER_API_D3D11) && !USE_CLUSTER_LIGHT_LOOP && !USE_FORWARD_PLUS\n" +
                    "    omniShadeSteps = saturate(omniShadeSteps + _StepOffset);\n" +
                    $"    float {firstLocal} = omniShadeSteps.x;\n    float {secondLocal} = omniShadeSteps.y;\n#else\n    " + a) ||
                !TryReplaceOnce(ref text, b, b + "\n#endif"))
                return false;

            text = text.Replace(call, call + "omniShadeSteps,");
            return true;
        }


        private static void ApplyUnityToonOutline(Result result, IShaderFileSystem fs, ShaderConversionAnnotations annotations)
        {
            const string path = UnityToonRoot + "URP/UniversalToonOutline.hlsl";
            if (!ShaderLabParser.TryParse(result.Text, out var document, out _, out _)) return;
            var edits = new List<(int Start, int End, string Text)>();
            string output = ToonDxcPath(path);
            foreach (SubShaderNode sub in document.Shader.SubShaders)
            foreach (PassNode pass in sub.Passes)
            foreach (ProgramNode program in pass.Programs)
            {
                if (program.IsIncludeBlock) continue;
                var scan = HlslDirectiveScanner.Scan(result.Text, program.Body.Start, program.Body.End, null, EmptySymbols);
                if (!scan.Includes.Exists(i => i.RawPath.EndsWith("/RadialVertexInject.hlsl", StringComparison.Ordinal))) continue;
                foreach (var include in scan.Includes)
                    if (include.RawPath == path && TryRawRange(result.Text, include, out int start, out int end))
                        edits.Add((start, end, output));
            }
            if (edits.Count == 0) return;
            string original = fs.ReadAllText(path);
            string text = original;
            const string assign = "o.pos = UnityObjectToClipPos(";
            if (string.IsNullOrEmpty(text) || text.Split(new[] { assign }, StringSplitOptions.None).Length != 3 ||
                !TryReplaceOnce(ref text, "#include \"../../Shaders/UTSLighting.hlsl\"", "#include \"" + UnityToonRoot + "UTSLighting.hlsl\"") ||
                !TryReplaceOnce(ref text, "o.pos.z = o.pos.z + _Offset_Z * _ClipCameraPos.z;", "") ||
                !TryReplaceOnce(ref text, "VertexOutput vert(VertexInput v)",
                    // 透視投影の深度 A+B/z に対し、元の輪郭は B に (1+bias) を掛ける。
                    // 同じ画素の z/(1+bias) に相当する点を求めてから非線形写像を行う。
                    "float4 OmniToonOutlineProjection(float bias, float cameraClipZ, float4 positionOS)\n" +
                    "{\n#if defined(UNITY_REVERSED_Z)\n" +
                    "    if (unity_OrthoParams.w < 0.5 && OmniRadialUsesSharedUnityTransform() &&\n" +
                    "        OmniRadialUseRigidAnchorValue() < 0.5 && OmniRadialCurveValue().y >= -0.5 && bias > -1.0 && bias != 0.0)\n" +
                    "    {\n        float3 eyeOS = TransformWorldToObject(_WorldSpaceCameraPos);\n" +
                    "        float3 shiftedOS = eyeOS + (positionOS.xyz - eyeOS) / (1.0 + bias);\n" +
                    "        return TransformObjectToHClip(shiftedOS);\n    }\n#endif\n" +
                    "    float4 clipPosition = TransformObjectToHClip(positionOS.xyz);\n" +
                    "    clipPosition.z += bias * cameraClipZ;\n    return clipPosition;\n}\n\nVertexOutput vert(VertexInput v)"))
            {
                FailUnityToonDxc(result, path);
                return;
            }
            text = text.Replace(assign, "o.pos = OmniToonOutlineProjection(_Offset_Z, _ClipCameraPos.z, ");
            const string reason = "Project the expanded Toon outline vertices in the same space as the mesh.";
            result.Sidecars.Add(new KeyValuePair<string, string>(output, annotations == null ? text : AnnotateFork(original, text, reason)));
            result.Text = ApplyEdits(result.Text, edits);
            annotations?.Track(result.Text, ShaderConversionAnnotations.Unreleased, reason);
        }

        private static string ToonDxcPath(string path) =>
            HlslSidecarMaterializer.DestinationPathFor("ToonDxc/" + path);

        private static void FailUnityToonDxc(Result result, string path)
        {
            result.FailureReason = "The Unity Toon DXC fragment contract changed in " + path + ".";
            result.Text = null;
            result.Sidecars.Clear();
        }

        private static bool TryReplaceOnce(ref string text, string before, string after)
        {
            int at = text.IndexOf(before, StringComparison.Ordinal);
            if (at < 0 || text.IndexOf(before, at + before.Length, StringComparison.Ordinal) >= 0)
                return false;

            text = text.Substring(0, at) + after + text.Substring(at + before.Length);
            return true;
        }


        private static string Fork(string file, string shaderDir, string root, IShaderFileSystem fs,
            Dictionary<string, string> memo, HashSet<string> active, Result output, bool annotate)
        {
            if (memo.TryGetValue(file, out string known)) return known;
            if (!active.Add(file)) return file; // 循環include: 元のまま
            try
            {
                string text = fs.ReadAllText(file);
                bool legacyClearCoat = file.EndsWith("/LitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase) &&
                    text != null &&
                    text.Contains("#ifndef LIGHTWEIGHT_FORWARD_LIT_PASS_INCLUDED", StringComparison.Ordinal) &&
                    text.Contains("LightweightFragmentAdvanced(inputData, surfaceData)", StringComparison.Ordinal);
                string fileDir = HlslIncludeResolver.DirectoryOf(file);
                // 複製(sidecar)へ置き換える場合、自身のフォルダ基準だった相対includeも複製先からは解決できなくなるので、
                // 変更が1つでもあれば、解決できた相対includeは全て論理パスへ揃える。
                var required = new List<(int Start, int End, string Text)>();
                var optional = new List<(int Start, int End, string Text)>();
                if (!string.IsNullOrEmpty(text))
                {
                    HlslScanResult scan = HlslDirectiveScanner.Scan(text, 0, text.Length, null, EmptySymbols);
                    foreach (HlslInclude include in scan.Includes)
                    {
                        string raw = include.RawPath.Replace('\\', '/');
                        bool isLogical = raw.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                            raw.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
                        string child = null;
                        bool shaderRelative = false;
                        if (isLogical) child = HlslIncludeResolver.Normalize(raw);
                        else
                        {
                            string own = HlslIncludeResolver.Normalize(fileDir + "/" + raw);
                            if (fs.Exists(own)) child = own;
                            else
                            {
                                string fromShader = HlslIncludeResolver.Normalize(shaderDir + "/" + raw);
                                if (fs.Exists(fromShader)) { child = fromShader; shaderRelative = true; }
                            }
                        }

                        if (child == null || !fs.Exists(child))
                        {
                            if (legacyClearCoat && !isLogical && !fs.IsEngineInclude(raw))
                            {
                                output.FailureReason = $"Cannot resolve ClearCoat include '{raw}' in {file}.";
                                return file;
                            }
                            continue;
                        }
                        string forkedChild = IsInside(child, root)
                            ? Fork(child, shaderDir, root, fs, memo, active, output, annotate)
                            : child;
                        if (output.FailureReason != null) return file;
                        bool childChanged = !string.Equals(forkedChild, child, StringComparison.OrdinalIgnoreCase);
                        if (!TryRawRange(text, include, out int start, out int end)) continue;
                        if (shaderRelative || childChanged) required.Add((start, end, forkedChild));
                        else if (!isLogical) optional.Add((start, end, forkedChild));
                    }
                }

                var edits = new List<(int Start, int End, string Text)>(required);
                if (required.Count > 0 || legacyClearCoat) edits.AddRange(optional);
                string result = file;
                if (edits.Count > 0 || legacyClearCoat)
                {
                    string content = ApplyEdits(text, edits);
                    var annotations = annotate ? new ShaderConversionAnnotations(text) : null;
                    annotations?.Track(content, ShaderConversionAnnotations.Unreleased, ShaderConversionAnnotations.RelativeIncludes);
                    if (legacyClearCoat && !TryRewriteLegacyClearCoatLighting(ref content))
                    {
                        output.FailureReason = $"The ClearCoat forward lighting contract changed in {file}.";
                        return file;
                    }
                    annotations?.Track(content, ShaderConversionAnnotations.Unreleased,
                        "Reconstruct physical lighting coordinates for the legacy Clear Coat pass.");
                    result = HlslSidecarMaterializer.DestinationPathFor(file);
                    output.Sidecars.Add(new KeyValuePair<string, string>(result, annotations?.Render() ?? content));
                }

                memo[file] = result;
                return result;
            }
            finally
            {
                active.Remove(file);
            }
        }

        private static string AnnotateFork(string source, string output, string reason)
        {
            var annotations = new ShaderConversionAnnotations(source);
            annotations.Track(output, ShaderConversionAnnotations.Unreleased, reason);
            return annotations.Render();
        }

        private static bool TryRewriteLegacyClearCoatLighting(ref string source)
        {
            const string view = "half3 viewDirWS = GetCameraPositionWS() - vertexInput.positionWS;";
            var replacements = new[]
            {
                (view, "VertexPositionInputs lightingInput = vertexInput;\n" +
                    "#if defined(OMNI_RADIAL_VERTEX_INJECT_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED)\n" +
                    "    half3 viewDirWS = OmniRadialUsesAnyTransform()\n" +
                    "        ? OmniGetLogicalViewDirection(input.positionOS.xyz)\n" +
                    "        : GetCameraPositionWS() - vertexInput.positionWS;\n" +
                    "    if (OmniRadialUsesAnyTransform()) lightingInput.positionWS = _OmniRadialTrueWS;\n" +
                    "#else\n    " + view + "\n#endif"),
                ("VertexLighting(vertexInput.positionWS, normalInput.normalWS)",
                    "VertexLighting(lightingInput.positionWS, normalInput.normalWS)"),
                ("output.positionWS = vertexInput.positionWS;", "output.positionWS = lightingInput.positionWS;"),
                ("half fogFactor = ComputeFogFactor(vertexInput.positionCS.z);",
                    "float omniFogClipZ = vertexInput.positionCS.z;\n" +
                    "#if defined(OMNI_RADIAL_VERTEX_INJECT_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED)\n" +
                    "    if (OmniRadialUsesAnyTransform())\n" +
                    "        omniFogClipZ = TransformWorldToHClip(lightingInput.positionWS).z;\n" +
                    "#endif\n    half fogFactor = ComputeFogFactor(omniFogClipZ);"),
                // Keep the original clip coordinates for the screen-space shadow variant.
                ("output.shadowCoord = GetShadowCoord(vertexInput);", "output.shadowCoord = GetShadowCoord(lightingInput);"),
            };
            var edits = new List<(int Start, int End, string Text)>();
            foreach ((string anchor, string replacement) in replacements)
            {
                int start = source.IndexOf(anchor, StringComparison.Ordinal);
                if (start < 0 || source.IndexOf(anchor, start + anchor.Length, StringComparison.Ordinal) >= 0)
                    return false;
                edits.Add((start, start + anchor.Length, replacement));
            }
            source = ApplyEdits(source, edits);
            return true;
        }

        private static string ResolveAbsolute(string raw)
        {
            string p = raw.Replace('\\', '/');
            return p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                   p.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase)
                ? HlslIncludeResolver.Normalize(p)
                : null;
        }

        /// <summary>パッケージ（<c>Packages/&lt;name&gt;</c>）またはAssets直下のフォルダ。そこより外へは辿りません。</summary>
        private static string PackageOrAssetRoot(string dir)
        {
            string[] parts = dir.Split('/');
            if (parts.Length >= 2 && parts[0].Equals("Packages", StringComparison.OrdinalIgnoreCase))
                return parts[0] + "/" + parts[1];
            return dir;
        }

        private static bool IsInside(string path, string root) =>
            path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);

        private static bool TryRawRange(string text, HlslInclude include, out int start, out int end)
        {
            start = end = 0;
            int q = text.IndexOf('"', include.LineStart);
            if (q < 0 || q >= include.LineEnd) return false;
            int q2 = text.IndexOf('"', q + 1);
            if (q2 < 0 || q2 >= include.LineEnd) return false;
            start = q + 1;
            end = q2;
            return true;
        }

        private static string ApplyEdits(string source, List<(int Start, int End, string Text)> edits)
        {
            if (edits.Count == 0) return source;
            edits.Sort((a, b) => b.Start.CompareTo(a.Start));
            var sb = new StringBuilder(source);
            foreach ((int start, int end, string text) in edits)
            {
                sb.Remove(start, end - start);
                sb.Insert(start, text);
            }

            return sb.ToString();
        }
    }
}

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
            /// <summary>奥行きを足した、URP の Lit を改造した色の Pass（ClearCoat）の生成先です。</summary>
            internal readonly HashSet<string> LegacyClearCoatPasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
            annotations?.Track(result.Text, "0.1.0", ShaderConversionAnnotations.RelativeIncludes);
            ApplyLegacyClearCoatFacePlane(result, annotations);
            ApplyUnityToonDxc(result, sourcePath, fs, annotations);
            if (result.Text != null && sourcePath == UnityToonRoot + "UnityToon.shader")
                ApplyUnityToonOutline(result, fs, annotations);
            return result;
        }

        /// <summary>
        /// 面と視線の交点を使う SubShader では、改造した Lit の色の Pass も、標準の Lit と同じ交点から奥行きを求めます。
        /// 求め方がそろわないと、標準の Lit とほぼ同じ位置で重なる面の前後が入れ替わります。
        /// </summary>
        private static void ApplyLegacyClearCoatFacePlane(Result result, ShaderConversionAnnotations annotations)
        {
            if (result.LegacyClearCoatPasses.Count == 0 ||
                !ShaderLabParser.TryParse(result.Text, out ShaderLabDocument document, out _, out _)) return;
            var edits = new List<(int Start, int End, string Text)>();
            foreach (SubShaderNode sub in document.Shader.SubShaders)
            {
                if (sub.Tags?.Find(HlslRadialFacePlaneRewrite.FacePlaneTagName) == null) continue;
                foreach (PassNode pass in sub.Passes)
                foreach (ProgramNode program in pass.Programs)
                {
                    if (program.IsIncludeBlock) continue;
                    HlslScanResult scan = HlslDirectiveScanner.Scan(result.Text, program.Body.Start,
                        program.Body.End, null, EmptySymbols);
                    foreach (HlslInclude include in scan.Includes)
                        if (result.LegacyClearCoatPasses.Contains(include.RawPath))
                            edits.Add((include.LineStart, include.LineStart,
                                "#pragma use_dxc\n#define OMNI_LEGACY_LIT_FACE_PLANE 1\n#include \"" +
                                OmniProductPaths.Combine("Runtime/Sharders/RadialFacePlane.hlsl") + "\"\n"));
                }
            }
            result.Text = ApplyEdits(result.Text, edits);
            annotations?.Track(result.Text, "0.1.0", "Use the Face Plane depth in the legacy Clear Coat color pass.");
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

            // Unity Toon 0.16.1-preview の2形式。DXCで読み取り専用になるグローバルへの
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
            if (body.Contains("TEXCOORD12") || body.Contains("TEXCOORD13") || body.Contains("TEXCOORD14") || !TryReplaceOnce(ref body, "float4 pos : SV_POSITION;",
                    "float4 pos : SV_POSITION;\n    float4 omniToonDepthPositionOS : TEXCOORD11;\n    float omniUvWeight : TEXCOORD12;\n" +
                    "    nointerpolation float4 omniFacePosition : TEXCOORD13;\n    nointerpolation float4 omniFaceRelative : TEXCOORD14;") ||
                !TryReplaceOnce(ref body, "o.pos = UnityObjectToClipPos(v.vertex);",
                    // 深度の先書き（DepthNormals）と同じ交点から画素の深度を求める。
                    "OmniFacePlaneVertex omniFace = OmniFacePlaneVertexValues(v.vertex.xyz);\n" +
                    "    o.omniFacePosition = omniFace.positionOS;\n    o.omniFaceRelative = omniFace.relative;\n" +
                    "    o.pos = OmniFacePlaneRasterClip(OmniRadialLogicalNearRasterClip(TransformObjectToHClip(v.vertex.xyz)));\n" +
                    "    o.omniToonDepthPositionOS = OmniRadialInvariantDepthPosition(v.vertex.xyz);\n" +
                    "    float authoredW = UnityObjectToClipPos(v.vertex).w;\n" +
                    // 同次座標をまとめて拡縮し、UV に加えて法線や接線の補間にも元の透視重みを使う。
                    "    if (OmniRadialUsesSharedUnityTransform() && unity_OrthoParams.w < 0.5 &&\n" +
                    "        OmniRadialUseRigidAnchorValue() < 0.5 && OmniRadialCurveValue().y >= -0.5 &&\n" +
                    "        authoredW > 1e-6 && o.pos.w > 1e-6)\n    {\n" +
                    // 影と光の位置も同じ倍率にする。画面座標だけを拡縮すると、三角形の途中で位置がずれ、影の縁が動く。
                    "        float omniScale = authoredW / o.pos.w;\n" +
                    "        o.pos *= omniScale;\n" +
                    "        o.omniToonDepthPositionOS *= omniScale;\n    }\n" +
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
                const string fragment = "void frag(VertexOutput i, out float4 finalRGBA : SV_Target0";
                const string normal = "const float3 normalDir = normalize(i.normalDir);";
                if (string.IsNullOrEmpty(text) || text.Contains("SV_Depth") ||
                    // 深度を先書きする設定では、色の Pass は深度が完全に一致する画素だけを描く。
                    // DepthNormals と同じ式で深度を書かないと、物の色が全部消える。
                    !TryReplaceOnce(ref text, fragment,
                        "void frag(VertexOutput i, out float omniOutputDepth : SV_Depth, out float4 finalRGBA : SV_Target0") ||
                    !TryReplaceOnce(ref text, normal,
                        "UNITY_SETUP_INSTANCE_ID(i);\n" + ToonFaceDepth("omniToonDepthPositionOS") + "    " + normal) ||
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
            annotations?.Track(result.Text, "0.1.0", "Select the Unity Toon include that compiles with DXC.");
        }

        // 標準の描画では Forward でも Forward+ でも、2灯目以降の境界値に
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
                    "#if defined(SHADER_API_D3D11)\n" +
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
                bool facePlane = sub.Tags?.Find(HlslRadialFacePlaneRewrite.FacePlaneTagName) != null;
                foreach (var include in scan.Includes)
                {
                    if (include.RawPath != path || !TryRawRange(result.Text, include, out int start, out int end)) continue;
                    edits.Add((start, end, output));
                    // 予備の SubShader の色はラスタの深度のままなので、輪郭だけを画素の深度にしない。
                    if (facePlane)
                        edits.Add((include.LineStart, include.LineStart,
                            "#pragma use_dxc\n#define OMNI_TOON_OUTLINE_DEPTH 1\n#include \"" +
                            OmniProductPaths.Combine("Runtime/Sharders/RadialFacePlane.hlsl") + "\"\n"));
                }
            }
            if (edits.Count == 0) return;
            string original = fs.ReadAllText(path);
            string text = original;
            const string assign = "o.pos = UnityObjectToClipPos(";
            if (string.IsNullOrEmpty(text) || text.Split(new[] { assign }, StringSplitOptions.None).Length != 3 ||
                !TryReplaceOnce(ref text, "#include \"../../Shaders/UTSLighting.hlsl\"", "#include \"" + UnityToonRoot + "UTSLighting.hlsl\"") ||
                !TryReplaceOnce(ref text, "o.pos.z = o.pos.z + _Offset_Z * _ClipCameraPos.z;", "") ||
                // DXC では材質の値へ代入できない。頂点の中の局所値に移す。
                !TryReplaceOnce(ref text, "_Offset_Z = _Offset_Z * -0.01;", "float omniOffsetZ = _Offset_Z * -0.01;") ||
                !TryReplaceOnce(ref text, "_Offset_Z = _Offset_Z * 0.01;", "float omniOffsetZ = _Offset_Z * 0.01;") ||
                // 代入した後の _Color は読まれない。
                !TryReplaceOnce(ref text, "_Color = _BaseColor;", "") ||
                !TryReplaceOnce(ref text, "VertexOutput vert(VertexInput v)",
                    // 透視投影の深度 A+B/z に対し、元の輪郭は B に (1+bias) を掛ける。
                    // 同じ画素の z/(1+bias) に相当する点を求めてから非線形写像を行う。
                    "float4 OmniToonOutlineProjection(out float4 outlinePositionOS, float bias, float cameraClipZ, float4 positionOS)\n" +
                    "{\n#if defined(UNITY_REVERSED_Z)\n" +
                    "    bool hasEye = OmniRadialUsesSharedUnityTransform();\n" +
                    "    float3 eyeOS = hasEye ? TransformWorldToObject(_WorldSpaceCameraPos) : 0.0;\n" +
                    // LogicalTransform の物は、CPU が高精度で求めた視点を使う。
                    "#if defined(OMNI_TOON_OUTLINE_DEPTH)\n    if (!hasEye)\n    {\n" +
                    "        float4 eyeHigh;\n        float3 eyeLow;\n        OmniRadialFacePlaneEyeObject(eyeHigh, eyeLow);\n" +
                    "        hasEye = eyeHigh.w > 0.5;\n        eyeOS = eyeHigh.xyz + eyeLow;\n    }\n#endif\n" +
                    "    if (unity_OrthoParams.w < 0.5 && hasEye &&\n" +
                    "        OmniRadialUseRigidAnchorValue() < 0.5 && OmniRadialCurveValue().y >= -0.5 && bias > -1.0 && bias != 0.0)\n" +
                    "    {\n" +
                    "        positionOS.xyz = eyeOS + (positionOS.xyz - eyeOS) / (1.0 + bias);\n" +
                    "        bias = 0.0;\n    }\n#endif\n" +
                    "    outlinePositionOS = float4(positionOS.xyz, unity_OrthoParams.w > 0.5 ? bias * cameraClipZ : 0.0);\n" +
                    "    float4 clipPosition = TransformObjectToHClip(positionOS.xyz);\n" +
                    "    clipPosition.z += bias * cameraClipZ;\n" +
                    "#if defined(OMNI_TOON_OUTLINE_DEPTH)\n" +
                    "    clipPosition = OmniFacePlaneRasterClip(OmniRadialLogicalNearRasterClip(clipPosition));\n#endif\n" +
                    "    return clipPosition;\n}\n\nVertexOutput vert(VertexInput v)") ||
                // 輪郭も色と同じ交点の深度を書く。ラスタの深度のままだと、輪郭の裏面が本体を覆う。
                text.Contains("SV_Depth") || text.Contains("TEXCOORD4") ||
                !TryReplaceOnce(ref text, "float3 bitangentDir : TEXCOORD3;",
                    "float3 bitangentDir : TEXCOORD3;\n#if defined(OMNI_TOON_OUTLINE_DEPTH)\n" +
                    "    float4 omniDepthPositionOS : TEXCOORD4;\n" +
                    "    nointerpolation float4 omniFacePosition : TEXCOORD5;\n    nointerpolation float4 omniFaceRelative : TEXCOORD6;\n" +
                    "    nointerpolation float omniDepthOffset : TEXCOORD7;\n" +
                    "    UNITY_VERTEX_INPUT_INSTANCE_ID\n#endif") ||
                !TryReplaceOnce(ref text, "VertexOutput o = (VertexOutput)0;",
                    "VertexOutput o = (VertexOutput)0;\n    float4 outlinePositionOS = 0;") ||
                !TryReplaceOnce(ref text, "return o;",
                    "\n#if defined(OMNI_TOON_OUTLINE_DEPTH)\n    UNITY_TRANSFER_INSTANCE_ID(v, o);\n" +
                    "    o.omniDepthPositionOS = OmniRadialInvariantDepthPosition(outlinePositionOS.xyz);\n" +
                    "    OmniFacePlaneVertex omniFace = OmniFacePlaneVertexValues(outlinePositionOS.xyz);\n" +
                    "    o.omniFacePosition = omniFace.positionOS;\n    o.omniFaceRelative = omniFace.relative;\n" +
                    "    o.omniDepthOffset = outlinePositionOS.w;\n#endif\n    return o;") ||
                !TryReplaceOnce(ref text, "float4 frag(VertexOutput i) : SV_Target {",
                    "float4 frag(VertexOutput i\n#if defined(OMNI_TOON_OUTLINE_DEPTH)\n    , out float omniOutputDepth : SV_Depth\n#endif\n" +
                    ") : SV_Target {\n#if defined(OMNI_TOON_OUTLINE_DEPTH)\n    UNITY_SETUP_INSTANCE_ID(i);\n" +
                    ToonFaceDepth("omniDepthPositionOS") +
                    // 平行投影では、奥行きのずらしを深度へ直接足す。
                    "    if (unity_OrthoParams.w > 0.5) omniOutputDepth = saturate(omniOutputDepth + i.omniDepthOffset);\n#endif"))
            {
                FailUnityToonDxc(result, path);
                return;
            }
            text = text.Replace(assign, "o.pos = OmniToonOutlineProjection(outlinePositionOS, omniOffsetZ, _ClipCameraPos.z, ");
            const string reason = "Project the expanded Toon outline vertices in the same space as the mesh.";
            result.Sidecars.Add(new KeyValuePair<string, string>(output, annotations == null ? text : AnnotateFork(original, text, reason)));
            result.Text = ApplyEdits(result.Text, edits);
            annotations?.Track(result.Text, "0.1.0", reason);
        }

        private static string ToonFaceDepth(string depthPosition) =>
            FaceDepth("i", "pos", depthPosition, "omniOutputDepth");

        /// <summary>DepthNormals と同じ交点から画素の深度を求める部分です。Toon の色と輪郭、改造した Lit の色で共有します。</summary>
        private static string FaceDepth(string input, string clip, string depthPosition, string output) =>
            "    if (OmniFacePlaneActive())\n    {\n" +
            "        OmniFacePlaneHit omniHit = OmniFacePlaneReadHit(\n" +
            "            " + FaceVertices(input + ".omniFacePosition") + ",\n" +
            "            " + FaceVertices(input + ".omniFaceRelative") + ",\n" +
            "            " + input + "." + clip + ");\n        if (!omniHit.valid) clip(-1.0f);\n" +
            "        " + output + " = OmniFacePlaneDepth(omniHit);\n    }\n    else\n" +
            "        " + output + " = OmniRadialResolveFragmentDepth(" + input + "." + depthPosition + ", " +
            input + "." + clip + ".z, 1.0f, true);\n";

        private static string FaceVertices(string value) =>
            "GetAttributeAtVertex(" + value + ", 0), GetAttributeAtVertex(" + value + ", 1), GetAttributeAtVertex(" + value + ", 2)";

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
                    annotations?.Track(content, "0.1.0", ShaderConversionAnnotations.RelativeIncludes);
                    if (legacyClearCoat && !TryRewriteLegacyClearCoatLighting(ref content))
                    {
                        output.FailureReason = $"The ClearCoat forward lighting contract changed in {file}.";
                        return file;
                    }
                    annotations?.Track(content, "0.1.0",
                        "Reconstruct physical lighting coordinates for the legacy Clear Coat pass.");
                    if (legacyClearCoat && !TryRewriteLegacyClearCoatDepth(ref content))
                    {
                        output.FailureReason = $"The ClearCoat forward depth contract changed in {file}.";
                        return file;
                    }
                    annotations?.Track(content, "0.1.0",
                        "Write the same fragment depth as the standard Lit pass for the legacy Clear Coat pass.");
                    result = HlslSidecarMaterializer.DestinationPathFor(file);
                    if (legacyClearCoat) output.LegacyClearCoatPasses.Add(result);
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
            annotations.Track(output, "0.1.0", reason);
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
            return TryReplaceAll(ref source, replacements);
        }

        /// <summary>
        /// 色の Pass にも、標準の Lit と同じ奥行き（SV_Depth）を画素ごとに書かせます。ラスタの奥行きのままだと、
        /// 三角形の途中で対数の奥行きがずれ、すぐ近くで重なる標準の Lit の面と前後が入れ替わります。
        /// </summary>
        private static bool TryRewriteLegacyClearCoatDepth(ref string source)
        {
            if (source.Contains("SV_Depth") || source.Contains("TEXCOORD8") || source.Contains("TEXCOORD9") ||
                source.Contains("TEXCOORD10"))
                return false;
            const string assignment = "output.positionCS = vertexInput.positionCS;";
            const string fragment = "half4 LitPassFragment(Varyings input) : SV_Target";
            const string stereo = "UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);";
            return TryReplaceAll(ref source, new[]
            {
                ("struct Varyings",
                    "#if defined(OMNI_RADIAL_VERTEX_INJECT_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED)\n" +
                    "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl") + "\"\n" +
                    "#define OMNI_LEGACY_LIT_DEPTH 1\n#endif\nstruct Varyings"),
                (": SV_POSITION;",
                    ": SV_POSITION;\n#if defined(OMNI_LEGACY_LIT_DEPTH)\n" +
                    "    float4 omniDepthPositionOS : TEXCOORD8;\n#if defined(OMNI_LEGACY_LIT_FACE_PLANE)\n" +
                    "    nointerpolation float4 omniFacePosition : TEXCOORD9;\n" +
                    "    nointerpolation float4 omniFaceRelative : TEXCOORD10;\n#endif\n#endif"),
                (assignment,
                    assignment + "\n#if defined(OMNI_LEGACY_LIT_DEPTH)\n" +
                    "    UNITY_TRANSFER_INSTANCE_ID(input, output);\n" +
                    "    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);\n" +
                    "    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);\n" +
                    "#if defined(OMNI_LEGACY_LIT_FACE_PLANE)\n" +
                    "    OmniFacePlaneVertex omniFace = OmniFacePlaneVertexValues(input.positionOS.xyz);\n" +
                    "    output.omniFacePosition = omniFace.positionOS;\n    output.omniFaceRelative = omniFace.relative;\n" +
                    "    output.positionCS = OmniFacePlaneRasterClip(output.positionCS);\n#endif\n" +
                    // 同次座標をまとめて拡縮し、模様・法線・影の位置の補間に元の透視の重みを使う。
                    "    float omniAuthoredW = TransformWorldToHClip(lightingInput.positionWS).w;\n" +
                    "    if (OmniRadialUsesSharedUnityTransform() && unity_OrthoParams.w < 0.5 &&\n" +
                    "        OmniRadialUseRigidAnchorValue() < 0.5 && OmniRadialCurveValue().y >= -0.5 &&\n" +
                    "        omniAuthoredW > 1e-6 && output.positionCS.w > 1e-6)\n    {\n" +
                    "        float omniScale = omniAuthoredW / output.positionCS.w;\n" +
                    "        output.positionCS *= omniScale;\n        output.omniDepthPositionOS *= omniScale;\n    }\n#endif"),
                (fragment,
                    "half4 LitPassFragment(Varyings input\n#if defined(OMNI_LEGACY_LIT_DEPTH)\n" +
                    "    , out float outputDepth : SV_Depth\n#endif\n) : SV_Target"),
                (stereo,
                    stereo + "\n#if defined(OMNI_LEGACY_LIT_DEPTH)\n    UNITY_SETUP_INSTANCE_ID(input);\n" +
                    "#if defined(OMNI_LEGACY_LIT_FACE_PLANE)\n" +
                    FaceDepth("input", "positionCS", "omniDepthPositionOS", "outputDepth") + "#else\n    " +
                    HlslRadialDepthRewrite.FragmentDepthAssignment + "\n#endif\n#endif"),
            });
        }

        private static bool TryReplaceAll(ref string source, (string Anchor, string Replacement)[] replacements)
        {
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

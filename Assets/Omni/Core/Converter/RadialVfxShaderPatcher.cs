using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Omni.Converter
{
    /// <summary>外部化VFX presentation shaderへRadial描画フックを冪等注入します。</summary>
    public static class RadialVfxShaderPatcher
    {
        public const int SchemaVersion = 8;
        public const string SchemaMarker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 8";
        public const string SentinelProperty = "_OmniRadialVfxPatched";
        public static readonly string InjectInclude =
            "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialVfxInject.hlsl") + "\"";
        public const string DecalOutputMarker = "#define OMNI_RADIAL_VFX_DECAL_OUTPUT 1";

        private const string LegacySchemaMarker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 1";
        private const string Schema5Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 5";
        private const string Schema6Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 6";
        private const string Schema7Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 7";
        private const string GraphVaryingsInclude =
            "#include \"Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl\"";
        private const string GraphNativeEyeDepth =
            "LinearEyeDepth(SHADERGRAPH_SAMPLE_SCENE_DEPTH(UV.xy), _ZBufferParams)";
        private static readonly Regex s_GraphEyeDepth = new Regex(
            @"void Unity_SceneDepth_Eye_(?:float|half)\([^\r\n]+\)\s*\{\s*if\s*\(unity_OrthoParams\.w == 1\.0\)\s*\{[^{}]+\}\s*else\s*\{[^{}]+\}",
            RegexOptions.CultureInvariant);
        /// <summary>VFX パッケージの共通 include（TransformPositionVFXToWorld などを定義する）。注入はこの後ろにだけ入れます。</summary>
        private const string PackageVfxCommonInclude = "com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"";
        private const string Schema4Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 4";
        private const string PreviousSchemaMarker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 3";
        private const string OlderSchemaMarker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 2";
        private const string PropertyBlock =
            "        [HideInInspector] _OmniRadialVfxPatched(\"_OmniRadialVfxPatched\", Float) = 1\n" +
            "        [HideInInspector] _RadialGlobal_UseRadialTransform(\"_RadialGlobal_UseRadialTransform\", Float) = -1\n" +
            "        [HideInInspector] _RadialGlobal_RadialTransformRelative(\"_RadialGlobal_RadialTransformRelative\", Vector) = (0, 0, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_RadialTransformExponents(\"_RadialGlobal_RadialTransformExponents\", Vector) = (0, 0, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0(\"_RadialGlobal_RadialTransformBasisRow0\", Vector) = (1, 0, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1(\"_RadialGlobal_RadialTransformBasisRow1\", Vector) = (0, 1, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2(\"_RadialGlobal_RadialTransformBasisRow2\", Vector) = (0, 0, 1, 0)\n" +
            "        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0(\"_RadialGlobal_RadialTransformNormalRow0\", Vector) = (1, 0, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1(\"_RadialGlobal_RadialTransformNormalRow1\", Vector) = (0, 1, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2(\"_RadialGlobal_RadialTransformNormalRow2\", Vector) = (0, 0, 1, 0)\n" +
            "        [HideInInspector] _RadialGlobal_PreviousRadialTransformRelative(\"_RadialGlobal_PreviousRadialTransformRelative\", Vector) = (0, 0, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_PreviousRadialTransformExponents(\"_RadialGlobal_PreviousRadialTransformExponents\", Vector) = (0, 0, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_PreviousRadialTransformBasisRow0(\"_RadialGlobal_PreviousRadialTransformBasisRow0\", Vector) = (1, 0, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_PreviousRadialTransformBasisRow1(\"_RadialGlobal_PreviousRadialTransformBasisRow1\", Vector) = (0, 1, 0, 0)\n" +
            "        [HideInInspector] _RadialGlobal_PreviousRadialTransformBasisRow2(\"_RadialGlobal_PreviousRadialTransformBasisRow2\", Vector) = (0, 0, 1, 0)\n" +
            "        [HideInInspector] _RadialGlobal_UseRigidAnchor(\"_RadialGlobal_UseRigidAnchor\", Float) = 0\n";

        public readonly struct PatchResult
        {
            internal PatchResult(string text, bool changed, bool supported, bool renderShader, string error)
            {
                Text = text;
                Changed = changed;
                Supported = supported;
                RenderShader = renderShader;
                Error = error;
            }

            public string Text { get; }
            public bool Changed { get; }
            public bool Supported { get; }
            public bool RenderShader { get; }
            public string Error { get; }
        }

        public static PatchResult Patch(string source)
        {
            if (string.IsNullOrEmpty(source))
                return new PatchResult(source, false, false, false, "VFX shader source is empty.");

            if (source.IndexOf(SchemaMarker, StringComparison.Ordinal) >= 0)
                return new PatchResult(source, false, true, IsRenderShader(source), null);

            bool renderShader = IsRenderShader(source);
            bool presentationSource = renderShader || IsPresentationCompute(source);
            if (!presentationSource)
                return new PatchResult(source, false, false, false, null);

            string cleanSource = RemovePreviousInjection(source);
            bool decalOutput = IsDecalOutput(cleanSource);
            if (!TryInjectAllVfxCommonPasses(cleanSource, decalOutput, out string patched))
            {
                return new PatchResult(source, false, false, renderShader,
                    "VFXCommon.hlsl include was not found.");
            }

            string newline = patched.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            patched = patched.Replace(
                "GetCameraRelativePositionWS(attributes.position)",
                "OmniVfxSortPositionRWS(attributes.position)");
            if (renderShader && patched.IndexOf("#define HAVE_VFX_MODIFICATION", StringComparison.Ordinal) >= 0)
                patched = InjectShaderGraphPresentation(patched, newline);

            if (renderShader && !TryAddProperties(patched, newline, out patched))
            {
                return new PatchResult(source, false, false, true,
                    "Shader Properties block could not be created.");
            }

            // 照明の約束（Fail Closed）: URP の VFX Lit を使うパスは、照明に物理 world 位置を渡す注入
            // （RadialVfxInject.hlsl の OMNI_RADIAL_VFX_PHYSICAL_LIGHTING）を含まなければなりません。含まないパスがあれば、
            // 写像後の位置で照明する恐れがあるので、パッチを当てずに理由付きで対応外にします。
            if (!TryFindLitPassWithoutInjection(patched, out string litPassError))
            {
                return new PatchResult(source, false, false, renderShader, litPassError);
            }

            return new PatchResult(patched, true, true, renderShader, null);
        }

        private static bool IsRenderShader(string source)
        {
            return source.IndexOf("Shader \"Hidden/VFX/", StringComparison.Ordinal) >= 0 ||
                source.TrimStart().StartsWith("Shader ", StringComparison.Ordinal);
        }

        private static bool IsPresentationCompute(string source)
        {
            return source.IndexOf("VFXTransformPositionWorldToCameraRelative", StringComparison.Ordinal) >= 0 ||
                source.IndexOf("VFX_DISTANCE_SORT_KEY", StringComparison.Ordinal) >= 0 ||
                source.IndexOf("VFX_DEPTH_SORT_KEY", StringComparison.Ordinal) >= 0;
        }

        private static bool IsDecalOutput(string source)
        {
            return source.IndexOf("SHADERPASS_DBUFFER_PROJECTOR", StringComparison.Ordinal) >= 0 ||
                source.IndexOf("SHADERPASS_DECAL_SCREEN_SPACE_PROJECTOR", StringComparison.Ordinal) >= 0 ||
                source.IndexOf("SHADERPASS_DECAL_GBUFFER_PROJECTOR", StringComparison.Ordinal) >= 0 ||
                source.IndexOf("DBufferProjectorVFX", StringComparison.Ordinal) >= 0;
        }

        private static string RemovePreviousInjection(string source)
        {
            return source.Replace(Schema7Marker + "\r\n", string.Empty)
                .Replace(Schema7Marker + "\n", string.Empty)
                .Replace(Schema6Marker + "\r\n", string.Empty)
                .Replace(Schema6Marker + "\n", string.Empty)
                .Replace(Schema5Marker + "\r\n", string.Empty)
                .Replace(Schema5Marker + "\n", string.Empty)
                .Replace(LegacySchemaMarker + "\r\n", string.Empty)
                .Replace(LegacySchemaMarker + "\n", string.Empty)
                .Replace(Schema4Marker + "\r\n", string.Empty)
                .Replace(Schema4Marker + "\n", string.Empty)
                .Replace(PreviousSchemaMarker + "\r\n", string.Empty)
                .Replace(PreviousSchemaMarker + "\n", string.Empty)
                .Replace(OlderSchemaMarker + "\r\n", string.Empty)
                .Replace(OlderSchemaMarker + "\n", string.Empty)
                .Replace(DecalOutputMarker + "\r\n", string.Empty)
                .Replace(DecalOutputMarker + "\n", string.Empty)
                .Replace(InjectInclude + "\r\n", string.Empty)
                .Replace(InjectInclude + "\n", string.Empty);
        }

        private static string InjectShaderGraphPresentation(string source, string newline)
        {
            // Shader Graph の VFX は VFXCommon の clip 関数を経由せず、URP の Varyings で world を直接投影します。
            // 投影の置換を Varyings に限り、同じ Graph の照明と Screen Position が参照する物理 world は保ちます。
            source = source.Replace(GraphVaryingsInclude,
                "#if defined(HAVE_VFX_MODIFICATION)" + newline +
                "#define TransformWorldToHClip(positionWS) OmniVfxGraphWorldToClip(positionWS)" + newline +
                "#endif" + newline + GraphVaryingsInclude + newline +
                "#if defined(HAVE_VFX_MODIFICATION)" + newline +
                "#undef TransformWorldToHClip" + newline + "#endif");

            // Shader Graph の関数本体は VFXCommon より前に出力されるので、深度の入口を先に宣言します。
            return s_GraphEyeDepth.Replace(source, match =>
                match.Value.IndexOf(GraphNativeEyeDepth, StringComparison.Ordinal) < 0 ? match.Value :
                "float OmniVfxGraphSceneEyeDepth(float2 uv);" + newline +
                match.Value.Replace(GraphNativeEyeDepth, "OmniVfxGraphSceneEyeDepth(UV.xy)"));
        }

        private static bool TryInjectAllVfxCommonPasses(
            string source,
            bool decalOutput,
            out string patched)
        {
            patched = source;
            // 注入シェーダーは VFX パッケージの VFXCommon.hlsl が定義する関数（TransformPositionVFXToWorld など）を使い、
            // 二重読み込みのガードで最初の1回だけが効きます。SRP（URP）の VFXCommon.hlsl はパッケージのものより先に include されるので、
            // その後ろにも入れると、まだ定義されていない関数を参照してコンパイルできませんでした（VFX Graph 17.6、2026-10-04）。
            // パッケージの VFXCommon.hlsl があればその後ろだけに、無い形のソースでは従来どおり全ての VFXCommon.hlsl の後ろに入れます。
            var includeEnds = new List<int>();
            var packageIncludeEnds = new List<int>();
            int search = 0;
            while (search < source.Length)
            {
                int index = source.IndexOf("VFXCommon.hlsl\"", search, StringComparison.Ordinal);
                if (index < 0) break;
                int lineEnd = source.IndexOf('\n', index);
                int end = lineEnd >= 0 ? lineEnd : source.Length;
                includeEnds.Add(end);
                int lineStart = source.LastIndexOf('\n', index) + 1;
                if (source.IndexOf(PackageVfxCommonInclude, lineStart, end - lineStart, StringComparison.Ordinal) >= 0)
                {
                    packageIncludeEnds.Add(end);
                }
                search = index + 1;
            }
            if (packageIncludeEnds.Count > 0) includeEnds = packageIncludeEnds;

            if (includeEnds.Count == 0) return false;
            string newline = source.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            for (int i = includeEnds.Count - 1; i >= 0; i--)
            {
                string injection = newline +
                    (i == 0 ? SchemaMarker + newline : string.Empty) +
                    (decalOutput ? DecalOutputMarker + newline : string.Empty) +
                    InjectInclude;
                patched = patched.Insert(includeEnds[i], injection);
            }
            return true;
        }

        /// <summary>URP の VFX Lit を使うことを示す文字列（生成されたソースの include と関数）。</summary>
        internal static readonly string[] LitPassMarkers =
        {
            "VFXLitPixelOutput.hlsl",
            "VFXLit.hlsl",
            "VFXGetInputData(",
        };

        /// <summary>HLSL のプログラムの区切りごとに、Lit を使うのに注入が無いものを探します（見つからなければ true）。</summary>
        internal static bool TryFindLitPassWithoutInjection(string source, out string error)
        {
            error = null;
            int search = 0;
            int passIndex = 0;
            while (true)
            {
                int begin = source.IndexOf("HLSLPROGRAM", search, StringComparison.Ordinal);
                if (begin < 0) break;
                int end = source.IndexOf("ENDHLSL", begin, StringComparison.Ordinal);
                if (end < 0) end = source.Length;
                string block = source.Substring(begin, end - begin);
                bool lit = false;
                foreach (string marker in LitPassMarkers)
                {
                    if (block.IndexOf(marker, StringComparison.Ordinal) >= 0) { lit = true; break; }
                }
                // 注入が HLSLINCLUDE（全パス共通）にある形も認めます。
                if (lit && block.IndexOf(InjectInclude, StringComparison.Ordinal) < 0 &&
                    !HasSharedInjection(source, begin))
                {
                    error = "VFX Lit pass " + passIndex + " has no Radial physical-lighting injection " +
                        "(RadialVfxInject.hlsl / OMNI_RADIAL_VFX_PHYSICAL_LIGHTING); it would light from the mapped raster position.";
                    return false;
                }
                passIndex++;
                search = end;
            }
            return true;
        }

        private static bool HasSharedInjection(string source, int passBegin)
        {
            int include = source.LastIndexOf("HLSLINCLUDE", passBegin, StringComparison.Ordinal);
            if (include < 0) return false;
            int end = source.IndexOf("ENDHLSL", include, StringComparison.Ordinal);
            return end > include && end < passBegin &&
                source.IndexOf(InjectInclude, include, end - include, StringComparison.Ordinal) >= 0;
        }

        private static bool TryAddProperties(string source, string newline, out string patched)
        {
            patched = source;
            if (source.IndexOf(SentinelProperty, StringComparison.Ordinal) >= 0) return true;

            int properties = FindPropertiesBlock(source);
            if (properties >= 0)
            {
                int open = source.IndexOf('{', properties);
                if (open < 0) return false;
                patched = source.Insert(open + 1, newline + PropertyBlock.Replace("\n", newline));
                return true;
            }

            int shader = source.IndexOf("Shader", StringComparison.Ordinal);
            int shaderOpen = shader >= 0 ? source.IndexOf('{', shader) : -1;
            if (shaderOpen < 0) return false;
            string block = newline + "    Properties" + newline + "    {" + newline +
                PropertyBlock.Replace("\n", newline) + "    }" + newline;
            patched = source.Insert(shaderOpen + 1, block);
            return true;
        }

        private static int FindPropertiesBlock(string source)
        {
            int lineStart = 0;
            while (lineStart < source.Length)
            {
                int lineEnd = source.IndexOf('\n', lineStart);
                if (lineEnd < 0) lineEnd = source.Length;
                string line = source.Substring(lineStart, lineEnd - lineStart).Trim();
                if (line.StartsWith("Properties", StringComparison.Ordinal))
                {
                    string suffix = line.Substring("Properties".Length).TrimStart();
                    if (suffix.Length == 0 || suffix[0] == '{') return lineStart;
                }

                lineStart = lineEnd + 1;
            }

            return -1;
        }
    }
}

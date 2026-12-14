using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Omni.Converter
{
    /// <summary>外部化VFX presentation shaderへRadial描画フックを冪等注入します。</summary>
    public static class RadialVfxShaderPatcher
    {
        public const int SchemaVersion = 12;
        public const string SchemaMarker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 12";
        public const string SentinelProperty = "_OmniRadialVfxPatched";
        public static readonly string InjectInclude =
            "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialVfxInject.hlsl") + "\"";
        public const string DecalOutputMarker = "#define OMNI_RADIAL_VFX_DECAL_OUTPUT 1";

        private const string LegacySchemaMarker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 1";
        private const string Schema5Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 5";
        private const string Schema6Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 6";
        private const string Schema7Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 7";
        private const string Schema8Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 8";
        private const string Schema9Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 9";
        private const string Schema10Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 10";
        private const string Schema11Marker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 11";
        private const string PhysicalDepthSemantic = "OMNIVFXPHYSICALDEPTH0";
        private const string DepthExponentSemantic = "OMNIVFXDEPTHEXPONENT0";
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

        public static PatchResult Patch(string source) => Patch(source, false);

        internal static PatchResult Patch(string source, bool layeredCutout)
        {
            if (string.IsNullOrEmpty(source))
                return new PatchResult(source, false, false, false, "VFX shader source is empty.");

            if (source.IndexOf(SchemaMarker, StringComparison.Ordinal) >= 0)
                return new PatchResult(source, false, true, IsRenderShader(source), null);

            if (source.IndexOf(Schema11Marker, StringComparison.Ordinal) >= 0)
                return MigrateParticleDepthSemantics(source);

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
                patched = InjectShaderGraphPresentation(patched, newline, layeredCutout && IsCutoutGraph(patched));
            else if (renderShader && !decalOutput)
            {
                if (layeredCutout && IsCutoutQuad(patched))
                {
                    if (!TryInjectCutoutDepth(patched, newline, out patched))
                        return new PatchResult(source, false, false, true,
                            "VFX cutout camera passes cannot share fragment depth with this generated layout.");
                }
                else if (!TryInjectCameraFragmentDepth(patched, newline, out patched, out string depthError))
                {
                    return new PatchResult(source, false, false, true, depthError);
                }
            }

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
                source.IndexOf("DBufferProjectorVFX", StringComparison.Ordinal) >= 0 ||
                source.IndexOf("worldToDecal0", StringComparison.Ordinal) >= 0;
        }

        private static string RemovePreviousInjection(string source)
        {
            bool schema10 = source.IndexOf(Schema10Marker, StringComparison.Ordinal) >= 0;
            if (schema10 || source.IndexOf(Schema9Marker, StringComparison.Ordinal) >= 0)
            {
                string newline = source.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
                source = source.Replace("OmniVfxGraphCutoutToClip(positionWS)", "OmniVfxGraphWorldToClip(positionWS)")
                    .Replace("OmniVfxCutoutToClip(vPos)", "TransformPositionVFXToClip(vPos)")
                    .Replace(newline + "                float4 omniPhysical : TEXCOORD15;", string.Empty)
                    .Replace(newline + "                o.omniPhysical = OmniVfxPhysicalInterpolator(vPos, o.VFX_VARYING_POSCS.w);", string.Empty)
                    .Replace(", out float omniDepth : SV_Depth", string.Empty)
                    .Replace(newline + "                omniDepth = OmniVfxFragmentDepth(i.omniPhysical, i.VFX_VARYING_POSCS.z);", string.Empty)
                    .Replace("outDepthColor = omniDepth;", "outDepthColor = i.VFX_VARYING_POSCS.z;")
                    .Replace("dummy = float4(omniDepth,", "dummy = float4(i.VFX_VARYING_POSCS.z,");
                if (schema10)
                    source = source.Replace(newline + "    float4 omniPhysicalDepth : TEXCOORD15;", string.Empty)
                        .Replace(newline + "    o.omniPhysicalDepth = OmniVfxPhysicalDepthVarying(vPos, o.VFX_VARYING_POSCS.w);", string.Empty)
                        .Replace(newline + "    omniDepth = i.VFX_VARYING_POSCS.z;", string.Empty)
                        .Replace(newline + "    omniDepth = OmniVfxResolveFragmentDepth(i.omniPhysicalDepth, i.VFX_VARYING_POSCS.z);", string.Empty);
            }
            return source.Replace(Schema10Marker + "\r\n", string.Empty)
                .Replace(Schema10Marker + "\n", string.Empty)
                .Replace(Schema9Marker + "\r\n", string.Empty)
                .Replace(Schema9Marker + "\n", string.Empty)
                .Replace(Schema8Marker + "\r\n", string.Empty)
                .Replace(Schema8Marker + "\n", string.Empty)
                .Replace(Schema7Marker + "\r\n", string.Empty)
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
                // VFX の生成物には LF と CRLF が混在する。注入時に足した先頭側の改行だけを戻す。
                .Replace("\r\n" + InjectInclude, string.Empty)
                .Replace("\n" + InjectInclude, string.Empty);
        }

        internal static bool IsCutoutQuad(string source) =>
            source.Contains("#define VFX_PRIMITIVE_QUAD 1") && source.Contains("#define USE_ALPHA_TEST 1") &&
            source.Contains("#define USE_FLIPBOOK 1") && !source.Contains("#define USE_FLIPBOOK_INTERPOLATION 1") &&
            !source.Contains("#define HAS_STRIPS 1") && source.Contains("\"RenderType\"=\"Opaque\"") &&
            source.Contains("\"UniversalForwardOnly\"") && source.Contains("ZWrite On") && source.Contains("ZTest LEqual");

        internal static bool IsCutoutGraph(string source) =>
            source.Contains("#define HAVE_VFX_MODIFICATION") && source.Contains("#define _ALPHATEST_ON 1") &&
            source.Contains("\"RenderType\"=\"Opaque\"") && source.Contains("#define SHADERPASS SHADERPASS_UNLIT") &&
            source.Contains("#define VARYINGS_NEED_TEXCOORD0") && !source.Contains("#define HAS_STRIPS 1") &&
            source.Contains("ZWrite On") && source.Contains("ZTest LEqual");

        // 同じ面の頂点でも距離の圧縮率は異なる。深度の比較に使う全パスを同時に更新する。
        private static bool TryInjectCutoutDepth(string source, string newline, out string patched)
        {
            patched = source;
            string[] passes = Regex.Split(source, @"(?m)(?=^[ \t]*Pass\s*\{)");
            if (!passes[0].Contains("ZWrite On") || !passes[0].Contains("ZTest LEqual"))
                return true;

            const string position = "float4 pos : SV_POSITION;";
            const string project = "o.VFX_VARYING_POSCS = TransformPositionVFXToClip(vPos);";
            const string stereo = "UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);";
            const string parameter = ", out float omniDepth : SV_Depth";
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < passes.Length; ++i)
            {
                string pass = passes[i];
                Match camera = Regex.Match(pass, @"""LightMode""\s*=\s*""(DepthOnly|DepthNormalsOnly|UniversalForwardOnly)""");
                if (!camera.Success) continue;
                string mode = camera.Groups[1].Value;
                if (!seen.Add(mode) || pass.Contains("SV_Depth") || pass.Contains("TEXCOORD15") ||
                    pass.Contains("ZWrite Off") || !pass.Contains(InjectInclude) ||
                    !Unique(position) || !Unique(project) || !Unique(stereo))
                    return false;

                // 深度パスの末尾の引数は #if で変わるので、先頭の固定引数の直後に追加する。
                const string firstArgument = "frag(ps_input i";
                if (!Unique(firstArgument)) return false;
                passes[i] = pass.Replace(position, position + newline + "                float4 omniPhysical : TEXCOORD15;")
                    .Replace(project, "o.VFX_VARYING_POSCS = OmniVfxCutoutToClip(vPos);" + newline +
                        "                o.omniPhysical = OmniVfxPhysicalInterpolator(vPos, o.VFX_VARYING_POSCS.w);")
                    .Replace(firstArgument, firstArgument + parameter)
                    .Replace(stereo, stereo + newline +
                        "                omniDepth = OmniVfxFragmentDepth(i.omniPhysical, i.VFX_VARYING_POSCS.z);")
                    .Replace("outDepthColor = i.VFX_VARYING_POSCS.z;", "outDepthColor = omniDepth;")
                    .Replace("dummy = float4(i.VFX_VARYING_POSCS.z,", "dummy = float4(omniDepth,");

                bool Unique(string token) => pass.IndexOf(token, StringComparison.Ordinal) >= 0 &&
                    pass.IndexOf(token, StringComparison.Ordinal) == pass.LastIndexOf(token, StringComparison.Ordinal);
            }
            if (seen.Count != 3) return false;
            patched = string.Concat(passes);
            return true;
        }

        private static readonly Regex s_CameraDepthPass = new Regex(
            @"""LightMode""\s*=\s*""(?<mode>UniversalForwardOnly|UniversalForward|UniversalGBuffer|Universal2D|DepthOnly|DepthNormalsOnly|DepthNormals)""",
            RegexOptions.CultureInvariant);
        private static readonly Regex s_PlanarPrimitive = new Regex(
            @"(?m)^[ \t]*#define\s+VFX_PRIMITIVE_(?:TRIANGLE|QUAD|OCTAGON)\s+1\b", RegexOptions.CultureInvariant);
        private static readonly Regex s_PlanarVertex = new Regex(
            @"\bo\.VFX_VARYING_POSCS\s*=\s*TransformPositionVFXToClip\(vPos\);", RegexOptions.CultureInvariant);
        private static readonly Regex s_MeshVertex = new Regex(
            @"\bfloat4\s+csPos\s*=\s*TransformPositionVFXToClip\(vPos\);\s*o\.VFX_VARYING_POSCS\s*=\s*csPos;",
            RegexOptions.CultureInvariant);
        private static readonly Regex s_DepthPayload = new Regex(@"\bstruct\s+ps_input\s*\{", RegexOptions.CultureInvariant);
        private static readonly Regex s_DepthFragment = new Regex(
            @"(?<entry>\b\w+\s+frag\(\s*ps_input\s+i\b)(?<parameters>[^{}]*?)(?<body>\)\s*(?::\s*SV_Target0?\s*)?\{)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex s_DepthConflict = new Regex(
            @"\b(?:SV_Depth(?:GreaterEqual|LessEqual)?|" + PhysicalDepthSemantic + "|" + DepthExponentSemantic + @")\b",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private static PatchResult MigrateParticleDepthSemantics(string source)
        {
            const string oldPhysical = "float4 omniPhysicalDepth : TEXCOORD15;";
            const string oldExponent = "nointerpolation float omniDepthExponent : TEXCOORD14;";
            bool render = IsRenderShader(source);
            if ((source.Contains(oldPhysical) || source.Contains(oldExponent)) &&
                Regex.IsMatch(source, @"\b(?:" + PhysicalDepthSemantic + "|" + DepthExponentSemantic + @")\b",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
                return new PatchResult(source, false, false, render,
                    "VFX schema 11 migration requires unused Omni fragment depth semantics.");

            string migrated = source.Replace(oldPhysical, "float4 omniPhysicalDepth : " + PhysicalDepthSemantic + ";")
                .Replace(oldExponent, "nointerpolation float omniDepthExponent : " + DepthExponentSemantic + ";")
                .Replace(Schema11Marker, SchemaMarker);
            return new PatchResult(migrated, true, true, render, null);
        }

        private static bool TryInjectCameraFragmentDepth(string source, string newline, out string patched, out string error)
        {
            patched = source;
            error = null;
            bool planar = s_PlanarPrimitive.IsMatch(source);
            bool mesh = s_MeshVertex.IsMatch(source);
            if (!planar && !mesh) return true;

            string[] passes = Regex.Split(source, @"(?m)(?=^[ \t]*Pass\s*\{)");
            const string stereo = "UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);";
            for (int index = 1; index < passes.Length; index++)
            {
                string pass = passes[index];
                Match camera = s_CameraDepthPass.Match(pass);
                if (!camera.Success) continue;

                Regex vertex = s_MeshVertex.IsMatch(pass) ? s_MeshVertex : s_PlanarVertex;
                int setup = pass.IndexOf(stereo, StringComparison.Ordinal);
                if (s_DepthConflict.IsMatch(passes[0]) || s_DepthConflict.IsMatch(pass) ||
                    !pass.Contains(InjectInclude) || s_DepthPayload.Matches(pass).Count != 1 ||
                    vertex.Matches(pass).Count != 1 || s_DepthFragment.Matches(pass).Count != 1 ||
                    setup < 0 || setup != pass.LastIndexOf(stereo, StringComparison.Ordinal))
                {
                    error = $"VFX pass {camera.Groups["mode"].Value}: fragment depth requires a unique vertex and fragment layout and free depth and varying semantics.";
                    return false;
                }

                pass = s_DepthPayload.Replace(pass, "$0" + newline +
                    "    float4 omniPhysicalDepth : " + PhysicalDepthSemantic + ";" + newline +
                    "    nointerpolation float omniDepthExponent : " + DepthExponentSemantic + ";");
                pass = vertex.Replace(pass, "$0" + newline +
                    "    o.omniPhysicalDepth = OmniVfxPhysicalDepthVarying(vPos, o.VFX_VARYING_POSCS.w, o.omniDepthExponent);");
                // 深度パスの末尾の引数はプリプロセッサで変わる。先頭に追加し、どの return にも初期値を渡す。
                pass = s_DepthFragment.Replace(pass, "${entry}, out float omniDepth : SV_Depth${parameters}${body}" + newline +
                    "    omniDepth = i.VFX_VARYING_POSCS.z;");
                passes[index] = pass.Replace(stereo, stereo + newline +
                        "    omniDepth = OmniVfxResolveFragmentDepth(i.omniPhysicalDepth, i.omniDepthExponent, i.VFX_VARYING_POSCS.z);")
                    .Replace("outDepthColor = i.VFX_VARYING_POSCS.z;", "outDepthColor = omniDepth;")
                    .Replace("dummy = float4(i.VFX_VARYING_POSCS.z,", "dummy = float4(omniDepth,");
            }

            patched = string.Concat(passes);
            return true;
        }

        private static string InjectShaderGraphPresentation(string source, string newline, bool layeredCutout)
        {
            // Shader Graph の VFX は VFXCommon の clip 関数を経由せず、URP の Varyings で world を直接投影します。
            // 投影の置換を Varyings に限り、同じ Graph の照明と Screen Position が参照する物理 world は保ちます。
            string projection = "#if defined(HAVE_VFX_MODIFICATION)" + newline +
                "#define TransformWorldToHClip(positionWS) OmniVfxGraphWorldToClip(positionWS)" + newline +
                "#endif" + newline + GraphVaryingsInclude + newline +
                "#if defined(HAVE_VFX_MODIFICATION)" + newline +
                "#undef TransformWorldToHClip" + newline + "#endif";
            source = source.Replace(projection, GraphVaryingsInclude).Replace(GraphVaryingsInclude, projection);
            if (layeredCutout)
            {
                string[] passes = Regex.Split(source, @"(?m)(?=^[ \t]*Pass\s*\{)");
                for (int i = 1; i < passes.Length; ++i)
                {
                    string pass = passes[i];
                    if (pass.Contains("ZWrite On") && pass.Contains("ZTest LEqual") &&
                        pass.Contains("#define _ALPHATEST_ON 1") && pass.Contains("#define VARYINGS_NEED_TEXCOORD0") &&
                        Regex.IsMatch(pass, @"#define SHADERPASS SHADERPASS_(UNLIT|DEPTHONLY|DEPTHNORMALSONLY|GBUFFER)\b"))
                        passes[i] = pass.Replace("OmniVfxGraphWorldToClip(positionWS)", "OmniVfxGraphCutoutToClip(positionWS)");
                }
                source = string.Concat(passes);
            }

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
                if (end > index && source[end - 1] == '\r') --end;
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

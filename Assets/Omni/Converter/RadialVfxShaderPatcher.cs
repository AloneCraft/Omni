using System;
using System.Collections.Generic;

namespace Omni.Converter
{
    /// <summary>外部化VFX presentation shaderへRadial描画フックを冪等注入します。</summary>
    public static class RadialVfxShaderPatcher
    {
        public const int SchemaVersion = 3;
        public const string SchemaMarker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 3";
        public const string SentinelProperty = "_OmniRadialVfxPatched";
        public const string InjectInclude =
            "#include \"Assets/Omni/Runtime/Sharders/RadialVfxInject.hlsl\"";

        private const string LegacySchemaMarker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 1";
        private const string PreviousSchemaMarker = "// OMNI_RADIAL_VFX_PATCH_SCHEMA 2";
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
            if (!TryInjectAllVfxCommonPasses(cleanSource, out string patched))
            {
                return new PatchResult(source, false, false, renderShader,
                    "VFXCommon.hlsl include was not found.");
            }

            string newline = patched.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            patched = patched.Replace(
                "GetCameraRelativePositionWS(attributes.position)",
                "OmniVfxWorldToCameraRelative(attributes.position)");

            if (renderShader && !TryAddProperties(patched, newline, out patched))
            {
                return new PatchResult(source, false, false, true,
                    "Shader Properties block could not be created.");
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

        private static string RemovePreviousInjection(string source)
        {
            return source.Replace(LegacySchemaMarker + "\r\n", string.Empty)
                .Replace(LegacySchemaMarker + "\n", string.Empty)
                .Replace(PreviousSchemaMarker + "\r\n", string.Empty)
                .Replace(PreviousSchemaMarker + "\n", string.Empty)
                .Replace(InjectInclude + "\r\n", string.Empty)
                .Replace(InjectInclude + "\n", string.Empty);
        }

        private static bool TryInjectAllVfxCommonPasses(string source, out string patched)
        {
            patched = source;
            var includeEnds = new List<int>();
            int search = 0;
            while (search < source.Length)
            {
                int index = source.IndexOf("VFXCommon.hlsl\"", search, StringComparison.Ordinal);
                if (index < 0) break;
                int lineEnd = source.IndexOf('\n', index);
                includeEnds.Add(lineEnd >= 0 ? lineEnd : source.Length);
                search = index + 1;
            }

            if (includeEnds.Count == 0) return false;
            string newline = source.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            for (int i = includeEnds.Count - 1; i >= 0; i--)
            {
                string injection = newline +
                    (i == 0 ? SchemaMarker + newline : string.Empty) + InjectInclude;
                patched = patched.Insert(includeEnds[i], injection);
            }
            return true;
        }

        private static bool TryAddProperties(string source, string newline, out string patched)
        {
            patched = source;
            if (source.IndexOf(SentinelProperty, StringComparison.Ordinal) >= 0) return true;

            int properties = source.IndexOf("Properties", StringComparison.Ordinal);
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
    }
}

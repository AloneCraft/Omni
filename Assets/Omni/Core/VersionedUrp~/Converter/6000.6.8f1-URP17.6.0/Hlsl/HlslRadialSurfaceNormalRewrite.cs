using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// URP の Forward／DepthNormals が運ぶ物理法線・接線・視線の補間を、
    /// 既存の深度同次重みへ揃えます。診断候補であり共有ソースへ未適用です。
    /// </summary>
    internal static class HlslRadialSurfaceNormalRewrite
    {
        /// <summary>深度契約適用済みの URP sidecar を補正し、未知の形状は失敗にします。</summary>
        internal static HlslSidecarMaterializer.MaterializeResult Apply(string source, string path)
        {
            string name = path.Replace('\\', '/');
            bool litForward = name.EndsWith("/LitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase);
            bool litDepth = name.EndsWith("/LitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase);
            bool simpleForward = name.EndsWith("/SimpleLitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase);
            bool simpleDepth = name.EndsWith("/SimpleLitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase);
            bool bakedForward = name.EndsWith("/BakedLitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase);
            bool bakedDepth = name.EndsWith("/BakedLitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase);
            bool unlitDepth = name.EndsWith("/UnlitDepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase);
            bool commonDepth = name.EndsWith("/Shaders/DepthNormalsPass.hlsl", StringComparison.OrdinalIgnoreCase);
            if (!litForward && !litDepth && !simpleForward && !simpleDepth &&
                !bakedForward && !bakedDepth && !unlitDepth && !commonDepth)
                return new() { Text = source };

            // 原因切り分け用の狭い候補では、packaging script がこの1行を挿入します。
            if (!unlitDepth) return new() { Text = source };

            var fields = new List<(string field, string condition)>
            {
                ("normalWS.xyz", null),
            };
            if (litForward || litDepth)
            {
                // tangent.w は符号なので倍率を掛けません。viewDirTS は物理属性です。
                fields.Add(("tangentWS.xyz", "defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR)"));
                fields.Add(("viewDirTS", "defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)"));
                if (litDepth) fields.Add(("viewDirWS", null));
            }
            else if (simpleForward || simpleDepth)
            {
                // SimpleLit の normal/tangent/bitangent.w は viewDir の各成分です。
                fields.Add(("normalWS.w", "defined(_NORMALMAP)"));
                fields.Add(("tangentWS", "defined(_NORMALMAP)"));
                fields.Add(("bitangentWS", "defined(_NORMALMAP)"));
            }
            else if (bakedForward || bakedDepth)
            {
                fields.Add(("tangentWS.xyz", "defined(_NORMALMAP)"));
                if (bakedForward)
                    fields.Add(("viewDirWS", "defined(DEBUG_DISPLAY) || defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2)"));
            }

            string vertex = "\n    // Omni physical normal interpolation: pack\n";
            string fragment = "\n    // Omni physical normal interpolation: unpack\n";
            foreach ((string field, string condition) in fields)
            {
                string fieldName = field.Split('.')[0];
                if (!Regex.IsMatch(source, @"\b(?:float|half|real)[34]\s+" + fieldName + @"\s*:"))
                    return Fail("Missing physical varying declaration: " + fieldName);
                string before = condition == null ? string.Empty : "#if " + condition + "\n";
                string after = condition == null ? string.Empty : "#endif\n";
                vertex += before + "    output." + field + " *= output.omniDepthPositionOS.w;\n" + after;
                fragment += before + "    input." + field + " /= max(input.omniDepthPositionOS.w, 1.0e-30f);\n" + after;
            }

            const string marker = "// Omni physical normal interpolation:";
            if (source.Contains(marker, StringComparison.Ordinal))
            {
                return Count(source, vertex) == 1 && Count(source, fragment) == 1 && Count(source, marker) == 2
                    ? new() { Text = source }
                    : Fail("Partial physical normal interpolation contract.");
            }

            const string fragmentAnchor = HlslRadialDepthRewrite.FragmentDepthAssignment;
            MatchCollection vertexAnchors = Regex.Matches(source,
                @"output\.omniDepthPositionOS = OmniRadialInvariantDepthPosition\([^;\r\n]+\);");
            if (vertexAnchors.Count != 1 || Count(source, fragmentAnchor) != 1)
                return Fail("Missing or ambiguous Radial depth transport anchors.");
            string vertexAnchor = vertexAnchors[0].Value;
            return new()
            {
                Text = source.Replace(vertexAnchor, vertexAnchor + vertex)
                    .Replace(fragmentAnchor, fragmentAnchor + fragment),
            };
        }

        private static int Count(string source, string value) =>
            source.Split(new[] { value }, StringSplitOptions.None).Length - 1;

        private static HlslSidecarMaterializer.MaterializeResult Fail(string reason) =>
            new() { Failed = true, FailureReason = "Radial physical normal rewrite: " + reason };
    }
}

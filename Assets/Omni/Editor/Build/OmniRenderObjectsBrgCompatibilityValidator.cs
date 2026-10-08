using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Build
{
    /// <summary>Render Objects の override pass が Scene BRG と共有できるかを表します。</summary>
    internal enum OmniBrgOverrideCompatibility : byte
    {
        Compatible = 0,
        Incompatible = 1,
        Unknown = 2,
    }

    /// <summary>
    /// URP Render Objects の override Material／Shader が DOTS instance と Omni Radial
    /// 投影契約を満たすことを、Editor 有効化・Build・EditMode test で共有検証します。
    /// </summary>
    internal static class OmniRenderObjectsBrgCompatibilityValidator
    {
        private const string OptionalDotsPragma =
            "#pragma multi_compile _ DOTS_INSTANCING_ON";
        private const string RequiredDotsPragma =
            "#pragma multi_compile DOTS_INSTANCING_ON";
        private static readonly string RadialInjectPath =
            OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl");
        private static readonly string[] ProductRendererRoots =
        {
            "Assets/Settings/",
            OmniProductPaths.Combine("Verification/Settings/"),
        };

        /// <summary>現在の URP Asset が保持する全 RendererData を、Radial 投影まで要求して検証します（Build 用）。</summary>
        internal static bool TryValidateActiveRendererData(out string reason) =>
            TryValidateActiveRendererData(true, out reason);

        /// <summary>
        /// 現在の URP Asset が保持する全 RendererData を検証します。
        /// <paramref name="requireRadialProjection"/> が false なら、上書き Pass には BRG の instance を読めること
        /// （DOTS instancing）だけを要求します。RadialCamera が無い Scene では Radial 投影を使わないためです。
        /// </summary>
        internal static bool TryValidateActiveRendererData(bool requireRadialProjection, out string reason)
        {
            reason = string.Empty;
            UniversalRenderPipelineAsset pipeline =
                GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline == null)
            {
                reason = "Current render pipeline is not URP.";
                return false;
            }

            ReadOnlySpan<ScriptableRendererData> rendererDataList = pipeline.rendererDataList;
            for (int index = 0; index < rendererDataList.Length; index++)
            {
                if (rendererDataList[index] is UniversalRendererData rendererData &&
                    !TryValidateRendererData(rendererData, requireRadialProjection, out reason))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>販売物が所有する PC／Mobile RendererData を静的監査します。</summary>
        internal static bool TryValidateProductRendererAssets(out string reason)
        {
            reason = string.Empty;
            string[] guids = AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets" });
            Array.Sort(guids, StringComparer.Ordinal);
            for (int index = 0; index < guids.Length; index++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[index]);
                if (!IsProductRendererPath(path))
                {
                    continue;
                }

                UniversalRendererData rendererData =
                    AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (rendererData != null && !TryValidateRendererData(rendererData, out reason))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>一つの RendererData に含まれる有効な Render Objects を、Radial 投影まで要求して検証します。</summary>
        internal static bool TryValidateRendererData(
            UniversalRendererData rendererData,
            out string reason) => TryValidateRendererData(rendererData, true, out reason);

        /// <summary>一つの RendererData に含まれる有効な Render Objects を検証します。</summary>
        internal static bool TryValidateRendererData(
            UniversalRendererData rendererData,
            bool requireRadialProjection,
            out string reason)
        {
            reason = string.Empty;
            if (rendererData == null)
            {
                reason = "RendererData is null.";
                return false;
            }

            IReadOnlyList<ScriptableRendererFeature> features = rendererData.rendererFeatures;
            for (int index = 0; index < features.Count; index++)
            {
                if (features[index] is not RenderObjects renderObjects ||
                    !renderObjects.isActive ||
                    renderObjects.settings == null ||
                    renderObjects.settings.filterSettings == null ||
                    renderObjects.settings.filterSettings.LayerMask.value == 0)
                {
                    continue;
                }

                RenderObjects.RenderObjectsSettings settings = renderObjects.settings;
                Shader shader;
                int passIndex;
                string materialPath;
                switch (settings.overrideMode)
                {
                    case RenderObjects.RenderObjectsSettings.OverrideMaterialMode.None:
                        continue;
                    case RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Material:
                        if (settings.overrideMaterial == null)
                        {
                            continue;
                        }
                        shader = settings.overrideMaterial.shader;
                        passIndex = settings.overrideMaterialPassIndex;
                        materialPath = AssetDatabase.GetAssetPath(settings.overrideMaterial);
                        break;
                    case RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Shader:
                        if (settings.overrideShader == null)
                        {
                            continue;
                        }
                        shader = settings.overrideShader;
                        passIndex = settings.overrideShaderPassIndex;
                        materialPath = "<override-shader>";
                        break;
                    default:
                        reason = FormatReason(
                            rendererData, renderObjects, null, -1, "<unknown>",
                            settings.filterSettings.LayerMask,
                            OmniBrgOverrideCompatibility.Unknown,
                            "URP returned an unknown override mode.");
                        return false;
                }

                OmniBrgOverrideCompatibility compatibility =
                    ValidateShader(shader, passIndex, requireRadialProjection, out string detail);
                if (compatibility == OmniBrgOverrideCompatibility.Compatible)
                {
                    continue;
                }

                reason = FormatReason(
                    rendererData, renderObjects, shader, passIndex, materialPath,
                    settings.filterSettings.LayerMask, compatibility, detail);
                return false;
            }

            return true;
        }

        internal static OmniBrgOverrideCompatibility ValidateSourceForTests(
            string source,
            out string reason) => ValidateSource(source, true, out reason);

        internal static OmniBrgOverrideCompatibility ValidateSourceForTests(
            string source,
            bool requireRadialProjection,
            out string reason) => ValidateSource(source, requireRadialProjection, out reason);

        private static OmniBrgOverrideCompatibility ValidateShader(
            Shader shader,
            int passIndex,
            bool requireRadialProjection,
            out string reason)
        {
            reason = string.Empty;
            if (shader == null)
            {
                reason = "Override shader is null.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }
            // URP用SubShaderのPass数で判定します。Shader.passCountは、URPが描画する前は代替SubShaderの数です。
            int passCount = Omni.Converter.OmniUrpSubshader.PassNames(shader).Length;
            if (passIndex < 0 || passIndex >= passCount)
            {
                reason = $"Pass index {passIndex} is outside 0..{passCount - 1}.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }
            if (ShaderUtil.ShaderHasError(shader))
            {
                reason = "Shader has compile errors.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }

            string path = AssetDatabase.GetAssetPath(shader);
            if (!string.IsNullOrWhiteSpace(path) &&
                path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                return ValidateShaderGraph(shader, passIndex, requireRadialProjection, out reason);
            }
            if (string.IsNullOrWhiteSpace(path) ||
                !path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                reason = "Only source-backed .shader or Radial Shader Graph override passes can be proven BRG-compatible.";
                return OmniBrgOverrideCompatibility.Unknown;
            }
            if (!TryReadSourceClosure(path, out string source, out reason))
            {
                return OmniBrgOverrideCompatibility.Unknown;
            }

            return ValidateSource(source, requireRadialProjection, out reason);
        }

        /// <summary>
        /// Shader Graph の override pass を、Scene BRG の sidecar と同じ基準で判定します。
        /// sidecar は Radial 化した Shader Graph を複製せずそのまま描きます（Shader Graph の importer が
        /// DOTS instancing の variant を作るため。RadialSceneBrgEditorIntegration.TryPlanBrgShader）。
        /// override pass も同じ Graph なら BRG の instance と Radial 投影を読めます。ソースを文字列で読めない代わりに、
        /// Radial 契約の宣言と、その pass の vertex program が DOTS_INSTANCING_ON を持つことを確かめます。
        /// </summary>
        internal static OmniBrgOverrideCompatibility ValidateShaderGraph(
            Shader shader,
            int passIndex,
            out string reason) => ValidateShaderGraph(shader, passIndex, true, out reason);

        /// <summary>
        /// <paramref name="requireRadialProjection"/> が false なら Radial 契約を要求せず、
        /// DOTS instancing の variant だけを確かめます。
        /// </summary>
        internal static OmniBrgOverrideCompatibility ValidateShaderGraph(
            Shader shader,
            int passIndex,
            bool requireRadialProjection,
            out string reason)
        {
            if (requireRadialProjection && !Omni.RadialMaterialContract.DeclaresRadialTransform(shader))
            {
                reason = "Shader Graph override is not converted to Radial. Switch the loaded Scenes to " +
                    "Radial rendering so that the override Material is converted.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }
            if (!shader.isSupported)
            {
                reason = "Shader Graph is not supported on this platform.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }
            if (!Omni.Converter.OmniUrpSubshader.TryGetIndex(shader, out int subshaderIndex))
            {
                reason = "URP SubShader was not found.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }

            ShaderData.Pass pass = ShaderUtil.GetShaderData(shader).GetSubshader(subshaderIndex).GetPass(passIndex);
            if (!pass.HasShaderStage(UnityEditor.Rendering.ShaderType.Vertex))
            {
                reason = "Override pass has no vertex program.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }

            var id = new PassIdentifier((uint)subshaderIndex, (uint)passIndex);
            foreach (LocalKeyword keyword in ShaderUtil.GetPassKeywords(shader, in id, UnityEditor.Rendering.ShaderType.Vertex))
            {
                if (string.Equals(keyword.name, "DOTS_INSTANCING_ON", StringComparison.Ordinal))
                {
                    reason = string.Empty;
                    return OmniBrgOverrideCompatibility.Compatible;
                }
            }

            reason = "DOTS_INSTANCING_ON variant is missing in the Shader Graph override pass.";
            return OmniBrgOverrideCompatibility.Incompatible;
        }

        private static OmniBrgOverrideCompatibility ValidateSource(
            string source,
            bool requireRadialProjection,
            out string reason)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                reason = "Shader source is empty.";
                return OmniBrgOverrideCompatibility.Unknown;
            }
            if (!source.Contains(OptionalDotsPragma, StringComparison.Ordinal) &&
                !source.Contains(RequiredDotsPragma, StringComparison.Ordinal))
            {
                reason = "DOTS_INSTANCING_ON variant is missing.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }
            if (!source.Contains("UNITY_VERTEX_INPUT_INSTANCE_ID", StringComparison.Ordinal) ||
                !source.Contains("UNITY_SETUP_INSTANCE_ID", StringComparison.Ordinal))
            {
                reason = "Vertex instance ID declaration or setup is missing.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }
            if (requireRadialProjection &&
                (!source.Contains(RadialInjectPath, StringComparison.Ordinal) ||
                 !source.Contains("OMNI_BRG_SIDECAR", StringComparison.Ordinal)))
            {
                reason = "Omni Radial BRG projection contract is missing.";
                return OmniBrgOverrideCompatibility.Incompatible;
            }

            reason = string.Empty;
            return OmniBrgOverrideCompatibility.Compatible;
        }

        private static bool TryReadSourceClosure(
            string rootPath,
            out string source,
            out string reason)
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var combined = new StringBuilder();
            var pending = new Stack<string>();
            pending.Push(rootPath);
            while (pending.Count > 0)
            {
                string path = pending.Pop().Replace('\\', '/');
                if (!visited.Add(path))
                {
                    continue;
                }
                if (!File.Exists(path))
                {
                    source = string.Empty;
                    reason = "Shader source include is missing: " + path;
                    return false;
                }

                string text = File.ReadAllText(path);
                combined.AppendLine(text);
                foreach (Match match in Regex.Matches(
                             text,
                             "#include(?:_with_pragmas)?\\s+\"(Assets/[^\"]+)\""))
                {
                    pending.Push(match.Groups[1].Value);
                }
            }

            source = combined.ToString();
            reason = string.Empty;
            return true;
        }

        private static string FormatReason(
            UniversalRendererData rendererData,
            RenderObjects feature,
            Shader shader,
            int passIndex,
            string materialPath,
            LayerMask layerMask,
            OmniBrgOverrideCompatibility compatibility,
            string detail)
        {
            string rendererPath = AssetDatabase.GetAssetPath(rendererData);
            string shaderPath = shader != null ? AssetDatabase.GetAssetPath(shader) : "<null>";
            string shaderName = shader != null ? shader.name : "<null>";
            string passName = ResolvePassName(shader, passIndex);
            return $"RendererData='{rendererPath}', Feature='{feature.name}', " +
                $"Material='{materialPath}', Shader='{shaderName}' ({shaderPath}), " +
                $"Pass={passIndex} ('{passName}'), LayerMask=0x{layerMask.value:X8}, " +
                $"Compatibility={compatibility}: {detail}";
        }

        private static string ResolvePassName(Shader shader, int passIndex)
        {
            if (shader == null || passIndex < 0 ||
                passIndex >= Omni.Converter.OmniUrpSubshader.PassNames(shader).Length)
            {
                return "<invalid>";
            }

            string path = AssetDatabase.GetAssetPath(shader);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return "<index:" + passIndex + ">";
            }

            MatchCollection names = Regex.Matches(
                File.ReadAllText(path),
                "\\bName\\s+\"([^\"]+)\"",
                RegexOptions.IgnoreCase);
            return passIndex < names.Count
                ? names[passIndex].Groups[1].Value
                : "<index:" + passIndex + ">";
        }

        private static bool IsProductRendererPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) ||
                path.Contains("/Samples/", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            for (int index = 0; index < ProductRendererRoots.Length; index++)
            {
                if (path.StartsWith(ProductRendererRoots[index], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>BRG 非互換の Render Objects override を Player Build 前に拒否します。</summary>
    internal sealed class OmniRenderObjectsBrgBuildValidator : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1100;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (!OmniRenderObjectsBrgCompatibilityValidator.TryValidateActiveRendererData(
                    out string reason))
            {
                throw new BuildFailedException(
                    "Omni Scene BRG Render Objects compatibility validation failed. " + reason);
            }
        }
    }
}

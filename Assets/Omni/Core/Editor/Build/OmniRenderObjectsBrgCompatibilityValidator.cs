using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Localization;
using UnityEditor;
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

        /// <summary>非互換の上書き Pass 1 件です。Player Build の拒否文で全件を並べるために集めます。</summary>
        internal readonly struct Incompatibility
        {
            internal Incompatibility(
                UniversalRendererData rendererData,
                RenderObjects feature,
                Shader shader,
                int passIndex,
                string materialPath,
                LayerMask layerMask,
                OmniBrgOverrideCompatibility compatibility,
                string detail)
            {
                RendererData = rendererData;
                Feature = feature;
                Shader = shader;
                PassIndex = passIndex;
                MaterialPath = materialPath;
                LayerMask = layerMask;
                Compatibility = compatibility;
                Detail = detail;
            }

            internal UniversalRendererData RendererData { get; }
            internal RenderObjects Feature { get; }
            internal Shader Shader { get; }
            internal int PassIndex { get; }
            internal string MaterialPath { get; }
            internal LayerMask LayerMask { get; }
            internal OmniBrgOverrideCompatibility Compatibility { get; }
            internal string Detail { get; }
        }

        /// <summary>現在の URP Asset が保持する全 RendererData を、Radial 投影まで要求して検証します。</summary>
        internal static bool TryValidateActiveRendererData(out string reason) =>
            TryValidateActiveRendererData(true, out reason);

        /// <summary>
        /// 現在の URP Asset が保持する全 RendererData を検証します（Editor の Scene BRG 有効化用）。
        /// <paramref name="requireRadialProjection"/> が false なら、上書き Pass には BRG の instance を読めること
        /// （DOTS instancing）だけを要求します。RadialCamera が無い Scene では Radial 投影を使わないためです。
        /// </summary>
        internal static bool TryValidateActiveRendererData(bool requireRadialProjection, out string reason) =>
            TryValidateActiveRendererData(requireRadialProjection, null, out reason);

        internal static bool TryValidateActiveRendererData(
            bool requireRadialProjection, StandardBrgOverridePlan plan, out string reason)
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
                    !TryValidateRendererData(rendererData, requireRadialProjection, out reason, plan))
                {
                    return false;
                }
            }

            return true;
        }

        internal static bool TryPrepareStandardPlayer(BuildTarget target,
            out List<StandardBrgOverridePlan> plans, out string reason)
        {
            plans = null;
            var prepared = new List<StandardBrgOverridePlan>();
            var assets = OmniForwardRenderingPathValidator.CollectBuildTargetPipelineAssets(target);
            if (assets.Count == 0)
            {
                reason = "No URP asset for standard Scene BRG on " + target;
                return false;
            }
            foreach (var asset in assets)
            {
                var plan = new StandardBrgOverridePlan(asset);
                foreach (var data in asset.rendererDataList)
                {
                    if (data is UniversalRendererData renderer &&
                        !TryValidateRendererData(renderer, false, out reason, plan))
                    {
                        reason = asset.name + ": " + reason;
                        return false;
                    }
                }
                // 上書きが不要な品質にも空の検査結果を保持し、未検査の品質と区別する。
                prepared.Add(plan);
            }
            plans = prepared;
            reason = string.Empty;
            return true;
        }

        /// <summary>
        /// 対数 Player Build の検査です。ビルドに入る URP 資産（対象プラットフォームの品質レベルが参照する資産と、
        /// 品質レベルが上書きしないときの既定の資産。<see cref="OmniForwardRenderingPathValidator.CollectBuildTargetPipelineAssets"/>）の
        /// 全 Renderer の Render Objects を調べ、非互換を全件、直し方と一緒に返します。
        /// </summary>
        /// <remarks>
        /// 対数を使う Player Build（<see cref="Omni.Converter.OmniBuildRadialScope"/>）だけが呼びます。その Player の Scene BRG は
        /// Build Scene の MeshRenderer を描きます（<c>RadialBrgSceneManifestBuildProcessor</c> が Scene ごとに manifest を埋め込みます）。
        /// 上書き Pass には DOTS instancing と Radial 投影の両方を要求します。Radial 投影を RadialCamera の有無で緩めるのは Editor の
        /// 自動準備だけで、対数を使う Player Build は常に要求します（ユーザー判断 2026-10-01 の案A。<c>DevelopmentDocs/CurrentWork.md</c> の SAMPLES-BRG-001）。
        /// 標準 Windows Player の Scene BRG は TryPrepareStandardPlayer で標準投影と DOTS の互換性を調べます。
        /// Player はどの品質レベルでも描けるので、Editor で今選んでいる品質レベルの資産だけでは足りません。
        /// </remarks>
        internal static bool TryValidateForPlayerBuild(BuildTarget target, out string reason)
        {
            List<UniversalRenderPipelineAsset> assets =
                OmniForwardRenderingPathValidator.CollectBuildTargetPipelineAssets(target);
            if (assets.Count == 0)
            {
                reason = OmniL10n.Tr(
                    "Omni stopped the Player build: no URP asset is used for {0}. Omni needs the Universal Render Pipeline; " +
                    "assign a URP asset in Project Settings > Graphics or Quality.",
                    target);
                return false;
            }

            var rendererDataList = new List<ScriptableRendererData>();
            foreach (UniversalRenderPipelineAsset asset in assets)
            {
                foreach (ScriptableRendererData rendererData in asset.rendererDataList)
                {
                    if (rendererData != null && !rendererDataList.Contains(rendererData))
                    {
                        rendererDataList.Add(rendererData);
                    }
                }
            }

            return TryValidateRendererDataForPlayerBuild(rendererDataList, out reason);
        }

        /// <summary>
        /// 渡された RendererData の Render Objects を、Player Build の基準（DOTS instancing と Radial 投影）で全件調べ、
        /// 非互換があれば Player Build の拒否文を返します。
        /// </summary>
        internal static bool TryValidateRendererDataForPlayerBuild(
            IReadOnlyList<ScriptableRendererData> rendererDataList,
            out string reason)
        {
            var found = new List<Incompatibility>();
            for (int index = 0; rendererDataList != null && index < rendererDataList.Count; index++)
            {
                if (rendererDataList[index] is UniversalRendererData rendererData)
                {
                    CollectIncompatibilities(rendererData, true, found, stopAtFirst: false);
                }
            }

            if (found.Count == 0)
            {
                reason = string.Empty;
                return true;
            }

            reason = FormatPlayerBuildFailure(found);
            return false;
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

        /// <summary>一つの RendererData に含まれる有効な Render Objects を検証し、最初の非互換を返します。</summary>
        internal static bool TryValidateRendererData(
            UniversalRendererData rendererData,
            bool requireRadialProjection,
            out string reason,
            StandardBrgOverridePlan plan = null)
        {
            reason = string.Empty;
            if (rendererData == null)
            {
                reason = "RendererData is null.";
                return false;
            }

            var found = new List<Incompatibility>(1);
            CollectIncompatibilities(rendererData, requireRadialProjection, found, stopAtFirst: true, plan);
            if (found.Count == 0)
            {
                return true;
            }

            reason = FormatReason(found[0]);
            return false;
        }

        /// <summary>有効な Render Objects の上書き Pass のうち、Scene BRG と共有できないものを集めます。</summary>
        private static void CollectIncompatibilities(
            UniversalRendererData rendererData,
            bool requireRadialProjection,
            List<Incompatibility> found,
            bool stopAtFirst,
            StandardBrgOverridePlan plan = null)
        {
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
                        found.Add(new Incompatibility(
                            rendererData, renderObjects, null, -1, "<unknown>",
                            settings.filterSettings.LayerMask,
                            OmniBrgOverrideCompatibility.Unknown,
                            "URP returned an unknown override mode."));
                        if (stopAtFirst)
                        {
                            return;
                        }
                        continue;
                }

                OmniBrgOverrideCompatibility compatibility =
                    ValidateShader(shader, passIndex, requireRadialProjection, out string detail);
                if (compatibility == OmniBrgOverrideCompatibility.Compatible)
                {
                    continue;
                }

                // 検査のみの呼び出しと Radial は原本の合否をそのまま返す。
                if (plan != null && !requireRadialProjection &&
                    settings.overrideMode == RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Material)
                {
                    if (BatchRendering.RadialSceneBrgEditorIntegration.TryPrepareStandardOverride(
                            shader, passIndex, out Shader generated, out string failure))
                    {
                        plan.Add(renderObjects, settings.overrideMaterial, generated, passIndex,
                            AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(generated)));
                        continue;
                    }
                    detail += " " + failure;
                }

                found.Add(new Incompatibility(
                    rendererData, renderObjects, shader, passIndex, materialPath,
                    settings.filterSettings.LayerMask, compatibility, detail));
                if (stopAtFirst)
                {
                    return;
                }
            }
        }

        internal static OmniBrgOverrideCompatibility ValidateSourceForTests(
            string source,
            out string reason) => ValidateSource(source, true, out reason);

        internal static OmniBrgOverrideCompatibility ValidateSourceForTests(
            string source,
            bool requireRadialProjection,
            out string reason) => ValidateSource(source, requireRadialProjection, out reason);

        internal static OmniBrgOverrideCompatibility ValidateShader(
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

        /// <summary>1 件の非互換を、資産のパスと Layer の名前を含む 1 行にします（Editor と Player Build で共通）。</summary>
        private static string FormatReason(Incompatibility incompatibility)
        {
            Shader shader = incompatibility.Shader;
            string rendererPath = AssetDatabase.GetAssetPath(incompatibility.RendererData);
            string shaderPath = shader != null ? AssetDatabase.GetAssetPath(shader) : "<null>";
            string shaderName = shader != null ? shader.name : "<null>";
            string passName = ResolvePassName(shader, incompatibility.PassIndex);
            LayerMask layerMask = incompatibility.LayerMask;
            return $"RendererData='{rendererPath}', Feature='{incompatibility.Feature.name}', " +
                $"Material='{incompatibility.MaterialPath}', Shader='{shaderName}' ({shaderPath}), " +
                $"Pass={incompatibility.PassIndex} ('{passName}'), LayerMask=0x{layerMask.value:X8} " +
                $"({DescribeLayers(layerMask)}), " +
                $"Compatibility={incompatibility.Compatibility}: {incompatibility.Detail}";
        }

        /// <summary>
        /// Player Build の拒否文です。止めた理由（Scene BRG が Player で何を描くか）、直す対象の全件、
        /// 直し方の選択肢を、利用者がこの文だけで直せるように並べます。
        /// </summary>
        private static string FormatPlayerBuildFailure(List<Incompatibility> found)
        {
            var message = new StringBuilder(OmniL10n.Tr(
                "Omni stopped the Player build: {0} URP Render Objects feature(s) redraw objects that Omni Scene BRG " +
                "draws in the Player, but their override pass does not meet the Scene BRG contract.",
                found.Count));
            message.Append('\n').Append(OmniL10n.Tr(
                "In the Player, Omni Scene BRG draws the MeshRenderers of the build scenes, also in standard " +
                "rendering, and a Render Objects override redraws the objects on its Layer Mask with its own pass. " +
                "For a Player build, Omni requires that pass to support DOTS instancing and to apply the Omni Radial " +
                "projection."));
            message.Append('\n').Append(OmniL10n.Tr("Render Objects features to fix:"));
            foreach (Incompatibility incompatibility in found)
            {
                message.Append("\n  - ").Append(FormatReason(incompatibility));
            }

            message.Append('\n').Append(OmniL10n.Tr("Fix each of them in one of these ways, then build again:"));
            message.Append("\n  1. ").Append(OmniL10n.Tr(
                "Make the override shader (the Shader path above) meet the contract: in that pass, add " +
                "\"#pragma multi_compile _ DOTS_INSTANCING_ON\", put UNITY_VERTEX_INPUT_INSTANCE_ID in the vertex " +
                "input, call UNITY_SETUP_INSTANCE_ID(input) at the start of the vertex function, include \"{0}\", " +
                "define OMNI_BRG_SIDECAR in the DOTS_INSTANCING_ON variant, and compute the clip position with the " +
                "Omni Radial projection, as the shaders that Omni generates do. A pass without HLSLPROGRAM (a " +
                "fixed-function pass, such as a stencil-only pass) needs a vertex and fragment program for this.",
                RadialInjectPath));
            message.Append("\n  2. ").Append(OmniL10n.Tr(
                "If the pass is not needed, turn off the Render Objects feature on the Renderer asset above, or set " +
                "its Filters > Layer Mask to Nothing. The Player then no longer draws that pass."));
            return message.ToString();
        }

        /// <summary>LayerMask の各 bit を「番号 名前」で並べます。名前の無い Layer は番号だけです。</summary>
        internal static string DescribeLayers(LayerMask layerMask)
        {
            var layers = new StringBuilder();
            uint bits = unchecked((uint)layerMask.value);
            for (int layer = 0; layer < 32; layer++)
            {
                if ((bits & (1u << layer)) == 0)
                {
                    continue;
                }

                string name = LayerMask.LayerToName(layer);
                layers.Append(layers.Length == 0 ? "Layer " : ", ").Append(layer);
                if (!string.IsNullOrEmpty(name))
                {
                    layers.Append(" '").Append(name).Append('\'');
                }
            }

            return layers.Length == 0 ? "Nothing" : layers.ToString();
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
}

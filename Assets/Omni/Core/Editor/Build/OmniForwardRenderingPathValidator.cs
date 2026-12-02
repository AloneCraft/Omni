using System;
using System.Collections.Generic;
using System.Text;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Build
{
    /// <summary>
    /// Build に入る全 Scene で URP を必須とし、Omni Radial カメラが使用する URP Renderer を
    /// Forward / Forward+ に限定します。
    /// Renderer asset は利用者の共有設定なので自動変更せず、Player Build を fail-closed
    /// で中止します。最初の Radial カメラでは、ビルド対象と Graphics API の能力
    /// （<see cref="OmniBuildTargetCapabilityValidator"/>）も検証します。
    /// 対数を使わない Player Build（<see cref="OmniBuildRadialScope"/>）では何も検証しません。
    /// </summary>
    internal sealed class OmniForwardRenderingPathValidator : IProcessSceneWithReport
    {
        public int callbackOrder => -300;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            // IProcessSceneWithReport は Play 開始時にも呼ばれる。設定を自動変更したり
            // Play を妨げたりせず、Player に実際に入る Scene だけを検証する。
            if (report == null || !scene.IsValid() || !scene.isLoaded ||
                OmniBuildRadialScope.IsStandardPlayerBuild(report))
            {
                return;
            }

            UniversalRenderPipelineAsset pipeline =
                GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline == null)
            {
                throw new BuildFailedException(
                    "Omni Radial requires Universal Render Pipeline for Player builds.");
            }

            GameObject[] roots = scene.GetRootGameObjects();
            bool validatedBuildTargetRenderers = false;
            for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
            {
                RadialCamera[] radialCameras =
                    roots[rootIndex].GetComponentsInChildren<RadialCamera>(true);
                for (int cameraIndex = 0; cameraIndex < radialCameras.Length; cameraIndex++)
                {
                    if (!validatedBuildTargetRenderers)
                    {
                        validatedBuildTargetRenderers = true;
                        BuildTarget platform = report.summary.platform;
                        if (!OmniBuildTargetCapabilityValidator.TryValidate(
                                platform,
                                PlayerSettings.GetGraphicsAPIs(platform),
                                PlayerSettings.GetUseDefaultGraphicsAPIs(platform),
                                out string capabilityReason))
                        {
                            throw new BuildFailedException(OmniL10n.Tr(
                                "Omni camera '{0}' in scene '{1}' cannot be built for {2}. {3}",
                                radialCameras[cameraIndex].name,
                                scene.path,
                                platform,
                                capabilityReason));
                        }

                        if (!TryValidateBuildTargetRenderers(platform, out string targetReason))
                        {
                            throw new BuildFailedException(OmniL10n.Tr(
                                "Omni camera '{0}' in scene '{1}' is built with unsupported URP Renderers. {2}",
                                radialCameras[cameraIndex].name, scene.path, targetReason));
                        }
                    }

                    ValidateCamera(radialCameras[cameraIndex], pipeline, scene.path);
                }
            }
        }

        /// <summary>
        /// ビルド対象の品質レベルが参照する URP 資産の Renderer に、Deferred / Deferred+ が無いことを検証します。
        /// URP は対象資産の Renderer に 1 つでも Deferred があると、使わなくても全 Shader の GBuffer パスと
        /// Deferred 用 Shader を Player に入れます。Omni は Deferred 非対応なので、Shader variant の
        /// コンパイル時間を増やすだけの設定を、Radial Camera を含む Player build で fail-closed にします。
        /// 同じ理由で、Assets/Omni/Development の開発用 Renderer が製品の URP 資産の Renderer 一覧に入っていることも拒否します。
        /// </summary>
        internal static bool TryValidateBuildTargetRenderers(BuildTarget target, out string reason)
        {
            NamedBuildTarget named =
                NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
            List<BuildRendererInfo> renderers = CollectBuildRenderers(named.TargetName);
            var developmentRenderers = new List<(string label, string path)>();
            foreach (BuildRendererInfo renderer in renderers)
            {
                developmentRenderers.Add((renderer.Label, renderer.RendererPath));
            }

            string deferred = DescribeUnsupportedRenderers(renderers, named.TargetName);
            string development = DescribeDevelopmentRenderers(developmentRenderers);
            reason = deferred.Length == 0
                ? development
                : development.Length == 0
                    ? deferred
                    : deferred + " " + development;
            return reason.Length == 0;
        }

        /// <summary>ビルドに入る URP 資産の Renderer 1 つ分です（Deferred の拒否文で、直す資産と品質レベルを示すため）。</summary>
        internal readonly struct BuildRendererInfo
        {
            internal BuildRendererInfo(
                string label, RenderingMode? mode, string rendererPath, string pipelinePath, string qualityLevels)
            {
                Label = label;
                Mode = mode;
                RendererPath = rendererPath;
                PipelinePath = pipelinePath;
                QualityLevels = qualityLevels;
            }

            /// <summary>「URP 資産名 &gt; Renderer 名」です。</summary>
            internal readonly string Label;
            /// <summary>UniversalRendererData の Rendering Path です。それ以外の RendererData は null です。</summary>
            internal readonly RenderingMode? Mode;
            internal readonly string RendererPath;
            internal readonly string PipelinePath;
            /// <summary>この URP 資産を使う、ビルド対象の品質レベルの名前（「, 」区切り）です。無ければ空です。</summary>
            internal readonly string QualityLevels;
        }

        /// <summary>
        /// ビルド対象（<paramref name="buildTargetGroupName"/>）の品質レベルが使う URP 資産と、その Renderer を列挙します。
        /// 品質レベルが URP 資産を上書きしていなければ、Graphics Settings の既定の URP 資産を使います（URP の判断と同じ）。
        /// </summary>
        internal static List<BuildRendererInfo> CollectBuildRenderers(string buildTargetGroupName)
        {
            List<UniversalRenderPipelineAsset> assets = CollectPipelineAssets(buildTargetGroupName);
            UniversalRenderPipelineAsset defaultAsset =
                GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;

            // URP 資産ごとに、それを使う品質レベルの名前を集めます。
            var levels = new Dictionary<UniversalRenderPipelineAsset, List<string>>();
            string[] names = QualitySettings.names;
            foreach (int level in QualitySettings.GetActiveQualityLevelsForPlatform(buildTargetGroupName))
            {
                UniversalRenderPipelineAsset asset =
                    QualitySettings.GetRenderPipelineAssetAt(level) as UniversalRenderPipelineAsset ?? defaultAsset;
                if (asset == null || level < 0 || level >= names.Length)
                {
                    continue;
                }

                if (!levels.TryGetValue(asset, out List<string> list))
                {
                    list = new List<string>();
                    levels.Add(asset, list);
                }

                list.Add(names[level]);
            }

            var renderers = new List<BuildRendererInfo>();
            foreach (UniversalRenderPipelineAsset asset in assets)
            {
                if (asset == null)
                {
                    continue;
                }

                string pipelinePath = AssetDatabase.GetAssetPath(asset);
                string qualityLevels = levels.TryGetValue(asset, out List<string> assetLevels)
                    ? string.Join(", ", assetLevels)
                    : string.Empty;
                foreach (ScriptableRendererData data in asset.rendererDataList)
                {
                    if (data == null)
                    {
                        continue;
                    }

                    renderers.Add(new BuildRendererInfo(
                        $"{asset.name} > {data.name}",
                        data is UniversalRendererData universal ? universal.renderingMode : (RenderingMode?)null,
                        AssetDatabase.GetAssetPath(data),
                        pipelinePath,
                        qualityLevels));
                }
            }

            return renderers;
        }

        /// <summary>
        /// ビルド対象の Player に入る URP 資産です。対象プラットフォームの品質レベルが参照する資産と、
        /// 品質レベルが上書きしない（または 1 つも無い）ときの Graphics 設定の既定の資産です。
        /// Deferred の検査と Render Objects の検査（<see cref="OmniRenderObjectsBrgCompatibilityValidator.TryValidateForPlayerBuild"/>）が共有します。
        /// </summary>
        internal static List<UniversalRenderPipelineAsset> CollectBuildTargetPipelineAssets(BuildTarget target)
        {
            NamedBuildTarget named =
                NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
            return CollectPipelineAssets(named.TargetName);
        }

        private static List<UniversalRenderPipelineAsset> CollectPipelineAssets(string buildTargetGroupName)
        {
            var assets = new List<UniversalRenderPipelineAsset>();
            QualitySettings.GetRenderPipelineAssetsForPlatform(
                buildTargetGroupName, out HashSet<UniversalRenderPipelineAsset> qualityAssets,
                out bool allQualityLevelsAreOverridden);
            assets.AddRange(qualityAssets);
            if ((assets.Count == 0 || !allQualityLevelsAreOverridden) &&
                GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset defaultAsset &&
                !assets.Contains(defaultAsset))
            {
                assets.Add(defaultAsset);
            }

            return assets;
        }

        /// <summary>
        /// Assets/Omni/Development と Assets/Omni/Experimental の Renderer を列挙した文言を返します。無ければ空文字列です。
        /// URP は資産内の全 Renderer の和で Shader variant を残すため、サンプル用 Renderer が製品の URP 資産に
        /// あると、使わない Shader までコンパイルされ、variant の上限も超えます。
        /// </summary>
        internal static string DescribeDevelopmentRenderers(
            IEnumerable<(string label, string path)> renderers)
        {
            var found = new StringBuilder();
            foreach ((string label, string path) in renderers)
            {
                if (path != null &&
                    (path.StartsWith("Assets/Omni/Development/", StringComparison.Ordinal) ||
                     path.StartsWith("Assets/Omni/Experimental/", StringComparison.Ordinal)))
                {
                    found.Append(found.Length == 0 ? string.Empty : ", ")
                        .Append(label).Append(" (").Append(path).Append(')');
                }
            }

            if (found.Length == 0)
            {
                return string.Empty;
            }

            return OmniL10n.Tr(
                "The URP assets included in this build list Development-only Renderers: {0}. Development samples " +
                "must not modify product URP assets; remove them from the Renderer List (URP keeps the union of " +
                "every listed Renderer's Shader variants).",
                found);
        }

        /// <summary>
        /// Deferred / Deferred+ の Renderer を、直す資産（Renderer と URP 資産のパス）と、その URP 資産を使う品質レベルつきで
        /// 列挙した文言を返します。無ければ空文字列です。直し方は、Rendering Path を Forward+／Forward にするか、
        /// その品質レベルをビルド対象（<paramref name="buildTargetGroupName"/>）から外すかの2つです。
        /// </summary>
        internal static string DescribeUnsupportedRenderers(
            IEnumerable<BuildRendererInfo> renderers, string buildTargetGroupName)
        {
            var found = new StringBuilder();
            foreach (BuildRendererInfo renderer in renderers)
            {
                if (renderer.Mode != RenderingMode.Deferred && renderer.Mode != RenderingMode.DeferredPlus)
                {
                    continue;
                }

                found.Append(found.Length == 0 ? string.Empty : "; ").Append(OmniL10n.Tr(
                    "{0} ({1}; Renderer {2}; URP asset {3}; quality levels: {4})",
                    renderer.Label,
                    renderer.Mode,
                    string.IsNullOrEmpty(renderer.RendererPath) ? "-" : renderer.RendererPath,
                    string.IsNullOrEmpty(renderer.PipelinePath) ? "-" : renderer.PipelinePath,
                    string.IsNullOrEmpty(renderer.QualityLevels)
                        ? OmniL10n.Tr("Graphics Settings default")
                        : renderer.QualityLevels));
            }

            if (found.Length == 0)
            {
                return string.Empty;
            }

            return OmniL10n.Tr(
                "Omni supports only URP Forward and Forward+. These Renderers are in the URP assets included in " +
                "this {0} build and use Deferred, which adds unused GBuffer passes to every shader: {1}. " +
                "Fix one of these: set the Rendering Path of each listed Renderer to Forward+ (or Forward), or, if " +
                "this build does not need those quality levels, exclude them from {0} in Project Settings > Quality.",
                buildTargetGroupName, found);
        }

        internal static bool TryValidateRenderingMode(
            RenderingMode mode,
            out string reason)
        {
            if (mode == RenderingMode.Forward || mode == RenderingMode.ForwardPlus)
            {
                reason = string.Empty;
                return true;
            }

            reason =
                $"Omni supports only URP Forward and Forward+. Current mode is {mode}. " +
                "Deferred and Deferred+ are intentionally unsupported.";
            return false;
        }

        private static void ValidateCamera(
            RadialCamera radialCamera,
            UniversalRenderPipelineAsset pipeline,
            string scenePath)
        {
            if (radialCamera == null ||
                !radialCamera.TryGetComponent(out Camera camera))
            {
                return;
            }

            int rendererIndex = ResolveRendererIndex(camera);
            if (!TryResolveRendererData(
                    pipeline, rendererIndex, out ScriptableRendererData rendererData,
                    out string resolutionError))
            {
                throw new BuildFailedException(
                    $"Omni could not resolve the URP Renderer for camera '{camera.name}' " +
                    $"in scene '{scenePath}'. {resolutionError}");
            }

            if (OmniRenderer2DDetection.IsRenderer2DData(rendererData))
            {
                throw new BuildFailedException(
                    $"Omni camera '{camera.name}' in scene '{scenePath}' uses " +
                    $"Renderer2DData '{rendererData.name}', but Renderer2D is not supported " +
                    "for Radial cameras. Use a UniversalRendererData configured as Forward or " +
                    "Forward+. To show 2D content, render it with a separate camera that has no " +
                    "RadialCamera.");
            }

            if (rendererData is not UniversalRendererData universalRenderer)
            {
                throw new BuildFailedException(
                    $"Omni camera '{camera.name}' in scene '{scenePath}' uses unsupported " +
                    $"RendererData '{rendererData.name}' ({rendererData.GetType().Name}). " +
                    "Use a verified Renderer2DData or UniversalRendererData configured " +
                    "as Forward or Forward+.");
            }

            if (HasActiveSsao(universalRenderer))
            {
                OmniSsaoResourceAdapter.InstallProblem ssaoProblem =
                    OmniSsaoResourceAdapter.PrepareRendererForBuild(universalRenderer, out string ssaoError);
                if (ssaoProblem != OmniSsaoResourceAdapter.InstallProblem.None)
                {
                    throw new BuildFailedException(DescribeSsaoBuildFailure(
                        camera.name, scenePath, universalRenderer.name, ssaoProblem, ssaoError));
                }
            }
            if (HasUnconnectedScreenSpaceShadows(universalRenderer))
            {
                throw new BuildFailedException(DescribeScreenSpaceShadowsBuildFailure(
                    camera.name, scenePath, universalRenderer.name));
            }
            if (!OmniUniversalRendererResourceInstaller.TryValidateInstalled(
                    out string resourceError))
            {
                throw new BuildFailedException(
                    $"Omni camera '{camera.name}' in scene '{scenePath}' requires the " +
                    $"Omni-aware URP Camera MotionVectors resource. {resourceError} " +
                    "Connect it with Omni Manager > Shaders > Camera MotionVectors > Install Omni Shader " +
                    "before building.");
            }

            if (!TryValidateRenderingMode(universalRenderer.renderingMode, out string reason))
            {
                throw new BuildFailedException(
                    $"Omni camera '{camera.name}' in scene '{scenePath}' uses renderer " +
                    $"'{universalRenderer.name}'. {reason}");
            }

            if (!OmniRenderObjectsBrgCompatibilityValidator.TryValidateRendererData(
                    universalRenderer,
                    out string renderObjectsReason))
            {
                throw new BuildFailedException(
                    $"Omni camera '{camera.name}' in scene '{scenePath}' uses renderer " +
                    $"'{universalRenderer.name}' with a BRG-incompatible Render Objects " +
                    $"override. {renderObjectsReason}");
            }
        }

        /// <summary>
        /// SSAO の検査に落ちたときの文です。直し方は原因で違います。共有 resource へ接続していなければ Manager の導入、
        /// 接続済みで Renderer feature の shader cache だけが古いなら、ビルドの前の準備
        /// （<see cref="OmniRadialBuildPreparation.Prepare"/>）です。cache は URP が保存しないフィールドに持つ Editor の中の状態で、
        /// 描画の直前か準備でしか揃わないため、Manager の導入を押しても、これから読み込まれる Renderer の cache は揃いません。
        /// </summary>
        internal static string DescribeSsaoBuildFailure(
            string cameraName, string scenePath, string rendererName,
            OmniSsaoResourceAdapter.InstallProblem problem, string detail)
        {
            if (problem == OmniSsaoResourceAdapter.InstallProblem.StaleFeatureCache)
            {
                return OmniL10n.Tr(
                    "Omni camera '{0}' in scene '{1}' uses active SSAO on renderer '{2}'. The Omni SSAO shader is " +
                    "connected, but an SSAO renderer feature loaded in this Editor still holds another shader. {3} " +
                    "URP keeps this shader in a non-serialized field and Omni re-binds it only right before rendering, " +
                    "so a batch-mode or background Editor keeps the old one. Call " +
                    "Omni.Editor.Build.OmniRadialBuildPreparation.Prepare(scenePaths) right before " +
                    "BuildPipeline.BuildPlayer (a build started from Build Settings calls it automatically); it re-binds the SSAO " +
                    "features of every URP Renderer.",
                    cameraName, scenePath, rendererName, detail);
            }

            return OmniL10n.Tr(
                "Omni camera '{0}' in scene '{1}' uses active SSAO on renderer '{2}', but the Radial-aware URP SSAO " +
                "resource is not ready. {3} Connect it with Omni Manager > Shaders > Camera MotionVectors / SSAO > " +
                "SSAO: Install Omni Shader (switching the scenes to logarithmic rendering also connects it), then build.",
                cameraName, scenePath, rendererName, detail);
        }

        /// <summary>
        /// 有効な URP ScreenSpaceShadows Feature が、Radial 対応の Shader へ接続していないときの文です。接続しないまま
        /// 対数で描くと、元の Shader が歪めた深度を物理座標として扱い、影が黙って消えます。
        /// </summary>
        internal static string DescribeScreenSpaceShadowsBuildFailure(
            string cameraName, string scenePath, string rendererName)
        {
            return
                $"Omni camera '{cameraName}' in scene '{scenePath}' uses an active Screen Space Shadows renderer " +
                $"feature on renderer '{rendererName}', but it is not connected to the Radial-aware Shader. " +
                "The standard URP Shader reads the Radial depth buffer as physical depth, so the shadows would " +
                "silently disappear. Switch the scenes to logarithmic rendering with Omni Manager (it connects the " +
                "Shader), or remove the Screen Space Shadows feature from the renderer to use the standard " +
                "cascaded shadows, then build.";
        }

        /// <summary>有効な ScreenSpaceShadows Feature のうち、Radial 対応の Shader へ接続していないものがあるかです。</summary>
        internal static bool HasUnconnectedScreenSpaceShadows(UniversalRendererData renderer)
        {
            foreach (ScriptableRendererFeature feature in renderer.rendererFeatures)
            {
                if (feature != null && feature.isActive &&
                    OmniScreenSpaceShadowsAdapter.IsScreenSpaceShadows(feature) &&
                    !OmniScreenSpaceShadowsAdapter.IsConnected(feature))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HasActiveSsao(UniversalRendererData renderer)
        {
            foreach (ScriptableRendererFeature feature in renderer.rendererFeatures)
            {
                if (feature != null && feature.isActive &&
                    feature.GetType().Name == "ScreenSpaceAmbientOcclusion")
                {
                    return true;
                }
            }
            return false;
        }
        private static int ResolveRendererIndex(Camera camera)
        {
            UniversalAdditionalCameraData additional =
                camera.GetComponent<UniversalAdditionalCameraData>();
            if (additional == null)
            {
                return -1;
            }

            SerializedProperty property =
                new SerializedObject(additional).FindProperty("m_RendererIndex");
            return property?.intValue ?? -1;
        }

        internal static bool TryResolveRendererData(
            UniversalRenderPipelineAsset pipeline,
            int requestedIndex,
            out ScriptableRendererData rendererData,
            out string error)
        {
            rendererData = null;
            error = string.Empty;
            ReadOnlySpan<ScriptableRendererData> rendererDataList = pipeline.rendererDataList;
            if (rendererDataList.IsEmpty)
            {
                error = "The URP asset has no RendererData entries.";
                return false;
            }

            int index = requestedIndex;
            if (index < 0 || index >= rendererDataList.Length)
            {
                SerializedProperty defaultIndex =
                    new SerializedObject(pipeline).FindProperty("m_DefaultRendererIndex");
                if (defaultIndex == null)
                {
                    error =
                        "URP did not expose m_DefaultRendererIndex in its serialized asset contract.";
                    return false;
                }

                index = defaultIndex.intValue;
            }

            if (index < 0 || index >= rendererDataList.Length)
            {
                error = $"Renderer index {index} is outside 0..{rendererDataList.Length - 1}.";
                return false;
            }

            rendererData = rendererDataList[index];
            if (rendererData == null)
            {
                error = $"RendererData at index {index} is null.";
                return false;
            }

            return true;
        }
    }
}

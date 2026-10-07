using System;
using System.Collections.Generic;
using System.Text;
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
    /// </summary>
    internal sealed class OmniForwardRenderingPathValidator : IProcessSceneWithReport
    {
        public int callbackOrder => -300;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            // IProcessSceneWithReport は Play 開始時にも呼ばれる。設定を自動変更したり
            // Play を妨げたりせず、Player に実際に入る Scene だけを検証する。
            if (report == null || !scene.IsValid() || !scene.isLoaded)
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
                            throw new BuildFailedException(
                                $"Omni camera '{radialCameras[cameraIndex].name}' in scene '{scene.path}' " +
                                $"is built with unsupported URP Renderers. {targetReason}");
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
        /// 同じ理由で、Assets/Development の開発用 Renderer が製品の URP 資産の Renderer 一覧に入っていることも拒否します。
        /// </summary>
        internal static bool TryValidateBuildTargetRenderers(BuildTarget target, out string reason)
        {
            var renderers = new List<(string label, RenderingMode mode)>();
            var developmentRenderers = new List<(string label, string path)>();
            var assets = new List<UniversalRenderPipelineAsset>();
            NamedBuildTarget named =
                NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
            QualitySettings.GetRenderPipelineAssetsForPlatform(
                named.TargetName, out HashSet<UniversalRenderPipelineAsset> qualityAssets,
                out bool allQualityLevelsAreOverridden);
            assets.AddRange(qualityAssets);
            if ((assets.Count == 0 || !allQualityLevelsAreOverridden) &&
                GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset defaultAsset)
            {
                assets.Add(defaultAsset);
            }

            for (int assetIndex = 0; assetIndex < assets.Count; assetIndex++)
            {
                UniversalRenderPipelineAsset asset = assets[assetIndex];
                if (asset == null)
                {
                    continue;
                }

                foreach (ScriptableRendererData data in asset.rendererDataList)
                {
                    if (data is UniversalRendererData universal)
                    {
                        renderers.Add(($"{asset.name} > {universal.name}", universal.renderingMode));
                    }

                    if (data != null)
                    {
                        developmentRenderers.Add(
                            ($"{asset.name} > {data.name}", AssetDatabase.GetAssetPath(data)));
                    }
                }
            }

            string deferred = DescribeUnsupportedRenderers(renderers);
            string development = DescribeDevelopmentRenderers(developmentRenderers);
            reason = deferred.Length == 0
                ? development
                : development.Length == 0
                    ? deferred
                    : deferred + " " + development;
            return reason.Length == 0;
        }

        /// <summary>
        /// Assets/Development の Renderer を列挙した文言を返します。無ければ空文字列です。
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
                    path.StartsWith("Assets/Development/", StringComparison.Ordinal))
                {
                    found.Append(found.Length == 0 ? string.Empty : ", ")
                        .Append(label).Append(" (").Append(path).Append(')');
                }
            }

            if (found.Length == 0)
            {
                return string.Empty;
            }

            return "The URP assets included in this build list Development-only Renderers: " +
                found + ". Development samples must not modify product URP assets; remove them " +
                "from the Renderer List (URP keeps the union of every listed Renderer's Shader variants).";
        }

        /// <summary>Deferred / Deferred+ の Renderer を列挙した文言を返します。無ければ空文字列です。</summary>
        internal static string DescribeUnsupportedRenderers(
            IEnumerable<(string label, RenderingMode mode)> renderers)
        {
            var found = new StringBuilder();
            foreach ((string label, RenderingMode mode) in renderers)
            {
                if (mode == RenderingMode.Deferred || mode == RenderingMode.DeferredPlus)
                {
                    found.Append(found.Length == 0 ? string.Empty : ", ").Append(label).Append(" (").Append(mode).Append(')');
                }
            }

            if (found.Length == 0)
            {
                return string.Empty;
            }

            return "Omni supports only URP Forward and Forward+. These Renderers are in the URP assets " +
                "included in this build and use Deferred, which adds unused GBuffer passes to every " +
                "shader: " + found + ". Set them to Forward+ (or Forward).";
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

            if (HasActiveSsao(universalRenderer) &&
                !OmniSsaoResourceAdapter.TryValidateInstalled(out string ssaoError))
            {
                throw new BuildFailedException(
                    $"Omni camera '{camera.name}' in scene '{scenePath}' uses active " +
                    $"SSAO on renderer '{universalRenderer.name}', but the Radial-aware " +
                    $"URP 17.6 resource is not ready. {ssaoError} " +
                    "Connect it with Omni Manager > Shaders > SSAO > Install Omni Shader before building.");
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

        private static bool TryResolveRendererData(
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

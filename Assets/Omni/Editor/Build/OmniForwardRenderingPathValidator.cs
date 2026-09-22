using System;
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
    /// Omni Radial カメラが使用する URP Renderer を Forward / Forward+ に限定します。
    /// Renderer asset は利用者の共有設定なので自動変更せず、Player Build を fail-closed
    /// で中止します。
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
            for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
            {
                RadialCamera[] radialCameras =
                    roots[rootIndex].GetComponentsInChildren<RadialCamera>(true);
                for (int cameraIndex = 0; cameraIndex < radialCameras.Length; cameraIndex++)
                {
                    ValidateCamera(radialCameras[cameraIndex], pipeline, scene.path);
                }
            }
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

            if (OmniRenderer2DResourceAdapter.IsRenderer2DData(rendererData))
            {
                if (!OmniRenderer2DResourceAdapter.TryValidateInstalled(
                        out string renderer2DError))
                {
                    throw new BuildFailedException(
                        $"Omni camera '{camera.name}' in scene '{scenePath}' uses " +
                        $"Renderer2DData '{rendererData.name}', but its URP 17.6 " +
                        $"Light/Shadow resources are not ready. {renderer2DError}");
                }
                if (!OmniRenderer2DResourceAdapter.TryValidateAcceptance(
                        out string acceptanceError))
                {
                    throw new BuildFailedException(
                        $"Omni camera '{camera.name}' in scene '{scenePath}' uses " +
                        $"Renderer2DData '{rendererData.name}', but Renderer2D support " +
                        $"is not enabled for production builds. {acceptanceError}");
                }
                return;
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
                    "Run the Omni SRP Shader generator before building.");
            }
            if (!OmniUniversalRendererResourceInstaller.TryValidateInstalled(
                    out string resourceError))
            {
                throw new BuildFailedException(
                    $"Omni camera '{camera.name}' in scene '{scenePath}' requires the " +
                    $"Omni-aware URP Camera MotionVectors resource. {resourceError} " +
                    "Run the Omni SRP Shader generator before building.");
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

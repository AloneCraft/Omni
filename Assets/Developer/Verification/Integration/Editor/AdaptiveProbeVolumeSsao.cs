using System;
using System.Linq;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>APV 検証 Scene の既定 Renderer で、標準・対数の両方に対応する SSAO を使います。</summary>
    [InitializeOnLoad]
    internal static class AdaptiveProbeVolumeSsao
    {
        private static ScreenSpaceAmbientOcclusion s_Feature;
        private static Action s_RestoreBinding;

        static AdaptiveProbeVolumeSsao()
        {
            EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            EditorSceneManager.sceneOpened += (_, _) => ScheduleRefresh();
            EditorSceneManager.sceneClosing += (scene, _) =>
            {
                if (IsTargetScene(scene)) Restore();
            };
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            RenderPipelineManager.activeRenderPipelineCreated += ScheduleRefresh;
            AssemblyReloadEvents.beforeAssemblyReload += Restore;
            EditorApplication.quitting += Restore;
            ScheduleRefresh();
        }

        private static bool IsTargetScene(Scene scene) =>
            scene.IsValid() && scene.isLoaded && scene.path == LightingVerificationPaths.AdaptiveProbeVolumeScene;

        private static void OnActiveSceneChanged(Scene previous, Scene next)
        {
            if (!IsTargetScene(next)) Restore();
            else ScheduleRefresh();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change is PlayModeStateChange.ExitingEditMode or PlayModeStateChange.ExitingPlayMode)
                Restore();
            else
                ScheduleRefresh();
        }

        private static void ScheduleRefresh()
        {
            EditorApplication.delayCall -= Refresh;
            EditorApplication.delayCall += Refresh;
        }

        /// <summary>APV のパイプラインが初期化された後に、既定 Renderer の実行時キャッシュを揃えます。</summary>
        internal static void Refresh()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer)
                return;
            if (!IsTargetScene(SceneManager.GetActiveScene()) ||
                RenderPipelineManager.currentPipeline is not UniversalRenderPipeline ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline)
            {
                Restore();
                return;
            }

            if (!OmniForwardRenderingPathValidator.TryResolveRendererData(pipeline, -1, out var renderer, out string error))
            {
                Restore();
                Debug.LogWarning("[Omni APV] " + error);
                return;
            }

            var feature = renderer.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>()
                .FirstOrDefault(candidate => candidate != null && candidate.isActive);
            if (feature == s_Feature) return;

            Restore();
            s_Feature = feature;
            if (feature != null && !OmniSsaoResourceAdapter.TryBindVerificationFeature(feature, out s_RestoreBinding, out error))
                Debug.LogWarning("[Omni APV] " + error, feature);
            SceneView.RepaintAll();
        }

        private static void Restore()
        {
            s_Feature = null;
            Action restore = s_RestoreBinding;
            s_RestoreBinding = null;
            restore?.Invoke();
        }
    }
}

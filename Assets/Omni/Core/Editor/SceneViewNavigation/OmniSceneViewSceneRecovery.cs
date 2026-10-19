using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.Editor.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Scene 世代が変わった後、旧 Scene の遠方視点だけが残って新しい Scene が何も見えない
    /// 場合に限り、選択対象または Scene bounds へ一度だけ復帰します。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniSceneViewSceneRecovery
    {
        private const int MaximumSettleUpdates = 12;
        private static readonly Dictionary<ulong, int> ProcessedGenerationByView = new();
        private static int s_SceneGeneration;
        private static int s_PendingGeneration;
        private static int s_RemainingSettleUpdates;
        private static int s_BackendGenerationAtChange;
        private static int s_ExplicitRestoreDepth;

        static OmniSceneViewSceneRecovery()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= CancelPending;
            AssemblyReloadEvents.beforeAssemblyReload += CancelPending;
        }

        /// <summary>Scene lifecycle の所有者から、新しい Scene 世代を通知します。</summary>
        internal static void NotifySceneGenerationChanged()
        {
            s_SceneGeneration++;
            s_PendingGeneration = s_SceneGeneration;
            s_RemainingSettleUpdates = MaximumSettleUpdates;
            s_BackendGenerationAtChange =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            if (s_ExplicitRestoreDepth == 0)
            {
                EditorApplication.update -= TryRecoverPendingViews;
                EditorApplication.update += TryRecoverPendingViews;
            }
        }

        /// <summary>Acceptance snapshot の明示復元中は自動フレームを停止します。</summary>
        internal static void BeginExplicitRestore()
        {
            s_ExplicitRestoreDepth++;
            EditorApplication.update -= TryRecoverPendingViews;
        }

        /// <summary>
        /// 明示復元後の全 Scene View を現在世代で処理済みにし、遅延自動フレームを無効化します。
        /// </summary>
        internal static void CompleteExplicitRestore()
        {
            if (s_ExplicitRestoreDepth > 0)
            {
                s_ExplicitRestoreDepth--;
            }
            if (s_ExplicitRestoreDepth != 0)
            {
                return;
            }

            s_PendingGeneration = s_SceneGeneration;
            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                if (sceneView == null)
                {
                    continue;
                }
                ProcessedGenerationByView[GetViewEntityId(sceneView)] = s_SceneGeneration;
                OmniInvariantMonitor.NotifyCameraDiscontinuity(
                    sceneView,
                    "acceptance scene state restored");
            }
            EditorApplication.update -= TryRecoverPendingViews;
        }

        internal static bool ShouldRecoverForTests(
            bool anySceneBoundsVisible,
            bool navigationInputActive,
            bool explicitRestoreActive,
            float pivotDistanceFromBounds,
            float sceneViewSize,
            float boundsRadius)
        {
            if (anySceneBoundsVisible || navigationInputActive || explicitRestoreActive ||
                !float.IsFinite(pivotDistanceFromBounds) ||
                !float.IsFinite(sceneViewSize) || sceneViewSize <= 0.0f ||
                !float.IsFinite(boundsRadius) || boundsRadius <= 0.0f)
            {
                return false;
            }

            float threshold = Mathf.Max(4.0f * sceneViewSize, 2.0f * boundsRadius);
            return pivotDistanceFromBounds > threshold;
        }

        private static void TryRecoverPendingViews()
        {
            if (s_ExplicitRestoreDepth != 0)
            {
                EditorApplication.update -= TryRecoverPendingViews;
                return;
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                return;
            }
            if (s_PendingGeneration != s_SceneGeneration ||
                s_RemainingSettleUpdates-- <= 0)
            {
                EditorApplication.update -= TryRecoverPendingViews;
                return;
            }

            bool backendSettled =
                RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy ||
                (!RadialSceneBatchRendererService.RebuildRequestedForDiagnostics &&
                 !RadialSceneBatchRendererService.EditorManifestPreparationPendingForDiagnostics &&
                 (RadialSceneBatchRendererService.BackendGenerationForDiagnostics !=
                      s_BackendGenerationAtChange ||
                  RadialSceneBatchRendererService.ResidentCountForDiagnostics > 0));
            if (!backendSettled)
            {
                return;
            }

            Scene activeScene = EditorSceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !activeScene.isLoaded ||
                !TryBuildSceneBounds(activeScene, out Bounds sceneBounds,
                    out List<Renderer> renderers))
            {
                return;
            }

            bool allProcessed = true;
            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                if (sceneView == null || sceneView.camera == null)
                {
                    continue;
                }

                ulong viewId = GetViewEntityId(sceneView);
                if (ProcessedGenerationByView.TryGetValue(viewId, out int processed) &&
                    processed == s_SceneGeneration)
                {
                    continue;
                }

                allProcessed = false;
                if (!TryRecoverSceneView(sceneView, activeScene, sceneBounds, renderers))
                {
                    continue;
                }

                ProcessedGenerationByView[viewId] = s_SceneGeneration;
            }

            if (allProcessed || AllViewsProcessed())
            {
                EditorApplication.update -= TryRecoverPendingViews;
            }
        }

        private static bool TryRecoverSceneView(
            SceneView sceneView,
            Scene activeScene,
            Bounds sceneBounds,
            List<Renderer> renderers)
        {
            bool navigationActive =
                GUIUtility.hotControl != 0 ||
                OmniSceneNavigationGestureRouter.IsGestureActive(sceneView) ||
                Omni.Logical.SceneViewViewportController.IsNativeFlying(sceneView);
            bool anyVisible = HasVisibleSceneBounds(sceneView.camera, renderers);
            float distance = Mathf.Sqrt(sceneBounds.SqrDistance(sceneView.pivot));
            float radius = sceneBounds.extents.magnitude;
            if (!ShouldRecoverForTests(
                    anyVisible,
                    navigationActive,
                    s_ExplicitRestoreDepth != 0,
                    distance,
                    sceneView.size,
                    radius))
            {
                return !navigationActive;
            }

            GameObject selected = Selection.activeGameObject;
            bool recovered = selected != null && selected.scene == activeScene &&
                Omni.Logical.SceneViewViewportController.FocusSelection(sceneView);
            if (!recovered)
            {
                recovered = Omni.Logical.SceneViewViewportController
                    .TryFrameSceneBounds(sceneView, sceneBounds);
            }
            if (!recovered)
            {
                return false;
            }

            OmniInvariantMonitor.NotifyCameraDiscontinuity(
                sceneView,
                $"scene generation {s_SceneGeneration} conditional recovery");
            sceneView.Repaint();
            return true;
        }

        internal static bool TryBuildSceneBounds(
            Scene scene,
            out Bounds bounds,
            out List<Renderer> renderers)
        {
            bounds = default;
            renderers = new List<Renderer>();
            Renderer[] candidates = Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            bool hasBounds = false;
            for (int index = 0; index < candidates.Length; index++)
            {
                Renderer renderer = candidates[index];
                if (!IsSceneRendererEligible(renderer, scene))
                {
                    continue;
                }

                // Renderer.bounds はRadialがカメラごとに書き換える保守Boundsで、物理の範囲ではない。
                RadialPhysicalBounds.TryGet(renderer, out Bounds candidate);
                if (!IsFinite(candidate))
                {
                    continue;
                }

                renderers.Add(renderer);
                if (!hasBounds)
                {
                    bounds = candidate;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(candidate);
                }
            }

            return hasBounds && bounds.extents.sqrMagnitude > 0.0f;
        }

        private static bool IsSceneRendererEligible(Renderer renderer, Scene scene)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                renderer.gameObject.scene != scene ||
                renderer.gameObject.CompareTag("EditorOnly"))
            {
                return false;
            }
            HideFlags flags = renderer.hideFlags | renderer.gameObject.hideFlags;
            return (flags & (HideFlags.HideInHierarchy | HideFlags.HideAndDontSave)) == 0 &&
                !SceneVisibilityManager.instance.IsHidden(renderer.gameObject);
        }

        internal static bool HasVisibleSceneBounds(Camera camera, List<Renderer> renderers)
        {
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera);
            for (int index = 0; index < renderers.Count; index++)
            {
                // Meshの無いRenderer（Particleなど）は物理の範囲を作れず、Renderer.boundsが返る。
                RadialPhysicalBounds.TryGet(renderers[index], out Bounds physicalBounds);
                if (GeometryUtility.TestPlanesAABB(planes, physicalBounds))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool AllViewsProcessed()
        {
            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                if (sceneView != null &&
                    (!ProcessedGenerationByView.TryGetValue(
                         GetViewEntityId(sceneView), out int generation) ||
                     generation != s_SceneGeneration))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsFinite(Bounds bounds) =>
            IsFinite(bounds.center) && IsFinite(bounds.extents);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static ulong GetViewEntityId(SceneView sceneView) =>
            sceneView != null ? EntityId.ToULong(sceneView.GetEntityId()) : 0UL;

        private static void CancelPending()
        {
            EditorApplication.update -= TryRecoverPendingViews;
            ProcessedGenerationByView.Clear();
        }
    }
}

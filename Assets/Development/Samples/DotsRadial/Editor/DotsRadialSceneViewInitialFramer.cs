using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>
    /// 3D Research Baseと2D Laboratoryを直接開いた直後だけ、展示が見えないScene Viewを
    /// 有限なGallery範囲へ合わせます。以後の手動視点は更新しません。
    /// </summary>
    internal static class DotsRadialSceneViewInitialFramer
    {
        private const string InitialSessionKey =
            "Omni.DotsRadial.Sample.SceneViewInitialFrameObserved";
        private const int MaximumSettleUpdates = 24;
        private const float MinimumVisibleDiameterPixels = 10f;

        private readonly struct ViewSnapshot
        {
            internal ViewSnapshot(SceneView view)
            {
                Pivot = view.pivot;
                Rotation = view.rotation;
                Size = view.size;
            }

            internal Vector3 Pivot { get; }
            internal Quaternion Rotation { get; }
            internal float Size { get; }

            internal bool IsUnchanged(SceneView view)
            {
                return (view.pivot - Pivot).sqrMagnitude <= 1e-4f &&
                       Quaternion.Angle(view.rotation, Rotation) <= 0.1f &&
                       Mathf.Abs(view.size - Size) <= Mathf.Max(0.001f, Size * 0.001f);
            }
        }

        private static readonly Dictionary<ulong, ViewSnapshot> s_InitialViews = new();
        private static readonly HashSet<ulong> s_ProcessedViews = new();
        private static readonly List<DotsRadialExplanationTarget> s_Targets = new(22);

        private static ulong s_PendingSceneHandle;
        private static int s_RemainingUpdates;
        private static bool s_CheckInitialSession;

        /// <summary>Domain Reloadで手動視点を繰り返し上書きしない初回セッション要求です。</summary>
        internal static void ScheduleForInitialEditorSession()
        {
            s_CheckInitialSession = !SessionState.GetBool(InitialSessionKey, false);
        }

        /// <summary>サンプルSceneを開いたとき、現在のScene Viewを一度だけ評価します。</summary>
        internal static void ScheduleForScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return;
            }

            s_PendingSceneHandle = scene.handle.GetRawData();
            s_RemainingUpdates = MaximumSettleUpdates;
            s_InitialViews.Clear();
            s_ProcessedViews.Clear();
            foreach (SceneView view in SceneView.sceneViews)
            {
                if (view != null)
                {
                    s_InitialViews[EntityId.ToULong(view.GetEntityId())] =
                        new ViewSnapshot(view);
                }
            }
        }

        /// <summary>閉じるSceneまたはPlay移行に紐づく保留フレームを破棄します。</summary>
        internal static void CancelForScene(Scene scene)
        {
            if (scene.handle.GetRawData() == s_PendingSceneHandle)
            {
                Cancel();
            }
        }

        internal static void Cancel()
        {
            s_PendingSceneHandle = 0UL;
            s_RemainingUpdates = 0;
            s_InitialViews.Clear();
            s_ProcessedViews.Clear();
            s_Targets.Clear();
        }

        /// <summary>Scene／Worldが安定した後のEditor updateから有限回だけ評価します。</summary>
        internal static void Update()
        {
            if (s_CheckInitialSession)
            {
                s_CheckInitialSession = false;
                SessionState.SetBool(InitialSessionKey, true);
                Scene initialScene = SceneManager.GetActiveScene();
                if (IsSampleScene(initialScene) && s_PendingSceneHandle == 0UL)
                {
                    ScheduleForScene(initialScene);
                }
            }

            if (s_PendingSceneHandle == 0UL || s_RemainingUpdates-- <= 0)
            {
                Cancel();
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            if (!IsSampleScene(scene) ||
                scene.handle.GetRawData() != s_PendingSceneHandle)
            {
                // 一時的なBuilderのScene切替や別Sceneへの移動で旧要求を実行しません。
                Cancel();
                return;
            }

            if (!TryCollectSampleExhibits(scene, out Camera sourceCamera) ||
                !TryBuildBounds(s_Targets, out Bounds galleryBounds))
            {
                return;
            }

            bool allProcessed = true;
            foreach (SceneView view in SceneView.sceneViews)
            {
                if (view == null || view.camera == null)
                {
                    continue;
                }

                ulong id = EntityId.ToULong(view.GetEntityId());
                if (s_ProcessedViews.Contains(id))
                {
                    continue;
                }

                allProcessed = false;
                if (!s_InitialViews.TryGetValue(id, out ViewSnapshot initial))
                {
                    // 新規Viewは初回更新時点を基準にし、別Viewの手動操作を引き継ぎません。
                    initial = new ViewSnapshot(view);
                    s_InitialViews.Add(id, initial);
                }

                bool viewChanged = !initial.IsUnchanged(view);
                bool anyExhibitVisible = HasVisibleExhibit(view, s_Targets);
                bool navigationActive = IsNavigationActive(view);
                if (!ShouldFrameForTests(
                        anyExhibitVisible, navigationActive, viewChanged))
                {
                    if (!navigationActive)
                    {
                        s_ProcessedViews.Add(id);
                    }
                    continue;
                }

                Quaternion priorRotation = view.rotation;
                view.rotation = sourceCamera.transform.rotation;
                if (!Omni.Logical.SceneViewViewportController.TryFrameSceneBounds(
                        view, galleryBounds))
                {
                    view.rotation = priorRotation;
                    continue;
                }

                s_ProcessedViews.Add(id);
                Omni.Editor.Diagnostics.OmniInvariantMonitor.NotifyCameraDiscontinuity(
                    view, "DOTS Radial sample initial scene frame");
                view.Repaint();
            }

            if (allProcessed)
            {
                Cancel();
            }
        }

        internal static bool ShouldFrameForTests(
            bool anyExhibitVisible,
            bool navigationActive,
            bool viewChangedSinceSceneOpened)
        {
            return !anyExhibitVisible && !navigationActive &&
                   !viewChangedSinceSceneOpened;
        }

        private static bool IsNavigationActive(SceneView view)
        {
            return GUIUtility.hotControl != 0 ||
                   Omni.Editor.SceneViewNavigation.OmniSceneNavigationGestureRouter
                       .IsGestureActive(view) ||
                   Omni.Logical.SceneViewViewportController.IsNativeFlying(view);
        }

        private static bool TryCollectSampleExhibits(
            Scene scene,
            out Camera sourceCamera)
        {
            sourceCamera = null;
            s_Targets.Clear();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (scene.path == DotsRadialSampleBuilder.ThreeDimensionalScenePath)
                {
                    DotsRadialBootstrap owner =
                        root.GetComponentInChildren<DotsRadialBootstrap>(true);
                    if (owner == null || !owner.isActiveAndEnabled ||
                        owner.EntityCount < 21 || owner.EditorPreviewCamera == null)
                    {
                        continue;
                    }

                    owner.CollectExplanationTargets(s_Targets);
                    sourceCamera = owner.EditorPreviewCamera;
                    return true;
                }

                DotsRadial2DBootstrap twoDimensional =
                    root.GetComponentInChildren<DotsRadial2DBootstrap>(true);
                if (twoDimensional == null || !twoDimensional.isActiveAndEnabled ||
                    twoDimensional.EntityCount != 5 ||
                    twoDimensional.EditorPreviewCamera == null)
                {
                    continue;
                }

                twoDimensional.CollectExplanationTargets(s_Targets);
                sourceCamera = twoDimensional.EditorPreviewCamera;
                return true;
            }

            return false;
        }

        private static bool TryBuildBounds(
            List<DotsRadialExplanationTarget> targets,
            out Bounds bounds)
        {
            bounds = default;
            bool hasBounds = false;
            for (int index = 0; index < targets.Count; index++)
            {
                DotsRadialExplanationTarget target = targets[index];
                if (!TryGetExhibitBounds(in target, out Bounds exhibit))
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = exhibit;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(exhibit);
                }
            }

            return hasBounds && bounds.extents.sqrMagnitude > 0f;
        }

        private static bool HasVisibleExhibit(
            SceneView view,
            List<DotsRadialExplanationTarget> targets)
        {
            Camera camera = view?.camera;
            if (camera == null || camera.pixelHeight <= 0 || camera.pixelWidth <= 0)
            {
                return false;
            }

            for (int index = 0; index < targets.Count; index++)
            {
                DotsRadialExplanationTarget target = targets[index];
                Omni.Logical.Position3 targetPosition = target.Position;
                if (target.Kind != DotsRadialExplanationKind.ShaderExhibit ||
                    !Omni.Logical.SceneViewViewportController.TryProjectTrackballPosition(
                        view, in targetPosition,
                        out Vector3 _, out Vector2 center, out float _))
                {
                    continue;
                }

                float halfX = Mathf.Abs(target.LogicalSize.x) * 0.5f;
                float halfY = Mathf.Abs(target.LogicalSize.y) * 0.5f;
                float halfZ = Mathf.Abs(target.LogicalSize.z) * 0.5f;
                float radius = 0f;
                bool hasProjectedEdge = false;
                if (TryProjectedRadius(view, in targetPosition, center,
                        new float3(halfX, 0f, 0f), out float radiusX))
                {
                    radius = Mathf.Max(radius, radiusX);
                    hasProjectedEdge = true;
                }
                if (TryProjectedRadius(view, in targetPosition, center,
                        new float3(0f, halfY, 0f), out float radiusY))
                {
                    radius = Mathf.Max(radius, radiusY);
                    hasProjectedEdge = true;
                }
                if (TryProjectedRadius(view, in targetPosition, center,
                        new float3(0f, 0f, halfZ), out float radiusZ))
                {
                    radius = Mathf.Max(radius, radiusZ);
                    hasProjectedEdge = true;
                }
                if (!hasProjectedEdge)
                {
                    continue;
                }

                if (float.IsFinite(radius) &&
                    radius * 2f >= MinimumVisibleDiameterPixels &&
                    center.x >= -radius && center.x <= camera.pixelWidth + radius &&
                    center.y >= -radius && center.y <= camera.pixelHeight + radius)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryProjectedRadius(
            SceneView view,
            in Omni.Logical.Position3 center,
            Vector2 projectedCenter,
            float3 offset,
            out float radius)
        {
            radius = 0f;
            if (!math.all(math.isfinite(offset)) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    offset, out Omni.Logical.Vector3 logicalOffset) ||
                !Omni.Logical.Position3.TryAdd(
                    center, logicalOffset, out Omni.Logical.Position3 edge) ||
                !Omni.Logical.SceneViewViewportController.TryProjectTrackballPosition(
                    view, in edge, out Vector3 _, out Vector2 projectedEdge,
                    out float _))
            {
                return false;
            }

            radius = Vector2.Distance(projectedCenter, projectedEdge);
            return float.IsFinite(radius);
        }

        private static bool TryGetExhibitBounds(
            in DotsRadialExplanationTarget target,
            out Bounds bounds)
        {
            bounds = default;
            if (target.Kind != DotsRadialExplanationKind.ShaderExhibit ||
                !target.Position.TryToFloat3(out float3 position) ||
                !math.all(math.isfinite(position)))
            {
                return false;
            }

            Vector3 size = target.LogicalSize;
            if (!float.IsFinite(size.x) || !float.IsFinite(size.y) ||
                !float.IsFinite(size.z))
            {
                return false;
            }

            size = new Vector3(
                Mathf.Max(0.1f, Mathf.Abs(size.x)),
                Mathf.Max(0.1f, Mathf.Abs(size.y)),
                Mathf.Max(0.1f, Mathf.Abs(size.z)));
            bounds = new Bounds(
                new Vector3(position.x, position.y, position.z), size);
            return true;
        }

        private static bool IsSampleScene(Scene scene)
        {
            return scene.IsValid() && scene.isLoaded &&
                   (scene.path == DotsRadialSampleBuilder.ThreeDimensionalScenePath ||
                    scene.path == DotsRadialSampleBuilder.TwoDimensionalScenePath);
        }
    }
}

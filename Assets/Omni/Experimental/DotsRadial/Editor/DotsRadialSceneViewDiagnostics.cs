using System;
using System.Globalization;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.Rendering.Universal;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>Play Mode Scene Viewの角度依存消失を実データで切り分ける診断です。</summary>
    [InitializeOnLoad]
    public static class DotsRadialSceneViewDiagnostics
    {
        private static SceneView s_InputView;
        private static int s_EnterCount;
        private static int s_LeaveCount;
        private static int s_MoveCount;
        private static int s_DownCount;
        private static int s_UpCount;
        private static bool s_ViewportOnLastDown;
        private static string s_LastInput = "<none>";

        static DotsRadialSceneViewDiagnostics()
        {
            SceneView.duringSceneGui += CaptureSceneGuiInput;
            EditorApplication.update += AttachInputEvents;
        }

        private static void AttachInputEvents()
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (ReferenceEquals(view, s_InputView))
            {
                return;
            }

            if (s_InputView != null)
            {
                s_InputView.rootVisualElement.UnregisterCallback<MouseEnterEvent>(OnMouseEnter);
                s_InputView.rootVisualElement.UnregisterCallback<MouseLeaveEvent>(OnMouseLeave);
            }

            s_InputView = view;
            if (view != null)
            {
                view.rootVisualElement.RegisterCallback<MouseEnterEvent>(OnMouseEnter);
                view.rootVisualElement.RegisterCallback<MouseLeaveEvent>(OnMouseLeave);
            }
        }

        private static void OnMouseEnter(MouseEnterEvent _) => s_EnterCount++;
        private static void OnMouseLeave(MouseLeaveEvent _) => s_LeaveCount++;

        private static bool? GetViewportUnderMouse(SceneView view)
        {
            object motion = typeof(SceneView).GetField("m_SceneViewMotion",
                BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(view);
            return (bool?)motion?.GetType()
                .GetProperty("viewportsUnderMouse",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(motion);
        }

        private static string DescribeSharedCameraPacket(Camera camera)
        {
            MethodInfo method = typeof(RadialGlobalRenderSystem).GetMethod(
                "TryGetSharedCameraPacket", BindingFlags.Static | BindingFlags.NonPublic);
            if (method == null)
            {
                return "<method-unavailable>";
            }

            object[] args = { camera.GetEntityId(), null };
            try
            {
                if (method.Invoke(null, args) is not true || args[1] == null)
                {
                    return "<none>";
                }

                object packet = args[1];
                BindingFlags fields = BindingFlags.Instance | BindingFlags.Public |
                                      BindingFlags.NonPublic;
                object state = packet.GetType().GetField("State", fields)?.GetValue(packet);
                object center = packet.GetType().GetField("LogicalCenter", fields)?.GetValue(packet);
                object hasCenter = packet.GetType().GetField("HasLogicalCenter", fields)?.GetValue(packet);
                return "state:" + (state?.ToString() ?? "<none>") +
                       "/center:" + (center?.ToString() ?? "<none>") +
                       "/hasCenter:" + (hasCenter?.ToString() ?? "<none>");
            }
            catch (Exception exception)
            {
                return "<" + exception.GetType().Name + ">";
            }
        }

        private static void CaptureSceneGuiInput(SceneView view)
        {
            Event input = Event.current;
            if (input == null || (input.rawType != EventType.MouseMove &&
                                  input.rawType != EventType.MouseDown &&
                                  input.rawType != EventType.MouseUp))
            {
                return;
            }

            switch (input.rawType)
            {
                case EventType.MouseMove: s_MoveCount++; break;
                case EventType.MouseDown:
                    s_DownCount++;
                    s_ViewportOnLastDown = GetViewportUnderMouse(view) == true;
                    break;
                case EventType.MouseUp: s_UpCount++; break;
            }

            s_LastInput = input.rawType + "@" + input.mousePosition.ToString("F0") +
                          "/viewport=" + (GetViewportUnderMouse(view) == true ? 1 : 0) +
                          "/nearest=" + HandleUtility.nearestControl;
        }

        private static readonly float3 GoodEye = new(-1980f, 2360f, -2890f);
        private static readonly Quaternion ReportedRotation =
            Quaternion.Euler(14.241244f, 345.17703f, 6.8821263f);

        public static string SetNativeSelectionOutlineForProbe(bool visible)
        {
            bool applied = Omni.Logical.SceneViewViewportController
                .TrySetSelectionOutlineSettingForTesting(visible);
            if (applied)
            {
                SceneView.RepaintAll();
            }

            return "dots-radial-outline-probe: requested=" + (visible ? 1 : 0) +
                   ", applied=" + (applied ? 1 : 0);
        }

        public static string ApplyReportedPose()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                return "dots-radial-sceneview-pose: no active Scene View.";
            }

            if (!Omni.Logical.Position3.TryFromFloat3(
                    GoodEye, out Omni.Logical.Position3 logicalEye))
            {
                return "dots-radial-sceneview-pose: could not construct the reported Logical eye.";
            }

            if (!Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    sceneView, logicalEye, ReportedRotation))
            {
                return "dots-radial-sceneview-pose: Scene View rejected the reported pose.";
            }

            sceneView.Repaint();
            Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                sceneView, out Omni.Logical.Position3 rereadEye);
            return string.Format(
                CultureInfo.InvariantCulture,
                "dots-radial-sceneview-pose: requestedEye={0}, rereadEye={1}, rotation={2}",
                logicalEye,
                rereadEye,
                sceneView.rotation.eulerAngles);
        }

        public static string DescribeRuntimeState()
        {
            var text = new StringBuilder();
            SceneView sceneView = SceneView.lastActiveSceneView;
            Camera camera = sceneView != null ? sceneView.camera : null;
            text.Append("dots-radial-runtime-state: isPlaying=")
                .Append(EditorApplication.isPlaying ? 1 : 0);
            if (camera == null)
            {
                return text.Append(", sceneViewCamera=<none>").ToString();
            }

            bool hasLogicalEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 logicalEye);
            Omni.Editor.State.OmniViewState viewState =
                Omni.Editor.State.OmniViewStateRegistry.GetOrCreate(sceneView);
            bool? viewportUnderMouse = GetViewportUnderMouse(sceneView);
            text.Append(", cameraId=")
                .Append(EntityId.ToULong(camera.GetEntityId()))
                .Append(", cameraPosition=").Append(camera.transform.position.ToString("R"))
                .Append(", renderer=")
                .Append(camera.GetUniversalAdditionalCameraData()?.scriptableRenderer?.GetType().Name ?? "<none>")
                .Append(", sharedPacket=").Append(DescribeSharedCameraPacket(camera))
                .Append(", standardDisplay=").Append(viewState.StandardDisplayMode)
                .Append(", radialDisplay=").Append(viewState.RadialDisplayMode)
                .Append(", selfCenteredRadial=")
                .Append(viewState.IsSelfCenteredRadialSceneViewActive ? 1 : 0)
                .Append(", logicalEye=").Append(hasLogicalEye ? logicalEye.ToString() : "<none>")
                .Append(", rotation=").Append(sceneView.rotation.eulerAngles.ToString("R"))
                .Append(", sceneSize=")
                .Append(sceneView.size.ToString("R", CultureInfo.InvariantCulture))
                .Append(", pivot=").Append(sceneView.pivot.ToString("R"))
                .Append(", sceneWindowRect=").Append(sceneView.position.ToString("R"))
                .Append(", cameraPixels=")
                .Append(camera.pixelWidth).Append('x').Append(camera.pixelHeight)
                .Append(", scene2DMode=").Append(sceneView.in2DMode ? 1 : 0)
                .Append(", cameraOrtho=").Append(camera.orthographic ? 1 : 0)
                .Append(", cameraCullingMask=")
                .Append(camera.cullingMask.ToString("X8", CultureInfo.InvariantCulture))
                .Append(", focusedSceneView=")
                .Append(ReferenceEquals(EditorWindow.focusedWindow, sceneView) ? 1 : 0)
                .Append(", lastActiveSceneView=")
                .Append(ReferenceEquals(SceneView.lastActiveSceneView, sceneView) ? 1 : 0)
                .Append(", currentTool=").Append(Tools.current)
                .Append(", viewToolActive=")
                .Append(typeof(Tools).GetProperty("viewToolActive",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.GetValue(null)?.ToString() ?? "<unavailable>")
                .Append(", guiHotControl=").Append(GUIUtility.hotControl)
                .Append(", guiNearestControl=").Append(HandleUtility.nearestControl)
                .Append(", viewportUnderMouse=")
                .Append(viewportUnderMouse?.ToString() ?? "<unavailable>")
                .Append(", mouseOverWindow=")
                .Append(EditorWindow.mouseOverWindow?.GetType().Name ?? "<none>")
                .Append(", inputEvents=").Append(s_EnterCount).Append('/')
                .Append(s_LeaveCount).Append('/')
                .Append(s_MoveCount).Append('/')
                .Append(s_DownCount).Append('/')
                .Append(s_UpCount)
                .Append(", inputLast=").Append(s_LastInput)
                .Append(", viewportOnLastDown=")
                .Append(s_ViewportOnLastDown ? 1 : 0)
                .Append(", omniPanelPicking={")
                .Append(Omni.Logical.LinearReferenceMeshRenderer.SelfCenteredPickingDiagnostic)
                .Append('}')
                .Append(", selectionBrgCount=")
                .Append(DotsRadialSelectionOnlyBrg.RegisteredEntityCount)
                .Append(", selectionBrgEntities=")
                .Append(DotsRadialSelectionOnlyBrg.RegisteredEntityIndices)
                .Append(", selectionBrgPicking=")
                .Append(DotsRadialSelectionOnlyBrg.PickingDiagnostics)
                .Append(", nativePickingPriority=")
                .Append(Omni.Editor.Overlay.OmniSceneViewNativePickingPriorityRegistry.HasPriority(sceneView))
                .Append(", selectionBrgPriority={")
                .Append(DotsRadialSelectionOnlyBrg.DescribeNativePriority(camera))
                .Append('}')
                .Append(", selectionBrgMesh=")
                .Append(DotsRadialSelectionOnlyBrg.RegisteredMeshStats)
                .Append(", selectionBrgError=")
                .Append(DotsRadialSelectionOnlyBrg.LastError);

            UnityEngine.Object selected = Selection.activeObject;
            text.Append(", selectionType=")
                .Append(selected != null ? selected.GetType().FullName : "<none>")
                .Append(", selectionName=")
                .Append(selected != null ? selected.name : "<none>")
                .Append(", selectionCount=").Append(Selection.objects.Length)
                .Append(", selectionGameObjects=").Append(Selection.gameObjects.Length)
                .Append(", hierarchySync=").Append(
                    Omni.Editor.SceneViewNavigation.OmniHierarchySelectionSynchronizer.LastSyncDiagnostic)
                .Append(", hierarchyDoubleClickRevision=").Append(
                    Omni.Logical.SceneViewViewportController.HierarchyDoubleClickObservedRevision)
                .Append(", hierarchyAttachedViews=").Append(
                    Omni.Logical.SceneViewViewportController.AttachedHierarchyViewsCount)
                .Append(", hierarchyPointer=").Append(
                    Omni.Logical.SceneViewViewportController.LastHierarchyPointerDiagnostic)
                .Append(", outlineRoute=").Append(
                    Omni.Editor.Viewport.OmniSelectionOutline.CurrentRoute)
                .Append(", focusKey=")
                .Append(Omni.Logical.SceneViewViewportController.LastFocusKeyDiagnostic);
            if (Omni.Logical.SceneViewViewportController.TryGetSelectionOutlineSettingForTesting(
                    out bool nativeOutline))
            {
                text.Append(", nativeOutline=").Append(nativeOutline ? 1 : 0);
            }
            if (selected != null)
            {
                if (selected.GetType().FullName ==
                    "Unity.Entities.Editor.EntitySelectionProxy")
                {
                    try
                    {
                        Type proxyType = selected.GetType();
                        object selectedEntity = proxyType.GetProperty("Entity")?.GetValue(selected);
                        object selectedWorld = proxyType.GetProperty("World")?.GetValue(selected);
                        text.Append(", selectedEntity=")
                            .Append(selectedEntity?.ToString() ?? "<unavailable>");
                        if (selectedWorld is World selectedProxyWorld && selectedProxyWorld.IsCreated)
                        {
                            text.Append(", selectedWorld=")
                                .Append(selectedProxyWorld.Name).Append('#')
                                .Append(selectedProxyWorld.SequenceNumber);
                            if (selectedEntity is Entity entity &&
                                selectedProxyWorld.EntityManager.Exists(entity) &&
                                selectedProxyWorld.EntityManager.HasComponent<DotsRadialLogicalPose>(entity))
                            {
                                text.Append(", selectedStableId=")
                                    .Append(selectedProxyWorld.EntityManager
                                        .GetComponentData<DotsRadialLogicalPose>(entity)
                                        .StableId);
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        text.Append(", selectedProxyDiagnostic=")
                            .Append(exception.GetType().Name);
                    }
                }

                Omni.Editor.SceneViewNavigation.OmniNavigationSelectionTargetResolution resolution =
                    Omni.Editor.SceneViewNavigation.OmniApproachDriver.ResolveNavigationTarget(
                        sceneView,
                        selected,
                        out Omni.Editor.SceneViewNavigation.OmniNavigationTarget navigationTarget);
                text.Append(", selectionResolution=").Append(resolution);
                if (resolution ==
                    Omni.Editor.SceneViewNavigation.OmniNavigationSelectionTargetResolution.Resolved)
                {
                    text.Append(", selectionLogicalPosition=").Append(navigationTarget.Position)
                        .Append(", selectionLogicalDiameter=").Append(navigationTarget.Diameter);
                }

                HierarchyWindow[] windows =
                    Resources.FindObjectsOfTypeAll<HierarchyWindow>();
                text.Append(", hierarchyViews=").Append(windows.Length);
                foreach (HierarchyWindow window in windows)
                {
                    HierarchyView view = window != null ? window.View : null;
                    if (view == null ||
                        !DotsRadialEntityNavigationBridge.TryResolveRegisteredHierarchyNode(
                            selected, view, out HierarchyNode node))
                    {
                        text.Append(", hierarchyNode=<unavailable>");
                        continue;
                    }

                    text.Append(", hierarchyNode=").Append(node)
                        .Append(", hierarchySelected=").Append(view.IsSelected(in node) ? 1 : 0);
                }
            }

            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.path == DotsRadialSampleBuilder.ThreeDimensionalScenePath)
            {
                foreach (GameObject root in activeScene.GetRootGameObjects())
                {
                    DotsRadialBootstrap owner =
                        root.GetComponentInChildren<DotsRadialBootstrap>(false);
                    if (owner == null)
                    {
                        continue;
                    }

                    var targets = new List<DotsRadialExplanationTarget>(22);
                    owner.CollectExplanationTargets(targets);
                    text.Append(", shaderProjection=[");
                    foreach (DotsRadialExplanationTarget target in targets)
                    {
                        Omni.Logical.Position3 targetPosition = target.Position;
                        if (target.Kind != DotsRadialExplanationKind.ShaderExhibit ||
                            !Omni.Logical.SceneViewViewportController.TryProjectTrackballPosition(
                                sceneView, in targetPosition, out Vector3 _,
                                out Vector2 pixel, out float depth))
                        {
                            continue;
                        }

                        text.Append(target.Title).Append('@')
                            .Append(pixel.ToString("F0"))
                            .Append('/').Append(depth.ToString("F1", CultureInfo.InvariantCulture))
                            .Append('/').Append(target.RouteLabel).Append('|');
                    }
                    text.Append(']');
                    break;
                }
            }

            if (Omni.Logical.SceneViewViewportController.TryGetFocusFrameSelectionForTesting(
                    sceneView, out UnityEngine.Object framed, out bool nearFrame))
            {
                text.Append(", framedType=")
                    .Append(framed != null ? framed.GetType().FullName : "<none>")
                    .Append(", framedNear=").Append(nearFrame ? 1 : 0);
            }

            World world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                return text.Append(", world=<none>").ToString();
            }

            EntitiesGraphicsSystem graphics =
                world.GetExistingSystemManaged<EntitiesGraphicsSystem>();
            if (graphics != null)
            {
                EntitiesGraphicsStats stats = graphics.Stats;
                text.Append(", egStats=")
                    .Append(stats.ChunkTotal).Append('/')
                    .Append(stats.ChunkCountFullyIn).Append('/')
                    .Append(stats.ChunkCountInstancesProcessed).Append('/')
                    .Append(stats.InstanceTests).Append('/')
                    .Append(stats.RenderedInstanceCount).Append('/')
                    .Append(stats.DrawCommandCount);
            }

            EntityManager manager = world.EntityManager;
            EntityQuery query = manager.CreateEntityQuery(
                ComponentType.ReadOnly<DotsRadialGalleryExhibit>(),
                ComponentType.ReadOnly<DotsRadialLogicalPose>(),
                ComponentType.ReadOnly<LocalToWorld>(),
                ComponentType.ReadOnly<RenderBounds>(),
                ComponentType.ReadOnly<WorldRenderBounds>());
            try
            {
                using NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
                using NativeArray<DotsRadialLogicalPose> poses =
                    query.ToComponentDataArray<DotsRadialLogicalPose>(Allocator.Temp);
                using NativeArray<LocalToWorld> localToWorld =
                    query.ToComponentDataArray<LocalToWorld>(Allocator.Temp);
                using NativeArray<RenderBounds> renderBounds =
                    query.ToComponentDataArray<RenderBounds>(Allocator.Temp);
                using NativeArray<WorldRenderBounds> worldBounds =
                    query.ToComponentDataArray<WorldRenderBounds>(Allocator.Temp);

                Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera.cullingMatrix);
                int frustumVisible = 0;
                text.Append(", galleryCount=").Append(entities.Length).Append(", gallery=[");
                for (int index = 0; index < entities.Length; index++)
                {
                    AABB bounds = worldBounds[index].Value;
                    var unityBounds = new Bounds(
                        ToVector3(bounds.Center),
                        ToVector3(bounds.Extents * 2f));
                    bool visible = GeometryUtility.TestPlanesAABB(planes, unityBounds);
                    if (visible)
                    {
                        frustumVisible++;
                    }

                    if (index > 0)
                    {
                        text.Append('|');
                    }
                    text.Append(poses[index].StableId)
                        .Append("@entity:").Append(entities[index].Index)
                        .Append("/proxy:").Append(localToWorld[index].Position)
                        .Append("/renderExt:").Append(renderBounds[index].Value.Extents)
                        .Append("/worldCenter:").Append(bounds.Center)
                        .Append("/worldExt:").Append(bounds.Extents)
                        .Append("/frustum:").Append(visible ? 1 : 0);
                }
                text.Append("], frustumVisible=").Append(frustumVisible);
            }
            finally
            {
                query.Dispose();
            }

            return text.ToString();
        }

        private static Vector3 ToVector3(float3 value) =>
            new(value.x, value.y, value.z);
    }
}

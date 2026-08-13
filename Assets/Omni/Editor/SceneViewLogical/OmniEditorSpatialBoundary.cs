using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.State;
using Omni.Editor.SceneViewRadial;
using ScaleSpace;
using ScaleSpace.Render;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.SceneViewLogical
{
    /// <summary>
    /// Unity標準編集空間の±10000m境界、ギズモロック、境界グリッドを一元管理します。
    /// Inspectorの数値編集とシリアライズ値には制限を加えません。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniEditorSpatialBoundary
    {
        internal const float Limit = 10000.0f;
        private const float MinimumGridPixelSpacing = 40.0f;
        private const int MaximumGridLinesPerAxis = 201;

        private static readonly float[] GridSteps = { 1.0f, 10.0f, 100.0f, 1000.0f };
        private static readonly List<Renderer> HiddenRenderers = new();
        private static readonly int[,] BoundaryEdges =
        {
            { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 },
            { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 },
            { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 },
        };
        private static readonly Vector3[] GuiLineBuffer = new Vector3[2];
        private static readonly GUIContent LockContent =
            EditorGUIUtility.IconContent("LockIcon-On", "±10000m編集境界外。Inspectorでは編集できます。");
        private static GUIStyle s_MeterLabelStyle;

        internal static int BoundaryEdgeCount => BoundaryEdges.GetLength(0);

        static OmniEditorSpatialBoundary()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            Camera.onPreCull += OnCameraPreCull;
            Camera.onPostRender += OnCameraPostRender;
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI += OnHierarchyItemGui;
            SceneView.duringSceneGui += OnSceneGui;
            AssemblyReloadEvents.beforeAssemblyReload += RestoreHiddenRenderers;
            EditorApplication.quitting += RestoreHiddenRenderers;
        }

        internal static bool ShouldLockGizmo(
            GameObject target, SceneViewWarpMode mode)
        {
            if (target == null)
            {
                return false;
            }

            if (mode == SceneViewWarpMode.Radial && HasLogicalOwner(target.transform))
            {
                return false;
            }

            return IsPositionOutside(target.transform) || IsScaleOutside(target.transform);
        }

        internal static bool IsPositionOutside(Transform transform)
        {
            if (transform == null)
            {
                return false;
            }

            Vector3 position = transform.position;
            return !IsFinite(position) ||
                Mathf.Abs(position.x) > Limit ||
                Mathf.Abs(position.y) > Limit ||
                Mathf.Abs(position.z) > Limit;
        }

        internal static bool IsScaleOutside(Transform transform)
        {
            if (transform == null)
            {
                return false;
            }

            Vector3 scale = transform.lossyScale;
            return !IsFinite(scale) ||
                Mathf.Abs(scale.x) > Limit ||
                Mathf.Abs(scale.y) > Limit ||
                Mathf.Abs(scale.z) > Limit;
        }

        private static void OnBeginCameraRendering(
            ScriptableRenderContext _, Camera camera) => ApplyCameraBoundary(camera);

        private static void OnEndCameraRendering(
            ScriptableRenderContext _, Camera camera) => RestoreHiddenRenderers();

        private static void OnCameraPreCull(Camera camera) => ApplyCameraBoundary(camera);

        private static void OnCameraPostRender(Camera camera) => RestoreHiddenRenderers();

        private static void ApplyCameraBoundary(Camera camera)
        {
            RestoreHiddenRenderers();
            if (!TryResolveSceneView(camera, out SceneView sceneView))
            {
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            SceneViewWarpMode mode = state != null
                ? state.SceneViewMode
                : SceneViewWarpMode.Unity;
            Renderer[] renderers = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || renderer.forceRenderingOff ||
                    !ShouldHideInSceneView(renderer.transform, mode))
                {
                    continue;
                }

                renderer.forceRenderingOff = true;
                HiddenRenderers.Add(renderer);
            }
        }

        private static bool ShouldHideInSceneView(
            Transform target, SceneViewWarpMode mode)
        {
            return target != null &&
                !(mode == SceneViewWarpMode.Radial && HasLogicalOwner(target)) &&
                IsPositionOutside(target);
        }

        private static void RestoreHiddenRenderers()
        {
            for (int i = 0; i < HiddenRenderers.Count; i++)
            {
                Renderer renderer = HiddenRenderers[i];
                if (renderer != null)
                {
                    renderer.forceRenderingOff = false;
                }
            }

            HiddenRenderers.Clear();
        }

        private static void OnHierarchyItemGui(EntityId entityId, Rect rowRect)
        {
            GameObject gameObject = EditorUtility.EntityIdToObject(entityId) as GameObject;
            if (gameObject == null ||
                !ShouldLockGizmo(gameObject, ResolveActiveMode()))
            {
                return;
            }

            var iconRect = new Rect(rowRect.xMax - 18.0f, rowRect.y, 18.0f, rowRect.height);
            GUI.Label(iconRect, LockContent);
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null)
            {
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            SceneViewWarpMode mode = state != null
                ? state.SceneViewMode
                : SceneViewWarpMode.Unity;
            DrawBoundaryGrid(sceneView, state, mode);

            GameObject[] selected = Selection.gameObjects;
            bool locked = false;
            for (int i = 0; i < selected.Length; i++)
            {
                locked |= ShouldLockGizmo(selected[i], mode);
            }

            if (locked && Event.current.type == EventType.Repaint)
            {
                Handles.BeginGUI();
                var rect = new Rect(8.0f, 46.0f, 34.0f, 34.0f);
                GUI.Box(rect, LockContent);
                Handles.EndGUI();
            }
        }

        private static void DrawBoundaryGrid(
            SceneView sceneView, OmniViewState state, SceneViewWarpMode mode)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            bool radial = mode == SceneViewWarpMode.Radial && state != null;
            RadialSettings curve = radial
                ? LogicalWarpCameraSelection.ResolveSceneViewCurve(state)
                : RadialSettings.Default;
            SceneViewLogicalRenderContext context = radial
                ? SceneViewLogicalViewportController.ResolveRenderContext(sceneView.camera)
                : SceneViewLogicalRenderContext.None;

            float step = ResolveGridStep(sceneView);
            float extent = Mathf.Min(
                Limit,
                Mathf.Max(step * 10.0f, sceneView.cameraDistance * 12.0f));
            extent = Mathf.Min(extent, step * ((MaximumGridLinesPerAxis - 1) * 0.5f));

            DrawPlaneGrid(sceneView, context, curve, radial, 0, step, extent);
            DrawPlaneGrid(sceneView, context, curve, radial, 1, step, extent);
            DrawPlaneGrid(sceneView, context, curve, radial, 2, step, extent);
            DrawSignedMeterLabels(sceneView, context, curve, radial, step, extent);
            DrawBoundaryCube(sceneView, context, curve, radial);
        }

        private static void DrawSignedMeterLabels(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            in RadialSettings curve,
            bool radial,
            float step,
            float extent)
        {
            float labelStep = step * 10.0f;
            int count = Mathf.FloorToInt(extent / labelStep);
            for (int i = -count; i <= count; i++)
            {
                if (i == 0)
                {
                    continue;
                }

                float value = i * labelStep;
                string signed = value.ToString("+0;-0;0") + "m";
                DrawMappedLabel(
                    sceneView, context, curve, radial,
                    new Vector3(value, 0.0f, 0.0f), signed + " X", Color.red);
                DrawMappedLabel(
                    sceneView, context, curve, radial,
                    new Vector3(0.0f, value, 0.0f), signed + " Y", Color.green);
                DrawMappedLabel(
                    sceneView, context, curve, radial,
                    new Vector3(0.0f, 0.0f, value), signed + " Z", Color.cyan);
            }
        }

        private static void DrawMappedLabel(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            in RadialSettings curve,
            bool radial,
            Vector3 logicalPoint,
            string text,
            Color color)
        {
            Vector3 displayPoint = logicalPoint;
            if (radial)
            {
                if (!context.IsActive ||
                    !context.TryGetLogicalCameraPosition(
                        sceneView.camera.transform, out LogicalPosition3 cameraPosition) ||
                    !TryMapPoint(
                        logicalPoint, cameraPosition, sceneView.camera.transform.position,
                        curve, out displayPoint))
                {
                    return;
                }
            }

            Vector3 guiPoint = HandleUtility.WorldToGUIPointWithDepth(displayPoint);
            if (guiPoint.z <= 0.0f || guiPoint.x < 0.0f || guiPoint.y < 0.0f ||
                guiPoint.x > sceneView.position.width || guiPoint.y > sceneView.position.height)
            {
                return;
            }

            s_MeterLabelStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
            };
            Color previous = s_MeterLabelStyle.normal.textColor;
            s_MeterLabelStyle.normal.textColor = color;
            Handles.Label(displayPoint, text, s_MeterLabelStyle);
            s_MeterLabelStyle.normal.textColor = previous;
        }

        private static float ResolveGridStep(SceneView sceneView)
        {
            Vector3 pivot = sceneView.pivot;
            for (int i = 0; i < GridSteps.Length; i++)
            {
                float step = GridSteps[i];
                Vector2 a = HandleUtility.WorldToGUIPoint(pivot);
                Vector2 b = HandleUtility.WorldToGUIPoint(pivot + sceneView.rotation * Vector3.right * step);
                if (Vector2.Distance(a, b) >= MinimumGridPixelSpacing)
                {
                    return step;
                }
            }

            return GridSteps[GridSteps.Length - 1];
        }

        private static void DrawPlaneGrid(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            in RadialSettings curve,
            bool radial,
            int plane,
            float step,
            float extent)
        {
            int count = Mathf.FloorToInt(extent / step);
            Color old = Handles.color;
            Handles.color = new Color(0.38f, 0.44f, 0.50f, 0.22f);
            for (int i = -count; i <= count; i++)
            {
                float coordinate = i * step;
                Vector3 a;
                Vector3 b;
                Vector3 c;
                Vector3 d;
                if (plane == 0)
                {
                    a = new Vector3(-extent, coordinate, 0); b = new Vector3(extent, coordinate, 0);
                    c = new Vector3(coordinate, -extent, 0); d = new Vector3(coordinate, extent, 0);
                }
                else if (plane == 1)
                {
                    a = new Vector3(-extent, 0, coordinate); b = new Vector3(extent, 0, coordinate);
                    c = new Vector3(coordinate, 0, -extent); d = new Vector3(coordinate, 0, extent);
                }
                else
                {
                    a = new Vector3(0, -extent, coordinate); b = new Vector3(0, extent, coordinate);
                    c = new Vector3(0, coordinate, -extent); d = new Vector3(0, coordinate, extent);
                }

                DrawMappedLine(sceneView, context, curve, radial, a, b);
                DrawMappedLine(sceneView, context, curve, radial, c, d);
            }

            Handles.color = old;
        }

        private static void DrawBoundaryCube(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            in RadialSettings curve,
            bool radial)
        {
            Vector3[] corners = new Vector3[8];
            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = new Vector3(
                    (i & 1) == 0 ? -Limit : Limit,
                    (i & 2) == 0 ? -Limit : Limit,
                    (i & 4) == 0 ? -Limit : Limit);
            }

            Vector3[] displayCorners = corners;
            if (radial)
            {
                if (!context.IsActive ||
                    !context.TryGetLogicalCameraPosition(
                        sceneView.camera.transform, out LogicalPosition3 cameraPosition))
                {
                    return;
                }

                displayCorners = new Vector3[corners.Length];
                for (int i = 0; i < corners.Length; i++)
                {
                    if (!TryMapPoint(
                            corners[i],
                            cameraPosition,
                            sceneView.camera.transform.position,
                            curve,
                            out displayCorners[i]))
                    {
                        return;
                    }
                }
            }

            Rect guiRect = new Rect(
                0.0f,
                0.0f,
                sceneView.position.width,
                sceneView.position.height);

            Handles.BeginGUI();
            Color old = Handles.color;
            Handles.color = new Color(1.0f, 0.55f, 0.08f, 0.75f);
            for (int i = 0; i < BoundaryEdges.GetLength(0); i++)
            {
                Vector3 worldA = displayCorners[BoundaryEdges[i, 0]];
                Vector3 worldB = displayCorners[BoundaryEdges[i, 1]];
                if (!TryProjectSegmentIgnoringClipPlanes(
                        sceneView.camera, guiRect, worldA, worldB, out Vector2 guiA, out Vector2 guiB) ||
                    !TryClipGuiSegmentToRect(guiRect, ref guiA, ref guiB))
                {
                    continue;
                }

                GuiLineBuffer[0] = guiA;
                GuiLineBuffer[1] = guiB;
                Handles.DrawAAPolyLine(1.0f, GuiLineBuffer);
            }

            Handles.color = old;
            Handles.EndGUI();

            Handles.color = Color.red;
            DrawMappedLine(sceneView, context, curve, radial, Vector3.zero, Vector3.right * Limit);
            Handles.color = Color.green;
            DrawMappedLine(sceneView, context, curve, radial, Vector3.zero, Vector3.up * Limit);
            Handles.color = Color.blue;
            DrawMappedLine(sceneView, context, curve, radial, Vector3.zero, Vector3.forward * Limit);
        }

        /// <summary>
        /// 3D線分をScene Viewの画面座標へ投影します。
        /// Near/Far Clip Planeによる判定は行わず、カメラ背面だけを安全に除外します。
        /// </summary>
        private static bool TryProjectSegmentIgnoringClipPlanes(
            Camera camera,
            Rect guiRect,
            Vector3 worldA,
            Vector3 worldB,
            out Vector2 guiA,
            out Vector2 guiB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            if (camera == null ||
                !TryClipSegmentToFrontHemisphere(
                    camera.worldToCameraMatrix, worldA, worldB, out worldA, out worldB))
            {
                return false;
            }

            return TryProjectPointIgnoringClipPlanes(
                       camera.worldToCameraMatrix,
                       camera.projectionMatrix,
                       guiRect,
                       worldA,
                       out guiA) &&
                   TryProjectPointIgnoringClipPlanes(
                       camera.worldToCameraMatrix,
                       camera.projectionMatrix,
                       guiRect,
                       worldB,
                       out guiB);
        }

        /// <summary>
        /// ワールド・ビュー行列と投影行列からGUI座標を求めます。
        /// 同次座標wだけを確認し、Near/Far Clip Planeのz範囲は確認しません。
        /// </summary>
        internal static bool TryProjectPointIgnoringClipPlanes(
            Matrix4x4 worldToCamera,
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 world,
            out Vector2 gui)
        {
            gui = Vector2.zero;
            Vector4 clip = projection * (worldToCamera * new Vector4(world.x, world.y, world.z, 1.0f));
            if (!IsFinite(clip) || clip.w <= 0.0001f ||
                guiRect.width <= 0.0f || guiRect.height <= 0.0f)
            {
                return false;
            }

            float inverseW = 1.0f / clip.w;
            float normalizedX = clip.x * inverseW;
            float normalizedY = clip.y * inverseW;
            gui = new Vector2(
                guiRect.xMin + (normalizedX + 1.0f) * 0.5f * guiRect.width,
                guiRect.yMin + (1.0f - (normalizedY + 1.0f) * 0.5f) * guiRect.height);
            return IsFinite(gui);
        }

        /// <summary>
        /// カメラ背面を横切る線分を、正のビュー深度側へ切り詰めます。
        /// </summary>
        internal static bool TryClipSegmentToFrontHemisphere(
            Matrix4x4 worldToCamera,
            Vector3 worldA,
            Vector3 worldB,
            out Vector3 clippedA,
            out Vector3 clippedB)
        {
            clippedA = worldA;
            clippedB = worldB;
            const float minimumDepth = 0.0001f;

            float depthA = -worldToCamera.MultiplyPoint3x4(worldA).z;
            float depthB = -worldToCamera.MultiplyPoint3x4(worldB).z;
            if (!float.IsFinite(depthA) || !float.IsFinite(depthB) ||
                (depthA <= minimumDepth && depthB <= minimumDepth))
            {
                return false;
            }

            if (depthA <= minimumDepth)
            {
                float t = (minimumDepth - depthA) / (depthB - depthA);
                clippedA = Vector3.Lerp(worldA, worldB, t);
            }

            if (depthB <= minimumDepth)
            {
                float t = (minimumDepth - depthB) / (depthA - depthB);
                clippedB = Vector3.Lerp(worldB, worldA, t);
            }

            return IsFinite(clippedA) && IsFinite(clippedB);
        }

        /// <summary>
        /// 画面矩形に対して2D線分をクリップします。
        /// これはScene Viewウィンドウ外への描画を防ぐためだけに使い、3Dクリップ面は扱いません。
        /// </summary>
        internal static bool TryClipGuiSegmentToRect(
            Rect rect,
            ref Vector2 a,
            ref Vector2 b)
        {
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            float t0 = 0.0f;
            float t1 = 1.0f;

            if (!ClipTest(-dx, a.x - rect.xMin, ref t0, ref t1) ||
                !ClipTest(dx, rect.xMax - a.x, ref t0, ref t1) ||
                !ClipTest(-dy, a.y - rect.yMin, ref t0, ref t1) ||
                !ClipTest(dy, rect.yMax - a.y, ref t0, ref t1))
            {
                return false;
            }

            Vector2 originalA = a;
            Vector2 originalB = b;
            a = Vector2.Lerp(originalA, originalB, t0);
            b = Vector2.Lerp(originalA, originalB, t1);
            return IsFinite(a) && IsFinite(b);
        }

        private static bool ClipTest(float p, float q, ref float t0, ref float t1)
        {
            if (Mathf.Abs(p) <= Mathf.Epsilon)
            {
                return q >= 0.0f;
            }

            float r = q / p;
            if (p < 0.0f)
            {
                if (r > t1)
                {
                    return false;
                }

                if (r > t0)
                {
                    t0 = r;
                }
            }
            else
            {
                if (r < t0)
                {
                    return false;
                }

                if (r < t1)
                {
                    t1 = r;
                }
            }

            return true;
        }

        private static void DrawMappedLine(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            in RadialSettings curve,
            bool radial,
            Vector3 logicalA,
            Vector3 logicalB)
        {
            if (!radial || !context.IsActive ||
                !context.TryGetLogicalCameraPosition(
                    sceneView.camera.transform, out LogicalPosition3 cameraPosition) ||
                !TryMapPoint(logicalA, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 a) ||
                !TryMapPoint(logicalB, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 b))
            {
                if (!radial)
                {
                    Handles.DrawLine(logicalA, logicalB);
                }

                return;
            }

            Handles.DrawLine(a, b);
        }

        private static bool TryMapPoint(
            Vector3 logicalPoint,
            in LogicalPosition3 cameraPosition,
            Vector3 physicalCameraPosition,
            in RadialSettings curve,
            out Vector3 mapped)
        {
            mapped = Vector3.zero;
            if (!LogicalScalar.TryFromDouble(logicalPoint.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(logicalPoint.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(logicalPoint.z, out LogicalScalar z) ||
                !LogicalPosition3.TryDifference(
                    new LogicalPosition3(new LogicalVector3(x, y, z)),
                    cameraPosition,
                    out LogicalVector3 difference) ||
                !curve.TryMap(
                    new Unity.Mathematics.double3(
                        difference.X.ToDouble(),
                        difference.Y.ToDouble(),
                        difference.Z.ToDouble()),
                    out Unity.Mathematics.double3 radial))
            {
                return false;
            }

            mapped = physicalCameraPosition + new Vector3(
                (float)radial.x, (float)radial.y, (float)radial.z);
            return IsFinite(mapped);
        }

        private static SceneViewWarpMode ResolveActiveMode()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            OmniViewState state = sceneView != null
                ? OmniViewStateRegistry.GetOrCreate(sceneView)
                : null;
            return state != null ? state.SceneViewMode : SceneViewWarpMode.Unity;
        }

        private static bool HasLogicalOwner(Transform transform) =>
            transform != null && transform.GetComponentInParent<LogicalTransform>(true) != null;

        private static bool TryResolveSceneView(Camera camera, out SceneView sceneView)
        {
            foreach (SceneView candidate in SceneView.sceneViews)
            {
                if (candidate != null && candidate.camera == camera)
                {
                    sceneView = candidate;
                    return true;
                }
            }

            sceneView = null;
            return false;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector4 value) =>
            float.IsFinite(value.x) &&
            float.IsFinite(value.y) &&
            float.IsFinite(value.z) &&
            float.IsFinite(value.w);
    }
}

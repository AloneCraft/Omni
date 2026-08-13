using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.State;
using Omni.Editor.SceneViewRadial;
using ScaleSpace;
using ScaleSpace.Render;
using UnityEditor;
using Unity.Mathematics;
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
        internal const float FloatLimit = 10000.0f;
        /// <summary>論理座標として表現可能な配置範囲の正側上限です。</summary>
        internal static readonly LogicalScalar LogicalLimit = LogicalScalar.MaxValue;
        private const float MinimumGridPixelSpacing = 40.0f;
        private const int MaximumGridLinesPerAxis = 201;
        private const float CoarseGridStep = 1000.0f;
        private const int RadialLineSegmentCount = 16;

        private static readonly float[] GridSteps = { 1.0f, 10.0f, 100.0f, 1000.0f };
        private static readonly List<Renderer> HiddenRenderers = new();
        private static readonly int[,] BoundaryEdges =
        {
            { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 },
            { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 },
            { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 },
        };
        private static readonly Vector3[] GuiLineBuffer = new Vector3[2];
        private static readonly Vector3[] RadialLineBuffer = new Vector3[RadialLineSegmentCount + 1];
        private static readonly List<double> RadialGraduationBuffer = new();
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
                Mathf.Abs(position.x) > FloatLimit ||
                Mathf.Abs(position.y) > FloatLimit ||
                Mathf.Abs(position.z) > FloatLimit;
        }

        internal static bool IsScaleOutside(Transform transform)
        {
            if (transform == null)
            {
                return false;
            }

            Vector3 scale = transform.lossyScale;
            return !IsFinite(scale) ||
                Mathf.Abs(scale.x) > FloatLimit ||
                Mathf.Abs(scale.y) > FloatLimit ||
                Mathf.Abs(scale.z) > FloatLimit;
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
            Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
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

            if (radial)
            {
                DrawRadialGrid(sceneView, state, context, curve);
            }
            else
            {
                DrawStandardGrid(sceneView, state);
            }

            DrawBoundaryCube(sceneView, context, curve, radial);
        }

        /// <summary>
        /// 標準Scene ViewではFloatLimit全域の粗い格子と、近傍の詳細格子を必要に応じて重ねます。
        /// </summary>
        private static void DrawStandardGrid(SceneView sceneView, OmniViewState state)
        {
            float step = ResolveGridStep(sceneView);
            float nearExtent = ResolveNearGridExtent(sceneView, step);
            SpatialGridDisplayMode displayMode = state != null
                ? state.SpatialGridDisplayMode
                : SpatialGridDisplayMode.Adaptive;

            if (displayMode == SpatialGridDisplayMode.Full)
            {
                DrawFloatGridPlanes(sceneView, step, FloatLimit);
            }
            else if (displayMode == SpatialGridDisplayMode.Coarse)
            {
                DrawFloatGridPlanes(sceneView, CoarseGridStep, FloatLimit);
            }
            else
            {
                DrawFloatGridPlanes(sceneView, CoarseGridStep, FloatLimit);
                DrawFloatGridPlanes(sceneView, step, nearExtent);
            }

            DrawSignedMeterLabels(
                sceneView,
                SceneViewLogicalRenderContext.None,
                RadialSettings.Default,
                false,
                step,
                nearExtent);
        }

        /// <summary>
        /// 対数Scene ViewではFloatLimit内のメートル格子と、その外側の対数補助線を描画します。
        /// </summary>
        private static void DrawRadialGrid(
            SceneView sceneView,
            OmniViewState state,
            in SceneViewLogicalRenderContext context,
            in RadialSettings curve)
        {
            if (!context.IsActive || !context.TryGetLogicalCameraPosition(
                    sceneView.camera.transform, out LogicalPosition3 cameraPosition))
            {
                return;
            }

            float step = ResolveGridStep(sceneView);
            float nearExtent = ResolveNearGridExtent(sceneView, step);
            for (int plane = 0; plane < 3; plane++)
            {
                DrawPlaneGrid(sceneView, context, curve, true, plane, step, nearExtent);
            }

            DrawSignedMeterLabels(sceneView, context, curve, true, step, nearExtent);

            RadialGraduationBuffer.Clear();
            GetRadialGraduationValues(
                state != null ? state.RadialGridGraduation : RadialGridGraduation.Decimal,
                RadialGraduationBuffer);
            for (int i = 0; i < RadialGraduationBuffer.Count; i++)
            {
                if (!LogicalScalar.TryFromDouble(RadialGraduationBuffer[i], out LogicalScalar coordinate))
                {
                    continue;
                }

                DrawRadialGraduationPlanes(sceneView, cameraPosition, curve, coordinate);
                if (LogicalScalar.TryNegate(coordinate, out LogicalScalar negative))
                {
                    DrawRadialGraduationPlanes(sceneView, cameraPosition, curve, negative);
                }

                DrawRadialGraduationLabels(
                    sceneView,
                    cameraPosition,
                    curve,
                    coordinate,
                    state != null ? state.RadialGridGraduation : RadialGridGraduation.Decimal);
            }
        }

        private static float ResolveNearGridExtent(SceneView sceneView, float step)
        {
            float extent = Mathf.Min(
                FloatLimit,
                Mathf.Max(step * 10.0f, sceneView.cameraDistance * 12.0f));
            return Mathf.Min(extent, step * ((MaximumGridLinesPerAxis - 1) * 0.5f));
        }

        private static void DrawFloatGridPlanes(SceneView sceneView, float step, float extent)
        {
            for (int plane = 0; plane < 3; plane++)
            {
                DrawPlaneGrid(
                    sceneView,
                    SceneViewLogicalRenderContext.None,
                    RadialSettings.Default,
                    false,
                    plane,
                    step,
                    extent);
            }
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

        /// <summary>
        /// 指定した基数でFloatLimit外からLogicalLimitまでの正側目盛りを生成します。
        /// </summary>
        internal static void GetRadialGraduationValues(
            RadialGridGraduation graduation,
            List<double> values)
        {
            if (values == null)
            {
                return;
            }

            values.Clear();
            double limit = LogicalLimit.ToDouble();
            if (!double.IsFinite(limit) || limit <= FloatLimit)
            {
                return;
            }

            double factor = graduation == RadialGridGraduation.Binary ? 2.0 : 10.0;
            double value = graduation == RadialGridGraduation.Binary
                ? Math.Pow(2.0, Math.Ceiling(Math.Log(FloatLimit, 2.0)))
                : Math.Pow(10.0, Math.Ceiling(Math.Log10(FloatLimit)));
            if (value <= FloatLimit)
            {
                value *= factor;
            }

            while (value <= limit && double.IsFinite(value))
            {
                values.Add(value);
                if (value > limit / factor)
                {
                    break;
                }

                value *= factor;
            }

            if (values.Count == 0 || values[values.Count - 1] < limit)
            {
                values.Add(limit);
            }
        }

        private static void DrawRadialGraduationPlanes(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalScalar coordinate)
        {
            Color previous = Handles.color;
            Handles.color = new Color(0.40f, 0.62f, 0.78f, 0.34f);
            for (int plane = 0; plane < 3; plane++)
            {
                DrawRadialPlaneLines(sceneView, cameraPosition, curve, plane, coordinate);
            }

            Handles.color = previous;
        }

        private static void DrawRadialPlaneLines(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            int plane,
            in LogicalScalar coordinate)
        {
            if (!LogicalScalar.TryNegate(LogicalLimit, out LogicalScalar negativeLimit))
            {
                return;
            }

            LogicalScalar zero = LogicalScalar.Zero;
            if (plane == 0)
            {
                DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                    new LogicalPosition3(new LogicalVector3(negativeLimit, coordinate, zero)),
                    new LogicalPosition3(new LogicalVector3(LogicalLimit, coordinate, zero)));
                DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                    new LogicalPosition3(new LogicalVector3(coordinate, negativeLimit, zero)),
                    new LogicalPosition3(new LogicalVector3(coordinate, LogicalLimit, zero)));
                return;
            }

            if (plane == 1)
            {
                DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                    new LogicalPosition3(new LogicalVector3(negativeLimit, zero, coordinate)),
                    new LogicalPosition3(new LogicalVector3(LogicalLimit, zero, coordinate)));
                DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                    new LogicalPosition3(new LogicalVector3(coordinate, zero, negativeLimit)),
                    new LogicalPosition3(new LogicalVector3(coordinate, zero, LogicalLimit)));
                return;
            }

            DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(zero, negativeLimit, coordinate)),
                new LogicalPosition3(new LogicalVector3(zero, LogicalLimit, coordinate)));
            DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(zero, coordinate, negativeLimit)),
                new LogicalPosition3(new LogicalVector3(zero, coordinate, LogicalLimit)));
        }

        private static void DrawRadialGraduationLabels(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalScalar value,
            RadialGridGraduation graduation)
        {
            string magnitude = value.ToString();
            DrawRadialLabel(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(value, LogicalScalar.Zero, LogicalScalar.Zero)),
                magnitude, Color.red);
            DrawRadialLabel(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, value, LogicalScalar.Zero)),
                magnitude, Color.green);
            DrawRadialLabel(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, value)),
                magnitude, Color.cyan);
        }

        private static void DrawBoundaryCube(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            in RadialSettings curve,
            bool radial)
        {
            Vector3[] displayCorners = new Vector3[8];
            if (radial)
            {
                if (!context.IsActive ||
                    !context.TryGetLogicalCameraPosition(
                        sceneView.camera.transform, out LogicalPosition3 cameraPosition))
                {
                    return;
                }

                if (!LogicalScalar.TryNegate(LogicalLimit, out LogicalScalar negativeLimit))
                {
                    return;
                }

                for (int i = 0; i < displayCorners.Length; i++)
                {
                    var corner = new LogicalPosition3(new LogicalVector3(
                        (i & 1) == 0 ? negativeLimit : LogicalLimit,
                        (i & 2) == 0 ? negativeLimit : LogicalLimit,
                        (i & 4) == 0 ? negativeLimit : LogicalLimit));
                    if (!TryMapLogicalPoint(
                            corner,
                            cameraPosition,
                            sceneView.camera.transform.position,
                            curve,
                            out displayCorners[i]))
                    {
                        return;
                    }
                }
            }
            else
            {
                for (int i = 0; i < displayCorners.Length; i++)
                {
                    displayCorners[i] = new Vector3(
                        (i & 1) == 0 ? -FloatLimit : FloatLimit,
                        (i & 2) == 0 ? -FloatLimit : FloatLimit,
                        (i & 4) == 0 ? -FloatLimit : FloatLimit);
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

            DrawCoordinateAxes(sceneView, context, curve, radial);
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
            if (!radial)
            {
                Handles.DrawLine(logicalA, logicalB);
                return;
            }

            if (!context.IsActive ||
                !context.TryGetLogicalCameraPosition(
                    sceneView.camera.transform, out LogicalPosition3 cameraPosition) ||
                !TryCreateLogicalPosition(logicalA, out LogicalPosition3 start) ||
                !TryCreateLogicalPosition(logicalB, out LogicalPosition3 end))
            {
                return;
            }

            DrawRadialLogicalLine(sceneView, cameraPosition, curve, start, end);
        }

        private static bool TryCreateLogicalPosition(Vector3 value, out LogicalPosition3 position)
        {
            position = LogicalPosition3.Zero;
            if (!LogicalScalar.TryFromDouble(value.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(value.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(value.z, out LogicalScalar z))
            {
                return false;
            }

            position = new LogicalPosition3(new LogicalVector3(x, y, z));
            return true;
        }

        private static void DrawCoordinateAxes(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            in RadialSettings curve,
            bool radial)
        {
            if (!radial)
            {
                Handles.color = Color.red;
                Handles.DrawLine(Vector3.left * FloatLimit, Vector3.right * FloatLimit);
                Handles.color = Color.green;
                Handles.DrawLine(Vector3.down * FloatLimit, Vector3.up * FloatLimit);
                Handles.color = Color.blue;
                Handles.DrawLine(Vector3.back * FloatLimit, Vector3.forward * FloatLimit);
                return;
            }

            if (!context.IsActive || !context.TryGetLogicalCameraPosition(
                    sceneView.camera.transform, out LogicalPosition3 cameraPosition) ||
                !LogicalScalar.TryNegate(LogicalLimit, out LogicalScalar negativeLimit))
            {
                return;
            }

            Handles.color = Color.red;
            DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(negativeLimit, LogicalScalar.Zero, LogicalScalar.Zero)),
                new LogicalPosition3(new LogicalVector3(LogicalLimit, LogicalScalar.Zero, LogicalScalar.Zero)));
            Handles.color = Color.green;
            DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, negativeLimit, LogicalScalar.Zero)),
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalLimit, LogicalScalar.Zero)));
            Handles.color = Color.blue;
            DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, negativeLimit)),
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, LogicalLimit)));
        }

        private static void DrawRadialLogicalLine(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 start,
            in LogicalPosition3 end)
        {
            int count = 0;
            for (int i = 0; i <= RadialLineSegmentCount; i++)
            {
                LogicalPosition3 point = i == 0 ? start :
                    i == RadialLineSegmentCount ? end :
                    InterpolateLogicalPosition(start, end, (double)i / RadialLineSegmentCount);
                if (!TryMapLogicalPoint(
                        point,
                        cameraPosition,
                        sceneView.camera.transform.position,
                        curve,
                        out Vector3 mapped))
                {
                    return;
                }

                RadialLineBuffer[count++] = mapped;
            }

            if (count >= 2)
            {
                Handles.DrawAAPolyLine(1.0f, RadialLineBuffer);
            }
        }

        private static LogicalPosition3 InterpolateLogicalPosition(
            in LogicalPosition3 start,
            in LogicalPosition3 end,
            double t)
        {
            return new LogicalPosition3(new LogicalVector3(
                InterpolateLogicalScalar(start.Value.X, end.Value.X, t),
                InterpolateLogicalScalar(start.Value.Y, end.Value.Y, t),
                InterpolateLogicalScalar(start.Value.Z, end.Value.Z, t)));
        }

        private static LogicalScalar InterpolateLogicalScalar(
            in LogicalScalar start,
            in LogicalScalar end,
            double t)
        {
            if (t <= 0.0)
            {
                return start;
            }

            if (t >= 1.0)
            {
                return end;
            }

            double value = start.ToDouble() + ((end.ToDouble() - start.ToDouble()) * t);
            return LogicalScalar.TryFromDouble(value, out LogicalScalar result)
                ? result
                : LogicalScalar.Zero;
        }

        private static void DrawRadialLabel(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 logicalPoint,
            string text,
            Color color)
        {
            if (!TryMapLogicalPoint(
                    logicalPoint,
                    cameraPosition,
                    sceneView.camera.transform.position,
                    curve,
                    out Vector3 displayPoint))
            {
                return;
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
                !LogicalScalar.TryFromDouble(logicalPoint.z, out LogicalScalar z))
            {
                return false;
            }

            return TryMapLogicalPoint(
                new LogicalPosition3(new LogicalVector3(x, y, z)),
                cameraPosition,
                physicalCameraPosition,
                curve,
                out mapped);
        }

        /// <summary>
        /// 論理座標をScene Viewの描画位置へ写像します。
        /// 通常は固定小数点差分で下位桁を維持し、差分だけが表現範囲を超える極端な境界では
        /// double差分へ退避して境界線の表示を優先します。
        /// </summary>
        internal static bool TryMapLogicalPoint(
            in LogicalPosition3 logicalPoint,
            in LogicalPosition3 cameraPosition,
            Vector3 physicalCameraPosition,
            in RadialSettings curve,
            out Vector3 mapped)
        {
            mapped = Vector3.zero;
            double3 relative;
            if (LogicalPosition3.TryDifference(logicalPoint, cameraPosition, out LogicalVector3 exact))
            {
                relative = new double3(exact.X.ToDouble(), exact.Y.ToDouble(), exact.Z.ToDouble());
            }
            else
            {
                relative = new double3(
                    logicalPoint.Value.X.ToDouble() - cameraPosition.Value.X.ToDouble(),
                    logicalPoint.Value.Y.ToDouble() - cameraPosition.Value.Y.ToDouble(),
                    logicalPoint.Value.Z.ToDouble() - cameraPosition.Value.Z.ToDouble());
            }

            if (!math.all(math.isfinite(relative)) ||
                !TryMapWithGpuViewScale(relative, curve, out double3 radial))
            {
                return false;
            }

            mapped = physicalCameraPosition + new Vector3(
                (float)radial.x,
                (float)radial.y,
                (float)radial.z);
            return IsFinite(mapped);
        }

        /// <summary>
        /// GPUのlog2ViewScale経路と同じ指数飽和で、論理相対座標をRadial描画座標へ写像します。
        /// </summary>
        private static bool TryMapWithGpuViewScale(
            double3 relative,
            in RadialSettings curve,
            out double3 mapped)
        {
            mapped = double3.zero;
            bool mappedBaseOk = curve.Mode == RadialMode.ThresholdLinearLog
                ? ScaleProjectionMath.TryMapHybridLinearLog(
                    relative, curve.LinearRadius, curve.RadialScale, out mapped)
                : ScaleProjectionMath.TryMapRadialLogarithmic(
                    relative, curve.RadialScale, out mapped);
            if (!mappedBaseOk)
            {
                mapped = double3.zero;
                return false;
            }

            double distance = math.length(mapped);
            if (!double.IsFinite(distance))
            {
                mapped = double3.zero;
                return false;
            }

            if (distance == 0.0)
            {
                return true;
            }

            double exponent = Math.Log(distance, 2.0) + curve.Log2ViewScale;
            double scaledDistance = Math.Pow(2.0, Math.Clamp(exponent, -126.0, 126.0));
            mapped = (mapped / distance) * scaledDistance;
            return math.all(math.isfinite(mapped));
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

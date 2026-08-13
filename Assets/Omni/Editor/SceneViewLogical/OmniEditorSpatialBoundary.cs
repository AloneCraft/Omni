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
        private const float AxisLineWidth = 2.0f;
        private const float GridLineWidth = 1.0f;
        private const float BoundaryLineWidth = 1.0f;
        private const float AxisEndpointRadiusPixels = 5.0f;
        private const int AxisEndpointSegments = 16;
        private const float OccludedOverlayAlpha = 0.5f;

        private static readonly float[] GridSteps = { 1.0f, 10.0f, 100.0f, 1000.0f };
        private static readonly List<Renderer> HiddenRenderers = new();
        private static readonly int[,] BoundaryEdges =
        {
            { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 },
            { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 },
            { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 },
        };
        private static readonly Vector3[] GuiLineBuffer = new Vector3[2];
        private static readonly Vector3[] CircleBuffer = new Vector3[AxisEndpointSegments + 1];
        private static readonly List<double> RadialGraduationBuffer = new();
        private static readonly List<ScreenOccluder> ScreenOccluders = new();
        private static readonly List<LineInterval> LineIntervals = new();
        private static readonly List<LineInterval> LineIntervalScratch = new();
        private static readonly List<LineInterval> OccludedLineIntervals = new();
        private static readonly List<Rect> LabelRects = new();
        private static readonly GUIContent LockContent =
            EditorGUIUtility.IconContent("LockIcon-On", "±10000m編集境界外。Inspectorでは編集できます。");
        private static GUIStyle s_MeterLabelStyle;
        private static readonly Vector2[] LabelOutlineOffsets =
        {
            new Vector2(-1.0f, -1.0f), new Vector2(0.0f, -1.0f), new Vector2(1.0f, -1.0f),
            new Vector2(-1.0f, 0.0f),                               new Vector2(1.0f, 0.0f),
            new Vector2(-1.0f, 1.0f),  new Vector2(0.0f, 1.0f),  new Vector2(1.0f, 1.0f),
        };
        internal static int BoundaryEdgeCount => BoundaryEdges.GetLength(0);
        /// <summary>正負3軸に描く中空円マーカーの合計数です。</summary>
        internal static int AxisEndpointCount => 6;
        /// <summary>対数線を曲線分割せず両端だけで2D化することを示します。</summary>
        internal static int ProjectedRadialLinePointCount => 2;

        private readonly struct ScreenOccluder
        {
            internal readonly Rect Rect;
            internal readonly float CenterDepth;

            internal ScreenOccluder(Rect rect, float centerDepth)
            {
                Rect = rect;
                CenterDepth = centerDepth;
            }
        }

        private readonly struct LineInterval
        {
            internal readonly float Start;
            internal readonly float End;

            internal LineInterval(float start, float end)
            {
                Start = start;
                End = end;
            }
        }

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
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.position.width, sceneView.position.height);
            LogicalPosition3 radialCameraPosition = LogicalPosition3.Zero;
            if (radial && !TryResolveRadialCameraPosition(sceneView, context, out radialCameraPosition))
            {
                return;
            }

            BuildScreenOccluders(sceneView, guiRect, radial, radialCameraPosition, curve);
            LabelRects.Clear();
            Handles.BeginGUI();
            try
            {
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
            finally
            {
                Handles.EndGUI();
            }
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
            Color xColor = GetGridAxisColor(state, 0);
            Color yColor = GetGridAxisColor(state, 1);
            Color zColor = GetGridAxisColor(state, 2);

            if (displayMode == SpatialGridDisplayMode.Full)
            {
                DrawFloatGridPlanes(sceneView, step, FloatLimit, xColor, yColor, zColor);
            }
            else if (displayMode == SpatialGridDisplayMode.Coarse)
            {
                DrawFloatGridPlanes(
                    sceneView, CoarseGridStep, FloatLimit, xColor, yColor, zColor);
            }
            else
            {
                DrawFloatGridPlanes(
                    sceneView, CoarseGridStep, FloatLimit, xColor, yColor, zColor);
                DrawFloatGridPlanes(
                    sceneView, step, nearExtent, xColor, yColor, zColor);
            }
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
            if (!TryResolveRadialCameraPosition(sceneView, context, out LogicalPosition3 cameraPosition))
            {
                return;
            }

            float step = ResolveGridStep(sceneView);
            float nearExtent = ResolveNearGridExtent(sceneView, step);
            Color xColor = GetGridAxisColor(state, 0);
            Color yColor = GetGridAxisColor(state, 1);
            Color zColor = GetGridAxisColor(state, 2);
            for (int plane = 0; plane < 3; plane++)
            {
                DrawPlaneGrid(
                    sceneView, context, curve, true, plane, step, nearExtent,
                    xColor, yColor, zColor);
            }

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

                DrawRadialGraduationPlanes(
                    sceneView, cameraPosition, curve, coordinate, xColor, yColor, zColor);
                if (LogicalScalar.TryNegate(coordinate, out LogicalScalar negative))
                {
                    DrawRadialGraduationPlanes(
                        sceneView, cameraPosition, curve, negative, xColor, yColor, zColor);
                    DrawRadialGraduationLabels(
                        sceneView,
                        cameraPosition,
                        curve,
                        negative,
                        state != null ? state.RadialGridGraduation : RadialGridGraduation.Decimal);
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

        private static void DrawFloatGridPlanes(
            SceneView sceneView, float step, float extent,
            Color xColor, Color yColor, Color zColor)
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
                    extent,
                    xColor,
                    yColor,
                    zColor);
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
            if (!radial)
            {
                DrawProjectedLabel(sceneView, logicalPoint, text, color);
                return;
            }

            if (!TryResolveRadialCameraPosition(sceneView, context, out LogicalPosition3 cameraPosition) ||
                !TryCreateLogicalPosition(logicalPoint, out LogicalPosition3 position))
            {
                return;
            }

            DrawProjectedLogicalLabel(sceneView, cameraPosition, curve, position, text, color);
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
            float extent,
            Color xColor,
            Color yColor,
            Color zColor)
        {
            int count = Mathf.FloorToInt(extent / step);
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

                Color firstColor;
                Color secondColor;
                if (plane == 0)
                {
                    firstColor = xColor;
                    secondColor = yColor;
                }
                else if (plane == 1)
                {
                    firstColor = xColor;
                    secondColor = zColor;
                }
                else
                {
                    firstColor = yColor;
                    secondColor = zColor;
                }

                DrawMappedLine(
                    sceneView, context, curve, radial, a, b, firstColor, GridLineWidth);
                DrawMappedLine(
                    sceneView, context, curve, radial, c, d, secondColor, GridLineWidth);
            }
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
            in LogicalScalar coordinate,
            Color xColor,
            Color yColor,
            Color zColor)
        {
            for (int plane = 0; plane < 3; plane++)
            {
                DrawRadialPlaneLines(
                    sceneView, cameraPosition, curve, plane, coordinate,
                    xColor, yColor, zColor);
            }
        }

        private static void DrawRadialPlaneLines(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            int plane,
            in LogicalScalar coordinate,
            Color xColor,
            Color yColor,
            Color zColor)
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
                    new LogicalPosition3(new LogicalVector3(LogicalLimit, coordinate, zero)), xColor, GridLineWidth);
                DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                    new LogicalPosition3(new LogicalVector3(coordinate, negativeLimit, zero)),
                    new LogicalPosition3(new LogicalVector3(coordinate, LogicalLimit, zero)), yColor, GridLineWidth);
                return;
            }

            if (plane == 1)
            {
                DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                    new LogicalPosition3(new LogicalVector3(negativeLimit, zero, coordinate)),
                    new LogicalPosition3(new LogicalVector3(LogicalLimit, zero, coordinate)), xColor, GridLineWidth);
                DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                    new LogicalPosition3(new LogicalVector3(coordinate, zero, negativeLimit)),
                    new LogicalPosition3(new LogicalVector3(coordinate, zero, LogicalLimit)), zColor, GridLineWidth);
                return;
            }

            DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(zero, negativeLimit, coordinate)),
                new LogicalPosition3(new LogicalVector3(zero, LogicalLimit, coordinate)), yColor, GridLineWidth);
            DrawRadialLogicalLine(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(zero, coordinate, negativeLimit)),
                new LogicalPosition3(new LogicalVector3(zero, coordinate, LogicalLimit)), zColor, GridLineWidth);
        }

        private static void DrawRadialGraduationLabels(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalScalar value,
            RadialGridGraduation graduation)
        {
            string magnitude = value.ToString() + "m";
            DrawRadialLabel(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(value, LogicalScalar.Zero, LogicalScalar.Zero)),
                magnitude + " X", Color.red);
            DrawRadialLabel(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, value, LogicalScalar.Zero)),
                magnitude + " Y", Color.green);
            DrawRadialLabel(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, value)),
                magnitude + " Z", Color.blue);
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
                if (!TryResolveRadialCameraPosition(sceneView, context, out LogicalPosition3 cameraPosition))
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

            for (int i = 0; i < BoundaryEdges.GetLength(0); i++)
            {
                Vector3 worldA = displayCorners[BoundaryEdges[i, 0]];
                Vector3 worldB = displayCorners[BoundaryEdges[i, 1]];
                DrawProjectedLine(
                    sceneView, worldA, worldB,
                    new Color(1.0f, 0.55f, 0.08f, 0.75f), BoundaryLineWidth, false);
            }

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
            return TryProjectCameraSpacePointIgnoringClipPlanes(
                projection,
                guiRect,
                worldToCamera.MultiplyPoint3x4(world),
                out gui);
        }

        /// <summary>
        /// カメラ空間上の点をGUI座標へ投影します。
        /// Near/Far Clip Planeの範囲ではなく、同次座標wだけを検査します。
        /// </summary>
        private static bool TryProjectCameraSpacePointIgnoringClipPlanes(
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 cameraPoint,
            out Vector2 gui)
        {
            gui = Vector2.zero;
            Vector4 clip = projection * new Vector4(cameraPoint.x, cameraPoint.y, cameraPoint.z, 1.0f);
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
        /// 有限端点の位置に依存せず、ワールド直線を前方半球の代表2点として投影します。
        /// 線がカメラを通る場合は投影が点へ退化するため、画面上の線分としては描画しません。
        /// </summary>
        internal static bool TryProjectInfiniteLineIgnoringClipPlanes(
            Matrix4x4 worldToCamera,
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 worldA,
            Vector3 worldB,
            out Vector2 guiA,
            out Vector2 guiB,
            out float depthA,
            out float depthB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            depthA = 0.0f;
            depthB = 0.0f;

            Vector3 cameraA = worldToCamera.MultiplyPoint3x4(worldA);
            Vector3 cameraB = worldToCamera.MultiplyPoint3x4(worldB);
            Vector3 direction = cameraB - cameraA;
            if (!IsFinite(cameraA) || !IsFinite(cameraB) || direction.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            const double minimumDepth = 0.001;
            const double distantDepth = 10000.0;
            double startDepth = -cameraA.z;
            double depthSlope = -direction.z;
            Vector3 sampleA;
            Vector3 sampleB;
            if (Math.Abs(depthSlope) > 1.0e-8)
            {
                if (!TryCreateCameraLineSample(
                        cameraA,
                        direction,
                        (minimumDepth - startDepth) / depthSlope,
                        out sampleA) ||
                    !TryCreateCameraLineSample(
                        cameraA,
                        direction,
                        (distantDepth - startDepth) / depthSlope,
                        out sampleB))
                {
                    return false;
                }
            }
            else
            {
                if (startDepth <= 0.0001)
                {
                    return false;
                }

                if (!TryCreateCameraLineSample(cameraA, direction, -4096.0, out sampleA) ||
                    !TryCreateCameraLineSample(cameraA, direction, 4096.0, out sampleB))
                {
                    return false;
                }
            }

            depthA = -sampleA.z;
            depthB = -sampleB.z;
            if (depthA <= 0.0001f || depthB <= 0.0001f ||
                !TryProjectCameraSpacePointIgnoringClipPlanes(projection, guiRect, sampleA, out guiA) ||
                !TryProjectCameraSpacePointIgnoringClipPlanes(projection, guiRect, sampleB, out guiB) ||
                (guiA - guiB).sqrMagnitude <= 0.000001f)
            {
                return false;
            }

            return true;
        }

        private static bool TryCreateCameraLineSample(
            Vector3 point,
            Vector3 direction,
            double parameter,
            out Vector3 sample)
        {
            sample = new Vector3(
                (float)(point.x + (direction.x * parameter)),
                (float)(point.y + (direction.y * parameter)),
                (float)(point.z + (direction.z * parameter)));
            return IsFinite(sample);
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
            Vector3 logicalB,
            Color color,
            float width)
        {
            if (!radial)
            {
                DrawProjectedInfiniteLine(sceneView, logicalA, logicalB, color, width, true);
                return;
            }

            if (!TryResolveRadialCameraPosition(sceneView, context, out LogicalPosition3 cameraPosition) ||
                !TryCreateLogicalPosition(logicalA, out LogicalPosition3 start) ||
                !TryCreateLogicalPosition(logicalB, out LogicalPosition3 end))
            {
                return;
            }

            DrawRadialLogicalLine(sceneView, cameraPosition, curve, start, end, color, width);
        }

        private static bool TryCreateLogicalPosition(Vector3 value, out LogicalPosition3 position)
        {
            return TryCreateLogicalPosition(new double3(value.x, value.y, value.z), out position);
        }

        private static bool TryCreateLogicalPosition(double3 value, out LogicalPosition3 position)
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
                DrawAxis(sceneView, Vector3.left * FloatLimit, Vector3.right * FloatLimit, Color.red);
                DrawAxis(sceneView, Vector3.down * FloatLimit, Vector3.up * FloatLimit, Color.green);
                DrawAxis(sceneView, Vector3.back * FloatLimit, Vector3.forward * FloatLimit, Color.blue);
                DrawStandardAxisLabels(sceneView, ResolveGridStep(sceneView));
                return;
            }

            if (!TryResolveRadialCameraPosition(sceneView, context, out LogicalPosition3 cameraPosition) ||
                !LogicalScalar.TryNegate(LogicalLimit, out LogicalScalar negativeLimit))
            {
                return;
            }

            DrawRadialAxis(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(negativeLimit, LogicalScalar.Zero, LogicalScalar.Zero)),
                new LogicalPosition3(new LogicalVector3(LogicalLimit, LogicalScalar.Zero, LogicalScalar.Zero)), Color.red);
            DrawRadialAxis(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, negativeLimit, LogicalScalar.Zero)),
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalLimit, LogicalScalar.Zero)), Color.green);
            DrawRadialAxis(sceneView, cameraPosition, curve,
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, negativeLimit)),
                new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, LogicalLimit)), Color.blue);
            DrawRadialAxisLabels(sceneView, cameraPosition, curve, ResolveGridStep(sceneView));
        }

        private static void DrawRadialLogicalLine(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 start,
            in LogicalPosition3 end,
            Color color,
            float width)
        {
            if (!TryMapLogicalPoint(start, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 mappedStart) ||
                !TryMapLogicalPoint(end, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 mappedEnd))
            {
                return;
            }

            DrawProjectedInfiniteLine(sceneView, mappedStart, mappedEnd, color, width, true);
        }

        private static void DrawRadialLabel(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 logicalPoint,
            string text,
            Color color)
        {
            DrawProjectedLogicalLabel(sceneView, cameraPosition, curve, logicalPoint, text, color);
        }

        /// <summary>グリッド線の既定色を、線が平行な軸ごとに返します。</summary>
        internal static Color GetDefaultGridAxisColor(int axis) => axis switch
        {
            0 => Color.red,
            1 => Color.green,
            _ => new Color(0.0f, 0.45f, 1.0f, 1.0f),
        };

        /// <summary>グリッド線の既定の不透明度です。</summary>
        internal const float DefaultGridStrength = 0.22f;

        /// <summary>状態から、指定方向のグリッド描画色（アルファ反映済み）を作ります。</summary>
        internal static Color GetGridAxisColor(OmniViewState state, int axis)
        {
            Color color = state == null
                ? GetDefaultGridAxisColor(axis)
                : axis switch
                {
                    0 => state.GridXAxisColor,
                    1 => state.GridYAxisColor,
                    _ => state.GridZAxisColor,
                };

            float strength = state == null
                ? DefaultGridStrength
                : axis switch
                {
                    0 => state.GridXAxisStrength,
                    1 => state.GridYAxisStrength,
                    _ => state.GridZAxisStrength,
                };
            color.a = Mathf.Clamp01(strength);
            return color;
        }

        private static bool TryResolveRadialCameraPosition(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            out LogicalPosition3 cameraPosition)
        {
            if (context.TryGetLogicalCameraPosition(sceneView.camera.transform, out cameraPosition))
            {
                return true;
            }

            Vector3 unity = sceneView.camera.transform.position;
            return TryCreateLogicalPosition(LogicalFloatOrigin.UnityToLogical(
                new double3(unity.x, unity.y, unity.z)), out cameraPosition);
        }

        /// <summary>
        /// Scene Viewの軸・格子用に、ワールド直線を画面端まで伸ばして描画します。
        /// 有限端点は目盛りと○マーカーにだけ使い、線そのものの可視範囲には使いません。
        /// </summary>
        private static void DrawProjectedInfiniteLine(
            SceneView sceneView,
            Vector3 worldA,
            Vector3 worldB,
            Color color,
            float width,
            bool applyOcclusion)
        {
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.position.width, sceneView.position.height);
            if (!TryProjectInfiniteLineIgnoringClipPlanes(
                    sceneView.camera.worldToCameraMatrix,
                    sceneView.camera.projectionMatrix,
                    guiRect,
                    worldA,
                    worldB,
                    out Vector2 guiA,
                    out Vector2 guiB,
                    out float depthA,
                    out float depthB))
            {
                return;
            }

            DrawGuiSegment(guiRect, guiA, guiB, depthA, depthB, color, width, applyOcclusion);
        }

        /// <summary>
        /// 有限の境界キューブ辺をScene Viewの画面座標へ投影します。
        /// </summary>
        private static void DrawProjectedLine(
            SceneView sceneView,
            Vector3 worldA,
            Vector3 worldB,
            Color color,
            float width,
            bool applyOcclusion)
        {
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.position.width, sceneView.position.height);
            if (!TryProjectWorldSegment(
                    sceneView.camera, guiRect, worldA, worldB,
                    out Vector2 guiA, out Vector2 guiB, out float depthA, out float depthB))
            {
                return;
            }

            DrawGuiSegment(guiRect, guiA, guiB, depthA, depthB, color, width, applyOcclusion);
        }

        private static void DrawGuiSegment(
            Rect guiRect,
            Vector2 guiA,
            Vector2 guiB,
            float depthA,
            float depthB,
            Color color,
            float width,
            bool applyOcclusion)
        {
            LineIntervals.Clear();
            LineIntervals.Add(new LineInterval(0.0f, 1.0f));
            OccludedLineIntervals.Clear();
            if (applyOcclusion)
            {
                for (int i = 0; i < ScreenOccluders.Count; i++)
                {
                    ScreenOccluder occluder = ScreenOccluders[i];
                    if (!TryGetSegmentRectInterval(occluder.Rect, guiA, guiB, out float enter, out float exit))
                    {
                        continue;
                    }

                    float midpointDepth = Mathf.Lerp(depthA, depthB, (enter + exit) * 0.5f);
                    if (IsOccluderInFront(occluder.CenterDepth, midpointDepth))
                    {
                        AddOccludedLineInterval(enter, exit);
                    }
                }
            }

            for (int i = 0; i < OccludedLineIntervals.Count; i++)
            {
                LineInterval interval = OccludedLineIntervals[i];
                SubtractLineInterval(interval.Start, interval.End);
            }

            DrawGuiLineIntervals(guiRect, guiA, guiB, color, width, LineIntervals);
            DrawGuiLineIntervals(
                guiRect,
                guiA,
                guiB,
                GetOverlayColor(color, true),
                width,
                OccludedLineIntervals);
        }

        /// <summary>
        /// Boundsと重なり、手前にある線分区間を重複なしで記録します。
        /// 複数Rendererに覆われても半透明度が累積しないよう、重複区間は一つに統合します。
        /// </summary>
        private static void AddOccludedLineInterval(float start, float end)
        {
            start = Mathf.Clamp01(start);
            end = Mathf.Clamp01(end);
            if (end <= start)
            {
                return;
            }

            for (int i = 0; i < OccludedLineIntervals.Count; i++)
            {
                LineInterval current = OccludedLineIntervals[i];
                if (end < current.Start)
                {
                    OccludedLineIntervals.Insert(i, new LineInterval(start, end));
                    return;
                }

                if (start > current.End)
                {
                    continue;
                }

                start = Mathf.Min(start, current.Start);
                end = Mathf.Max(end, current.End);
                OccludedLineIntervals.RemoveAt(i);
                i--;
            }

            OccludedLineIntervals.Add(new LineInterval(start, end));
        }

        private static void DrawGuiLineIntervals(
            Rect guiRect,
            Vector2 guiA,
            Vector2 guiB,
            Color color,
            float width,
            List<LineInterval> intervals)
        {
            Color previous = Handles.color;
            Handles.color = color;
            for (int i = 0; i < intervals.Count; i++)
            {
                LineInterval interval = intervals[i];
                Vector2 a = Vector2.Lerp(guiA, guiB, interval.Start);
                Vector2 b = Vector2.Lerp(guiA, guiB, interval.End);
                if (!TryClipGuiSegmentToRect(guiRect, ref a, ref b))
                {
                    continue;
                }

                GuiLineBuffer[0] = a;
                GuiLineBuffer[1] = b;
                Handles.DrawAAPolyLine(width, GuiLineBuffer);
            }

            Handles.color = previous;
        }

        /// <summary>Boundsの前後関係を示すときだけ、オーバーレイを固定の半透明度にします。</summary>
        internal static Color GetOverlayColor(Color color, bool occluded)
        {
            color.a *= occluded ? OccludedOverlayAlpha : 1.0f;
            return color;
        }

        private static void SubtractLineInterval(float start, float end)
        {
            LineIntervalScratch.Clear();
            for (int i = 0; i < LineIntervals.Count; i++)
            {
                LineInterval current = LineIntervals[i];
                if (end <= current.Start || start >= current.End)
                {
                    LineIntervalScratch.Add(current);
                    continue;
                }

                if (start > current.Start)
                {
                    LineIntervalScratch.Add(new LineInterval(current.Start, Mathf.Min(start, current.End)));
                }

                if (end < current.End)
                {
                    LineIntervalScratch.Add(new LineInterval(Mathf.Max(end, current.Start), current.End));
                }
            }

            LineIntervals.Clear();
            LineIntervals.AddRange(LineIntervalScratch);
        }

        internal static bool TryGetSegmentRectInterval(
            Rect rect, Vector2 a, Vector2 b, out float enter, out float exit)
        {
            enter = 0.0f;
            exit = 1.0f;
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            return ClipTest(-dx, a.x - rect.xMin, ref enter, ref exit) &&
                ClipTest(dx, rect.xMax - a.x, ref enter, ref exit) &&
                ClipTest(-dy, a.y - rect.yMin, ref enter, ref exit) &&
                ClipTest(dy, rect.yMax - a.y, ref enter, ref exit);
        }

        /// <summary>オブジェクトBoundsが線分より手前ならtrueです。</summary>
        internal static bool IsOccluderInFront(float occluderDepth, float segmentDepth) =>
            float.IsFinite(occluderDepth) && float.IsFinite(segmentDepth) && occluderDepth < segmentDepth;

        private static bool TryProjectWorldSegment(
            Camera camera,
            Rect guiRect,
            Vector3 worldA,
            Vector3 worldB,
            out Vector2 guiA,
            out Vector2 guiB,
            out float depthA,
            out float depthB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            depthA = 0.0f;
            depthB = 0.0f;
            if (camera == null || !TryClipSegmentToFrontHemisphere(
                    camera.worldToCameraMatrix, worldA, worldB, out worldA, out worldB))
            {
                return false;
            }

            return TryProjectWorldPoint(camera, guiRect, worldA, out guiA, out depthA) &&
                TryProjectWorldPoint(camera, guiRect, worldB, out guiB, out depthB);
        }

        private static bool TryProjectWorldPoint(
            Camera camera, Rect guiRect, Vector3 world, out Vector2 gui, out float depth)
        {
            gui = Vector2.zero;
            depth = 0.0f;
            if (camera == null)
            {
                return false;
            }

            depth = -camera.worldToCameraMatrix.MultiplyPoint3x4(world).z;
            return depth > 0.0001f && float.IsFinite(depth) &&
                TryProjectPointIgnoringClipPlanes(
                    camera.worldToCameraMatrix, camera.projectionMatrix, guiRect, world, out gui);
        }

        private static void DrawProjectedLabel(SceneView sceneView, Vector3 world, string text, Color color)
        {
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.position.width, sceneView.position.height);
            if (TryProjectWorldPoint(sceneView.camera, guiRect, world, out Vector2 gui, out float depth))
            {
                DrawGuiLabel(guiRect, gui, depth, text, color);
            }
        }

        private static void DrawProjectedLogicalLabel(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 logicalPoint,
            string text,
            Color color)
        {
            if (!TryMapLogicalPoint(
                    logicalPoint, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 world))
            {
                return;
            }

            DrawProjectedLabel(sceneView, world, text, color);
        }

        private static void DrawGuiLabel(Rect guiRect, Vector2 position, float depth, string text, Color color)
        {
            s_MeterLabelStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
            };
            Vector2 size = s_MeterLabelStyle.CalcSize(new GUIContent(text));
            Rect labelRect = new Rect(position.x + 4.0f, position.y - (size.y * 0.5f), size.x, size.y);
            if (!guiRect.Overlaps(labelRect))
            {
                return;
            }

            for (int i = 0; i < LabelRects.Count; i++)
            {
                if (LabelRects[i].Overlaps(labelRect))
                {
                    return;
                }
            }

            Color previous = s_MeterLabelStyle.normal.textColor;
            Color visibleColor = GetOverlayColor(color, IsOccluded(labelRect.center, depth));
            s_MeterLabelStyle.normal.textColor = new Color(
                1.0f, 1.0f, 1.0f, visibleColor.a);
            for (int i = 0; i < LabelOutlineOffsets.Length; i++)
            {
                GUI.Label(
                    new Rect(
                        labelRect.x + LabelOutlineOffsets[i].x,
                        labelRect.y + LabelOutlineOffsets[i].y,
                        labelRect.width,
                        labelRect.height),
                    text,
                    s_MeterLabelStyle);
            }

            s_MeterLabelStyle.normal.textColor = visibleColor;
            GUI.Label(labelRect, text, s_MeterLabelStyle);
            s_MeterLabelStyle.normal.textColor = previous;
            LabelRects.Add(labelRect);
        }

        private static bool IsOccluded(Vector2 point, float depth)
        {
            for (int i = 0; i < ScreenOccluders.Count; i++)
            {
                ScreenOccluder occluder = ScreenOccluders[i];
                if (IsOccluderInFront(occluder.CenterDepth, depth) && occluder.Rect.Contains(point))
                {
                    return true;
                }
            }

            return false;
        }

        private static void DrawAxis(SceneView sceneView, Vector3 start, Vector3 end, Color color)
        {
            DrawProjectedInfiniteLine(sceneView, start, end, color, AxisLineWidth, true);
            DrawAxisEndpoint(sceneView, start, color);
            DrawAxisEndpoint(sceneView, end, color);
        }

        private static void DrawRadialAxis(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 start,
            in LogicalPosition3 end,
            Color color)
        {
            DrawRadialLogicalLine(sceneView, cameraPosition, curve, start, end, color, AxisLineWidth);
            DrawRadialAxisEndpoint(sceneView, cameraPosition, curve, start, color);
            DrawRadialAxisEndpoint(sceneView, cameraPosition, curve, end, color);
        }

        private static void DrawAxisEndpoint(SceneView sceneView, Vector3 world, Color color)
        {
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.position.width, sceneView.position.height);
            if (TryProjectWorldPoint(sceneView.camera, guiRect, world, out Vector2 gui, out float depth))
            {
                DrawHollowCircle(gui, depth, color);
            }
        }

        private static void DrawRadialAxisEndpoint(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 logical,
            Color color)
        {
            if (!TryMapLogicalPoint(logical, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 world))
            {
                return;
            }

            DrawAxisEndpoint(sceneView, world, color);
        }

        private static void DrawHollowCircle(Vector2 center, float depth, Color color)
        {
            Color previous = Handles.color;
            Handles.color = GetOverlayColor(color, IsOccluded(center, depth));
            for (int i = 0; i <= AxisEndpointSegments; i++)
            {
                float angle = (Mathf.PI * 2.0f * i) / AxisEndpointSegments;
                CircleBuffer[i] = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * AxisEndpointRadiusPixels;
            }

            Handles.DrawAAPolyLine(AxisLineWidth, CircleBuffer);
            Handles.color = previous;
        }

        private static void DrawStandardAxisLabels(SceneView sceneView, float gridStep)
        {
            float labelStep = Mathf.Max(1.0f, gridStep * 10.0f);
            Vector3 camera = sceneView.camera.transform.position;
            for (int axis = 0; axis < 3; axis++)
            {
                float center = axis == 0 ? camera.x : axis == 1 ? camera.y : camera.z;
                float baseValue = Mathf.Round(center / labelStep) * labelStep;
                for (int i = -10; i <= 10; i++)
                {
                    DrawStandardAxisLabel(sceneView, axis, baseValue + (i * labelStep));
                }

                for (float value = -FloatLimit; value <= FloatLimit; value += CoarseGridStep)
                {
                    DrawStandardAxisLabel(sceneView, axis, value);
                }

                DrawStandardAxisLabel(sceneView, axis, -FloatLimit);
                DrawStandardAxisLabel(sceneView, axis, FloatLimit);
            }
        }

        private static void DrawStandardAxisLabel(SceneView sceneView, int axis, float value)
        {
            if (float.IsFinite(value) && Mathf.Abs(value) <= FloatLimit)
            {
                DrawProjectedLabel(sceneView, CreateAxisPoint(axis, value), FormatAxisLabel(value, axis), GetAxisColor(axis));
            }
        }

        private static void DrawRadialAxisLabels(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            float gridStep)
        {
            double labelStep = Math.Max(1.0, gridStep * 10.0f);
            double limit = LogicalLimit.ToDouble();
            for (int axis = 0; axis < 3; axis++)
            {
                double center = axis == 0 ? cameraPosition.Value.X.ToDouble() :
                    axis == 1 ? cameraPosition.Value.Y.ToDouble() : cameraPosition.Value.Z.ToDouble();
                if (!double.IsFinite(center))
                {
                    continue;
                }

                double baseValue = Math.Round(center / labelStep) * labelStep;
                for (int i = -10; i <= 10; i++)
                {
                    double value = baseValue + (i * labelStep);
                    if (Math.Abs(value) > limit || !LogicalScalar.TryFromDouble(value, out LogicalScalar scalar))
                    {
                        continue;
                    }

                    DrawProjectedLogicalLabel(
                        sceneView, cameraPosition, curve,
                        CreateLogicalAxisPoint(axis, scalar), FormatAxisLabel(value, axis), GetAxisColor(axis));
                }
            }
        }

        private static Vector3 CreateAxisPoint(int axis, float value) => axis switch
        {
            0 => new Vector3(value, 0.0f, 0.0f),
            1 => new Vector3(0.0f, value, 0.0f),
            _ => new Vector3(0.0f, 0.0f, value),
        };

        private static LogicalPosition3 CreateLogicalAxisPoint(int axis, in LogicalScalar value) => axis switch
        {
            0 => new LogicalPosition3(new LogicalVector3(value, LogicalScalar.Zero, LogicalScalar.Zero)),
            1 => new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, value, LogicalScalar.Zero)),
            _ => new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, value)),
        };

        private static Color GetAxisColor(int axis) => axis switch
        {
            0 => Color.red,
            1 => Color.green,
            _ => Color.blue,
        };

        private static string FormatAxisLabel(double value, int axis)
        {
            string number = Math.Abs(value) >= 1000000.0
                ? value.ToString("+0.###e+0;-0.###e+0;0")
                : value.ToString("+0.###;-0.###;0");
            return number + "m " + (axis == 0 ? "X" : axis == 1 ? "Y" : "Z");
        }

        private static void BuildScreenOccluders(
            SceneView sceneView,
            Rect guiRect,
            bool radial,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve)
        {
            ScreenOccluders.Clear();
            Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled || renderer.forceRenderingOff)
                {
                    continue;
                }

                if (radial && renderer.GetComponentInParent<LogicalTransform>(true) is LogicalTransform logical &&
                    TryBuildLogicalOccluder(sceneView, guiRect, renderer, logical, cameraPosition, curve, out ScreenOccluder logicalOccluder))
                {
                    ScreenOccluders.Add(logicalOccluder);
                }
                else if (TryBuildUnityOccluder(sceneView, guiRect, renderer.bounds, out ScreenOccluder unityOccluder))
                {
                    ScreenOccluders.Add(unityOccluder);
                }
            }
        }

        private static bool TryBuildUnityOccluder(
            SceneView sceneView, Rect guiRect, Bounds bounds, out ScreenOccluder occluder)
        {
            occluder = default;
            if (!TryProjectWorldPoint(sceneView.camera, guiRect, bounds.center, out _, out float centerDepth))
            {
                return false;
            }

            bool hasPoint = false;
            Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 8; i++)
            {
                Vector3 point = bounds.center + Vector3.Scale(bounds.extents, new Vector3(
                    (i & 1) == 0 ? -1.0f : 1.0f,
                    (i & 2) == 0 ? -1.0f : 1.0f,
                    (i & 4) == 0 ? -1.0f : 1.0f));
                AddOccluderPoint(sceneView.camera, guiRect, point, ref hasPoint, ref min, ref max);
            }

            return TryCreateOccluder(guiRect, hasPoint, min, max, centerDepth, out occluder);
        }

        private static bool TryBuildLogicalOccluder(
            SceneView sceneView,
            Rect guiRect,
            Renderer renderer,
            LogicalTransform logical,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            out ScreenOccluder occluder)
        {
            occluder = default;
            if (!logical.TryGetWorldLogicalAffine(out LogicalPosition3 worldPosition, out LogicalMatrix3x3 worldBasis))
            {
                return false;
            }

            Matrix4x4 rendererToLogical = logical.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
            Bounds bounds = renderer.localBounds;
            if (!TryMapLogicalRendererPoint(
                    rendererToLogical,
                    bounds.center,
                    worldPosition,
                    worldBasis,
                    cameraPosition,
                    sceneView.camera.transform.position,
                    curve,
                    out Vector3 centerWorld) ||
                !TryProjectWorldPoint(sceneView.camera, guiRect, centerWorld, out _, out float centerDepth))
            {
                return false;
            }

            bool hasPoint = false;
            Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 8; i++)
            {
                Vector3 rendererPoint = bounds.center + Vector3.Scale(bounds.extents, new Vector3(
                    (i & 1) == 0 ? -1.0f : 1.0f,
                    (i & 2) == 0 ? -1.0f : 1.0f,
                    (i & 4) == 0 ? -1.0f : 1.0f));
                if (!TryMapLogicalRendererPoint(
                        rendererToLogical,
                        rendererPoint,
                        worldPosition,
                        worldBasis,
                        cameraPosition,
                        sceneView.camera.transform.position,
                        curve,
                        out Vector3 worldPoint))
                {
                    continue;
                }

                AddOccluderPoint(sceneView.camera, guiRect, worldPoint, ref hasPoint, ref min, ref max);
            }

            return TryCreateOccluder(guiRect, hasPoint, min, max, centerDepth, out occluder);
        }

        /// <summary>
        /// LogicalTransform配下のRenderer局所点を、対数Scene Viewで使う表示ワールド座標へ写像します。
        /// </summary>
        private static bool TryMapLogicalRendererPoint(
            Matrix4x4 rendererToLogical,
            Vector3 rendererPoint,
            in LogicalPosition3 worldPosition,
            in LogicalMatrix3x3 worldBasis,
            in LogicalPosition3 cameraPosition,
            Vector3 physicalCameraPosition,
            in RadialSettings curve,
            out Vector3 worldPoint)
        {
            worldPoint = Vector3.zero;
            Vector3 localPoint = rendererToLogical.MultiplyPoint3x4(rendererPoint);
            return TryCreateLogicalPosition(localPoint, out LogicalPosition3 localPosition) &&
                LogicalMatrix3x3.TryMultiplyVector(worldBasis, localPosition.Value, out LogicalVector3 offset) &&
                LogicalPosition3.TryAdd(worldPosition, offset, out LogicalPosition3 logicalPoint) &&
                TryMapLogicalPoint(logicalPoint, cameraPosition, physicalCameraPosition, curve, out worldPoint);
        }

        private static void AddOccluderPoint(
            Camera camera,
            Rect guiRect,
            Vector3 world,
            ref bool hasPoint,
            ref Vector2 min,
            ref Vector2 max)
        {
            if (!TryProjectWorldPoint(camera, guiRect, world, out Vector2 gui, out _))
            {
                return;
            }

            hasPoint = true;
            min = Vector2.Min(min, gui);
            max = Vector2.Max(max, gui);
        }

        private static bool TryCreateOccluder(
            Rect guiRect,
            bool hasPoint,
            Vector2 min,
            Vector2 max,
            float centerDepth,
            out ScreenOccluder occluder)
        {
            occluder = default;
            if (!hasPoint || !float.IsFinite(centerDepth))
            {
                return false;
            }

            Rect rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            if (!rect.Overlaps(guiRect))
            {
                return false;
            }

            rect.xMin -= 1.0f;
            rect.xMax += 1.0f;
            rect.yMin -= 1.0f;
            rect.yMax += 1.0f;
            occluder = new ScreenOccluder(rect, centerDepth);
            return true;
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

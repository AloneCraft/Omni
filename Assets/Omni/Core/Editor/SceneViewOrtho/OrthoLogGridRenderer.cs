using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Orthographic Scene View専用の対数グリッドを描画します。グリッド生成・GL頂点は描画境界の
    /// floatで扱い、投影写像へ渡す空間座標は入口でLogicalへ変換します。
    /// </summary>
    internal static class OrthoLogGridRenderer
    {
        private const float TargetLinesInHalfHeight = 4f;
        private const int SubdivisionsPerDecade = 2;
        private const float BorderThicknessPixels = 3f;
        private const int BorderParallelLineCount = 3;
        private const float CornerHandleSizePixels = 6f;

        private static readonly Color GridColor = new(1f, 1f, 1f, 0.18f);
        private static readonly Color GridColorHidden = new(1f, 1f, 1f, 0.05f);
        private static readonly Color BorderColor = new(1f, 0.85f, 0.2f, 0.9f);
        private static readonly Color BorderColorHidden = new(1f, 0.85f, 0.2f, 0.25f);

        private static Material s_LineMaterial;
        private static readonly List<Omni.Logical.Scalar> s_DecadeMarksX = new();
        private static readonly List<Omni.Logical.Scalar> s_DecadeMarksY = new();
        private static readonly List<Omni.Logical.Scalar> s_CurveBreakpointsX = new();
        private static readonly List<Omni.Logical.Scalar> s_CurveBreakpointsY = new();
        private static readonly List<Vector2> s_MappedBuffer = new();
        private static readonly Omni.Logical.Scalar Ten = ParseRequired("10");
        private static readonly Omni.Logical.Scalar SqrtTen =
            ParseRequired("3.1622776601683793319988935444327");
        private static readonly List<bool> s_MappedBufferValid = new();

        /// <summary>このScene Viewへグリッド・中央矩形を描画します。</summary>
        internal static void Draw(SceneView sceneView)
        {
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (!state.OrthoLogGridEnabled || sceneView?.camera == null)
            {
                return;
            }

            Camera camera = sceneView.camera;
            Transform camT = camera.transform;
            OrthographicViewSettings settings =
                OrthoWarpCameraSelection.ResolveSceneViewSettings(camera, state);
            if (!settings.TryGetRenderExtents(out Vector3 renderExtents))
            {
                return;
            }

            float spacing = ComputeGridSpacing(renderExtents.y);
            Vector3 right = camT.right;
            Vector3 up = camT.up;
            Vector3 warpOrigin = OrthoWarpCameraSelection.ResolveWarpOrigin(camera, state);
            float warpDepth = Vector3.Dot(warpOrigin - camT.position, camT.forward);
            float safeMinDepth = camera.nearClipPlane * 4f;
            float renderDepth = Mathf.Max(warpDepth, safeMinDepth);
            Vector3 planeOrigin = camT.position + (camT.forward * renderDepth);

            BuildDecadeMarks(settings.QMaxX, s_DecadeMarksX);
            BuildDecadeMarks(settings.QMaxY, s_DecadeMarksY);
            BuildCurveBreakpoints(settings.QMaxX, s_CurveBreakpointsX);
            BuildCurveBreakpoints(settings.QMaxY, s_CurveBreakpointsY);

            EnsureLineMaterial();
            DrawPass(CompareFunction.LessEqual, GridColor, BorderColor,
                planeOrigin, right, up, spacing, settings, camera);
            DrawPass(CompareFunction.Greater, GridColorHidden, BorderColorHidden,
                planeOrigin, right, up, spacing, settings, camera);
        }

        private static void DrawPass(
            CompareFunction zTest,
            Color gridColor,
            Color borderColor,
            Vector3 planeOrigin,
            Vector3 right,
            Vector3 up,
            float spacing,
            in OrthographicViewSettings settings,
            Camera camera)
        {
            s_LineMaterial.SetInt("_ZTest", (int)zTest);
            s_LineMaterial.SetPass(0);

            GL.PushMatrix();
            GL.Begin(GL.LINES);
            GL.Color(gridColor);
            DrawInteriorGrid(planeOrigin, right, up, settings, spacing);
            DrawExteriorDecadeGrid(planeOrigin, right, up, settings);

            GL.Color(borderColor);
            DrawCentralRectangleBorder(planeOrigin, right, up, settings, camera);
            DrawCornerHandles(planeOrigin, right, up, settings, camera);
            GL.End();
            GL.PopMatrix();
        }

        private static void DrawInteriorGrid(
            Vector3 planeOrigin,
            Vector3 right,
            Vector3 up,
            in OrthographicViewSettings settings,
            float spacing)
        {
            if (!settings.TryGetRenderExtents(out Vector3 extents) ||
                !float.IsFinite(spacing) || spacing <= 0f)
            {
                return;
            }

            float offsetX = Vector3.Dot(planeOrigin, right);
            float offsetY = Vector3.Dot(planeOrigin, up);
            float hw = extents.x;
            float hh = extents.y;
            int halfCountX = Mathf.CeilToInt(hw / spacing);
            int halfCountY = Mathf.CeilToInt(hh / spacing);

            float snappedY = Mathf.Round(offsetY / spacing) * spacing;
            for (int b = -halfCountY; b <= halfCountY; b++)
            {
                float localY = (snappedY + (b * spacing)) - offsetY;
                if (localY < -hh || localY > hh)
                {
                    continue;
                }

                GL.Vertex(planeOrigin + (right * -hw) + (up * localY));
                GL.Vertex(planeOrigin + (right * hw) + (up * localY));
            }

            float snappedX = Mathf.Round(offsetX / spacing) * spacing;
            for (int a = -halfCountX; a <= halfCountX; a++)
            {
                float localX = (snappedX + (a * spacing)) - offsetX;
                if (localX < -hw || localX > hw)
                {
                    continue;
                }

                GL.Vertex(planeOrigin + (right * localX) + (up * -hh));
                GL.Vertex(planeOrigin + (right * localX) + (up * hh));
            }
        }

        private static void DrawExteriorDecadeGrid(
            Vector3 planeOrigin,
            Vector3 right,
            Vector3 up,
            in OrthographicViewSettings settings)
        {
            DrawDecadeLines(false, settings, planeOrigin, right, up,
                s_DecadeMarksX, s_CurveBreakpointsY);
            DrawDecadeLines(true, settings, planeOrigin, right, up,
                s_DecadeMarksY, s_CurveBreakpointsX);
        }

        private static void DrawDecadeLines(
            bool isHorizontal,
            in OrthographicViewSettings settings,
            Vector3 planeOrigin,
            Vector3 right,
            Vector3 up,
            List<Omni.Logical.Scalar> fixedAxisDecadeMarks,
            List<Omni.Logical.Scalar> variableAxisCurveBreakpoints)
        {
            Omni.Logical.Scalar fixedHalfExtent = isHorizontal
                ? settings.LinearHalfHeight
                : settings.LinearHalfWidth;
            for (int i = 0; i < fixedAxisDecadeMarks.Count; i++)
            {
                if (!Omni.Logical.Scalar.TryMultiply(
                        fixedAxisDecadeMarks[i],
                        fixedHalfExtent,
                        out Omni.Logical.Scalar fixedLocalPositive))
                {
                    continue;
                }

                DrawSymmetricLine(isHorizontal, fixedLocalPositive, variableAxisCurveBreakpoints,
                    planeOrigin, right, up, settings);
            }
        }

        private static void DrawSymmetricLine(
            bool isHorizontal,
            Omni.Logical.Scalar fixedLocalPositive,
            List<Omni.Logical.Scalar> variableBreakpoints,
            Vector3 planeOrigin,
            Vector3 right,
            Vector3 up,
            in OrthographicViewSettings settings)
        {
            Omni.Logical.Scalar variableHalfExtent = isHorizontal
                ? settings.LinearHalfWidth
                : settings.LinearHalfHeight;
            s_MappedBuffer.Clear();
            s_MappedBufferValid.Clear();
            for (int i = 0; i < variableBreakpoints.Count; i++)
            {
                bool isValid = Omni.Logical.Scalar.TryMultiply(
                    variableBreakpoints[i],
                    variableHalfExtent,
                    out Omni.Logical.Scalar variableLocal);
                Omni.Logical.Scalar localX = isHorizontal ? variableLocal : fixedLocalPositive;
                Omni.Logical.Scalar localY = isHorizontal ? fixedLocalPositive : variableLocal;
                if (isValid)
                {
                    isValid = ProjectPoint(localX, localY, settings, out Vector2 mapped);
                    s_MappedBuffer.Add(mapped);
                }
                else
                {
                    s_MappedBuffer.Add(Vector2.zero);
                }

                s_MappedBufferValid.Add(isValid);
            }

            for (int fixedSign = -1; fixedSign <= 1; fixedSign += 2)
            {
                for (int variableSign = -1; variableSign <= 1; variableSign += 2)
                {
                    for (int i = 0; i < variableBreakpoints.Count - 1; i++)
                    {
                        if (!s_MappedBufferValid[i] || !s_MappedBufferValid[i + 1])
                        {
                            continue;
                        }

                        Vector2 first = ApplyQuadrantSign(
                            s_MappedBuffer[i], isHorizontal, fixedSign, variableSign);
                        Vector2 second = ApplyQuadrantSign(
                            s_MappedBuffer[i + 1], isHorizontal, fixedSign, variableSign);
                        GL.Vertex(planeOrigin + (right * first.x) + (up * first.y));
                        GL.Vertex(planeOrigin + (right * second.x) + (up * second.y));
                    }
                }
            }
        }

        private static Vector2 ApplyQuadrantSign(
            Vector2 mapped,
            bool isHorizontal,
            int fixedSign,
            int variableSign)
        {
            return isHorizontal
                ? new Vector2(mapped.x * variableSign, mapped.y * fixedSign)
                : new Vector2(mapped.x * fixedSign, mapped.y * variableSign);
        }

        private static void BuildDecadeMarks(Omni.Logical.Scalar qMax, List<Omni.Logical.Scalar> buffer)
        {
            buffer.Clear();
            if (qMax <= Omni.Logical.Scalar.One)
            {
                return;
            }

            Omni.Logical.Scalar mark = Ten;
            while (mark < qMax)
            {
                buffer.Add(mark);
                if (!Omni.Logical.Scalar.TryMultiply(mark, Ten, out mark))
                {
                    break;
                }
            }

            buffer.Add(qMax);
        }

        private static void BuildCurveBreakpoints(Omni.Logical.Scalar qMax, List<Omni.Logical.Scalar> buffer)
        {
            buffer.Clear();
            buffer.Add(Omni.Logical.Scalar.Zero);
            if (qMax <= Omni.Logical.Scalar.One)
            {
                buffer.Add(qMax > Omni.Logical.Scalar.Zero ? qMax : Omni.Logical.Scalar.One);
                return;
            }

            buffer.Add(Omni.Logical.Scalar.One);
            Omni.Logical.Scalar decadeStart = Omni.Logical.Scalar.One;
            while (decadeStart < qMax)
            {
                bool hasNextDecade = Omni.Logical.Scalar.TryMultiply(decadeStart, Ten, out Omni.Logical.Scalar nextDecade);
                Omni.Logical.Scalar segmentEnd = hasNextDecade && nextDecade < qMax
                    ? nextDecade
                    : qMax;

                if (SubdivisionsPerDecade == 2 &&
                    Omni.Logical.Scalar.TryMultiply(decadeStart, SqrtTen, out Omni.Logical.Scalar midpoint) &&
                    midpoint < segmentEnd)
                {
                    buffer.Add(midpoint);
                }

                if (buffer[buffer.Count - 1] != segmentEnd)
                {
                    buffer.Add(segmentEnd);
                }

                if (!hasNextDecade || nextDecade >= qMax)
                {
                    break;
                }

                decadeStart = nextDecade;
            }
        }

        /// <summary>グリッドの空間ローカル座標をLogicalのまま投影正本へ渡します。</summary>
        private static bool ProjectPoint(
            in Omni.Logical.Scalar localX,
            in Omni.Logical.Scalar localY,
            in OrthographicViewSettings settings,
            out Vector2 mapped)
        {
            return OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                localX,
                localY,
                settings.LinearHalfWidth,
                settings.LinearHalfHeight,
                settings.SmaxCurveX,
                settings.SmaxCurveY,
                out mapped);
        }

        private static void DrawCentralRectangleBorder(
            Vector3 planeOrigin,
            Vector3 right,
            Vector3 up,
            in OrthographicViewSettings settings,
            Camera camera)
        {
            GetIdentityCorners(planeOrigin, right, up, settings,
                out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight, out Vector3 bottomLeft);
            float worldPerPixel = (2f * camera.orthographicSize) /
                Mathf.Max(camera.pixelHeight, 1f);
            float thickness = worldPerPixel * BorderThicknessPixels;
            DrawThickSegment(topLeft, topRight, up, thickness);
            DrawThickSegment(topRight, bottomRight, right, thickness);
            DrawThickSegment(bottomRight, bottomLeft, up, thickness);
            DrawThickSegment(bottomLeft, topLeft, right, thickness);
        }

        private static void DrawCornerHandles(
            Vector3 planeOrigin,
            Vector3 right,
            Vector3 up,
            in OrthographicViewSettings settings,
            Camera camera)
        {
            GetIdentityCorners(planeOrigin, right, up, settings,
                out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight, out Vector3 bottomLeft);
            float worldPerPixel = (2f * camera.orthographicSize) /
                Mathf.Max(camera.pixelHeight, 1f);
            float halfSize = worldPerPixel * CornerHandleSizePixels * 0.5f;
            DrawSquareMarker(topLeft, right, up, halfSize);
            DrawSquareMarker(topRight, right, up, halfSize);
            DrawSquareMarker(bottomRight, right, up, halfSize);
            DrawSquareMarker(bottomLeft, right, up, halfSize);
        }

        private static void DrawSquareMarker(Vector3 center, Vector3 right, Vector3 up, float halfSize)
        {
            Vector3 a = center + (-right * halfSize) + (up * halfSize);
            Vector3 b = center + (right * halfSize) + (up * halfSize);
            Vector3 c = center + (right * halfSize) + (-up * halfSize);
            Vector3 d = center + (-right * halfSize) + (-up * halfSize);
            GL.Vertex(a);
            GL.Vertex(b);
            GL.Vertex(b);
            GL.Vertex(c);
            GL.Vertex(c);
            GL.Vertex(d);
            GL.Vertex(d);
            GL.Vertex(a);
        }

        /// <summary>恒等領域の4隅を、最終GL境界のworld floatで返します。</summary>
        internal static void GetIdentityCorners(
            Vector3 planeOrigin,
            Vector3 right,
            Vector3 up,
            in OrthographicViewSettings settings,
            out Vector3 topLeft,
            out Vector3 topRight,
            out Vector3 bottomRight,
            out Vector3 bottomLeft)
        {
            if (!settings.TryGetRenderExtents(out Vector3 extents))
            {
                topLeft = planeOrigin;
                topRight = planeOrigin;
                bottomRight = planeOrigin;
                bottomLeft = planeOrigin;
                return;
            }

            float hw = extents.x;
            float hh = extents.y;
            topLeft = planeOrigin + (-right * hw) + (up * hh);
            topRight = planeOrigin + (right * hw) + (up * hh);
            bottomRight = planeOrigin + (right * hw) + (-up * hh);
            bottomLeft = planeOrigin + (-right * hw) + (-up * hh);
        }

        private static void DrawThickSegment(Vector3 first, Vector3 second, Vector3 perpendicular, float thickness)
        {
            for (int i = 0; i < BorderParallelLineCount; i++)
            {
                float t = BorderParallelLineCount == 1
                    ? 0f
                    : ((float)i / (BorderParallelLineCount - 1)) - 0.5f;
                Vector3 offset = perpendicular * (t * thickness);
                GL.Vertex(first + offset);
                GL.Vertex(second + offset);
            }
        }

        private static Omni.Logical.Scalar ParseRequired(string text)
        {
            return Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value)
                ? value
                : Omni.Logical.Scalar.One;
        }
        private static float ComputeGridSpacing(float halfHeight)
        {
            if (!float.IsFinite(halfHeight) || halfHeight <= 0f)
            {
                return 1f;
            }

            float target = halfHeight / TargetLinesInHalfHeight;
            float exponent = Mathf.Round(Mathf.Log10(Mathf.Max(target, 1e-9f)));
            return Mathf.Pow(10f, exponent);
        }

        private static void EnsureLineMaterial()
        {
            if (s_LineMaterial != null)
            {
                return;
            }

            Shader shader = Shader.Find("Hidden/Internal-Colored");
            s_LineMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            s_LineMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            s_LineMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            s_LineMaterial.SetInt("_Cull", (int)CullMode.Off);
            s_LineMaterial.SetInt("_ZWrite", 0);
        }
    }
}
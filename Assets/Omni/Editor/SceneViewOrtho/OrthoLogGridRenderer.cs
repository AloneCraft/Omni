using System;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Orthographic Scene View専用の対数グリッドを描画します。カメラのView Plane
    /// （Right/Up方向）に正対する2Dグリッドのみを描き、画面中央50%
    /// （<see cref="OrthographicViewSettings"/>の恒等領域）は無歪みのまま、その外側を
    /// 対数圧縮します。ワールド座標系のXY/XZ/YZ平面ではなく、常にカメラの画面に正対する
    /// 1枚の2D矩形として表示します（3D回転変換は使いません）。GPUシェーダーへの依存はなく、
    /// CPU側で投影済みの座標を<c>GL.Vertex</c>へ渡すだけです（ScaleView_Plan D節）。
    /// <para>
    /// PerspectiveのRadialワープ（<c>Omni.Editor.SceneViewRadial</c>系）とは完全に独立した
    /// Editor限定機能で、<c>OmniViewState.OrthoLogGridEnabled</c>がtrueかつ
    /// <c>sceneView.camera.orthographic</c>のときだけ描画します。
    /// </para>
    /// <para>
    /// <see cref="SceneView.duringSceneGui"/>の購読は持ちません（このファイル単体では
    /// トリガーされません）。<see cref="OrthoSceneViewDriver"/>が描画順序を①オブジェクト→
    /// ②グリッドに固定した上で<see cref="Draw"/>を呼びます（ScaleView_Plan E-1b節）。
    /// </para>
    /// </summary>
    internal static class OrthoLogGridRenderer
    {
        // 恒等領域（半高）の内側に大体これだけの本数のグリッド線が収まるよう、
        // 10のべき乗から間隔を選ぶ（Unity標準グリッドと同じ「1, 10, 100…」の階層）。
        private const double TargetLinesInHalfHeight = 4.0;

        // 1本の線を、中心から何個の指数的セグメントで両側へ伸ばすか。境界位置は
        // spacing*(2^|s|-1)で配置されるため、Segments=20で spacing の約100万倍まで届く。
        // 対数圧縮のカーブに合わせて近傍を細かく・遠方を粗く分割することで、
        // 固定分割のまま（Adaptive Subdivisionなしで）折れ目が目立たないようにする
        // （ScaleView_Plan H節・N節）。
        private const int Segments = 20;

        // 中心から±この本数ぶんの平行線を描く。
        private const int HalfLineCount = 12;

        // 中央矩形の太さ（画面ピクセル基準）。
        private const float BorderThicknessPixels = 3.0f;
        private const int BorderParallelLineCount = 3;

        // 4隅のドラッグハンドルマーカーの大きさ（画面ピクセル基準、ScaleView_Plan K-3節）。
        // OrthoIdentityRegionHandleの当たり判定の閾値とは独立した、見た目上のサイズ。
        private const float CornerHandleSizePixels = 6.0f;

        private static readonly Color GridColor = new(1.0f, 1.0f, 1.0f, 0.18f);
        private static readonly Color GridColorHidden = new(1.0f, 1.0f, 1.0f, 0.05f);
        private static readonly Color BorderColor = new(1.0f, 0.85f, 0.2f, 0.9f);
        private static readonly Color BorderColorHidden = new(1.0f, 0.85f, 0.2f, 0.25f);

        private static Material s_LineMaterial;
        private static float s_LastRectDiagnosticLogTime = float.NegativeInfinity;

        /// <summary>
        /// このScene Viewへグリッド・中央矩形を描画します。呼び出し側
        /// （<see cref="OrthoSceneViewDriver"/>）が既にRepaintイベント・Orthographic判定を
        /// 済ませている前提です。
        /// </summary>
        internal static void Draw(SceneView sceneView)
        {
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (!state.OrthoLogGridEnabled)
            {
                return;
            }

            Camera camera = sceneView.camera;
            Transform camT = camera.transform;
            OrthographicViewSettings settings = OrthoWarpCameraSelection.ResolveSceneViewSettings(camera, state);
            double spacing = ComputeGridSpacing(settings.LinearHalfHeight);

            Vector3 right = camT.right;
            Vector3 up = camT.up;

            // グリッド平面の描画位置は、ワープ原点（ScaleView_Plan P節）の深度をNear Clipに
            // 対して安全な値へクランプしたもの。ワープ原点は camPos + forward*offset として
            // 構成される（OrthoWarpCameraSelection.ResolveWarpOrigin）ため、Right/Up成分は
            // 常にカメラの現在位置と一致することが代数的に保証されており（forward⊥right/up）、
            // 補正はここでは不要（視点をどう回転させても常に画面中央になる）。深度だけは、
            // 対数グリッドを有効化した直後（offset=0、camPosと厳密に一致）などにNear Clipより
            // 手前（深度0）になり得るため、安全な最小値へクランプする（D-1・O-6節と同じ理由）。
            Vector3 warpOrigin = OrthoWarpCameraSelection.ResolveWarpOrigin(camera, state);
            float warpDepth = Vector3.Dot(warpOrigin - camT.position, camT.forward);
            float safeMinDepth = camera.nearClipPlane * 4.0f;
            float renderDepth = Mathf.Max(warpDepth, safeMinDepth);

            Vector3 planeOrigin = camT.position + (camT.forward * renderDepth);

            EnsureLineMaterial();

            // パス1: 手前にあるグリッド（通常のZTest、不透明）。
            DrawPass(CompareFunction.LessEqual, GridColor, BorderColor,
                planeOrigin, right, up, spacing, settings, camera);

            // パス2: シーン内オブジェクトの裏に隠れた部分（ZTestを反転、半透明）。
            DrawPass(CompareFunction.Greater, GridColorHidden, BorderColorHidden,
                planeOrigin, right, up, spacing, settings, camera);
        }

        private static void DrawPass(
            CompareFunction zTest, Color gridColor, Color borderColor,
            Vector3 planeOrigin, Vector3 right, Vector3 up, double spacing,
            in OrthographicViewSettings settings, Camera camera)
        {
            s_LineMaterial.SetInt("_ZTest", (int)zTest);
            s_LineMaterial.SetPass(0);

            GL.PushMatrix();
            GL.Begin(GL.LINES);

            GL.Color(gridColor);
            DrawViewPlaneGrid(planeOrigin, right, up, settings, spacing);

            GL.Color(borderColor);
            DrawCentralRectangleBorder(planeOrigin, right, up, settings, camera);
            DrawCornerHandles(planeOrigin, right, up, settings, camera);

            GL.End();
            GL.PopMatrix();
        }

        /// <summary>
        /// カメラのView Plane（Right/Up方向）に正対する2Dグリッドを描きます。
        /// 水平線（Y一定、X方向へ伸びる）と垂直線（X一定、Y方向へ伸びる）の2方向のみで、
        /// ワールド座標系のXZ/YZ平面は描きません（グリッドは常に画面に正対する1枚の矩形）。
        /// 格子線（varying軸方向のオフセット）はワールド座標のspacing倍数へスナップするため、
        /// カメラをパンしても線はワールドに固定されたまま流れます。圧縮の中心は常にカメラの
        /// Right/Up位置（q=0）です。
        /// </summary>
        private static void DrawViewPlaneGrid(
            Vector3 planeOrigin, Vector3 right, Vector3 up, in OrthographicViewSettings settings, double spacing)
        {
            double offsetX = Vector3.Dot(planeOrigin, right);
            double offsetY = Vector3.Dot(planeOrigin, up);

            // 水平線: Yをワールド座標のspacing倍数へスナップして固定。Xはカメラ中心（0）から
            // 指数的セグメントで両側へ伸ばす。
            double snappedY = Math.Round(offsetY / spacing) * spacing;
            for (int b = -HalfLineCount; b <= HalfLineCount; b++)
            {
                double worldY = snappedY + (b * spacing);
                double localY = worldY - offsetY;
                DrawOneLine(isHorizontal: true, fixedCoord: localY, spacing, planeOrigin, right, up, settings);
            }

            // 垂直線: Xをワールド座標のspacing倍数へスナップして固定。Yはカメラ中心（0）から
            // 指数的セグメントで両側へ伸ばす。
            double snappedX = Math.Round(offsetX / spacing) * spacing;
            for (int a = -HalfLineCount; a <= HalfLineCount; a++)
            {
                double worldX = snappedX + (a * spacing);
                double localX = worldX - offsetX;
                DrawOneLine(isHorizontal: false, fixedCoord: localX, spacing, planeOrigin, right, up, settings);
            }
        }

        private static void DrawOneLine(
            bool isHorizontal, double fixedCoord, double spacing,
            Vector3 planeOrigin, Vector3 right, Vector3 up, in OrthographicViewSettings settings)
        {
            for (int s = -Segments; s < Segments; s++)
            {
                double c1 = SegmentBoundary(s, spacing);
                double c2 = SegmentBoundary(s + 1, spacing);

                double2 local1 = isHorizontal ? new double2(c1, fixedCoord) : new double2(fixedCoord, c1);
                double2 local2 = isHorizontal ? new double2(c2, fixedCoord) : new double2(fixedCoord, c2);

                if (!ProjectPoint(local1, settings, out double2 mapped1) ||
                    !ProjectPoint(local2, settings, out double2 mapped2))
                {
                    continue;
                }

                Vector3 wp1 = planeOrigin + (right * (float)mapped1.x) + (up * (float)mapped1.y);
                Vector3 wp2 = planeOrigin + (right * (float)mapped2.x) + (up * (float)mapped2.y);

                GL.Vertex(wp1);
                GL.Vertex(wp2);
            }
        }

        /// <summary>
        /// セグメント境界の位置を、中心（s=0）から指数的に配置します。<c>|s|</c>が1増えるごとに
        /// 中心からの距離がほぼ倍増するため、対数圧縮で急激に縮む遠方領域でも、線形分割のように
        /// 最初のセグメントだけで大部分が対数域の奥へ飛んでしまうことがありません。
        /// </summary>
        private static double SegmentBoundary(int s, double spacing)
        {
            if (s == 0)
            {
                return 0.0;
            }

            double sign = s < 0 ? -1.0 : 1.0;
            double magnitude = Math.Abs(s);
            return sign * (Math.Pow(2.0, magnitude) - 1.0) * spacing;
        }

        /// <summary>
        /// カメラのView Plane上のローカル座標（Right/Up基準）を対数投影します。
        /// Grid表示は常に画面に正対する2D平面なので、3D回転変換（TryToCameraSpace等）は
        /// 使わず、X/Y独立の圧縮写像だけで完結します（ScaleView_Plan N節）。
        /// </summary>
        private static bool ProjectPoint(
            double2 localXY, in OrthographicViewSettings settings, out double2 mapped)
        {
            return OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                localXY, settings.LinearHalfWidth, settings.LinearHalfHeight,
                settings.SmaxX, settings.SmaxY, out mapped);
        }

        /// <summary>
        /// 画面中央50%（恒等領域）の境界を太線で描きます。恒等領域は定義上まったく歪まないため、
        /// カメラのRight/Up方向へ<c>±Hw</c>/<c>±Hh</c>だけ動かすだけで正確な位置になります
        /// （ScaleView_Plan D節）。太さは平行線を数本重ねて表現します（<c>GL.LINES</c>は線幅を
        /// 持てないため）。
        /// </summary>
        private static void DrawCentralRectangleBorder(
            Vector3 planeOrigin, Vector3 right, Vector3 up, in OrthographicViewSettings settings, Camera camera)
        {
            GetIdentityCorners(planeOrigin, right, up, settings,
                out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight, out Vector3 bottomLeft);

            float worldPerPixel = (2.0f * camera.orthographicSize) / Mathf.Max(camera.pixelHeight, 1.0f);
            float thickness = worldPerPixel * BorderThicknessPixels;

            DrawThickSegment(topLeft, topRight, up, thickness);
            DrawThickSegment(topRight, bottomRight, right, thickness);
            DrawThickSegment(bottomRight, bottomLeft, up, thickness);
            DrawThickSegment(bottomLeft, topLeft, right, thickness);
        }

        /// <summary>
        /// 恒等領域の4隅がドラッグ可能であることを示す、小さな正方形マーカーを描きます
        /// （ScaleView_Plan K-3節）。当たり判定は<see cref="OrthoIdentityRegionHandle"/>が
        /// <see cref="GetIdentityCorners"/>を使って別途行います。
        /// </summary>
        private static void DrawCornerHandles(
            Vector3 planeOrigin, Vector3 right, Vector3 up, in OrthographicViewSettings settings, Camera camera)
        {
            GetIdentityCorners(planeOrigin, right, up, settings,
                out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight, out Vector3 bottomLeft);

            float worldPerPixel = (2.0f * camera.orthographicSize) / Mathf.Max(camera.pixelHeight, 1.0f);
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

        /// <summary>
        /// 恒等領域の4隅のワールド座標を計算します。境界線・ハンドルの描画と、
        /// <see cref="OrthoIdentityRegionHandle"/>の当たり判定の両方が使う共通の式です。
        /// </summary>
        internal static void GetIdentityCorners(
            Vector3 planeOrigin, Vector3 right, Vector3 up, in OrthographicViewSettings settings,
            out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight, out Vector3 bottomLeft)
        {
            var hw = (float)settings.LinearHalfWidth;
            var hh = (float)settings.LinearHalfHeight;

            topLeft = planeOrigin + (-right * hw) + (up * hh);
            topRight = planeOrigin + (right * hw) + (up * hh);
            bottomRight = planeOrigin + (right * hw) + (-up * hh);
            bottomLeft = planeOrigin + (-right * hw) + (-up * hh);
        }

        private static void DrawThickSegment(Vector3 p1, Vector3 p2, Vector3 perpendicular, float thickness)
        {
            for (int i = 0; i < BorderParallelLineCount; i++)
            {
                float t = BorderParallelLineCount == 1
                    ? 0.0f
                    : ((i / (float)(BorderParallelLineCount - 1)) - 0.5f);
                Vector3 offset = perpendicular * (t * thickness);

                GL.Vertex(p1 + offset);
                GL.Vertex(p2 + offset);
            }
        }

        /// <summary>
        /// 恒等領域（半高）の内側に<see cref="TargetLinesInHalfHeight"/>本程度のグリッド線が
        /// 収まるよう、10のべき乗から間隔を選びます。
        /// </summary>
        private static double ComputeGridSpacing(double halfHeight)
        {
            if (!IsFinite(halfHeight) || halfHeight <= 0.0)
            {
                return 1.0;
            }

            double target = halfHeight / TargetLinesInHalfHeight;
            double exponent = Math.Round(Math.Log10(Math.Max(target, 1e-9)));
            return Math.Pow(10.0, exponent);
        }

        private static void EnsureLineMaterial()
        {
            if (s_LineMaterial != null)
            {
                return;
            }

            Shader shader = Shader.Find("Hidden/Internal-Colored");
            s_LineMaterial = new Material(shader);
            s_LineMaterial.hideFlags = HideFlags.HideAndDontSave;
            s_LineMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            s_LineMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            s_LineMaterial.SetInt("_Cull", (int)CullMode.Off);
            s_LineMaterial.SetInt("_ZWrite", 0);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}

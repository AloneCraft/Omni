using System;
using System.Collections.Generic;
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
        // 恒等領域の内側（線形域）だけで使う（ScaleView_Plan Q-4-a節）。
        private const double TargetLinesInHalfHeight = 4.0;

        // 恒等領域の外側は、桁（10のべき乗、q=10,100,...,q_max）ごとに1本の目盛り線を引く
        // （ScaleView_Plan Q-4-a節）。1桁の間をこの本数の中間点で分割し、対数圧縮のカーブに
        // 沿って線が滑らかに見えるようにする（D-5節の指数的セグメント分割の後継）。
        private const int SubdivisionsPerDecade = 2;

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

        // 桁区切りグリッド線（Q-4-a節）用の再利用バッファ。Repaintのたびに割り当てないよう
        // static使い回しにする。
        private static readonly List<double> s_DecadeMarksX = new();
        private static readonly List<double> s_DecadeMarksY = new();
        private static readonly List<double> s_CurveBreakpointsX = new();
        private static readonly List<double> s_CurveBreakpointsY = new();

        // DrawSymmetricLineの一時バッファ（正側1象限ぶんの写像結果を使い回す、下記参照）。
        private static readonly List<double2> s_MappedBuffer = new();
        private static readonly List<bool> s_MappedBufferValid = new();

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

            // 桁区切りグリッド線（Q-4-a節）は2パス共通なので、パスごとの再構築を避けるため
            // ここで1回だけ組み立てる。
            BuildDecadeMarks(settings.QMaxX, s_DecadeMarksX);
            BuildDecadeMarks(settings.QMaxY, s_DecadeMarksY);
            BuildCurveBreakpoints(settings.QMaxX, s_CurveBreakpointsX);
            BuildCurveBreakpoints(settings.QMaxY, s_CurveBreakpointsY);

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
            DrawInteriorGrid(planeOrigin, right, up, settings, spacing);
            DrawExteriorDecadeGrid(planeOrigin, right, up, settings);

            GL.Color(borderColor);
            DrawCentralRectangleBorder(planeOrigin, right, up, settings, camera);
            DrawCornerHandles(planeOrigin, right, up, settings, camera);

            GL.End();
            GL.PopMatrix();
        }

        /// <summary>
        /// 恒等領域（<c>|q|&lt;=1</c>）の内側だけに、世界位置にアンカーされた線形グリッドを描きます。
        /// 恒等領域内は無歪みなので圧縮写像を経由せず、矩形内にクリップした直線として描けます
        /// （ScaleView_Plan D-2節の世界アンカーはこの内側の細目盛りにのみ適用）。
        /// </summary>
        private static void DrawInteriorGrid(
            Vector3 planeOrigin, Vector3 right, Vector3 up, in OrthographicViewSettings settings, double spacing)
        {
            double offsetX = Vector3.Dot(planeOrigin, right);
            double offsetY = Vector3.Dot(planeOrigin, up);
            double hw = settings.LinearHalfWidth;
            double hh = settings.LinearHalfHeight;

            var halfCountX = (int)Math.Ceiling(hw / spacing);
            var halfCountY = (int)Math.Ceiling(hh / spacing);

            double snappedY = Math.Round(offsetY / spacing) * spacing;
            for (int b = -halfCountY; b <= halfCountY; b++)
            {
                double localY = (snappedY + (b * spacing)) - offsetY;
                if (localY < -hh || localY > hh)
                {
                    continue;
                }

                GL.Vertex(planeOrigin + (right * (float)-hw) + (up * (float)localY));
                GL.Vertex(planeOrigin + (right * (float)hw) + (up * (float)localY));
            }

            double snappedX = Math.Round(offsetX / spacing) * spacing;
            for (int a = -halfCountX; a <= halfCountX; a++)
            {
                double localX = (snappedX + (a * spacing)) - offsetX;
                if (localX < -hw || localX > hw)
                {
                    continue;
                }

                GL.Vertex(planeOrigin + (right * (float)localX) + (up * (float)-hh));
                GL.Vertex(planeOrigin + (right * (float)localX) + (up * (float)hh));
            }
        }

        /// <summary>
        /// 恒等領域の外側に、桁（10のべき乗、<c>q=10,100,...,q_max</c>）ごとに1本ずつ目盛り線を
        /// 引きます（ScaleView_Plan Q-4-a節）。「あと何桁で選択したデータ型の限界か」が直接
        /// 読み取れることと、最後の目盛りが必ず画面端（q_max）にちょうど到達することの両方を
        /// 満たします。世界位置へのアンカーはしません（桁の意味自体が恒等領域からの相対距離の
        /// ため、内側の細目盛りと異なりパン追従よりも桁の可読性を優先します）。
        /// </summary>
        private static void DrawExteriorDecadeGrid(
            Vector3 planeOrigin, Vector3 right, Vector3 up, in OrthographicViewSettings settings)
        {
            // 垂直線（X一定、Yへ伸びる）: Xの桁ごとに1本。
            DrawDecadeLines(
                isHorizontal: false, settings, planeOrigin, right, up,
                fixedAxisDecadeMarks: s_DecadeMarksX, variableAxisCurveBreakpoints: s_CurveBreakpointsY);

            // 水平線（Y一定、Xへ伸びる）: Yの桁ごとに1本。
            DrawDecadeLines(
                isHorizontal: true, settings, planeOrigin, right, up,
                fixedAxisDecadeMarks: s_DecadeMarksY, variableAxisCurveBreakpoints: s_CurveBreakpointsX);
        }

        private static void DrawDecadeLines(
            bool isHorizontal, in OrthographicViewSettings settings,
            Vector3 planeOrigin, Vector3 right, Vector3 up,
            List<double> fixedAxisDecadeMarks, List<double> variableAxisCurveBreakpoints)
        {
            double fixedHalfExtent = isHorizontal ? settings.LinearHalfHeight : settings.LinearHalfWidth;

            for (int i = 0; i < fixedAxisDecadeMarks.Count; i++)
            {
                double fixedLocalPositive = fixedAxisDecadeMarks[i] * fixedHalfExtent;
                DrawSymmetricLine(
                    isHorizontal, fixedLocalPositive, variableAxisCurveBreakpoints, planeOrigin, right, up, settings);
            }
        }

        /// <summary>
        /// 固定座標の正側1本ぶんだけ<see cref="ProjectPoint"/>を計算し、固定・可変座標それぞれの
        /// 符号反転（4象限ぶん）へ使い回しながら描きます。<see cref="OrthoProjectionMath"/>の
        /// 圧縮は軸ごとに独立かつ奇関数（<c>mapped(-q)=-mapped(q)</c>、
        /// <c>OrthoProjectionMathTests.TryMapRectangleHybridLinearLog_AxisIndependence</c>で
        /// 検証済み）なので、正側の写像結果さえあれば他の3象限は符号反転だけで正確に求まります。
        /// 桁数が多い（q_maxが巨大な）データ型でも<see cref="ProjectPoint"/>の呼び出し回数を
        /// 1/4に抑えられます（ScaleView_Plan Q-4-a節）。
        /// </summary>
        private static void DrawSymmetricLine(
            bool isHorizontal, double fixedLocalPositive, List<double> variableBreakpoints,
            Vector3 planeOrigin, Vector3 right, Vector3 up, in OrthographicViewSettings settings)
        {
            double variableHalfExtent = isHorizontal ? settings.LinearHalfWidth : settings.LinearHalfHeight;

            s_MappedBuffer.Clear();
            s_MappedBufferValid.Clear();
            for (int i = 0; i < variableBreakpoints.Count; i++)
            {
                double v = variableBreakpoints[i] * variableHalfExtent;
                double2 local = isHorizontal
                    ? new double2(v, fixedLocalPositive)
                    : new double2(fixedLocalPositive, v);

                bool ok = ProjectPoint(local, settings, out double2 mapped);
                s_MappedBuffer.Add(mapped);
                s_MappedBufferValid.Add(ok);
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

                        double2 m1 = ApplyQuadrantSign(s_MappedBuffer[i], isHorizontal, fixedSign, variableSign);
                        double2 m2 = ApplyQuadrantSign(s_MappedBuffer[i + 1], isHorizontal, fixedSign, variableSign);

                        GL.Vertex(planeOrigin + (right * (float)m1.x) + (up * (float)m1.y));
                        GL.Vertex(planeOrigin + (right * (float)m2.x) + (up * (float)m2.y));
                    }
                }
            }
        }

        /// <summary>
        /// 正側で計算済みの写像結果へ、固定座標・可変座標それぞれの符号反転を適用します。
        /// 垂直線（<paramref name="isHorizontal"/>=false）は固定=X・可変=Y、水平線は
        /// 固定=Y・可変=Xに対応します。
        /// </summary>
        private static double2 ApplyQuadrantSign(double2 mapped, bool isHorizontal, int fixedSign, int variableSign)
        {
            return isHorizontal
                ? new double2(mapped.x * variableSign, mapped.y * fixedSign)
                : new double2(mapped.x * fixedSign, mapped.y * variableSign);
        }

        /// <summary>
        /// 桁（10のべき乗）の目盛り位置一覧を返します。<c>q=10,100,...,10^n</c>と、最後に必ず
        /// <paramref name="qMax"/>自体を（端数の桁として）加えます。<c>q=1</c>（恒等領域の境界）は
        /// 太線の矩形枠として既に描画されているため含めません。
        /// </summary>
        private static void BuildDecadeMarks(double qMax, List<double> buffer)
        {
            buffer.Clear();
            if (!IsFinite(qMax) || qMax <= 1.0)
            {
                return;
            }

            double mark = 10.0;
            while (mark < qMax)
            {
                buffer.Add(mark);
                mark *= 10.0;
            }

            buffer.Add(qMax);
        }

        /// <summary>
        /// 0から<paramref name="qMax"/>までを、対数圧縮のカーブが滑らかに見える密度で分割した
        /// 位置（正規化距離q）の一覧を返します。恒等領域内（0〜1）は直線のため2点のみ、
        /// 1以降は1桁につき<see cref="SubdivisionsPerDecade"/>個の中間点を挟みます
        /// （D-5節の指数的セグメント分割を、10のべき乗の桁区切りへ置き換えたもの）。
        /// 最後の要素は必ず<paramref name="qMax"/>ちょうどです。
        /// </summary>
        private static void BuildCurveBreakpoints(double qMax, List<double> buffer)
        {
            buffer.Clear();
            buffer.Add(0.0);

            if (!IsFinite(qMax) || qMax <= 1.0)
            {
                buffer.Add(IsFinite(qMax) && qMax > 0.0 ? qMax : 1.0);
                return;
            }

            buffer.Add(1.0);

            double logQMax = Math.Log10(qMax);
            var fullDecadeCount = (int)Math.Floor(logQMax);

            for (int decadeIndex = 0; decadeIndex < fullDecadeCount; decadeIndex++)
            {
                for (int i = 1; i <= SubdivisionsPerDecade; i++)
                {
                    double t = i / (double)SubdivisionsPerDecade;
                    buffer.Add(Math.Pow(10.0, decadeIndex + t));
                }
            }

            if (logQMax > fullDecadeCount)
            {
                for (int i = 1; i < SubdivisionsPerDecade; i++)
                {
                    double t = i / (double)SubdivisionsPerDecade;
                    double logValue = fullDecadeCount + ((logQMax - fullDecadeCount) * t);
                    buffer.Add(Math.Pow(10.0, logValue));
                }
            }

            buffer.Add(qMax);
        }

        /// <summary>
        /// カメラのView Plane上のローカル座標（Right/Up基準）を対数投影します。
        /// Grid表示は常に画面に正対する2D平面なので、3D回転変換（TryToCameraSpace等）は
        /// 使わず、X/Y独立の圧縮写像だけで完結します（ScaleView_Plan N節）。<c>Bounded</c>関数へ
        /// 渡す<c>smax</c>引数は、画面上の到達点（<c>SmaxX</c>/<c>SmaxY</c>）ではなく、選択した
        /// データ型のq_maxでちょうどそこへ到達するよう再チューニングした内部パラメータ
        /// （<c>SmaxCurveX</c>/<c>SmaxCurveY</c>、ScaleView_Plan Q-4節）です。
        /// </summary>
        private static bool ProjectPoint(
            double2 localXY, in OrthographicViewSettings settings, out double2 mapped)
        {
            return OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                localXY, settings.LinearHalfWidth, settings.LinearHalfHeight,
                settings.SmaxCurveX, settings.SmaxCurveY, out mapped);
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

using System;
using Unity.Mathematics;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Scene ViewのOrthographic（平行投影）編集用、View Plane（X/Y）とDepth（Z）に対する
    /// 3D対数投影の純粋関数群です。Unity Editorでの編集支援専用（<c>Omni.Editor</c>アセンブリ
    /// 限定）であり、Runtime側のPerspective用<c>Omni.Core.ScaleProjectionMath</c>とは
    /// 意図的に独立しています（設計判断の理由は ScaleView_Plan J-1節を参照）。
    /// </summary>
    internal static class OrthoProjectionMath
    {
        private const double NaturalLogOfTwo = 0.69314718055994530942;
        private const double InverseNaturalLogOfTwo = 1.4426950408889634074;

        /// <summary>
        /// X/Y独立の有界対数写像を試みます（ScaleView_Plan N節）。<c>qx=x/Hw</c>・
        /// <c>qy=y/Hh</c>それぞれを独立に<see cref="TryBounded"/>で
        /// <paramref name="smaxX"/>・<paramref name="smaxY"/>へ漸近するよう圧縮します。
        /// <para>
        /// 以前は<c>r=max(|qx|,|qy|)</c>による矩形距離（L∞）の単一スカラー圧縮で、
        /// 原点からの方向（角度）を保存していましたが、四隅ドラッグ（K節）で恒等領域の
        /// 半幅・半高の画面比率（<c>Hw/W</c>・<c>Hh/H</c>）が非対称になりうるようになったため、
        /// 単一の<c>Smax</c>では両軸を同時に画面端ちょうどへ到達させることができなくなった
        /// （非対称のとき、方向保存と画面いっぱいに使うことの両立が数学的に不可能）。
        /// 「対数域が常に画面端まで届く」ことを優先し、X/Yを独立に圧縮する方式へ変更した
        /// （水平線・垂直線は圧縮後も直線のまま。対角線方向の直線は境界付近でわずかに折れうる）。
        /// </para>
        /// </summary>
        /// <param name="relativeXY">View Plane上の、ワープ中心（カメラ）からの相対位置。</param>
        /// <param name="linearHalfWidth">正で有限な、恒等領域の半幅（Hw）。</param>
        /// <param name="linearHalfHeight">正で有限な、恒等領域の半高（Hh）。</param>
        /// <param name="smaxX">1より大きい、X方向の正規化距離の上限（画面右端に対応する値）。</param>
        /// <param name="smaxY">1より大きい、Y方向の正規化距離の上限（画面上端に対応する値）。</param>
        /// <param name="mappedXY">写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        public static bool TryMapRectangleHybridLinearLog(
            double2 relativeXY,
            double linearHalfWidth,
            double linearHalfHeight,
            double smaxX,
            double smaxY,
            out double2 mappedXY)
        {
            mappedXY = double2.zero;
            if (!TryMapAxisBounded(relativeXY.x, linearHalfWidth, smaxX, out double mappedX) ||
                !TryMapAxisBounded(relativeXY.y, linearHalfHeight, smaxY, out double mappedY))
            {
                return false;
            }

            mappedXY = new double2(mappedX, mappedY);
            return true;
        }

        /// <summary>
        /// <see cref="TryMapRectangleHybridLinearLog"/>の逆写像です。
        /// </summary>
        /// <param name="mappedXY">写像後のView Plane上の相対位置。</param>
        /// <param name="linearHalfWidth">正で有限な、恒等領域の半幅（Hw）。</param>
        /// <param name="linearHalfHeight">正で有限な、恒等領域の半高（Hh）。</param>
        /// <param name="smaxX">順方向と同じ、X方向の正規化距離の上限。</param>
        /// <param name="smaxY">順方向と同じ、Y方向の正規化距離の上限。</param>
        /// <param name="relativeXY">逆写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>
        /// 入出力がすべて有限で、かつ<paramref name="mappedXY"/>の各軸が画面端
        /// （<paramref name="smaxX"/>・<paramref name="smaxY"/>）未満であればtrue。
        /// 画面端以遠は逆写像不能。
        /// </returns>
        public static bool TryUnmapRectangleHybridLinearLog(
            double2 mappedXY,
            double linearHalfWidth,
            double linearHalfHeight,
            double smaxX,
            double smaxY,
            out double2 relativeXY)
        {
            relativeXY = double2.zero;
            if (!TryUnmapAxisBounded(mappedXY.x, linearHalfWidth, smaxX, out double x) ||
                !TryUnmapAxisBounded(mappedXY.y, linearHalfHeight, smaxY, out double y))
            {
                return false;
            }

            relativeXY = new double2(x, y);
            return true;
        }

        /// <summary>
        /// Depth（Z）の有界対数写像です。符号付き・前後対称で、単調増加のため深度ソート
        /// （前後関係）を保ちます。Orthographicの深度バッファは線形ですが、論理座標が
        /// 巨大なとき絶対レンジがfar clip超え・深度float精度不足で破綻するため、X/Yと
        /// 同じ有界カーブで圧縮します（ScaleView_Plan A節）。
        /// </summary>
        /// <param name="relativeZ">ワープ中心（カメラ）からの相対Z（Forward方向、符号付き）。</param>
        /// <param name="halfDepth">正で有限な、恒等領域の半奥行き（Dz）。</param>
        /// <param name="smax">1より大きい、正規化距離の上限（深度端に対応する値）。</param>
        /// <param name="mappedZ">写像後のZ。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        public static bool TryMapDepthBounded(
            double relativeZ, double halfDepth, double smax, out double mappedZ)
        {
            mappedZ = 0.0;
            if (!IsFinite(relativeZ) || !IsPositiveFinite(halfDepth))
            {
                return false;
            }

            double qz = relativeZ / halfDepth;
            if (!IsFinite(qz))
            {
                return false;
            }

            if (!TryBounded(Math.Abs(qz), smax, out double mappedAbs))
            {
                return false;
            }

            double sign = qz < 0.0 ? -1.0 : 1.0;
            double candidate = sign * mappedAbs * halfDepth;
            if (!IsFinite(candidate))
            {
                return false;
            }

            mappedZ = candidate;
            return true;
        }

        /// <summary>
        /// <see cref="TryMapDepthBounded"/>の逆写像です。
        /// </summary>
        public static bool TryUnmapDepthBounded(
            double mappedZ, double halfDepth, double smax, out double relativeZ)
        {
            relativeZ = 0.0;
            if (!IsFinite(mappedZ) || !IsPositiveFinite(halfDepth))
            {
                return false;
            }

            double qz = mappedZ / halfDepth;
            if (!IsFinite(qz))
            {
                return false;
            }

            if (!TryBoundedInverse(Math.Abs(qz), smax, out double q))
            {
                return false;
            }

            double sign = qz < 0.0 ? -1.0 : 1.0;
            double candidate = sign * q * halfDepth;
            if (!IsFinite(candidate))
            {
                return false;
            }

            relativeZ = candidate;
            return true;
        }

        /// <summary>
        /// 比較検証専用：X/Y各軸を独立に有界対数写像します（SignLog）。
        /// 中心を通らない軸平行線の直線性を保つ一方、任意角の直線は角度が歪みます
        /// （ScaleView_Plan E節の比較表参照）。本番の投影方式としては採用しません。
        /// </summary>
        public static bool TryMapRectangleSignLog(
            double2 relativeXY,
            double linearHalfWidth,
            double linearHalfHeight,
            double smax,
            out double2 mappedXY)
        {
            mappedXY = double2.zero;
            if (!TryMapAxisBounded(relativeXY.x, linearHalfWidth, smax, out double mappedX) ||
                !TryMapAxisBounded(relativeXY.y, linearHalfHeight, smax, out double mappedY))
            {
                return false;
            }

            mappedXY = new double2(mappedX, mappedY);
            return true;
        }

        /// <summary>
        /// 共通の有界カーブです（ScaleView_Plan A-1/A-2節）。
        /// <c>q&lt;=1</c>では恒等、<c>q&gt;1</c>では<paramref name="smax"/>へ漸近する対数圧縮。
        /// 境界<c>q=1</c>で位置・傾き（=1）とも連続で、折れ目が出ません。
        /// </summary>
        /// <param name="q">非負で有限な正規化距離。</param>
        /// <param name="smax">1より大きい、写像結果の上限（漸近値）。</param>
        /// <param name="mapped">写像結果。<c>q</c>が有限なら常に<c>[0, smax)</c>の範囲。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        private static bool TryBounded(double q, double smax, out double mapped)
        {
            mapped = 0.0;
            if (!IsFinite(q) || q < 0.0 || !IsFinite(smax) || smax <= 1.0)
            {
                return false;
            }

            if (q <= 1.0)
            {
                mapped = q;
                return true;
            }

            // k = ln2/(smax-1) は、境界 q=1 で対数側の傾きが線形側の傾き1と一致する
            // （継ぎ目なし）条件から導出される。導出はScaleView_Plan A-2節参照。
            double k = NaturalLogOfTwo / (smax - 1.0);
            double log2Q = Math.Log(q) * InverseNaturalLogOfTwo;
            double kLog2Q = k * log2Q;
            if (!IsFinite(kLog2Q))
            {
                return false;
            }

            double candidate = smax - ((smax - 1.0) / (1.0 + kLog2Q));
            if (!IsFinite(candidate))
            {
                return false;
            }

            mapped = candidate;
            return true;
        }

        /// <summary>
        /// <see cref="TryBounded"/>の逆写像です。<paramref name="mapped"/>が
        /// <paramref name="smax"/>以上（画面端以遠、漸近線に到達）のときは逆写像不能としてfalse。
        /// </summary>
        private static bool TryBoundedInverse(double mapped, double smax, out double q)
        {
            q = 0.0;
            if (!IsFinite(mapped) || mapped < 0.0 || !IsFinite(smax) || smax <= 1.0)
            {
                return false;
            }

            if (mapped <= 1.0)
            {
                q = mapped;
                return true;
            }

            double u = (mapped - 1.0) / (smax - 1.0);
            if (!IsFinite(u) || u >= 1.0)
            {
                return false;
            }

            double k = NaturalLogOfTwo / (smax - 1.0);
            double log2R = u / (k * (1.0 - u));
            if (!IsFinite(log2R))
            {
                return false;
            }

            double candidate = Math.Pow(2.0, log2R);
            if (!IsFinite(candidate))
            {
                return false;
            }

            q = candidate;
            return true;
        }

        private static bool TryMapAxisBounded(
            double relative, double halfExtent, double smax, out double mapped)
        {
            mapped = 0.0;
            if (!IsFinite(relative) || !IsPositiveFinite(halfExtent))
            {
                return false;
            }

            double q = relative / halfExtent;
            if (!IsFinite(q))
            {
                return false;
            }

            double absQ = Math.Abs(q);
            if (!TryBounded(absQ, smax, out double mappedAbs))
            {
                return false;
            }

            double sign = q < 0.0 ? -1.0 : 1.0;
            double candidate = sign * mappedAbs * halfExtent;
            if (!IsFinite(candidate))
            {
                return false;
            }

            mapped = candidate;
            return true;
        }

        /// <summary>
        /// <see cref="TryMapAxisBounded"/>の逆写像です。
        /// </summary>
        private static bool TryUnmapAxisBounded(
            double mapped, double halfExtent, double smax, out double relative)
        {
            relative = 0.0;
            if (!IsFinite(mapped) || !IsPositiveFinite(halfExtent))
            {
                return false;
            }

            double q = mapped / halfExtent;
            if (!IsFinite(q))
            {
                return false;
            }

            double absQ = Math.Abs(q);
            if (!TryBoundedInverse(absQ, smax, out double r))
            {
                return false;
            }

            double sign = q < 0.0 ? -1.0 : 1.0;
            double candidate = sign * r * halfExtent;
            if (!IsFinite(candidate))
            {
                return false;
            }

            relative = candidate;
            return true;
        }

        private static bool IsPositiveFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}

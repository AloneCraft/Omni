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
        /// アスペクト比正規化された矩形距離（L∞）を使う有界対数写像を試みます。
        /// <c>r=max(|x/Hw|,|y/Hh|)</c>として、<c>r&lt;=1</c>では恒等、<c>r&gt;1</c>では
        /// <see cref="TryBounded"/>で<paramref name="smax"/>へ漸近するよう圧縮します
        /// （ScaleView_Plan A節）。
        /// </summary>
        /// <param name="relativeXY">View Plane上の、ワープ中心（カメラ）からの相対位置。</param>
        /// <param name="linearHalfWidth">正で有限な、恒等領域の半幅（Hw）。</param>
        /// <param name="linearHalfHeight">正で有限な、恒等領域の半高（Hh）。</param>
        /// <param name="smax">1より大きい、正規化距離の上限（画面端に対応する値）。</param>
        /// <param name="mappedXY">写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        public static bool TryMapRectangleHybridLinearLog(
            double2 relativeXY,
            double linearHalfWidth,
            double linearHalfHeight,
            double smax,
            out double2 mappedXY)
        {
            mappedXY = double2.zero;
            if (!IsFinite(relativeXY) ||
                !IsPositiveFinite(linearHalfWidth) ||
                !IsPositiveFinite(linearHalfHeight))
            {
                return false;
            }

            double qx = relativeXY.x / linearHalfWidth;
            double qy = relativeXY.y / linearHalfHeight;
            if (!IsFinite(qx) || !IsFinite(qy))
            {
                return false;
            }

            double r = Math.Max(Math.Abs(qx), Math.Abs(qy));
            if (r == 0.0)
            {
                mappedXY = double2.zero;
                return true;
            }

            if (!TryBounded(r, smax, out double mappedR))
            {
                return false;
            }

            double scale = mappedR / r;
            if (!IsFinite(scale))
            {
                return false;
            }

            var candidate = new double2(
                qx * scale * linearHalfWidth,
                qy * scale * linearHalfHeight);
            if (!IsFinite(candidate))
            {
                return false;
            }

            mappedXY = candidate;
            return true;
        }

        /// <summary>
        /// <see cref="TryMapRectangleHybridLinearLog"/>の逆写像です。
        /// </summary>
        /// <param name="mappedXY">写像後のView Plane上の相対位置。</param>
        /// <param name="linearHalfWidth">正で有限な、恒等領域の半幅（Hw）。</param>
        /// <param name="linearHalfHeight">正で有限な、恒等領域の半高（Hh）。</param>
        /// <param name="smax">順方向と同じ、正規化距離の上限。</param>
        /// <param name="relativeXY">逆写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>
        /// 入出力がすべて有限で、かつ<paramref name="mappedXY"/>が画面端（<paramref name="smax"/>）
        /// 未満であればtrue。画面端以遠は逆写像不能。
        /// </returns>
        public static bool TryUnmapRectangleHybridLinearLog(
            double2 mappedXY,
            double linearHalfWidth,
            double linearHalfHeight,
            double smax,
            out double2 relativeXY)
        {
            relativeXY = double2.zero;
            if (!IsFinite(mappedXY) ||
                !IsPositiveFinite(linearHalfWidth) ||
                !IsPositiveFinite(linearHalfHeight))
            {
                return false;
            }

            double qx = mappedXY.x / linearHalfWidth;
            double qy = mappedXY.y / linearHalfHeight;
            if (!IsFinite(qx) || !IsFinite(qy))
            {
                return false;
            }

            double mappedR = Math.Max(Math.Abs(qx), Math.Abs(qy));
            if (mappedR == 0.0)
            {
                relativeXY = double2.zero;
                return true;
            }

            if (!TryBoundedInverse(mappedR, smax, out double r))
            {
                return false;
            }

            double scale = r / mappedR;
            if (!IsFinite(scale))
            {
                return false;
            }

            var candidate = new double2(
                qx * scale * linearHalfWidth,
                qy * scale * linearHalfHeight);
            if (!IsFinite(candidate))
            {
                return false;
            }

            relativeXY = candidate;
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
        /// 比較検証専用：楕円（L2）境界の有界対数写像です。
        /// 画面の4隅が必然的に対数域へ入るため本番では不採用（ScaleView_Plan D節）。
        /// </summary>
        public static bool TryMapEllipseHybridLinearLog(
            double2 relativeXY,
            double linearHalfWidth,
            double linearHalfHeight,
            double smax,
            out double2 mappedXY)
        {
            mappedXY = double2.zero;
            if (!IsFinite(relativeXY) ||
                !IsPositiveFinite(linearHalfWidth) ||
                !IsPositiveFinite(linearHalfHeight))
            {
                return false;
            }

            double qx = relativeXY.x / linearHalfWidth;
            double qy = relativeXY.y / linearHalfHeight;
            if (!IsFinite(qx) || !IsFinite(qy))
            {
                return false;
            }

            double r = Math.Sqrt((qx * qx) + (qy * qy));
            if (!IsFinite(r))
            {
                return false;
            }

            if (r == 0.0)
            {
                mappedXY = double2.zero;
                return true;
            }

            if (!TryBounded(r, smax, out double mappedR))
            {
                return false;
            }

            double scale = mappedR / r;
            if (!IsFinite(scale))
            {
                return false;
            }

            var candidate = new double2(
                qx * scale * linearHalfWidth,
                qy * scale * linearHalfHeight);
            if (!IsFinite(candidate))
            {
                return false;
            }

            mappedXY = candidate;
            return true;
        }

        /// <summary>
        /// 比較検証専用：Lp-norm（superellipse）境界の有界対数写像です。
        /// <paramref name="pNorm"/>が大きいほどL∞（矩形）に近づきクリースが緩和されますが、
        /// 有限なpでは矩形コーナーの完全な恒等保証をわずかに失います（ScaleView_Plan D-1節）。
        /// </summary>
        public static bool TryMapSuperellipseHybridLinearLog(
            double2 relativeXY,
            double linearHalfWidth,
            double linearHalfHeight,
            double smax,
            double pNorm,
            out double2 mappedXY)
        {
            mappedXY = double2.zero;
            if (!IsFinite(relativeXY) ||
                !IsPositiveFinite(linearHalfWidth) ||
                !IsPositiveFinite(linearHalfHeight) ||
                !IsFinite(pNorm) || pNorm < 1.0)
            {
                return false;
            }

            double qx = relativeXY.x / linearHalfWidth;
            double qy = relativeXY.y / linearHalfHeight;
            if (!IsFinite(qx) || !IsFinite(qy))
            {
                return false;
            }

            double absQx = Math.Abs(qx);
            double absQy = Math.Abs(qy);
            double r = Math.Pow(Math.Pow(absQx, pNorm) + Math.Pow(absQy, pNorm), 1.0 / pNorm);
            if (!IsFinite(r))
            {
                return false;
            }

            if (r == 0.0)
            {
                mappedXY = double2.zero;
                return true;
            }

            if (!TryBounded(r, smax, out double mappedR))
            {
                return false;
            }

            double scale = mappedR / r;
            if (!IsFinite(scale))
            {
                return false;
            }

            var candidate = new double2(
                qx * scale * linearHalfWidth,
                qy * scale * linearHalfHeight);
            if (!IsFinite(candidate))
            {
                return false;
            }

            mappedXY = candidate;
            return true;
        }

        /// <summary>
        /// 論理ワールド位置を、カメラのローカル空間（Right=X, Up=Y, Forward=Z）へ変換します。
        /// <c>Omni.Core.ScaleProjectionMath.TryToCameraSpace</c>と同一のロジックですが、
        /// Runtime資産への依存を作らないため独立して実装しています
        /// （ScaleView_Plan J-1節、K節）。
        /// </summary>
        /// <param name="objectLogicalPosition">対象の論理ワールド位置。</param>
        /// <param name="cameraLogicalPosition">カメラの論理ワールド位置。</param>
        /// <param name="cameraLogicalRotation">カメラの論理ワールド回転。</param>
        /// <param name="cameraSpace">カメラ相対位置（Right/Up/Forward基準）。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限で回転が正当であればtrue。</returns>
        public static bool TryToCameraSpace(
            double3 objectLogicalPosition,
            double3 cameraLogicalPosition,
            quaternion cameraLogicalRotation,
            out double3 cameraSpace)
        {
            cameraSpace = double3.zero;
            if (!IsFinite(objectLogicalPosition) ||
                !IsFinite(cameraLogicalPosition) ||
                !TryGetInverseNormalizedQuaternion(cameraLogicalRotation, out double4 inverseRotation))
            {
                return false;
            }

            double3 relative = objectLogicalPosition - cameraLogicalPosition;
            if (!IsFinite(relative))
            {
                return false;
            }

            double maximumComponent = MaxAbs(relative);
            if (maximumComponent == 0.0)
            {
                return true;
            }

            double3 scaledRelative = relative / maximumComponent;
            double3 rotatedScaled = RotateByNormalizedQuaternion(scaledRelative, inverseRotation);
            double3 candidate = rotatedScaled * maximumComponent;
            if (!IsFinite(candidate))
            {
                return false;
            }

            cameraSpace = candidate;
            return true;
        }

        /// <summary>
        /// <see cref="TryToCameraSpace"/>の逆変換です。カメラのローカル空間
        /// （Right=X, Up=Y, Forward=Z）の相対位置を、論理ワールド位置へ戻します。
        /// シーン内オブジェクトの対数ワープ表示（<c>OrthoScenePreviewRenderer</c>、Step4）が、
        /// カメラローカル空間で写像した結果をワールド座標へ戻すために使う想定です。
        /// Grid表示（<c>OrthoLogGridRenderer</c>）は常にカメラのView Plane（Right/Up方向）に
        /// 正対する2D平面のみを扱うため、この3D回転変換は使いません。
        /// </summary>
        /// <param name="cameraSpace">カメラのRight/Up/Forward基準の相対位置。</param>
        /// <param name="cameraLogicalPosition">カメラの論理ワールド位置。</param>
        /// <param name="cameraLogicalRotation">カメラの論理ワールド回転。</param>
        /// <param name="worldPosition">復元された論理ワールド位置。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限で回転が正当であればtrue。</returns>
        public static bool TryFromCameraSpace(
            double3 cameraSpace,
            double3 cameraLogicalPosition,
            quaternion cameraLogicalRotation,
            out double3 worldPosition)
        {
            worldPosition = cameraLogicalPosition;
            if (!IsFinite(cameraSpace) ||
                !IsFinite(cameraLogicalPosition) ||
                !TryGetNormalizedQuaternion(cameraLogicalRotation, out double4 normalizedRotation))
            {
                worldPosition = double3.zero;
                return false;
            }

            double maximumComponent = MaxAbs(cameraSpace);
            if (maximumComponent == 0.0)
            {
                return true;
            }

            double3 scaledRelative = cameraSpace / maximumComponent;
            double3 rotatedScaled = RotateByNormalizedQuaternion(scaledRelative, normalizedRotation);
            double3 relative = rotatedScaled * maximumComponent;
            double3 candidate = cameraLogicalPosition + relative;
            if (!IsFinite(candidate))
            {
                worldPosition = double3.zero;
                return false;
            }

            worldPosition = candidate;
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

        private static bool TryGetInverseNormalizedQuaternion(
            quaternion value,
            out double4 inverseNormalized)
        {
            inverseNormalized = double4.zero;
            float4 components = value.value;
            if (!IsFinite(components.x) ||
                !IsFinite(components.y) ||
                !IsFinite(components.z) ||
                !IsFinite(components.w))
            {
                return false;
            }

            double x = components.x;
            double y = components.y;
            double z = components.z;
            double w = components.w;
            double lengthSquared = (x * x) + (y * y) + (z * z) + (w * w);
            if (!IsFinite(lengthSquared) || lengthSquared <= 0.0)
            {
                return false;
            }

            double inverseLength = 1.0 / Math.Sqrt(lengthSquared);
            inverseNormalized = new double4(
                -x * inverseLength,
                -y * inverseLength,
                -z * inverseLength,
                w * inverseLength);
            return IsFinite(inverseNormalized);
        }

        private static bool TryGetNormalizedQuaternion(
            quaternion value,
            out double4 normalized)
        {
            normalized = double4.zero;
            float4 components = value.value;
            if (!IsFinite(components.x) ||
                !IsFinite(components.y) ||
                !IsFinite(components.z) ||
                !IsFinite(components.w))
            {
                return false;
            }

            double x = components.x;
            double y = components.y;
            double z = components.z;
            double w = components.w;
            double lengthSquared = (x * x) + (y * y) + (z * z) + (w * w);
            if (!IsFinite(lengthSquared) || lengthSquared <= 0.0)
            {
                return false;
            }

            double length = 1.0 / Math.Sqrt(lengthSquared);
            normalized = new double4(x * length, y * length, z * length, w * length);
            return IsFinite(normalized);
        }

        private static double3 RotateByNormalizedQuaternion(double3 value, double4 rotation)
        {
            double x = rotation.x;
            double y = rotation.y;
            double z = rotation.z;
            double w = rotation.w;

            double m00 = 1.0 - (2.0 * ((y * y) + (z * z)));
            double m01 = 2.0 * ((x * y) - (z * w));
            double m02 = 2.0 * ((x * z) + (y * w));
            double m10 = 2.0 * ((x * y) + (z * w));
            double m11 = 1.0 - (2.0 * ((x * x) + (z * z)));
            double m12 = 2.0 * ((y * z) - (x * w));
            double m20 = 2.0 * ((x * z) - (y * w));
            double m21 = 2.0 * ((y * z) + (x * w));
            double m22 = 1.0 - (2.0 * ((x * x) + (y * y)));

            return new double3(
                (m00 * value.x) + (m01 * value.y) + (m02 * value.z),
                (m10 * value.x) + (m11 * value.y) + (m12 * value.z),
                (m20 * value.x) + (m21 * value.y) + (m22 * value.z));
        }

        private static double MaxAbs(double3 value)
        {
            return Math.Max(
                Math.Abs(value.x),
                Math.Max(Math.Abs(value.y), Math.Abs(value.z)));
        }

        private static bool IsPositiveFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(double2 value)
        {
            return IsFinite(value.x) && IsFinite(value.y);
        }

        private static bool IsFinite(double3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(double4 value)
        {
            return
                IsFinite(value.x) &&
                IsFinite(value.y) &&
                IsFinite(value.z) &&
                IsFinite(value.w);
        }
    }
}

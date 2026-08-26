using Omni.Core;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 圧縮前のLogicalカメラ空間で定義するNear Clip平面の数学正本です。
    /// 空間値はLogical型、画角・投影行列へ渡す値はfloatとして扱います。
    /// </summary>
    public static class LogicalNearClipMath
    {
        /// <summary>保守的カリングNearのLogical上限です。</summary>
        public static readonly LogicalScalar MaximumCullingNear =
            LogicalScalarField.FromString("1000000000");

        /// <summary>安全render nearを丸め誤差分だけ内側へ倒す係数です。</summary>
        public const float SafeRenderNearGuard = 1f - 1.0e-6f;

        private const float InverseNaturalLogOfTwo = 1.4426950408889634f;

        /// <summary>
        /// カメラ相対Logical位置の前方成分をLogicalScalarで返します。
        /// </summary>
        public static bool TryGetLogicalViewDepth(
            in LogicalVector3 cameraRelativeLogical,
            in LogicalVector3 forward,
            out LogicalScalar viewDepth)
        {
            viewDepth = LogicalScalar.Zero;
            if (!LogicalVector3.TryNormalize(forward, out LogicalVector3 unitForward))
            {
                return false;
            }

            return LogicalVector3.TryDot(
                cameraRelativeLogical, unitForward, out viewDepth);
        }

        /// <summary>
        /// Logical Near平面までの符号付き距離を返します。負ならクリップ対象です。
        /// </summary>
        public static bool TryGetSignedNearDistance(
            in LogicalVector3 cameraRelativeLogical,
            in LogicalVector3 forward,
            in LogicalScalar logicalNear,
            out LogicalScalar signedDistance)
        {
            signedDistance = LogicalScalar.Zero;
            if (logicalNear <= LogicalScalar.Zero ||
                !TryGetLogicalViewDepth(
                    cameraRelativeLogical, forward, out LogicalScalar viewDepth))
            {
                return false;
            }

            return LogicalScalar.TrySubtract(
                viewDepth, logicalNear, out signedDistance);
        }

        /// <summary>透視視錐台の四隅方向と前方の最小コサインを返します。</summary>
        public static bool TryGetPerspectiveCosMinAngle(
            float verticalFovDegrees,
            float aspect,
            out float cosMinAngle)
        {
            cosMinAngle = 0f;
            if (!IsPositiveFinite(aspect) ||
                !IsFinite(verticalFovDegrees) ||
                verticalFovDegrees <= 0f ||
                verticalFovDegrees >= 180f)
            {
                return false;
            }

            float tangentVertical = Mathf.Tan(
                verticalFovDegrees * 0.5f * Mathf.Deg2Rad);
            float tangentHorizontal = tangentVertical * aspect;
            if (!IsPositiveFinite(tangentVertical) ||
                !IsPositiveFinite(tangentHorizontal))
            {
                return false;
            }

            float candidate = 1f / Mathf.Sqrt(
                1f +
                (tangentVertical * tangentVertical) +
                (tangentHorizontal * tangentHorizontal));
            if (!IsPositiveFinite(candidate) || candidate > 1f)
            {
                return false;
            }

            cosMinAngle = candidate;
            return true;
        }

        /// <summary>平行投影のNear矩形四隅方向と前方の最小コサインを返します。</summary>
        public static bool TryGetOrthographicCosMinAngle(
            in LogicalScalar logicalNear,
            float orthographicSize,
            float aspect,
            out float cosMinAngle)
        {
            cosMinAngle = 0f;
            if (logicalNear <= LogicalScalar.Zero ||
                !IsPositiveFinite(orthographicSize) ||
                !IsPositiveFinite(aspect) ||
                !RadialSettings.TryGetLog2(logicalNear, out float nearLog2))
            {
                return false;
            }

            float halfWidth = orthographicSize * aspect;
            if (!IsPositiveFinite(halfWidth))
            {
                return false;
            }

            float heightLog2 = Log2(orthographicSize);
            float widthLog2 = Log2(halfWidth);
            float commonLog2 = Mathf.Max(nearLog2, Mathf.Max(widthLog2, heightLog2));
            float near = Mathf.Pow(2f, nearLog2 - commonLog2);
            float width = Mathf.Pow(2f, widthLog2 - commonLog2);
            float height = Mathf.Pow(2f, heightLog2 - commonLog2);
            float candidate = near / Mathf.Sqrt(
                (near * near) + (width * width) + (height * height));
            if (!IsPositiveFinite(candidate) || candidate > 1f)
            {
                return false;
            }

            cosMinAngle = candidate;
            return true;
        }

        /// <summary>
        /// ハードウェアNear平面とLogical Near平面が一致する線形領域かを返します。
        /// </summary>
        public static bool IsLinearNearPlaneRegime(
            in RadialSettings settings,
            in LogicalScalar logicalNear,
            float cosMinAngle)
        {
            if (settings.Mode != RadialMode.ThresholdLinearLog ||
                logicalNear <= LogicalScalar.Zero ||
                !IsPositiveFinite(cosMinAngle) ||
                cosMinAngle > 1f ||
                !RadialSettings.TryGetLog2(logicalNear, out float nearLog2))
            {
                return false;
            }

            float scaledCornerLog2 =
                nearLog2 +
                settings.Log2ViewScale -
                Log2(cosMinAngle);
            return IsFinite(scaledCornerLog2) &&
                scaledCornerLog2 <= Log2(settings.LinearRadius);
        }

        /// <summary>
        /// Logical Near平面より奥を過剰クリップしない描画空間Nearを返します。
        /// </summary>
        public static bool TryGetSafeRenderNear(
            in RadialSettings settings,
            in LogicalScalar logicalNear,
            float cosMinAngle,
            out float safeRenderNear)
        {
            safeRenderNear = 0f;
            if (logicalNear <= LogicalScalar.Zero ||
                !IsPositiveFinite(cosMinAngle) ||
                cosMinAngle > 1f ||
                !RadialSettings.TryGetLog2(logicalNear, out float nearLog2))
            {
                return false;
            }

            float cornerLog2 = nearLog2 - Log2(cosMinAngle);
            if (!settings.TryMapLog2Distance(cornerLog2, out float mappedCorner) ||
                !IsPositiveFinite(mappedCorner))
            {
                return false;
            }

            float candidate =
                mappedCorner * cosMinAngle * SafeRenderNearGuard;
            if (!IsPositiveFinite(candidate))
            {
                return false;
            }

            safeRenderNear = candidate;
            return true;
        }

        /// <summary>安全render nearによる画面中央の過小クリップ率を返します。</summary>
        public static bool TryGetCenterUnderClipRatio(
            in RadialSettings settings,
            in LogicalScalar logicalNear,
            float cosMinAngle,
            out float ratio)
        {
            ratio = 0f;
            if (IsLinearNearPlaneRegime(
                    settings, logicalNear, cosMinAngle))
            {
                return true;
            }

            if (!TryGetSafeRenderNear(
                    settings, logicalNear, cosMinAngle, out float safeRenderNear) ||
                !settings.TryUnmapDistance(
                    safeRenderNear, out LogicalScalar centerLogicalNear))
            {
                return false;
            }

            if (centerLogicalNear.IsZero)
            {
                ratio = 1f;
                return true;
            }

            if (!RadialSettings.TryGetLog2(
                    centerLogicalNear, out float centerLog2) ||
                !RadialSettings.TryGetLog2(logicalNear, out float nearLog2))
            {
                return false;
            }

            float candidate = 1f - Mathf.Pow(2f, centerLog2 - nearLog2);
            if (!IsFinite(candidate))
            {
                return false;
            }

            ratio = Mathf.Clamp01(candidate);
            return true;
        }

        /// <summary>
        /// Logicalカリングへ渡すNearを下方向にだけ制限します。
        /// 不正な非正値は0（fail-open）へ倒します。
        /// </summary>
        public static LogicalScalar ConservativeCullingNear(
            in LogicalScalar logicalNear)
        {
            if (logicalNear <= LogicalScalar.Zero)
            {
                return LogicalScalar.Zero;
            }

            return logicalNear <= MaximumCullingNear
                ? logicalNear
                : MaximumCullingNear;
        }

        private static float Log2(float value)
        {
            return Mathf.Log(value) * InverseNaturalLogOfTwo;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsPositiveFinite(float value)
        {
            return value > 0f && IsFinite(value);
        }
    }
}

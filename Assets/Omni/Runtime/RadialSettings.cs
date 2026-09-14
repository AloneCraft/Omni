using System;
using Omni;
using Omni.Core;
using Omni.Diagnostics;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Radial（対数）ワープのパラメータ一式です。
    /// <see cref="RadialCamera"/> の該当フィールドから取り込み、GPU頂点ワープ
    /// （<c>ScaleSpace/RadialGlobal</c> シェーダーの <c>RadialWarp()</c>）と
    /// CPU側のTransform書き換えが同一のカーブを共有するための単一の正本です。
    /// RuntimeのCPU写像は、この型のLogical演算を正本とします。
    /// </summary>
    [Serializable]
    public struct RadialSettings : IEquatable<RadialSettings>
    {
        /// <summary>SceneView Radial編集で既定とするモードです。近傍が1:1になるThresholdLinearLogを使います。</summary>
        public const RadialMode DefaultMode = RadialMode.ThresholdLinearLog;

        /// <summary>放射スケールS（オクターブあたりのUnity単位）の既定値です。</summary>
        public const float DefaultRadialScale = 10f;

        /// <summary>線形半径R（この距離までは一切歪まない）の既定値です。</summary>
        public const float DefaultLinearRadius = 10f;

        /// <summary>
        /// 線形域と対数域が継ぎ目なく繋がる放射スケールSを返します（ThresholdLinearLog用）。
        /// <para>
        /// ThresholdLinearLogの写像は <c>d&lt;=R: d</c>、<c>d&gt;R: R + S*log2(d/R)</c> です。
        /// 対数側の傾きは <c>S/(d*ln2)</c> で、境界 <c>d=R</c> では <c>S/(R*ln2)</c> となります。
        /// これが線形側の傾き1と一致する条件が <c>S = R*ln2</c> で、満たすと境界に折れ目が出ません。
        /// </para>
        /// <para>
        /// 例: R=10 に対して S=1 だと傾きが0.14となり、10mを超えた瞬間に約7倍の圧縮がかかって
        /// 風景が急激に潰れます。S=R*ln2≒6.93 なら滑らかに移行します。
        /// </para>
        /// </summary>
        /// <param name="linearRadius">線形半径R。</param>
        /// <returns>継ぎ目のない放射スケールS。</returns>
        public static float SeamlessRadialScale(float linearRadius)
        {
            return linearRadius * NaturalLogOfTwo;
        }

        /// <summary>
        /// View Scale（M。カーブへ渡す前の論理距離に掛かる倍率）の既定値です。
        /// M=1は追加の入力倍率が等倍という意味で、SmoothLinearLog自体を恒等変換にはしません。
        /// </summary>
        public const float DefaultLog2ViewScale = 0f;

        /// <summary>論理 Far Clip の既定値です。<see cref="RadialCamera.DefaultFarClip"/>と揃えます。</summary>
        public static readonly Omni.Logical.Scalar DefaultFarClip = RadialCamera.DefaultFarClip;

        [SerializeField] private RadialMode m_Mode;
        [SerializeField] private float m_RadialScale;
        [SerializeField] private float m_LinearRadius;
        [SerializeField] private float m_Log2ViewScale;
        [SerializeField] private Omni.Logical.ScalarField m_FarClip;

        /// <summary>
        /// 各パラメータを指定して設定を生成します。無効な値は既定値へ丸められます。
        /// </summary>
        /// <param name="mode">ワープカーブの種類。</param>
        /// <param name="radialScale">正で有限な放射スケールS（描画単位）。</param>
        /// <param name="linearRadius">正で有限な線形半径R（描画単位。ThresholdLinearLogのみ使用）。</param>
        /// <param name="log2ViewScale">有限なlog2(M)。Mそのものは渡しません。</param>
        public RadialSettings(
            RadialMode mode,
            float radialScale,
            float linearRadius,
            float log2ViewScale = DefaultLog2ViewScale)
            : this(mode, radialScale, linearRadius, log2ViewScale, DefaultFarClip)
        {
        }

        /// <summary>論理Far Clipを含む全パラメータを指定して設定を生成します。</summary>
        public RadialSettings(
            RadialMode mode,
            float radialScale,
            float linearRadius,
            float log2ViewScale,
            in Omni.Logical.Scalar logicalFarClip)
        {
            m_Mode = IsDefinedMode(mode) ? mode : DefaultMode;
            m_RadialScale = IsPositiveFinite(radialScale) ? radialScale : DefaultRadialScale;
            m_LinearRadius = IsPositiveFinite(linearRadius) ? linearRadius : DefaultLinearRadius;
            m_Log2ViewScale = IsFinite(log2ViewScale) ? log2ViewScale : DefaultLog2ViewScale;
            m_FarClip = IsPositive(logicalFarClip) ? logicalFarClip : DefaultFarClip;
        }

        /// <summary>SceneView Radial編集の既定設定です。</summary>
        public static RadialSettings Default => new(
            DefaultMode,
            DefaultRadialScale,
            DefaultLinearRadius);

        /// <summary>ワープカーブの種類です。</summary>
        public RadialMode Mode => IsDefinedMode(m_Mode) ? m_Mode : DefaultMode;

        /// <summary>放射スケールSです。常に正で有限な値を返します。</summary>
        public float RadialScale => IsPositiveFinite(m_RadialScale) ? m_RadialScale : DefaultRadialScale;

        /// <summary>線形半径Rです。常に正で有限な値を返します。</summary>
        public float LinearRadius => IsPositiveFinite(m_LinearRadius) ? m_LinearRadius : DefaultLinearRadius;

        /// <summary>
        /// log2(View Scale)です。Mはカーブへ渡す前の距離に適用します（M-inside）。
        /// 実数倍率MをCPU上で実体化しません。
        /// </summary>
        public float Log2ViewScale => IsFinite(m_Log2ViewScale) ? m_Log2ViewScale : DefaultLog2ViewScale;

        /// <summary>
        /// 論理 Far Clip 距離です。常に正で有限な値を返します。
        /// <para>
        /// 対数ワープは論理 R〜∞ を有限の描画距離へ畳むため、上限を置かないと「どこまで見えるか」が
        /// Unity 側の <see cref="Camera.farClipPlane"/> とカリング側のハードコード値という、
        /// 誰も指定していない値で決まってしまいます。これはその上限を明示するための値で、
        /// CPUカリング錐台の far と、GPU実クリップ far の要求値の両方に効きます。
        /// </para>
        /// <para>
        /// 既存のシリアライズ済みアセット（Bakeデータや ProjectSettings）にはこのキーが無いため、
        /// 0以下（＝未設定）は既定値へ丸めます。
        /// </para>
        /// </summary>
        public Omni.Logical.Scalar FarClip
        {
            get
            {
                Omni.Logical.Scalar value = m_FarClip;
                return IsPositive(value) ? value : DefaultFarClip;
            }
        }

        /// <summary>
        /// このモードで「歪みが一切発生しない」半径を返します。
        /// ThresholdLinearLogでは<see cref="LinearRadius"/>、それ以外は0（常に歪む）です。
        /// </summary>
        public float IdentityRadius => Mode == RadialMode.ThresholdLinearLog ? LinearRadius : 0f;

        /// <summary>
        /// ワープ中心からの相対位置を、描画空間の相対位置へ写像します。
        /// 方向は保存され、距離のみが再写像されます（シェーダーの<c>RadialWarp()</c>と同一）。
        /// </summary>
        /// <param name="relativePosition">ワープ中心からの相対位置。</param>
        /// <param name="mappedPosition">写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        public bool TryMap(in Omni.Logical.Vector3 relativePosition, out float3 mappedPosition)
        {
            mappedPosition = float3.zero;
            if (relativePosition == Omni.Logical.Vector3.Zero)
            {
                return true;
            }

            if (!TryGetDirectionAndLog2Length(
                    relativePosition, out float3 direction, out float log2Distance) ||
                !TryMapLog2Distance(log2Distance, out float mappedDistance))
            {
                return false;
            }

            float3 candidate = direction * mappedDistance;
            if (!IsFinite(candidate))
            {
                return false;
            }

            mappedPosition = candidate;
            return true;
        }

        /// <summary>
        /// 仮数と2進指数で表したLogical相対位置を、GPUの
        /// RadialSampleRelativeExponentと同じ順序で描画位置へ写像します。
        /// </summary>
        /// <remarks>
        /// Meshのローカル頂点をLogical.Vector3へ再量子化せず、選択輪郭・Pickingと
        /// GPU本体の表面位置を一致させる内部描画境界です。
        /// </remarks>
        internal bool TryMapRelativeExponent(
            in float3 relativeMantissa,
            float relativeExponent,
            out float3 mappedPosition)
        {
            mappedPosition = float3.zero;
            if (!IsFinite(relativeMantissa) ||
                !float.IsFinite(relativeExponent))
            {
                return false;
            }

            float mantissaDistance = math.length(relativeMantissa);
            if (!IsFinite(mantissaDistance))
            {
                return false;
            }

            if (!(mantissaDistance > 0.0f))
            {
                return true;
            }

            float log2Distance =
                Log2(mantissaDistance) + relativeExponent;
            if (!IsFinite(log2Distance) ||
                !TryMapLog2Distance(log2Distance, out float mappedDistance))
            {
                return false;
            }

            float3 candidate =
                relativeMantissa * (mappedDistance / mantissaDistance);
            if (!IsFinite(candidate))
            {
                return false;
            }

            mappedPosition = candidate;
            return true;
        }

        /// <summary>
        /// 描画空間の相対位置を、ワープ中心からの論理的な相対位置へ逆写像します。
        /// <see cref="TryMap"/> の逆変換です。
        /// </summary>
        /// <param name="mappedPosition">描画空間でのワープ中心からの相対位置。</param>
        /// <param name="relativePosition">逆写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        public bool TryUnmap(in float3 mappedPosition, out Omni.Logical.Vector3 relativePosition)
        {
            relativePosition = Omni.Logical.Vector3.Zero;
            if (!IsFinite(mappedPosition))
            {
                return false;
            }

            float mappedDistance = math.length(mappedPosition);
            if (!IsFinite(mappedDistance))
            {
                return false;
            }

            if (mappedDistance <= 0f)
            {
                return true;
            }

            if (!TryUnmapDistance(mappedDistance, out Omni.Logical.Scalar distance) || distance.IsZero)
            {
                return false;
            }

            float3 direction = mappedPosition / mappedDistance;
            return Omni.Logical.Vector3.TryFromFloat3(direction, out Omni.Logical.Vector3 logicalDirection) &&
                Omni.Logical.Vector3.TryScale(logicalDirection, distance, out relativePosition);
        }

        /// <summary>
        /// 距離のみをスカラーとして写像します。<see cref="TryMap"/> と同じカーブを、
        /// +X方向の1点を通して評価するため、ベクトル版と必ず一致します。
        /// </summary>
        /// <param name="distance">ワープ中心からの非負で有限な距離。</param>
        /// <param name="mappedDistance">写像後の距離（符号付き）。失敗時は0。</param>
        /// <returns>写像に成功した場合はtrue。</returns>
        public bool TryMapDistance(in Omni.Logical.Scalar distance, out float mappedDistance)
        {
            mappedDistance = 0f;
            if (distance.IsNegative)
            {
                return false;
            }

            if (distance.IsZero)
            {
                return true;
            }

            return TryGetLog2(distance, out float log2Distance) &&
                TryMapLog2Distance(log2Distance, out mappedDistance);
        }

        /// <summary>
        /// 描画距離を論理距離へスカラーで逆写像します。<see cref="TryUnmap"/>と同じカーブを
        /// +X方向の1点を通して評価します。<see cref="Omni.RadialGlobalRenderSystem"/>の
        /// カリング錐台near/far逆写像と、Inspectorの「Logical Near Clip」表示が共有します。
        /// </summary>
        /// <param name="mappedDistance">非負で有限な描画距離。</param>
        /// <param name="distance">逆写像後の論理距離。失敗時は入力値のまま。</param>
        /// <returns>逆写像に成功した場合はtrue。</returns>
        public bool TryUnmapDistance(float mappedDistance, out Omni.Logical.Scalar distance)
        {
            distance = Omni.Logical.Scalar.Zero;
            if (!IsFinite(mappedDistance) || mappedDistance < 0f)
            {
                return false;
            }

            if (mappedDistance <= 0f)
            {
                return true;
            }

            return TryGetUnmappedLog2Distance(mappedDistance, out float logicalLog2Distance) &&
                TryCreatePositiveFromLog2(logicalLog2Distance, out distance);
        }

        /// <summary>
        /// 相対位置を写像し、同時に等方スケール倍率のlog2も返します。
        /// <para>
        /// <see cref="TryMap"/> と <see cref="TryGetLog2Scale"/> を別々に呼ぶと写像を
        /// 2回行うことになるため、描画のホットパス（オブジェクトごとに毎フレーム）は
        /// こちらを使います。log2倍率はLogical距離から直接求めます。
        /// </para>
        /// </summary>
        /// <param name="relativePosition">ワープ中心からの相対位置。</param>
        /// <param name="mappedPosition">写像後の相対位置。失敗時はゼロ。</param>
        /// <param name="log2Scale">等方スケール倍率のlog2。失敗時は0。</param>
        /// <returns>写像と倍率の算出に成功した場合はtrue。</returns>
        public bool TryProject(
            in Omni.Logical.Vector3 relativePosition,
            out float3 mappedPosition,
            out float log2Scale)
        {
            mappedPosition = float3.zero;
            log2Scale = OriginLog2Scale;
            if (relativePosition == Omni.Logical.Vector3.Zero)
            {
                return IsFinite(log2Scale);
            }

            if (!TryGetDirectionAndLog2Length(
                    relativePosition, out float3 direction, out float log2Distance) ||
                !TryMapLog2Distance(log2Distance, out float mappedDistance) ||
                !(mappedDistance > 0f))
            {
                return false;
            }

            mappedPosition = direction * mappedDistance;
            log2Scale = Log2(mappedDistance) - log2Distance;
            if (!IsFinite(mappedPosition) || !IsFinite(log2Scale))
            {
                mappedPosition = float3.zero;
                log2Scale = OriginLog2Scale;
                return false;
            }

            return true;
        }

        /// <summary>
        /// ワープによる等方スケール倍率（描画距離 / 論理距離）を求めます。
        /// distanceが0の場合は、そのカーブの原点極限を返します。
        /// </summary>
        /// <param name="distance">ワープ中心からの非負で有限な距離。</param>
        /// <param name="log2Scale">有限なスケール倍率のlog2。失敗時は0。</param>
        /// <returns>算出に成功した場合はtrue。</returns>
        public bool TryGetLog2Scale(in Omni.Logical.Scalar distance, out float log2Scale)
        {
            log2Scale = OriginLog2Scale;
            if (distance.IsNegative)
            {
                return false;
            }

            if (distance.IsZero)
            {
                return IsFinite(log2Scale);
            }

            if (!TryGetLog2(distance, out float log2Distance) ||
                !TryMapLog2Distance(log2Distance, out float mappedDistance) ||
                !(mappedDistance > 0f))
            {
                return false;
            }

            log2Scale = Log2(mappedDistance) - log2Distance;
            return IsFinite(log2Scale);
        }

        /// <summary>
        /// <see cref="RadialCamera"/> へこの設定を転写し、GPUワープをCPUワープに揃えます。
        /// </summary>
        /// <param name="driver">転写先のドライバ。nullの場合は何もしません。</param>
        /// <returns>転写した場合はtrue。</returns>
        public bool ApplyTo(RadialCamera driver)
        {
            if (driver == null)
            {
                return false;
            }

            float renderNear = driver.TryGetComponent(out Camera camera) && camera.nearClipPlane > 0f
                ? camera.nearClipPlane
                : 0.3f;
            if (!Omni.Logical.Scalar.TryFromFloat(renderNear, out Omni.Logical.Scalar nearValue) ||
                !TryScaleByLog2(nearValue, -Log2ViewScale, out Omni.Logical.Scalar logicalNear) ||
                !IsPositive(logicalNear))
            {
                return false;
            }

            driver.mode = Mode;
            driver.autoRadialScale = false;
            driver.octaveStep = RadialScale;
            driver.linearRadius = LinearRadius;
            driver.nearClip = logicalNear;
            driver.farClip = FarClip;
            return true;
        }

        /// <summary>
        /// <see cref="RadialCamera"/> の現在値から設定を取り込みます。
        /// </summary>
        /// <param name="driver">取り込み元のドライバ。nullの場合は既定値を返します。</param>
        /// <returns>取り込んだ設定。</returns>
        public static RadialSettings FromDriver(RadialCamera driver)
        {
            if (driver == null)
            {
                return Default;
            }

            // 自動導出が有効なら描画と同じ実効値を取り込み、CPU側の写像とカーブを一致させます。
            return new RadialSettings(
                driver.mode,
                driver.EffectiveRadialScale,
                driver.linearRadius,
                driver.EffectiveLog2ViewScale,
                driver.EffectiveFarClip);
        }

        /// <summary>正のLogical値のlog2をraw指数から求めます。</summary>
        internal static bool TryGetLog2(in Omni.Logical.Scalar value, out float log2Value)
        {
            log2Value = 0f;
            if (!IsPositive(value))
            {
                return false;
            }

            int highestBit;
            using (OmniPerformanceMarkers.GetLog2HighestBit.Auto())
            {
                highestBit = Omni.Logical.BitUtility.HighestSetBitPosition(value.Raw);
            }
            int exponent = highestBit - Omni.Logical.Scalar.FractionalBits;
            Omni.Logical.Scalar normalized;
            using (OmniPerformanceMarkers.GetLog2Scale.Auto())
            {
                if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(value, -exponent, out normalized))
                {
                    return false;
                }
            }

            float normalizedFloat;
            using (OmniPerformanceMarkers.GetLog2Convert.Auto())
            {
                if (!normalized.TryToFloat(out normalizedFloat) ||
                    !IsPositiveFinite(normalizedFloat))
                {
                    return false;
                }
            }

            float candidate;
            using (OmniPerformanceMarkers.GetLog2Finish.Auto())
            {
                candidate = exponent + Log2(normalizedFloat);
                if (!IsFinite(candidate))
                {
                    return false;
                }
            }

            log2Value = candidate;
            return true;
        }

        /// <summary>
        /// Logical値へ2の実数冪を掛けます。整数部はraw shift、端数部だけfloat設定値を使います。
        /// </summary>
        internal static bool TryScaleByLog2(
            in Omni.Logical.Scalar value,
            float log2Scale,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            if (!IsFinite(log2Scale))
            {
                return false;
            }

            float integerPartFloat = Mathf.Floor(log2Scale);
            if (integerPartFloat < int.MinValue || integerPartFloat > int.MaxValue)
            {
                return false;
            }

            int integerPart = (int)integerPartFloat;
            float fractionalPart = log2Scale - integerPartFloat;
            float factorFloat = Mathf.Pow(2f, fractionalPart);
            if (!Omni.Logical.Scalar.TryFromFloat(factorFloat, out Omni.Logical.Scalar factor))
            {
                return false;
            }

            if (integerPart < 0)
            {
                return Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                        value, integerPart, out Omni.Logical.Scalar scaled) &&
                    Omni.Logical.Scalar.TryMultiply(scaled, factor, out result);
            }

            return Omni.Logical.Scalar.TryMultiply(value, factor, out Omni.Logical.Scalar multiplied) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(multiplied, integerPart, out result);
        }

        /// <summary>log2距離をM-insideカーブへ通します。Near計算も同じ正本を使います。</summary>
        internal bool TryMapLog2Distance(float logicalLog2Distance, out float mappedDistance)
        {
            mappedDistance = 0f;
            if (!IsFinite(logicalLog2Distance))
            {
                return false;
            }

            float scaledLog2Distance = logicalLog2Distance + Log2ViewScale;
            if (!IsFinite(scaledLog2Distance))
            {
                return false;
            }

            float candidate;
            if (Mode == RadialMode.ThresholdLinearLog)
            {
                float log2Radius = Log2(LinearRadius);
                candidate = scaledLog2Distance <= log2Radius
                    ? Mathf.Pow(2f, scaledLog2Distance)
                    : LinearRadius + (RadialScale * (scaledLog2Distance - log2Radius));
            }
            else
            {
                float log2Scale = Log2(RadialScale);
                candidate = RadialScale *
                    Log2OnePlusPowerOfTwo(scaledLog2Distance - log2Scale);
            }

            if (!IsFinite(candidate) || candidate < 0f)
            {
                return false;
            }

            mappedDistance = candidate;
            return true;
        }

        /// <inheritdoc />
        public bool Equals(RadialSettings other)
        {
            return Mode == other.Mode &&
                RadialScale.Equals(other.RadialScale) &&
                LinearRadius.Equals(other.LinearRadius) &&
                Log2ViewScale.Equals(other.Log2ViewScale) &&
                FarClip.Equals(other.FarClip);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is RadialSettings other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(Mode, RadialScale, LinearRadius, Log2ViewScale, FarClip);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{Mode} S={RadialScale:G6} R={LinearRadius:G6} log2(M)={Log2ViewScale:G6}";
        }

        private const float NaturalLogOfTwo = 0.6931471805599453f;
        private const float InverseNaturalLogOfTwo = 1.4426950408889634f;
        private const float SmoothOriginLog2Scale = 0.5287663729448977f;

        private float OriginLog2Scale =>
            Log2ViewScale +
            (Mode == RadialMode.SmoothLinearLog ? SmoothOriginLog2Scale : 0f);

        private bool TryGetUnmappedLog2Distance(
            float mappedDistance,
            out float logicalLog2Distance)
        {
            logicalLog2Distance = 0f;
            float scaledLog2Distance;
            if (Mode == RadialMode.ThresholdLinearLog)
            {
                scaledLog2Distance = mappedDistance <= LinearRadius
                    ? Log2(mappedDistance)
                    : Log2(LinearRadius) +
                      ((mappedDistance - LinearRadius) / RadialScale);
            }
            else
            {
                float y = mappedDistance / RadialScale;
                if (!TryLog2PowerOfTwoMinusOne(y, out float log2CurveInput))
                {
                    return false;
                }

                scaledLog2Distance = Log2(RadialScale) + log2CurveInput;
            }

            float candidate = scaledLog2Distance - Log2ViewScale;
            if (!IsFinite(candidate))
            {
                return false;
            }

            logicalLog2Distance = candidate;
            return true;
        }

        private static bool TryCreatePositiveFromLog2(
            float log2Value,
            out Omni.Logical.Scalar value)
        {
            value = Omni.Logical.Scalar.Zero;
            if (!IsFinite(log2Value))
            {
                return false;
            }

            float exponentFloat = Mathf.Floor(log2Value);
            if (exponentFloat < int.MinValue || exponentFloat > int.MaxValue)
            {
                return false;
            }

            int exponent = (int)exponentFloat;
            float mantissaFloat = Mathf.Pow(2f, log2Value - exponentFloat);
            return Omni.Logical.Scalar.TryFromFloat(
                    mantissaFloat, out Omni.Logical.Scalar mantissa) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(mantissa, exponent, out value);
        }

        private static bool TryGetDirectionAndLog2Length(
            in Omni.Logical.Vector3 value,
            out float3 direction,
            out float log2Length)
        {
            direction = float3.zero;
            log2Length = 0f;
            if (!TryGetComponentExponent(value.X, out int xExponent) ||
                !TryGetComponentExponent(value.Y, out int yExponent) ||
                !TryGetComponentExponent(value.Z, out int zExponent))
            {
                return false;
            }

            int commonExponent = math.max(xExponent, math.max(yExponent, zExponent));
            if (commonExponent == int.MinValue)
            {
                return true;
            }

            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value.X, -commonExponent, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value.Y, -commonExponent, out Omni.Logical.Scalar y) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value.Z, -commonExponent, out Omni.Logical.Scalar z) ||
                !x.TryToFloat(out float xf) ||
                !y.TryToFloat(out float yf) ||
                !z.TryToFloat(out float zf))
            {
                return false;
            }

            float3 normalizedRange = new(xf, yf, zf);
            float length = math.length(normalizedRange);
            if (!IsPositiveFinite(length))
            {
                return false;
            }

            direction = normalizedRange / length;
            log2Length = commonExponent + Log2(length);
            return IsFinite(direction) && IsFinite(log2Length);
        }

        private static bool TryGetComponentExponent(
            in Omni.Logical.Scalar value,
            out int exponent)
        {
            exponent = int.MinValue;
            if (value.IsZero)
            {
                return true;
            }

            Omni.Logical.Scalar magnitude = value;
            int compensation = 0;
            if (value.Raw.Equals(Omni.Logical.IntRaw.MinValue))
            {
                if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(value, -1, out magnitude))
                {
                    return false;
                }

                compensation = 1;
            }

            if (magnitude.IsNegative &&
                !Omni.Logical.Scalar.TryNegate(magnitude, out magnitude))
            {
                return false;
            }

            exponent = Omni.Logical.BitUtility.HighestSetBitPosition(magnitude.Raw) -
                Omni.Logical.Scalar.FractionalBits + compensation;
            return true;
        }

        private static float Log2OnePlusPowerOfTwo(float exponent)
        {
            float dominant = Mathf.Max(0f, exponent);
            float smallPower = Mathf.Pow(2f, -Mathf.Abs(exponent));
            float correction = LogOnePlus(smallPower) * InverseNaturalLogOfTwo;
            return dominant + correction;
        }

        /// <summary>
        /// 小さい正の値を足す対数を、float丸めで消さずに求めます。
        /// SmoothLinearLog のM-inside写像では、<c>2^x</c> がfloatの1ulp未満になる距離も
        /// Logicalとして有効です。先に <c>1f + x</c> を作ると、その差分が失われて
        /// 逆写像が元のLogical距離へ戻らなくなるため、十分小さい範囲は級数で評価します。
        /// </summary>
        private static float LogOnePlus(float value)
        {
            if (value < 0f || !IsFinite(value))
            {
                return float.NaN;
            }

            if (value >= 0.01f)
            {
                return Mathf.Log(1f + value);
            }

            // log(1+x) = x - x^2/2 + x^3/3 - ... 。x < 0.01では第7項までで
            // floatの丸め誤差より十分小さく、1+xを実体化する必要もありません。
            float square = value * value;
            float cube = square * value;
            float fourth = cube * value;
            float fifth = fourth * value;
            float sixth = fifth * value;
            float seventh = sixth * value;
            return value - (0.5f * square) + ((1f / 3f) * cube) -
                (0.25f * fourth) + (0.2f * fifth) -
                ((1f / 6f) * sixth) + ((1f / 7f) * seventh);
        }

        private static bool TryLog2PowerOfTwoMinusOne(
            float exponent,
            out float result)
        {
            result = 0f;
            if (!IsPositiveFinite(exponent))
            {
                return false;
            }

            if (exponent > 24f)
            {
                result = exponent +
                    Log2(1f - Mathf.Pow(2f, -exponent));
                return IsFinite(result);
            }

            float naturalExponent = exponent * NaturalLogOfTwo;
            float exponentialMinusOne = naturalExponent < 0.001f
                ? naturalExponent *
                  (1f + (0.5f * naturalExponent) +
                   ((naturalExponent * naturalExponent) / 6f))
                : Mathf.Pow(2f, exponent) - 1f;
            if (!IsPositiveFinite(exponentialMinusOne))
            {
                return false;
            }

            result = Log2(exponentialMinusOne);
            return IsFinite(result);
        }

        private static float Log2(float value)
        {
            return Mathf.Log(value) * InverseNaturalLogOfTwo;
        }

        private static bool IsPositive(in Omni.Logical.Scalar value)
        {
            // ゼロとの大小比較は不要です。IL2CPP Development Playerでは
            // LogicalScalar.CompareTo経路がGC.Alloc sampleを発生させるため、固定小数の
            // 正本である符号bitとzero判定から直接決め、毎Camera描画を割り当てなしにします。
            return !value.IsNegative && !value.IsZero;
        }

        private static bool IsDefinedMode(RadialMode mode)
        {
            // Enum.IsDefined(Type, object) はRadialModeをboxします。RadialSettingsは
            // Cameraごとの投影・View publishから複数回参照されるため、公開されている
            // 有効値を明示比較し、定常描画のManaged GCを発生させません。
            return mode == RadialMode.SmoothLinearLog ||
                mode == RadialMode.ThresholdLinearLog;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsPositiveFinite(float value)
        {
            return value > 0f && IsFinite(value);
        }

        private static bool IsFinite(in float3 value)
        {
            return math.all(math.isfinite(value));
        }
    }
}

using System;
using ScaleSpace;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Radial（対数）ワープのパラメータ一式です。
    /// <see cref="RadialCamera"/> の4フィールドと1対1に対応し、GPU頂点ワープ
    /// （<c>ScaleSpace/RadialGlobal</c> シェーダーの <c>RadialWarp()</c>）と
    /// CPU側のTransform書き換えが同一のカーブを共有するための単一の正本です。
    /// CPU側の写像は <see cref="ScaleProjectionMath"/> の既存実装へ委譲します。
    /// </summary>
    [Serializable]
    public struct RadialSettings : IEquatable<RadialSettings>
    {
        /// <summary>SceneView Radial編集で既定とするモードです。近傍が1:1になるThresholdLinearLogを使います。</summary>
        public const RadialMode DefaultMode = RadialMode.ThresholdLinearLog;

        /// <summary>放射スケールS（オクターブあたりのUnity単位）の既定値です。</summary>
        public const double DefaultRadialScale = 10.0;

        /// <summary>線形半径R（この距離までは一切歪まない）の既定値です。</summary>
        public const double DefaultLinearRadius = 10.0;

        /// <summary>PureLogで使う最小距離の既定値です。</summary>
        public const double DefaultNearClip = 0.01;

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
        public static double SeamlessRadialScale(double linearRadius)
        {
            return linearRadius * 0.69314718055994531; // ln2
        }

        /// <summary>View Scale（M。最終的な描画距離に直接掛かる倍率）の既定値です。1で等倍（無変換）。</summary>
        public const double DefaultViewScale = 1.0;

        [SerializeField] private RadialMode m_Mode;
        [SerializeField] private double m_RadialScale;
        [SerializeField] private double m_LinearRadius;
        [SerializeField] private double m_NearClip;
        [SerializeField] private double m_ViewScale;

        /// <summary>
        /// 各パラメータを指定して設定を生成します。無効な値は既定値へ丸められます。
        /// </summary>
        /// <param name="mode">ワープカーブの種類。</param>
        /// <param name="radialScale">正で有限な放射スケールS（描画単位）。</param>
        /// <param name="linearRadius">正で有限な線形半径R（描画単位。ThresholdLinearLogのみ使用）。</param>
        /// <param name="nearClip">正で有限な最小距離（描画単位。PureLogのみ使用）。</param>
        /// <param name="viewScale">正で有限な、最終的な描画距離に直接掛かる倍率（M）。既定は1。</param>
        public RadialSettings(
            RadialMode mode,
            double radialScale,
            double linearRadius,
            double nearClip,
            double viewScale = DefaultViewScale)
        {
            m_Mode = Enum.IsDefined(typeof(RadialMode), mode) ? mode : DefaultMode;
            m_RadialScale = IsPositiveFinite(radialScale) ? radialScale : DefaultRadialScale;
            m_LinearRadius = IsPositiveFinite(linearRadius) ? linearRadius : DefaultLinearRadius;
            m_NearClip = IsPositiveFinite(nearClip) ? nearClip : DefaultNearClip;
            m_ViewScale = IsPositiveFinite(viewScale) ? viewScale : DefaultViewScale;
        }

        /// <summary>SceneView Radial編集の既定設定です。</summary>
        public static RadialSettings Default => new(
            DefaultMode,
            DefaultRadialScale,
            DefaultLinearRadius,
            DefaultNearClip);

        /// <summary>ワープカーブの種類です。</summary>
        public RadialMode Mode => Enum.IsDefined(typeof(RadialMode), m_Mode) ? m_Mode : DefaultMode;

        /// <summary>放射スケールSです。常に正で有限な値を返します。</summary>
        public double RadialScale => IsPositiveFinite(m_RadialScale) ? m_RadialScale : DefaultRadialScale;

        /// <summary>線形半径Rです。常に正で有限な値を返します。</summary>
        public double LinearRadius => IsPositiveFinite(m_LinearRadius) ? m_LinearRadius : DefaultLinearRadius;

        /// <summary>PureLogの最小距離です。常に正で有限な値を返します。</summary>
        public double NearClip => IsPositiveFinite(m_NearClip) ? m_NearClip : DefaultNearClip;

        /// <summary>
        /// View Scale（M）です。常に正で有限な値を返します。各モードの写像結果（論理メートル
        /// 基準の描画距離）へ<b>最後に</b>掛かる一様倍率で、S・R・NearClipは常に論理メートル
        /// そのものとして解釈されます（Mの内側で正規化しません。Mを内側へ入れると線形→対数の
        /// 切り替わる論理距離自体がMに応じてズレてしまうため）。M を大きくすると近傍が M 倍に
        /// 拡大され、Camera の Near Clip を下げずにミクロな対象を描けます
        /// （<c>far/near</c> が跳ね上がらないので深度精度が保たれます）。
        /// </summary>
        public double ViewScale => IsPositiveFinite(m_ViewScale) ? m_ViewScale : DefaultViewScale;

        /// <summary>
        /// log2(View Scale) です。GPU側（RadialWarp.hlslのlog2ViewScale引数）と同じ値になります。
        /// View Scale（M）は固定小数点の小数部ビット数Fが大きいほど巨大な値
        /// （F=173なら M≈1.2e52）になり得るため、GPUへ渡す際やMそのものをfloat化すると
        /// オーバーフローし得る場面では、Mそのものではなく必ずこちらを使ってください。
        /// </summary>
        public double Log2ViewScale => Math.Log(this.ViewScale) * InverseNaturalLogOfTwo;

        /// <summary>
        /// このモードで「歪みが一切発生しない」半径を返します。
        /// ThresholdLinearLogでは<see cref="LinearRadius"/>、それ以外は0（常に歪む）です。
        /// </summary>
        public double IdentityRadius => Mode == RadialMode.ThresholdLinearLog ? LinearRadius : 0.0;

        /// <summary>
        /// ワープ中心からの相対位置を、描画空間の相対位置へ写像します。
        /// 方向は保存され、距離のみが再写像されます（シェーダーの<c>RadialWarp()</c>と同一）。
        /// </summary>
        /// <param name="relativePosition">ワープ中心からの相対位置。</param>
        /// <param name="mappedPosition">写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        public bool TryMap(double3 relativePosition, out double3 mappedPosition)
        {
            // 各モードは常に論理メートルそのものの relativePosition を受け取ります
            // （M-outside。RadialWarp.hlslと同じ扱い）。View Scale（M）は、モード共通の
            // 写像結果へ最後に一様倍率として掛けます。内側で正規化すると、Mを変えるたびに
            // 線形→対数の切り替わる論理距離自体がズレてしまいます。
            bool ok = Mode switch
            {
                RadialMode.PureLog => ScaleProjectionMath.TryMapPureLogarithmic(
                    ClampToNearClip(relativePosition),
                    RadialScale,
                    out mappedPosition),
                RadialMode.ThresholdLinearLog => ScaleProjectionMath.TryMapHybridLinearLog(
                    relativePosition,
                    LinearRadius,
                    RadialScale,
                    out mappedPosition),
                _ => ScaleProjectionMath.TryMapRadialLogarithmic(
                    relativePosition,
                    RadialScale,
                    out mappedPosition),
            };

            if (!ok)
            {
                mappedPosition = double3.zero;
                return false;
            }

            double3 scaled = mappedPosition * ViewScale;
            if (!IsFinite(scaled))
            {
                mappedPosition = double3.zero;
                return false;
            }

            mappedPosition = scaled;
            return true;
        }

        /// <summary>
        /// 描画空間の相対位置を、ワープ中心からの論理的な相対位置へ逆写像します。
        /// <see cref="TryMap"/> の逆変換です。
        /// </summary>
        /// <param name="mappedPosition">描画空間でのワープ中心からの相対位置。</param>
        /// <param name="relativePosition">逆写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        public bool TryUnmap(double3 mappedPosition, out double3 relativePosition)
        {
            relativePosition = double3.zero;

            // TryMap が最後に掛けたMを、各モードの逆写像へ渡す前に先に割り戻します。
            double3 baseMapped = mappedPosition / ViewScale;
            if (!IsFinite(baseMapped))
            {
                return false;
            }

            switch (Mode)
            {
                case RadialMode.PureLog:
                    return ScaleProjectionMath.TryUnmapPureLogarithmic(
                        baseMapped, RadialScale, out relativePosition);

                case RadialMode.ThresholdLinearLog:
                    return ScaleProjectionMath.TryUnmapHybridLinearLog(
                        baseMapped,
                        LinearRadius,
                        RadialScale,
                        out relativePosition);

                default:
                    return ScaleProjectionMath.TryUnmapRadialLogarithmic(
                        baseMapped, RadialScale, out relativePosition);
            }
        }

        /// <summary>
        /// 距離のみをスカラーとして写像します。<see cref="TryMap"/> と同じカーブを、
        /// +X方向の1点を通して評価するため、ベクトル版と必ず一致します。
        /// PureLogでは d &lt; S のとき負値になり得ます（既知の未解決課題）。
        /// </summary>
        /// <param name="distance">ワープ中心からの非負で有限な距離。</param>
        /// <param name="mappedDistance">写像後の距離（符号付き）。失敗時は0。</param>
        /// <returns>写像に成功した場合はtrue。</returns>
        public bool TryMapDistance(double distance, out double mappedDistance)
        {
            mappedDistance = 0.0;
            if (double.IsNaN(distance) || double.IsInfinity(distance) || distance < 0.0)
            {
                return false;
            }

            if (distance == 0.0)
            {
                return true;
            }

            if (!TryMap(new double3(distance, 0.0, 0.0), out double3 mapped))
            {
                return false;
            }

            mappedDistance = mapped.x;
            return true;
        }

        /// <summary>
        /// 描画距離を論理距離へスカラーで逆写像します。<see cref="TryUnmap"/>と同じカーブを
        /// +X方向の1点を通して評価します。<see cref="ScaleSpace.Render.RadialGlobalRenderSystem"/>の
        /// カリング錐台near/far逆写像と、Inspectorの「Logical Near Clip」表示が共有します。
        /// </summary>
        /// <param name="mappedDistance">非負で有限な描画距離。</param>
        /// <param name="distance">逆写像後の論理距離。失敗時は入力値のまま。</param>
        /// <returns>逆写像に成功した場合はtrue。</returns>
        public bool TryUnmapDistance(double mappedDistance, out double distance)
        {
            distance = mappedDistance;
            if (!TryUnmap(new double3(mappedDistance, 0.0, 0.0), out double3 unmapped))
            {
                return false;
            }

            distance = math.length(unmapped);
            return !double.IsNaN(distance) && !double.IsInfinity(distance) && distance > 0.0;
        }

        /// <summary>
        /// 相対位置を写像し、同時に等方スケール倍率も返します。
        /// <para>
        /// <see cref="TryMap"/> と <see cref="TryGetScaleFactor"/> を別々に呼ぶと写像を
        /// 2回行うことになるため、描画のホットパス（オブジェクトごとに毎フレーム）は
        /// こちらを使います。倍率は写像済みベクトルから直接求めます。
        /// </para>
        /// </summary>
        /// <param name="relativePosition">ワープ中心からの相対位置。</param>
        /// <param name="mappedPosition">写像後の相対位置。失敗時はゼロ。</param>
        /// <param name="scaleFactor">等方スケール倍率。失敗時は1。</param>
        /// <returns>写像と倍率の算出に成功した場合はtrue。</returns>
        public bool TryProject(
            double3 relativePosition,
            out double3 mappedPosition,
            out double scaleFactor)
        {
            // 写像に成功しても倍率が求まらなければ全体として失敗です。その場合は
            // 中途半端な mappedPosition を残さずゼロへ戻します（失敗時はゼロ、の契約）。
            scaleFactor = 1.0;
            if (!TryMap(relativePosition, out mappedPosition))
            {
                return false;
            }

            double distance = math.length(relativePosition);
            if (!IsFiniteScalar(distance))
            {
                mappedPosition = double3.zero;
                return false;
            }

            if (distance <= 0.0)
            {
                if (TryGetScaleFactor(0.0, out scaleFactor))
                {
                    return true;
                }

                mappedPosition = double3.zero;
                scaleFactor = 1.0;
                return false;
            }

            double candidate = math.length(mappedPosition) / distance;
            if (!IsFiniteScalar(candidate))
            {
                mappedPosition = double3.zero;
                return false;
            }

            scaleFactor = candidate;
            return true;
        }

        /// <summary>
        /// ワープによる等方スケール倍率（描画距離 / 論理距離）を求めます。
        /// distanceが0の場合は、そのカーブの原点極限を返します。
        /// </summary>
        /// <param name="distance">ワープ中心からの非負で有限な距離。</param>
        /// <param name="scaleFactor">正で有限なスケール倍率。失敗時は1。</param>
        /// <returns>算出に成功した場合はtrue。</returns>
        public bool TryGetScaleFactor(double distance, out double scaleFactor)
        {
            scaleFactor = 1.0;
            if (double.IsNaN(distance) || double.IsInfinity(distance) || distance < 0.0)
            {
                return false;
            }

            if (distance <= 0.0)
            {
                // 原点極限。Mは写像結果へ最後に掛かる（M-outside）ため、どのモードでも
                // ViewScale（M）がそのまま掛かる。その上で SmoothLinearLog は 1/ln2、
                // ThresholdLinearLog は 1（線形域）、PureLog は極限が定義できない。
                scaleFactor =
                    (Mode == RadialMode.SmoothLinearLog ? InverseNaturalLogOfTwo : 1.0) * ViewScale;
                return Mode != RadialMode.PureLog;
            }

            if (!TryMapDistance(distance, out double mappedDistance) || mappedDistance <= 0.0)
            {
                return false;
            }

            double candidate = mappedDistance / distance;
            if (double.IsNaN(candidate) || double.IsInfinity(candidate) || candidate <= 0.0)
            {
                return false;
            }

            scaleFactor = candidate;
            return true;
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

            driver.mode = Mode;

            // 明示的に指定されたSを確実に反映させるため、自動導出は解除します
            // （有効なままだと書き込んだ値が R から再計算されて無視されます）。
            driver.autoRadialScale = false;
            driver.octaveStep = (float)RadialScale;
            driver.linearRadius = (float)LinearRadius;
            driver.nearClip = (float)NearClip;

            // 同じ理由でViewScaleの自動導出（Fractional Bits由来）も解除します。
            driver.viewScaleMode = ViewScaleMode.Manual;

            // RadialCamera側はMではなくその逆数（nearClipScale）で保持するため、ここで反転します。
            // ViewScale（M）はFractional Bits由来だと2^173級になり得るため、floatへ直接
            // castするとInfinityになり得ます（禁止事項）。ここはEditor用のドライバへの転写に
            // 限った経路（実際の描画精度には影響しない）なので、有限なfloat域へ安全にクランプ
            // してから書き込みます（Mが極端に大きい場合は逆数が極小になり、下限側でクランプされます）。
            driver.nearClipScale = ToSafeFloat(1.0 / ViewScale);
            return true;
        }

        /// <summary>
        /// doubleをfloatへ安全に変換します。NaNはM=1相当へ、有限範囲を超える値は
        /// float表現域の端へクランプします（Infinityを生みません）。
        /// </summary>
        private static float ToSafeFloat(double value)
        {
            if (double.IsNaN(value))
            {
                return (float)DefaultViewScale;
            }

            double clamped = Math.Clamp(value, RadialCamera.MinimumPositive, (double)float.MaxValue);
            return (float)clamped;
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
                driver.nearClip,
                driver.EffectiveViewScale);
        }

        /// <inheritdoc />
        public bool Equals(RadialSettings other)
        {
            return Mode == other.Mode &&
                RadialScale.Equals(other.RadialScale) &&
                LinearRadius.Equals(other.LinearRadius) &&
                NearClip.Equals(other.NearClip) &&
                ViewScale.Equals(other.ViewScale);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is RadialSettings other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(Mode, RadialScale, LinearRadius, NearClip, ViewScale);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{Mode} S={RadialScale:G6} R={LinearRadius:G6} NearClip={NearClip:G6}";
        }

        private const double InverseNaturalLogOfTwo = 1.4426950408889634074;

        private static bool IsFiniteScalar(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(double3 value)
        {
            return IsFiniteScalar(value.x) && IsFiniteScalar(value.y) && IsFiniteScalar(value.z);
        }

        /// <summary>
        /// PureLogは d が 0 に近いと log2 が発散するため、シェーダーの
        /// <c>max(dist, nearClip)</c> と同じ下限クランプを適用します。
        /// </summary>
        private double3 ClampToNearClip(double3 relativePosition)
        {
            double distance = math.length(relativePosition);
            if (double.IsNaN(distance) || double.IsInfinity(distance) || distance >= NearClip)
            {
                return relativePosition;
            }

            if (distance <= 0.0)
            {
                return new double3(NearClip, 0.0, 0.0);
            }

            return relativePosition * (NearClip / distance);
        }

        private static bool IsPositiveFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
        }
    }
}

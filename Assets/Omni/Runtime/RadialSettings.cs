using System;
using ScaleSpace;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Radial（対数）ワープのパラメータ一式です。
    /// <see cref="RadialCamera"/> の3フィールドと1対1に対応し、GPU頂点ワープ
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

        /// <summary>View Scale（M。カーブへ渡す前の論理距離に掛かる倍率）の既定値です。1で等倍（無変換）。</summary>
        public const double DefaultViewScale = 1.0;

        /// <summary>論理 Far Clip の既定値です。<see cref="RadialCamera.DefaultFarClip"/>と揃えます。</summary>
        public const double DefaultLogicalFarClip = RadialCamera.DefaultFarClip;

        [SerializeField] private RadialMode m_Mode;
        [SerializeField] private double m_RadialScale;
        [SerializeField] private double m_LinearRadius;
        [SerializeField] private double m_ViewScale;
        [SerializeField] private double m_LogicalFarClip;

        /// <summary>
        /// 各パラメータを指定して設定を生成します。無効な値は既定値へ丸められます。
        /// </summary>
        /// <param name="mode">ワープカーブの種類。</param>
        /// <param name="radialScale">正で有限な放射スケールS（描画単位）。</param>
        /// <param name="linearRadius">正で有限な線形半径R（描画単位。ThresholdLinearLogのみ使用）。</param>
        /// <param name="viewScale">正で有限な、カーブへ渡す前の論理距離に掛かる倍率（M）。既定は1。</param>
        /// <param name="logicalFarClip">正で有限な論理 Far Clip 距離。既定は1e30。</param>
        public RadialSettings(
            RadialMode mode,
            double radialScale,
            double linearRadius,
            double viewScale = DefaultViewScale,
            double logicalFarClip = DefaultLogicalFarClip)
        {
            m_Mode = Enum.IsDefined(typeof(RadialMode), mode) ? mode : DefaultMode;
            m_RadialScale = IsPositiveFinite(radialScale) ? radialScale : DefaultRadialScale;
            m_LinearRadius = IsPositiveFinite(linearRadius) ? linearRadius : DefaultLinearRadius;
            m_ViewScale = IsPositiveFinite(viewScale) ? viewScale : DefaultViewScale;
            m_LogicalFarClip = IsPositiveFinite(logicalFarClip) ? logicalFarClip : DefaultLogicalFarClip;
        }

        /// <summary>SceneView Radial編集の既定設定です。</summary>
        public static RadialSettings Default => new(
            DefaultMode,
            DefaultRadialScale,
            DefaultLinearRadius);

        /// <summary>ワープカーブの種類です。</summary>
        public RadialMode Mode => Enum.IsDefined(typeof(RadialMode), m_Mode) ? m_Mode : DefaultMode;

        /// <summary>放射スケールSです。常に正で有限な値を返します。</summary>
        public double RadialScale => IsPositiveFinite(m_RadialScale) ? m_RadialScale : DefaultRadialScale;

        /// <summary>線形半径Rです。常に正で有限な値を返します。</summary>
        public double LinearRadius => IsPositiveFinite(m_LinearRadius) ? m_LinearRadius : DefaultLinearRadius;

        /// <summary>
        /// View Scale（M）です。常に正で有限な値を返します。各モードのカーブへ渡す
        /// <b>前</b>の論理距離に掛かる一様倍率で（M-inside）、S・Rは<b>描画単位</b>として
        /// 解釈されます。したがって線形域から対数域へ移行する論理距離は R/M・S/M となり、
        /// Mに追従します。M を大きくすると近傍が M 倍に拡大され、Camera の Near Clip を
        /// 下げずにミクロな対象を描けます（<c>far/near</c> が跳ね上がらないので
        /// 深度精度が保たれます）。
        /// <para>
        /// 外側（カーブの結果へ後掛けし、S・Rを論理メートル固定にする）にしてはいけません。
        /// 外側だとMを上げても線形域の論理距離が動かないため、極小スケールを見るために
        /// Mを大きくすると見える範囲が全部線形域へ入り、対数圧縮が一切効かなくなります。
        /// 詳細は <c>RadialWarp.hlsl</c> の <c>RadialWarp</c> 本体コメントを参照してください。
        /// </para>
        /// </summary>
        public double ViewScale => IsPositiveFinite(m_ViewScale) ? m_ViewScale : DefaultViewScale;

        /// <summary>
        /// log2(View Scale) です。GPU側（RadialWarp.hlslのlog2ViewScale引数）と同じ値になります。
        /// View Scale（M）は固定小数点の小数部ビット数Fが大きいほど巨大な値
        /// （F=173なら M≈1.2e52）になり得るため、GPUへ渡す際やMそのものをfloat化すると
        /// オーバーフローし得る場面では、Mそのものではなく必ずこちらを使ってください。
        /// </summary>
        public double Log2ViewScale
        {
            get
            {
                if (LogicalPrecisionValidation.TryGetExactLog2(this.ViewScale, out double exact))
                {
                    return exact;
                }

                return Math.Log(this.ViewScale) * InverseNaturalLogOfTwo;
            }
        }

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
        public double LogicalFarClip =>
            IsPositiveFinite(m_LogicalFarClip) ? m_LogicalFarClip : DefaultLogicalFarClip;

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
            mappedPosition = double3.zero;

            // View Scale（M）は各モードのカーブへ渡す<b>前</b>に掛けます（M-inside。
            // RadialWarp.hlslと同じ扱い）。したがって S/R は描画単位として解釈され、
            // 線形域から対数域へ移行する論理距離は R/M・S/M とMに追従します。
            // 外側（curve(d)にMを後掛け）にすると、極小スケールを見るためにMを上げても
            // 線形域の論理距離が動かず、見える範囲が全部線形域に入って対数圧縮が
            // 一切効かなくなります（詳細はRadialWarp.hlslのRadialWarp本体コメント）。
            double3 scaled = relativePosition * ViewScale;
            if (!IsFinite(scaled))
            {
                return false;
            }

            bool ok = Mode switch
            {
                RadialMode.ThresholdLinearLog => ScaleProjectionMath.TryMapHybridLinearLog(
                    scaled,
                    LinearRadius,
                    RadialScale,
                    out mappedPosition),
                _ => ScaleProjectionMath.TryMapRadialLogarithmic(
                    scaled,
                    RadialScale,
                    out mappedPosition),
            };

            if (!ok)
            {
                mappedPosition = double3.zero;
                return false;
            }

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

            // TryMap はカーブへ渡す前にMを掛けているので、逆写像はカーブを戻してから
            // Mを割ります（TryMapと逆の順序）。
            double3 scaled;
            bool ok;
            if (Mode == RadialMode.ThresholdLinearLog)
            {
                ok = ScaleProjectionMath.TryUnmapHybridLinearLog(
                    mappedPosition, LinearRadius, RadialScale, out scaled);
            }
            else
            {
                ok = ScaleProjectionMath.TryUnmapRadialLogarithmic(
                    mappedPosition, RadialScale, out scaled);
            }

            if (!ok)
            {
                return false;
            }

            double3 candidate = scaled / ViewScale;
            if (!IsFinite(candidate))
            {
                return false;
            }

            relativePosition = candidate;
            return true;
        }

        /// <summary>
        /// 距離のみをスカラーとして写像します。<see cref="TryMap"/> と同じカーブを、
        /// +X方向の1点を通して評価するため、ベクトル版と必ず一致します。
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
                // 原点極限。Mはカーブへ渡す前に掛かる（M-inside）が、どちらのカーブも
                // 原点近傍では線形（curve(x)≈x または x/ln2）なので、結果として
                // ViewScale（M）がそのまま倍率に現れる。その上で SmoothLinearLog は 1/ln2、
                // ThresholdLinearLog は 1（線形域）で、どちらも原点極限が定義できる。
                scaleFactor =
                    (Mode == RadialMode.SmoothLinearLog ? InverseNaturalLogOfTwo : 1.0) * ViewScale;
                return true;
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

            // RadialCamera側は M ではなく論理 Near Clip 距離で保持します（M = renderNear / nearClip）。
            // 描画側の Near Clip はドライバに付いた Camera の値なので、そこから逆算します。
            // Camera が無い場合は M=1 相当（nearClip = 既定値）にしておきます。
            double renderNear = driver.TryGetComponent(out Camera camera) && camera.nearClipPlane > 0f
                ? camera.nearClipPlane
                : RadialCamera.DefaultNearClip;
            double logicalNear = renderNear / ViewScale;
            driver.nearClip = IsPositiveFinite(logicalNear) ? logicalNear : RadialCamera.DefaultNearClip;
            driver.farClip = LogicalFarClip;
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
                driver.EffectiveViewScale,
                driver.EffectiveFarClip);
        }

        /// <inheritdoc />
        public bool Equals(RadialSettings other)
        {
            return Mode == other.Mode &&
                RadialScale.Equals(other.RadialScale) &&
                LinearRadius.Equals(other.LinearRadius) &&
                ViewScale.Equals(other.ViewScale) &&
                LogicalFarClip.Equals(other.LogicalFarClip);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is RadialSettings other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(Mode, RadialScale, LinearRadius, ViewScale, LogicalFarClip);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{Mode} S={RadialScale:G6} R={LinearRadius:G6}";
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

        private static bool IsPositiveFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
        }
    }
}

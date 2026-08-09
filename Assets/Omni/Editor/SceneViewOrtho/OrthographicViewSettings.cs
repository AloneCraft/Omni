using System;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Scene ViewのOrthographic対数投影のパラメータ一式です。X/Y（View Plane）とZ（Depth）を
    /// 同じ有界カーブ（<see cref="Smax"/>へ漸近する対数圧縮）で写像します
    /// （ScaleView_Plan A節）。Editor Scene View専用（<c>Omni.Editor</c>アセンブリ限定）であり、
    /// Runtime資産には一切依存しません（ScaleView_Plan J-1節）。
    /// </summary>
    [Serializable]
    internal struct OrthographicViewSettings : IEquatable<OrthographicViewSettings>
    {
        /// <summary>恒等領域の半高（Hh）の既定値（<c>orthographicSize</c>を取得できない場合のみ使用）。</summary>
        public const double DefaultHalfHeight = 5.0;

        /// <summary>
        /// 恒等領域の半幅・半高の、画面半幅・半高に対する既定の比率です（画面中央50%）。
        /// 四隅ドラッグ（ScaleView_Plan K節）で上書きされていないときに使われます。
        /// </summary>
        public const double DefaultHalfExtentFraction = 0.5;

        /// <summary>
        /// 正規化距離の上限（Smax）の既定値です。画面端／深度端はこの値に漸近します。
        /// <c>Smax=2.0</c>は「画面半幅・半高の2倍の位置が漸近的な限界」を意味します
        /// （恒等領域が画面中央50%＝半幅Hwのとき、画面端はq=2の位置）。
        /// </summary>
        public const double DefaultSmax = 2.0;

        /// <summary>
        /// 正規化距離の上限に到達させたい世界側のq（q_max）の既定値です。データ型が未指定の
        /// ときの既定は<c>float.MaxValue</c>相当（ScaleView_Plan Q節）。
        /// </summary>
        public const double DefaultQMax = float.MaxValue;

        [SerializeField] private double m_LinearHalfWidth;
        [SerializeField] private double m_LinearHalfHeight;
        [SerializeField] private double m_HalfDepth;
        [SerializeField] private double m_SmaxX;
        [SerializeField] private double m_SmaxY;
        [SerializeField] private double m_SmaxZ;
        [SerializeField] private double m_QMaxX;
        [SerializeField] private double m_QMaxY;
        [SerializeField] private double m_QMaxZ;

        /// <summary>
        /// 各パラメータを指定して設定を生成します。無効な値は既定値へ丸められます。
        /// </summary>
        /// <param name="linearHalfWidth">正で有限な、恒等領域の半幅（Hw）。</param>
        /// <param name="linearHalfHeight">正で有限な、恒等領域の半高（Hh）。</param>
        /// <param name="halfDepth">正で有限な、恒等領域の半奥行き（Dz）。</param>
        /// <param name="smaxX">1より大きい、X方向の正規化距離の上限（画面右端に対応）。既定は2.0。</param>
        /// <param name="smaxY">1より大きい、Y方向の正規化距離の上限（画面上端に対応）。既定は2.0。</param>
        /// <param name="smaxZ">1より大きい、Z方向の正規化距離の上限（深度端に対応）。既定は2.0。</param>
        /// <param name="qMaxX">1より大きい、X方向で画面右端にちょうど到達させたい世界側のq（ScaleView_Plan Q節）。</param>
        /// <param name="qMaxY">1より大きい、Y方向で画面上端にちょうど到達させたい世界側のq。</param>
        /// <param name="qMaxZ">1より大きい、Z方向で深度端にちょうど到達させたい世界側のq。</param>
        public OrthographicViewSettings(
            double linearHalfWidth,
            double linearHalfHeight,
            double halfDepth,
            double smaxX = DefaultSmax,
            double smaxY = DefaultSmax,
            double smaxZ = DefaultSmax,
            double qMaxX = DefaultQMax,
            double qMaxY = DefaultQMax,
            double qMaxZ = DefaultQMax)
        {
            m_LinearHalfWidth = IsPositiveFinite(linearHalfWidth) ? linearHalfWidth : DefaultHalfHeight;
            m_LinearHalfHeight = IsPositiveFinite(linearHalfHeight) ? linearHalfHeight : DefaultHalfHeight;
            m_HalfDepth = IsPositiveFinite(halfDepth) ? halfDepth : DefaultHalfHeight;
            m_SmaxX = IsFinite(smaxX) && smaxX > 1.0 ? smaxX : DefaultSmax;
            m_SmaxY = IsFinite(smaxY) && smaxY > 1.0 ? smaxY : DefaultSmax;
            m_SmaxZ = IsFinite(smaxZ) && smaxZ > 1.0 ? smaxZ : DefaultSmax;
            m_QMaxX = IsPositiveFinite(qMaxX) && qMaxX > 1.0 ? qMaxX : DefaultQMax;
            m_QMaxY = IsPositiveFinite(qMaxY) && qMaxY > 1.0 ? qMaxY : DefaultQMax;
            m_QMaxZ = IsPositiveFinite(qMaxZ) && qMaxZ > 1.0 ? qMaxZ : DefaultQMax;
        }

        /// <summary>Scene View Orthographic編集の既定設定です（16:9相当）。</summary>
        public static OrthographicViewSettings Default => new(
            DefaultHalfHeight * 16.0 / 9.0,
            DefaultHalfHeight,
            DefaultHalfHeight);

        /// <summary>恒等領域の半幅（Hw）です。常に正で有限な値を返します。</summary>
        public double LinearHalfWidth => IsPositiveFinite(m_LinearHalfWidth) ? m_LinearHalfWidth : DefaultHalfHeight;

        /// <summary>恒等領域の半高（Hh）です。常に正で有限な値を返します。</summary>
        public double LinearHalfHeight => IsPositiveFinite(m_LinearHalfHeight) ? m_LinearHalfHeight : DefaultHalfHeight;

        /// <summary>恒等領域の半奥行き（Dz）です。常に正で有限な値を返します。</summary>
        public double HalfDepth => IsPositiveFinite(m_HalfDepth) ? m_HalfDepth : DefaultHalfHeight;

        /// <summary>
        /// X方向の正規化距離の上限（Smax_x）です。常に1より大きい有限な値を返します。
        /// 四隅ドラッグ（K節）で恒等領域の半幅が画面半幅に対して非対称になりうるため、
        /// Y方向とは独立に持ちます（ScaleView_Plan N節）。
        /// </summary>
        public double SmaxX => IsFinite(m_SmaxX) && m_SmaxX > 1.0 ? m_SmaxX : DefaultSmax;

        /// <summary>Y方向の正規化距離の上限（Smax_y）です。<see cref="SmaxX"/>と同様の理由でX方向とは独立です。</summary>
        public double SmaxY => IsFinite(m_SmaxY) && m_SmaxY > 1.0 ? m_SmaxY : DefaultSmax;

        /// <summary>
        /// Z方向の正規化距離の上限（Smax_z）です。K節の四隅ドラッグはX/Yの2D矩形のみが対象で
        /// Dzには影響しないため、常に既定値（2.0）を使う想定です。
        /// </summary>
        public double SmaxZ => IsFinite(m_SmaxZ) && m_SmaxZ > 1.0 ? m_SmaxZ : DefaultSmax;

        /// <summary>
        /// X方向で画面右端（<see cref="SmaxX"/>）にちょうど到達させたい世界側のq（q_max）です
        /// （ScaleView_Plan Q節）。常に1より大きい有限な値を返します。
        /// </summary>
        public double QMaxX => IsPositiveFinite(m_QMaxX) && m_QMaxX > 1.0 ? m_QMaxX : DefaultQMax;

        /// <summary>Y方向のq_max。<see cref="QMaxX"/>と同様です。</summary>
        public double QMaxY => IsPositiveFinite(m_QMaxY) && m_QMaxY > 1.0 ? m_QMaxY : DefaultQMax;

        /// <summary>Z方向のq_max。<see cref="QMaxX"/>と同様です。</summary>
        public double QMaxZ => IsPositiveFinite(m_QMaxZ) && m_QMaxZ > 1.0 ? m_QMaxZ : DefaultQMax;

        /// <summary>
        /// <see cref="OrthoProjectionMath"/>のBounded関数へ実際に渡す、X方向の内部パラメータ
        /// （Smax_curve）です。<see cref="SmaxX"/>（Smax_visual、画面上のどこが恒等領域の何倍かを
        /// 示す既存の意味）とは別に、「<see cref="QMaxX"/>でちょうど<see cref="SmaxX"/>へ到達する」
        /// よう解析的に再チューニングした差し替え値です（ScaleView_Plan Q-4節）。
        /// </summary>
        public double SmaxCurveX => ComputeSmaxCurve(SmaxX, QMaxX);

        /// <summary>Y方向のSmax_curve。<see cref="SmaxCurveX"/>と同様です。</summary>
        public double SmaxCurveY => ComputeSmaxCurve(SmaxY, QMaxY);

        /// <summary>Z方向のSmax_curve。<see cref="SmaxCurveX"/>と同様です。</summary>
        public double SmaxCurveZ => ComputeSmaxCurve(SmaxZ, QMaxZ);

        /// <summary>
        /// <c>Bounded(q_max, S) = smaxVisual</c>を満たす<c>S</c>（Smax_curve）を解析的に求めます
        /// （ScaleView_Plan Q-4節）。<c>Bounded</c>関数自体（<see cref="OrthoProjectionMath"/>）は
        /// 一切変更せず、渡す<c>smax</c>引数だけをこの値に差し替えることで、証明済みの単調性・
        /// C0/C1連続性を保ったまま「有限なq_maxでSmax_visualへ正確に到達する」を実現します。
        /// <para>
        /// 導出: <c>M=ln(qMax)</c>、<c>T=smaxVisual</c>として<c>S=(M・T-T+1)/(M-T+1)</c>。
        /// 分母が非正（<c>qMax</c>が<c>T</c>に対して小さすぎる）等、条件を満たさない場合は
        /// 既存の防御的フォールバック（<see cref="DefaultSmax"/>）を使います。
        /// </para>
        /// </summary>
        private static double ComputeSmaxCurve(double smaxVisual, double qMax)
        {
            if (!IsFinite(smaxVisual) || smaxVisual <= 1.0 || !IsPositiveFinite(qMax) || qMax <= 1.0)
            {
                return DefaultSmax;
            }

            double m = Math.Log(qMax);
            double denominator = m - smaxVisual + 1.0;
            if (!IsFinite(m) || denominator <= 0.0)
            {
                return DefaultSmax;
            }

            double candidate = ((m * smaxVisual) - smaxVisual + 1.0) / denominator;
            return IsFinite(candidate) && candidate > 1.0 ? candidate : DefaultSmax;
        }

        /// <summary>
        /// カメラのローカル空間（Right=X, Up=Y, Forward=Z）で表された相対位置を、
        /// 描画空間の相対位置へ写像します。X/Yはそれぞれ独立に、Zも独立に、有界カーブ
        /// （<see cref="SmaxCurveX"/>/<see cref="SmaxCurveY"/>/<see cref="SmaxCurveZ"/>へ漸近）で
        /// 圧縮します（ScaleView_Plan A節・N節）。<c>Bounded</c>関数へ渡す<c>smax</c>引数は
        /// 画面上の到達点（<see cref="SmaxX"/>等）ではなく、<see cref="QMaxX"/>等でちょうど
        /// そこへ到達するよう再チューニングした内部パラメータ（Q-4節）です。
        /// </summary>
        /// <param name="relativeCameraLocal">カメラのRight/Up/Forward基準の相対位置。</param>
        /// <param name="mappedCameraLocal">写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        public bool TryMap(double3 relativeCameraLocal, out double3 mappedCameraLocal)
        {
            mappedCameraLocal = double3.zero;
            var relativeXY = new double2(relativeCameraLocal.x, relativeCameraLocal.y);
            if (!OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    relativeXY, LinearHalfWidth, LinearHalfHeight, SmaxCurveX, SmaxCurveY, out double2 mappedXY))
            {
                return false;
            }

            if (!OrthoProjectionMath.TryMapDepthBounded(
                    relativeCameraLocal.z, HalfDepth, SmaxCurveZ, out double mappedZ))
            {
                return false;
            }

            var candidate = new double3(mappedXY.x, mappedXY.y, mappedZ);
            if (!IsFinite(candidate))
            {
                return false;
            }

            mappedCameraLocal = candidate;
            return true;
        }

        /// <summary>
        /// <see cref="TryMap"/>の逆写像です。
        /// </summary>
        /// <param name="mappedCameraLocal">描画空間でのカメラローカル相対位置。</param>
        /// <param name="relativeCameraLocal">逆写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>
        /// 入出力がすべて有限で、かつ<see cref="SmaxCurveX"/>/<see cref="SmaxCurveY"/>/
        /// <see cref="SmaxCurveZ"/>（実際にBoundedが漸近する値）未満であればtrue。
        /// </returns>
        public bool TryUnmap(double3 mappedCameraLocal, out double3 relativeCameraLocal)
        {
            relativeCameraLocal = double3.zero;
            var mappedXY = new double2(mappedCameraLocal.x, mappedCameraLocal.y);
            if (!OrthoProjectionMath.TryUnmapRectangleHybridLinearLog(
                    mappedXY, LinearHalfWidth, LinearHalfHeight, SmaxCurveX, SmaxCurveY, out double2 xy))
            {
                return false;
            }

            if (!OrthoProjectionMath.TryUnmapDepthBounded(
                    mappedCameraLocal.z, HalfDepth, SmaxCurveZ, out double z))
            {
                return false;
            }

            var candidate = new double3(xy.x, xy.y, z);
            if (!IsFinite(candidate))
            {
                return false;
            }

            relativeCameraLocal = candidate;
            return true;
        }

        /// <inheritdoc />
        public bool Equals(OrthographicViewSettings other)
        {
            return LinearHalfWidth.Equals(other.LinearHalfWidth) &&
                LinearHalfHeight.Equals(other.LinearHalfHeight) &&
                HalfDepth.Equals(other.HalfDepth) &&
                SmaxX.Equals(other.SmaxX) &&
                SmaxY.Equals(other.SmaxY) &&
                SmaxZ.Equals(other.SmaxZ) &&
                QMaxX.Equals(other.QMaxX) &&
                QMaxY.Equals(other.QMaxY) &&
                QMaxZ.Equals(other.QMaxZ);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is OrthographicViewSettings other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(LinearHalfWidth);
            hash.Add(LinearHalfHeight);
            hash.Add(HalfDepth);
            hash.Add(SmaxX);
            hash.Add(SmaxY);
            hash.Add(SmaxZ);
            hash.Add(QMaxX);
            hash.Add(QMaxY);
            hash.Add(QMaxZ);
            return hash.ToHashCode();
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"Hw={LinearHalfWidth:G6} Hh={LinearHalfHeight:G6} Dz={HalfDepth:G6} " +
                $"SmaxX={SmaxX:G6} SmaxY={SmaxY:G6} SmaxZ={SmaxZ:G6} " +
                $"QMaxX={QMaxX:G6} QMaxY={QMaxY:G6} QMaxZ={QMaxZ:G6}";
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(double3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsPositiveFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
        }
    }
}

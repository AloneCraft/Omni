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

        [SerializeField] private double m_LinearHalfWidth;
        [SerializeField] private double m_LinearHalfHeight;
        [SerializeField] private double m_HalfDepth;
        [SerializeField] private double m_SmaxX;
        [SerializeField] private double m_SmaxY;
        [SerializeField] private double m_SmaxZ;

        /// <summary>
        /// 各パラメータを指定して設定を生成します。無効な値は既定値へ丸められます。
        /// </summary>
        /// <param name="linearHalfWidth">正で有限な、恒等領域の半幅（Hw）。</param>
        /// <param name="linearHalfHeight">正で有限な、恒等領域の半高（Hh）。</param>
        /// <param name="halfDepth">正で有限な、恒等領域の半奥行き（Dz）。</param>
        /// <param name="smaxX">1より大きい、X方向の正規化距離の上限。既定は2.0。</param>
        /// <param name="smaxY">1より大きい、Y方向の正規化距離の上限。既定は2.0。</param>
        /// <param name="smaxZ">1より大きい、Z方向の正規化距離の上限。既定は2.0。</param>
        public OrthographicViewSettings(
            double linearHalfWidth,
            double linearHalfHeight,
            double halfDepth,
            double smaxX = DefaultSmax,
            double smaxY = DefaultSmax,
            double smaxZ = DefaultSmax)
        {
            m_LinearHalfWidth = IsPositiveFinite(linearHalfWidth) ? linearHalfWidth : DefaultHalfHeight;
            m_LinearHalfHeight = IsPositiveFinite(linearHalfHeight) ? linearHalfHeight : DefaultHalfHeight;
            m_HalfDepth = IsPositiveFinite(halfDepth) ? halfDepth : DefaultHalfHeight;
            m_SmaxX = IsFinite(smaxX) && smaxX > 1.0 ? smaxX : DefaultSmax;
            m_SmaxY = IsFinite(smaxY) && smaxY > 1.0 ? smaxY : DefaultSmax;
            m_SmaxZ = IsFinite(smaxZ) && smaxZ > 1.0 ? smaxZ : DefaultSmax;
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
        /// カメラのローカル空間（Right=X, Up=Y, Forward=Z）で表された相対位置を、
        /// 描画空間の相対位置へ写像します。X/Yはそれぞれ独立に、Zも独立に、有界カーブ
        /// （<see cref="SmaxX"/>/<see cref="SmaxY"/>/<see cref="SmaxZ"/>へ漸近）で圧縮します
        /// （ScaleView_Plan A節・N節）。
        /// </summary>
        /// <param name="relativeCameraLocal">カメラのRight/Up/Forward基準の相対位置。</param>
        /// <param name="mappedCameraLocal">写像後の相対位置。失敗時はゼロ。</param>
        /// <returns>入出力がすべて有限であればtrue。</returns>
        public bool TryMap(double3 relativeCameraLocal, out double3 mappedCameraLocal)
        {
            mappedCameraLocal = double3.zero;
            var relativeXY = new double2(relativeCameraLocal.x, relativeCameraLocal.y);
            if (!OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    relativeXY, LinearHalfWidth, LinearHalfHeight, SmaxX, SmaxY, out double2 mappedXY))
            {
                return false;
            }

            if (!OrthoProjectionMath.TryMapDepthBounded(
                    relativeCameraLocal.z, HalfDepth, SmaxZ, out double mappedZ))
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
        /// 入出力がすべて有限で、かつ画面端／深度端（<see cref="SmaxX"/>/<see cref="SmaxY"/>/
        /// <see cref="SmaxZ"/>）未満であればtrue。
        /// </returns>
        public bool TryUnmap(double3 mappedCameraLocal, out double3 relativeCameraLocal)
        {
            relativeCameraLocal = double3.zero;
            var mappedXY = new double2(mappedCameraLocal.x, mappedCameraLocal.y);
            if (!OrthoProjectionMath.TryUnmapRectangleHybridLinearLog(
                    mappedXY, LinearHalfWidth, LinearHalfHeight, SmaxX, SmaxY, out double2 xy))
            {
                return false;
            }

            if (!OrthoProjectionMath.TryUnmapDepthBounded(
                    mappedCameraLocal.z, HalfDepth, SmaxZ, out double z))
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
                SmaxZ.Equals(other.SmaxZ);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is OrthographicViewSettings other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(LinearHalfWidth, LinearHalfHeight, HalfDepth, SmaxX, SmaxY, SmaxZ);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"Hw={LinearHalfWidth:G6} Hh={LinearHalfHeight:G6} Dz={HalfDepth:G6} " +
                $"SmaxX={SmaxX:G6} SmaxY={SmaxY:G6} SmaxZ={SmaxZ:G6}";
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

using System;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Scene ViewのOrthographic対数投影のパラメータ一式です。空間の半幅・半高・半奥行きと
    /// qMaxはLogicalで保持し、投影済みの表示値だけをfloatへ渡します。
    /// </summary>
    [Serializable]
    internal struct OrthographicViewSettings : IEquatable<OrthographicViewSettings>
    {
        /// <summary>恒等領域の半高の既定値です。</summary>
        public static readonly Omni.Logical.Scalar DefaultHalfHeight = ParseRequired("5");

        /// <summary>恒等領域の半幅・半高の画面半幅・半高に対する既定比率です。</summary>
        public const float DefaultHalfExtentFraction = 0.5f;

        /// <summary>正規化距離の画面上の上限です。</summary>
        public const float DefaultSmax = 2f;

        /// <summary>既定の世界側qMaxです。</summary>
        public static readonly Omni.Logical.Scalar DefaultQMax = CreateDefaultQMax();

        private static readonly Omni.Logical.Scalar DefaultHalfWidth = CreateDefaultHalfWidth();

        [SerializeField] private Omni.Logical.ScalarField m_LinearHalfWidth;
        [SerializeField] private Omni.Logical.ScalarField m_LinearHalfHeight;
        [SerializeField] private Omni.Logical.ScalarField m_HalfDepth;
        [SerializeField] private float m_SmaxX;
        [SerializeField] private float m_SmaxY;
        [SerializeField] private float m_SmaxZ;
        [SerializeField] private Omni.Logical.ScalarField m_QMaxX;
        [SerializeField] private Omni.Logical.ScalarField m_QMaxY;
        [SerializeField] private Omni.Logical.ScalarField m_QMaxZ;

        /// <summary>各Logical空間パラメータを指定して設定を生成します。</summary>
        public OrthographicViewSettings(
            Omni.Logical.Scalar linearHalfWidth,
            Omni.Logical.Scalar linearHalfHeight,
            Omni.Logical.Scalar halfDepth,
            float smaxX = DefaultSmax,
            float smaxY = DefaultSmax,
            float smaxZ = DefaultSmax,
            Omni.Logical.Scalar qMaxX = default,
            Omni.Logical.Scalar qMaxY = default,
            Omni.Logical.Scalar qMaxZ = default)
        {
            m_LinearHalfWidth = IsPositive(linearHalfWidth) ? linearHalfWidth : DefaultHalfHeight;
            m_LinearHalfHeight = IsPositive(linearHalfHeight) ? linearHalfHeight : DefaultHalfHeight;
            m_HalfDepth = IsPositive(halfDepth) ? halfDepth : DefaultHalfHeight;
            m_SmaxX = IsValidSmax(smaxX) ? smaxX : DefaultSmax;
            m_SmaxY = IsValidSmax(smaxY) ? smaxY : DefaultSmax;
            m_SmaxZ = IsValidSmax(smaxZ) ? smaxZ : DefaultSmax;
            m_QMaxX = IsValidQMax(qMaxX) ? qMaxX : DefaultQMax;
            m_QMaxY = IsValidQMax(qMaxY) ? qMaxY : DefaultQMax;
            m_QMaxZ = IsValidQMax(qMaxZ) ? qMaxZ : DefaultQMax;
        }

        /// <summary>Scene View Orthographic編集の既定設定です（16:9相当）。</summary>
        public static OrthographicViewSettings Default => new(
            DefaultHalfWidth,
            DefaultHalfHeight,
            DefaultHalfHeight);

        /// <summary>恒等領域の半幅です。</summary>
        public Omni.Logical.Scalar LinearHalfWidth
        {
            get
            {
                Omni.Logical.Scalar value = m_LinearHalfWidth;
                return IsPositive(value) ? value : DefaultHalfHeight;
            }
        }

        /// <summary>恒等領域の半高です。</summary>
        public Omni.Logical.Scalar LinearHalfHeight
        {
            get
            {
                Omni.Logical.Scalar value = m_LinearHalfHeight;
                return IsPositive(value) ? value : DefaultHalfHeight;
            }
        }

        /// <summary>恒等領域の半奥行きです。</summary>
        public Omni.Logical.Scalar HalfDepth
        {
            get
            {
                Omni.Logical.Scalar value = m_HalfDepth;
                return IsPositive(value) ? value : DefaultHalfHeight;
            }
        }

        /// <summary>X方向の画面上の正規化距離上限です。</summary>
        public float SmaxX => IsValidSmax(m_SmaxX) ? m_SmaxX : DefaultSmax;

        /// <summary>Y方向の画面上の正規化距離上限です。</summary>
        public float SmaxY => IsValidSmax(m_SmaxY) ? m_SmaxY : DefaultSmax;

        /// <summary>Z方向の画面上の正規化距離上限です。</summary>
        public float SmaxZ => IsValidSmax(m_SmaxZ) ? m_SmaxZ : DefaultSmax;

        /// <summary>X方向の世界側qMaxです。</summary>
        public Omni.Logical.Scalar QMaxX => ResolveQMax(m_QMaxX);

        /// <summary>Y方向の世界側qMaxです。</summary>
        public Omni.Logical.Scalar QMaxY => ResolveQMax(m_QMaxY);

        /// <summary>Z方向の世界側qMaxです。</summary>
        public Omni.Logical.Scalar QMaxZ => ResolveQMax(m_QMaxZ);

        /// <summary>X方向の内部曲線用Smaxです。</summary>
        public float SmaxCurveX => OrthoProjectionMath.ResolveSmaxCurve(SmaxX, QMaxX);

        /// <summary>Y方向の内部曲線用Smaxです。</summary>
        public float SmaxCurveY => OrthoProjectionMath.ResolveSmaxCurve(SmaxY, QMaxY);

        /// <summary>Z方向の内部曲線用Smaxです。</summary>
        public float SmaxCurveZ => OrthoProjectionMath.ResolveSmaxCurve(SmaxZ, QMaxZ);

        /// <summary>
        /// 描画・GL・Shader境界用の半幅・半高・半奥行きを取得します。いずれかをfloatで表せない
        /// 設定は、絶対float座標を要求するこの境界では描画不能としてfalseを返します。
        /// </summary>
        public bool TryGetRenderExtents(out Vector3 extents)
        {
            extents = Vector3.zero;
            if (!LinearHalfWidth.TryToFloat(out float width) ||
                !LinearHalfHeight.TryToFloat(out float height) ||
                !HalfDepth.TryToFloat(out float depth) ||
                !float.IsFinite(width) || !float.IsFinite(height) || !float.IsFinite(depth) ||
                width <= 0f || height <= 0f || depth <= 0f)
            {
                return false;
            }

            extents = new Vector3(width, height, depth);
            return true;
        }


        /// <summary>
        /// Logicalなカメラローカル相対位置を、最終描画用のfloatカメラローカル位置へ写像します。
        /// </summary>
        public bool TryMap(in Omni.Logical.Vector3 relativeCameraLocal, out Vector3 mappedCameraLocal)
        {
            mappedCameraLocal = Vector3.zero;
            if (!OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    relativeCameraLocal.X,
                    relativeCameraLocal.Y,
                    LinearHalfWidth,
                    LinearHalfHeight,
                    SmaxCurveX,
                    SmaxCurveY,
                    out Vector2 mappedXY) ||
                !OrthoProjectionMath.TryMapDepthBounded(
                    relativeCameraLocal.Z,
                    HalfDepth,
                    SmaxCurveZ,
                    out float mappedZ))
            {
                return false;
            }

            mappedCameraLocal = new Vector3(mappedXY.x, mappedXY.y, mappedZ);
            return float.IsFinite(mappedCameraLocal.x) &&
                float.IsFinite(mappedCameraLocal.y) &&
                float.IsFinite(mappedCameraLocal.z);
        }

        /// <summary>
        /// 最終描画境界のfloatカメラローカル相対位置をLogical空間へ逆写像します。
        /// </summary>
        public bool TryUnmap(Vector3 mappedCameraLocal, out Omni.Logical.Vector3 relativeCameraLocal)
        {
            relativeCameraLocal = Omni.Logical.Vector3.Zero;
            if (!OrthoProjectionMath.TryUnmapRectangleHybridLinearLog(
                    new Vector2(mappedCameraLocal.x, mappedCameraLocal.y),
                    LinearHalfWidth,
                    LinearHalfHeight,
                    SmaxCurveX,
                    SmaxCurveY,
                    out Omni.Logical.Scalar x,
                    out Omni.Logical.Scalar y) ||
                !OrthoProjectionMath.TryUnmapDepthBounded(
                    mappedCameraLocal.z,
                    HalfDepth,
                    SmaxCurveZ,
                    out Omni.Logical.Scalar z))
            {
                return false;
            }

            relativeCameraLocal = new Omni.Logical.Vector3(x, y, z);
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
            HashCode hash = new HashCode();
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
            return $"Hw={LinearHalfWidth} Hh={LinearHalfHeight} Dz={HalfDepth} " +
                $"SmaxX={SmaxX} SmaxY={SmaxY} SmaxZ={SmaxZ} " +
                $"QMaxX={QMaxX} QMaxY={QMaxY} QMaxZ={QMaxZ}";
        }

        private static Omni.Logical.Scalar CreateDefaultHalfWidth()
        {
            Omni.Logical.Scalar numerator = ParseRequired("80");
            Omni.Logical.Scalar denominator = ParseRequired("9");
            return Omni.Logical.Scalar.TryDivide(numerator, denominator, out Omni.Logical.Scalar value)
                ? value
                : DefaultHalfHeight;
        }

        private static Omni.Logical.Scalar CreateDefaultQMax()
        {
            return Omni.Logical.Scalar.TryFromFloat(float.MaxValue, out Omni.Logical.Scalar value)
                ? value
                : Omni.Logical.Scalar.One;
        }

        private static Omni.Logical.Scalar ParseRequired(string text)
        {
            return Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value)
                ? value
                : Omni.Logical.Scalar.One;
        }

        private static bool IsPositive(in Omni.Logical.Scalar value)
        {
            return value > Omni.Logical.Scalar.Zero;
        }

        private static bool IsValidQMax(in Omni.Logical.Scalar value)
        {
            return value > Omni.Logical.Scalar.One;
        }

        private static bool IsValidSmax(float value)
        {
            return float.IsFinite(value) && value > 1f;
        }

        private static Omni.Logical.Scalar ResolveQMax(Omni.Logical.ScalarField field)
        {
            Omni.Logical.Scalar value = field;
            return IsValidQMax(value) ? value : DefaultQMax;
        }


    }
}
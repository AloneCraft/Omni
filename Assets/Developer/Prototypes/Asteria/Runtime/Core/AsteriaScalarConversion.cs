using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 倍精度と Logical の固定小数点の相互変換です。製品の公開 API（<see cref="L.Scalar.TryFromDouble"/>、<see cref="L.RotationScalar.TryFromDouble"/>、
    /// <see cref="L.Scalar.TryToDouble"/>。最近接偶数丸め・非有限と範囲外は失敗）をそのまま使います（Logical の 192bit 化で公開 API になった）。
    /// Asteria デモの配置計算（倍精度）から天体・区画・カメラの Logical 姿勢へ移す境界だけで使います。回転は float へ落とさずに Logical へ渡します。
    /// </summary>
    public static class AsteriaScalarConversion{
        /// <summary>倍精度値を固定小数点（Scalar）へ最近接偶数で丸めます。</summary>
        public static bool TryFromDouble(double value,out L.Scalar result)=>L.Scalar.TryFromDouble(value,out result);

        /// <summary>倍精度値（|value| &lt; 2）を回転成分（RotationScalar）へ最近接偶数で丸めます。</summary>
        public static bool TryRotationFromDouble(double value,out L.RotationScalar result)=>L.RotationScalar.TryFromDouble(value,out result);

        /// <summary>固定小数点を倍精度へ最近接偶数で変換します。</summary>
        public static bool TryToDouble(L.Scalar value,out double result)=>value.TryToDouble(out result);
    }
}

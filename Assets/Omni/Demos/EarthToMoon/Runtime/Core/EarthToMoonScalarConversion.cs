using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// 倍精度と Logical の固定小数点の相互変換です。製品の公開 API（<see cref="L.Scalar.TryFromDouble"/>、
    /// <see cref="L.RotationScalar.TryFromDouble"/>、<see cref="L.Scalar.TryToDouble"/>。最近接偶数丸め・非有限と範囲外は失敗）をそのまま使います。
    /// 以前は製品の倍精度変換が internal だったため 128bit の規約をここで再現していましたが、Logical の 192bit 化で公開 API にしました。
    /// 用途は演出計算・表示境界に限り、Logical演算そのものはScalarのまま行います。
    /// </summary>
    public static class EarthToMoonScalarConversion{
        /// <summary>倍精度値を固定小数点（Scalar）へ最近接偶数で丸めます。</summary>
        public static bool TryFromDouble(double value,out L.Scalar result)=>L.Scalar.TryFromDouble(value,out result);

        /// <summary>固定小数点を倍精度へ最近接偶数で変換します。</summary>
        public static bool TryToDouble(L.Scalar value,out double result)=>value.TryToDouble(out result);
    }
}

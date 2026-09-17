using System;
using Omni.Logical;

namespace Omni.Saturn{
    /// <summary>
    /// SaturnデモのCoreで共有する有限値・角度・固定小数点変換の純粋関数です。
    /// Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity のMesoリング生成とCPUカリングは、
    /// Unityのfloat境界へ出る前にこの型で同じ計算規約を使います。
    /// </summary>
    public static class SaturnMath{
        /// <summary>円周率の2倍です。角度の正規化と軌道周期に使います。</summary>
        public const double TwoPi=6.283185307179586476925286766559;

        /// <summary>符号なしQ32を0〜1へ写す分母です。</summary>
        public const double Q32Denominator=4294967296.0;

        /// <summary>符号付きQ31を-1〜1未満へ写す分母です。</summary>
        public const double Q31Denominator=2147483648.0;

        /// <summary>Q32比率でScalarを固定小数点補間します。</summary>
        public static bool TryLerp(
            in Scalar from,
            in Scalar to,
            uint ratioQ32,
            out Scalar result)
        {
            result=Scalar.Zero;
            if(!Scalar.TrySubtract(to,from,out Scalar delta))
            {
                return false;
            }

            WideInt product=WideInt.FromSignedProduct(
                delta.Raw,
                new IntRaw(ratioQ32,0UL));
            if(!WideInt.TryRoundToScaleInt(product,32,out IntRaw scaledRaw)||
                !Scalar.TryAdd(from,new Scalar(scaledRaw),out result))
            {
                result=Scalar.Zero;
                return false;
            }

            return true;
        }

        /// <summary>符号付きQ31比率をScalarへ掛けます。</summary>
        public static bool TryMultiplyQ31(
            in Scalar value,
            int ratioQ31,
            out Scalar result)
        {
            long signed=ratioQ31;
            IntRaw ratioRaw=new IntRaw(
                unchecked((ulong)signed),
                signed<0L?ulong.MaxValue:0UL);
            WideInt product=WideInt.FromSignedProduct(value.Raw,ratioRaw);
            if(!WideInt.TryRoundToScaleInt(product,31,out IntRaw raw))
            {
                result=Scalar.Zero;
                return false;
            }

            result=new Scalar(raw);
            return true;
        }

        /// <summary>
        /// doubleがNaNでも無限大でもないかを返します。
        /// </summary>
        /// <param name="value">検査する値。距離・時刻・角度のすべてで使います。</param>
        public static bool IsFinite(double value){
            return !double.IsNaN(value)&&!double.IsInfinity(value);
        }

        /// <summary>
        /// 値を閉区間へ丸めます。不正な値には呼び出さない純粋補助関数です。
        /// </summary>
        /// <param name="value">丸める値。</param>
        /// <param name="minimum">許可する最小値。</param>
        /// <param name="maximum">許可する最大値。</param>
        public static double Clamp(double value,double minimum,double maximum){
            if(value<minimum){
                return minimum;
            }

            if(value>maximum){
                return maximum;
            }

            return value;
        }

        /// <summary>
        /// 任意の有限角を0以上2π未満へ正規化します。
        /// </summary>
        /// <param name="radians">正規化するラジアン角。非有限値は0へfail-openします。</param>
        public static double NormalizeRadians(double radians){
            if(!IsFinite(radians)){
                return 0.0;
            }

            double normalized=radians-System.Math.Floor(radians/TwoPi)*TwoPi;
            if(normalized>=TwoPi){
                return 0.0;
            }

            if(normalized<0.0){
                return normalized+TwoPi;
            }

            return normalized;
        }

        /// <summary>
        /// Q32値を0以上1未満のdoubleへ変換します。
        /// </summary>
        /// <param name="value">GPU粒子レコード内の符号なしQ32値。</param>
        public static double Q32ToUnit(uint value){
            return value/Q32Denominator;
        }

        /// <summary>
        /// 符号付きQ31値を-1以上1未満のdoubleへ変換します。
        /// </summary>
        /// <param name="value">GPU粒子レコード内の符号付きQ31値。</param>
        public static double Q31ToSignedUnit(int value){
            return value/Q31Denominator;
        }

        /// <summary>
        /// 0〜1の値をQ32へ変換します。1は最大表現値へ丸めます。
        /// </summary>
        /// <param name="value">正規化値。範囲外は閉区間へ丸めます。</param>
        public static uint UnitToQ32(double value){
            double clamped=Clamp(value,0.0,1.0);
            if(clamped>=1.0){
                return uint.MaxValue;
            }

            return (uint)(clamped*Q32Denominator);
        }

        /// <summary>
        /// 2角度の最短差の絶対値を返します。
        /// </summary>
        /// <param name="leftRadians">一方のラジアン角。</param>
        /// <param name="rightRadians">もう一方のラジアン角。</param>
        public static double AbsoluteShortestAngularDifference(double leftRadians,double rightRadians){
            double difference=NormalizeRadians(leftRadians-rightRadians);
            if(difference>System.Math.PI){
                difference=TwoPi-difference;
            }

            return System.Math.Abs(difference);
        }
    }
}

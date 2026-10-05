using System;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 倍精度と Logical の固定小数点（128bit 2の補数）の相互変換を公開 API だけで行います。
    /// Radial.Runtime の倍精度変換は internal なので、SolarSystemScalarConversion と同じ規約
    /// （最近接偶数丸め・非有限と範囲外は失敗）を小数ビット数を引数にして再現します。
    /// Scalar（小数32bit）と回転成分 RotationScalar（小数126bit）の両方に使い、回転を float へ落とさずに Logical へ渡します。
    /// CosmicScale デモの配置計算（倍精度）から天体・カメラの Logical 姿勢へ移す境界だけで使います。デモどうしはコードを共有しないため SolarSystem の複製です。
    /// </summary>
    public static class CosmicScalarConversion{
        /// <summary>倍精度値を固定小数点（Scalar、小数32bit）へ最近接偶数で丸めます。</summary>
        public static bool TryFromDouble(double value,out L.Scalar result){
            result=L.Scalar.Zero;
            if(!TryRaw(value,L.Precision.FractionalBits,out L.IntRaw raw)){return false;}
            result=new L.Scalar(raw);return true;
        }

        /// <summary>倍精度値（|value| &lt; 2）を回転成分（小数126bit）へ最近接偶数で丸めます。</summary>
        public static bool TryRotationFromDouble(double value,out L.RotationScalar result){
            result=default;
            if(!TryRaw(value,L.Precision.RotationFractionalBits,out L.IntRaw raw)){return false;}
            result=new L.RotationScalar(new L.IntRaw128(raw.GetLimb(0),raw.GetLimb(1)));return true;
        }

        /// <summary>固定小数点を倍精度へ最近接偶数で変換します。128bit の値は常に有限の倍精度へ収まります。</summary>
        public static bool TryToDouble(L.Scalar value,out double result){
            result=ToDouble(value.Raw,L.Precision.FractionalBits);return true;
        }

        private static bool TryRaw(double value,int fractionalBits,out L.IntRaw result){
            result=default;
            if(double.IsNaN(value)||double.IsInfinity(value)){return false;}
            if(value==0){result=new L.IntRaw(0,0);return true;}
            long bits=BitConverter.DoubleToInt64Bits(value);
            bool negative=bits<0;
            int biased=(int)((bits>>52)&0x7FF);
            ulong mantissa=(ulong)bits&((1UL<<52)-1);
            int exponent;
            if(biased==0){exponent=-1074;}else{mantissa|=1UL<<52;exponent=biased-1075;}
            int shift=exponent+fractionalBits;
            ulong low,high;
            if(shift>=0){
                // 53bit の仮数を左シフトし、符号 bit を含む 128bit へ収まることを確認します。
                if(shift+53>127){return false;}
                if(shift>=64){low=0;high=mantissa<<(shift-64);}
                else if(shift==0){low=mantissa;high=0;}
                else{low=mantissa<<shift;high=mantissa>>(64-shift);}
            }else{
                int k=-shift;
                if(k>=64){
                    // 仮数は 2^53 未満なので、64bit 以上右へ送ると半量子以下で必ずゼロです。
                    low=0;
                }else{
                    ulong quotient=mantissa>>k,remainder=mantissa&((1UL<<k)-1),half=1UL<<(k-1);
                    if(remainder>half||(remainder==half&&(quotient&1UL)!=0)){quotient++;}
                    low=quotient;
                }
                high=0;
            }
            if(negative){
                low=~low;high=~high;
                low++;if(low==0){high++;}
            }
            result=new L.IntRaw(low,high);
            return true;
        }

        private static double ToDouble(L.IntRaw raw,int fractionalBits){
            ulong low=raw.GetLimb(0),high=raw.GetLimb(1);
            bool negative=(high>>63)!=0;
            if(negative){
                low=~low;high=~high;
                low++;if(low==0){high++;}
            }
            double magnitude;
            if(high==0&&low<(1UL<<53)){
                magnitude=low;
            }else{
                // 上位53bit を取り出し、落とす bit で最近接偶数へ丸めてから2の冪で戻します。
                int top=high!=0?127-LeadingZeros(high):63-LeadingZeros(low);
                int drop=top-52;
                ulong mantissa=ShiftRight(low,high,drop);
                bool halfBit=Bit(low,high,drop-1);
                bool sticky=AnyBelow(low,high,drop-1);
                if(halfBit&&(sticky||(mantissa&1UL)!=0)){mantissa++;}
                magnitude=mantissa*Math.Pow(2,drop);
            }
            double result=magnitude*Math.Pow(2,-fractionalBits);
            return negative?-result:result;
        }

        private static ulong ShiftRight(ulong low,ulong high,int count){
            if(count==0){return low;}
            if(count>=64){return high>>(count-64);}
            return (low>>count)|(high<<(64-count));
        }
        private static bool Bit(ulong low,ulong high,int index){
            if(index<0){return false;}
            if(index>=64){return ((high>>(index-64))&1UL)!=0;}
            return ((low>>index)&1UL)!=0;
        }
        private static bool AnyBelow(ulong low,ulong high,int index){
            if(index<=0){return false;}
            if(index>=64){
                if(low!=0){return true;}
                int count=index-64;
                if(count==0){return false;}
                return (high&((1UL<<count)-1))!=0;
            }
            return (low&((1UL<<index)-1))!=0;
        }
        private static int LeadingZeros(ulong value){
            int count=0;
            for(int bit=63;bit>=0;bit--){
                if(((value>>bit)&1UL)!=0){break;}
                count++;
            }
            return count;
        }
    }
}

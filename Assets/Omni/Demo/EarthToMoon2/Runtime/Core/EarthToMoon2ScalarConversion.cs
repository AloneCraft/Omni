using System;
using L=Omni.Logical;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// 倍精度とLogical Scalar(128bit 2の補数、小数32bit)の相互変換を公開APIだけで行います。
    /// Radial.Runtimeの倍精度変換はinternalでAssembly-CSharpにだけ公開されているため、EarthToMoon2のasmdefから同じ規約
    /// (最近接偶数丸め・非有限と範囲外は失敗)を再現します。一致はEditModeテストでinternal実装と比較して固定します。
    /// 用途は演出計算・表示境界に限り、Logical演算そのものはScalarのまま行います。
    /// </summary>
    public static class EarthToMoon2ScalarConversion{
        private const int FractionalBits=L.Precision.FractionalBits;
        /// <summary>倍精度値を固定小数点へ最近接偶数で丸めます。</summary>
        public static bool TryFromDouble(double value,out L.Scalar result){
            result=L.Scalar.Zero;
            if(double.IsNaN(value)||double.IsInfinity(value)){return false;}
            if(value==0){return true;}
            long bits=BitConverter.DoubleToInt64Bits(value);
            bool negative=bits<0;
            int biased=(int)((bits>>52)&0x7FF);
            ulong mantissa=(ulong)bits&((1UL<<52)-1);
            int exponent;
            if(biased==0){exponent=-1074;}else{mantissa|=1UL<<52;exponent=biased-1075;}
            int shift=exponent+FractionalBits;
            ulong low,high;
            if(shift>=0){
                // 53bitの仮数を左シフトし、符号bitを含む128bitへ収まることを確認します。
                if(shift+53>127){return false;}
                if(shift>=64){low=0;high=mantissa<<(shift-64);}
                else if(shift==0){low=mantissa;high=0;}
                else{low=mantissa<<shift;high=mantissa>>(64-shift);}
            }else{
                int k=-shift;
                if(k>=64){
                    // 仮数は2^53未満なので、64bit以上右へ送ると半量子以下で必ずゼロです。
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
            result=new L.Scalar(new L.IntRaw(low,high));
            return true;
        }

        /// <summary>固定小数点を倍精度へ最近接偶数で変換します。128bitの値は常に有限の倍精度へ収まります。</summary>
        public static bool TryToDouble(L.Scalar value,out double result){
            L.IntRaw raw=value.Raw;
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
                // 上位53bitを取り出し、落とすbitで最近接偶数へ丸めてから2の冪で戻します。
                int top;
                if(high!=0){top=127-LeadingZeros(high);}else{top=63-LeadingZeros(low);}
                int drop=top-52;
                ulong mantissa=ShiftRight(low,high,drop);
                // 落とすbitのうち最上位(半量子)と、それより下の非ゼロ有無を調べます。
                bool halfBit=Bit(low,high,drop-1);
                bool sticky=AnyBelow(low,high,drop-1);
                if(halfBit&&(sticky||(mantissa&1UL)!=0)){mantissa++;}
                magnitude=mantissa*Math.Pow(2,drop);
            }
            result=magnitude*Math.Pow(2,-FractionalBits);
            if(negative){result=-result;}
            return true;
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
            // index未満のbitに1があるかを返します。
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

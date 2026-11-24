using System;
using System.Numerics;

namespace VirtualGeometry.World{
    /// <summary>
    /// 符号付き 128 ビット整数(2 の補数)。<see cref="PlanetSharedVertexKey"/> の格子座標専用。
    /// 境界頂点のキーは Cell・境界点ごとに作るので、System.Numerics.BigInteger のヒープ確保(1 回の Create で約 22 回)を避けるために使う。
    /// 値の幅: 格子の分母 2^shift は shift が FractionalBits-2 = 94 以下、各成分は 2^96.3 未満で、128 ビットに余裕で収まる。
    /// 演算は桁あふれを検出しない(この範囲に収まることを呼び出し側が保証する)。
    /// </summary>
    internal readonly struct PlanetLatticeInt:IEquatable<PlanetLatticeInt>{
        internal readonly ulong Low;
        internal readonly long High;
        internal PlanetLatticeInt(long high,ulong low){High=high;Low=low;}
        internal static PlanetLatticeInt FromCoordinate(in PlanetCellCoordinate coordinate)=>new PlanetLatticeInt(coordinate.High,coordinate.Low);
        internal static PlanetLatticeInt FromInt(int value)=>new PlanetLatticeInt(value<0?-1L:0L,unchecked((ulong)(long)value));
        /// <summary>2^shift(0 以上 126 以下)。</summary>
        internal static PlanetLatticeInt PowerOfTwo(int shift){
            if(shift<0||shift>126){throw new ArgumentOutOfRangeException(nameof(shift));}
            return shift<64?new PlanetLatticeInt(0,1UL<<shift):new PlanetLatticeInt(1L<<(shift-64),0);
        }
        internal bool IsEven=>(Low&1UL)==0;
        internal PlanetLatticeInt ShiftLeft(int count){
            if(count==0){return this;}
            if(count>=64){return new PlanetLatticeInt(unchecked((long)(Low<<(count-64))),0);}
            return new PlanetLatticeInt(unchecked((High<<count)|(long)(Low>>(64-count))),Low<<count);
        }
        /// <summary>1 ビット右へ算術シフトする(負の値は符号を保つ)。</summary>
        internal PlanetLatticeInt ShiftRightOne()=>new PlanetLatticeInt(High>>1,unchecked((Low>>1)|((ulong)High<<63)));
        internal static PlanetLatticeInt Add(in PlanetLatticeInt a,in PlanetLatticeInt b){
            ulong low=unchecked(a.Low+b.Low);long carry=low<a.Low?1L:0L;
            return new PlanetLatticeInt(unchecked(a.High+b.High+carry),low);
        }
        internal PlanetLatticeInt Negate(){
            ulong low=unchecked(~Low+1UL);return new PlanetLatticeInt(unchecked(~High+(low==0?1L:0L)),low);
        }
        /// <summary>sign は -1、0、1 のどれか(法線・軸の成分)。</summary>
        internal PlanetLatticeInt Times(int sign){
            if(sign==0){return default;}
            if(sign==1){return this;}
            if(sign==-1){return Negate();}
            throw new ArgumentOutOfRangeException(nameof(sign));
        }
        public bool Equals(PlanetLatticeInt other)=>Low==other.Low&&High==other.High;
        public override bool Equals(object obj)=>obj is PlanetLatticeInt other&&Equals(other);
        public override int GetHashCode()=>HashCode.Combine(Low,High);
        /// <summary>BigInteger へ(同じ値・割り当てあり)。方向の計算など、毎フレームではない所だけが使う。</summary>
        internal BigInteger ToBigInteger()=>(new BigInteger(High)<<64)|Low;
        /// <summary>
        /// 絶対値が 2^53 以下なら、丸めなしで正確な double にする(BigInteger からの変換と同じ値)。
        /// それより大きいときは false(呼び出し側が BigInteger へ戻す)。
        /// </summary>
        internal bool TryToExactDouble(out double value){
            const long limit=1L<<53;
            if(High==0&&Low<=(ulong)limit){value=(double)Low;return true;}
            if(High==-1&&unchecked((long)Low)<0){long signed=unchecked((long)Low);if(signed>=-limit){value=signed;return true;}}
            value=0;return false;
        }
        /// <summary>BigInteger.ToByteArray() と同じ、最小長のリトルエンディアン 2 の補数を書く(buffer は 16 バイト以上)。</summary>
        internal int WriteMinimalBytes(Span<byte> buffer){
            for(int i=0;i<8;i++){buffer[i]=unchecked((byte)(Low>>(8*i)));buffer[8+i]=unchecked((byte)((ulong)High>>(8*i)));}
            int length=16;
            while(length>1){
                byte top=buffer[length-1],next=buffer[length-2];
                if((top==0&&(next&0x80)==0)||(top==0xFF&&(next&0x80)!=0)){length--;}else{break;}
            }
            return length;
        }
    }
}

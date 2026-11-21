using System.Runtime.CompilerServices;

namespace PcgWfc{
    /// <summary>
    /// 順番に依存しない「数え上げ式」の乱数。入力の組(生成の版、種、区画、部品の番号、通し番号など)から、直接 64 bit の値を出す。
    /// 前の値から次を作る乱数は使わない(作る順番やスレッドで結果が変わるため)。
    /// この計算を変えると、すべての世界が変わる。変えるときは、生成の版を上げる運用と、固定値のテスト(PcgHashTests)の更新を同時に行う。
    /// </summary>
    public static class PcgHash{
        /// <summary>SplitMix64 の仕上げの混ぜ。1 つの 64 bit の値を、偏りなく散らす。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Mix(ulong z){
            z+=0x9E3779B97F4A7C15UL;
            z=(z^(z>>30))*0xBF58476D1CE4E5B9UL;
            z=(z^(z>>27))*0x94D049BB133111EBUL;
            return z^(z>>31);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Combine(ulong state,ulong value)=>Mix(state^Mix(value));

        public static ulong Hash(ulong a,ulong b)=>Combine(Mix(a),b);
        public static ulong Hash(ulong a,ulong b,ulong c)=>Combine(Hash(a,b),c);
        public static ulong Hash(ulong a,ulong b,ulong c,ulong d)=>Combine(Hash(a,b,c),d);
        public static ulong Hash(ulong a,ulong b,ulong c,ulong d,ulong e)=>Combine(Hash(a,b,c,d),e);
        public static ulong Hash(ulong a,ulong b,ulong c,ulong d,ulong e,ulong f)=>Combine(Hash(a,b,c,d,e),f);

        /// <summary>符号付きの整数を、ハッシュの入力に使う形へ(ビットをそのまま)。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Bits(long value)=>unchecked((ulong)value);

        /// <summary>上位 24 bit から、0 以上 1 未満の float(連続の値の微調整だけに使う。構造の判断には使わない)。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Unit(ulong hash)=>(hash>>40)*(1.0f/16777216.0f);

        /// <summary>0 以上 count 未満の整数(構造の判断に使う)。count は 1 以上。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Below(ulong hash,int count)=>(int)((hash>>32)*(ulong)count>>32);
    }
}

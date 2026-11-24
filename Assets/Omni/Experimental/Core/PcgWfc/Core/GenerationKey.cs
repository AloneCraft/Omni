using System;

namespace PcgWfc{
    /// <summary>
    /// 世界を決める鍵。Version(生成の版)と Seed(種)が同じなら、どの順番・どのスレッドで作っても同じ結果になる。
    /// 算法を直したときは、使う側が Version を上げたときだけ結果が変わる(上げなければ、古い版の結果を保つ責任は算法を直す側にある)。
    /// </summary>
    public readonly struct GenerationKey:IEquatable<GenerationKey>{
        public readonly uint Version;
        public readonly ulong Seed;
        public GenerationKey(uint version,ulong seed){Version=version;Seed=seed;}
        /// <summary>この鍵と部品の番号から作る、部品ごとの乱数の起点。</summary>
        public ulong NodeState(uint nodeId)=>PcgHash.Hash(Version,Seed,nodeId);
        public bool Equals(GenerationKey other)=>Version==other.Version&&Seed==other.Seed;
        public override bool Equals(object obj)=>obj is GenerationKey other&&Equals(other);
        public override int GetHashCode()=>HashCode.Combine(Version,Seed);
        public override string ToString()=>$"v{Version}/seed{Seed}";
    }
}

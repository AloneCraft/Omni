using System;
using Unity.Mathematics;

namespace PcgWfc{
    /// <summary>
    /// 区画の ID。中身(A、B、C、Space)の意味は「配置の型」が決める。共通部は意味を知らない。
    /// 例: 直交の格子(<see cref="GridLayout2D"/>)は A=x、B=z の区画の番号。球面の配置なら Space=面、A・B=面の中の位置、のように使える。
    /// Level は細かさの段(1 つ深いと区画の辺が半分)。
    /// </summary>
    public readonly struct RegionId:IEquatable<RegionId>{
        public readonly long A,B,C;
        public readonly int Space,Level;
        public RegionId(int space,int level,long a,long b,long c){Space=space;Level=level;A=a;B=b;C=c;}
        /// <summary>この区画の、ハッシュの入力に使う値(区画ごとの種に混ぜる)。</summary>
        public ulong Key=>PcgHash.Hash(PcgHash.Bits(A),PcgHash.Bits(B),PcgHash.Bits(C),(ulong)(uint)Space,(ulong)(uint)Level);
        public bool Equals(RegionId other)=>A==other.A&&B==other.B&&C==other.C&&Space==other.Space&&Level==other.Level;
        public override bool Equals(object obj)=>obj is RegionId other&&Equals(other);
        public override int GetHashCode()=>HashCode.Combine(A,B,C,Space,Level);
        public override string ToString()=>$"L{Level}/s{Space}/({A},{B},{C})";
    }

    /// <summary>区画の範囲(配置の空間の座標、min 以上 max 未満)。</summary>
    public readonly struct RegionBounds{
        public readonly double3 Min,Max;
        public RegionBounds(double3 min,double3 max){
            if(!(max.x>=min.x&&max.y>=min.y&&max.z>=min.z)){throw new ArgumentException("max は min 以上にします。");}
            Min=min;Max=max;
        }
        public double3 Size=>Max-Min;
    }

    /// <summary>
    /// 直交の格子(XZ 平面)の配置の型。段 0 の区画の辺が <see cref="CellSize"/>、段が 1 つ深いと半分。
    /// 区画の範囲は整数の番号 × 辺の長さで求めるので、隣り合う区画の境目の値は、両側で必ず同じになる。
    /// </summary>
    public readonly struct GridLayout2D{
        public const int SpaceId=0;
        public readonly double CellSize;
        public GridLayout2D(double cellSize){
            if(!(cellSize>0)||double.IsInfinity(cellSize)){throw new ArgumentOutOfRangeException(nameof(cellSize));}
            CellSize=cellSize;
        }
        /// <summary>段 level の区画の辺。2 のべき乗を指数のビットで直接作るので、誤差が無い。</summary>
        public double RegionSize(int level){
            if(level<-1000||level>1000){throw new ArgumentOutOfRangeException(nameof(level));}
            return CellSize*BitConverter.Int64BitsToDouble((long)(1023-level)<<52);
        }
        public RegionId Region(int level,long x,long z)=>new RegionId(SpaceId,level,x,z,0);
        public RegionId RegionAt(int level,double x,double z){
            double size=RegionSize(level);
            return Region(level,(long)math.floor(x/size),(long)math.floor(z/size));
        }
        public RegionBounds Bounds(in RegionId id){
            if(id.Space!=SpaceId){throw new ArgumentException("この配置の区画ではありません: "+id);}
            double size=RegionSize(id.Level);
            return new RegionBounds(new double3(id.A*size,0,id.B*size),new double3((id.A+1)*size,0,(id.B+1)*size));
        }
        public RegionId Parent(in RegionId id)=>Region(id.Level-1,FloorDiv2(id.A),FloorDiv2(id.B));
        /// <summary>子の区画(index は 0〜3、x が下位 bit)。</summary>
        public RegionId Child(in RegionId id,int index)=>Region(id.Level+1,id.A*2+(index&1),id.B*2+((index>>1)&1));
        private static long FloorDiv2(long value)=>value>>1;
    }
}

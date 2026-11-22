using System;
using Unity.Mathematics;

namespace PcgWfc{
    /// <summary>
    /// 直交の格子(3 次元)の配置の型。分割数 0 の区画の辺が <see cref="CellSize"/>、分割数が 1 増えると半分。
    /// 区画の ID は A=x、B=y、C=z の番号。区画の範囲は整数の番号 × 辺の長さで求めるので、隣り合う区画の境目の値は両側で必ず同じになる。
    /// 子の番号(0〜7)は、x が bit 0、y が bit 1、z が bit 2。
    /// </summary>
    public readonly struct GridLayout3D{
        public const int SpaceId=1;
        public readonly double CellSize;
        public GridLayout3D(double cellSize){
            if(!(cellSize>0)||double.IsInfinity(cellSize)){throw new ArgumentOutOfRangeException(nameof(cellSize));}
            CellSize=cellSize;
        }
        /// <summary>分割数 level の区画の辺。2 のべき乗を指数のビットで直接作るので、誤差が無い。</summary>
        public double RegionSize(int level){
            if(level<-1000||level>1000){throw new ArgumentOutOfRangeException(nameof(level));}
            return CellSize*BitConverter.Int64BitsToDouble((long)(1023-level)<<52);
        }
        public RegionId Region(int level,long x,long y,long z)=>new RegionId(SpaceId,level,x,y,z);
        public RegionId RegionAt(int level,double3 position){
            double size=RegionSize(level);
            return Region(level,(long)math.floor(position.x/size),(long)math.floor(position.y/size),(long)math.floor(position.z/size));
        }
        public RegionBounds Bounds(in RegionId id){
            Check(id);
            double size=RegionSize(id.Level);
            return new RegionBounds(new double3(id.A*size,id.B*size,id.C*size),new double3((id.A+1)*size,(id.B+1)*size,(id.C+1)*size));
        }
        public double3 Center(in RegionId id){
            Check(id);
            double size=RegionSize(id.Level);
            return new double3((id.A+0.5)*size,(id.B+0.5)*size,(id.C+0.5)*size);
        }
        /// <summary>親の区画。番号の右シフトは負の番号でも切り捨て(床)になる。</summary>
        public RegionId Parent(in RegionId id){Check(id);return Region(id.Level-1,id.A>>1,id.B>>1,id.C>>1);}
        /// <summary>子の区画(index は 0〜7)。</summary>
        public RegionId Child(in RegionId id,int index){
            Check(id);
            if((uint)index>7u){throw new ArgumentOutOfRangeException(nameof(index));}
            return Region(id.Level+1,id.A*2+(index&1),id.B*2+((index>>1)&1),id.C*2+((index>>2)&1));
        }
        /// <summary>親から見た自分の子の番号(0〜7)。</summary>
        public static int ChildIndex(in RegionId id)=>(int)((id.A&1)|((id.B&1)<<1)|((id.C&1)<<2));
        private static void Check(in RegionId id){
            if(id.Space!=SpaceId){throw new ArgumentException("この配置の区画ではありません: "+id);}
        }
    }
}

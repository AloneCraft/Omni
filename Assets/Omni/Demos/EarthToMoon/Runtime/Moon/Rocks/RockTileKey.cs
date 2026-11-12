using System;
using global::VirtualGeometry.World;

namespace Omni.EarthToMoon{
    /// <summary>岩を置く Cube-sphere の固定区画(面・階層・階層内座標)。旧 PlanetSurface の SurfaceTileKey と同じ規則です。</summary>
    public readonly struct RockTileKey:IEquatable<RockTileKey>{
        public RockTileKey(int face,int level,int x,int y){
            this.Face=face;this.Level=level;this.X=x;this.Y=y;
        }

        /// <summary>Cube-sphere の面番号(0〜5)。</summary>
        public int Face{get;}
        /// <summary>四分木の階層。</summary>
        public int Level{get;}
        /// <summary>階層内の横の座標。</summary>
        public int X{get;}
        /// <summary>階層内の縦の座標。</summary>
        public int Y{get;}

        /// <summary>指定した子の象限のキー。</summary>
        public RockTileKey Child(int childX,int childY)=>new RockTileKey(this.Face,this.Level+1,this.X*2+childX,this.Y*2+childY);

        public bool Equals(RockTileKey other)=>this.Face==other.Face&&this.Level==other.Level&&this.X==other.X&&this.Y==other.Y;
        public override bool Equals(object obj)=>obj is RockTileKey other&&this.Equals(other);
        public override int GetHashCode()=>HashCode.Combine(this.Face,this.Level,this.X,this.Y);
        public override string ToString()=>$"F{this.Face}/L{this.Level}/{this.X}/{this.Y}";
    }

    /// <summary>岩の区画の、float に丸める前の Cube-sphere 座標(旧 PlanetSurface の SurfaceGeometry と同じ規則)。</summary>
    public static class RockCubeGeometry{
        /// <summary>面内の [-1, 1] の座標を、天体のローカル座標の倍精度の単位方向へ変換します。</summary>
        public static PlanetDouble3 CubeDirection(int face,double a,double b){
            PlanetDouble3 value=face switch{
                0=>new PlanetDouble3(a,1,b),
                1=>new PlanetDouble3(a,-1,b),
                2=>new PlanetDouble3(1,a,b),
                3=>new PlanetDouble3(-1,a,b),
                4=>new PlanetDouble3(a,b,1),
                5=>new PlanetDouble3(a,b,-1),
                _=>throw new ArgumentOutOfRangeException(nameof(face))
            };
            return value.Normalized;
        }
    }
}

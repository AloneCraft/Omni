using System;
using Unity.Mathematics;
using VirtualGeometry.World;

namespace VirtualGeometry.Omni{
    /// <summary>比較デモの 4 枚の面。象限は、VG(−x,−z)、Standard10Km(+x,−z)、Standard100Km(−x,+z)、Standard1000Km(+x,+z)。</summary>
    public enum ScaleComparisonFace{Vg=0,Standard10Km=1,Standard100Km=2,Standard1000Km=3}

    /// <summary>
    /// 比較デモの配置。4 枚の平面を y=0 に置き、4 つの角を原点(x=0, z=0)で接する。各面は原点から外側へ広がる。
    /// 大きさは名前どおり: Standard10Km = 10 km、Standard100Km = 100 km、Standard1000Km = 1000 km、VG = 1000 km。
    /// 10 m の基準の面に倍率 N を掛けて大きさを作る(Standard は 1 枚を N 倍、VG は一辺を N 倍して <see cref="PlanarTerrainSource"/> に渡す)。
    /// 倍率 N は、この構造体の値で変えられる。
    /// </summary>
    [Serializable]
    public struct ScaleComparisonLayout{
        /// <summary>面の数。</summary>
        public const int FaceCount=4;
        /// <summary>基準の面の一辺(m)。Unity の標準 Plane と同じ 10 m。</summary>
        public double BaseMeters;
        /// <summary>Standard10Km の倍率 N(大きさ = <see cref="BaseMeters"/> × N)。</summary>
        public double ScaleStandard10Km;
        /// <summary>Standard100Km の倍率 N。</summary>
        public double ScaleStandard100Km;
        /// <summary>Standard1000Km の倍率 N。</summary>
        public double ScaleStandard1000Km;
        /// <summary>VG の倍率 N(一辺 = <see cref="BaseMeters"/> × N)。</summary>
        public double ScaleVg;

        /// <summary>VG の Cell の目標の大きさ(m)。最大階層は、Cell がこれ以下になる最小の階層(自動)。</summary>
        public const double TargetCellMeters=10;

        /// <summary>既定: 10 m の基準、Standard10Km = 10^3、Standard100Km = 10^4、Standard1000Km = 10^5、VG = 10^5(一辺 1000 km)。</summary>
        public static ScaleComparisonLayout Default=>new ScaleComparisonLayout{BaseMeters=10,ScaleStandard10Km=1e3,ScaleStandard100Km=1e4,ScaleStandard1000Km=1e5,ScaleVg=1e5};

        /// <summary>サッカーボールの半径(m)。</summary>
        public const double BallRadius=0.11;

        /// <summary>象限の符号 (sx, sz)。VG(−,−)、Standard10Km(+,−)、Standard100Km(−,+)、Standard1000Km(+,+)。</summary>
        public static double2 Quadrant(ScaleComparisonFace face){
            switch(face){
                case ScaleComparisonFace.Vg:return new double2(-1,-1);
                case ScaleComparisonFace.Standard10Km:return new double2(1,-1);
                case ScaleComparisonFace.Standard100Km:return new double2(-1,1);
                default:return new double2(1,1);
            }
        }

        /// <summary>
        /// 位置 (x, z) の下にある面(象限で決める。面の広がりは見ない)。x=0 または z=0 の境界の上では、boundary を返す。
        /// </summary>
        public static ScaleComparisonFace FaceAt(double x,double z,ScaleComparisonFace boundary){
            if(x==0||z==0){return boundary;}
            for(int f=0;f<FaceCount;f++){
                double2 quadrant=Quadrant((ScaleComparisonFace)f);
                if(Math.Sign(x)==quadrant.x&&Math.Sign(z)==quadrant.y){return (ScaleComparisonFace)f;}
            }
            return boundary;
        }

        /// <summary>面の一辺(m)。</summary>
        public double FaceSize(ScaleComparisonFace face){
            switch(face){
                case ScaleComparisonFace.Vg:return this.BaseMeters*this.ScaleVg;
                case ScaleComparisonFace.Standard10Km:return this.BaseMeters*this.ScaleStandard10Km;
                case ScaleComparisonFace.Standard100Km:return this.BaseMeters*this.ScaleStandard100Km;
                default:return this.BaseMeters*this.ScaleStandard1000Km;
            }
        }

        /// <summary>
        /// Standard の面の倍率 N(Unity の Plane の mesh を、Logical の倍率と物体空間の grid の倍率に使う)。VG では使わない(0 を返す)。
        /// </summary>
        public double StandardScale(ScaleComparisonFace face){
            switch(face){
                case ScaleComparisonFace.Standard10Km:return this.ScaleStandard10Km;
                case ScaleComparisonFace.Standard100Km:return this.ScaleStandard100Km;
                case ScaleComparisonFace.Standard1000Km:return this.ScaleStandard1000Km;
                default:return 0;
            }
        }

        /// <summary>面の中心(Logical の位置、y = 0)。角が原点に接するように、象限の側へ一辺の半分ずらす。</summary>
        public double3 FaceCenter(ScaleComparisonFace face){
            double2 q=Quadrant(face);
            double half=this.FaceSize(face)*0.5;
            return new double3(q.x*half,0,q.y*half);
        }

        /// <summary>
        /// 面の、原点に近い角の物体座標(mesh の座標系。±BaseMeters/2 の範囲)。
        /// Standard は、物体座標 p の点が世界の 中心 + p × N にあるので、原点の角は p = −q × BaseMeters/2(N によらない)。
        /// 格子の原点(RadialScaledPlane の _GridOriginOS)に使う。
        /// </summary>
        public double3 CornerInObject(ScaleComparisonFace face){
            double2 q=Quadrant(face);
            double half=this.BaseMeters*0.5;
            return new double3(-q.x*half,0,-q.y*half);
        }

        /// <summary>VG の Cell の最大階層: 一辺 ÷ 2^階層 が <see cref="TargetCellMeters"/> 以下になる最小の階層(自動)。</summary>
        public int VgMaximumLevel{
            get{
                double ratio=this.FaceSize(ScaleComparisonFace.Vg)/TargetCellMeters;
                int level=(int)Math.Ceiling(Math.Log(ratio,2));
                return Math.Max(0,Math.Min(PlanetLayerSource.GpuMaximumLevel,level));
            }
        }
    }
}

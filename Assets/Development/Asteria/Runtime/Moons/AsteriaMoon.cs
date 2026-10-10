using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>
    /// 衛星 1 つの寸法と軌道（寸法表 moons）。円軌道で、惑星の赤道に対する傾き i、昇交点の経度 Ω、元期の位相を持ちます。
    /// 軌道の向きはリングと同じ約束です: 面の法線は配置の座標で (sin i sin Ω, −sin i cos Ω, cos i)、位相 0 は昇交点（経度 Ω の赤道）。
    /// 天体の番号（地表のシェーダーの _AsteriaBody）は寸法表の順に 1, 2, …（0 は惑星）。
    /// </summary>
    public sealed class AsteriaMoon{
        public readonly string Id,Name;
        public readonly int Body;
        public readonly double Radius,SemiMajorAxis,PeriodSeconds,InclinationDeg,AscendingNodeDeg,PhaseAtEpochDeg;
        public readonly AsteriaNode Terrain;

        public AsteriaMoon(AsteriaNode node,int body){
            if(node==null){throw new ArgumentNullException(nameof(node));}
            this.Id=node.Text("id");
            this.Name=node.Text("name");
            this.Body=body;
            this.Radius=node.Number("radius");
            this.SemiMajorAxis=node.Number("semiMajorAxis");
            this.PeriodSeconds=node.Number("periodDays")*86400;
            this.InclinationDeg=node.Number("inclinationDeg");
            this.AscendingNodeDeg=node.Number("ascendingNodeDeg");
            this.PhaseAtEpochDeg=node.Number("phaseAtEpochDeg");
            this.Terrain=node.Child("terrain");
        }

        /// <summary>元期から t 秒後の位置（天体座標 = Logical ワールド、惑星の中心から、m）。</summary>
        public void Position(double t,out double x,out double y,out double z){
            double i=this.InclinationDeg*(Math.PI/180),o=this.AscendingNodeDeg*(Math.PI/180);
            double theta=(this.PhaseAtEpochDeg+360.0*t/this.PeriodSeconds)*(Math.PI/180);
            // 配置の座標: 昇交点の向き n と、軌道の面で 90° 先の向き m = h × n
            double nx=Math.Cos(o),ny=Math.Sin(o),nz=0;
            double mx=-Math.Cos(i)*Math.Sin(o),my=Math.Cos(i)*Math.Cos(o),mz=Math.Sin(i);
            double c=Math.Cos(theta),s=Math.Sin(theta);
            AsteriaFrames.LayoutToBody((nx*c+mx*s)*this.SemiMajorAxis,(ny*c+my*s)*this.SemiMajorAxis,(nz*c+mz*s)*this.SemiMajorAxis,out x,out y,out z);
        }

        /// <summary>寸法表の衛星の一覧（天体の番号は 1 から）。</summary>
        public static AsteriaMoon[] Read(AsteriaWorld world){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            var moons=new List<AsteriaMoon>();
            IReadOnlyList<AsteriaNode> nodes=world.Root.Children("moons");
            for(int k=0;k<nodes.Count;k++){moons.Add(new AsteriaMoon(nodes[k],k+1));}
            return moons.ToArray();
        }
    }

    /// <summary>
    /// 衛星の地形の規則（高さ源 AsteriaMoonHeightSource と地表のシェーダー AsteriaMoonShading.hlsl が同じ式・同じ値を使う）。
    /// イシュア: 稜線ノイズの裂谷の網目（間隔は寸法表の riftSpacing）と極冠。ノクティス: ハッシュで置いた衝突盆地と、最大の盆地の底の採掘の段丘。
    /// 方向は衛星の中心からの単位ベクトル（天体座標。衛星は M2 では自転させない）。
    /// </summary>
    public sealed class AsteriaMoonTerrain{
        /// <summary>ノクティスの衝突盆地の数（シェーダーの配列の大きさと同じ）。</summary>
        public const int BasinCount=6;
        public readonly AsteriaMoon Moon;
        public readonly uint Seed;
        public readonly bool Icy;
        // イシュア
        public readonly double RiftFrequency,RiftWidthMin,RiftWidthMax,RiftDepthMin,RiftDepthMax,PolarCapLatitudeDeg;
        // ノクティス
        public readonly double BasinDepth,BasinRimHeight,PitRadius,PitDepth,BenchHeight,BenchWidth;
        private readonly double[] basinX=new double[BasinCount],basinY=new double[BasinCount],basinZ=new double[BasinCount],basinRadius=new double[BasinCount];

        public AsteriaMoonTerrain(AsteriaMoon moon,uint worldSeed){
            this.Moon=moon??throw new ArgumentNullException(nameof(moon));
            this.Seed=worldSeed^(0x9E37u*(uint)moon.Body);
            AsteriaNode t=moon.Terrain;
            this.Icy=t.TryNumber("riftSpacing",out double spacing);
            if(this.Icy){
                // 稜線ノイズの格子の間隔が裂谷の間隔になるよう、周波数を衛星の半径 / 間隔にします。
                this.RiftFrequency=moon.Radius/spacing;
                double[] width=t.Numbers("riftWidth"),depth=t.Numbers("riftDepth");
                this.RiftWidthMin=width[0];this.RiftWidthMax=width[1];
                this.RiftDepthMin=depth[0];this.RiftDepthMax=depth[1];
                this.PolarCapLatitudeDeg=t.Number("polarCapLatitudeDeg");
                return;
            }
            double[] diameter=t.Numbers("basinDiameter");
            this.BasinDepth=t.Number("basinDepth");
            this.BasinRimHeight=t.Number("basinRimHeight");
            AsteriaNode pit=t.Child("miningPit");
            this.PitRadius=pit.Number("diameter")*0.5;
            this.PitDepth=pit.Number("depth");
            this.BenchHeight=pit.Number("benchHeight");
            this.BenchWidth=pit.Number("benchWidth");
            for(int k=0;k<BasinCount;k++){
                // 球面に一様な中心（ハッシュ）と、対数一様な直径。0 番が最大（採掘の段丘を置く）。
                double u=AsteriaHash.Unit(AsteriaHash.Hash4((uint)k,1u,this.Seed,0xBA5u));
                double v=AsteriaHash.Unit(AsteriaHash.Hash4((uint)k,2u,this.Seed,0xBA5u));
                double z=2*u-1,phi=2*Math.PI*v,r=Math.Sqrt(Math.Max(0,1-z*z));
                this.basinX[k]=r*Math.Cos(phi);this.basinY[k]=r*Math.Sin(phi);this.basinZ[k]=z;
                double w=k==0?1.0:AsteriaHash.Unit(AsteriaHash.Hash4((uint)k,3u,this.Seed,0xBA5u));
                this.basinRadius[k]=0.5*diameter[0]*Math.Pow(diameter[1]/diameter[0],w);
            }
        }

        /// <summary>ノクティスの衝突盆地 k の中心（単位方向）と半径（m）。</summary>
        public void Basin(int k,out double x,out double y,out double z,out double radius){x=this.basinX[k];y=this.basinY[k];z=this.basinZ[k];radius=this.basinRadius[k];}

        /// <summary>イシュアの裂谷の深さの割合（0..1、1 が谷底）。edge は谷の縁のぼかしの幅（稜線ノイズの値の単位）。</summary>
        public double Rift(double x,double y,double z,double edge){
            double ridge=1-Math.Abs(2*AsteriaNoise.Fbm(x,y,z,this.RiftFrequency,3,this.Seed^0x51Fu)-1);
            double widthNoise=AsteriaNoise.Fbm(x,y,z,2.0,2,this.Seed^0x51Eu);
            double width=this.RiftWidthMin+(this.RiftWidthMax-this.RiftWidthMin)*widthNoise;
            // 稜線ノイズの 1 - ridge はおよそ「谷の中心線からの距離 / 格子の間隔」に比例します。
            double threshold=1-width/(this.Moon.Radius/this.RiftFrequency)*0.5;
            return SmoothStep(threshold-edge,threshold+edge*0.5,ridge);
        }

        /// <summary>イシュアの裂谷の深さ（m、場所で 1〜3 km）。</summary>
        public double RiftDepth(double x,double y,double z){
            return this.RiftDepthMin+(this.RiftDepthMax-this.RiftDepthMin)*AsteriaNoise.Fbm(x,y,z,1.5,2,this.Seed^0x51Du);
        }

        private static double SmoothStep(double e0,double e1,double x){
            double t=Math.Clamp((x-e0)/(e1-e0),0,1);
            return t*t*(3-2*t);
        }
    }
}

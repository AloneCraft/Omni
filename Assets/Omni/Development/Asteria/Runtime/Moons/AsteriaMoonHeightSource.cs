using System;
using global::VirtualGeometry.World;

namespace Omni.Asteria{
    /// <summary>
    /// 衛星の地形の高さ（基準半径からのメートル）。VG の地形（汎用メッシュ VG(PlanetMeshGeometrySource と VirtualGeometryGeometryRenderer)）の高さの供給元として渡し、描画と接地が同じ正本を使います。
    /// 規則は AsteriaMoonTerrain（地表のシェーダー AsteriaMoonShading.hlsl と同じ式）。細かい形はメッシュの間隔より小さいとき均します（帯域制限）。
    /// 方向は衛星の中心からの単位ベクトル（天体座標）。
    /// </summary>
    public sealed class AsteriaMoonHeightSource:IThreadSafePlanetHeightProvider{
        private readonly AsteriaMoonTerrain terrain;

        public AsteriaMoonHeightSource(AsteriaMoonTerrain terrain){
            this.terrain=terrain??throw new ArgumentNullException(nameof(terrain));
        }

        /// <summary>高さの上限（m）。ノクティスの最大の盆地の底の採掘の段丘で、起伏 1.5 km + 盆地 4 km + 段丘 1.5 km ≒ 7 km の深さになります。</summary>
        public double MaximumAbsoluteHeightMeters=>9000;

        /// <summary>最も細かい値（網目の間隔 0）の高さ（m）。</summary>
        public double SampleHeightMeters(double unitX,double unitY,double unitZ)=>this.SampleHeightMeters(unitX,unitY,unitZ,0);

        /// <summary>天体座標の方向（長さは問わない）の高さ（m）。spacingMeters はメッシュの間隔（0 は最も細かい値）。状態を持たないので、複数のスレッドから同時に呼べます。</summary>
        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double length=Math.Sqrt(unitX*unitX+unitY*unitY+unitZ*unitZ);
            double x=unitX/length,y=unitY/length,z=unitZ/length;
            AsteriaMoonTerrain t=this.terrain;
            double h=1500*(2*AsteriaNoise.Fbm(x,y,z,3.0,4,t.Seed^0xB01u)-1);
            if(t.Icy){
                // 裂谷: 谷の幅に比べてメッシュの間隔が粗いほど浅く、縁をぼかします。
                double edge=Math.Max(0.004,spacingMeters/(t.Moon.Radius/t.RiftFrequency)*0.5);
                double visible=Math.Clamp(1-spacingMeters/(2*t.RiftWidthMin),0,1);
                h-=t.RiftDepth(x,y,z)*t.Rift(x,y,z,edge)*visible;
                return h;
            }
            double r=t.Moon.Radius;
            for(int k=0;k<AsteriaMoonTerrain.BasinCount;k++){
                t.Basin(k,out double bx,out double by,out double bz,out double radius);
                double s=Math.Acos(Math.Clamp(x*bx+y*by+z*bz,-1,1))*r/radius;
                if(s<1){h-=t.BasinDepth*(1-s*s);}
                double rim=(s-1)/0.15;
                h+=t.BasinRimHeight*Math.Exp(-rim*rim);
                if(k==0){
                    // 採掘の段丘: 盆地の底の中央の、段の高さと幅がそろった逆円錐。段が間隔より細かいときは斜面のまま。
                    double d=s*radius;
                    if(d<t.PitRadius){
                        double depth=t.PitDepth*(1-d/t.PitRadius);
                        double steps=Math.Clamp(1-spacingMeters/(0.5*t.BenchWidth),0,1);
                        double stepped=Math.Floor(depth/t.BenchHeight)*t.BenchHeight;
                        h-=depth+(stepped-depth)*steps;
                    }
                }
            }
            return h;
        }
    }
}

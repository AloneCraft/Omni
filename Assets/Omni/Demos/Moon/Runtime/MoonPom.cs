using System;
using Unity.Mathematics;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon{
    /// <summary>
    /// 地面の POM の座標系。高さテクスチャの座標 w は、着地点(<see cref="MoonDefinition.PomChartLatitudeDegrees"/>・<see cref="MoonDefinition.PomChartLongitudeDegrees"/>)の対蹠点から見た
    /// 立体射影(等角、局所の縮尺が全方向で同じ)に比例させる: w = K·(d·東, d·北) / (1 + d·A)(d = 月面の単位方向、A = 着地点の方向、K = 2R/周期)。
    /// 等角なので、地面のどの点でも、テクスチャの 1 周期が全方向で同じ長さになる(立方体の面の座標は縮尺が方向で 3 割ほど違い、斜めにずれて、足元の模様が一方向に伸びた)。
    /// 縮尺は着地点で 1 周期 = <see cref="MoonDefinition.PomPeriodMeters"/> m に合わせ、離れるほど滑らかにずれる(周期は 100 km で 0.1 %、40° 離れて 0.88 倍)。対蹠点だけが特異点(POM は無効)。
    /// 頂点の UV は面の座標を float で持つので、深い階層では 0.16 m 刻みに量子化されて使えない。そこで Cell の原点の w を double で求め、wrap した値(phase)を渡し、
    /// Cell の中は原点からの相対位置(物体空間、mm の精度)を、地面に沿った双対基底(dualU/dualV)で w の差にする。隣の Cell は同じ写像から出るので、境界で w が連続する
    /// (立方体の辺をまたいでも連続する。写像が面に依らないため)。基準点を決める必要がなく、月のどこでも同じ式で動く。
    /// </summary>
    public static class MoonPomMapping{
        private static readonly double3 Anchor=MoonTourMath.Direction(MoonDefinition.PomChartLatitudeDegrees,MoonDefinition.PomChartLongitudeDegrees);
        private static readonly double3 East,North;

        static MoonPomMapping(){
            MoonTourMath.LocalFrame(Anchor,out East,out North);
        }

        /// <summary>
        /// 単位方向 direction の w(wrap 前、double)。対蹠点の近く(特異点)は false。
        /// </summary>
        public static bool TryChart(double3 direction,double periodMeters,out double wu,out double wv){
            wu=0;wv=0;
            double g=1.0+math.dot(direction,Anchor);
            if(!(g>1e-6)||!(periodMeters>0)){return false;}
            double k=2.0*MoonDefinition.RadiusMeters/periodMeters;
            wu=k*math.dot(direction,East)/g;wv=k*math.dot(direction,North)/g;
            return true;
        }

        /// <summary>
        /// key の Cell の POM の座標系を求める。phase = 原点の w を 1 で wrap した値。dualU/dualV = (地面に沿った変位 Δ[m]) · dual / (Cell の原点までの距離[m]) が w の差になるベクトル
        /// (単位球面での値。shader が _PlanetCellUp.w で割る)。階層が深すぎる Cell、対蹠点の近くは false。
        /// </summary>
        public static bool TryCell(in PlanetCellKey key,double periodMeters,out Vector2 phase,out Vector3 dualU,out Vector3 dualV){
            phase=default;dualU=default;dualV=default;
            if(key.Level>30||key.X.High!=0||key.Y.High!=0||!(periodMeters>0)){return false;}
            CubeGridMap.DirectionFromCell(key.Face,key.Level,(uint)key.X.Low,(uint)key.Y.Low,0.5,0.5,out double cx,out double cy,out double cz);
            double3 d=new double3(cx,cy,cz);
            if(!TryChart(d,periodMeters,out double wu,out double wv)){return false;}
            double g=1.0+math.dot(d,Anchor);
            double k=2.0*MoonDefinition.RadiusMeters/periodMeters;
            // w_e = K·(d·e)/g の、単位球面上の勾配: K·(e/g − (d·e)·A/g²) を、接平面へ射影する。
            double3 gradientU=k*(East/g-math.dot(d,East)*Anchor/(g*g)),gradientV=k*(North/g-math.dot(d,North)*Anchor/(g*g));
            gradientU-=d*math.dot(d,gradientU);gradientV-=d*math.dot(d,gradientV);
            phase=new Vector2((float)(wu-Math.Floor(wu)),(float)(wv-Math.Floor(wv)));
            dualU=new Vector3((float)gradientU.x,(float)gradientU.y,(float)gradientU.z);
            dualV=new Vector3((float)gradientV.x,(float)gradientV.y,(float)gradientV.z);
            return true;
        }
    }

    /// <summary>
    /// 粗層の高さテクスチャ(RHalf、ミップ全段の生のバイト列)を CPU で読む。GPU の trilinear(wrap)と同じ式。値は 0〜1(<see cref="MoonDefinition.PomHeightResource"/> の正規化のまま)。
    /// 読み取り専用なので、複数のスレッドから同時に呼べる。
    /// </summary>
    public sealed class MoonPomHeightField{
        private readonly ushort[][] levels;
        public int Size{get;}
        /// <summary>全体の平均(最も粗いミップ)。変位は平均からの差にして、地面の平均の高さを動かさない。</summary>
        public double Mean{get;}

        public MoonPomHeightField(byte[] bytes,int size){
            if(bytes==null){throw new ArgumentNullException(nameof(bytes));}
            if(size<1||(size&(size-1))!=0){throw new ArgumentException("size must be a power of two",nameof(size));}
            var list=new System.Collections.Generic.List<ushort[]>();
            int offset=0;
            for(int s=size;s>=1;s>>=1){
                int count=s*s;
                if(offset+count*2>bytes.Length){throw new ArgumentException("the mip chain is shorter than expected",nameof(bytes));}
                var level=new ushort[count];
                for(int i=0;i<count;i++){level[i]=(ushort)(bytes[offset+2*i]|(bytes[offset+2*i+1]<<8));}
                list.Add(level);offset+=count*2;
            }
            this.levels=list.ToArray();this.Size=size;
            this.Mean=math.f16tof32(this.levels[this.levels.Length-1][0]);
        }

        private float Texel(int level,int x,int y){
            int s=this.Size>>level;
            return math.f16tof32(this.levels[level][((y&(s-1))*s)+(x&(s-1))]);
        }

        private double Bilinear(int level,double u,double v){
            int s=this.Size>>level;
            double x=(u-Math.Floor(u))*s-0.5,y=(v-Math.Floor(v))*s-0.5;
            int x0=(int)Math.Floor(x),y0=(int)Math.Floor(y);
            double fx=x-x0,fy=y-y0;
            double a=Texel(level,x0,y0)*(1-fx)+Texel(level,x0+1,y0)*fx;
            double b=Texel(level,x0,y0+1)*(1-fx)+Texel(level,x0+1,y0+1)*fx;
            return a*(1-fy)+b*fy;
        }

        /// <summary>周期を 1 とした座標 (u, v)(wrap)と、ミップの階(0 = 最も細かい。小数は 2 階の間の補間)での値。</summary>
        public double Sample(double u,double v,double lod){
            int last=this.levels.Length-1;
            lod=Math.Clamp(lod,0.0,last);
            int level=Math.Min((int)Math.Floor(lod),last);
            double blend=lod-level;
            double a=Bilinear(level,u,v);
            if(blend<=0||level==last){return a;}
            return a*(1-blend)+Bilinear(level+1,u,v)*blend;
        }
    }

    /// <summary>
    /// 粗層の高さテクスチャ(クレーター・小石・起伏)を、Cell の頂点の本物の高さにする(ディスプレースメント)。基の供給元の高さに、テクスチャの値の平均からの差 × 実寸の山谷の差(m)を足す。
    /// メッシュの間隔 spacing では表せない短い波長は、ミップで落とす(間隔の 2 倍の幅の平均)。落とした分は shader が画素の法線に足す。
    /// CPU の地面の高さ(接地・<see cref="PlanetHeightTerrainSource.TrySampleHeight"/>)にも入る。基の供給元がスレッドセーフなら、これもスレッドセーフ(テクスチャは読み取り専用)。
    /// </summary>
    public sealed class MoonPomDisplacementProvider:IPlanetShadingHeightProvider,IThreadSafePlanetHeightProvider{
        private readonly IPlanetHeightProvider basis;
        private readonly MoonPomHeightField field;
        private readonly double periodMeters,rangeMeters,texelMeters;

        public MoonPomDisplacementProvider(IPlanetHeightProvider basis,MoonPomHeightField field,double periodMeters,double rangeMeters){
            this.basis=basis??throw new ArgumentNullException(nameof(basis));
            this.field=field??throw new ArgumentNullException(nameof(field));
            this.periodMeters=periodMeters;this.rangeMeters=rangeMeters;
            this.texelMeters=periodMeters/field.Size;
        }

        public double MaximumAbsoluteHeightMeters=>this.basis.MaximumAbsoluteHeightMeters+this.rangeMeters;

        /// <summary>変位(m、平均を 0 に)。spacing 0 は全帯域。</summary>
        public double DisplacementMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double length=Math.Sqrt(unitX*unitX+unitY*unitY+unitZ*unitZ);
            if(!(length>0)){return 0;}
            if(!MoonPomMapping.TryChart(new double3(unitX,unitY,unitZ)/length,this.periodMeters,out double wu,out double wv)){return 0;}
            double lod=spacingMeters>0?Math.Max(0.0,Math.Log(2.0*spacingMeters/this.texelMeters,2.0)):0.0;
            return (this.field.Sample(wu,wv,lod)-this.field.Mean)*this.rangeMeters;
        }

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            return this.basis.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters)+this.DisplacementMeters(unitX,unitY,unitZ,spacingMeters);
        }

        public double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double basisHeight=this.basis is IPlanetShadingHeightProvider shading?shading.SampleShadingHeightMeters(unitX,unitY,unitZ,spacingMeters):
                this.basis.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
            return basisHeight+this.DisplacementMeters(unitX,unitY,unitZ,spacingMeters);
        }
    }

    /// <summary>
    /// Cell ごとの draw の値を、色のタイル(<see cref="IPlanetCellPropertySource"/> の既存の供給元)、POM の座標系、メッシュより細かい凹凸の格子の 3 つで書く。
    /// 書く値: _MoonPomPhase = (phase.x, phase.y, 0, 有効なら 1)、_MoonPomDualU / _MoonPomDualV = 双対基底(<see cref="MoonPomMapping"/>)。
    /// _PlanetNoise{0,1}{A,B,C,D} = 増幅の層(細部・砂)ごとの、Cell の原点の格子(<see cref="PlanetNoiseLattice"/>。shader は PlanetGradientNoise.hlsl で、メッシュが落とした octave を足す)。
    /// </summary>
    public sealed class MoonCellProperties:IPlanetCellPropertySource{
        private static readonly int PhaseId=Shader.PropertyToID("_MoonPomPhase");
        private static readonly int DualUId=Shader.PropertyToID("_MoonPomDualU");
        private static readonly int DualVId=Shader.PropertyToID("_MoonPomDualV");
        private static readonly int[][] NoiseIds={
            new[]{Shader.PropertyToID("_PlanetNoise0A"),Shader.PropertyToID("_PlanetNoise0B"),Shader.PropertyToID("_PlanetNoise0C"),Shader.PropertyToID("_PlanetNoise0D")},
            new[]{Shader.PropertyToID("_PlanetNoise1A"),Shader.PropertyToID("_PlanetNoise1B"),Shader.PropertyToID("_PlanetNoise1C"),Shader.PropertyToID("_PlanetNoise1D")},
        };
        private readonly IPlanetCellPropertySource inner;
        private readonly double periodMeters;
        private readonly PlanetAmplifiedHeightProvider[] layers;

        /// <summary>layers は形(メッシュ)と同じ増幅の層(最大 2 つ)。shader はこの層の、メッシュの間隔では表せない octave を足す。</summary>
        public MoonCellProperties(IPlanetCellPropertySource inner,double periodMeters,params PlanetAmplifiedHeightProvider[] layers){
            if(layers!=null&&layers.Length>NoiseIds.Length){throw new ArgumentException("at most "+NoiseIds.Length+" layers",nameof(layers));}
            this.inner=inner;this.periodMeters=periodMeters;this.layers=layers??Array.Empty<PlanetAmplifiedHeightProvider>();
        }

        public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
            this.inner?.WriteProperties(in key,priority,block);
            if(MoonPomMapping.TryCell(in key,this.periodMeters,out Vector2 phase,out Vector3 dualU,out Vector3 dualV)){
                block.SetVector(PhaseId,new Vector4(phase.x,phase.y,0,1));
                block.SetVector(DualUId,dualU);block.SetVector(DualVId,dualV);
            }else{
                block.SetVector(PhaseId,Vector4.zero);
            }
            WriteNoise(in key,this.layers,block);
        }

        // 格子の原点は Cell の中心の方向(VG の PlanetCellFrame.Direction と同じ等角の写像を double で)。範囲外の Cell は層を無効(B.w = 0)にする。
        internal static void WriteNoise(in PlanetCellKey key,PlanetAmplifiedHeightProvider[] layers,MaterialPropertyBlock block){
            bool inside=key.X.High==0&&key.Y.High==0&&key.Level<=PlanetCellFrame.MaximumLevel;
            double ux=0,uy=0,uz=0;
            if(inside){CubeGridMap.DirectionFromCell(key.Face,key.Level,(uint)key.X.Low,(uint)key.Y.Low,0.5,0.5,out ux,out uy,out uz);}
            double quad=MoonDefinition.QuadArcMeters(key.Level);
            for(int i=0;i<NoiseIds.Length;i++){
                Vector4 a=default,b=default,c=default,d=default;
                if(inside&&i<layers.Length){PlanetNoiseLattice.TryEncodeLayer(layers[i],ux,uy,uz,quad,out a,out b,out c,out d);}
                int[] ids=NoiseIds[i];
                block.SetVector(ids[0],a);block.SetVector(ids[1],b);block.SetVector(ids[2],c);block.SetVector(ids[3],d);
            }
        }
    }
}

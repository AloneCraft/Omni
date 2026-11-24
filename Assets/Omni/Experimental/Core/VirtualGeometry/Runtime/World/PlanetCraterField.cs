using System;
using System.Collections.Generic;

namespace VirtualGeometry.World{
    /// <summary>
    /// 生成クレーターの分布の値(天体ごと。同じ天体はどのデモでも同じ値)。
    /// 段 0 が最も大きい(最小直径 = 最も小さい段の最小直径 × 2^(段の数 − 1))。各段の最小直径 dMin の 3 次元の格子(1 辺 4dMin)に候補を 1 つ置く。
    /// </summary>
    public readonly struct PlanetCraterSettings{
        public readonly uint Seed;
        /// <summary>段の数(最大 <see cref="PlanetCraterField.MaximumLevels"/>)。</summary>
        public readonly int Levels;
        /// <summary>最も小さい段の最小直径(m)。</summary>
        public readonly double SmallestDiameterMeters;
        /// <summary>平衡分布に従う最後の段の最小直径(m)。これより大きい段は生成分布(1 段ごとにさらに半分)。</summary>
        public readonly double EquilibriumLimitMeters;
        public PlanetCraterSettings(uint seed,int levels,double smallestDiameterMeters,double equilibriumLimitMeters){
            if(levels<1||levels>PlanetCraterField.MaximumLevels){throw new ArgumentOutOfRangeException(nameof(levels));}
            if(!(smallestDiameterMeters>0)||!(equilibriumLimitMeters>0)){throw new ArgumentOutOfRangeException(nameof(smallestDiameterMeters));}
            this.Seed=seed;this.Levels=levels;this.SmallestDiameterMeters=smallestDiameterMeters;this.EquilibriumLimitMeters=equilibriumLimitMeters;
        }
    }

    /// <summary>
    /// 生成クレーターを置かない範囲。中心(天体の単位方向)から半径 RadiusMeters の円の中に中心がある、直径 MinimumDiameterMeters 以上のクレーターを置かない。
    /// IncludeInfluence なら、クレーターの影響半径(2r)も半径に足す(施設の周りに凹みを届かせない)。実データで分かる大きさを実データの範囲に二重に足さないためにも使う。
    /// </summary>
    public readonly struct PlanetCraterKeepOut{
        public readonly PlanetDouble3 Direction;
        public readonly double RadiusMeters,MinimumDiameterMeters;
        public readonly bool IncludeInfluence;
        public PlanetCraterKeepOut(PlanetDouble3 direction,double radiusMeters,double minimumDiameterMeters,bool includeInfluence){
            double length=direction.Length;
            if(!(length>0)||!double.IsFinite(length)){throw new ArgumentOutOfRangeException(nameof(direction));}
            if(!(radiusMeters>=0)||!(minimumDiameterMeters>=0)){throw new ArgumentOutOfRangeException(nameof(radiusMeters));}
            this.Direction=direction/length;this.RadiusMeters=radiusMeters;this.MinimumDiameterMeters=minimumDiameterMeters;this.IncludeInfluence=includeInfluence;
        }
    }

    /// <summary>
    /// 天体全体の生成クレーターの場(CPU の正本。GPU 版は Shaders/PlanetCraters.hlsl で、同じ定義)。
    /// <para>
    /// 置き方: 段ごとに天体の中心に固定した 3 次元の格子(1 辺 4dMin)を置き、各マスの中央半分に候補の点 q を 1 つ置く。q の基準球からの高さ |q| − R が
    /// [−マス/2, マス/2) のときだけクレーターにする(基準球を通るマスの層 1 枚分なので、面積あたりの数は 1 マスあたりの期待値 ÷ マス²)。
    /// 中心は q の真下の基準球の点。高さによらず基準球の方向で置くので、地形の高さが変わってもクレーターは滑らない。
    /// 画素に届くのは各軸で近い側の 2 マス(2×2×2)。半径は dMin 未満、ゆがみを含む影響半径は 2.25r 未満で、調べないマスの候補は面に沿って 2.24dMin より遠い。
    /// </para>
    /// <para>
    /// 分布: 直径 [dMin, 2dMin) の数は Gault(1970)の平衡分布 N(>D)=10^-1.1 D^-2(個/m²)。<see cref="PlanetCraterSettings.EquilibriumLimitMeters"/> より大きい段は生成分布。
    /// 古さ: 新しい約 5%(深さ/直径 0.15〜0.2、縁と内側の段差)、中くらい約 25%(0.06〜0.15)、古い約 70%(0.015〜0.06、縁のない、裾の広いなだらかな窪み)。
    /// 形: 楕円(長短比 1〜1.15、面積を保つ)とふちの緩い欠け(3 つ山、±5%)。
    /// </para>
    /// 状態を持たないので、複数のスレッドから呼べる。
    /// </summary>
    public sealed class PlanetCraterField{
        public const int MaximumLevels=16;
        /// <summary>地形メッシュがクレーターを表すのに要る、直径あたりのメッシュ間隔の数(この間で凹みを入れていく)。</summary>
        public const double GeometryMinCells=6,GeometryFullCells=12;
        private readonly double radius;
        private readonly PlanetCraterSettings settings;
        private readonly PlanetCraterKeepOut[] keepOuts;
        private readonly uint[] levelSeeds;

        public PlanetCraterField(double radiusMeters,in PlanetCraterSettings settings,IReadOnlyList<PlanetCraterKeepOut> keepOuts=null){
            if(!(radiusMeters>0)||!double.IsFinite(radiusMeters)){throw new ArgumentOutOfRangeException(nameof(radiusMeters));}
            if(settings.Levels<1){throw new ArgumentException("クレーターの分布の値が必要です。",nameof(settings));}
            this.radius=radiusMeters;this.settings=settings;
            this.keepOuts=keepOuts==null?Array.Empty<PlanetCraterKeepOut>():new List<PlanetCraterKeepOut>(keepOuts).ToArray();
            if(this.keepOuts.Length>MaximumKeepOuts){throw new ArgumentException("置かない範囲は "+MaximumKeepOuts+" 個までです。",nameof(keepOuts));}
            this.levelSeeds=new uint[settings.Levels];
            for(int m=0;m<settings.Levels;m++){this.levelSeeds[m]=LevelSeed(settings.Seed,m);}
        }

        /// <summary>置かない範囲の最大数(shader の配列の大きさ)。</summary>
        public const int MaximumKeepOuts=4;
        public double RadiusMeters=>this.radius;
        public PlanetCraterSettings Settings=>this.settings;
        public IReadOnlyList<PlanetCraterKeepOut> KeepOuts=>this.keepOuts;

        /// <summary>段 m の最小直径(m)。段 0 が最も大きい。</summary>
        public double LevelMinimumDiameter(int level)=>this.settings.SmallestDiameterMeters*Math.Pow(2,this.settings.Levels-1-level);
        /// <summary>段 m の格子の 1 辺(m)= 4dMin。</summary>
        public double LevelCell(int level)=>4*this.LevelMinimumDiameter(level);

        /// <summary>段 m の hash の種(shader と同じ式: Mix(seed + 0x9e3779b9 × (m + 1)))。</summary>
        public static uint LevelSeed(uint seed,int level){unchecked{return PlanetGradientNoise.Mix(seed+0x9e3779b9u*(uint)(level+1));}}

        /// <summary>|高さ| の上界(m)。1 段で届くのは最大 8 個、1 個は |高さ| ≤ 0.3 × 直径(&lt; 0.6 dMin × 2)。</summary>
        public double MaximumAbsoluteHeightMeters{get{
            double bound=0;
            for(int m=0;m<this.settings.Levels;m++){bound+=8*0.3*2*this.LevelMinimumDiameter(m);}
            return bound;
        }}

        /// <summary>1 つのクレーター。中心は基準球の点(天体の中心からの位置、m)。</summary>
        public struct Crater{
            public PlanetDouble3 Center;
            public double Radius,Depth,Rim,Terrace,Fresh,Degrade,Elongation,LobePhase;
            /// <summary>楕円の長軸の向き(3 次元の乱数の向き。画素の接平面へ射影して使う)。</summary>
            public PlanetDouble3 Axis;
        }

        /// <summary>
        /// 段 m のマス(ix, iy, iz)にクレーターがあれば作る。q の基準球からの高さが窓の外、置かない範囲の中なら false。
        /// </summary>
        public bool TryCrater(long ix,long iy,long iz,int level,out Crater crater){
            crater=default;
            double dMin=this.LevelMinimumDiameter(level),cell=4*dMin;
            uint h=PlanetGradientNoise.Hash(ix,iy,iz,this.levelSeeds[level]);
            // 出現の閾値は shader と同じ float で比べる(閾値のすぐ近くのハッシュで、有無が CPU と GPU で分かれないように)。
            float dMinF=(float)dMin,cellF=(float)cell;
            float expected=0.0794f*0.75f/(dMinF*dMinF)*cellF*cellF;
            float limit=(float)this.settings.EquilibriumLimitMeters;
            if(dMinF>limit){expected*=limit/dMinF;}
            if((float)Unit(h)>=expected){return false;}
            uint h2=Next(h,0x9E3779B9u),h3=Next(h2,0x85EBCA6Bu),h4=Next(h3,0xC2B2AE35u),h5=Next(h4,0x27D4EB2Fu),h6=Next(h5,0x165667B1u),h7=Next(h6,0xD3A2646Cu);
            double qx=(ix+0.25+0.5*Unit(h3))*cell,qy=(iy+0.25+0.5*Unit(h4))*cell,qz=(iz+0.25+0.5*Unit(h5))*cell;
            double length=Math.Sqrt(qx*qx+qy*qy+qz*qz);
            double s=length-this.radius;
            if(!(s>=-0.5*cell&&s<0.5*cell)){return false;}
            double diameter=dMin/Math.Sqrt(1.0-0.75*Unit(h2));
            crater.Radius=diameter*0.5;
            crater.Center=new PlanetDouble3(qx,qy,qz)*(this.radius/length);
            foreach(var zone in this.keepOuts){
                if(diameter<zone.MinimumDiameterMeters){continue;}
                double reach=zone.RadiusMeters+(zone.IncludeInfluence?2*crater.Radius:0);
                if((crater.Center-zone.Direction*this.radius).Length<reach){return false;}
            }
            Shape(Unit(h6),diameter,ref crater);
            crater.Axis=new PlanetDouble3(Unit(h7)-0.5,Unit(Next(h7,0x2545F491u))-0.5,Unit(Next(h7,0x9E3779B1u))-0.5);
            crater.Elongation=1.0+0.15*Unit(Next(h6,0x5BD1E995u));
            crater.LobePhase=Unit(Next(h6,0x68E31DA4u))*Math.PI*2;
            return true;
        }

        /// <summary>古さ age(0〜1)から深さ・縁・段差・新しさ・崩れ具合を決める(shader の VGCraterShape と同じ)。</summary>
        public static void Shape(double age,double diameter,ref Crater crater){
            double ratio;
            if(age<0.05){ratio=Lerp(0.2,0.15,age/0.05);}
            else if(age<0.30){ratio=Lerp(0.15,0.06,(age-0.05)/0.25);}
            else{ratio=Lerp(0.06,0.015,(age-0.30)/0.70);}
            crater.Fresh=Saturate((0.05-age)/0.05);
            crater.Degrade=SmoothStep(0.05,0.6,age);
            crater.Depth=diameter*ratio;
            crater.Rim=crater.Depth*0.2*(1.0-crater.Degrade);
            crater.Terrace=crater.Depth*0.18*crater.Fresh;
        }

        /// <summary>
        /// 断面(中心からのゆがめた距離 d)の高さ(m、地表 0 基準)。影響半径は 2r。
        /// 新しいものは椀 rim+depth(x²−1)(内側の段差)と外側の噴出物 rim·x^-3 の滑らかな最小、崩れたものは縁のない裾の広い窪み。崩れ具合で連続的に混ぜる。
        /// </summary>
        public static double Height(in Crater crater,double distance){
            double x=distance/crater.Radius;
            double t=Saturate((x-0.38)/0.14);
            double inner=crater.Rim+crater.Depth*(x*x-1.0)+crater.Terrace*(t*t*(3.0-2.0*t)-1.0);
            double xo=Math.Max(x,0.3);
            double outer=crater.Rim/(xo*xo*xo)*(1.0-SmoothStep(1.2,2.0,x));
            double sharp=SmoothMin(inner,outer,0.6*crater.Rim+0.08*crater.Depth);
            double soft=-crater.Depth*(1.0-SmoothStep(0.0,1.6,x));
            return Lerp(sharp,soft,crater.Degrade);
        }

        /// <summary>
        /// 画素の点 p(基準球の点)から見た、クレーターの中心までのゆがめた距離(m)。n は p の単位方向。
        /// 面に沿った差(接平面へ射影)を、楕円(面積を保つ)とふちの 3 つ山の波で割る。
        /// </summary>
        public static double WarpedDistance(in Crater crater,PlanetDouble3 offset,PlanetDouble3 n){
            PlanetDouble3 o=offset-n*PlanetDouble3.Dot(offset,n);
            PlanetDouble3 a=crater.Axis-n*PlanetDouble3.Dot(crater.Axis,n);
            double al=a.Length;
            PlanetDouble3 e1=al>1e-9?a/al:Perpendicular(n);
            PlanetDouble3 e2=PlanetDouble3.Cross(n,e1);
            return WarpedDistance(crater,PlanetDouble3.Dot(o,e1),PlanetDouble3.Dot(o,e2));
        }

        /// <summary>楕円の軸の座標(u, v)でのゆがめた距離。</summary>
        public static double WarpedDistance(in Crater crater,double u,double v){
            double el=crater.Elongation;
            double rho=Math.Sqrt(u*u/el+v*v*el);
            double lobe=1.0+0.05*Math.Sin(3.0*Math.Atan2(v,u)+crater.LobePhase);
            return rho/lobe;
        }

        /// <summary>地形メッシュ(間隔 spacing m)がクレーター(直径 diameter m)の凹みを持つ割合。</summary>
        public static double GeometryWeight(double diameter,double spacing)=>SmoothStep(GeometryMinCells,GeometryFullCells,diameter/spacing);

        /// <summary>
        /// 単位方向の点の、地形メッシュ(間隔 spacing m)が持つ生成クレーターの高さ(m)。
        /// </summary>
        public double FieldHeight(double unitX,double unitY,double unitZ,double spacing){
            if(!double.IsFinite(spacing)||!(spacing>0)){throw new ArgumentOutOfRangeException(nameof(spacing));}
            var n=new PlanetDouble3(unitX,unitY,unitZ);
            double nl=n.Length;
            if(!(nl>0)||!double.IsFinite(nl)){throw new ArgumentOutOfRangeException(nameof(unitX));}
            n/=nl;
            PlanetDouble3 p=n*this.radius;
            double sum=0;
            for(int m=0;m<this.settings.Levels;m++){
                double dMin=this.LevelMinimumDiameter(m);
                if(dMin*2.0<=GeometryMinCells*spacing){continue;}
                double cell=4*dMin;
                long bx=(long)Math.Floor(p.X/cell-0.5),by=(long)Math.Floor(p.Y/cell-0.5),bz=(long)Math.Floor(p.Z/cell-0.5);
                for(int k=0;k<=1;k++){
                    for(int j=0;j<=1;j++){
                        for(int i=0;i<=1;i++){
                            if(!this.TryCrater(bx+i,by+j,bz+k,m,out Crater crater)){continue;}
                            PlanetDouble3 offset=p-crater.Center;
                            if(offset.Length>crater.Radius*2.5){continue;}
                            double d=WarpedDistance(crater,offset,n);
                            if(d>=crater.Radius*2.0){continue;}
                            sum+=GeometryWeight(crater.Radius*2.0,spacing)*Height(crater,d);
                        }
                    }
                }
            }
            return sum;
        }

        private static PlanetDouble3 Perpendicular(PlanetDouble3 n){
            PlanetDouble3 t=Math.Abs(n.X)<0.9?new PlanetDouble3(1,0,0):new PlanetDouble3(0,1,0);
            t-=n*PlanetDouble3.Dot(t,n);
            return t/t.Length;
        }
        internal static uint Next(uint h,uint salt){unchecked{return PlanetGradientNoise.Mix(h+salt);}}
        public static double Unit(uint h)=>(h&0x00FFFFFFu)/16777216.0;
        private static double SmoothMin(double a,double b,double k){
            double h=Saturate(0.5+0.5*(b-a)/k);
            return Lerp(b,a,h)-k*h*(1.0-h);
        }
        private static double SmoothStep(double a,double b,double x){
            double t=Saturate((x-a)/(b-a));
            return t*t*(3.0-2.0*t);
        }
        private static double Saturate(double x)=>Math.Clamp(x,0.0,1.0);
        private static double Lerp(double a,double b,double t)=>a+(b-a)*t;
    }
}

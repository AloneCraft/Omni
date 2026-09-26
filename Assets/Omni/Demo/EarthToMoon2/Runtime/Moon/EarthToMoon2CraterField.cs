using System;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// 月面の生成クレーター(E3)の場を、Shaders/Common/E2LunarCraters.hlslと同じ定義でdoubleにより評価します。
    /// 地形メッシュの凹みと接地(EarthToMoon2MoonHeightSource)はこれを使い、陰影はシェーダーが同じ定義から画素ごとに求めます。
    /// 定義を変えるときはHLSLも同じに変えます(EarthToMoon2CraterFieldTestsがGPUとの一致を確かめます)。
    /// 平面座標(east,north)は到着地点を原点とする東・北(m)で、月の中心から見た方向から R_s*(方向・東, 方向・北) で求めます。
    /// </summary>
    public static class EarthToMoon2CraterField{
        public const int Octaves=11;
        public const double EquilibriumLimit=64;
        /// <summary>平面座標を使う範囲(m)。45km〜60kmで薄めます。</summary>
        public const double PlaneExtent=60000,FadeStart=45000;
        /// <summary>実データ(SLDEM)の範囲の半幅とフェザー(m)。EarthToMoon2MoonSurfaceのSLDEM層と同じです。</summary>
        public const double RealHalfMeters=9500,RealFeatherMeters=1500;
        /// <summary>実データで分かる直径(m、SLDEMの約4画素)。中心が実データの範囲にある、この直径以上の生成クレーターは置きません。</summary>
        public const double RealCutoffDiameter=250;
        /// <summary>造成面(到着施設のパッド)の半幅(東・北)とフェザー(m)。EarthToMoon2MoonSurfaceの造成層と同じです。</summary>
        public const double PadHalfEast=55,PadHalfNorth=45,PadFeather=20;
        /// <summary>地形メッシュが1つのクレーターを表すのに要る、直径あたりのメッシュ間隔の数です。</summary>
        public const double GeometryMinCells=6,GeometryFullCells=12;

        /// <summary>1つのクレーターです(位置と大きさはm)。</summary>
        public struct Crater{
            public double CenterEast,CenterNorth,Radius,Depth,Rim,Terrace,Fresh;
        }

        /// <summary>E2LunarHashUと同じ32bitのハッシュです。</summary>
        public static uint Hash(uint x,uint y,uint z){
            unchecked{
                x=x*1664525u+1013904223u;y=y*1664525u+1013904223u;z=z*1664525u+1013904223u;
                x+=y*z;y+=z*x;z+=x*y;
                x^=x>>16;y^=y>>16;z^=z>>16;
                x+=y*z;y+=z*x;z+=x*y;
                return x^y^z;
            }
        }

        public static double Unit(uint h)=>(h&0x00FFFFFFu)/16777216.0;

        /// <summary>E2LunarCraterInCellと同じです。セル(cell=4dMin)にクレーターがあれば作ります。</summary>
        public static bool InCell(int cellEast,int cellNorth,int octave,double cell,double dMin,out Crater crater){
            crater=default;
            uint h;
            unchecked{h=Hash((uint)(cellEast+32768),(uint)(cellNorth+32768),(uint)octave+977u);}
            // 出現の閾値はシェーダーと同じfloatで比べます(閾値のすぐ近くのハッシュで、有無がCPUとGPUで分かれないように)。
            float dMinF=(float)dMin,cellF=(float)cell;
            float expected=0.0794f*0.75f/(dMinF*dMinF)*cellF*cellF;
            if(dMin>EquilibriumLimit){expected*=(float)EquilibriumLimit/dMinF;}
            if((float)Unit(h)>=expected){return false;}
            uint h2=Hash(h,0x9E37u,(uint)octave);
            uint h3=Hash(h2,0x85EBu,7u);
            double diameter=dMin/Math.Sqrt(1.0-0.75*Unit(h2));
            crater.Radius=diameter*0.5;
            crater.CenterEast=(cellEast+0.25+0.5*Unit(h3))*cell;
            crater.CenterNorth=(cellNorth+0.25+0.5*Unit(h3>>7))*cell;
            if(dMin>=32.0&&Math.Sqrt(crater.CenterEast*crater.CenterEast+crater.CenterNorth*crater.CenterNorth)<crater.Radius*2.0+100.0){return false;}
            double age=Unit(h3>>3);
            crater.Fresh=Saturate((0.12-age)/0.12);
            double degraded=Saturate(Math.Sqrt(age)*1.1);
            crater.Depth=diameter*Lerp(0.2,0.04,degraded);
            crater.Rim=diameter*Lerp(0.04,0.005,degraded);
            crater.Terrace=crater.Depth*0.18*crater.Fresh;
            return true;
        }

        /// <summary>E2LunarCraterHeightと同じです。中心からの距離dの高さ(m、地表0基準)を返します。</summary>
        public static double Height(in Crater crater,double distance){
            double x=distance/crater.Radius;
            double t=Saturate((x-0.38)/0.14);
            double inner=crater.Rim+crater.Depth*(x*x-1.0)+crater.Terrace*(t*t*(3.0-2.0*t)-1.0);
            double xo=Math.Max(x,0.3);
            double outer=crater.Rim/(xo*xo*xo)*(1.0-SmoothStep(1.2,2.0,x));
            return SmoothMin(inner,outer,0.6*crater.Rim+0.08*crater.Depth);
        }

        /// <summary>矩形の内側で1、外側で0になる重みです(E2LunarRectWeight)。</summary>
        public static double RectWeight(double east,double north,double halfEast,double halfNorth,double feather){
            double t=Saturate(Math.Min(halfEast-Math.Abs(east),halfNorth-Math.Abs(north))/feather);
            return t*t*(3.0-2.0*t);
        }

        /// <summary>
        /// 生成クレーターを残すか(1)消すか(0)です(E2LunarCraterKeep)。centerRealWeightはクレーターの中心での実データの範囲の重みです。
        /// クレーターごとに決めます(画素ごとに決めると、範囲の境目で半分だけ薄いクレーターになりました)。
        /// </summary>
        public static double Keep(double diameter,double centerRealWeight){
            if(centerRealWeight>=0.5&&diameter>=RealCutoffDiameter){return 0;}
            return 1;
        }

        /// <summary>クレーターの中心での、実データの範囲の重みです(E2LunarCraterRealWeight)。</summary>
        public static double RealWeight(in Crater crater)=>RectWeight(crater.CenterEast,crater.CenterNorth,RealHalfMeters,RealHalfMeters,RealFeatherMeters);

        /// <summary>地形メッシュ(間隔spacing m)がクレーターの凹みを持つ割合です(E2LunarCraterGeometryWeight)。</summary>
        public static double GeometryWeight(double diameter,double spacing)=>SmoothStep(GeometryMinCells,GeometryFullCells,diameter/spacing);

        /// <summary>
        /// 地形メッシュ(間隔spacing m)が持つ生成クレーターの高さ(m)です(E2LunarCraterFieldHeight)。
        /// 平面座標の範囲外と造成面の上は0です。
        /// </summary>
        public static double FieldHeight(double east,double north,double spacing){
            if(!double.IsFinite(east)||!double.IsFinite(north)||!double.IsFinite(spacing)||spacing<=0){throw new ArgumentOutOfRangeException(nameof(spacing));}
            double natural=1.0-RectWeight(east,north,PadHalfEast,PadHalfNorth,PadFeather);
            double edge=1.0-SmoothStep(FadeStart,PlaneExtent,Math.Max(Math.Abs(east),Math.Abs(north)));
            if(natural<=0||edge<=0){return 0;}
            double sum=0;
            for(int octave=0;octave<Octaves;octave++){
                double dMin=0.5*Math.Pow(2,octave);
                if(dMin*2.0<=GeometryMinCells*spacing){continue;}
                if(dMin>=32.0&&east*east+north*north<100.0*100.0){continue;}
                double cell=dMin*4.0;
                int baseEast=(int)Math.Floor(east/cell-0.5),baseNorth=(int)Math.Floor(north/cell-0.5);
                for(int j=0;j<=1;j++){
                    for(int i=0;i<=1;i++){
                        if(!InCell(baseEast+i,baseNorth+j,octave,cell,dMin,out Crater crater)){continue;}
                        double de=east-crater.CenterEast,dn=north-crater.CenterNorth;
                        double d=Math.Sqrt(de*de+dn*dn);
                        if(d>crater.Radius*2.0){continue;}
                        double diameter=crater.Radius*2.0;
                        double w=Keep(diameter,RealWeight(crater))*GeometryWeight(diameter,spacing);
                        sum+=w*Height(crater,d);
                    }
                }
            }
            return natural*edge*sum;
        }

        /// <summary>
        /// 生成クレーターの高さの絶対値の上限(m)です。1段で重なるのは最大4個(2x2のセル)、1個は |高さ|≦0.3×直径(<0.6×2dMin)です。
        /// </summary>
        public static double MaximumAbsoluteHeightMeters{get{
            double bound=0;
            for(int octave=0;octave<Octaves;octave++){bound+=4*0.6*0.5*Math.Pow(2,octave)*2;}
            return bound;
        }}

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

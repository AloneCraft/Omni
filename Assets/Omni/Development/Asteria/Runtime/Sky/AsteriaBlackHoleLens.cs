using System;

namespace Omni.Asteria{
    /// <summary>
    /// Schwarzschild（Rs = 2GM/c² = 1）の零測地線と、空のシェーダー（Shaders/Common/AsteriaBlackHole.hlsl）が引く重力レンズの表。
    /// u = 1/r として光線の軌道は d²u/dφ² + u = (3/2)u²（第一積分 (du/dφ)² = 1/b² − u²(1 − u)）に従い、
    /// 観測者（距離 <see cref="ObserverDistance"/> の静止観測者）の画素の方向がブラックホールの方向となす角 ψ とは sin ψ = b √(1 − 1/r_o) / r_o で結ばれます。
    /// 表は 2 つ:
    ///   ・逆数半径 u(b, φ): 観測者から逆にたどった光線の、面内角 φ（0〜3π）での 1/r。b 軸は b = b_c + W sinh(s)（s は一様）で臨界の近くを細かく取る。
    ///     u は b と φ の両方に滑らかな初期値問題の解で、呑み込まれた光線（u ≥ 1）と逃げ去った光線（u ≤ 0）はその時点の傾きで線形に延長する（双線形補間が壊れない）。
    ///   ・全偏向角 α(b) = Φ(b) + ψ − π（Φ は観測者から無限遠までの面内角。平坦なら 0）。背景の星をずらすのに使う。
    /// Python の基準実装は 仕様/Asteria/blackhole/lens.py（git の外）。刻み・軸・クランプは同じで、試験が数値を比べます。
    /// 実時間の方式の理由: 画素ごとに積分すると重く、コンピュートは WebGPU と経路を揃える約束で使えない。
    /// </summary>
    public static class AsteriaBlackHoleLens{
        /// <summary>臨界衝突径数 3√3/2（影の縁。Rs = 1）。</summary>
        public static readonly double CriticalImpactParameter=1.5*Math.Sqrt(3.0);
        /// <summary>円盤の内縁（ISCO、Schwarzschild）と外縁（円盤の代表半径）。Rs の単位。</summary>
        public const double DiscInnerRadius=3.0;
        public const double DiscOuterRadius=20.0;
        /// <summary>
        /// 観測者（主星とアステリア）の距離（Rs。寸法表 blackHole.starOrbitRadiusRs）。惑星での全放射 937 W/m²（blackHole.irradianceAtPlanet）と f = 4.5e-7 から決まる（L = f L_Edd、d = √(L / (4π F))）。
        /// 円盤（3〜20 Rs）の見かけは平坦な幾何で 28.65°（光の曲がりで外縁の一次像は ψ = 14.8°）、影の直径は 3.78°。
        /// </summary>
        public const double ObserverDistance=78.322;

        /// <summary>逆数半径の表の寸法（b 方向 × φ 方向）。テクスチャは幅 = ImpactCount、高さ = PhiCount。</summary>
        public const int ImpactCount=320;
        public const int PhiCount=256;
        /// <summary>φ の上限（円盤面を 3 回横切るまで）。</summary>
        public const double PhiMax=3.0*Math.PI;
        /// <summary>b 軸の範囲（円盤の外縁 20 Rs を一次・二次像で覆う）と、軸の幅 W（b = b_c + W sinh s）。</summary>
        public const double ImpactMin=0.01;
        public const double ImpactMax=25.0;
        public const double AxisWidth=0.01;
        /// <summary>φ の出力 1 刻みあたりの RK4 の分割（u の誤差 約 2e-7）。</summary>
        public const int Substeps=2;
        /// <summary>表へ入れる u の範囲（半精度に収める。範囲外は呑み込み・逃げ去りの印）。</summary>
        public const double InverseRadiusMin=-1.0;
        public const double InverseRadiusMax=8.0;

        /// <summary>
        /// 全偏向角の表の点数と、b の範囲（b_c + <see cref="DeflectionImpactOffset"/> から <see cref="DeflectionImpactMax"/> まで）。星のずらしはこの外側で 0。
        /// 上限は観測者から見える b の上限 r_o / √(1 − 1/r_o)（= 78.8。ψ = 90°）未満でなければならない（超えると ψ = asin(...) が定義できず NaN）。
        /// 背景のずらしは ψ = 45°（b = 55.7）で 0 になるので、そこまで覆う 60（ψ = 49.6°）にする。
        /// </summary>
        public const int DeflectionCount=256;
        public const double DeflectionImpactMax=60.0;
        public const double DeflectionImpactOffset=5e-4;

        private static double F(double u)=>1.5*u*u-u;

        // ── 軸 ──

        /// <summary>b 軸の s の下端・上端（b = ImpactMin、ImpactMax）。</summary>
        public static double ImpactAxisMin=>Math.Asinh((ImpactMin-CriticalImpactParameter)/AxisWidth);
        public static double ImpactAxisMax=>Math.Asinh((ImpactMax-CriticalImpactParameter)/AxisWidth);

        /// <summary>b 軸の格子点（index = 0 .. ImpactCount-1）の b。</summary>
        public static double ImpactAt(int index){
            double s0=ImpactAxisMin,s1=ImpactAxisMax;
            return CriticalImpactParameter+AxisWidth*Math.Sinh(s0+(s1-s0)*index/(ImpactCount-1));
        }

        /// <summary>b → 表の b 軸の正規化座標（0..1）。HLSL の AsteriaBhAxisCoordinate と同じ。</summary>
        public static double ImpactToCoordinate(double b){
            double s0=ImpactAxisMin,s1=ImpactAxisMax;
            return (Math.Asinh((b-CriticalImpactParameter)/AxisWidth)-s0)/(s1-s0);
        }

        /// <summary>全偏向角の表の s の下端・上端。</summary>
        public static double DeflectionAxisMin=>Math.Asinh(DeflectionImpactOffset/AxisWidth);
        public static double DeflectionAxisMax=>Math.Asinh((DeflectionImpactMax-CriticalImpactParameter)/AxisWidth);

        /// <summary>全偏向角の表の格子点（index = 0 .. DeflectionCount-1）の b。</summary>
        public static double DeflectionImpactAt(int index){
            double s0=DeflectionAxisMin,s1=DeflectionAxisMax;
            return CriticalImpactParameter+AxisWidth*Math.Sinh(s0+(s1-s0)*index/(DeflectionCount-1));
        }

        /// <summary>画素の方向がブラックホールの方向となす角 ψ（rad）→ 衝突径数 b（Rs）。</summary>
        public static double ImpactFromAngle(double psi,double observerDistance){
            return observerDistance*Math.Sin(psi)/Math.Sqrt(1.0-1.0/observerDistance);
        }

        /// <summary>衝突径数 b（Rs）→ 画素の方向がブラックホールの方向となす角 ψ（rad）。</summary>
        public static double AngleFromImpact(double b,double observerDistance){
            return Math.Asin(b*Math.Sqrt(1.0-1.0/observerDistance)/observerDistance);
        }

        // ── 表の生成 ──

        /// <summary>
        /// 逆数半径の表の 1 列（b 軸の index = column）を作ります。table は PhiCount × ImpactCount（行 = φ、列 = b。テクスチャの並び）。
        /// RK4 を φ の出力刻み（PhiMax/(PhiCount-1)）の 1/Substeps で進め、u ≤ 0 または u ≥ 1 になった時点の傾きで線形に延長します。
        /// </summary>
        public static void FillInverseRadiusColumn(float[] table,int column){
            double b=ImpactAt(column);
            double observerU=1.0/ObserverDistance;
            double u=observerU;
            double p=Math.Sqrt(Math.Max(1.0/(b*b)-observerU*observerU*(1.0-observerU),0.0));
            table[column]=(float)Math.Clamp(u,InverseRadiusMin,InverseRadiusMax);
            double outputStep=PhiMax/(PhiCount-1);
            double h=outputStep/Substeps;
            int state=0;
            double frozenU=0,frozenP=0,frozenPhi=0,phi=0;
            for(int j=1;j<PhiCount;j++){
                for(int s=0;s<Substeps;s++){
                    phi+=h;
                    if(state!=0){continue;}
                    Step(ref u,ref p,h);
                    if(u<=0.0){state=-1;}else if(u>=1.0){state=1;}
                    if(state!=0){frozenU=u;frozenP=p;frozenPhi=phi;}
                }
                double value=state==0?u:frozenU+frozenP*(j*outputStep-frozenPhi);
                table[j*ImpactCount+column]=(float)Math.Clamp(value,InverseRadiusMin,InverseRadiusMax);
            }
        }

        private static void Step(ref double u,ref double p,double h){
            double k1u=p,k1p=F(u);
            double u2=u+0.5*h*k1u,p2=p+0.5*h*k1p;
            double k2p=F(u2);
            double u3=u+0.5*h*p2,p3=p+0.5*h*k2p;
            double k3p=F(u3);
            double u4=u+h*p3,p4=p+h*k3p;
            double k4p=F(u4);
            double nu=u+h/6.0*(k1u+2*p2+2*p3+p4);
            double np=p+h/6.0*(k1p+2*k2p+2*k3p+k4p);
            u=nu;p=np;
        }

        /// <summary>全偏向角の表の 1 点（index）の値 α(b)。呑み込まれる b はありません（b は b_c の外側）。</summary>
        public static float DeflectionAt(int index){
            double b=DeflectionImpactAt(index);
            return (float)ObserverDeflection(b);
        }

        /// <summary>観測者（距離 ObserverDistance）から見た光線の全偏向角 α_obs = Φ + ψ − π（rad）。呑み込まれる光線は NaN。</summary>
        public static double ObserverDeflection(double b){
            return SweepToInfinity(b,ObserverDistance)+AngleFromImpact(b,ObserverDistance)-Math.PI;
        }

        /// <summary>無限遠の観測者の全偏向角 α_∞ = Φ_∞ − π（弱場では 2/b + (15π/16)/b² + (16/3)/b³）。</summary>
        public static double InfinityDeflection(double b)=>SweepToInfinity(b,0.0)-Math.PI;

        /// <summary>弱場の展開（Rs = 1）。</summary>
        public static double WeakFieldDeflection(double b)=>2.0/b+(15.0*Math.PI/16.0)/(b*b)+(16.0/3.0)/(b*b*b);

        /// <summary>
        /// 観測者（observerDistance &gt; 0。0 以下なら無限遠）から逆にたどった光線が、無限遠（u = 0）へ達するまでの面内角 Φ(b)。
        /// 呑み込まれる光線と、phiLimit までに逃げない光線（臨界に極めて近い）は NaN。RK4 の刻みは step で、u = 0 を跨いだ刻みは Hermite 補間の根を Newton 法で求めます。
        /// </summary>
        public static double SweepToInfinity(double b,double observerDistance,double step=0.01,double phiLimit=14.0*Math.PI){
            double u=observerDistance>0?1.0/observerDistance:0.0;
            double p=Math.Sqrt(Math.Max(1.0/(b*b)-u*u*(1.0-u),0.0));
            double phi=0;
            while(phi<phiLimit){
                double un=u,pn=p;
                Step(ref un,ref pn,step);
                if(un<=0.0&&u>0.0){return phi+HermiteRoot(u,p,un,pn,step)*step;}
                if(un>=1.0){return double.NaN;}
                u=un;p=pn;phi+=step;
            }
            return double.NaN;
        }

        /// <summary>刻み h の両端の (u, du/dφ) の Hermite 補間が 0 になる位置（0..1）。</summary>
        private static double HermiteRoot(double ua,double pa,double ub,double pb,double h){
            double t=ua/Math.Max(ua-ub,1e-300);
            for(int i=0;i<6;i++){
                double t2=t*t,t3=t2*t;
                double value=(2*t3-3*t2+1)*ua+(t3-2*t2+t)*h*pa+(-2*t3+3*t2)*ub+(t3-t2)*h*pb;
                double slope=(6*t2-6*t)*ua+(3*t2-4*t+1)*h*pa+(-6*t2+6*t)*ub+(3*t2-2*t)*h*pb;
                if(Math.Abs(slope)<1e-300){break;}
                t=Math.Clamp(t-value/slope,0.0,1.0);
            }
            return t;
        }

        /// <summary>
        /// 検証用: 1 本の光線の u(φ)（刻み 1/stepsPerUnit の RK4）。呑み込み（state = 1: u ≥ 1）・逃げ去り（state = −1: u ≤ 0）の時点で打ち切ります。
        /// </summary>
        public static double TraceInverseRadius(double b,double phi,out int state,double observerDistance=double.NaN,int stepsPerUnit=400){
            if(double.IsNaN(observerDistance)){observerDistance=ObserverDistance;}
            double u=1.0/observerDistance;
            double p=Math.Sqrt(Math.Max(1.0/(b*b)-u*u*(1.0-u),0.0));
            int n=Math.Max((int)Math.Ceiling(phi*stepsPerUnit),1);
            double h=phi/n;
            state=0;
            for(int i=0;i<n;i++){
                Step(ref u,ref p,h);
                if(u>=1.0){state=1;return u;}
                if(u<=0.0){state=-1;return u;}
            }
            return u;
        }

        /// <summary>
        /// 臨界衝突径数を、無限遠の観測者の光線の「逃げる / 呑まれる」の境として二分法で求めます（3√3/2 を仮定しない検算）。
        /// </summary>
        public static double FindCriticalImpactParameter(int iterations=48){
            double lo=2.0,hi=3.2;
            for(int i=0;i<iterations;i++){
                double mid=0.5*(lo+hi);
                if(double.IsNaN(SweepToInfinity(mid,0.0,0.01,40.0*Math.PI))){lo=mid;}else{hi=mid;}
            }
            return 0.5*(lo+hi);
        }
    }
}

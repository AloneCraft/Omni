using System;

namespace Omni.CosmicScale{
    /// <summary>
    /// 楕円軌道の瞬間の状態。位置と、軌道面の基底（P = 近点の向き、Q = 近点での進む向き、N = 軌道の法線。すべて親の座標系の右手系）。
    /// 軌道線（CosmicOrbitLine）は楕円の中心に置き、P を物体の X、N を Y、Q を Z にします。
    /// </summary>
    public readonly struct CosmicOrbitState{
        public readonly CosmicVector Position,P,Q,N;
        public readonly double SemiMajorAxis,Eccentricity,EccentricAnomaly;
        public CosmicOrbitState(CosmicVector position,CosmicVector p,CosmicVector q,CosmicVector n,double a,double e,double eccentricAnomaly){
            this.Position=position;this.P=p;this.Q=q;this.N=n;this.SemiMajorAxis=a;this.Eccentricity=e;this.EccentricAnomaly=eccentricAnomaly;
        }
        /// <summary>短半径 ÷ 長半径。</summary>
        public double AxisRatio=>Math.Sqrt(1-this.Eccentricity*this.Eccentricity);
        /// <summary>楕円の中心（焦点から近点と逆向きへ a·e）。</summary>
        public CosmicVector Center=>this.P*(-this.SemiMajorAxis*this.Eccentricity);
    }

    /// <summary>
    /// 軌道の計算（純関数）。時刻は J2000.0（2000-01-01 12:00 TT）からの秒。TT と UTC の差（約1分）は無視します。
    /// ・地球: JPL の近似ケプラー要素（Standish, "Keplerian Elements for Approximate Positions of the Major Planets", 表1, 地球・月の重心）。
    /// ・月: 平均軌道要素（Meeus, Astronomical Algorithms 第2版 47章の平均黄経・近地点・昇交点の式、軌道長半径・離心率・傾斜は NASA Moon Fact Sheet）。
    ///   摂動（出差など、黄経で最大約1.3°）は入れません。軌道線と位置を同じ楕円で描き、線から外れて見えないようにするためです。
    /// ・太陽: 銀河中心のまわりの円運動の近似（周期 2.3億年、NASA）。
    /// ケプラー方程式はニュートン法で解きます。角度は周期で畳んでから三角関数へ入れ、長い時刻でも精度を保ちます。
    /// </summary>
    public static class CosmicOrbit{
        public const double AstronomicalUnit=149597870700.0;
        public const double SecondsPerDay=86400.0,SecondsPerCentury=36525.0*86400.0;
        public const double MoonSemiMajorAxis=384399000.0,MoonEccentricity=0.0549,MoonInclinationDegrees=5.145;
        public const double MoonSiderealDays=27.321661;
        public const double EarthSemiMajorAxisAu=1.00000261,EarthEccentricity=0.01671123;
        public const double EarthSiderealDays=365.256363004;
        public const double SunGalacticPeriodYears=230e6;
        public const double JulianYearSeconds=365.25*86400.0;

        /// <summary>J2000.0 の瞬間（UTC で 2000-01-01 11:58:55.816、ここでは TT との差を無視して 12:00 とします）。</summary>
        public static readonly DateTime J2000=new DateTime(2000,1,1,12,0,0,DateTimeKind.Utc);
        public static double SecondsSinceJ2000(DateTime utc)=>(utc.ToUniversalTime()-J2000).TotalSeconds;

        public static double Degrees(double value)=>value*Math.PI/180;
        /// <summary>度の角度を [0, 360) へ畳みます。</summary>
        public static double WrapDegrees(double degrees){double r=degrees%360.0;return r<0?r+360.0:r;}

        public static double SolveKepler(double meanAnomaly,double e){
            double m=Math.IEEERemainder(meanAnomaly,2*Math.PI);
            double eAnomaly=e<0.8?m:Math.PI;
            for(int i=0;i<12;i++){
                double f=eAnomaly-e*Math.Sin(eAnomaly)-m;
                double step=f/(1-e*Math.Cos(eAnomaly));
                eAnomaly-=step;
                if(Math.Abs(step)<1e-15){break;}
            }
            return eAnomaly;
        }

        /// <summary>軌道要素（長半径 a、離心率 e、傾斜 i、昇交点黄経 Ω、近点引数 ω、平均近点角 M。角度はラジアン）から状態を作ります。</summary>
        public static CosmicOrbitState FromElements(double a,double e,double inclination,double node,double argumentOfPeriapsis,double meanAnomaly){
            double eAnomaly=SolveKepler(meanAnomaly,e);
            double b=a*Math.Sqrt(1-e*e);
            double x=a*(Math.Cos(eAnomaly)-e),y=b*Math.Sin(eAnomaly);
            CosmicMatrix3 r=CosmicMatrix3.RotationZ(node)*CosmicMatrix3.RotationX(inclination)*CosmicMatrix3.RotationZ(argumentOfPeriapsis);
            CosmicVector p=r.C0,q=r.C1,n=r.C2;
            return new CosmicOrbitState(p*x+q*y,p,q,n,a,e,eAnomaly);
        }

        /// <summary>地球（地球・月の重心）の太陽中心の黄道座標（J2000）。</summary>
        public static CosmicOrbitState Earth(double secondsSinceJ2000){
            double t=secondsSinceJ2000/SecondsPerCentury;
            double meanLongitude=WrapDegrees(100.46457166+35999.37244981*t);
            double perihelion=WrapDegrees(102.93768193+0.32327364*t);
            double inclination=-0.00001531-0.01294668*t;
            return FromElements(EarthSemiMajorAxisAu*AstronomicalUnit,EarthEccentricity,Degrees(inclination),0,Degrees(perihelion),Degrees(WrapDegrees(meanLongitude-perihelion)));
        }

        /// <summary>
        /// 土星の太陽中心の黄道座標（J2000）。JPL の近似ケプラー要素（Standish、1800〜2050 年用）: a = 9.53667594 au、e = 0.05386179、i = 2.48599187°、
        /// 平均黄経 L = 49.95424423° + 1222.49362201°/世紀、近日点黄経 ϖ = 92.59887831°、昇交点黄経 Ω = 113.66242448°（変化率も Standish の値）。
        /// </summary>
        public static CosmicOrbitState Saturn(double secondsSinceJ2000){
            double t=secondsSinceJ2000/SecondsPerCentury;
            // 要素の変化率は 1800〜2050 年用なので、それより外は変化を止めます（このデモは数百万年先まで時刻を進めるので、そのままでは離心率が負になって NaN になった）。
            double c=Math.Clamp(t,-2,0.5);
            double a=(9.53667594-0.00125060*c)*AstronomicalUnit,e=0.05386179-0.00050991*c,inclination=2.48599187+0.00193609*c;
            double meanLongitude=WrapDegrees(49.95424423+1222.49362201*t),perihelion=WrapDegrees(92.59887831-0.41897216*c),node=WrapDegrees(113.66242448-0.28867794*c);
            return FromElements(a,e,Degrees(inclination),Degrees(node),Degrees(WrapDegrees(perihelion-node)),Degrees(WrapDegrees(meanLongitude-perihelion)));
        }

        /// <summary>土星の自転軸の向き（赤道座標の単位ベクトル。IAU WGCCRE 2015: 赤経 40.589°、赤緯 83.537°）。</summary>
        public static CosmicVector SaturnPoleEquatorial{
            get{double a=Degrees(40.589),d=Degrees(83.537);return new CosmicVector(Math.Cos(d)*Math.Cos(a),Math.Cos(d)*Math.Sin(a),Math.Sin(d));}
        }

        /// <summary>月の地球中心の黄道座標（平均要素の楕円）。</summary>
        public static CosmicOrbitState Moon(double secondsSinceJ2000){
            double t=secondsSinceJ2000/SecondsPerCentury;
            double meanLongitude=WrapDegrees(218.3164477+481267.88123421*t);
            double perigee=WrapDegrees(83.3532465+4069.0137287*t);
            double node=WrapDegrees(125.04452-1934.136261*t);
            return FromElements(MoonSemiMajorAxis,MoonEccentricity,Degrees(MoonInclinationDegrees),Degrees(node),Degrees(WrapDegrees(perigee-node)),Degrees(WrapDegrees(meanLongitude-perigee)));
        }

        /// <summary>グリニッジ平均恒星時（度）。IAU 1982 の式の1次の項まで。</summary>
        public static double GreenwichSiderealDegrees(double secondsSinceJ2000)=>WrapDegrees(280.46061837+360.98564736629*(secondsSinceJ2000/SecondsPerDay));

        /// <summary>太陽の銀河中心まわりの公転の角度（ラジアン、J2000 で 0、銀河の回転の向きに増える）。</summary>
        public static double SunGalacticPhase(double secondsSinceJ2000){
            double period=SunGalacticPeriodYears*JulianYearSeconds;
            return Math.IEEERemainder(secondsSinceJ2000,period)/period*2*Math.PI;
        }
    }
}

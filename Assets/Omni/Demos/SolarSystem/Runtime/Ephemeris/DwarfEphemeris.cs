using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// 詳しく描く準惑星（ケレス、冥王星系）の日心位置とカロンの位置。
    /// ケレスと冥王星系の重心は <see cref="DwarfElementsTable"/>（Horizons への 1 年ごとの窓の当てはめ）を Standish の Table 1 と同じ式
    /// （<see cref="PlanetEphemeris"/>）で評価し、隣り合う窓を Hann 窓の重みで混ぜます。
    /// 冥王星とカロンは重心のまわりを回ります: カロンは冥王星の赤道面の円軌道（半長軸 <see cref="CharonSemiMajorAxisMeters"/>）で、同期自転なので
    /// カロンの向きは冥王星の経度 0°（本初子午線）の方向です（IAU の本初子午線の定義: カロンの経度 0° は冥王星の側を向く）。
    /// </summary>
    public static class DwarfEphemeris{
        /// <summary>冥王星系の重心の行、ケレスの行（<see cref="DwarfElementsTable"/> の並び）。</summary>
        internal const int PlutoBarycenterRow=0,CeresRow=1;
        private const double DaysPerJulianYear=365.25;
        private const double Degree=Math.PI/180.0;
        /// <summary>冥王星とカロンの平均距離（メートル）。Brozović et al. 2015 の軌道の半長軸 19,596 km。</summary>
        public const double CharonSemiMajorAxisMeters=19596000.0;
        /// <summary>速度を求める中心差分の幅（日）。</summary>
        private const double VelocityStepDays=0.02;
        private const double SecondsPerDay=86400.0;

        public static double ValidFromYear=>DwarfElementsTable.ValidFromYear;
        public static double ValidToYear=>DwarfElementsTable.ValidToYear;
        /// <summary>Horizons の標本（当てはめに使っていない時刻）での誤差の rms（km）。冥王星系の重心とケレス。</summary>
        public static double ValidationRmsKm(SolarBody body)=>DwarfElementsTable.ValidationRmsKm[Row(body)];
        public static double ValidationMaxKm(SolarBody body)=>DwarfElementsTable.ValidationMaxKm[Row(body)];

        /// <summary>天体の行。冥王星は系の重心の行です。</summary>
        internal static int Row(SolarBody body){
            if(body==SolarBody.Pluto){return PlutoBarycenterRow;}
            if(body==SolarBody.Ceres){return CeresRow;}
            throw new ArgumentOutOfRangeException(nameof(body),body,"日心の当てはめ表にある天体ではありません。");
        }

        /// <summary>J2000.0 からの TT 秒での日心位置（J2000 黄道、メートル）。冥王星は系の重心。</summary>
        internal static Double3 HeliocentricPosition(int row,double ttSeconds){
            double days=SolarTime.Days(ttSeconds);
            double[] centers=DwarfElementsTable.WindowCentersYears;
            double years=2000.0+days/DaysPerJulianYear;
            double position=(years-centers[0])/(centers[1]-centers[0]);
            int k=(int)Math.Floor(position);
            if(k<0){k=0;}
            if(k>centers.Length-2){k=centers.Length-2;}
            double u=position<0?0.0:position>centers.Length-1?1.0:position-k;
            double next=0.5*(1-Math.Cos(Math.PI*u));
            Double3 first=next<1?WindowPosition(row,k,days):Double3.Zero;
            Double3 second=next>0?WindowPosition(row,k+1,days):Double3.Zero;
            return first*(1-next)+second*next;
        }

        /// <summary>軌道線用の日心の接触楕円（J2000 黄道、メートル）。位置と速度（中心差分）から求めます。冥王星は系の重心。</summary>
        internal static OrbitEllipse HeliocentricOrbit(int row,double ttSeconds){
            double step=VelocityStepDays*SecondsPerDay;
            Double3 position=HeliocentricPosition(row,ttSeconds);
            Double3 velocity=(HeliocentricPosition(row,ttSeconds+step)-HeliocentricPosition(row,ttSeconds-step))*(1.0/(2*step));
            return OrbitEllipse.FromState(position,velocity,BodyGm.GmM3PerS2(SolarBody.Sun));
        }

        /// <summary>
        /// 冥王星の中心から見たカロンの位置（J2000 黄道、メートル）。<paramref name="plutoBodyToEcliptic"/> は冥王星の天体固定座標から J2000 黄道への回転で、
        /// その x 軸（経度 0°、赤道上）の向きへ半長軸の距離に置きます。
        /// </summary>
        public static Double3 CharonRelativePosition(Matrix3 plutoBodyToEcliptic)=>(plutoBodyToEcliptic*new Double3(1,0,0))*CharonSemiMajorAxisMeters;

        /// <summary>カロンと冥王星の質量比から求めた、冥王星の中心が系の重心からカロンと反対側へずれる割合 μ = GM_カロン/(GM_冥王星+GM_カロン)。</summary>
        public static double CharonMassFraction=>BodyGm.GmM3PerS2(SolarBody.Charon)/(BodyGm.GmM3PerS2(SolarBody.Pluto)+BodyGm.GmM3PerS2(SolarBody.Charon));

        /// <summary>窓 k の日心位置（メートル）。</summary>
        private static Double3 WindowPosition(int row,int k,double days){
            const int P=DwarfElementsTable.ParameterCount;
            double[] w=DwarfElementsTable.Windows[row];
            int o=k*P;
            double t=(days-(DwarfElementsTable.WindowCentersYears[k]-2000.0)*DaysPerJulianYear)/SolarTime.DaysPerJulianCentury;
            double a=w[o]+w[o+6]*t;
            double e=Math.Min(Math.Max(w[o+1]+w[o+7]*t,0.0),0.95);
            double inclination=(w[o+2]+w[o+8]*t)*Degree;
            double meanLongitude=(w[o+3]+w[o+9]*t)*Degree;
            double perihelionLongitude=(w[o+4]+w[o+10]*t)*Degree;
            double node=(w[o+5]+w[o+11]*t)*Degree;
            double meanAnomaly=meanLongitude-perihelionLongitude;
            double big=KeplerSolver.SolveEccentricAnomaly(meanAnomaly,e);
            return KeplerSolver.PositionAtEccentricAnomaly(a*PlanetEphemeris.AstronomicalUnitMeters,e,inclination,node,perihelionLongitude-node,big);
        }
    }
}

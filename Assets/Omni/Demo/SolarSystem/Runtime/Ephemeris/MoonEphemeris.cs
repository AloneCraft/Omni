using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// JPL の衛星平均要素による月の地心位置（J2000 黄道、メートル）。
    /// 昇交点は周期 P_node で逆行し、近点引数は周期 P_apsis で進む歳差楕円で、平均黄経は恒星月 P で進みます。
    /// 摂動（出差 1.27°、二均差 0.66°、年差 0.19° など）を含まないので、黄経で最大 2° 程度ずれます。
    /// </summary>
    public static class MoonEphemeris{
        private const double Degree=Math.PI/180.0;
        private const double DaysPerJulianYear=365.25;

        /// <summary>昇交点黄経の変化率（度/日、負＝逆行）。</summary>
        public static double NodeRateDegreesPerDay=>-360.0/(MoonMeanElementsTable.NodePeriodYears*DaysPerJulianYear);
        /// <summary>近点引数の変化率（度/日）。</summary>
        public static double ApsisRateDegreesPerDay=>360.0/(MoonMeanElementsTable.ApsisPeriodYears*DaysPerJulianYear);
        /// <summary>平均近点角の変化率（度/日）。恒星月の平均黄経の変化率から近点黄経の変化率を引いたもの。</summary>
        public static double MeanAnomalyRateDegreesPerDay=>360.0/MoonMeanElementsTable.SiderealPeriodDays-(NodeRateDegreesPerDay+ApsisRateDegreesPerDay);

        /// <summary>J2000.0 からの日数（TDB）での地心黄道位置（メートル）。</summary>
        public static Double3 GeocentricPosition(double days){
            OrbitEllipse orbit=Orbit(days);
            return orbit.Point(orbit.CurrentEccentricAnomaly);
        }

        /// <summary>J2000.0 からの日数（TDB）の要素で固定した地心軌道（メートル）。</summary>
        public static OrbitEllipse Orbit(double days){
            double node=(MoonMeanElementsTable.AscendingNodeDeg+NodeRateDegreesPerDay*days)*Degree;
            double argument=(MoonMeanElementsTable.ArgumentOfPeriapsisDeg+ApsisRateDegreesPerDay*days)*Degree;
            double meanAnomaly=(MoonMeanElementsTable.MeanAnomalyDeg+MeanAnomalyRateDegreesPerDay*days)*Degree;
            return new OrbitEllipse(MoonMeanElementsTable.SemiMajorAxisKm*1000.0,MoonMeanElementsTable.Eccentricity,
                MoonMeanElementsTable.InclinationDeg*Degree,node,argument,KeplerSolver.SolveEccentricAnomaly(meanAnomaly,MoonMeanElementsTable.Eccentricity));
        }
    }
}

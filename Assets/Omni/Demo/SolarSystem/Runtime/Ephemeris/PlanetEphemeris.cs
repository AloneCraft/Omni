using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// Standish の近似暦 Table 1 による惑星（と地球月系の重心）の日心位置。
    /// 基準は J2000 の平均黄道・春分点（右手系、x=春分点方向、z=黄道北）、単位はメートル。
    /// 名目誤差は日心経度で 15″（水星）〜600″（土星）、距離で 1,000〜1,500,000 km（JPL の記載）。
    /// </summary>
    public static class PlanetEphemeris{
        /// <summary>天文単位（IAU 2012 の定義値、メートル）。</summary>
        public const double AstronomicalUnitMeters=149597870700.0;
        private const double Degree=Math.PI/180.0;

        /// <summary>J2000.0 からのユリウス世紀 T（TDB）での日心黄道位置（メートル）。</summary>
        internal static Double3 HeliocentricPosition(StandishBody body,double julianCenturies){
            OrbitEllipse orbit=Orbit(body,julianCenturies);
            return orbit.Point(orbit.CurrentEccentricAnomaly);
        }

        /// <summary>J2000.0 からのユリウス世紀 T の要素で固定した日心軌道（メートル）。</summary>
        internal static OrbitEllipse Orbit(StandishBody body,double julianCenturies){
            double[] row=StandishTable1.Rows[(int)body];
            double t=julianCenturies;
            double a=row[0]+row[6]*t;
            double e=row[1]+row[7]*t;
            double inclination=(row[2]+row[8]*t)*Degree;
            double meanLongitude=(row[3]+row[9]*t)*Degree;
            double perihelionLongitude=(row[4]+row[10]*t)*Degree;
            double node=(row[5]+row[11]*t)*Degree;
            double argumentOfPerihelion=perihelionLongitude-node;
            double meanAnomaly=meanLongitude-perihelionLongitude;
            return new OrbitEllipse(a*AstronomicalUnitMeters,e,inclination,node,argumentOfPerihelion,KeplerSolver.SolveEccentricAnomaly(meanAnomaly,e));
        }

        /// <summary>遠日点距離 a(1+e)（メートル）。地球は地球月系の重心の軌道。太陽と月は対象外です。</summary>
        internal static double AphelionDistance(SolarBody body,double julianCenturies){
            if(body==SolarBody.Sun||body==SolarBody.Moon){throw new ArgumentOutOfRangeException(nameof(body));}
            TryGetRow(body,out StandishBody standish);
            double[] row=StandishTable1.Rows[(int)standish];
            return (row[0]+row[6]*julianCenturies)*(1+row[1]+row[7]*julianCenturies)*AstronomicalUnitMeters;
        }

        /// <summary>表示天体に対応する Standish の行。地球と月は地球月系の重心から求めるので持ちません。</summary>
        internal static bool TryGetRow(SolarBody body,out StandishBody row){
            switch(body){
                case SolarBody.Mercury:row=StandishBody.Mercury;return true;
                case SolarBody.Venus:row=StandishBody.Venus;return true;
                case SolarBody.Mars:row=StandishBody.Mars;return true;
                case SolarBody.Jupiter:row=StandishBody.Jupiter;return true;
                case SolarBody.Saturn:row=StandishBody.Saturn;return true;
                case SolarBody.Uranus:row=StandishBody.Uranus;return true;
                case SolarBody.Neptune:row=StandishBody.Neptune;return true;
                default:row=StandishBody.EarthMoonBarycenter;return false;
            }
        }
    }
}

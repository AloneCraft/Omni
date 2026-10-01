using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// 月の地心位置（J2000 黄道、メートル）。日付の平均黄道の黄経・黄緯・距離を、Horizons へ当てはめた三角級数
    /// （<see cref="MoonSeriesTable"/>、1800〜2050 年）で求め、歳差回転で J2000 黄道へ戻します。
    /// 軌道線は、その時刻の位置と速度（級数の中心差分）から求めた接触楕円で描きます。
    /// </summary>
    public static class MoonEphemeris{
        private const double Degree=Math.PI/180.0;
        private const double DaysPerJulianCentury=36525.0;
        private const double SecondsPerDay=86400.0;
        /// <summary>速度を求める中心差分の幅（日）。</summary>
        private const double VelocityStepDays=0.001;
        /// <summary>地球月系の GM（m³/s²、NAIF gm_de440.tpc の BODY3_GM）。接触楕円の中心天体の GM に使います。</summary>
        public const double EarthMoonGm=4.0350323562548019E+14;

        /// <summary>J2000.0 からの日数（TDB）での地心黄道位置（メートル）。</summary>
        public static Double3 GeocentricPosition(double days){
            double centuries=days/DaysPerJulianCentury;
            return Precession.DateToJ2000Ecliptic(centuries)*PositionOfDate(centuries);
        }

        /// <summary>J2000.0 からの日数（TDB）での地心黄道速度（メートル/秒、級数の中心差分）。</summary>
        public static Double3 GeocentricVelocity(double days){
            Double3 ahead=GeocentricPosition(days+VelocityStepDays);
            Double3 behind=GeocentricPosition(days-VelocityStepDays);
            return (ahead-behind)*(1.0/(2*VelocityStepDays*SecondsPerDay));
        }

        /// <summary>J2000.0 からの日数（TDB）の位置と速度から求めた接触軌道（地心、J2000 黄道、メートル）。</summary>
        public static OrbitEllipse Orbit(double days)=>OrbitEllipse.FromState(GeocentricPosition(days),GeocentricVelocity(days),EarthMoonGm);

        /// <summary>日付の平均黄道の直交座標（メートル）。</summary>
        private static Double3 PositionOfDate(double t){
            double d=Angle(MoonSeriesTable.MeanElongationDeg,t);
            double m=Angle(MoonSeriesTable.SunAnomalyDeg,t);
            double mp=Angle(MoonSeriesTable.MoonAnomalyDeg,t);
            double f=Angle(MoonSeriesTable.ArgumentOfLatitudeDeg,t);
            double longitude=Angle(MoonSeriesTable.MeanLongitudeDeg,t)+Polynomial(MoonSeriesTable.LongitudePolynomialRad,t)
                +Sum(MoonSeriesTable.LongitudeArguments,MoonSeriesTable.LongitudeAmplitudeRad,d,m,mp,f,false);
            double latitude=Sum(MoonSeriesTable.LatitudeArguments,MoonSeriesTable.LatitudeAmplitudeRad,d,m,mp,f,false);
            double radiusKm=Polynomial(MoonSeriesTable.RadiusPolynomialKm,t)
                +Sum(MoonSeriesTable.RadiusArguments,MoonSeriesTable.RadiusAmplitudeKm,d,m,mp,f,true);
            double r=radiusKm*1000.0;
            double cosB=Math.Cos(latitude);
            return new Double3(r*cosB*Math.Cos(longitude),r*cosB*Math.Sin(longitude),r*Math.Sin(latitude));
        }

        /// <summary>T の多項式（度）をラジアンへ。</summary>
        private static double Angle(double[] coefficients,double t)=>Polynomial(coefficients,t)*Degree;

        private static double Polynomial(double[] coefficients,double t){
            double value=0;
            for(int i=coefficients.Length-1;i>=0;i--){value=value*t+coefficients[i];}
            return value;
        }

        private static double Sum(int[] arguments,double[] amplitudes,double d,double m,double mp,double f,bool cosine){
            double sum=0;
            for(int i=0;i<amplitudes.Length;i++){
                int k=i*4;
                double angle=arguments[k]*d+arguments[k+1]*m+arguments[k+2]*mp+arguments[k+3]*f;
                sum+=amplitudes[i]*(cosine?Math.Cos(angle):Math.Sin(angle));
            }
            return sum;
        }
    }
}

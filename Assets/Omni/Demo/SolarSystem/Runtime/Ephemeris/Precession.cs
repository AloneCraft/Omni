using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// J2000 の平均黄道・春分点と、日付の平均黄道・平均春分点の間の歳差回転（Meeus「Astronomical Algorithms」第21章の η, Π, p）。
    /// 月の級数は日付の黄道で表すので、J2000 黄道の位置へ戻すときに使います。1800〜2050 年（|T| &lt; 1.3 世紀）の範囲で使う近似です。
    /// </summary>
    public static class Precession{
        private const double ArcSecond=Math.PI/180.0/3600.0;

        /// <summary>J2000 黄道の座標を日付の平均黄道の座標へ回す行列（T はユリウス世紀）。</summary>
        public static Matrix3 J2000EclipticToDate(double centuries){
            double t=centuries;
            double eta=(47.0029*t-0.03302*t*t+0.000060*t*t*t)*ArcSecond;
            double pi=174.876384*Math.PI/180.0+(-869.8089*t+0.03536*t*t)*ArcSecond;
            double p=(5029.0966*t+1.11113*t*t-0.000006*t*t*t)*ArcSecond;
            return Matrix3.RotationZ(p+pi)*Matrix3.RotationX(-eta)*Matrix3.RotationZ(-pi);
        }

        /// <summary>日付の平均黄道の座標を J2000 黄道の座標へ戻す行列（回転なので転置が逆）。</summary>
        public static Matrix3 DateToJ2000Ecliptic(double centuries)=>J2000EclipticToDate(centuries).Transposed;
    }
}

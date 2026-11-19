using System;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon の星空の向きです。星は SolarSystem と同じデモ共通の部品(Demos/Shared/Sky の SolarSky.shader と、実在の恒星の表 SolarSkyCells・SolarSkyStars)で描きます。
    /// 表の星の方向は黄道座標(X = 春分点、Y = 黄道北、Z = 黄経 90 度)なので、EarthToMoon のワールドの方向を黄道座標へ回す行列を材質へ渡します。
    /// <para>
    /// EarthToMoon のワールドは、+Y が地球の北極(天の北極)、+Z が赤道上のアンカー(と月)の向きです。
    /// 月の向き(+Z)は、天の赤道上の赤経 <see cref="MoonRightAscensionDegrees"/> に置きます(オリオン座・おうし座の辺り。実際の月もこの辺りを通ります)。
    /// 太陽の向きは演出で決めている(島と月面で別)ので、星空と太陽の位置関係は実際の暦とは合いません。
    /// </para>
    /// </summary>
    public static class EarthToMoonSky{
        /// <summary>ワールドの +Z(月の向き)の赤経(度、J2000)。</summary>
        public const double MoonRightAscensionDegrees=82.5;
        /// <summary>J2000 の黄道傾斜角(度)。SolarSkyAuthoring.ObliquityDegrees と同じ値。</summary>
        public const double ObliquityDegrees=23.439291111;

        /// <summary>
        /// ワールドの方向 → 黄道座標の方向の回転(行ごと、各 3 成分)。材質の _SolarSkyRow0・1・2 へ入れます。
        /// 列は、ワールドの +X・+Y・+Z の黄道座標での向き(+Y = 天の北極、+Z = 赤経 MoonRightAscensionDegrees・赤緯 0、+X = +Y × +Z)。
        /// </summary>
        public static double[] WorldToEclipticRows(){
            double e=ObliquityDegrees*Math.PI/180,a=MoonRightAscensionDegrees*Math.PI/180;
            double ce=Math.Cos(e),se=Math.Sin(e),ca=Math.Cos(a),sa=Math.Sin(a);
            // 黄道座標の成分は (春分点, 黄道北, 黄経 90 度)。赤道座標 (x, y, z) は (x, −y sinε + z cosε, y cosε + z sinε) になります。
            double[] y={0,ce,se};
            double[] z={ca,-sa*se,sa*ce};
            double[] x={y[1]*z[2]-y[2]*z[1],y[2]*z[0]-y[0]*z[2],y[0]*z[1]-y[1]*z[0]};
            return new[]{x[0],y[0],z[0],x[1],y[1],z[1],x[2],y[2],z[2]};
        }
    }
}

using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>
    /// 着陸地点を、候補(<see cref="ISolarSurfaceProbe.LandingSites"/>)の中から選ぶ。着陸の最後は地上 2 m で、見える地面のほぼ全部が色の 1 画素の内側に入るので、
    /// その画素が元画像に焼き込まれた影の暗い画素(全球平均の約 0.2 倍)だと、画面全体が真っ暗になる。候補は、足元も周りも反射率が全球平均に近い地点だけを
    /// 元画像から選んだもの(Tools/GenerateSolarSurfaceLandingSites.py)。ここでは、従来の理想の地点(<see cref="SolarSystemDirector.DaysideDirection"/>:
    /// 太陽高度 <see cref="SolarSystemDirector.LandingSunElevationDegrees"/>°、カメラのいる側)に、太陽高度が窓の中で最も近い候補を選ぶ(道筋と見た目を大きく変えない)。
    /// 候補が無い・窓に入る候補が無いときは、理想の地点をそのまま使う(着陸できなくならない)。天体固定座標の単位方向だけを扱う純粋な関数で、結果は決定的。
    /// </summary>
    public static class SolarLandingSiteChooser{
        /// <summary>太陽高度の窓(度)。これより低いと斜光で暗く、高いと真上近くで影が無く平板になる。理想は <see cref="SolarSystemDirector.LandingSunElevationDegrees"/>。</summary>
        public const double MinimumElevationDegrees=12,MaximumElevationDegrees=45;
        /// <summary>理想の地点からの角距離(度)に、太陽高度の理想からのずれ(度)をこの倍率で足して、小さい候補を選ぶ。</summary>
        public const double ElevationPenalty=0.6;

        /// <param name="sites">天体固定座標の単位方向(null・空なら理想の地点)。</param>
        /// <param name="sunLocal">天体から太陽への向き(天体固定座標、単位でなくてもよい)。</param>
        /// <param name="ideal">従来の理想の地点(単位方向)。</param>
        public static Double3 Choose(IReadOnlyList<Double3> sites,Double3 sunLocal,Double3 ideal,double targetElevationDegrees){
            if(sites==null||sites.Count==0||!(sunLocal.Length>0)){return ideal;}
            Double3 sun=sunLocal.Normalized;
            double bestScore=double.PositiveInfinity;
            int best=-1;
            for(int i=0;i<sites.Count;i++){
                double sine=Math.Max(-1,Math.Min(1,Double3.Dot(sites[i],sun)));
                double elevation=Math.Asin(sine)*180/Math.PI;
                if(elevation<MinimumElevationDegrees||elevation>MaximumElevationDegrees){continue;}
                double distance=Math.Acos(Math.Max(-1,Math.Min(1,Double3.Dot(sites[i],ideal))))*180/Math.PI;
                double score=distance+ElevationPenalty*Math.Abs(elevation-targetElevationDegrees);
                if(score<bestScore){bestScore=score;best=i;}
            }
            return best<0?ideal:sites[best].Normalized;
        }
    }
}

using System;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>
    /// 「近づく」演出のカメラの経路（2026-10-08 のユーザー指示「高解像度を使うならテクスチャが 1px を 1 倍を超えて拡大しない程度まで近づく演出して」）。
    /// 天体の表面の画像の 1 テクセルが画面の 1 画素より大きく引き伸ばされる手前で止まります。止まる高さは、赤道上の 1 テクセルの長さ
    /// （2πR ÷ 画像の幅）を、画面の 1 画素の見込み角（2·tan(視野/2) ÷ 画面の高さ）で割った距離です。
    /// 画像の幅は実際に読み込まれている幅（品質設定のミップマップ制限で下げた後）です。計算は純粋（UnityEngine に依存しない）。
    /// </summary>
    public static class SolarSystemApproach{
        /// <summary>降下の長さ（実時間の秒）。止まった後はその位置に留まります。</summary>
        public const double DurationSeconds=16;
        /// <summary>降下の始まりの距離（天体の半径の倍数）の下限。止まる距離がこれに近い天体は、止まる距離の <see cref="MinimumRatio"/> 倍から始めます。</summary>
        public const double StartRadii=8,MinimumRatio=2.5;
        /// <summary>止まる高さの下限（半径の倍数）。カメラの最低高度（2%）より上に保ちます。</summary>
        public const double MinimumAltitudeFraction=0.03;
        /// <summary>太陽の側から回り込む位相角と仰角（度）の、始めと終わり。終わりは斜めの光で地形の陰影が出る向きです。</summary>
        public const double StartPhaseDegrees=70,EndPhaseDegrees=32,StartElevationDegrees=30,EndElevationDegrees=8;

        /// <summary>
        /// 1 テクセルが 1 画素に等しくなる、表面からの高さ（メートル）。<paramref name="textureWidth"/> は読み込まれている幅（画素）、
        /// <paramref name="fovDegrees"/> は縦の視野角、<paramref name="screenHeight"/> は画面の縦の画素数。
        /// </summary>
        public static double StopAltitudeMeters(double radiusMeters,int textureWidth,double fovDegrees,int screenHeight){
            if(!(radiusMeters>0)){throw new ArgumentOutOfRangeException(nameof(radiusMeters));}
            if(textureWidth<=0){throw new ArgumentOutOfRangeException(nameof(textureWidth));}
            if(!(fovDegrees>0&&fovDegrees<180)){throw new ArgumentOutOfRangeException(nameof(fovDegrees));}
            if(screenHeight<=0){throw new ArgumentOutOfRangeException(nameof(screenHeight));}
            double texel=2*Math.PI*radiusMeters/textureWidth;
            double pixelAngle=2*Math.Tan(fovDegrees*Math.PI/360)/screenHeight;
            return Math.Max(texel/pixelAngle,radiusMeters*MinimumAltitudeFraction);
        }

        /// <summary>画面の中心の 1 画素が覆う地表の長さ（メートル）。高さ <paramref name="altitudeMeters"/> で真下を見たとき。</summary>
        public static double PixelFootprintMeters(double altitudeMeters,double fovDegrees,int screenHeight)=>altitudeMeters*2*Math.Tan(fovDegrees*Math.PI/360)/screenHeight;

        /// <summary>天体の中心からカメラまでの距離（メートル）の、始め。</summary>
        public static double StartDistanceMeters(double radiusMeters,double stopAltitudeMeters){
            double end=radiusMeters+stopAltitudeMeters;
            return Math.Max(radiusMeters*StartRadii,end*MinimumRatio);
        }

        /// <summary>
        /// 経過 <paramref name="seconds"/> 秒のカメラ位置（太陽中心の座標）。天体の中心を見ます。太陽の側（昼の面）から回り込みながら、距離は対数で縮め、
        /// 終点の高さで止まります。<paramref name="sunward"/> は天体から太陽へ向かう単位ベクトル。
        /// </summary>
        public static Double3 Evaluate(double seconds,Double3 center,Double3 sunward,double radiusMeters,double stopAltitudeMeters){
            double s=Smooth(seconds/DurationSeconds);
            double start=StartDistanceMeters(radiusMeters,stopAltitudeMeters),end=radiusMeters+stopAltitudeMeters;
            double distance=Math.Exp(Math.Log(start)+(Math.Log(end)-Math.Log(start))*s);
            double phase=(StartPhaseDegrees+(EndPhaseDegrees-StartPhaseDegrees)*s)*Math.PI/180;
            double elevation=(StartElevationDegrees+(EndElevationDegrees-StartElevationDegrees)*s)*Math.PI/180;
            Double3 around=RotateY(sunward,phase);
            Double3 axis=Double3.Cross(new Double3(0,1,0),around);
            axis=axis.Length<1e-9?new Double3(1,0,0):axis.Normalized;
            Double3 direction=Rodrigues(around,axis,-elevation).Normalized;
            return center+direction*distance;
        }

        private static double Smooth(double x){x=Math.Max(0,Math.Min(1,x));return x*x*(3-2*x);}

        private static Double3 RotateY(Double3 v,double angle){
            double c=Math.Cos(angle),s=Math.Sin(angle);
            return new Double3(v.X*c-v.Z*s,v.Y,v.X*s+v.Z*c);
        }

        private static Double3 Rodrigues(Double3 v,Double3 axis,double angle){
            double c=Math.Cos(angle),s=Math.Sin(angle);
            return v*c+Double3.Cross(axis,v)*s+axis*(Double3.Dot(axis,v)*(1-c));
        }
    }
}

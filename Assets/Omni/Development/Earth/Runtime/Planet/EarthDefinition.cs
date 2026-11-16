using System;

namespace Omni.Earth{
    /// <summary>
    /// 地球の定数。向きは VG の高さの供給元と同じ(+Y 北極、+X 経度 0、+Z 東経 90 度)。
    /// 経度 = atan2(z, x)、緯度 = asin(y)。画像の UV は u = 経度 / 2π + 0.5、v = 緯度 / π + 0.5。
    /// </summary>
    public static class EarthDefinition{
        /// <summary>平均半径(m)。</summary>
        public const double RadiusMeters=6371000.0;
        /// <summary>VG の Cell(cube-sphere の四分木)の最大階層。地球で 1 辺が約 0.6 m。</summary>
        public const int MaximumLevel=24;
        /// <summary>Cell の目標の大きさ(画素)。</summary>
        public const float TargetPixels=4f;
        /// <summary>Cell の数の上限と、同時に描く数の上限。</summary>
        public const int PoolCapacity=3072,DrawSlots=2304;
        /// <summary>標高の格子(GEBCO、float32 メートル、北の行から南へ、経度 −180 度の列から東へ)の寸法。</summary>
        public const int HeightWidth=2880,HeightRows=1440;

        /// <summary>階層 level の Cell の 1 quad の弧の長さ(m)。</summary>
        public static double QuadArcMeters(int level)=>Math.PI*0.5*RadiusMeters*Math.Pow(2.0,-level)/64.0;

        /// <summary>緯度・経度(度)の外向きの単位方向。</summary>
        public static void Direction(double latitudeDegrees,double longitudeDegrees,out double x,out double y,out double z){
            double latitude=latitudeDegrees*Math.PI/180.0,longitude=longitudeDegrees*Math.PI/180.0;
            double c=Math.Cos(latitude);
            x=c*Math.Cos(longitude);y=Math.Sin(latitude);z=c*Math.Sin(longitude);
        }

        /// <summary>単位方向の画像の UV(u は 0〜1 で経度 −180 度が 0、v は 0〜1 で南極が 0)。シェーダーの式と同じ。</summary>
        public static void UvFromDirection(double x,double y,double z,out double u,out double v){
            u=Math.Atan2(z,x)/(2*Math.PI)+0.5;
            v=Math.Asin(Math.Clamp(y,-1.0,1.0))/Math.PI+0.5;
        }
    }
}

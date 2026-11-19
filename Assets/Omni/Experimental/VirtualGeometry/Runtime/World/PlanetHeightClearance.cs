using System;

namespace VirtualGeometry.World{
    /// <summary>
    /// 描画と同じ高さの正本(<see cref="IPlanetHeightProvider"/>)から、天体のローカル位置(m)と地面との距離を求め、地面より上へ保つ。
    /// 位置・半径・余裕はメートル。spacingMeters は高さを聞く網目の間隔(0 は全帯域)。高さが NaN(届いていない)なら例外にする(偽の地面で判定しない)。
    /// </summary>
    public static class PlanetHeightClearance{
        /// <summary>長さ 1 にした方向。0・有限でない値は例外。</summary>
        public static PlanetDouble3 Normalize(PlanetDouble3 value){
            double length=Math.Sqrt(PlanetDouble3.Dot(value,value));
            if(!double.IsFinite(length)||length<=0){throw new ArgumentOutOfRangeException(nameof(value));}
            return value*(1.0/length);
        }

        public static double Length(PlanetDouble3 value)=>Math.Sqrt(PlanetDouble3.Dot(value,value));

        /// <summary>位置の真下の地面の半径(m)。</summary>
        public static double SurfaceRadius(PlanetDouble3 position,IPlanetHeightProvider source,double radius,double spacingMeters=0){
            if(source==null){throw new ArgumentNullException(nameof(source));}
            if(!double.IsFinite(radius)||radius<=0){throw new ArgumentOutOfRangeException(nameof(radius));}
            PlanetDouble3 direction=Normalize(position);
            double surface=radius+source.SampleHeightMeters(direction.X,direction.Y,direction.Z,spacingMeters);
            if(!double.IsFinite(surface)||surface<=0){throw new InvalidOperationException("地面の半径が求められません(高さが届いていないか、不正です)。");}
            return surface;
        }

        /// <summary>位置と地面との符号付きの距離(m。地面より上が正)。</summary>
        public static double GetClearanceMeters(PlanetDouble3 position,IPlanetHeightProvider source,double radius,double spacingMeters=0)=>
            Length(position)-SurfaceRadius(position,source,radius,spacingMeters);

        /// <summary>方向を保ったまま、地面から clearance(m)の位置へ移す。</summary>
        public static PlanetDouble3 SetClearanceMeters(PlanetDouble3 position,IPlanetHeightProvider source,double radius,double clearance,double spacingMeters=0){
            if(!double.IsFinite(clearance)||clearance<0){throw new ArgumentOutOfRangeException(nameof(clearance));}
            return Normalize(position)*(SurfaceRadius(position,source,radius,spacingMeters)+clearance);
        }

        /// <summary>地面から clearance(m)より低ければ持ち上げる。高ければそのまま返す。</summary>
        public static PlanetDouble3 ClampRadius(PlanetDouble3 position,IPlanetHeightProvider source,double radius,double clearance,double spacingMeters=0){
            if(!double.IsFinite(clearance)||clearance<0){throw new ArgumentOutOfRangeException(nameof(clearance));}
            double surface=SurfaceRadius(position,source,radius,spacingMeters);
            if(Length(position)-surface>=clearance){return position;}
            return Normalize(position)*(surface+clearance);
        }
    }
}

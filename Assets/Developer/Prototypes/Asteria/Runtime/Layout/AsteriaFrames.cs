namespace Omni.Asteria{
    /// <summary>
    /// Asteria の座標の約束。
    /// 天体座標（PlanetSurface の天体座標と同じ、= Asteria の Logical 世界の軸。惑星は原点で回転させない）: +X 東経 90°、+Y 経度 0°、+Z 北極。
    /// 配置の座標（AsteriaLayout・Python の基準実装・HLSL の AsteriaLayout.hlsl）: +X 経度 0°、+Y 東経 90°、+Z 北極。
    /// 変換はこのクラスと HLSL の AsteriaBodyToLayout だけで行います。
    /// </summary>
    public static class AsteriaFrames{
        /// <summary>天体座標 → 配置の座標。</summary>
        public static void BodyToLayout(double bx,double by,double bz,out double lx,out double ly,out double lz){
            lx=by;ly=bx;lz=bz;
        }

        /// <summary>配置の座標 → 天体座標。</summary>
        public static void LayoutToBody(double lx,double ly,double lz,out double bx,out double by,out double bz){
            bx=ly;by=lx;bz=lz;
        }

        /// <summary>緯度・経度（度）→ 天体座標の単位方向。</summary>
        public static void BodyFromLatLon(double latitudeDeg,double longitudeDeg,out double bx,out double by,out double bz){
            AsteriaCube.FromLatLon(latitudeDeg,longitudeDeg,out double lx,out double ly,out double lz);
            LayoutToBody(lx,ly,lz,out bx,out by,out bz);
        }
    }
}

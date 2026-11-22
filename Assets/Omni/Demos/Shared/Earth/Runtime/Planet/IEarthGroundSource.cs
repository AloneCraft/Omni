namespace Omni.Earth{
    /// <summary>
    /// 地球の地面の高さを答える約束。カメラ(EarthOrbitCamera)が、足元の地面の高さを聞いて地面にもぐらないようにするのに使う。
    /// 今の Earth の地表(<see cref="EarthSurfaceSetup"/>)と Earth2 の地表(Omni.Earth2.Earth2Surface)が答える。
    /// </summary>
    public interface IEarthGroundSource{
        /// <summary>単位方向 (x, y, z)(+Y 北極、+X 経度 0、+Z 東経 90 度)の下の、描く地面の海面からの高さ(m。海は 0)。まだ答えられなければ NaN。</summary>
        double GroundHeightMeters(double x,double y,double z);
    }

    /// <summary>
    /// いま地面の高さを答える物(場面に 1 つ)。Earth2 の地表が有効な間だけ自分を置く。カメラ(EarthOrbitCamera)は、
    /// 今の Earth の地表(EarthSurfaceSetup)が見つかっていないときだけここを見る(今の Earth の場面では空のままなので、動きは変わらない)。
    /// </summary>
    public static class EarthGroundSources{
        public static IEarthGroundSource Active{get;set;}
    }
}

namespace Omni.PlanetSurface
{
    /// <summary>
    /// 全ての方向で標高 0（基準半径の滑らかな球）を返す標高の正本です。
    /// 地形の起伏を持たない天体や、岩のメッシュ生成（<see cref="SurfaceRockMeshBuilder"/>）の基準に使います。
    /// 頂点の法線は天体の局所の方向そのものになります（標高の勾配からは求めません）。
    /// </summary>
    public sealed class ZeroSurfaceHeightSource : IPlanetSurfaceHeightSource
    {
        /// <summary>共有のインスタンス（状態を持たない）。</summary>
        public static readonly ZeroSurfaceHeightSource Instance = new ZeroSurfaceHeightSource();

        private ZeroSurfaceHeightSource()
        {
        }

        public double MaximumAbsoluteHeightMeters => 0.0;

        public double SampleHeightMeters(double unitX, double unitY, double unitZ) => 0.0;
    }
}

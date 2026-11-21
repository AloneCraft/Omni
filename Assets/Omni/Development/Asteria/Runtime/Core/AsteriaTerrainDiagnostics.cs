using VirtualizedGeometry;

namespace Omni.Asteria{
    /// <summary>VG(Virtual Geometry)の地形の描画の診断値です(撮影の待ちと受入の記録が使います)。</summary>
    public readonly struct AsteriaTerrainDiagnostics{
        /// <summary>描いているCellの最も深い階層。</summary>
        public readonly int DeepestLevel;
        /// <summary>描いているCellの数。</summary>
        public readonly int DrawnCells;
        /// <summary>選ばれたのにまだ頂点を作れていない(待ち・作成中・登録中の)Cellの数。</summary>
        public readonly int NotReadyCells;
        /// <summary>頂点を作っている最中のCellの数(汎用の描画器は待ちの数に含めるため、常に 0)。</summary>
        public readonly int CellsInFlight;
        public AsteriaTerrainDiagnostics(int deepestLevel,int drawnCells,int notReadyCells,int cellsInFlight){
            this.DeepestLevel=deepestLevel;this.DrawnCells=drawnCells;this.NotReadyCells=notReadyCells;this.CellsInFlight=cellsInFlight;
        }
        /// <summary>選ばれたCellがすべて描ける状態で、作っているCellも無い(これ以上細かくならない)か。</summary>
        public bool IsSettled=>this.DrawnCells>0&&this.NotReadyCells==0&&this.CellsInFlight==0;

        /// <summary>汎用の描画器の統計から作る。選択・描画の数は Game Camera の値(Scene ビューの選択で上書きされない)。</summary>
        public static AsteriaTerrainDiagnostics Read(VirtualGeometryGeometryRenderer renderer){
            if(renderer==null){return default;}
            return new AsteriaTerrainDiagnostics(System.Math.Max(0,renderer.DeepestSelectedLevel),renderer.DrawnCount,renderer.PendingGeneration,0);
        }
    }
}

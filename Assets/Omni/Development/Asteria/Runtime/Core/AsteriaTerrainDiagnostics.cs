using System;
using global::VirtualGeometry.World;

namespace Omni.Asteria{
    /// <summary>VG(Virtual Geometry)の地形の描画の診断値です(撮影の待ちと受入の記録が使います)。</summary>
    public readonly struct AsteriaTerrainDiagnostics{
        /// <summary>描いているCellの最も深い階層。</summary>
        public readonly int DeepestLevel;
        /// <summary>描いているCellの数。</summary>
        public readonly int DrawnCells;
        /// <summary>選ばれたのにまだ頂点を作れていないCellの数。</summary>
        public readonly int NotReadyCells;
        /// <summary>頂点を作っている最中のCellの数。</summary>
        public readonly int CellsInFlight;
        public AsteriaTerrainDiagnostics(int deepestLevel,int drawnCells,int notReadyCells,int cellsInFlight){
            this.DeepestLevel=deepestLevel;this.DrawnCells=drawnCells;this.NotReadyCells=notReadyCells;this.CellsInFlight=cellsInFlight;
        }
        /// <summary>選ばれたCellがすべて描ける状態で、作っているCellも無い(これ以上細かくならない)か。</summary>
        public bool IsSettled=>this.DrawnCells>0&&this.NotReadyCells==0&&this.CellsInFlight==0;

        public static AsteriaTerrainDiagnostics Read(PlanetHeightTerrainSource terrain){
            if(terrain==null){return default;}
            // Game Camera の値を優先する(Scene ビューの選択で全体の値が上書きされても、落ち着いたかの判定が変わらないように)。収集していなければ従来どおり全体の値。
            if(terrain.TryGetGameCameraStats(out int gameDrawn,out int gameNotReady,out int gameDeepest)){return new AsteriaTerrainDiagnostics(System.Math.Max(0,gameDeepest),gameDrawn,gameNotReady,terrain.CellsInFlight);}
            int deepest=0;
            var selected=terrain.LastSelected;
            for(int i=0;i<selected.Count;i++){if(selected[i].Level>deepest){deepest=selected[i].Level;}}
            return new AsteriaTerrainDiagnostics(deepest,terrain.LastDrawnCells,terrain.LastNotReadyCells,terrain.CellsInFlight);
        }
    }
}

namespace Omni.Moon{
    /// <summary>VG(Virtual Geometry)の地形(地球・月)の描画の診断値です(デモ共通。2026-11-19 に EarthToMoon から移した)。HUD・自動検証・受入・準備待ちが使います。</summary>
    public readonly struct PlanetTerrainDiagnostics{
        /// <summary>描いているCellの最も深い階層。</summary>
        public readonly int DeepestLevel;
        /// <summary>描いているCellの数。</summary>
        public readonly int DrawnCells;
        /// <summary>選ばれたのにまだ頂点を作れていないCellの数。</summary>
        public readonly int NotReadyCells;
        /// <summary>頂点を作っている最中のCellの数。</summary>
        public readonly int CellsInFlight;
        public PlanetTerrainDiagnostics(int deepestLevel,int drawnCells,int notReadyCells,int cellsInFlight){
            this.DeepestLevel=deepestLevel;this.DrawnCells=drawnCells;this.NotReadyCells=notReadyCells;this.CellsInFlight=cellsInFlight;
        }
        /// <summary>選ばれたCellがすべて描ける状態で、作っているCellも無い(これ以上細かくならない)か。</summary>
        public bool IsSettled=>this.DrawnCells>0&&this.NotReadyCells==0&&this.CellsInFlight==0;

        /// <summary>地形の供給元から診断値を読みます。nullなら既定値(IsSettledはfalse)です。</summary>
        public static PlanetTerrainDiagnostics Read(global::VirtualGeometry.World.PlanetHeightTerrainSource terrain){
            if(terrain==null){return default;}
            // Game Camera の値を優先する。全体の値(LastDrawnCells など)は、最後に収集した Camera のもので、Editor の Scene ビューが遠くにあると、その選択に上書きされ、
            // 実際には落ち着いていても IsSettled が false のままになる。Game Camera がまだ収集していなければ(Edit モードなど)、従来どおり全体の値を使う。
            if(terrain.TryGetGameCameraStats(out int gameDrawn,out int gameNotReady,out int gameDeepest)){return new PlanetTerrainDiagnostics(System.Math.Max(0,gameDeepest),gameDrawn,gameNotReady,terrain.CellsInFlight);}
            int deepest=0;
            var selected=terrain.LastSelected;
            for(int i=0;i<selected.Count;i++){if(selected[i].Level>deepest){deepest=selected[i].Level;}}
            return new PlanetTerrainDiagnostics(deepest,terrain.LastDrawnCells,terrain.LastNotReadyCells,terrain.CellsInFlight);
        }
    }
}

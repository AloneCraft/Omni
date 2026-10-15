using System;
using Omni.PlanetSurface;
using global::VirtualGeometry.World;

namespace Omni.Asteria{
    /// <summary>
    /// アステリアの惑星・衛星の高さの正本(AsteriaHeightSource・AsteriaMoonHeightSource)を、VG(Virtual Geometry)の地形(PlanetHeightTerrainSource)の
    /// 高さの供給元へつなぎます。描く頂点と接地が同じ値を使います。高さの正本は寸法表と配置の規則だけから決まる純粋な関数で状態を持たないので、
    /// 1つのインスタンスを複数のスレッド(Cellの頂点を作るワーカー)から同時に呼べます。
    /// </summary>
    public sealed class AsteriaTerrainHeightProvider:IThreadSafePlanetHeightProvider{
        private readonly IBandLimitedSurfaceHeightSource source;

        public AsteriaTerrainHeightProvider(IBandLimitedSurfaceHeightSource source){
            this.source=source??throw new ArgumentNullException(nameof(source));
        }

        public double MaximumAbsoluteHeightMeters=>this.source.MaximumAbsoluteHeightMeters;

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            return this.source.SampleHeightMeters(new SurfaceVector(unitX,unitY,unitZ),spacingMeters);
        }
    }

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
            int deepest=0;
            var selected=terrain.LastSelected;
            for(int i=0;i<selected.Count;i++){if(selected[i].Level>deepest){deepest=selected[i].Level;}}
            return new AsteriaTerrainDiagnostics(deepest,terrain.LastDrawnCells,terrain.LastNotReadyCells,terrain.CellsInFlight);
        }
    }
}

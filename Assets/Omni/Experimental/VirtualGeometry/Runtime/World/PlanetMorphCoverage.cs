using System.Collections.Generic;

namespace VirtualGeometry.World{
    /// <summary>morphの共有辺に必要な被覆LOD。同じ階層の固定Cellだけを finer として通知し、祖先のLODを偽らない。</summary>
    internal static class PlanetMorphCoverage{
        internal static int Find(PlanetCellKey key,ISet<PlanetCellKey> selected,ISet<PlanetCellKey> refined,ISet<PlanetCellKey> fixedCells){
            if(selected.Contains(key)){return fixedCells.Contains(key)?key.Level+1:key.Level;}
            if(refined.Contains(key)){return key.Level+1;}
            var cover=key;
            while(cover.Level>0){cover=cover.Parent();if(selected.Contains(cover)){return cover.Level;}}
            return -1;
        }
    }
}

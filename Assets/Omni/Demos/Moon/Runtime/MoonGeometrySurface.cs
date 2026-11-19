using System;
using System.Collections.Generic;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace Omni.Moon{
    /// <summary>Moon の経路・HUD・受入観測が使う地面。VGの選択/常駐の具体型を周回へ漏らさない。</summary>
    public abstract class MoonGeometrySurface{
        public abstract int MaximumLevel{get;}
        public abstract float TargetPixels{get;}
        public abstract float LastProjectionScale{get;}
        public abstract int DeepestSelectedLevel{get;}
        public abstract int PendingGeneration{get;}
        public abstract int LastDrawnCells{get;}
        public abstract int SelectedCount{get;}
        public abstract int LastNotReadyCells{get;}
        public abstract int StarvedRequests{get;}
        public abstract int PinnedCells{get;}
        public abstract float LastFrameBuildMilliseconds{get;}
        public abstract float LastSelectMilliseconds{get;}
        public abstract bool IsReady(in PlanetCellKey key);
        public abstract bool TrySampleHeight(in L.Vector3 point,out double height);
        public abstract bool TrySampleMeshHeight(in L.Vector3 point,int level,bool requireResident,out double height);
        public abstract PlanetCellFrame Frame(in PlanetCellKey key);
        public abstract float QuadArc(int level);
        public abstract void SetContactRegions(IReadOnlyList<PlanetContactRegion> regions,bool prefetch=false);
        public abstract IReadOnlyList<PlanetCellKey> SelectedForCamera(Camera camera);
    }
    internal sealed class MoonSurfaceGeometry:MoonGeometrySurface{
        private readonly PlanetHeightTerrainSource terrain;
        public MoonSurfaceGeometry(PlanetHeightTerrainSource terrain){this.terrain=terrain;}
        public override int MaximumLevel=>terrain.MaximumLevel;
        public override float TargetPixels=>terrain.TargetPixels;
        public override float LastProjectionScale=>terrain.LastProjectionScale;
        public override int DeepestSelectedLevel=>terrain.DeepestSelectedLevel;
        public override int PendingGeneration=>terrain.PendingGeneration;
        public override int LastDrawnCells=>terrain.LastDrawnCells;
        public override int SelectedCount=>terrain.LastSelected.Count;
        public override int LastNotReadyCells=>terrain.LastNotReadyCells;
        public override int StarvedRequests=>terrain.StarvedRequests;
        public override int PinnedCells=>terrain.PinnedCells;
        public override float LastFrameBuildMilliseconds=>terrain.LastFrameBuildMilliseconds;
        public override float LastSelectMilliseconds=>terrain.LastSelectMilliseconds;
        public override bool IsReady(in PlanetCellKey key)=>terrain.IsReady(in key);
        public override bool TrySampleHeight(in L.Vector3 point,out double height)=>terrain.TrySampleHeight(in point,out height);
        public override bool TrySampleMeshHeight(in L.Vector3 point,int level,bool requireResident,out double height)=>terrain.TrySampleMeshHeight(in point,level,requireResident,out height);
        public override PlanetCellFrame Frame(in PlanetCellKey key)=>terrain.Selector.Frame(in key);
        public override float QuadArc(int level)=>terrain.Selector.QuadArc(level);
        public override void SetContactRegions(IReadOnlyList<PlanetContactRegion> regions,bool prefetch=false)=>terrain.SetContactRegions(regions,prefetch);
        public override IReadOnlyList<PlanetCellKey> SelectedForCamera(Camera camera)=>terrain.SelectedForCamera(camera);
    }

}

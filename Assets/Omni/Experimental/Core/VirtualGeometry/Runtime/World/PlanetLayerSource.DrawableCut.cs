using System.Collections.Generic;
using UnityEngine;
namespace VirtualGeometry.World{
    public readonly struct PlanetDrawableCutReadiness{
        public readonly int MissingRoots,ContactIncomplete,Drawn;
        public bool Ready=>this.MissingRoots==0&&this.ContactIncomplete==0;
        public PlanetDrawableCutReadiness(int roots,int contacts,int drawn){this.MissingRoots=roots;this.ContactIncomplete=contacts;this.Drawn=drawn;}
    }
    public abstract partial class PlanetLayerSource{
        private PlanetCellSelector drawableCutSelector;private DrawableCutResidency drawableCutResidency;
        private readonly List<PlanetCellKey> drawableCutSelection=new List<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> drawableCutRefined=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> drawableContactClosure=new HashSet<PlanetCellKey>();
        public IReadOnlyList<PlanetCellKey> DrawableCutSelection=>this.drawableCutSelection;
        private sealed class DrawableCutResidency:IPlanetCellResidency{
            private readonly PlanetLayerSource owner;public DrawableCutResidency(PlanetLayerSource owner){this.owner=owner;}
            public bool IsReady(in PlanetCellKey key){if(!this.owner.IsReady(in key))return false;if(this.owner.slotByKey.TryGetValue(key,out int slot))this.owner.drawableCutSelector.SetResidentFrame(in this.owner.cellFrames[slot]);return true;}
            public void Request(in PlanetCellKey key,float priority){}public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius)=>this.owner.TryGetBounds(in key,out offset,out radius);
        }
        /// <summary>既存resident親で覆えるcutだけを読む。要求、Touch、通常Cameraの履歴を変更しない。</summary>
        public PlanetDrawableCutReadiness ProbeDrawableCut(in PlanetSelectionView view,Camera camera=null){
            using var measure=PlanetTerrainGenerationMarkers.DrawableCut.Auto();
            this.drawableCutSelection.Clear();if(this.selector==null||this.keyBySlot==null||!this.isActiveAndEnabled)return new PlanetDrawableCutReadiness(6,0,0);
            if(this.drawableCutSelector==null){this.drawableCutSelector=this.CreateSelector(this.selector.MaximumLevel,this.selector.SkirtQuads);this.drawableCutResidency=new DrawableCutResidency(this);}
            var planner=this.drawableCutSelector;planner.TargetPixels=this.EffectiveTargetPixels;planner.Hysteresis=this.selector.Hysteresis;planner.ProceduralSourceMeters=this.selector.ProceduralSourceMeters;
            planner.ErrorMetric=this.selector.ErrorMetric;planner.MinimumGrazingSine=this.selector.MinimumGrazingSine;planner.MaximumSelectedCells=this.selector.MaximumSelectedCells;planner.ContactRegions=this.contactRegions;
            ISet<PlanetCellKey> history=null;if(camera!=null&&this.drawSet!=null&&this.drawSet.TryGetExisting(camera,out var state))history=state.History;
            int roots=0;for(int face=0;face<CubeSphere.FaceCount;face++){var root=PlanetCellKey.Root(face);if(!this.IsReady(in root))roots++;}
            this.drawableContactClosure.Clear();foreach(var leaf in this.pinned){this.drawableContactClosure.Add(leaf);PlanetCellLocator.AddDescentPath(in leaf,this.drawableContactClosure);}
            this.drawableContactClosure.UnionWith(this.pinnedPath);int contacts=0;foreach(var key in this.drawableContactClosure)if(!this.IsReady(in key))contacts++;
            planner.Select(in view,this.drawableCutResidency,history,this.drawableCutSelection,this.drawableCutRefined);
            return new PlanetDrawableCutReadiness(roots,contacts,this.drawableCutSelection.Count);
        }
        private void ResetDrawableCutProbe(){this.drawableCutSelector=null;this.drawableCutResidency=null;this.drawableCutSelection.Clear();this.drawableCutRefined.Clear();this.drawableContactClosure.Clear();}
    }
}

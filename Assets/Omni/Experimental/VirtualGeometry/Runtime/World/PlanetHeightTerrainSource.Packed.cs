using System;
using UnityEngine;

namespace VirtualGeometry.World{
    public sealed partial class PlanetHeightTerrainSource{
        [SerializeField] private bool packedTerrain;
        [SerializeField,Min(6)] private int exactTerrainSlots=1024;
        /// <summary>N=8/16の共有indexで12 B poolを明示指定する。接地/CPUアンカーの頂点は元の32 Bで保持する。</summary>
        public bool PackedTerrain{
            get=>packedTerrain;
            set{if(value==packedTerrain){return;}if(value&&(!IndexedTerrain||GridQuads==64)){throw new InvalidOperationException("Packed terrain requires indexed N=8/16.");}packedTerrain=value;contactCache.Clear();Rebuild();}
        }
        /// <summary>同時に32 Bで保持できるslotの上限。root6個も含む。変更するとpoolを作り直す。</summary>
        public int ExactTerrainSlots{
            get=>exactTerrainSlots;
            set{if(value<6){throw new ArgumentOutOfRangeException(nameof(value));}if(value==exactTerrainSlots){return;}exactTerrainSlots=value;if(packedTerrain){contactCache.Clear();Rebuild();}}
        }
        protected override bool UsePackedTerrainStorage=>packedTerrain;
        protected override int ExactTerrainStorageCapacity=>exactTerrainSlots;
        protected override Vector4 TerrainSlotFaceRange(int slot){
            if(!TryGetSlotFrame(slot,out var frame)){throw new InvalidOperationException("Missing packed slot frame.");}
            var key=frame.Key;PlanetCellSelector.FaceRange(in key,out float s,out float t,out float size);return new Vector4(s,t,size,0);
        }
    }
}

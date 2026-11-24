namespace VirtualGeometry.World{
    /// <summary>非同期生成を既存のslot世代・接地・boundsの正本へ接続する。</summary>
    public abstract partial class PlanetLayerSource{
        protected override int GenerationVersion(int slot)=>this.SlotVersion(slot);
        // rootは常駐する粗いCPUアンカー。親が無いので、接地昇格で未readyへ落とさない。
        protected override bool RequiresCpuGeneration(int slot)=>this.keyBySlot!=null&&slot>=0&&slot<this.keyBySlot.Length&&this.used[slot]&&
            (this.keyBySlot[slot].Level==0||this.pinned.Contains(this.keyBySlot[slot]));
        protected override void OnDeferredSlotReady(int slot,in PlanetGpuGenerationResult result){this.SetSlotBounds(slot,result.Bounds);}
    }
}

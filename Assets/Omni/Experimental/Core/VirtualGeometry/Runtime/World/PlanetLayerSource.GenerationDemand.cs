using System.Collections.Generic;
using UnityEngine;
namespace VirtualGeometry.World{
    public abstract partial class PlanetLayerSource{
        /// <summary>描画中の親子・接地を先に生成し、必須先読みは未生成の祖先から段階的に要求する。</summary>
        public bool VisibleGenerationFirst{get;set;}
        /// <summary>直近の全Viewが要求した親子が未完成か。任意の遠方先読みを現在の生成より先に進めない。</summary>
        public bool VisibleGenerationPending{get{
            if(this.visibleGenerationFrame<Time.frameCount-2)return false;
            foreach(var key in this.visibleGenerationDemand)if(!this.IsReady(in key))return true;
            return false;
        }}
        private readonly HashSet<PlanetCellKey> visibleGenerationDemand=new HashSet<PlanetCellKey>(),requiredGenerationFrontier=new HashSet<PlanetCellKey>();
        private int visibleGenerationFrame=-1;
        private bool collectingVisibleGeneration;
        private void BeginVisibleGenerationDemand(){this.RollVisibleWaiting();if(this.visibleGenerationFrame!=Time.frameCount){this.visibleGenerationDemand.Clear();this.visibleGenerationFrame=Time.frameCount;}this.collectingVisibleGeneration=true;}
        private void ObserveVisibleGeneration(in PlanetCellKey key){if(this.VisibleGenerationFirst&&this.collectingVisibleGeneration)this.visibleGenerationDemand.Add(key);}
        /// <summary>0=現在の描画/接地/根、1=必須の次の親子、2=任意先読み、3=失効した要求。</summary>
        protected int GenerationDemandRank(int slot){
            if(!this.VisibleGenerationFirst||this.visibleGenerationFrame<0)return 0;
            if(!this.TryGetSlotFrame(slot,out var frame))return 3;var key=frame.Key;
            if(key.Level==0||this.pinned.Contains(key)||this.pinnedPath.Contains(key)||this.visibleGenerationFrame>=Time.frameCount-2&&this.visibleGenerationDemand.Contains(key))return 0;
            if(this.requiredGenerationFrontier.Contains(key))return 1;
            if(this.predictionFrame>=Time.frameCount-1&&this.predictionWanted.Contains(key))return 2;
            return 3;
        }
        private void RequestRequiredGenerationFrontier(float priority){
            this.requiredGenerationFrontier.Clear();
            this.missingAncestorCache.Clear();
            // 選ばれた葉がReadyでも、その親子cutを成立させる兄弟・祖先は未生成になり得る。
            foreach(var leaf in this.requiredWanted){
                if(this.IsReady(in leaf))continue;var next=this.FirstMissingAncestor(in leaf);
                if(next.Level==0)this.requiredGenerationFrontier.Add(next);
                else{var parent=next.Parent();for(int child=0;child<4;child++)this.requiredGenerationFrontier.Add(parent.Child(child));}
            }
            // 同じcutでも前段階の未割当要求を残さない。
            this.requiredRelease.Clear();foreach(var pair in this.requests)if(pair.Value<0&&this.requiredWanted.Contains(pair.Key)&&!this.requiredGenerationFrontier.Contains(pair.Key)&&!this.predictionWanted.Contains(pair.Key))this.requiredRelease.Add(pair.Key);
            foreach(var old in this.requiredRelease)this.requests.Remove(old);
            foreach(var key in this.requiredGenerationFrontier){if(this.slotByKey.ContainsKey(key))this.Touch(in key);else this.Request(in key,-.001f/(1+priority));}
        }
        private void ResetGenerationDemand(){this.visibleGenerationDemand.Clear();this.requiredGenerationFrontier.Clear();this.visibleGenerationFrame=-1;this.collectingVisibleGeneration=false;}
    }
}

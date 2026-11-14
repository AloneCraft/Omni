using System;
using System.Collections.Generic;
using UnityEngine;
namespace VirtualGeometry.World{
    /// <summary>描画を変更しない先読み結果。必須経路では選択上限と予約容量不足を区別する。</summary>
    public readonly struct PlanetPredictionResult{
        public readonly int Required,Missing;
        public readonly bool BudgetLimited;
        public readonly bool SelectionLimited,AdmissionLimited,TemporarilyBlocked;
        public readonly int ClosureRequired,NewSlots;
        public bool Ready=>this.Missing==0&&!this.BudgetLimited;
        public PlanetPredictionResult(int required,int missing,bool budget):this(required,missing,budget,budget,false,0,0,false){}
        public PlanetPredictionResult(int required,int missing,bool budget,bool selectionLimited,bool admissionLimited,int closureRequired,int newSlots,bool temporarilyBlocked=false){
            this.Required=required;this.Missing=missing;this.BudgetLimited=budget;this.SelectionLimited=selectionLimited;this.AdmissionLimited=admissionLimited;
            this.ClosureRequired=closureRequired;this.NewSlots=newSlots;this.TemporarilyBlocked=temporarilyBlocked;
        }
    }
    public abstract partial class PlanetLayerSource{
        private PlanetCellSelector predictionSelector;
        private readonly List<PlanetCellKey> predictionSelection=new List<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> predictionHistory=new HashSet<PlanetCellKey>(),predictionRefined=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> predictionWanted=new HashSet<PlanetCellKey>(),predictionOwned=new HashSet<PlanetCellKey>();
        private readonly Dictionary<PlanetCellKey,double> predictionStarted=new Dictionary<PlanetCellKey,double>();
        private int predictionFrame=-1;
        private PredictionResidency predictionResidency;
        private readonly Dictionary<PlanetCellKey,PlanetCellKey> missingAncestorCache=new Dictionary<PlanetCellKey,PlanetCellKey>();
        private readonly List<PlanetCellKey> missingAncestorWalk=new List<PlanetCellKey>();
        private PlanetCellKey FirstMissingAncestor(in PlanetCellKey leaf){
            this.missingAncestorWalk.Clear();var next=leaf;
            while(true){
                if(this.missingAncestorCache.TryGetValue(next,out var cached)){next=cached;break;}
                this.missingAncestorWalk.Add(next);if(next.Level==0)break;var parent=next.Parent();if(this.IsReady(in parent))break;next=parent;
            }
            foreach(var key in this.missingAncestorWalk)this.missingAncestorCache[key]=next;return next;
        }
        /// <summary>SolarSystem等、明示した利用者だけが予測要求を使う。既存の描画選択には影響しない。</summary>
        public bool PredictionEnabled{get;set;}
        public int PredictionCapacity=>Math.Max(0,this.PoolCapacity/10);
        /// <summary>
        /// 先読み(<see cref="Predict"/>・<see cref="PredictRequired"/>)が細分化してよい深さ。負(既定)なら制限なし(理想の cut)。
        /// 0 以上なら、生成済みの Cell からこの段数先の Cell までしか選ばない(描画の選択が 1 段ずつ降りるのと同じ形)。
        /// まだ作っていない Cell は、高さの範囲が分からないので起伏の振幅いっぱいの保守的な範囲で選ばれる。カメラが振幅より地表に近いと、
        /// その範囲がカメラを含んで画面誤差が無限になり、最も細かい段まで選んでしまう(EarthToMoon の降下で描画の約 6 倍の Cell)。
        /// 深さを限れば、生成済みの Cell の実際の範囲で次の段を決められる。高さの範囲を返せる供給元(UseLocalHeightBounds)では要らない。
        /// </summary>
        public int PredictionLevelsBeyondGenerated{get;set;}=-1;
        public int PredictionOwnedCells=>this.predictionOwned.Count;
        public IReadOnlyList<PlanetCellKey> PredictedSelection=>this.predictionSelection;
        public double LastPredictionLatencySeconds{get;private set;}=-1;
        private sealed class PredictionResidency:IPlanetCellResidency{
            private readonly PlanetLayerSource owner;
            public PredictionResidency(PlanetLayerSource owner){this.owner=owner;}
            // 生成の有無とは独立に理想cutを求める。実際の要求は祖先から別途行う。
            // PredictionLevelsBeyondGenerated が 0 以上なら、生成済みの Cell からその段数先までに限る。
            public bool IsReady(in PlanetCellKey key){
                int limit=this.owner.PredictionLevelsBeyondGenerated;
                if(limit<0)return true;
                var next=key;
                for(int i=0;i<=limit;i++){
                    if(next.Level==0||this.owner.IsReady(in next))return true;
                    next=next.Parent();
                }
                return false;
            }
            public void Request(in PlanetCellKey key,float priority){}
            public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
                // 高さ到着前に予測した原点と、生成時に確定した原点を混在させない。
                if(this.owner.slotByKey.TryGetValue(key,out int slot))this.owner.predictionSelector.SetResidentFrame(in this.owner.cellFrames[slot]);
                return this.owner.TryGetBounds(in key,out offset,out radius);
            }
        }
        /// <summary>将来Viewの必要Cellを調べ、低優先度で生成を予約する。実描画の履歴・選択・診断を変更しない。</summary>
        public PlanetPredictionResult Predict(in PlanetSelectionView view,float priority=0.25f){
            using var measure=PlanetTerrainGenerationMarkers.Optional.Auto();
            if(!this.PredictionEnabled||this.selector==null||this.keyBySlot==null)return default;
            if(this.predictionFrame!=Time.frameCount){this.predictionWanted.Clear();this.predictionFrame=Time.frameCount;}
            if(this.predictionSelector==null){this.predictionSelector=this.CreateSelector(this.selector.MaximumLevel,this.selector.SkirtQuads);this.predictionResidency=new PredictionResidency(this);}
            var planner=this.predictionSelector;
            planner.TargetPixels=this.EffectiveTargetPixels;planner.Hysteresis=0;planner.ProceduralSourceMeters=this.selector.ProceduralSourceMeters;planner.ErrorMetric=this.selector.ErrorMetric;planner.MinimumGrazingSine=this.selector.MinimumGrazingSine;
            planner.MaximumSelectedCells=this.selector.MaximumSelectedCells;planner.ContactRegions=this.contactRegions;
            planner.Select(in view,this.predictionResidency,this.predictionHistory,this.predictionSelection,this.predictionRefined);
            int missing=0;bool limited=planner.LastBudgetLimitedRefinements>0;
            this.missingAncestorCache.Clear();
            foreach(var key in this.predictionSelection){
                if(this.IsReady(in key)){
                    if(this.predictionStarted.TryGetValue(key,out double start)){this.LastPredictionLatencySeconds=Math.Max(0,Time.realtimeSinceStartupAsDouble-start);this.predictionStarted.Remove(key);}
                    this.Touch(in key);
                }else{
                    missing++;if(!this.predictionStarted.ContainsKey(key))this.predictionStarted[key]=Time.realtimeSinceStartupAsDouble;
                    // 最初の未準備の祖先の4兄弟を揃える。深い葉だけ作っても描画はそこへ降りられない。
                    PlanetCellKey next=this.FirstMissingAncestor(in key);
                    if(next.Level==0){limited|=!this.RequestPrediction(in next,priority);}
                    else{var parent=next.Parent();for(int i=0;i<4;i++){var child=parent.Child(i);limited|=!this.RequestPrediction(in child,priority);}}
                }
            }
            // 使われなくなった経路の遅延記録を無限に蓄積しない。
            if(this.predictionStarted.Count>this.PoolCapacity*2)this.predictionStarted.Clear();
            return new PlanetPredictionResult(this.predictionSelection.Count,missing,limited);
        }
        protected bool IsPredictionOnly(in PlanetCellKey key)=>this.predictionOwned.Contains(key);
        private bool RequestPrediction(in PlanetCellKey key,float priority){
            if(this.slotByKey.ContainsKey(key)){this.Touch(in key);if(this.predictionOwned.Contains(key))this.predictionWanted.Add(key);return true;}
            if(this.predictionWanted.Contains(key))return true;
            if(this.predictionWanted.Count>=this.PredictionCapacity)return false;
            this.predictionWanted.Add(key);
            // 負の優先度は通常の描画/接地要求より常に後。通常要求が同じキーを昇格できる。
            this.Request(in key,-1f/(1f+Mathf.Max(0,priority)));
            return true;
        }
        private bool TryAllocatePrediction(out int slot){
            slot=-1;
            if(this.predictionOwned.Count>=this.PredictionCapacity&&!this.TryEvictPrediction())return false;
            if(this.TryAllocateSlot(out slot))return true;
            return this.TryEvictPrediction()&&this.TryAllocateSlot(out slot);
        }
        private bool TryEvictPrediction(){
            if(this.GpuResidencyReaders>0||this.gpuRetirementTracker!=null)return false;
            PlanetCellKey remove=default;int found=-1;
            foreach(var key in this.predictionOwned){
                if(this.predictionWanted.Contains(key)||this.requiredWanted.Contains(key)||this.pinned.Contains(key)||this.pinnedPath.Contains(key)||this.HasAllocatedChild(in key))continue;
                if(this.slotByKey.TryGetValue(key,out int slot)&&this.touchedFrame[slot]<Time.frameCount){found=slot;remove=key;break;}
            }
            if(found<0)return false;
            this.evictionCandidatesBuilt=false;this.predictionOwned.Remove(remove);this.slotByKey.Remove(remove);this.used[found]=false;this.ReleaseSlot(found);this.Evictions++;
            return true;
        }
        /// <summary>経路取消・セッション変更。実描画で使う資源は解放せず予測要求だけを失効させる。</summary>
        public void CancelPrediction(){foreach(var key in this.predictionWanted){if(!this.requiredWanted.Contains(key)&&this.requests.TryGetValue(key,out float priority)&&priority<0)this.requests.Remove(key);}this.predictionWanted.Clear();this.predictionStarted.Clear();this.predictionSelection.Clear();this.predictionFrame=-1;}
        private void ResetPrediction(){this.ResetDrawableCutProbe();this.CancelPrediction();this.CancelRequiredPrediction();this.predictionOwned.Clear();this.predictionSelector=null;this.predictionResidency=null;this.LastPredictionLatencySeconds=-1;}
    }
}

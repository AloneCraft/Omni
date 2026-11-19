using System;
using System.Collections.Generic;
using UnityEngine;

namespace VirtualGeometry.World{
    public abstract partial class PlanetLayerSource{
        private readonly HashSet<PlanetCellKey> requiredWanted=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> requiredSelection=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> requiredCandidate=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> requiredCandidateSelection=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> requiredProtected=new HashSet<PlanetCellKey>();
        private readonly List<PlanetCellKey> requiredRelease=new List<PlanetCellKey>();
        private bool requiredSelectionLimited;

        /// <summary>SolarSystemの直近経路で、描画・接地とは別に保護した生成用の集合。</summary>
        public int RequiredReservationCells=>this.requiredWanted.Count;
        public int RequiredReservationGeneration{get;private set;}
        public IReadOnlyCollection<PlanetCellKey> RequiredSelection=>this.requiredSelection;

        /// <summary>既存予約の生成だけを進める。新しいViewの移動許可には必ずPredictRequiredで再検証する。</summary>
        public PlanetPredictionResult PollRequired(int generation,float priority=1f){
            using var measure=PlanetTerrainGenerationMarkers.RequiredPoll.Auto();
            if(!float.IsFinite(priority)||priority<0)throw new ArgumentOutOfRangeException(nameof(priority));
            if(!this.PredictionEnabled||generation!=this.RequiredReservationGeneration||this.requiredWanted.Count==0)
                return new PlanetPredictionResult(0,1,true,false,true,0,0);
            int missing=0,newSlots=0;
            foreach(var key in this.requiredWanted){if(!this.IsReady(in key))missing++;if(this.slotByKey.ContainsKey(key))this.Touch(in key);else newSlots++;}
            if(this.VisibleGenerationFirst)this.RequestRequiredGenerationFrontier(priority);
            else foreach(var key in this.requiredWanted)if(!this.slotByKey.ContainsKey(key))this.Request(in key,-.001f/(1+priority));
            return new PlanetPredictionResult(this.requiredSelection.Count,missing,false,this.requiredSelectionLimited,false,this.requiredWanted.Count,newSlots);
        }

        /// <summary>
        /// 直近の移動先を通常描画と同じ選択予算で評価し、葉と生成に必要な祖先・4兄弟をまとめて予約する。
        /// appendは同じ経路区間の複数Viewを結合するときだけtrue。容量不足なら前の予約を維持し、部分予約しない。
        /// </summary>
        public PlanetPredictionResult PredictRequired(in PlanetSelectionView view,float priority=1f,bool append=false){
            using var measure=PlanetTerrainGenerationMarkers.Required.Auto();
            if(!this.PredictionEnabled||this.selector==null||this.keyBySlot==null){return new PlanetPredictionResult(0,1,true,false,true,0,0);}
            if(!float.IsFinite(priority)||priority<0){throw new ArgumentOutOfRangeException(nameof(priority));}
            if(!append){this.requiredCandidate.Clear();this.requiredCandidateSelection.Clear();this.requiredSelectionLimited=false;}
            if(this.predictionSelector==null){this.predictionSelector=this.CreateSelector(this.selector.MaximumLevel,this.selector.SkirtQuads);this.predictionResidency=new PredictionResidency(this);}
            var planner=this.predictionSelector;
            planner.TargetPixels=this.EffectiveTargetPixels;planner.Hysteresis=0;planner.ProceduralSourceMeters=this.selector.ProceduralSourceMeters;
            planner.ErrorMetric=this.selector.ErrorMetric;planner.MinimumGrazingSine=this.selector.MinimumGrazingSine;
            planner.MaximumSelectedCells=this.selector.MaximumSelectedCells;planner.ContactRegions=this.contactRegions;
            planner.Select(in view,this.predictionResidency,this.predictionHistory,this.predictionSelection,this.predictionRefined);
            this.requiredSelectionLimited|=planner.LastBudgetLimitedRefinements>0;
            foreach(var key in this.predictionSelection){this.requiredCandidateSelection.Add(key);this.AddRequiredClosure(in key);}
            int missing=0,newSlots=0;
            foreach(var key in this.requiredCandidate){if(!this.IsReady(in key)){missing++;}if(!this.slotByKey.ContainsKey(key)){newSlots++;}}
            this.CollectRequiredProtection();
            int reclaimable=0,pendingReclaimable=0;
            bool readers=this.GpuResidencyReaders>0||this.gpuRetirementTracker!=null;
            // 入場はGPUの将来回収容量も数える。旧予約を維持したまま空きだけを待つと、
            // その旧予約が退役を拒否する循環になる。実際の解放・割当は従来のfence/reader保護に従う。
            {
                for(int slot=0;slot<this.used.Length;slot++){
                    if(!this.used[slot]){continue;}
                    var key=this.keyBySlot[slot];
                    if(key.Level>0&&!this.requiredCandidate.Contains(key)&&!this.requiredProtected.Contains(key)){
                        if(this.IsSlotGenerationPending(slot)){pendingReclaimable++;}
                        else if(this.gpuRetirementTracker==null||this.IsReady(in key)){reclaimable++;}
                    }
                }
            }
            bool limited=newSlots>this.FreeSlots+reclaimable;
            if(limited){return new PlanetPredictionResult(this.requiredCandidateSelection.Count,missing,true,this.requiredSelectionLimited,true,this.requiredCandidate.Count,newSlots,newSlots<=this.FreeSlots+reclaimable+pendingReclaimable);}
            this.requiredRelease.Clear();
            foreach(var old in this.requiredWanted){if(!this.requiredCandidate.Contains(old)){this.requiredRelease.Add(old);}}
            foreach(var old in this.requiredRelease){
                if(!this.predictionWanted.Contains(old)&&this.requests.TryGetValue(old,out float oldPriority)&&oldPriority<0){this.requests.Remove(old);}
            }
            bool changed=!this.requiredWanted.SetEquals(this.requiredCandidate);
            this.requiredWanted.Clear();this.requiredWanted.UnionWith(this.requiredCandidate);
            this.requiredSelection.Clear();this.requiredSelection.UnionWith(this.requiredCandidateSelection);
            if(changed){this.RequiredReservationGeneration++;}
            if(this.VisibleGenerationFirst)this.RequestRequiredGenerationFrontier(priority);
            else foreach(var key in this.requiredWanted){
                if(this.slotByKey.ContainsKey(key)){this.Touch(in key);}
                else{this.Request(in key,-.001f/(1+priority));}
            }
            foreach(var key in this.requiredSelection){
                if(this.IsReady(in key)){
                    if(this.predictionStarted.TryGetValue(key,out double start)){this.LastPredictionLatencySeconds=Math.Max(0,Time.realtimeSinceStartupAsDouble-start);this.predictionStarted.Remove(key);}
                }else if(!this.predictionStarted.ContainsKey(key)){this.predictionStarted[key]=Time.realtimeSinceStartupAsDouble;}
            }
            // 選択上限は通常描画と同じ粗いcutとして収束している。未生成と予約不足だけが進行を止める。
            return new PlanetPredictionResult(this.requiredSelection.Count,missing,false,this.requiredSelectionLimited,false,this.requiredWanted.Count,newSlots,readers&&newSlots>this.FreeSlots);
        }

        private void AddRequiredClosure(in PlanetCellKey leaf){
            if(this.requiredCandidate.Contains(leaf)){return;}
            var key=leaf;
            while(key.Level>0){
                var parent=key.Parent();
                bool covered=this.requiredCandidate.Contains(parent);
                for(int child=0;child<4;child++){this.requiredCandidate.Add(parent.Child(child));}
                if(covered){return;}
                key=parent;
            }
            this.requiredCandidate.Add(key);
        }

        private void CollectRequiredProtection(){
            if(this.flushingRequests&&this.requiredProtectionCached)return;
            using var measure=PlanetTerrainGenerationMarkers.RequiredProtection.Auto();
            this.requiredProtected.Clear();this.requiredProtected.UnionWith(this.pinned);this.requiredProtected.UnionWith(this.pinnedPath);
            this.drawSet?.CollectRecentSelection(this.requiredProtected,Time.frameCount-1);
            // 描画中の葉の親も保持する。細分化の生成中に粗い覆いを失わない。
            this.requiredRelease.Clear();this.requiredRelease.AddRange(this.requiredProtected);
            foreach(var leaf in this.requiredRelease){var key=leaf;while(key.Level>0){key=key.Parent();this.requiredProtected.Add(key);}}
            if(this.flushingRequests)this.requiredProtectionCached=true;
        }

        private bool TryAllocateRequired(out int slot){
            using var measure=PlanetTerrainGenerationMarkers.RequiredAllocation.Auto();
            if(this.TryAllocateSlot(out slot)){return true;}
            if(this.GpuResidencyReaders>0||this.gpuRetirementTracker!=null){return false;}
            this.CollectRequiredProtection();
            int oldest=int.MaxValue,best=-1;
            for(int i=0;i<this.used.Length;i++){
                if(!this.used[i]||this.IsSlotGenerationPending(i)){continue;}
                var key=this.keyBySlot[i];
                if(key.Level==0||this.requiredWanted.Contains(key)||this.requiredProtected.Contains(key)||this.HasAllocatedChild(in key)){continue;}
                if(this.touchedFrame[i]<oldest){oldest=this.touchedFrame[i];best=i;}
            }
            if(best<0){slot=-1;return false;}
            var evicted=this.keyBySlot[best];this.predictionOwned.Remove(evicted);this.slotByKey.Remove(evicted);this.used[best]=false;
            this.evictionCandidatesBuilt=false;
            this.ReleaseSlot(best);this.Evictions++;
            return this.TryAllocateSlot(out slot);
        }

        /// <summary>経路取消・Camera/地表世代の変更時に必須予約だけを解除する。現在の描画と生成結果は維持する。</summary>
        public void CancelRequiredPrediction(){
            this.requiredGenerationFrontier.Clear();
            foreach(var key in this.requiredWanted){if(!this.predictionWanted.Contains(key)&&this.requests.TryGetValue(key,out float priority)&&priority<0){this.requests.Remove(key);}}
            if(this.requiredWanted.Count>0){this.RequiredReservationGeneration++;}
            this.requiredWanted.Clear();this.requiredSelection.Clear();this.requiredCandidate.Clear();this.requiredCandidateSelection.Clear();this.requiredProtected.Clear();this.requiredSelectionLimited=false;
        }
    }
}

using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    public abstract partial class PlanetLayerSource{
        private object gpuSelectionContactToken=new object();
        /// <summary>
        /// 準備済みcutでGPUの誤差判定と分割1回を実行し、不足する子を実Layerへ要求する。
        /// 継ぎ目許可はcontrolsで明示する。CPUが準備する相対bounds/Display入力と全候補readbackは移行用で、描画cutは自動で切り替えない。
        /// trueではcallbackを1度呼ぶ。errorまたはCanPublish=falseなら前の準備済みcutを維持する。
        /// </summary>
        public bool TryRefineGpuSelection(int consumer,IReadOnlyList<PlanetCellKey> cut,IReadOnlyList<PlanetGpuSelectionControl> controls,in PlanetSelectionView view,
            int leafBudget,int requestCapacity,Action<PlanetGpuSelectionRound,string> complete,out string reason){
            reason=null;
            if(cut==null||controls==null||cut.Count<1||cut.Count>4096||cut.Count!=controls.Count||complete==null||leafBudget<0||requestCapacity<0||requestCapacity>cut.Count){throw new ArgumentException("Invalid Layer GPU selection round");}
            if(selector==null||DeferredGenerationLeases==null||!isActiveAndEnabled){reason="Layer pool unavailable";return false;}
            // 前のGPU読取りが残る間は、Logical差分やDisplay写像を再計算しない。
            if(gpuResidencyMirrors.TryGetValue(consumer,out var pendingMirror)&&pendingMirror.Pending){reason="resident mirror readback pending";GpuResidencyReason=reason;return false;}
            PlanetGpuSelectionRoundInput input;var indices=new Dictionary<PlanetGpuKey,int>();
            try{
                var gpuView=new PlanetGpuSelectionView(selector,in view);var nodes=new PlanetGpuFrontierNode[cut.Count];var samples=new PlanetGpuSelectionSample[cut.Count];
                for(int i=0;i<cut.Count;i++){
                    var key=cut[i];var control=controls[i];if(((uint)control&~14u)!=0){throw new ArgumentException("Unknown GPU selection control");}
                    if(key.Level>MaximumLevel||!slotByKey.TryGetValue(key,out int slot)||!IsReady(in key)){reason="GPU selection input is not a current ready cell: "+key;return false;}
                    var frame=cellFrames[slot];
                    if(!LogicalVector3.TrySubtract(in frame.Origin,in view.CameraLocal,out var delta)||!delta.TryToFloat3(out float3 relative)){reason="GPU selection relative origin unavailable";return false;}
                    Vector3 offset;float radius;
                    if(actualValid[slot]){var bound=actualBounds[slot];offset=bound;radius=bound.w;}else{selector.Bounds(in key,out offset,out radius);}
                    Vector3 center=(Vector3)relative+offset,up=selector.Extent>0?Vector3.up:frame.ApproximateOrigin.normalized;
                    if(pinned.Contains(key)){control|=PlanetGpuSelectionControl.Locked;}
                    var sample=new PlanetGpuSelectionSample{CenterRadius=new Vector4(center.x,center.y,center.z,radius),UpQuad=new Vector4(up.x,up.y,up.z,selector.QuadArc(key.Level)),Control=new uint4((uint)control,0,(uint)i,0)};
                    if(view.Display!=null&&view.Display.TryMap(center,radius,out var mapped,out float scale,out float cullRadius,out float errorRadius)){
                        sample.DisplayPositionScale=new Vector4(mapped.x,mapped.y,mapped.z,scale);sample.DisplayRadii=new Vector4(cullRadius,errorRadius,view.Display.NearPlane,0);sample.Control.y=1;
                    }
                    var gpuKey=PlanetGpuKey.FromKey(key);nodes[i]=new PlanetGpuFrontierNode{Key=gpuKey,Slot=(uint)slot,Generation=(uint)slotVersion[slot],Anchor=0};samples[i]=sample;indices.Add(gpuKey,i);
                }
                input=new PlanetGpuSelectionRoundInput(nodes,samples,gpuView,leafBudget,Math.Min(PoolCapacity,cut.Count*4),requestCapacity,1,MaximumLevel);
            }catch(Exception error){reason=error.Message;return false;}
            if(!TryPrepareGpuResidencyMirror(consumer,out var mirror,out reason)){return false;}
            var owner=gpuResidencyReadOwner;var contact=gpuSelectionContactToken;int budgetAtStart=selector.MaximumSelectedCells;owner.Readers++;
            try{
                bool accepted=mirror.TryRefine(input,(round,error)=>{
                    try{
                        bool current=this!=null&&isActiveAndEnabled&&ReferenceEquals(owner,gpuResidencyReadOwner);
                        if(!current){error="Layer GPU selection snapshot retired";}
                        else if(!ReferenceEquals(contact,gpuSelectionContactToken)){error="GPU selection contact registration changed";}
                        else if(selector.TargetPixels!=input.View.TargetPixels||selector.ErrorMetric!=input.View.ErrorMetric||selector.Hysteresis!=input.View.Hysteresis||selector.MinimumGrazingSine!=input.View.MinimumGrazingSine||selector.MaximumSelectedCells!=budgetAtStart){error="GPU selection settings changed";}
                        if(error==null&&round!=null){
                            // snapshotの世代だけでなく、接地昇格等による現在のreadyも再検査してから要求を適用する。
                            foreach(var node in input.Nodes){if(!CurrentGpuSelectionNode(in node)){error="GPU selection parent changed before completion";break;}}
                            if(error==null&&round.Frontier.CanPublish){foreach(var node in round.Frontier.Candidate){if(!CurrentGpuSelectionNode(in node)){error="GPU selection child changed before completion";break;}}}
                            var pending=new List<KeyValuePair<PlanetCellKey,float>>();
                            if(error==null){foreach(var request in round.Frontier.Requests){
                                if(!indices.TryGetValue(request.Parent,out int i)){error="GPU split request parent is outside the input cut";break;}
                                var parent=request.Parent.ToKey();float priority=round.Decisions[i].Error;
                                for(int child=0;child<4;child++){if((request.MissingMask&(1u<<child))!=0){pending.Add(new KeyValuePair<PlanetCellKey,float>(parent.Child(child),priority));}}
                            }}
                            if(error==null){
                                foreach(var node in input.Nodes){var key=node.Key.ToKey();Touch(in key);if(key.Level<MaximumLevel){for(int child=0;child<4;child++){var next=key.Child(child);Touch(in next);}}}
                                foreach(var request in pending){var key=request.Key;Request(in key,request.Value);}
                            }
                        }
                        if(error!=null){round?.Reject(error);}complete(round,error);
                    }finally{owner.Readers--;}
                },out reason);
                if(!accepted){owner.Readers--;}
                else{LastGpuResidencyTablePatchEntries=mirror.LastTablePatchEntries;LastGpuResidencyReadyPatchEntries=mirror.LastReadyPatchEntries;}
                GpuResidencyReason=reason;return accepted;
            }catch(Exception error){owner.Readers--;reason=error.Message;GpuResidencyReason=reason;return false;}
        }
        private bool CurrentGpuSelectionNode(in PlanetGpuFrontierNode node){
            var key=node.Key.ToKey();return slotByKey.TryGetValue(key,out int slot)&&slot==(int)node.Slot&&(uint)slotVersion[slot]==node.Generation&&IsReady(in key);
        }
    }
}

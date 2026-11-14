using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.World{
    [Flags] public enum PlanetGpuSelectionControl:uint{None=0,SeamsAllow=2,Locked=4,PreviouslyRefined=8}
    /// <summary>Logicalの差を取った後のcamera相対bounds。Displayの結果は移行中はCPUから渡す。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuSelectionSample{
        public const int Stride=80;
        public Vector4 CenterRadius,UpQuad,DisplayPositionScale,DisplayRadii;
        public uint4 Control;
    }
    /// <summary>GPUが求めた画素誤差と分割hint。Visible=falseのnodeも被覆のため親として候補に残る。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuSelectionDecision{
        public const int Stride=16;
        public float Error;public uint Hint,Visible,Ordinal;
    }
    /// <summary>1 roundの有限なview定数。planesと写像の値は送信時に固定し、別viewの再利用で混ぜない。</summary>
    public sealed class PlanetGpuSelectionView{
        internal readonly Vector4 Projection,Threshold,CameraCull;
        internal readonly Matrix4x4 LocalToCull;
        internal readonly Vector4[] PhysicalPlanes,ViewerPlanes;
        internal readonly int PhysicalPlaneCount,ViewerPlaneCount;
        internal readonly float HorizonDistance;
        public float TargetPixels=>Threshold.x;
        public float Hysteresis=>Threshold.y;
        public PlanetErrorMetric ErrorMetric=>(PlanetErrorMetric)(int)Threshold.w;
        public float MinimumGrazingSine=>Projection.w;
        public PlanetGpuSelectionView(PlanetCellSelector selector,in PlanetSelectionView view){
            if(selector==null||!float.IsFinite(view.ProjectionScale)||view.ProjectionScale<=0||!float.IsFinite(view.MaximumScale)||view.MaximumScale<=0||
                !float.IsFinite(view.NearPlane)||view.NearPlane<0||(!view.Orthographic&&view.NearPlane==0)||!float.IsFinite(selector.TargetPixels)||selector.TargetPixels<=0||
                !float.IsFinite(selector.Hysteresis)||selector.Hysteresis<0||selector.Hysteresis>.5f||!float.IsFinite(selector.MinimumGrazingSine)||selector.MinimumGrazingSine<=0||selector.MinimumGrazingSine>1||
                (selector.ErrorMetric!=PlanetErrorMetric.QuadSize&&selector.ErrorMetric!=PlanetErrorMetric.ProjectedArea)){throw new ArgumentException("Invalid GPU selection view");}
            LocalToCull=view.LocalToCull;for(int i=0;i<16;i++){if(!float.IsFinite(LocalToCull[i])){throw new ArgumentException("Non-finite cull transform");}}
            CameraCull=view.CameraCull;if(!float.IsFinite(CameraCull.x)||!float.IsFinite(CameraCull.y)||!float.IsFinite(CameraCull.z)){throw new ArgumentException("Non-finite cull camera");}
            Projection=new Vector4(view.MaximumScale,view.ProjectionScale,view.NearPlane,selector.MinimumGrazingSine);
            Threshold=new Vector4(selector.TargetPixels,selector.Hysteresis,view.Orthographic?1:0,(float)selector.ErrorMetric);
            PhysicalPlanes=CopyPlanes(view.CullPlanes,out PhysicalPlaneCount);ViewerPlanes=CopyPlanes(view.Display?.ViewerPlanes,out ViewerPlaneCount);
            HorizonDistance=-1;
            if(view.HorizonCulling&&!view.Orthographic&&selector.Extent==0&&view.Display==null){
                float occluder=selector.Radius-selector.HeightAmplitude,outer=selector.Radius+selector.HeightAmplitude,above=view.CameraAltitude+selector.HeightAmplitude;
                if(above>0&&float.IsFinite(above)){float limit=Mathf.Sqrt(above*(above+2*occluder))+Mathf.Sqrt((outer-occluder)*(outer+occluder));if(float.IsFinite(limit)){HorizonDistance=limit;}}
            }
        }
        private static Vector4[] CopyPlanes(Plane[] input,out int count){
            count=input?.Length??0;if(count>6){throw new ArgumentException("GPU selection supports at most six planes per space");}var output=new Vector4[6];
            for(int i=0;i<count;i++){var p=input[i];var v=new Vector4(p.normal.x,p.normal.y,p.normal.z,p.distance);for(int j=0;j<4;j++){if(!float.IsFinite(v[j])){throw new ArgumentException("Non-finite cull plane");}}output[i]=v;}
            return output;
        }
        internal void Bind(CommandBuffer command,ComputeShader shader){
            command.SetComputeVectorParam(shader,"_PlanetProjection",Projection);command.SetComputeVectorParam(shader,"_PlanetThreshold",Threshold);command.SetComputeVectorParam(shader,"_PlanetCameraCull",CameraCull);
            command.SetComputeMatrixParam(shader,"_PlanetLocalToCull",LocalToCull);command.SetComputeVectorArrayParam(shader,"_PlanetPhysicalPlanes",PhysicalPlanes);command.SetComputeVectorArrayParam(shader,"_PlanetViewerPlanes",ViewerPlanes);
            command.SetComputeIntParam(shader,"_PlanetPhysicalPlaneCount",PhysicalPlaneCount);command.SetComputeIntParam(shader,"_PlanetViewerPlaneCount",ViewerPlaneCount);command.SetComputeFloatParam(shader,"_PlanetHorizonDistance",HorizonDistance);
        }
    }
    /// <summary>重複/祖先子孫の重なりを検査した1 round入力。全cutの最終controllerではない。</summary>
    public sealed class PlanetGpuSelectionRoundInput{
        internal readonly PlanetGpuFrontierNode[] Nodes;
        internal readonly PlanetGpuSelectionSample[] Samples;
        public readonly PlanetGpuSelectionView View;
        public readonly int LeafBudget,OutputCapacity,RequestCapacity,AnchorCount,MaximumLevel;
        public int Count=>Nodes.Length;
        public PlanetGpuSelectionRoundInput(PlanetGpuFrontierNode[] nodes,PlanetGpuSelectionSample[] samples,PlanetGpuSelectionView view,int leafBudget,int outputCapacity,int requestCapacity,int anchorCount,int maximumLevel){
            if(nodes==null||samples==null||view==null||nodes.Length<1||nodes.Length>4096||nodes.Length!=samples.Length||leafBudget<0||outputCapacity<1||outputCapacity>nodes.Length*4||requestCapacity<0||requestCapacity>nodes.Length||anchorCount<1||maximumLevel<0||maximumLevel>94){throw new ArgumentException("Invalid GPU selection round");}
            var keys=new HashSet<PlanetGpuKey>();foreach(var node in nodes){if(!node.Key.IsCanonical||node.Key.Level>maximumLevel||node.Generation==0||node.Anchor>=anchorCount||node.Reserved!=0||!keys.Add(node.Key)){throw new ArgumentException("Invalid or duplicate GPU cut node");}}
            foreach(var node in nodes){var key=node.Key;while(key.Level>0){key=key.Parent();if(keys.Contains(key)){throw new ArgumentException("Overlapping GPU cut ancestors");}}}
            Nodes=(PlanetGpuFrontierNode[])nodes.Clone();Samples=(PlanetGpuSelectionSample[])samples.Clone();View=view;LeafBudget=leafBudget;OutputCapacity=outputCapacity;RequestCapacity=requestCapacity;AnchorCount=anchorCount;MaximumLevel=maximumLevel;
        }
    }
    /// <summary>GPU誤差判定と子への交換結果。拒否時は前の準備済みcutを維持する。</summary>
    public sealed class PlanetGpuSelectionRound{
        public readonly PlanetGpuFrontierResult Frontier;
        public readonly PlanetGpuSelectionDecision[] Decisions;
        public string RejectionReason{get;private set;}
        public bool CanPublish=>RejectionReason==null&&Frontier.CanPublish;
        internal PlanetGpuSelectionRound(PlanetGpuFrontierResult frontier,PlanetGpuSelectionDecision[] decisions){Frontier=frontier;Decisions=decisions;}
        internal void Reject(string reason){RejectionReason=reason;}
    }
    /// <summary>実snapshotの誤差評価→1回の分割→要求を、同じqueueで実行するbounded資源。</summary>
    internal sealed class PlanetGpuSelectionOperation:IPlanetGpuResidencyOperation{
        private readonly PlanetGpuSelectionRoundInput input;
        private readonly Action<PlanetGpuSelectionRound,string> complete;
        private readonly ComputeShader shader;
        private readonly ComputeShader priorityShader;
        private GraphicsBuffer priorityHistogram;
        private GraphicsBuffer nodes,samples,hints,decisions,evaluations,prefixes,sums,offsets,candidate,requests,state,result;
        private readonly int resultWords,requestBase,decisionBase;
        private uint epoch;
        private PlanetGpuSelectionRound output;
        public GraphicsBuffer Completion=>result;
        public PlanetGpuSelectionOperation(PlanetGpuSelectionRoundInput input,Action<PlanetGpuSelectionRound,string> complete){
            this.input=input??throw new ArgumentNullException(nameof(input));this.complete=complete??throw new ArgumentNullException(nameof(complete));
            shader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainSelect");priorityShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainPriority");if(shader==null||priorityShader==null){throw new InvalidOperationException("GPU selection/priority shader unavailable");}
            requestBase=checked(16+12*input.OutputCapacity);decisionBase=checked(requestBase+12*input.RequestCapacity);resultWords=checked(decisionBase+4*input.Count);
            try{
                nodes=Buffer(input.Count,48);nodes.SetData(input.Nodes);samples=Buffer(input.Count,80);samples.SetData(input.Samples);
                hints=Buffer(input.Count,4);decisions=Buffer(input.Count,16);evaluations=Buffer(input.Count,48);prefixes=Buffer(input.Count,8);
                int blocks=(input.Count+255)/256;sums=Buffer(blocks,8);offsets=Buffer(blocks,8);candidate=Buffer(input.OutputCapacity,48);requests=Buffer(Math.Max(1,input.RequestCapacity),48);
                state=Buffer(PlanetGpuPriorityDispatch.StateWords,4);priorityHistogram=Buffer(16,4);result=Buffer(resultWords,4);result.SetData(new uint[resultWords]);
            }catch{Dispose();throw;}
        }
        private static GraphicsBuffer Buffer(int count,int stride)=>new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,stride);
        public void Record(CommandBuffer command,in PlanetGpuResidencySnapshot snapshot){
            epoch=snapshot.Epoch;input.View.Bind(command,shader);
            command.SetComputeIntParam(shader,"_PlanetInputCount",input.Count);command.SetComputeIntParam(shader,"_PlanetLeafBudget",input.LeafBudget);command.SetComputeIntParam(shader,"_PlanetOutputCapacity",input.OutputCapacity);
            command.SetComputeIntParam(shader,"_PlanetRequestCapacity",input.RequestCapacity);command.SetComputeIntParam(shader,"_PlanetAnchorCount",input.AnchorCount);command.SetComputeIntParam(shader,"_PlanetMaximumLevel",input.MaximumLevel);
            command.SetComputeIntParam(shader,"_PlanetRequestBase",requestBase);command.SetComputeIntParam(shader,"_PlanetDecisionBase",decisionBase);
            foreach(string name in new[]{"Reset","GenerateHints","Evaluate","LocalScan","BlockScan","Scatter","Finalize","PackRound"}){
                int k=shader.FindKernel(name);int groups=(input.Count+63)/64;
                if(name!="PackRound"&&name!="LocalScan"){command.SetComputeBufferParam(shader,k,"_PlanetSelectionState",state);}
                switch(name){
                    case "Reset":case "Finalize":groups=1;break;
                    case "GenerateHints":command.SetComputeBufferParam(shader,k,"_PlanetSamples",samples);command.SetComputeBufferParam(shader,k,"_PlanetGeneratedHints",hints);command.SetComputeBufferParam(shader,k,"_PlanetDecisions",decisions);command.SetComputeBufferParam(shader,k,"_PlanetSnapshotStatus",snapshot.Status);break;
                    case "Evaluate":snapshot.Bind(command,shader,k);command.SetComputeBufferParam(shader,k,"_PlanetInputCut",nodes);command.SetComputeBufferParam(shader,k,"_PlanetSplitHints",hints);command.SetComputeBufferParam(shader,k,"_PlanetEvaluations",evaluations);break;
                    case "LocalScan":groups=(input.Count+255)/256;command.SetComputeBufferParam(shader,k,"_PlanetEvaluations",evaluations);command.SetComputeBufferParam(shader,k,"_PlanetLocalPrefixes",prefixes);command.SetComputeBufferParam(shader,k,"_PlanetBlockSums",sums);break;
                    case "BlockScan":groups=1;command.SetComputeBufferParam(shader,k,"_PlanetBlockSums",sums);command.SetComputeBufferParam(shader,k,"_PlanetBlockOffsets",offsets);break;
                    case "Scatter":if(input.Count<=Math.Min(input.LeafBudget,input.OutputCapacity)){PlanetGpuPriorityDispatch.Record(command,priorityShader,shader,input.Count,evaluations,decisions,state,priorityHistogram,prefixes,sums,offsets);}
                        command.SetComputeBufferParam(shader,k,"_PlanetInputCut",nodes);command.SetComputeBufferParam(shader,k,"_PlanetEvaluations",evaluations);command.SetComputeBufferParam(shader,k,"_PlanetLocalPrefixes",prefixes);command.SetComputeBufferParam(shader,k,"_PlanetBlockOffsets",offsets);command.SetComputeBufferParam(shader,k,"_PlanetOutputCut",candidate);command.SetComputeBufferParam(shader,k,"_PlanetRequests",requests);break;
                    case "PackRound":command.SetComputeBufferParam(shader,k,"_PlanetSelectionState",state);command.SetComputeBufferParam(shader,k,"_PlanetOutputCut",candidate);command.SetComputeBufferParam(shader,k,"_PlanetRequests",requests);command.SetComputeBufferParam(shader,k,"_PlanetDecisions",decisions);command.SetComputeBufferParam(shader,k,"_PlanetSnapshotStatus",snapshot.Status);command.SetComputeBufferParam(shader,k,"_PlanetResultWords",result);groups=(Math.Max(16,Math.Max(input.OutputCapacity,Math.Max(input.RequestCapacity,input.Count)))+63)/64;break;
                }
                command.DispatchCompute(shader,k,groups,1,1);
            }
        }
        private static PlanetGpuKey Key(Unity.Collections.NativeArray<uint> words,int at)=>new PlanetGpuKey(words[at],words[at+1],words[at+2],words[at+3],words[at+4],words[at+5],words[at+6],words[at+7]);
        public bool Read(AsyncGPUReadbackRequest request,out string error){
            error=null;if(request.hasError){error="GPU selection round readback failed";return false;}var words=request.GetData<uint>();
            if(words.Length!=resultWords||words[15]!=0x56475244u||words[8]!=0||words[9]!=0||words[10]!=epoch||words[11]!=input.Count||words[12]!=input.OutputCapacity||words[13]!=input.RequestCapacity||words[14]!=decisionBase){error="GPU selection snapshot/header mismatch";return false;}
            uint status=words[0],eligible=words[1],accepted=words[2],raw=words[3],written=words[4],count=words[5],publish=words[6];
            bool valid=(status&103u)==0;
            if((status&~127u)!=0||count>input.OutputCapacity||written>input.RequestCapacity||raw>input.Count||written>raw||eligible>input.Count||accepted>eligible||publish!=(valid?1u:0u)||words[7]!=(valid?(count+63)/64:0)||
                (valid&&(count!=input.Count+3*accepted||count>input.LeafBudget))){error="GPU selection result counters invalid";return false;}
            var cut=new PlanetGpuFrontierNode[count];var pending=new PlanetGpuSplitRequest[written];var choices=new PlanetGpuSelectionDecision[input.Count];
            for(int i=0;i<cut.Length;i++){int at=16+i*12;var key=Key(words,at);uint slot=words[at+8],version=words[at+9],anchor=words[at+10],reserved=words[at+11];
                if(!key.IsCanonical||key.Level>input.MaximumLevel||version==0||anchor>=input.AnchorCount||reserved!=0){error="GPU cut identity invalid";return false;}cut[i]=new PlanetGpuFrontierNode{Key=key,Slot=slot,Generation=version,Anchor=anchor};}
            for(int i=0;i<pending.Length;i++){int at=requestBase+i*12;var key=Key(words,at);uint mask=words[at+8],anchor=words[at+9];
                if(!key.IsCanonical||key.Level>=input.MaximumLevel||mask==0||(mask&~15u)!=0||anchor>=input.AnchorCount||words[at+10]!=epoch||words[at+11]!=0){error="GPU split request invalid";return false;}pending[i]=new PlanetGpuSplitRequest{Parent=key,MissingMask=mask,Anchor=anchor,Epoch=epoch};}
            for(int i=0;i<choices.Length;i++){int at=decisionBase+i*4;float value=BitConverter.Int32BitsToSingle(unchecked((int)words[at]));if(!float.IsFinite(value)||(words[at+1]&~7u)!=0||words[at+2]>1||words[at+3]!=(uint)i){error="GPU error decision invalid";return false;}choices[i]=new PlanetGpuSelectionDecision{Error=value,Hint=words[at+1],Visible=words[at+2],Ordinal=words[at+3]};}
            output=new PlanetGpuSelectionRound(new PlanetGpuFrontierResult(cut,pending,(PlanetGpuFrontierStatus)status,(int)eligible,(int)accepted,(int)raw),choices);return true;
        }
        public void Finish(string error){if(error!=null){output?.Reject(error);}complete(output,error);}
        public void Dispose(){priorityHistogram?.Dispose();priorityHistogram=null;nodes?.Dispose();samples?.Dispose();hints?.Dispose();decisions?.Dispose();evaluations?.Dispose();prefixes?.Dispose();sums?.Dispose();offsets?.Dispose();candidate?.Dispose();requests?.Dispose();state?.Dispose();result?.Dispose();nodes=null;samples=null;hints=null;decisions=null;evaluations=null;prefixes=null;sums=null;offsets=null;candidate=null;requests=null;state=null;result=null;}
    }
}

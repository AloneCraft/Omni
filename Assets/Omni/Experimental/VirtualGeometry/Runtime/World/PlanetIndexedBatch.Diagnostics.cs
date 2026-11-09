using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.World{
    /// <summary>CameraのForwardへ提出した三角形数。画素被覆やGPU時間とは別の、frame付き非同期sample。</summary>
    public readonly struct PlanetIndexedDrawDiagnostics{
        public readonly bool IsValid;
        public readonly int Frame,SelectedCells;
        public readonly uint GridInstances,SkirtInstances;
        public long GridTriangles=>(long)GridInstances*128;
        public long SkirtTriangles=>(long)SkirtInstances*32;
        public long SubmittedTriangles=>GridTriangles+SkirtTriangles;
        private PlanetIndexedDrawDiagnostics(int frame,int selected,uint grid,uint skirt){
            IsValid=true;Frame=frame;SelectedCells=selected;GridInstances=grid;SkirtInstances=skirt;
        }
        /// <summary>固定トポロジーと選択候補容量を満たす間接引数だけをsampleとして受け取る。</summary>
        internal static bool TryDecode(PlanetClusterTopology topology,int selected,int frame,ReadOnlySpan<uint> words,out PlanetIndexedDrawDiagnostics sample){
            sample=default;
            if(selected<0||words.Length!=10||words[0]!=384||words[5]!=96||
                words[2]!=0||words[3]!=0||words[4]!=0||words[7]!=0||words[8]!=0||words[9]!=0||
                words[1]>(long)selected*topology.GridClusterCount||words[6]>(long)selected*(topology.ClusterCount-topology.GridClusterCount)){return false;}
            sample=new PlanetIndexedDrawDiagnostics(frame,selected,words[1],words[6]);return true;
        }
    }

    public sealed partial class PlanetIndexedBatch{
        /// <summary>診断を明示指定したForward batchだけが読む。prepassは有効にしない。</summary>
        public bool CollectDrawDiagnostics{get;set;}
        public PlanetIndexedDrawDiagnostics LastDrawDiagnostics{get;private set;}
        /// <summary>空なら直近の読取りに失敗なし。古い成功sampleのframeは更新しない。</summary>
        public string DrawDiagnosticsError{get;private set;}
        internal long DrawDiagnosticsSequence{get;private set;}
        private static long nextDiagnosticSequence;
        private bool drawDiagnosticInFlight;
        private int lastDiagnosticFrame;
        private bool hasDiagnosticFrame;
        private readonly uint[] diagnosticWords=new uint[10];

        private Action<AsyncGPUReadbackRequest> BeginDrawDiagnostics(int selected,int frame){
            if(disposed||!CollectDrawDiagnostics||drawDiagnosticInFlight||!SystemInfo.supportsAsyncGPUReadback){return null;}
            if(selected<0||selected>SelectedCapacity){throw new ArgumentOutOfRangeException(nameof(selected));}
            if(hasDiagnosticFrame&&(long)frame-lastDiagnosticFrame>=0&&(long)frame-lastDiagnosticFrame<120){return null;}
            hasDiagnosticFrame=true;lastDiagnosticFrame=frame;drawDiagnosticInFlight=true;
            long sequence=++nextDiagnosticSequence;DrawDiagnosticsSequence=sequence;
            return request=>{
                try{
                    if(disposed){return;}
                    if(request.hasError){DrawDiagnosticsError="GPU indirect arguments readback failed";return;}
                    var values=request.GetData<uint>();
                    if(values.Length!=10){DrawDiagnosticsError="GPU indirect arguments length mismatch";return;}
                    for(int i=0;i<10;i++){diagnosticWords[i]=values[i];}
                    if(!PlanetIndexedDrawDiagnostics.TryDecode(Topology,selected,frame,diagnosticWords,out var sample)){
                        DrawDiagnosticsError="GPU indirect arguments violate topology or candidate capacity";return;
                    }
                    LastDrawDiagnostics=sample;DrawDiagnosticsError=null;DrawDiagnosticsSequence=sequence;
                }finally{
                    drawDiagnosticInFlight=false;
                    ReleaseRetiredBuffers();
                }
            };
        }
        /// <summary>retireしたviewの最後のfenceが診断commandも覆った後だけ呼ぶ。</summary>
        internal void ReleaseRetiredDiagnosticsAfterFence(){
            if(disposed&&retainedReaders==0){CancelDrawDiagnostics();}
        }
        private void CancelDrawDiagnostics(){
            drawDiagnosticInFlight=false;
            ReleaseRetiredBuffers();
        }
        /// <summary>Forward draw後のGraph command streamへreadbackを記録する。通常frameでは同期しない。</summary>
        internal void RecordDrawDiagnosticsForGraph(UnsafeCommandBuffer command,int selected,int frame){
            var callback=BeginDrawDiagnostics(selected,frame);if(callback==null){return;}
            try{command.RequestAsyncReadback(Arguments,callback);}catch{CancelDrawDiagnostics();throw;}
        }
        /// <summary>同じqueue規約をネイティブGPU試験で使う入口。</summary>
        internal void RecordDrawDiagnostics(CommandBuffer command,int selected,int frame){
            var callback=BeginDrawDiagnostics(selected,frame);if(callback==null){return;}
            try{command.RequestAsyncReadback(Arguments,callback);}catch{CancelDrawDiagnostics();throw;}
        }
        private (Action<AsyncGPUReadbackRequest> arguments,Action<AsyncGPUReadbackRequest> state,Action cancel) BeginGpuDrawDiagnostics(int frame,uint epoch,uint view,uint anchors){
            if(disposed||!CollectDrawDiagnostics||drawDiagnosticInFlight||!SystemInfo.supportsAsyncGPUReadback){return default;}
            if(hasDiagnosticFrame&&(long)frame-lastDiagnosticFrame>=0&&(long)frame-lastDiagnosticFrame<120){return default;}
            hasDiagnosticFrame=true;lastDiagnosticFrame=frame;drawDiagnosticInFlight=true;
            long sequence=++nextDiagnosticSequence;DrawDiagnosticsSequence=sequence;var args=new uint[10];var header=new uint[6];int remaining=2;bool failed=false,cancelled=false;
            void Receive(AsyncGPUReadbackRequest request,uint[] destination){
                if(cancelled){return;}
                try{
                    if(request.hasError){failed=true;}else{var data=request.GetData<uint>();if(data.Length!=destination.Length){failed=true;}else{for(int i=0;i<data.Length;i++){destination[i]=data[i];}}}
                    if(--remaining!=0||disposed){return;}
                    if(failed){DrawDiagnosticsError="GPU cut diagnostics readback failed";return;}
                    if(header[0]>(uint)SelectedCapacity||header[1]!=epoch||header[2]!=view||header[3]==0||header[4]!=anchors||header[5]!=1){DrawDiagnosticsError="GPU cut diagnostic header is not the submitted view";return;}
                    if(!PlanetIndexedDrawDiagnostics.TryDecode(Topology,(int)header[0],frame,args,out var sample)){DrawDiagnosticsError="GPU cut diagnostic arguments violate topology or capacity";return;}
                    LastDrawDiagnostics=sample;DrawDiagnosticsError=null;DrawDiagnosticsSequence=sequence;
                }finally{if(remaining==0){drawDiagnosticInFlight=false;ReleaseRetiredBuffers();}}
            }
            return (r=>Receive(r,args),r=>Receive(r,header),()=>{cancelled=true;CancelDrawDiagnostics();});
        }
        internal void RecordGpuDrawDiagnosticsForGraph(UnsafeCommandBuffer command,GraphicsBuffer state,int frame,uint epoch,uint view,uint anchors){
            var callbacks=BeginGpuDrawDiagnostics(frame,epoch,view,anchors);if(callbacks.arguments==null){return;}
            try{command.RequestAsyncReadback(Arguments,callbacks.arguments);command.RequestAsyncReadback(state,callbacks.state);}catch{callbacks.cancel();throw;}
        }
        internal void RecordGpuDrawDiagnostics(CommandBuffer command,GraphicsBuffer state,int frame,uint epoch,uint view,uint anchors){
            var callbacks=BeginGpuDrawDiagnostics(frame,epoch,view,anchors);if(callbacks.arguments==null){return;}
            try{command.RequestAsyncReadback(Arguments,callbacks.arguments);command.RequestAsyncReadback(state,callbacks.state);}catch{callbacks.cancel();throw;}
        }
    }
}

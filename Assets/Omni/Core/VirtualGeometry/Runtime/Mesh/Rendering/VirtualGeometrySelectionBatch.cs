using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualizedGeometry{
    /// <summary>
    /// instance ごとの視点の値。VirtualGeometrySelect.compute の VGInstance と同じ並び(256 byte)で、GPU は slot を添字にして読む。
    /// Flags: bit 0 = 描く、bit 1 = 視錐台 cull、bit 2 = 遮蔽 cull、bit 8〜11 = debug 表示。
    /// </summary>
    [StructLayout(LayoutKind.Sequential,Pack=4)]
    internal struct VirtualGeometryInstanceData{
        public const int Stride=272;
        public const uint Active=1u,Frustum=2u,Occlusion=4u;
        public Matrix4x4 ObjectToWorld;
        public Matrix4x4 ViewProjection;
        public Vector4 Plane0,Plane1,Plane2,Plane3,Plane4,Plane5;
        public Vector3 CameraPosition;
        public float MaximumScale;
        public float NearPlane;
        public float TargetErrorPixels;
        public float Hysteresis;
        public uint Flags;
        // 動的な頂点の pool を使う page: この instance の頂点の先頭(可視 index へ足す)と、動的な cluster の bounds の表の位置。
        public uint VertexBase;
        public uint BoundsBase;
        public float BoundsPadding;
        public uint Reserved1;

        public void SetPlane(int index,Vector4 value){
            switch(index){
                case 0:this.Plane0=value;break;case 1:this.Plane1=value;break;case 2:this.Plane2=value;break;
                case 3:this.Plane3=value;break;case 4:this.Plane4=value;break;default:this.Plane5=value;break;
            }
        }
    }

    /// <summary>
    /// 同じ page を同じ camera から描く instance 全部の選択の状態。instance は slot を持ち、状態(細分化・見え方・出力位置・統計・引数の行)は slot ごとに並ぶ。
    /// 階層の選択は、この全 instance をまとめて 1 回の dispatch(y または z が slot)で処理する。可視 index は、material と instance ごとの数から詰めて割り当てる共有の 1 buffer に入る
    /// (instance ごとに全体の容量を持つと、数百 instance で何 GB にもなる)。
    /// 引数の行は 段*RowCount + slot*MaterialCount + material(段 0 は 1 パス目の描画、段 1 は 2 パス目の描画)。
    /// </summary>
    internal sealed class VirtualGeometrySelectionBatch:IDisposable{
        /// <summary>
        /// 複数 instance が共有する可視 index の容量の既定(index の数)。1 instance なら、その instance の全 index を入れられる。
        /// page ごとに <see cref="VirtualGeometryGpuPage.VisibleIndexBudget"/> で広げられる(惑星の Cell の選択の上限に合わせる)。
        /// 容量を超えた cluster は描かれない(穴になる)ので、描く instance の数 × 1 instance の全 index が容量に収まるように、供給元が数を決めること。
        /// </summary>
        public const int IndexBudget=16*1024*1024;
        /// <summary>可視 cluster の一覧の容量の上限(件数)。1 件 8 byte。溢れた cluster は描かれない。</summary>
        public const int VisibleListLimit=1<<20;
        public readonly VirtualGeometryGpuPage Page;
        public readonly Camera Camera;
        public readonly bool Shadow;
        public int Capacity{get;private set;}
        public int MaterialCount{get;}
        public int NodeCount{get;}
        public int ClusterCount{get;}
        public int RowCount=>this.Capacity*this.MaterialCount;
        public int VisibleCapacity{get;private set;}
        public GraphicsBuffer Instances{get;private set;}
        public GraphicsBuffer VisibleIndexBuffer{get;private set;}
        public GraphicsBuffer ArgumentsBuffer{get;private set;}
        /// <summary>出力位置を確保した cluster の一覧(cluster の番号、slot)。CopyIndicesList が件数だけ処理する。</summary>
        public GraphicsBuffer VisibleListBuffer{get;private set;}
        /// <summary>CopyIndicesList の indirect dispatch の引数(段ごとに uint4)。</summary>
        public GraphicsBuffer CopyArgsBuffer{get;private set;}
        public int VisibleListCapacity{get;private set;}
        /// <summary>引数の行ごとの、確保した index の数と使った範囲の末尾(2 つずつ)。</summary>
        public GraphicsBuffer RowStateBuffer{get;private set;}
        /// <summary>[0] = 1 パス目の領域の末尾、[1] = 容量を超えて描かなかった cluster の数。</summary>
        public GraphicsBuffer TotalsBuffer{get;private set;}
        public GraphicsBuffer RefinementStateBuffer{get;private set;}
        public GraphicsBuffer SelectionFlagsBuffer{get;private set;}
        /// <summary>cluster ごとの可視 index の出力位置(描かないときは uint.MaxValue)。階層選択が書き、index のコピーが読む。</summary>
        public GraphicsBuffer ClusterOutputBuffer{get;private set;}
        /// <summary>2 パスの遮蔽の 2 パス目で出力位置を割り当てた cluster。</summary>
        public GraphicsBuffer ClusterOutputBBuffer{get;private set;}
        /// <summary>直前の描画で見えていた cluster(1)。frame をまたいで残る。</summary>
        public GraphicsBuffer ClusterVisibleBuffer{get;private set;}
        /// <summary>slot ごとに 4 つ: 考慮した数、Frustum棄却数、HZB棄却数、可視数。</summary>
        public GraphicsBuffer CullingStatisticsBuffer{get;private set;}
        public GraphicsBuffer DebugBuffer{get;private set;}
        // 同じ page を使う instance で共有する(要求と touch の最大を取る)。
        public GraphicsBuffer FeedbackBuffer{get;}
        public int PendingFeedback;
        public bool Disposed{get;private set;}
        private bool debugEnabled;
        private readonly Dictionary<IVirtualGeometryDrawable,int> slots=new Dictionary<IVirtualGeometryDrawable,int>();
        private readonly Stack<int> freeSlots=new Stack<int>();
        private int nextSlot;
        private bool pairedLifetime;
        private readonly long fixedBytes;
        private long bytes;
        public long Bytes=>this.fixedBytes+this.bytes+(this.DebugBuffer!=null?(long)this.DebugBuffer.count*16:0);

        /// <summary>cameraが動いた回数。feedbackは出した時点の値を持ち、返ってきた時点で動いていれば「静止して要求なし」の判定に使わない。</summary>
        public int MoveStamp{get;private set;}
        /// <summary>直近の完了したfeedbackが、新しい要求も品質目標の未達も含まなかったか。cameraが動くとfalseに戻る。</summary>
        public bool FeedbackQuiet;
        private Matrix4x4 feedbackView,feedbackProjection;private bool cameraKnown;
        private const int FeedbackInterval=4;
        private int feedbackTicks;

        public VirtualGeometrySelectionBatch(VirtualGeometryGpuPage page,Camera camera,bool shadow){
            this.Page=page;this.Camera=camera;this.Shadow=shadow;
            this.MaterialCount=page.MaterialCount;this.NodeCount=page.NodeCount;this.ClusterCount=Math.Max(1,page.ClusterBuffer.count);
            try{
                int feedbackWords=4;if(page.IsStreaming){feedbackWords=checked(4+page.RequestCapacity*2+page.PageCount*2);}
                this.FeedbackBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,feedbackWords,4);this.FeedbackBuffer.SetData(new uint[feedbackWords]);
                this.TotalsBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,4,4);this.TotalsBuffer.SetData(new uint[4]);
                this.fixedBytes=(long)feedbackWords*4+16;
                this.Allocate(1);
            }catch{this.Dispose();throw;}
        }

        /// <summary>
        /// 今フレームに描く instance へ slot を割り当てる(まだ無ければ新しい slot)。slot が足りなければ状態を作り直す(見え方・細分化の履歴は失われる)。
        /// 返す slot の並びは instances の並びと同じ。破棄された instance の slot は先に空ける。
        /// </summary>
        public void AssignSlots(List<IVirtualGeometryDrawable> instances,int[] slotOutput){
            foreach(var instance in instances){if(instance is IVirtualGeometryPairedDrawable){pairedLifetime=true;}}
            List<IVirtualGeometryDrawable> dead=null;
            foreach(var pair in this.slots){if(!pair.Key.IsAlive){dead??=new List<IVirtualGeometryDrawable>();dead.Add(pair.Key);}}
            if(dead!=null){foreach(var key in dead){this.freeSlots.Push(this.slots[key]);this.slots.Remove(key);}}
            for(int i=0;i<instances.Count;i++){
                IVirtualGeometryDrawable instance=instances[i];
                if(!this.slots.TryGetValue(instance,out int slot)){
                    slot=this.freeSlots.Count>0?this.freeSlots.Pop():this.nextSlot++;
                    this.slots.Add(instance,slot);
                }
                slotOutput[i]=slot;
            }
            // slot が足りないとき、または page の可視 index の容量が広げられたとき(惑星の Cell の選択の上限が変わった)は作り直す。
            if(this.nextSlot>this.Capacity||this.VisibleCapacity<this.WantedVisibleCapacity(this.Capacity)){this.Allocate(Math.Max(this.nextSlot,this.Capacity));}
        }

        private int WantedVisibleCapacity(int capacity){
            long leaf=Math.Max(1,this.Page.VisibleIndexCapacity);
            return (int)Math.Min(leaf*capacity,Math.Max(leaf,this.Page.VisibleIndexBudget));
        }

        public bool TryGetSlot(IVirtualGeometryDrawable instance,out int slot)=>this.slots.TryGetValue(instance,out slot);

        public void ReleaseInstance(IVirtualGeometryDrawable instance){
            if(this.slots.TryGetValue(instance,out int slot)){this.slots.Remove(instance);this.freeSlots.Push(slot);}
        }

        /// <summary>slot 数(2 の冪へ切り上げ)に合わせて、instance ごとに並ぶ buffer を作り直す。</summary>
        private void Allocate(int needed){
            int capacity=Math.Max(1,Mathf.NextPowerOfTwo(needed));
            if(pairedLifetime&&this.Instances!=null){this.RetireSlotBuffers();}else{this.DisposeSlotBuffers();}
            this.Capacity=capacity;
            this.VisibleCapacity=this.WantedVisibleCapacity(capacity);
            long rows=(long)capacity*this.MaterialCount;
            int nodeStates=checked(capacity*this.NodeCount);int clusterStates=checked(capacity*this.ClusterCount);
            this.Instances=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity,VirtualGeometryInstanceData.Stride);
            this.VisibleIndexBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,this.VisibleCapacity,4);
            this.ArgumentsBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.IndirectArguments,checked((int)(rows*8)),4);
            // 一覧の容量は、全 cluster ぶん(上限 1M 件 = 8 MB)。溢れた cluster は描かず、数える(Totals[1])。
            this.VisibleListCapacity=(int)Math.Min((long)Math.Max(1,clusterStates),(long)VisibleListLimit);
            this.VisibleListBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,this.VisibleListCapacity,8);
            this.CopyArgsBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.IndirectArguments,8,4);this.CopyArgsBuffer.SetData(new uint[8]);
            this.RowStateBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked((int)(rows*4)),4);
            this.RefinementStateBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,nodeStates),4);
            this.SelectionFlagsBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,nodeStates),4);
            this.ClusterOutputBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,clusterStates,4);
            this.ClusterOutputBBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,clusterStates,4);
            this.ClusterVisibleBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,clusterStates,4);
            this.CullingStatisticsBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity*4,4);
            this.RefinementStateBuffer.SetData(new uint[Math.Max(1,nodeStates)]);this.SelectionFlagsBuffer.SetData(new uint[Math.Max(1,nodeStates)]);
            this.ArgumentsBuffer.SetData(new uint[rows*8]);this.RowStateBuffer.SetData(new uint[rows*4]);
            this.ClusterVisibleBuffer.SetData(new uint[clusterStates]);this.CullingStatisticsBuffer.SetData(new uint[capacity*4]);
            this.bytes=(long)capacity*VirtualGeometryInstanceData.Stride+(long)this.VisibleCapacity*4+rows*32+rows*16+(long)nodeStates*8+(long)clusterStates*12+(long)capacity*16+(long)this.VisibleListCapacity*8+32;
            this.DebugBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,this.debugEnabled?this.VisibleCapacity:1,16);
        }

        /// <summary>debug 表示を使う instance があるときだけ、可視 index ごとの値を持つ buffer を確保する。</summary>
        public void SetDebug(bool enabled){
            if(this.debugEnabled==enabled){return;}
            this.debugEnabled=enabled;
            this.DebugBuffer?.Dispose();
            this.DebugBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,enabled?this.VisibleCapacity:1,16);
        }

        /// <summary>
        /// このbatchでGPU feedbackのreadbackを今frame出すか。readbackは1回ごとにD3D12のstaging resourceを作るため、毎frame出すと描画時間の大半になる。
        /// cameraが止まり、直近のfeedbackが空で、読込中のpageもなければ出さない。動いている間や読込中は、FeedbackInterval frameに1回出す
        /// (RequestTimeoutFrames=120、優先度の窓=8 frameに対して十分短い)。
        /// </summary>
        public bool ShouldRequestFeedback(int stagger,bool streamingActive){
            Camera camera=this.Camera;
            if(camera==null){return true;}
            Matrix4x4 view=camera.worldToCameraMatrix;Matrix4x4 projection=camera.projectionMatrix;
            bool moved=!this.cameraKnown||view!=this.feedbackView||projection!=this.feedbackProjection;
            this.feedbackView=view;this.feedbackProjection=projection;this.cameraKnown=true;
            if(moved){this.MoveStamp++;this.FeedbackQuiet=false;}
            if(!moved&&this.FeedbackQuiet&&!streamingActive){return false;}
            // 間隔はこの状態が描かれた回数で数える(Time.frameCountは検証や複数cameraの描画で進み方が揃わない)。pageごとにずらすと、同じframeに全部が一斉に出さない。
            this.feedbackTicks++;
            return (this.feedbackTicks+stagger)%FeedbackInterval==0;
        }

        /// <summary>診断用の同期readback。slot の instance だけを切り出す(引数は 1 パス目の行と 2 パス目の行の順)。通常の描画からは呼ばない。</summary>
        public VirtualGeometryGpuSelectionSnapshot Readback(int slot,bool includeVisibleIndices=true){
            uint[] flagsAll=new uint[Math.Max(1,this.Capacity*this.NodeCount)];this.SelectionFlagsBuffer.GetData(flagsAll);
            uint[] argumentsAll=new uint[this.ArgumentsBuffer.count];this.ArgumentsBuffer.GetData(argumentsAll);
            uint[] visible=Array.Empty<uint>();if(includeVisibleIndices){visible=new uint[this.VisibleCapacity];this.VisibleIndexBuffer.GetData(visible);}
            uint[] statisticsAll=new uint[this.Capacity*4];this.CullingStatisticsBuffer.GetData(statisticsAll);
            uint[] flags=new uint[this.NodeCount];Array.Copy(flagsAll,slot*this.NodeCount,flags,0,this.NodeCount);
            int rowWords=this.MaterialCount*4;int rowBase=this.RowCount*4;
            uint[] arguments=new uint[rowWords*2];
            Array.Copy(argumentsAll,slot*rowWords,arguments,0,rowWords);Array.Copy(argumentsAll,rowBase+slot*rowWords,arguments,rowWords,rowWords);
            uint[] statistics=new uint[4];Array.Copy(statisticsAll,slot*4,statistics,0,4);
            return new VirtualGeometryGpuSelectionSnapshot(flags,arguments,visible,statistics);
        }

        /// <summary>診断用: 全 slot の引数と統計を 1 回の読み戻しで返す(instance ごとに読み戻すと、大量 instance で重い)。</summary>
        public void ReadbackTotals(out uint[] arguments,out uint[] statistics){
            arguments=new uint[this.ArgumentsBuffer.count];this.ArgumentsBuffer.GetData(arguments);
            statistics=new uint[this.Capacity*4];this.CullingStatisticsBuffer.GetData(statistics);
        }

        /// <summary>非同期の読み戻しで、slot の統計(考慮・Frustum棄却・HZB棄却・可視)を取る(WebGPU でも使える。Player の受入の確認用)。失敗は null。</summary>
        public void RequestStatistics(int slot,Action<uint[]> completed){
            if(this.Disposed||this.CullingStatisticsBuffer==null){completed(null);return;}
            int slotCopy=slot;
            AsyncGPUReadback.Request(this.CullingStatisticsBuffer,request=>{
                if(request.hasError||this.Disposed){completed(null);return;}
                var all=request.GetData<uint>();var result=new uint[4];
                for(int i=0;i<4&&slotCopy*4+i<all.Length;i++){result[i]=all[slotCopy*4+i];}
                completed(result);
            });
        }

        /// <summary>
        /// 非同期の読み戻しで、batch 全体の合計(_VGTotals: [0] = 1 パス目で描こうとした index の数、[1] = 容量を超えて描かなかった cluster の数(穴になる。0 が正常)、
        /// [2] = 可視 cluster の一覧の件数)と、可視 index の容量を取る。失敗は null。
        /// </summary>
        public void RequestTotals(Action<uint[],int> completed){
            if(this.Disposed||this.TotalsBuffer==null){completed(null,0);return;}
            int capacity=this.VisibleCapacity;
            AsyncGPUReadback.Request(this.TotalsBuffer,request=>{
                if(request.hasError||this.Disposed){completed(null,0);return;}
                var all=request.GetData<uint>();var result=new uint[4];
                for(int i=0;i<4&&i<all.Length;i++){result[i]=all[i];}
                completed(result,capacity);
            });
        }

        /// <summary>非同期の読み戻しで、slot の引数の行(1 パス目と 2 パス目、material ごとに 4 つずつ)を取る(Player の受入の確認用)。失敗は null。</summary>
        public void RequestArguments(int slot,Action<uint[]> completed){
            if(this.Disposed||this.ArgumentsBuffer==null){completed(null);return;}
            int slotCopy=slot;int materials=this.MaterialCount;int rows=this.RowCount;
            AsyncGPUReadback.Request(this.ArgumentsBuffer,request=>{
                if(request.hasError||this.Disposed){completed(null);return;}
                var all=request.GetData<uint>();var result=new uint[materials*8];
                for(int m=0;m<materials;m++){
                    for(int i=0;i<4;i++){
                        result[m*4+i]=all[(slotCopy*materials+m)*4+i];
                        result[materials*4+m*4+i]=all[(rows+slotCopy*materials+m)*4+i];
                    }
                }
                completed(result);
            });
        }

        // pairedの旧世代は、その世代を読むGPU workが完了するまで保持する。
        private void RetireSlotBuffers(){
            var buffers=new[]{Instances,VisibleIndexBuffer,ArgumentsBuffer,RowStateBuffer,RefinementStateBuffer,SelectionFlagsBuffer,
                ClusterOutputBuffer,ClusterOutputBBuffer,ClusterVisibleBuffer,CullingStatisticsBuffer,VisibleListBuffer,CopyArgsBuffer,DebugBuffer};
            Instances=null;VisibleIndexBuffer=null;ArgumentsBuffer=null;RowStateBuffer=null;RefinementStateBuffer=null;SelectionFlagsBuffer=null;
            ClusterOutputBuffer=null;ClusterOutputBBuffer=null;ClusterVisibleBuffer=null;CullingStatisticsBuffer=null;VisibleListBuffer=null;CopyArgsBuffer=null;DebugBuffer=null;
            VirtualGeometryRetiredResources.Retire(()=>{foreach(var buffer in buffers){buffer?.Dispose();}});
        }
        private void DisposeSlotBuffers(){
            this.Instances?.Dispose();this.Instances=null;this.VisibleIndexBuffer?.Dispose();this.VisibleIndexBuffer=null;
            this.ArgumentsBuffer?.Dispose();this.ArgumentsBuffer=null;this.RowStateBuffer?.Dispose();this.RowStateBuffer=null;
            this.RefinementStateBuffer?.Dispose();this.RefinementStateBuffer=null;this.SelectionFlagsBuffer?.Dispose();this.SelectionFlagsBuffer=null;
            this.ClusterOutputBuffer?.Dispose();this.ClusterOutputBuffer=null;this.ClusterOutputBBuffer?.Dispose();this.ClusterOutputBBuffer=null;
            this.ClusterVisibleBuffer?.Dispose();this.ClusterVisibleBuffer=null;this.CullingStatisticsBuffer?.Dispose();this.CullingStatisticsBuffer=null;
            this.VisibleListBuffer?.Dispose();this.VisibleListBuffer=null;this.CopyArgsBuffer?.Dispose();this.CopyArgsBuffer=null;
            this.DebugBuffer?.Dispose();this.DebugBuffer=null;
        }

        public void Dispose(){
            this.Disposed=true;
            this.FeedbackBuffer?.Dispose();this.TotalsBuffer?.Dispose();
            this.DisposeSlotBuffers();
        }
    }
}

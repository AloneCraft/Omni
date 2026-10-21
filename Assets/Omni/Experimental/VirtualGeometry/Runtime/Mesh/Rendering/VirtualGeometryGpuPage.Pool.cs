using System;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>
    /// streaming の page pool を、全 asset を通した GPU 上限(<see cref="VirtualGeometryGpuBudget"/>)の中で融通する方針と、buffer の拡縮の道具。
    /// asset の pool は、最初は asset ごとの予算(<see cref="VirtualGeometryStreamingSettings.GpuGeometryBudgetBytes"/>)の大きさで作る。
    /// その大きさで足りず、描きたい細かさの page を置けない状態(GPU が数える品質未達が続き、空き slot が無い)が続くと、全体の上限の残りから slot を増やす。
    /// 描かれなくなった asset は、増やした分を返す(初めの大きさまで縮める)ので、別の asset がその予算を使える。
    /// </summary>
    internal static class VirtualGeometryPagePool{
        /// <summary>方針を見直す frame の間隔。</summary>
        public const int CheckInterval=30;
        /// <summary>品質未達と空き無しが続いた見直しの回数(これで増やす)。</summary>
        public const int PressureChecks=3;
        /// <summary>描かれていない frame 数(これを超えると、増やした分を返す)。</summary>
        public const int IdleFrames=600;
        /// <summary>1 回に増やす割合(現在の slot 数に対して)。</summary>
        public const float GrowFraction=0.25f;

        /// <summary>診断用: 増やした回数と、縮めた回数(全 asset の合計)。</summary>
        public static int Grows{get;private set;}
        public static int Shrinks{get;private set;}
        public static void ResetStatistics(){Grows=0;Shrinks=0;}
        internal static void CountGrow(){Grows++;}
        internal static void CountShrink(){Shrinks++;}

        private static ComputeShader copyShader;
        private static int copyWordsKernel;
        private static readonly int SourceWordsId=Shader.PropertyToID("_VGCopySourceWords");
        private static readonly int DestinationWordsId=Shader.PropertyToID("_VGCopyDestinationWords");
        private static readonly int CountId=Shader.PropertyToID("_VGCopyCount");

        /// <summary>先頭の count word を source から destination へ写す(大きさの違う buffer 間。頂点も index も 1 word ずつの配列)。</summary>
        public static void Copy(GraphicsBuffer source,GraphicsBuffer destination,int count){
            if(count<=0){return;}
            if(copyShader==null){
                copyShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryBufferCopy");
                if(copyShader==null){throw new InvalidOperationException("VirtualGeometryBufferCopy.compute が見つかりません。");}
                copyWordsKernel=copyShader.FindKernel("CopyWords");
            }
            int kernel=copyWordsKernel;
            copyShader.SetInt(CountId,count);
            copyShader.SetBuffer(kernel,SourceWordsId,source);copyShader.SetBuffer(kernel,DestinationWordsId,destination);
            int groups=(count+63)/64;
            copyShader.Dispatch(kernel,Math.Min(groups,65535),(groups+65534)/65535,1);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset(){copyShader=null;ResetStatistics();}
    }

    internal sealed partial class VirtualGeometryGpuPage{
        // 方針の状態。
        private int initialPoolSlots;
        private int pressureChecks;
        private long lastArbitrationFrame=-1000;
        /// <summary>この page を VG が最後に描いた Time.frameCount(描画の記録が更新する)。</summary>
        public int LastDrawFrame{get;set;}=int.MinValue/2;
        private int poolSlots;

        // ---- 試験用 ----
        internal static VirtualGeometryGpuPage CreateStreamingForTests(VirtualGeometryStreamMetadata metadata,IVirtualGeometryPageStore store,VirtualGeometryStreamingSettings settings)=>CreateStreaming(metadata,store,settings);
        /// <summary>GPU の描画の完了を模す(feedback の無い試験で、退避した slot の再利用を進める)。</summary>
        internal void SimulateCompletionForTests(){this.lastSubmitted++;this.completedSubmission=this.lastSubmitted;}
        internal VirtualGeometryPhysicalPage[] PhysicalPagesForTests=>this.physicalPages;

        /// <summary>pool の slot の数(buffer の大きさ)。</summary>
        public int PoolSlotCount=>this.poolSlots;

        private int GpuSlotBytes=>this.PackedPool?checked(this.streamMetadata.SlotWords*4):checked(this.streamMetadata.SlotVertices*this.VertexWords*4+this.streamMetadata.SlotIndices*this.IndexBytes);

        // frame ごとに(間隔を空けて)、pool を増やすか、増やした分を返すかを決める。
        private void ArbitratePool(long frame){
            VirtualGeometryStreamingController controller=this.StreamingController;
            if(controller==null||this.streamingDisposed||frame-this.lastArbitrationFrame<VirtualGeometryPagePool.CheckInterval){return;}
            this.lastArbitrationFrame=frame;
            if(controller.IsShrinking){return;}
            // 圧力: 描きたい細かさに届かず(GPU の数える品質未達)、読み込み済みの page が置く slot を得られず待っている(空きが無い、または連続した空きが無い)。
            bool starved=controller.Statistics.QualityTargetMisses>0&&controller.PagesWaitingForSlots>0&&controller.SlotCount<controller.MaximumSlotCount;
            this.pressureChecks=starved?this.pressureChecks+1:0;
            bool drawn=Time.frameCount-this.LastDrawFrame<=VirtualGeometryPagePool.IdleFrames;
            if(this.pressureChecks>=VirtualGeometryPagePool.PressureChecks&&drawn){
                this.pressureChecks=0;
                this.TryGrowPool(Math.Max(1,(int)(controller.SlotCount*VirtualGeometryPagePool.GrowFraction)));
            }else if(!drawn&&controller.SlotCount>this.initialPoolSlots){
                int target=Math.Max(this.initialPoolSlots,controller.MinimumSlotCount);
                if(target<controller.SlotCount){controller.BeginShrink(target);}
            }
        }

        /// <summary>全体の上限の残りから、pool を extra slot まで増やす(残りの分だけ)。増やした数を返す。</summary>
        internal int TryGrowPool(int extra){
            VirtualGeometryStreamingController controller=this.StreamingController;
            if(controller==null||this.streamingDisposed||controller.IsShrinking){return 0;}
            int allowed=Math.Min(extra,controller.MaximumSlotCount-controller.SlotCount);
            if(allowed<=0){return 0;}
            long slotBytes=this.GpuSlotBytes;
            if(!VirtualGeometryGpuBudget.TryReserve(slotBytes*allowed,slotBytes,out long granted)){return 0;}
            int slots=(int)(granted/slotBytes);
            VirtualGeometryGpuBudget.Release(granted-slots*slotBytes);
            if(slots<=0){return 0;}
            try{
                this.ResizePoolBuffers(this.poolSlots+slots);
            }catch{
                VirtualGeometryGpuBudget.Release(slots*slotBytes);throw;
            }
            controller.Grow(slots);
            this.reservedGpuBytes+=slots*slotBytes;
            VirtualGeometryPagePool.CountGrow();
            return slots;
        }

        // 縮小が終わった(減らす slot は空いていて、GPU も使い終えた)。buffer を小さくして、予算を返す。
        private void OnPoolShrunk(int newSlots){
            if(this.streamingDisposed||newSlots>=this.poolSlots){return;}
            long freed=(long)(this.poolSlots-newSlots)*this.GpuSlotBytes;
            this.ResizePoolBuffers(newSlots);
            VirtualGeometryGpuBudget.Release(freed);this.reservedGpuBytes=Math.Max(0,this.reservedGpuBytes-freed);
            VirtualGeometryPagePool.CountShrink();
        }

        // pool の頂点・index の buffer を newSlots 個分の大きさで作り直し、先頭の min(今の, newSlots) 個分を写す。
        private void ResizePoolBuffers(int newSlots){
            int copySlots=Math.Min(this.poolSlots,newSlots);
            if(this.PackedPool){
                var words=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(newSlots*this.streamMetadata.SlotWords),4);
                try{VirtualGeometryPagePool.Copy(this.VertexBuffer,words,copySlots*this.streamMetadata.SlotWords);}
                catch{words.Dispose();throw;}
                this.VertexBuffer.Dispose();this.VertexBuffer=words;this.IndexBuffer=words;
                this.poolSlots=newSlots;
                return;
            }
            var vertices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(newSlots*this.streamMetadata.SlotVertices*this.VertexWords),4);
            GraphicsBuffer indices=null;
            try{
                indices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(newSlots*this.streamMetadata.SlotIndices/(this.IndexPacked?2:1)),4);
                VirtualGeometryPagePool.Copy(this.VertexBuffer,vertices,copySlots*this.streamMetadata.SlotVertices*this.VertexWords);
                VirtualGeometryPagePool.Copy(this.IndexBuffer,indices,copySlots*this.streamMetadata.SlotIndices/(this.IndexPacked?2:1));
            }catch{
                vertices.Dispose();indices?.Dispose();throw;
            }
            this.VertexBuffer.Dispose();this.IndexBuffer.Dispose();
            this.VertexBuffer=vertices;this.IndexBuffer=indices;
            this.poolSlots=newSlots;
        }
    }
}

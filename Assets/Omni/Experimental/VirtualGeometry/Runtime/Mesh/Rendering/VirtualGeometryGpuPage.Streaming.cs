using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualizedGeometry{
    public enum VirtualGeometryStreamingMode{Streaming,AllResident}

    [StructLayout(LayoutKind.Sequential,Pack=4)]
    internal struct VirtualGeometryPhysicalPage{
        public uint VertexStart;public uint IndexStart;public uint Resident;public uint Generation;
    }

    /// <summary>固定geometry poolとGPU完了submission番号でcontrollerを実描画へ接続する。</summary>
    internal sealed partial class VirtualGeometryGpuPage:IVirtualGeometryPageUploader{
        public VirtualGeometryStreamingController StreamingController{get;private set;}
        public GraphicsBuffer PageTableBuffer{get;private set;}
        public int RequestCapacity{get;private set;}
        public bool IsStreaming=>this.StreamingController!=null;
        /// <summary>
        /// 独立な細分化の判定(<see cref="VirtualGeometryRefineMode.Independent"/> と <see cref="VirtualGeometryRefineMode.IndependentWithHysteresis"/>)がこの page で整合するか。
        /// 作る側が設定する: 取り込んだ asset は変換器の版が親の誤差を子の 1.25 倍以上にする版(<see cref="VirtualGeometryMeshAsset.IndependentCutBuilderVersion"/>)以上のとき、Cell の単位格子は常に(誤差 0)。
        /// 常駐の整合は <see cref="GroupReadyBuffer"/> が受け持つ。false の page は、設定によらず段ごとの判定になる。
        /// </summary>
        public bool SupportsIndependentRefinement;
        private VirtualGeometryStreamMetadata streamMetadata;
        private VirtualGeometryPhysicalPage[] physicalPages;
        private uint[] residency;
        private bool pageTableDirty;
        private long lastSubmitted;
        private long completedSubmission;
        private long streamFrame;
        private bool streamingDisposed;

        private static VirtualGeometryGpuPage LoadStreaming(string path,VirtualGeometryStreamingSettings settings){
            VirtualGeometryStreamMetadata metadata;
            using(var stream=File.OpenRead(path)){metadata=VirtualGeometryStreamCodec.ReadMetadata(stream);}
            return CreateStreaming(metadata,new VirtualGeometryFilePageStore(path,metadata,settings.IoDelayMilliseconds),settings);
        }

        /// <summary>WebGL。先に HTTP の Range で metadata を取った archive から作る(<see cref="VirtualGeometryWebArchive"/>)。</summary>
        internal static VirtualGeometryGpuPage LoadStreaming(VirtualGeometryWebArchive archive,VirtualGeometryStreamingSettings settings){
            return CreateStreaming(archive.Metadata,archive.Store,settings);
        }

        private static VirtualGeometryGpuPage CreateStreaming(VirtualGeometryStreamMetadata metadata,IVirtualGeometryPageStore store,VirtualGeometryStreamingSettings settings){
            // CPU接続集合の原子的公開を個別Rendererで迂回させない。GPUの集合公開・退役受入後に統合する。
            if(metadata.Connection!=null){throw new NotSupportedException("Connected archives require a connected publication host; GPU integration is not accepted yet.");}
            // 版 6 の archive は、page を符号化したまま 1 本の pool へ置ける(頂点と index を別々に持たない)。固定幅の pool(復号して置く)は、版 4 の archive と、比較用の指定。
            bool packed=metadata.FormatVersion>=6&&VirtualGeometryMeasurement.PackedGpuPool;
            metadata.PackedPool=packed;
            // 全 asset を合わせた GPU geometry の上限(VirtualGeometryGpuBudget)の残りで、pool の大きさを抑える。root の page にも足りなければ作らない。
            int gpuSlotBytes=packed?metadata.SlotGeometryBytes:checked(metadata.SlotVertices*VirtualGeometryVertexCompression.VertexBytes(metadata.UvPacked)+metadata.SlotIndices*(metadata.MaxPageVertices<=65536?2:4));
            long wantedBytes=(long)VirtualGeometryStreamingController.SlotCountFor(metadata,settings)*gpuSlotBytes;
            long minimumBytes=(long)metadata.PageSlots(0)*gpuSlotBytes;
            if(!VirtualGeometryGpuBudget.TryReserve(wantedBytes,Math.Min(minimumBytes,wantedBytes),out long grantedBytes)){
                throw new InvalidOperationException("GPU geometry の全体の上限("+VirtualGeometryGpuBudget.LimitBytes/1048576+" MiB)の残りが、root の page に足りません(確保済み "+VirtualGeometryGpuBudget.ReservedBytes/1048576+" MiB)。");
            }
            if(grantedBytes<wantedBytes){
                settings=settings.Clone();
                settings.GpuGeometryBudgetBytes=Math.Min(settings.GpuGeometryBudgetBytes,grantedBytes/gpuSlotBytes*metadata.SlotGeometryBytes);
            }
            var result=new VirtualGeometryGpuPage();
            result.reservedGpuBytes=grantedBytes;
            try{
                result.streamMetadata=metadata;
                result.StreamingController=new VirtualGeometryStreamingController(metadata,settings,store);
                result.StreamingController.Shrunk+=result.OnPoolShrunk;
                result.MaterialCount=metadata.Roots.Length;
                result.NodeCount=metadata.Nodes.Length;result.PageCount=metadata.Pages.Length;result.NodeLevels=ReadLevels(metadata.Nodes);
                int slots=result.StreamingController.SlotCount;result.poolSlots=slots;result.initialPoolSlots=slots;
                result.PackedPool=packed;
                metadata.GetPositionRange(out Vector3 positionMinimum,out Vector3 positionExtent);
                result.VertexMinimum=positionMinimum;result.VertexExtent=positionExtent;
                if(packed){
                    // UV を格子で持つかは archive の中身で決まっている(診断用の固定の影響を受けない)。
                    result.SetPackedUvRange(metadata.UvMinimum,metadata.UvExtent);
                    result.VertexBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(slots*metadata.SlotWords),4);
                    result.IndexBuffer=result.VertexBuffer;
                }else{
                    result.SetUvRange(metadata.UvMinimum,metadata.UvExtent);
                    result.VertexBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(slots*metadata.SlotVertices*result.VertexWords),4);
                    // pool の index は、page ごとの頂点番号(< 65536)を 16 bit ずつ詰めて 1 word に 2 個置く。page の頂点が 65536 を超えるアーカイブは 32 bit のまま。
                    result.IndexPacked=metadata.MaxPageVertices<=65536;
                    result.IndexBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(slots*metadata.SlotIndices/(result.IndexPacked?2:1)),4);
                }
                result.ClusterBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,metadata.Clusters.Length,48);result.ClusterBuffer.SetData(packed?SegmentOrdinalClusters(metadata):metadata.Clusters);
                result.NodeBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,metadata.Nodes.Length,64);result.NodeBuffer.SetData(metadata.Nodes);
                result.GroupLinkBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,metadata.GroupLinks.Length),4);
                result.GroupLinkBuffer.SetData(metadata.GroupLinks.Length>0?metadata.GroupLinks:new uint[1]);
                result.MaximumLevel=VirtualGeometryHierarchy.MaximumLevel(metadata.Nodes);
                result.CreateLevelBuffer(metadata.Nodes,metadata.Roots);
                var page=new VirtualGeometryPage(Array.Empty<VirtualGeometryPackedVertex>(),Array.Empty<uint>(),metadata.Clusters,metadata.Nodes,metadata.GroupLinks,metadata.Roots,result.MaterialCount,metadata.Bounds);
                VirtualGeometryMaterialRange[] ranges=BuildMaterialRanges(page,out int capacity);result.VisibleIndexCapacity=capacity;
                result.MaterialRangeBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,result.MaterialCount,16);result.MaterialRangeBuffer.SetData(ranges);
                result.residency=new uint[result.PageCount+metadata.Nodes.Length];result.physicalPages=new VirtualGeometryPhysicalPage[result.PageCount];
                result.PageResidencyBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,result.residency.Length,4);result.PageResidencyBuffer.SetData(result.residency);
                result.BuildGroupReadyTables(metadata);
                result.PageTableBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,result.PageCount,16);result.PageTableBuffer.SetData(result.physicalPages);
                result.RequestCapacity=settings.RequestQueueCapacity;
                result.StreamingController.Statistics.GpuMetadataBytes=(long)metadata.Clusters.Length*48+(long)result.NodeCount*64+
                    (long)result.PageCount*20+(long)result.MaterialCount*16;
                return result;
            }catch{result.Dispose();throw;}
        }

        private static readonly Unity.Profiling.ProfilerMarker GroupReadyMarker=new Unity.Profiling.ProfilerMarker("VG.Streaming.GroupReady");

        // 独立な細分化の判定が使う ready(g) = (g の入力を出力する group の page がすべて常駐) ∧ (g の出力を入力に取る group がすべて ready)。
        // 消費者は必ず上の段にあるので、段の降順に 1 回で求まる。常駐が変わったときだけ(まれ)求め直す。
        private uint[] nodePage,nodeFirstProducer,nodeProducerCount,producerLinks,consumerStart,consumerList;
        private int[] nodesByLevelDescending;

        private void BuildGroupReadyTables(VirtualGeometryStreamMetadata metadata){
            VirtualGeometryHierarchyNode[] nodes=metadata.Nodes;int count=nodes.Length;
            this.nodePage=new uint[count];this.nodeFirstProducer=new uint[count];this.nodeProducerCount=new uint[count];this.producerLinks=metadata.GroupLinks;
            for(int i=0;i<count;i++){this.nodePage[i]=nodes[i].PageId;this.nodeFirstProducer[i]=nodes[i].FirstChild;this.nodeProducerCount[i]=nodes[i].ChildCount;}
            // 消費者の表(生産者 g → g の出力を入力に取る group)を、生産者の表の転置で作る。
            int[] consumerCount=new int[count+1];
            for(int c=0;c<count;c++){for(uint k=0;k<nodes[c].ChildCount;k++){consumerCount[metadata.GroupLinks[nodes[c].FirstChild+k]]++;}}
            this.consumerStart=new uint[count+1];
            for(int i=0;i<count;i++){this.consumerStart[i+1]=this.consumerStart[i]+(uint)consumerCount[i];}
            this.consumerList=new uint[this.consumerStart[count]];
            uint[] cursor=new uint[count];
            for(int c=0;c<count;c++){for(uint k=0;k<nodes[c].ChildCount;k++){uint g=metadata.GroupLinks[nodes[c].FirstChild+k];this.consumerList[this.consumerStart[g]+cursor[g]++]=(uint)c;}}
            this.nodesByLevelDescending=new int[count];
            for(int i=0;i<count;i++){this.nodesByLevelDescending[i]=i;}
            Array.Sort(this.nodesByLevelDescending,(a,b)=>nodes[b].Level.CompareTo(nodes[a].Level));
        }

        private void RefreshGroupReady(){
            if(this.nodesByLevelDescending==null){return;}
            uint[] ready=this.residency;int readyBase=this.PageCount;
            foreach(int g in this.nodesByLevelDescending){
                uint producers=this.nodeProducerCount[g];
                bool ok=producers>0;
                for(uint k=0;k<producers&&ok;k++){ok=this.residency[this.nodePage[this.producerLinks[this.nodeFirstProducer[g]+k]]]!=0;}
                for(uint k=this.consumerStart[g];k<this.consumerStart[g+1]&&ok;k++){ok=ready[readyBase+this.consumerList[k]]!=0;}
                ready[readyBase+g]=ok?1u:0u;
            }
        }

        private static readonly Unity.Profiling.ProfilerMarker TickMarker=new Unity.Profiling.ProfilerMarker("VG.Streaming.Tick");
        private static readonly Unity.Profiling.ProfilerMarker PageTableUploadMarker=new Unity.Profiling.ProfilerMarker("VG.Streaming.PageTableUpload");
        private static readonly Unity.Profiling.ProfilerMarker FeedbackMarker=new Unity.Profiling.ProfilerMarker("VG.Feedback.Receive");

        public void TickStreaming(long frame){
            if(this.StreamingController==null||this.streamingDisposed){return;}
            this.streamFrame=frame;
            using(TickMarker.Auto()){this.StreamingController.Tick(frame,this.lastSubmitted,this.completedSubmission,this);}
            this.ArbitratePool(frame);
            if(this.pageTableDirty){
                using(GroupReadyMarker.Auto()){this.RefreshGroupReady();}
                using(PageTableUploadMarker.Auto()){
                    this.PageResidencyBuffer.SetData(this.residency);this.PageTableBuffer.SetData(this.physicalPages);this.pageTableDirty=false;
                }
            }
        }

        public void RecordFeedback(UnsafeCommandBuffer command,VirtualGeometrySelectionBatch selection){
            if(this.StreamingController==null||this.streamingDisposed||selection.Disposed||selection.PendingFeedback>=2){return;}
            long submission=++this.lastSubmitted;long frame=this.streamFrame;int moveStamp=selection.MoveStamp;selection.PendingFeedback++;
            // 描画後の同一GPU command streamに置いたreadbackの完了は、それ以前のdraw完了も保証する。
            command.RequestAsyncReadback(selection.FeedbackBuffer,request=>{
                using(FeedbackMarker.Auto()){this.ReceiveFeedback(selection,request,submission,frame,moveStamp);}
            });
        }

        private void ReceiveFeedback(VirtualGeometrySelectionBatch selection,UnityEngine.Rendering.AsyncGPUReadbackRequest request,long submission,long frame,int moveStamp){
            {
                selection.PendingFeedback--;this.completedSubmission=Math.Max(this.completedSubmission,submission);
                if(this.streamingDisposed||selection.Disposed){return;}
                if(request.hasError){this.StreamingController.Statistics.LastError="GPU request feedback readback failed.";return;}
                var words=request.GetData<uint>();int count=(int)Math.Min(words[0],(uint)this.RequestCapacity);
                if(selection.MoveStamp==moveStamp){selection.FeedbackQuiet=words[0]==0&&words[2]==0;}
                this.StreamingController.Statistics.QueueOverflow+=words[1];
                this.StreamingController.Statistics.QualityTargetMisses=words[2];
                for(int i=0;i<count;i++){
                    int offset=4+i*2;float priority=BitConverter.Int32BitsToSingle((int)words[offset+1]);
                    this.StreamingController.Request((int)words[offset],priority,frame);
                }
                // touchはpageごとの(最大優先度, generation)。0は未touch。slot再利用後の古いtouchはgenerationで捨てる。
                int touchStart=4+this.RequestCapacity*2;
                for(int page=0;page<this.physicalPages.Length&&touchStart+page*2+1<words.Length;page++){
                    uint bits=words[touchStart+page*2];if(bits==0){continue;}
                    if(this.physicalPages[page].Generation!=words[touchStart+page*2+1]){continue;}
                    this.StreamingController.Touch(page,BitConverter.Int32BitsToSingle((int)bits),frame);
                }
            }
        }

        /// <summary>
        /// packed の pool の cluster の表。FirstIndex を、page の中の cluster の番号(その page の record の番号)に置き換える(shader が page の record を引く)。
        /// archive の FirstIndex は page の中の index の開始位置で、page の中の並びと同じ向きに増えるので、page ごとの順位が番号になる。
        /// </summary>
        private static VirtualGeometryCluster[] SegmentOrdinalClusters(VirtualGeometryStreamMetadata metadata){
            VirtualGeometryCluster[] clusters=(VirtualGeometryCluster[])metadata.Clusters.Clone();
            var byPage=new System.Collections.Generic.List<int>[metadata.Pages.Length];
            for(int c=0;c<clusters.Length;c++){
                int page=(int)clusters[c].PageId;
                (byPage[page]??=new System.Collections.Generic.List<int>()).Add(c);
            }
            foreach(var list in byPage){
                if(list==null){continue;}
                list.Sort((a,b)=>metadata.Clusters[a].FirstIndex.CompareTo(metadata.Clusters[b].FirstIndex));
                for(int ordinal=0;ordinal<list.Count;ordinal++){clusters[list[ordinal]].FirstIndex=(uint)ordinal;}
            }
            return clusters;
        }

        /// <summary>packed の pool へ、符号化した page の語を [offset, offset+count) だけ置く(slot の先頭からの語の位置)。</summary>
        public void UploadWords(int slot,int offset,uint[] words,int sourceOffset,int count){
            this.VertexBuffer.SetData(words,sourceOffset,checked(slot*this.streamMetadata.SlotWords+offset),count);
        }

        // pageは連続slotを使うため、先頭slotの位置からpageの頂点・添字が途切れずに並ぶ。
        public void UploadVertices(int slot,int offset,VirtualGeometryPackedVertex[] vertices,int sourceOffset,int count){
            // 頂点は GPU へ上げるときに圧縮する(元の 32 byte を 16 または 20 byte に)。buffer は word の配列。
            int words=this.VertexWords;
            if(this.compressionScratch==null||this.compressionScratch.Length<count*words){this.compressionScratch=new uint[Math.Max(count*words,1024*5)];}
            VirtualGeometryVertexCompression.EncodeWords(vertices,sourceOffset,count,this.VertexMinimum,this.VertexExtent,this.VertexUvPacked,this.UvMinimum,this.UvExtent,this.compressionScratch);
            this.VertexBuffer.SetData(this.compressionScratch,0,checked((slot*this.streamMetadata.SlotVertices+offset)*words),count*words);
        }
        private uint[] compressionScratch;
        /// <summary>pool の index を 16 bit ずつ詰めているか(streaming の page だけ。変換後の page の頂点が 65536 以下のとき)。</summary>
        public bool IndexPacked{get;private set;}
        public int IndexBytes=>this.IndexPacked?2:4;
        public int IndexUploadAlignment=>this.IndexPacked?2:1;
        private uint[] indexPackScratch;
        public void UploadIndices(int slot,int offset,uint[] indices,int sourceOffset,int count){
            if(!this.IndexPacked){
                this.IndexBuffer.SetData(indices,sourceOffset,checked(slot*this.streamMetadata.SlotIndices+offset),count);
                return;
            }
            // offset は偶数(IndexUploadAlignment の単位で転送する)。2 個を 1 word に詰める(下位が先、末尾が奇数なら上位は 0)。
            int words=(count+1)/2;
            if(this.indexPackScratch==null||this.indexPackScratch.Length<words){this.indexPackScratch=new uint[Math.Max(words,2048)];}
            for(int i=0;i<words;i++){
                uint low=indices[sourceOffset+i*2];
                uint high=i*2+1<count?indices[sourceOffset+i*2+1]:0u;
                this.indexPackScratch[i]=(low&0xFFFFu)|((high&0xFFFFu)<<16);
            }
            this.IndexBuffer.SetData(this.indexPackScratch,0,checked((slot*this.streamMetadata.SlotIndices+offset)/2),words);
        }
        public void Publish(int page,int slot,int generation){
            this.physicalPages[page]=new VirtualGeometryPhysicalPage{
                // packed の pool では、VertexStart が page の先頭の語の位置(IndexStart は使わない)。
                VertexStart=this.PackedPool?checked((uint)(slot*this.streamMetadata.SlotWords)):checked((uint)(slot*this.streamMetadata.SlotVertices)),
                IndexStart=this.PackedPool?0u:checked((uint)(slot*this.streamMetadata.SlotIndices)),
                Resident=1,Generation=(uint)generation
            };
            this.residency[page]=1;this.pageTableDirty=true;
        }
        public void Invalidate(int page){this.residency[page]=0;this.physicalPages[page].Resident=0;this.pageTableDirty=true;}

        private long reservedGpuBytes;
        private void ReleaseGpuBudget(){VirtualGeometryGpuBudget.Release(this.reservedGpuBytes);this.reservedGpuBytes=0;}

        private void DisposeStreaming(){
            this.streamingDisposed=true;this.StreamingController?.Dispose();
            this.PageTableBuffer?.Dispose();this.PageTableBuffer=null;
        }
    }
}

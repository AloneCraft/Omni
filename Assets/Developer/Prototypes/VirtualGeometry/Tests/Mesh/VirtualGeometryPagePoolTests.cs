using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// streaming の page pool を、全体の GPU 上限の中で融通する方針(<see cref="VirtualGeometryPagePool"/>)。
    /// 品質未達と空き無しが続くと slot を増やし(buffer を大きくして常駐 page の内容を保つ)、描かれなくなると初めの大きさへ縮める(増やした分の予算を返す)ことを、実 GPU の page で確かめる。
    /// </summary>
    [TestFixture(true)]
    [TestFixture(false)]
    public sealed class VirtualGeometryPagePoolTests{
        // true: page を符号化したまま 1 本の pool へ置く(版 6 の既定)。false: 復号して固定幅の頂点と index を別々の pool へ置く(比較用・版 4 の archive)。
        private readonly bool packed;
        public VirtualGeometryPagePoolTests(bool packed){this.packed=packed;}
        private sealed class MemoryStore:IVirtualGeometryPageStore{
            private readonly byte[] bytes;private readonly VirtualGeometryStreamMetadata metadata;
            public MemoryStore(byte[] bytes,VirtualGeometryStreamMetadata metadata){this.bytes=bytes;this.metadata=metadata;}
            public Task<VirtualGeometryPagePayload> ReadAsync(int page,CancellationToken token){
                VirtualGeometryPageDescriptor descriptor=this.metadata.Pages[page];
                var slice=new byte[descriptor.ByteCount];
                Array.Copy(this.bytes,descriptor.Offset,slice,0,descriptor.ByteCount);
                return Task.FromResult(VirtualGeometryStreamCodec.DecodePayload(slice,descriptor,this.metadata));
            }
        }

        private static VirtualGeometryMeshInput CreateWaveGrid(int width,int height,float uvScale=1f){
            var vertices=new Vector3[(width+1)*(height+1)];var normals=new Vector3[vertices.Length];var uv=new Vector2[vertices.Length];
            for(int y=0;y<=height;y++){
                for(int x=0;x<=width;x++){
                    int i=y*(width+1)+x;float px=x*0.73f-2.13f,py=y*0.61f+0.17f;
                    vertices[i]=new Vector3(px,py,Mathf.Sin(px*1.31f)*Mathf.Cos(py*0.83f)*0.47f+0.031f*x*y);
                    normals[i]=Vector3.forward;uv[i]=new Vector2(x/(float)width,y/(float)height)*uvScale;
                }
            }
            var triangles=new int[width*height*6];int offset=0;
            for(int y=0;y<height;y++){
                for(int x=0;x<width;x++){
                    int a=y*(width+1)+x,b=a+1,c=a+width+1,d=c+1;
                    triangles[offset++]=a;triangles[offset++]=c;triangles[offset++]=b;triangles[offset++]=b;triangles[offset++]=c;triangles[offset++]=d;
                }
            }
            return new VirtualGeometryMeshInput(vertices,normals,uv,new[]{triangles});
        }

        private VirtualGeometryGpuPage page;
        private long savedLimit;

        [SetUp]
        public void SetUp(){
            VirtualGeometryPagePool.ResetStatistics();
            VirtualGeometryMeasurement.ForceFloatUv=false;
            VirtualGeometryMeasurement.PackedGpuPool=this.packed;
        }

        [TearDown]
        public void TearDown(){
            this.page?.Dispose();this.page=null;
            VirtualGeometryMeasurement.PackedGpuPool=true;
            VirtualGeometryGpuBudget.Reset();
        }

        // 全 page を常駐させるのに要る slot の半分ほどの pool で作った page を、全 page を要求した状態にする。
        private VirtualGeometryGpuPage CreateConstrained(out VirtualGeometryStreamMetadata metadata){
            var settings=new VirtualGeometryBuildSettings{MaxTrianglesPerCluster=64,GenerateHierarchy=true,HierarchyFanout=4,SimplificationRatio=0.5f,PositionQuantizationBits=16};
            VirtualGeometryBuildOutput output=VirtualGeometryBuilder.Build(CreateWaveGrid(120,120),settings);
            byte[] bytes=VirtualGeometryStreamCodec.Write(output.Page);
            metadata=VirtualGeometryStreamCodec.ReadMetadata(new MemoryStream(bytes,false),bytes.Length);
            metadata.PackedPool=this.packed;
            int slotBytes=metadata.SlotGeometryBytes;
            long total=metadata.TotalPageSlots;
            Assert.That(total,Is.GreaterThan(8),"the test mesh needs several pages");
            var streaming=new VirtualGeometryStreamingSettings{
                GpuGeometryBudgetBytes=Math.Max((long)metadata.PageSlots(0)*slotBytes+(long)VirtualGeometryStreamingController.RefinementReserveSlots(metadata)*slotBytes,total/2*slotBytes),
                TransferBytesPerFrame=64*1024*1024,IoConcurrency=4,RequestTimeoutFrames=100000
            };
            Assert.That(VirtualGeometryStreamingController.SlotCountFor(metadata,streaming),Is.LessThan(total),"the pool must start smaller than full residency");
            return VirtualGeometryGpuPage.CreateStreamingForTests(metadata,new MemoryStore(bytes,metadata),streaming);
        }

        // 全 page を要求し続けて、常駐の数が変わらなくなるまで(または frames 回まで) Tick を進める。要求 queue は小さいので、1 回では全部入らない。
        private static void Pump(VirtualGeometryGpuPage page,VirtualGeometryStreamMetadata metadata,ref long frame,int frames,bool request){
            int stable=0;int lastResident=-1;
            for(int i=0;i<frames;i++){
                frame++;
                if(request){
                    for(int p=0;p<metadata.Pages.Length;p++){page.StreamingController.Request(p,1000f-p,frame);}
                }
                page.TickStreaming(frame);
                // 描画の完了を模す(GPU の完了番号を進める。feedback が無い試験では、次の frame の Tick へ直接渡す)。
                page.SimulateCompletionForTests();
                int resident=page.StreamingController.Statistics.Resident;
                if(resident==lastResident){stable++;}else{stable=0;lastResident=resident;}
                if(stable>=8){break;}
            }
        }

        [Test]
        public void PressureGrowsThePoolFromTheGlobalBudgetAndKeepsResidentContent(){
            this.page=this.CreateConstrained(out VirtualGeometryStreamMetadata metadata);
            long frame=0;
            this.page.LastDrawFrame=Time.frameCount;
            int initial=this.page.PoolSlotCount;
            Pump(this.page,metadata,ref frame,300,true);
            int residentBefore=this.page.StreamingController.Statistics.Resident;
            Assert.That(residentBefore,Is.GreaterThan(0));
            Assert.That(this.page.StreamingController.PagesWaitingForSlots,Is.GreaterThan(0),"the constrained pool leaves wanted pages without a slot");
            var rootBefore=ReadPageVertices(this.page,0,metadata);
            int growsBefore=VirtualGeometryPagePool.Grows;
            // GPU が品質未達を数え続ける状態(feedback の代わり)で、見直しを繰り返す。
            for(int i=0;i<VirtualGeometryPagePool.PressureChecks+2&&VirtualGeometryPagePool.Grows==growsBefore;i++){
                frame+=VirtualGeometryPagePool.CheckInterval;
                this.page.LastDrawFrame=Time.frameCount;
                this.page.StreamingController.Statistics.QualityTargetMisses=7;
                this.page.TickStreaming(frame);
            }
            Assert.That(VirtualGeometryPagePool.Grows,Is.GreaterThan(growsBefore),"a grow happened");
            Assert.That(this.page.PoolSlotCount,Is.GreaterThan(initial));
            Assert.That(this.page.VertexBuffer.count,Is.EqualTo(this.ExpectedVertexBufferCount(metadata,this.page.PoolSlotCount)));
            if(!this.packed){Assert.That(this.page.IndexBuffer.count,Is.EqualTo(this.page.PoolSlotCount*metadata.SlotIndices/(this.page.IndexPacked?2:1)));}
            else{Assert.That(this.page.IndexBuffer,Is.SameAs(this.page.VertexBuffer),"packed: one pool holds vertices and indices");}
            Assert.That(this.page.StreamingController.SlotCount,Is.EqualTo(this.page.PoolSlotCount));
            var rootAfter=ReadPageVertices(this.page,0,metadata);
            Assert.That(rootAfter,Is.EqualTo(rootBefore),"the resident root page keeps its content when the buffers are reallocated");
            // 増やすこと自体は退避を起こさない(待っている page の入れ替えで 1〜2 個動くことはある)。
            Assert.That(this.page.StreamingController.Statistics.Resident,Is.GreaterThanOrEqualTo(residentBefore-2),"growing does not evict");
            // 増えた分で、待っていた page が置かれていく。
            Pump(this.page,metadata,ref frame,300,true);
            Assert.That(this.page.StreamingController.Statistics.Resident,Is.GreaterThan(residentBefore),"the grown slots hold more pages");
        }

        [Test]
        public void IdlePageShrinksBackToTheInitialSizeAndReturnsTheBudget(){
            this.page=this.CreateConstrained(out VirtualGeometryStreamMetadata metadata);
            long frame=0;
            this.page.LastDrawFrame=Time.frameCount;
            int initial=this.page.PoolSlotCount;
            Pump(this.page,metadata,ref frame,200,true);
            long reservedBefore=VirtualGeometryGpuBudget.ReservedBytes;
            Assert.That(this.page.TryGrowPool(Math.Max(1,initial/2)),Is.GreaterThan(0));
            Assert.That(this.page.PoolSlotCount,Is.GreaterThan(initial));
            Assert.That(VirtualGeometryGpuBudget.ReservedBytes,Is.GreaterThan(reservedBefore),"the grown slots are reserved from the global budget");
            Pump(this.page,metadata,ref frame,200,true);
            // 描かれなくなった。
            this.page.LastDrawFrame=Time.frameCount-VirtualGeometryPagePool.IdleFrames-10;
            int shrinksBefore=VirtualGeometryPagePool.Shrinks;
            for(int i=0;i<60&&VirtualGeometryPagePool.Shrinks==shrinksBefore;i++){
                frame+=VirtualGeometryPagePool.CheckInterval;
                this.page.TickStreaming(frame);
                this.page.SimulateCompletionForTests();
                frame+=2;this.page.TickStreaming(frame);this.page.SimulateCompletionForTests();
            }
            Assert.That(VirtualGeometryPagePool.Shrinks,Is.GreaterThan(shrinksBefore),"the idle page shrank");
            Assert.That(this.page.PoolSlotCount,Is.EqualTo(initial));
            Assert.That(this.page.VertexBuffer.count,Is.EqualTo(this.ExpectedVertexBufferCount(metadata,initial)));
            Assert.That(VirtualGeometryGpuBudget.ReservedBytes,Is.EqualTo(reservedBefore),"the budget returns to the initial reservation");
            Assert.That(this.page.StreamingController.IsShrinking,Is.False);
            Assert.That(this.page.StreamingController.GetState(0),Is.EqualTo(VirtualGeometryPageState.Resident),"the pinned root stays resident");
        }

        [Test]
        public void GrowIsCappedByTheGlobalBudget(){
            this.page=this.CreateConstrained(out VirtualGeometryStreamMetadata metadata);
            // 全体の上限を、いまの確保済みちょうどにする。残りが無ければ増やさない。
            VirtualGeometryGpuBudget.LimitBytes=VirtualGeometryGpuBudget.ReservedBytes;
            int before=this.page.PoolSlotCount;
            Assert.That(this.page.TryGrowPool(8),Is.EqualTo(0));
            Assert.That(this.page.PoolSlotCount,Is.EqualTo(before));
            // 2 slot 分だけ残すと、2 slot だけ増える。
            VirtualGeometryGpuBudget.LimitBytes=VirtualGeometryGpuBudget.ReservedBytes+2L*this.GpuSlotBytes(metadata);
            Assert.That(this.page.TryGrowPool(8),Is.EqualTo(2));
            Assert.That(this.page.PoolSlotCount,Is.EqualTo(before+2));
        }

        [Test]
        public void ArchiveWithAUvRange_UsesTheNarrowVertexAndKeepsTheRange(){
            this.page=this.CreateConstrained(out VirtualGeometryStreamMetadata metadata);
            Assert.That(metadata.UvExtent,Is.GreaterThan(0f),"the archive header records the UV range");
            Assert.That(metadata.UvPacked,Is.True);
            Assert.That(this.page.VertexUvPacked,Is.True);
            Assert.That(this.page.VertexBuffer.stride,Is.EqualTo(4),"the vertex buffer is an array of words");
            Assert.That(this.page.UvExtent,Is.EqualTo(metadata.UvExtent));
            Assert.That(this.page.PackedPool,Is.EqualTo(this.packed));
            if(this.packed){
                Assert.That((long)this.page.VertexBuffer.count*this.page.VertexBuffer.stride,Is.EqualTo((long)this.page.PoolSlotCount*metadata.SlotWords*4),"the pool holds the encoded pages");
            }else{
                Assert.That(this.page.VertexWords,Is.EqualTo(4),"16 byte vertex");
                Assert.That((long)this.page.VertexBuffer.count*this.page.VertexBuffer.stride,Is.EqualTo((long)this.page.PoolSlotCount*metadata.SlotVertices*16),"the pool holds 16 bytes per vertex");
            }
        }

        [Test]
        public void ArchiveWithAWideUvRange_KeepsTheFloatUvVertex(){
            // タイルした UV(範囲の幅が 2 を超える)は、archive でも GPU でも格子にせず float(20 byte)のまま持つ。
            var settings=new VirtualGeometryBuildSettings{MaxTrianglesPerCluster=64,GenerateHierarchy=true,HierarchyFanout=4,SimplificationRatio=0.5f,PositionQuantizationBits=16};
            byte[] bytes=VirtualGeometryStreamCodec.Write(VirtualGeometryBuilder.Build(CreateWaveGrid(120,120,9f),settings).Page);
            VirtualGeometryStreamMetadata metadata=VirtualGeometryStreamCodec.ReadMetadata(new MemoryStream(bytes,false),bytes.Length);
            metadata.PackedPool=this.packed;
            Assert.That(metadata.UvPacked,Is.False);
            var streaming=new VirtualGeometryStreamingSettings{
                GpuGeometryBudgetBytes=(long)metadata.TotalPageSlots*metadata.SlotGeometryBytes,TransferBytesPerFrame=64*1024*1024,IoConcurrency=4,RequestTimeoutFrames=100000
            };
            this.page=VirtualGeometryGpuPage.CreateStreamingForTests(metadata,new MemoryStore(bytes,metadata),streaming);
            Assert.That(this.page.VertexUvPacked,Is.False);
            if(!this.packed){Assert.That(this.page.VertexWords,Is.EqualTo(5));}
            long frame=0;
            this.page.LastDrawFrame=Time.frameCount;
            Pump(this.page,metadata,ref frame,300,true);
            Assert.That(this.page.StreamingController.Statistics.Resident,Is.GreaterThan(0));
            uint[] root=ReadPageVertices(this.page,0,metadata);
            Assert.That(root.Length,Is.EqualTo(this.packed?metadata.Pages[0].ByteCount/4:metadata.Pages[0].VertexCount*5));
        }

        private int ExpectedVertexBufferCount(VirtualGeometryStreamMetadata metadata,int slots)=>this.packed?slots*metadata.SlotWords:slots*metadata.SlotVertices*this.page.VertexWords;
        private long GpuSlotBytes(VirtualGeometryStreamMetadata metadata)=>this.packed?(long)metadata.SlotWords*4:(long)metadata.SlotVertices*this.page.VertexWords*4+(long)metadata.SlotIndices*this.page.IndexBytes;

        // slot の位置にある頂点(圧縮した頂点の 4 または 5 word)を読む。packed の pool では、page の符号化した語をすべて読む。
        private static uint[] ReadPageVertices(VirtualGeometryGpuPage page,int pageIndex,VirtualGeometryStreamMetadata metadata){
            VirtualGeometryPhysicalPage[] table=page.PhysicalPagesForTests;
            int start=(int)table[pageIndex].VertexStart;
            if(page.PackedPool){
                var packedWords=new uint[metadata.Pages[pageIndex].ByteCount/4];
                page.VertexBuffer.GetData(packedWords,0,start,packedWords.Length);
                return packedWords;
            }
            int count=metadata.Pages[pageIndex].VertexCount;
            int wordsPerVertex=page.VertexWords;
            var words=new uint[count*wordsPerVertex];
            page.VertexBuffer.GetData(words,0,start*wordsPerVertex,count*wordsPerVertex);
            return words;
        }
    }
}

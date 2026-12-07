using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// GPU の枠が満杯で、置く場所を待つ page が複数あるとき、使われていない page を 1 回の Tick でまとめて追い出す(2026-11-21)。
    /// 1 個ずつだと「追い出す → GPU が使い終わるのを待つ → 置く」に 2 frame かかり、Earth の止まったカメラでも常駐の出入りが数百 frame 続いた。
    /// まとめる数は 1 frame の転送の上限で置ける数まで。いま使っている page は、まとめて追い出す対象にしない。
    /// </summary>
    public sealed class StreamingBatchEvictionTests{
        private const int VertexCount=4;

        private sealed class Store:IVirtualGeometryPageStore{
            public Task<VirtualGeometryPagePayload> ReadAsync(int page,CancellationToken token)=>
                Task.FromResult(new VirtualGeometryPagePayload(new VirtualGeometryPackedVertex[VertexCount],Array.Empty<uint>()));
        }

        private sealed class Uploader:IVirtualGeometryPageUploader{
            public readonly HashSet<int> Resident=new HashSet<int>();public int Invalidates;
            public void UploadVertices(int slot,int offset,VirtualGeometryPackedVertex[] vertices,int sourceOffset,int count){}
            public void UploadIndices(int slot,int offset,uint[] indices,int sourceOffset,int count){}
            public void Publish(int page,int slot,int generation){Resident.Add(page);}
            public void Invalidate(int page){Invalidates++;Resident.Remove(page);}
        }

        /// <summary>page 0 が root。どの page も 1 slot。slot は root を含めて <paramref name="slots"/> 個、1 frame に <paramref name="pagesPerFrame"/> 個まで転送できる。</summary>
        private static VirtualGeometryStreamingController Create(int pages,int slots,int pagesPerFrame){
            var descriptors=new VirtualGeometryPageDescriptor[pages];
            for(int i=0;i<pages;i++){descriptors[i]=new VirtualGeometryPageDescriptor{ByteCount=VertexCount*32,VertexCount=VertexCount,IndexCount=0};}
            var nodes=new[]{new VirtualGeometryHierarchyNode{PageId=0},new VirtualGeometryHierarchyNode{PageId=0,FirstChild=0,ChildCount=1,Level=1}};
            var metadata=new VirtualGeometryStreamMetadata{Pages=descriptors,Nodes=nodes,GroupLinks=new uint[]{0},Roots=new uint[]{1},
                Clusters=Array.Empty<VirtualGeometryCluster>(),MaxPageVertices=VertexCount,MaxPageIndices=0,FormatVersion=4};
            var settings=new VirtualGeometryStreamingSettings{GpuGeometryBudgetBytes=(long)slots*metadata.SlotGeometryBytes,CpuCacheBudgetBytes=64L*1024*1024,
                IoConcurrency=64,TransferBytesPerFrame=pagesPerFrame*metadata.SlotGeometryBytes,RequestQueueCapacity=1024};
            return new VirtualGeometryStreamingController(metadata,settings,new Store());
        }

        /// <summary>1 frame 進める。GPU は前の frame の提出まで使い終えている。返り値はその Tick で追い出した数。</summary>
        private static int Step(VirtualGeometryStreamingController controller,Uploader uploader,ref long frame,Action<long> requests){
            frame++;requests?.Invoke(frame);int before=uploader.Invalidates;
            controller.Tick(frame,frame,frame-1,uploader);
            return uploader.Invalidates-before;
        }

        /// <summary>page 1〜10 で枠を満たし、その後 20 frame 使わない(古くなる)。</summary>
        private static (VirtualGeometryStreamingController,Uploader) Filled(ref long frame){
            var controller=Create(40,11,4);var uploader=new Uploader();
            for(int i=0;i<30;i++){Step(controller,uploader,ref frame,f=>{for(int p=1;p<=10;p++){controller.Request(p,1,f);}});}
            for(int p=0;p<=10;p++){Assume.That(uploader.Resident.Contains(p),"page "+p+" が常駐していない(前提)");}
            frame+=20;
            return (controller,uploader);
        }

        [Test]
        public void StalePagesAreEvictedTogetherForSeveralWaitingPages(){
            long frame=0;var (controller,uploader)=Filled(ref frame);
            int maxPerTick=0;int frames=0;
            while(frames<40){
                frames++;
                maxPerTick=Math.Max(maxPerTick,Step(controller,uploader,ref frame,f=>{for(int p=11;p<=18;p++){controller.Request(p,2,f);}}));
                bool all=true;for(int p=11;p<=18;p++){all&=uploader.Resident.Contains(p);}
                if(all){break;}
            }
            // 退避した slot は GPU が使い終わるまで数 frame 空かないので、1 frame に置ける数(4)の 4 frame 分まで先に追い出す(2026-11-22 から。前は 4 個まで)。
            // ただし待っている page の数(8)を超えては追い出さない。
            Assert.That(maxPerTick,Is.EqualTo(8),"待つ page が 8 個なら、8 個をまとめて追い出す(置ける数 4 × 4 frame の 16 個までで、待つ数を超えない)");
            Assert.That(frames,Is.LessThanOrEqualTo(8),"8 個が数 frame で常駐する(1 個ずつなら約 16 frame)");
            for(int p=0;p<=10;p++){if(!uploader.Resident.Contains(p)){Assert.That(p,Is.Not.EqualTo(0),"root は追い出さない");}}
        }

        [Test]
        public void PagesInUseAreNotEvictedInABatch(){
            long frame=0;var (controller,uploader)=Filled(ref frame);
            int maxPerTick=0;
            for(int i=0;i<30;i++){
                // 1〜10 は毎 frame 使われている(優先度は待つ page より低い)。今までどおり 1 個ずつは追い出せるが、まとめては追い出さない
                maxPerTick=Math.Max(maxPerTick,Step(controller,uploader,ref frame,f=>{for(int p=1;p<=10;p++){controller.Touch(p,1,f);}for(int p=11;p<=18;p++){controller.Request(p,2,f);}}));
            }
            Assert.That(maxPerTick,Is.LessThanOrEqualTo(1),"使用中の page は、1 回に 1 個まで");
        }

        [Test]
        public void PagesInUseWithAHigherPriorityAreNeverEvicted(){
            long frame=0;var (controller,uploader)=Filled(ref frame);
            int before=uploader.Invalidates;
            for(int i=0;i<30;i++){
                Step(controller,uploader,ref frame,f=>{for(int p=1;p<=10;p++){controller.Touch(p,3,f);}for(int p=11;p<=18;p++){controller.Request(p,2,f);}});
            }
            Assert.That(uploader.Invalidates-before,Is.Zero,"使用中で優先度の高い page は追い出さない");
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;

namespace Omni.Streaming.Tests{
    /// <summary>固定payloadと閉じたgateで同期I/Oの停止を再現し、非同期経路の所有権と回復を検査する。</summary>
    public sealed class LocalStreamingIoTests{
        private sealed class Disk:IContentStore{
            public readonly MemoryStore Store=new MemoryStore(1024*1024);
            public readonly ManualResetEventSlim Entered=new ManualResetEventSlim(false),Release=new ManualResetEventSlim(false);
            public bool BlockRead,BlockWrite;public int Reads,Writes;
            public bool RequiresVerification=>true;public long UsedBytes=>this.Store.UsedBytes;
            public bool Contains(in ContentId id)=>this.Store.Contains(in id);
            public bool Remove(in ContentId id)=>this.Store.Remove(in id);
            public bool TryGet(in ContentId id,out PooledBuffer buffer){Interlocked.Increment(ref this.Reads);if(this.BlockRead){this.Entered.Set();if(!this.Release.Wait(5000))throw new TimeoutException();}return this.Store.TryGet(in id,out buffer);}
            public void Put(in ContentId id,PooledBuffer buffer){Interlocked.Increment(ref this.Writes);if(this.BlockWrite){this.Entered.Set();if(!this.Release.Wait(5000))throw new TimeoutException();}this.Store.Put(in id,buffer);}
        }
        private static void Drain(LocalIoSession session){
            Assert.IsTrue(SpinWait.SpinUntil(()=>{session.Pump();return session.OutstandingBytes==0&&LocalIoDispatcher.ActiveWorkers==0;},5000),"I/O did not quiesce");
        }
        [TestCase(false)][TestCase(true)]
        public void BlockedCacheWriteStopsOnlyTheSynchronousOwner(bool asynchronous){
            var world=new TestWorld(1,100);var disk=new Disk{BlockWrite=true};var memory=new MemoryStore(1024);
            using var session=new LocalIoSession(1024);
            IContentStore store=asynchronous?(IContentStore)new AsyncLocalContentStore(memory,disk,session):new TieredStore(memory,disk);
            using var host=new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog,Source=world.Source,Clock=world.Clock,Store=store,Decoders={world.Decoder}});
            Wanting.Set(host.CreateInterest(),world.Keys);var returned=new ManualResetEventSlim(false);Exception failure=null;
            var owner=new Thread(()=>{try{host.Tick(FrameBudget.Unlimited);}catch(Exception e){failure=e;}finally{returned.Set();}});
            owner.Start();
            try{
                Assert.IsTrue(disk.Entered.Wait(3000),"fixed I/O never began");
                if(asynchronous)Assert.IsTrue(returned.Wait(1000),"Host waited for disk");else Assert.IsFalse(returned.IsSet,"sync control must remain blocked");
            }finally{disk.Release.Set();Assert.IsTrue(owner.Join(5000));}
            Assert.IsNull(failure);Assert.IsTrue(host.TryAcquire(world.Keys[0],out var lease));using(lease)CollectionAssert.AreEqual(world.Contents[0],((TestPayload)lease.Payload).Bytes);
            Drain(session);host.Dispose();memory.Clear();disk.Store.Clear();
        }
        [TestCase(false)][TestCase(true)]
        public void DiskReadIsPendingUntilCompleteAndInvalidationDiscardsTheOldResult(bool invalidate){
            var world=new TestWorld(1,100);var disk=new Disk{BlockRead=true};var pool=new ArrayBufferPool(0);var content=pool.Rent(100);world.Contents[0].CopyTo(content.Memory);
            var id=ContentId.Compute(world.Contents[0]);disk.Store.Put(in id,content);content.Release();
            using var session=new LocalIoSession(1024);var memory=new MemoryStore(1024);
            var store=new AsyncLocalContentStore(memory,disk,session,new[]{new KeyValuePair<ContentId,long>(id,100)});
            using var host=new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog,Source=world.Source,Clock=world.Clock,Store=store,Decoders={world.Decoder}});
            Wanting.Set(host.CreateInterest(),world.Keys);host.Tick(FrameBudget.Unlimited);
            try{
                Assert.IsTrue(disk.Entered.Wait(3000));host.Tick(FrameBudget.Unlimited);
                Assert.AreEqual(PayloadState.Pending,host.GetState(world.Keys[0]));Assert.AreEqual(0,host.GetStats().RequestsStarted);
                if(invalidate){host.InvalidateAll();Assert.IsFalse(host.TryAcquire(world.Keys[0],out _));}
            }finally{disk.BlockRead=false;disk.Release.Set();}
            Assert.IsTrue(SpinWait.SpinUntil(()=>{host.Tick(FrameBudget.Unlimited);return host.GetState(world.Keys[0])==PayloadState.Resident;},5000));
            Assert.AreEqual(0,host.GetStats().RequestsStarted);Assert.AreEqual(1,world.Decoder.DecodedCount);
            host.Dispose();session.Dispose();Drain(session);memory.Clear();disk.Store.Clear();
        }
        [Test]
        public void CorruptedAsyncCacheIsRemovedAndFetchedWithoutDecodingCorruption(){
            var world=new TestWorld(1,100);var disk=new Disk();var pool=new ArrayBufferPool(0);var bad=pool.Rent(100);
            var id=ContentId.Compute(world.Contents[0]);disk.Store.Put(in id,bad);bad.Release();
            using var session=new LocalIoSession(1024);var memory=new MemoryStore(1024);
            var store=new AsyncLocalContentStore(memory,disk,session,new[]{new KeyValuePair<ContentId,long>(id,100)});
            using var host=new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog,Source=world.Source,Clock=world.Clock,Store=store,Decoders={world.Decoder}});
            Wanting.Set(host.CreateInterest(),world.Keys);
            Assert.IsTrue(SpinWait.SpinUntil(()=>{host.Tick(FrameBudget.Unlimited);return host.GetState(world.Keys[0])==PayloadState.Resident;},5000));
            Assert.AreEqual(1,host.GetStats().IntegrityFailures);Assert.AreEqual(1,world.Decoder.DecodedCount);Assert.AreEqual(1,host.GetStats().RequestsStarted);
            Assert.IsTrue(host.TryAcquire(world.Keys[0],out var lease));using(lease)CollectionAssert.AreEqual(world.Contents[0],((TestPayload)lease.Payload).Bytes);
            host.Dispose();session.Dispose();Drain(session);memory.Clear();disk.Store.Clear();
        }
        [Test]
        public void CancelledReadReleasesItsBufferAndReservationAfterTheIoStops(){
            var disk=new Disk{BlockRead=true};var pool=new ArrayBufferPool(0);var data=pool.Rent(100);var id=ContentId.Compute(data.ReadOnlyMemory.Span);disk.Store.Put(in id,data);data.Release();
            using var session=new LocalIoSession(100);var memory=new MemoryStore(0);var store=new AsyncLocalContentStore(memory,disk,session,new[]{new KeyValuePair<ContentId,long>(id,100)});
            var request=store.BeginRead(in id);
            try{Assert.IsTrue(disk.Entered.Wait(3000));request.Cancel();Assert.IsTrue(request.IsDone);Assert.IsFalse(request.IsSuccess);Assert.LessOrEqual(session.OutstandingBytes,100);}
            finally{disk.Release.Set();session.Dispose();}
            Drain(session);Assert.AreEqual(0,store.PendingReads);disk.Store.Clear();
        }
        [Test]
        public void PrunedRecordReleasesItsUnconsumedCacheReadSlot(){
            var world=new TestWorld(1,100);var disk=new Disk{BlockRead=true};var pool=new ArrayBufferPool(0);var content=pool.Rent(100);world.Contents[0].CopyTo(content.Memory);
            var id=ContentId.Compute(world.Contents[0]);disk.Store.Put(in id,content);content.Release();
            using var session=new LocalIoSession(1024);var memory=new MemoryStore(0);
            var store=new AsyncLocalContentStore(memory,disk,session,new[]{new KeyValuePair<ContentId,long>(id,100)});
            var options=StreamingOptions.Default;options.RecordRetentionTicks=1;
            using var host=new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog,Source=world.Source,Clock=world.Clock,Store=store,Decoders={world.Decoder},Options=options});
            var interest=host.CreateInterest();Wanting.Set(interest,world.Keys);host.Tick(FrameBudget.Unlimited);
            try{Assert.IsTrue(disk.Entered.Wait(3000),"cache read never began");}finally{disk.BlockRead=false;disk.Release.Set();}
            // 読込は完了したが、関心から外れたので結果は受け取られない。記録の整理(64 tickごと)を越えて回す。
            Assert.IsTrue(SpinWait.SpinUntil(()=>LocalIoDispatcher.ActiveWorkers==0,5000));
            Wanting.Set(interest,Array.Empty<StreamKey>());
            for(int i=0;i<130;i++){host.Tick(FrameBudget.Unlimited);}
            Assert.AreEqual(0,store.PendingReads,"pruned record must not keep a cache-read slot");
            Assert.AreEqual(0,session.OutstandingBytes,"pruned record must release the I/O reservation");
            // 同じ鍵をもう一度欲しがると、通信せずcacheから届く。
            Wanting.Set(interest,world.Keys);
            Assert.IsTrue(SpinWait.SpinUntil(()=>{host.Tick(FrameBudget.Unlimited);return host.GetState(world.Keys[0])==PayloadState.Resident;},5000));
            Assert.AreEqual(0,host.GetStats().RequestsStarted);
            host.Dispose();session.Dispose();Drain(session);memory.Clear();disk.Store.Clear();
        }
        [Test]
        public void CacheReadSlotIsReturnedAsSoonAsTheKeyIsNoLongerWanted(){
            var world=new TestWorld(1,100);var disk=new Disk{BlockRead=true};var pool=new ArrayBufferPool(0);var content=pool.Rent(100);world.Contents[0].CopyTo(content.Memory);
            var id=ContentId.Compute(world.Contents[0]);disk.Store.Put(in id,content);content.Release();
            using var session=new LocalIoSession(1024);var memory=new MemoryStore(0);
            var store=new AsyncLocalContentStore(memory,disk,session,new[]{new KeyValuePair<ContentId,long>(id,100)});
            using var host=new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog,Source=world.Source,Clock=world.Clock,Store=store,Decoders={world.Decoder}});
            var interest=host.CreateInterest();Wanting.Set(interest,world.Keys);host.Tick(FrameBudget.Unlimited);
            try{Assert.IsTrue(disk.Entered.Wait(3000),"cache read never began");}finally{disk.BlockRead=false;disk.Release.Set();}
            Assert.IsTrue(SpinWait.SpinUntil(()=>LocalIoDispatcher.ActiveWorkers==0,5000));
            // 記録の保持期間(既定600 tick)を待たずに、関心から外れた次のtickで枠を返す。枠は全キー共通の上限なので、遅れるだけで他のキーが止まる。
            Wanting.Set(interest,Array.Empty<StreamKey>());host.Tick(FrameBudget.Unlimited);
            Assert.AreEqual(0,store.PendingReads,"an unwanted key must not keep a cache-read slot");
            Assert.AreEqual(0,session.OutstandingBytes,"an unwanted key must release the I/O reservation");
            Wanting.Set(interest,world.Keys);
            Assert.IsTrue(SpinWait.SpinUntil(()=>{host.Tick(FrameBudget.Unlimited);return host.GetState(world.Keys[0])==PayloadState.Resident;},5000));
            Assert.AreEqual(0,host.GetStats().RequestsStarted);
            host.Dispose();session.Dispose();Drain(session);memory.Clear();disk.Store.Clear();
        }
        private sealed class MissingFile:IByteSource{
            public int Calls;public ByteSourceInfo Info=>new ByteSourceInfo("missing",true);
            public IByteRequest Begin(in ByteLocation location,BufferPool pool){Interlocked.Increment(ref this.Calls);return CompletedByteRequest.Failure("missing file");}
        }
        [TestCase(64,1)][TestCase(1000,0)]
        public void FailedOrOversizeFileRequestReleasesTheReservation(int length,int expectedCalls){
            using var session=new LocalIoSession(100);var inner=new MissingFile();var source=new QueuedFileByteSource(inner,session);
            var request=source.Begin(new ByteLocation(0,0,length),new ArrayBufferPool(0));
            Assert.IsTrue(SpinWait.SpinUntil(()=>request.IsDone,3000));Assert.IsFalse(request.IsSuccess);Assert.AreEqual(expectedCalls,inner.Calls);
            Drain(session);Assert.AreEqual(0,session.OutstandingBytes);request.Cancel();
        }
    }
}

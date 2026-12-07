using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Streaming;

namespace Omni.Streaming.Tests{
    public sealed class StreamKeyTests{
        [Test]
        public void ParentAndChildAreInverse(){
            var key=new StreamKey(3,2,5,17,9);
            for(int i=0;i<4;i++){
                StreamKey child=key.Child(i);
                Assert.AreEqual(key.Level+1,child.Level);
                Assert.IsTrue(child.TryParent(out StreamKey parent));
                Assert.AreEqual(key,parent);
                Assert.AreEqual(i,child.ChildIndex);
                Assert.IsTrue(child.IsWithin(key));
            }
            Assert.IsFalse(StreamKey.Root(1,0).TryParent(out _));
        }

        [Test]
        public void IsWithinRequiresSameLayerFaceAndRange(){
            var ancestor=new StreamKey(1,0,3,2,5);
            Assert.IsTrue(new StreamKey(1,0,5,9,21).IsWithin(ancestor));
            Assert.IsFalse(new StreamKey(1,0,5,16,21).IsWithin(ancestor));
            Assert.IsFalse(new StreamKey(2,0,5,9,21).IsWithin(ancestor));
            Assert.IsFalse(new StreamKey(1,1,5,9,21).IsWithin(ancestor));
            Assert.IsFalse(ancestor.IsWithin(new StreamKey(1,0,5,9,21)));
        }

        [Test]
        public void OutOfRangeKeysAreRejected(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new StreamKey(1,0,3,8,0));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new StreamKey(1,0,32,0,0));
            var deepest=new StreamKey(1,0,StreamKey.MaximumLevel,0,0);
            Assert.IsFalse(deepest.TryChild(0,out _));
        }

        [Test]
        public void HilbertIsABijectionWhoseNeighborsAreAdjacent(){
            for(int level=0;level<=5;level++){
                uint side=1u<<level;
                var seen=new HashSet<ulong>();
                for(uint y=0;y<side;y++){
                    for(uint x=0;x<side;x++){
                        ulong d=SpatialOrder.Hilbert(level,x,y);
                        Assert.Less(d,(ulong)side*side);
                        Assert.IsTrue(seen.Add(d),"duplicate at level "+level);
                        SpatialOrder.InverseHilbert(level,d,out uint rx,out uint ry);
                        Assert.AreEqual((x,y),(rx,ry));
                    }
                }
                for(ulong d=0;d+1<(ulong)side*side;d++){
                    SpatialOrder.InverseHilbert(level,d,out uint ax,out uint ay);
                    SpatialOrder.InverseHilbert(level,d+1,out uint bx,out uint by);
                    Assert.AreEqual(1,Math.Abs((long)ax-bx)+Math.Abs((long)ay-by),"not adjacent at "+d+" level "+level);
                }
            }
        }

        [Test]
        public void HashesSpreadNeighborKeys(){
            var hashes=new HashSet<int>();
            for(uint x=0;x<64;x++){for(uint y=0;y<64;y++){hashes.Add(new StreamKey(1,0,6,x,y).GetHashCode());}}
            Assert.Greater(hashes.Count,4000);
        }
    }

    public sealed class ContentIdTests{
        [Test]
        public void SameBytesGiveSameIdAndDifferentBytesDiffer(){
            byte[] a={1,2,3,4},b={1,2,3,5};
            Assert.AreEqual(ContentId.Compute(a),ContentId.Compute((byte[])a.Clone()));
            Assert.AreNotEqual(ContentId.Compute(a),ContentId.Compute(b));
            Assert.IsTrue(ContentId.Compute(ReadOnlySpan<byte>.Empty).High!=0||ContentId.Compute(ReadOnlySpan<byte>.Empty).Low!=0);
        }

        [Test]
        public void KnownSha256Prefix(){
            // SHA-256("abc") = ba7816bf 8f01cfea 414140de 5dae2223 ...
            ContentId id=ContentId.Compute(new byte[]{(byte)'a',(byte)'b',(byte)'c'});
            Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223",id.ToString());
        }

        [Test]
        public void TextAndBinaryRoundTrip(){
            ContentId id=ContentId.Compute(new byte[]{9,9,9});
            Assert.IsTrue(ContentId.TryParse(id.ToString(),out ContentId parsed));
            Assert.AreEqual(id,parsed);
            var bytes=new byte[16];
            id.Write(bytes);
            Assert.AreEqual(id,ContentId.Read(bytes));
            Assert.IsFalse(ContentId.TryParse("xyz",out _));
            Assert.IsFalse(ContentId.TryParse(new string('g',32),out _));
            Assert.IsTrue(default(ContentId).IsEmpty);
        }
    }

    public sealed class PooledBufferTests{
        [Test]
        public void BufferIsReusedAfterTheLastReleaseAndOnlyThen(){
            var pool=new ArrayBufferPool();
            PooledBuffer a=pool.Rent(1000);
            Assert.AreEqual(1000,a.Length);
            PooledBuffer view=a.Slice(10,100);
            a.Release();
            Assert.AreEqual(0,pool.RetainedBytes,"the slice still holds the parent");
            Assert.AreEqual(100,view.Length);
            view.Release();
            Assert.AreEqual(1024,pool.RetainedBytes);
            PooledBuffer b=pool.Rent(900);
            Assert.AreEqual(0,pool.RetainedBytes,"the returned array is reused");
            b.Release();
        }

        [Test]
        public void ReleasingTooOftenAndUsingAfterReleaseAreErrors(){
            var pool=new ArrayBufferPool();
            PooledBuffer a=pool.Rent(10);
            a.Release();
            Assert.Throws<InvalidOperationException>(()=>a.Release());
            Assert.Throws<ObjectDisposedException>(()=>a.Retain());
        }

        [Test]
        public void SliceBoundsAreChecked(){
            var pool=new ArrayBufferPool();
            PooledBuffer a=pool.Rent(10);
            Assert.Throws<ArgumentOutOfRangeException>(()=>a.Slice(5,6));
            Assert.Throws<ArgumentOutOfRangeException>(()=>a.Slice(-1,2));
            a.Release();
        }

        [Test]
        public void RetainLimitCapsWhatThePoolKeeps(){
            var pool=new ArrayBufferPool(1000);
            PooledBuffer a=pool.Rent(2000);
            a.Release();
            Assert.AreEqual(0,pool.RetainedBytes);
        }
    }

    public sealed class StoreTests{
        private static PooledBuffer Make(BufferPool pool,int length,byte fill){
            PooledBuffer buffer=pool.Rent(length);
            buffer.Memory.Span.Fill(fill);
            return buffer;
        }

        [Test]
        public void MemoryStoreEvictsTheOldestWhenOverBudgetButNotBuffersInUse(){
            var pool=new ArrayBufferPool();
            var store=new MemoryStore(250);
            ContentId a=new ContentId(0,1),b=new ContentId(0,2),c=new ContentId(0,3);
            PooledBuffer ba=Make(pool,100,1);
            store.Put(a,ba);
            PooledBuffer bb=Make(pool,100,2);
            store.Put(b,bb);
            Assert.IsTrue(store.TryGet(a,out PooledBuffer held));
            PooledBuffer bc=Make(pool,100,3);
            store.Put(c,bc);
            Assert.IsTrue(store.Contains(a),"a was touched most recently after b");
            Assert.IsFalse(store.Contains(b),"b was the oldest");
            Assert.IsTrue(store.Contains(c));
            Assert.AreEqual(200,store.UsedBytes);
            Assert.AreEqual(1,store.Evictions);
            // 取り出してあるバッファは、ストアが外しても利用者が持つ間は生きる。
            store.Remove(a);
            Assert.AreEqual(1,held.Memory.Span[0]);
            held.Release();ba.Release();bb.Release();bc.Release();
        }

        [Test]
        public void MemoryStoreIgnoresBuffersLargerThanTheBudget(){
            var pool=new ArrayBufferPool();
            var store=new MemoryStore(50);
            PooledBuffer big=Make(pool,100,9);
            store.Put(new ContentId(0,1),big);
            Assert.IsFalse(store.Contains(new ContentId(0,1)));
            big.Release();
        }

        [Test]
        public void TieredStorePromotesToFasterTiers(){
            var pool=new ArrayBufferPool();
            var fast=new MemoryStore(1000);
            var slow=new MemoryStore(1000);
            var tiered=new TieredStore(fast,slow);
            ContentId id=new ContentId(5,5);
            PooledBuffer data=Make(pool,10,4);
            slow.Put(id,data);
            data.Release();
            Assert.IsFalse(fast.Contains(id));
            Assert.IsTrue(tiered.TryGet(id,out PooledBuffer got));
            Assert.IsTrue(fast.Contains(id),"found in the slow tier, promoted");
            got.Release();
            PooledBuffer second=Make(pool,10,5);
            tiered.Put(new ContentId(6,6),second);
            second.Release();
            Assert.IsTrue(fast.Contains(new ContentId(6,6))&&slow.Contains(new ContentId(6,6)),"writes go through every tier");
        }
    }

    public sealed class ImpairedSourceTests{
        [Test]
        public void LatencyAndBandwidthDelayCompletionOnTheClock(){
            var clock=new ManualClock();
            var memory=new MemoryByteSource();
            memory.Add(new byte[10000]);
            var source=new ImpairedByteSource(memory,clock){LatencySeconds=0.1,BytesPerSecond=10000};
            var pool=new ArrayBufferPool();
            IByteRequest first=source.Begin(new ByteLocation(0,0,5000),pool);
            IByteRequest second=source.Begin(new ByteLocation(0,5000,5000),pool);
            Assert.IsFalse(first.IsDone);
            clock.AdvanceSeconds(0.55);
            Assert.IsFalse(first.IsDone);
            clock.AdvanceSeconds(0.1);
            Assert.IsTrue(first.IsDone&&first.IsSuccess);
            Assert.IsFalse(second.IsDone,"the link carries one request at a time");
            clock.AdvanceSeconds(0.5);
            Assert.IsTrue(second.IsDone);
            first.TakeResult().Release();second.TakeResult().Release();
        }

        [Test]
        public void FailuresAreDeterministicForASeed(){
            int[] Run(){
                var clock=new ManualClock();
                var memory=new MemoryByteSource();
                memory.Add(new byte[100]);
                var source=new ImpairedByteSource(memory,clock,seed:7){FailureRate=0.5};
                var pool=new ArrayBufferPool();
                var outcome=new int[40];
                for(int i=0;i<outcome.Length;i++){
                    IByteRequest request=source.Begin(new ByteLocation(0,0,10),pool);
                    Assert.IsTrue(request.IsDone);
                    outcome[i]=request.IsSuccess?1:0;
                    if(request.IsSuccess){request.TakeResult().Release();}
                }
                return outcome;
            }
            int[] a=Run(),b=Run();
            CollectionAssert.AreEqual(a,b);
            Assert.Greater(Array.IndexOf(a,0),-1);
            Assert.Greater(Array.IndexOf(a,1),-1);
        }

        [Test]
        public void OutOfRangeRequestsFail(){
            var memory=new MemoryByteSource();
            memory.Add(new byte[10]);
            IByteRequest request=memory.Begin(new ByteLocation(0,5,10),new ArrayBufferPool());
            Assert.IsTrue(request.IsDone);
            Assert.IsFalse(request.IsSuccess);
            Assert.IsNotNull(request.Error);
            request=memory.Begin(new ByteLocation(3,0,1),new ArrayBufferPool());
            Assert.IsFalse(request.IsSuccess);
        }
    }

    /// <summary>手で完了させる非同期の取得元(HTTP のように、時計とは関係なく後で終わる)。</summary>
    internal sealed class ManualAsyncSource:IByteSource{
        public readonly System.Collections.Generic.List<ManualRequest> Requests=new System.Collections.Generic.List<ManualRequest>();
        public ByteSourceInfo Info=>new ByteSourceInfo("manual",true);

        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            var request=new ManualRequest(pool.Rent(location.Length));
            this.Requests.Add(request);
            return request;
        }

        internal sealed class ManualRequest:IByteRequest{
            private PooledBuffer result;
            private bool done,success;
            public bool Canceled;
            public ManualRequest(PooledBuffer buffer){this.result=buffer;}
            public bool IsDone=>this.done;
            public bool IsSuccess=>this.done&&this.success;
            public string Error=>this.done&&!this.success?"manual failure":null;
            public long ReceivedBytes=>this.done&&this.success?this.result.Length:0;
            public void Complete(){this.done=true;this.success=true;}
            public void CompleteWithFailure(){this.done=true;this.success=false;this.result?.Release();this.result=null;}
            public PooledBuffer TakeResult(){PooledBuffer r=this.result;this.result=null;return r;}
            public void Cancel(){this.Canceled=true;this.done=true;this.success=false;this.result?.Release();this.result=null;}
        }
    }

    public sealed class ImpairedOverAsyncSourceTests{
        [Test]
        public void WithZeroDelayARequestIsNotDoneUntilTheAsyncInnerIsDone(){
            var inner=new ManualAsyncSource();
            var clock=new ManualClock();
            var impaired=new ImpairedByteSource(inner,clock);
            IByteRequest request=impaired.Begin(new ByteLocation(0,0,16),new ArrayBufferPool());
            Assert.IsFalse(request.IsDone,"the time has passed (no latency) but the inner request is still running");
            Assert.IsFalse(request.IsSuccess);
            Assert.AreEqual(1,impaired.InFlight);
            inner.Requests[0].Complete();
            Assert.IsTrue(request.IsDone);
            Assert.IsTrue(request.IsSuccess);
            Assert.IsNull(request.Error);
            Assert.AreEqual(16,request.ReceivedBytes);
            request.TakeResult().Release();
            Assert.AreEqual(0,impaired.InFlight);
        }

        [Test]
        public void ALateInnerFailureIsReportedWithTheInnersError(){
            var inner=new ManualAsyncSource();
            var impaired=new ImpairedByteSource(inner,new ManualClock());
            IByteRequest request=impaired.Begin(new ByteLocation(0,0,16),new ArrayBufferPool());
            Assert.IsFalse(request.IsDone);
            inner.Requests[0].CompleteWithFailure();
            Assert.IsTrue(request.IsDone);
            Assert.IsFalse(request.IsSuccess);
            Assert.AreEqual("manual failure",request.Error);
        }

        [Test]
        public void LatencyAndAnAsyncInnerBothHaveToBeFinished(){
            var inner=new ManualAsyncSource();
            var clock=new ManualClock();
            var impaired=new ImpairedByteSource(inner,clock){LatencySeconds=1.0};
            IByteRequest request=impaired.Begin(new ByteLocation(0,0,8),new ArrayBufferPool());
            inner.Requests[0].Complete();
            Assert.IsFalse(request.IsDone,"the inner is done but the latency has not passed");
            clock.AdvanceSeconds(1.1);
            Assert.IsTrue(request.IsDone);
            Assert.IsTrue(request.IsSuccess);
            request.TakeResult().Release();
        }

        [Test]
        public void AnInjectedFailureDoesNotWaitForTheInnerAndCancelsIt(){
            var inner=new ManualAsyncSource();
            var impaired=new ImpairedByteSource(inner,new ManualClock());
            impaired.FailNext(1);
            IByteRequest request=impaired.Begin(new ByteLocation(0,0,8),new ArrayBufferPool());
            Assert.IsTrue(request.IsDone,"an injected failure is not delayed by the slow inner");
            Assert.IsFalse(request.IsSuccess);
            Assert.AreEqual("injected failure",request.Error);
            Assert.IsTrue(inner.Requests[0].Canceled,"the inner request is not left running");
            Assert.AreEqual(0,impaired.InFlight);
        }

        [Test]
        public void CancelingARequestWhoseInnerIsStillRunningCountsAsACancelation(){
            var inner=new ManualAsyncSource();
            var impaired=new ImpairedByteSource(inner,new ManualClock());
            IByteRequest request=impaired.Begin(new ByteLocation(0,0,8),new ArrayBufferPool());
            request.Cancel();
            Assert.AreEqual(1,impaired.CanceledCount,"it was still in flight");
            Assert.IsTrue(inner.Requests[0].Canceled);
            Assert.IsTrue(request.IsDone);
            Assert.AreEqual(0,impaired.InFlight);
        }
    }
}

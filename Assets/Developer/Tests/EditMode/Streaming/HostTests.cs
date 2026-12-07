using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Streaming;

namespace Omni.Streaming.Tests{
    public sealed class HostBasicTests{
        [Test]
        public void WantedKeyBecomesResidentWithTheCatalogContent(){
            var world=new TestWorld(8,100);world.Build();
            IInterestWriter interest=world.Host.CreateInterest();
            Wanting.Set(interest,world.Keys.Take(3));
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)&&world.IsResident(1)&&world.IsResident(2)));
            for(int i=0;i<3;i++){CollectionAssert.AreEqual(world.Contents[i],world.ResidentBytes(i));}
            Assert.AreEqual(PayloadState.Unknown,world.Host.GetState(world.Keys[5]),"not requested");
            Assert.IsFalse(world.Host.TryAcquire(world.Keys[5],out _));
        }

        [Test]
        public void AbsentKeysAreNeverRequestedAndAreNotUnavailable(){
            var world=new TestWorld(2,50);world.Build();
            StreamKey missing=new StreamKey(1,0,6,40,40);
            world.Catalog.MarkAbsent(missing);
            Wanting.Set(world.Host.CreateInterest(),new[]{missing,new StreamKey(1,0,6,41,41)});
            for(int i=0;i<10;i++){world.Tick();}
            Assert.AreEqual(PayloadState.Absent,world.Host.GetState(missing));
            Assert.AreEqual(PayloadState.Absent,world.Host.GetState(new StreamKey(1,0,6,41,41)),"unknown keys are absent in this catalog");
            Assert.AreEqual(0,world.Source.Log.Count,"no request for absent keys");
        }

        [Test]
        public void UnavailableIsRecheckedAfterTheConfiguredTimeAndRecovers(){
            var world=new TestWorld(1,50);
            world.Catalog.UnknownKeys=CatalogLookup.Unavailable;
            StreamKey late=new StreamKey(1,0,6,50,50);
            world.Options=new StreamingOptions{UnavailableRecheckSeconds=1.0};
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),new[]{late});
            world.Tick(100);
            Assert.AreEqual(PayloadState.Unavailable,world.Host.GetState(late));
            int lookups=world.Catalog.LookupCount;
            for(int i=0;i<5;i++){world.Tick(100);}
            Assert.AreEqual(lookups,world.Catalog.LookupCount,"not asked again before the interval");
            byte[] content={5,4,3,2,1};
            world.Memory.Add(content);
            world.Catalog.Add(late,new CatalogEntry(ContentId.Compute(content),new ByteLocation(1,0,5),TestDecoder.KindCode));
            Assert.IsTrue(world.RunUntil(()=>world.Host.GetState(late)==PayloadState.Resident,200,100));
        }

        [Test]
        public void LazilyLoadedCatalogsAreWaitedFor(){
            var world=new TestWorld(2,50);
            world.Catalog.PendingPumps=5;
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            world.Tick();
            Assert.AreEqual(PayloadState.Pending,world.Host.GetState(world.Keys[0]));
            Assert.AreEqual(0,world.Source.Log.Count);
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)&&world.IsResident(1)));
        }

        [Test]
        public void MissingLayerIsUnavailableNotAbsent(){
            var layered=new LayeredCatalog();
            var inner=new InMemoryCatalog();
            layered.Set(1,inner);
            Assert.AreEqual(CatalogLookup.Unavailable,layered.Lookup(new StreamKey(9,0,0,0,0),out _));
            Assert.AreEqual(CatalogLookup.Absent,layered.Lookup(new StreamKey(1,0,0,0,0),out _));
        }

        [Test]
        public void KeysSharingContentCauseOneRequest(){
            var world=new TestWorld(1,64);world.Build();
            StreamKey other=new StreamKey(1,0,6,60,60);
            world.Catalog.Add(other,new CatalogEntry(ContentId.Compute(world.Contents[0]),new ByteLocation(0,0,64),TestDecoder.KindCode));
            Wanting.Set(world.Host.CreateInterest(),new[]{world.Keys[0],other});
            Assert.IsTrue(world.RunUntil(()=>world.Host.GetState(other)==PayloadState.Resident&&world.IsResident(0)));
            Assert.AreEqual(1,world.Source.Log.Count);
            Assert.AreEqual(2,world.Decoder.DecodedCount,"each key has its own decoded payload");
        }

        [Test]
        public void DecoderWithoutKindFailsTheKeyForGood(){
            var world=new TestWorld(1,10);
            world.Catalog.Add(world.Keys[0],new CatalogEntry(ContentId.Compute(world.Contents[0]),new ByteLocation(0,0,10),99));
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            for(int i=0;i<20;i++){world.Tick();}
            Assert.AreEqual(PayloadState.Failed,world.Host.GetState(world.Keys[0]));
            StringAssert.Contains("no decoder",world.Host.GetError(world.Keys[0]));
            Assert.AreEqual(1,world.Source.Log.Count,"a decoding problem is not retried");
        }

        [Test]
        public void DecodeFailureIsTerminalUntilInvalidated(){
            var world=new TestWorld(1,10);world.Build();
            world.Decoder.Reject=_=>true;
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            for(int i=0;i<20;i++){world.Tick(1000);}
            Assert.AreEqual(PayloadState.Failed,world.Host.GetState(world.Keys[0]));
            Assert.AreEqual(1,world.Decoder.DecodedCount);
            Assert.AreEqual(1,world.Host.GetStats().DecodeFailures);
            world.Decoder.Reject=null;
            world.Host.Invalidate(world.Keys[0]);
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)));
        }
    }

    public sealed class HostTransferTests{
        [Test]
        public void AdjacentContentsAreFetchedWithOneRequestAndSplitCorrectly(){
            var world=new TestWorld(8,100);world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>Enumerable.Range(0,8).All(world.IsResident)));
            Assert.AreEqual(1,world.Source.Log.Count);
            Assert.AreEqual(new ByteLocation(0,0,800),world.Source.Log[0]);
            for(int i=0;i<8;i++){CollectionAssert.AreEqual(world.Contents[i],world.ResidentBytes(i));}
            Assert.AreEqual(7,world.Host.GetStats().Coalesced);
        }

        [Test]
        public void GapsBeyondTheLimitAreNotBridged(){
            var world=new TestWorld(4,100,gap:5000);
            world.Options=new StreamingOptions{MaximumCoalesceGap=1000};
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>Enumerable.Range(0,4).All(world.IsResident)));
            Assert.AreEqual(4,world.Source.Log.Count,"each content separately");
        }

        [Test]
        public void GapsWithinTheLimitAreBridgedAndTheGapBytesAreIgnored(){
            var world=new TestWorld(4,100,gap:200);
            world.Options=new StreamingOptions{MaximumCoalesceGap=1000};
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>Enumerable.Range(0,4).All(world.IsResident)));
            Assert.AreEqual(1,world.Source.Log.Count);
            for(int i=0;i<4;i++){CollectionAssert.AreEqual(world.Contents[i],world.ResidentBytes(i));}
        }

        [Test]
        public void CoalescedSizeIsCapped(){
            var world=new TestWorld(10,100);
            world.Options=new StreamingOptions{MaximumCoalescedBytes=350};
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>Enumerable.Range(0,10).All(world.IsResident)));
            Assert.IsTrue(world.Source.Log.All(location=>location.Length<=350),string.Join(",",world.Source.Log));
            Assert.GreaterOrEqual(world.Source.Log.Count,3);
        }

        [Test]
        public void ConcurrencyAndBytesInFlightAreBounded(){
            var world=new TestWorld(40,100,gap:100000,latency:0.05);
            world.Options=new StreamingOptions{MaximumInFlightRequests=3};
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>Enumerable.Range(0,40).All(world.IsResident),5000));
            Assert.LessOrEqual(world.Source.MaximumInFlightSeen,3);
            Assert.GreaterOrEqual(world.Source.MaximumInFlightSeen,2);
        }

        [Test]
        public void InFlightBytesLimitStillLetsAnOversizedRequestThrough(){
            var world=new TestWorld(3,5000,gap:100000,latency:0.01);
            world.Options=new StreamingOptions{MaximumInFlightBytes=1000};
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>Enumerable.Range(0,3).All(world.IsResident),2000));
            Assert.AreEqual(1,world.Source.MaximumInFlightSeen,"one at a time, but never starved");
        }

        [Test]
        public void HigherPriorityIsRequestedFirstWhenOnlyOneFitsAtATime(){
            var world=new TestWorld(6,100,gap:100000,latency:0.01);
            world.Options=new StreamingOptions{MaximumInFlightRequests=1};
            world.Build();
            IInterestWriter writer=world.Host.CreateInterest();
            writer.Begin();
            for(int i=0;i<6;i++){writer.Want(world.Keys[i],i);}
            writer.End();
            Assert.IsTrue(world.RunUntil(()=>Enumerable.Range(0,6).All(world.IsResident),2000));
            var order=world.Source.Log.Select(l=>world.Catalog.Lookup(FindKey(world,l),out CatalogEntry e)==CatalogLookup.Found?FindKey(world,l).X:0u).ToArray();
            CollectionAssert.AreEqual(new uint[]{5,4,3,2,1,0},order);
        }

        private static StreamKey FindKey(TestWorld world,ByteLocation location){
            foreach(StreamKey key in world.Keys){
                world.Catalog.Lookup(key,out CatalogEntry entry);
                if(entry.Location.Equals(location)){return key;}
            }
            throw new InvalidOperationException("unknown location "+location);
        }

        [Test]
        public void PrioritiesFromSeveralWritersMergeAsTheMaximum(){
            var world=new TestWorld(2,100,gap:100000,latency:0.01);
            world.Options=new StreamingOptions{MaximumInFlightRequests=1};
            world.Build();
            IInterestWriter a=world.Host.CreateInterest(),b=world.Host.CreateInterest();
            a.Begin();a.Want(world.Keys[0],1);a.Want(world.Keys[1],5);a.End();
            b.Begin();b.Want(world.Keys[0],9);b.End();
            world.Tick();
            Assert.AreEqual(world.Catalog.Lookup(world.Keys[0],out CatalogEntry first)==CatalogLookup.Found?first.Location:default,world.Source.Log[0]);
            a.Dispose();b.Dispose();
        }

        [Test]
        public void RequestsNoLongerWantedAreCanceledAfterTheGraceAndNotAdopted(){
            var world=new TestWorld(1,100,latency:1.0);
            world.Options=new StreamingOptions{CancelGraceTicks=3};
            world.Build();
            IInterestWriter writer=world.Host.CreateInterest();
            Wanting.Set(writer,world.Keys);
            world.Tick();
            Assert.AreEqual(1,world.Source.InFlight);
            Wanting.Set(writer,Array.Empty<StreamKey>());
            world.Tick();world.Tick();
            Assert.AreEqual(1,world.Source.InFlight,"still within the grace period");
            for(int i=0;i<4;i++){world.Tick();}
            Assert.AreEqual(0,world.Source.InFlight);
            Assert.AreEqual(1,world.Host.GetStats().RequestsCanceled);
            Assert.AreEqual(1,world.Source.CanceledCount);
            Assert.AreEqual(PayloadState.Unknown,world.Host.GetState(world.Keys[0]));
            Assert.IsFalse(world.Store.Contains(ContentId.Compute(world.Contents[0])));
        }

        [Test]
        public void WantingAgainWithinTheGraceKeepsTheRequest(){
            var world=new TestWorld(1,100,latency:0.05);
            world.Options=new StreamingOptions{CancelGraceTicks=10};
            world.Build();
            IInterestWriter writer=world.Host.CreateInterest();
            Wanting.Set(writer,world.Keys);
            world.Tick();
            Wanting.Set(writer,Array.Empty<StreamKey>());
            for(int i=0;i<3;i++){world.Tick();}
            Wanting.Set(writer,world.Keys);
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)));
            Assert.AreEqual(1,world.Source.Log.Count);
            Assert.AreEqual(0,world.Host.GetStats().RequestsCanceled);
        }

        [Test]
        public void ContentArrivingForAnUnwantedKeyStillWarmsTheStore(){
            var world=new TestWorld(1,100,latency:0.01);
            world.Options=new StreamingOptions{CancelGraceTicks=100};
            world.Build();
            IInterestWriter writer=world.Host.CreateInterest();
            Wanting.Set(writer,world.Keys);
            world.Tick();
            Wanting.Set(writer,Array.Empty<StreamKey>());
            for(int i=0;i<30;i++){world.Tick();}
            Assert.AreEqual(0,world.Source.InFlight);
            Assert.IsTrue(world.Store.Contains(ContentId.Compute(world.Contents[0])));
            Assert.AreEqual(0,world.Decoder.DecodedCount,"nobody wants it: not decoded");
            Wanting.Set(writer,world.Keys);
            world.Tick();
            Assert.IsTrue(world.IsResident(0));
            Assert.AreEqual(1,world.Source.Log.Count,"served from the store");
        }
    }

    public sealed class HostFailureTests{
        [Test]
        public void FailedFetchesRetryWithBackoffAndRecover(){
            var world=new TestWorld(1,100);
            world.Options=new StreamingOptions{MaximumRetries=3,RetryInitialSeconds=1.0,RetryMaximumSeconds=8.0};
            world.Build();
            world.Source.FailNext(2);
            var failures=new List<string>();
            world.Host.KeyFailed+=(key,error)=>failures.Add(error);
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            world.Tick(100);
            Assert.AreEqual(PayloadState.Failed,world.Host.GetState(world.Keys[0]));
            for(int i=0;i<5;i++){world.Tick(100);}
            Assert.AreEqual(1,world.Source.Log.Count,"waiting for the backoff");
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0),400,100));
            Assert.AreEqual(3,world.Source.Log.Count);
            Assert.AreEqual(2,failures.Count);
            Assert.AreEqual(PayloadState.Resident,world.Host.GetState(world.Keys[0]));
        }

        [Test]
        public void RetriesStopAfterTheLimitUntilInvalidated(){
            var world=new TestWorld(1,100);
            world.Options=new StreamingOptions{MaximumRetries=2,RetryInitialSeconds=0.1,RetryMaximumSeconds=0.1};
            world.Build();
            world.Source.FailNext(100);
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            for(int i=0;i<200;i++){world.Tick(100);}
            Assert.AreEqual(3,world.Source.Log.Count,"first try plus two retries");
            Assert.AreEqual(PayloadState.Failed,world.Host.GetState(world.Keys[0]));
            world.Source.FailNext(0);
            for(int i=0;i<20;i++){world.Tick(100);}
            Assert.AreEqual(3,world.Source.Log.Count,"gave up");
            world.Host.Invalidate(world.Keys[0]);
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)));
        }

        [Test]
        public void CorruptedContentIsNeverHandedToTheDecoder(){
            var world=new TestWorld(2,100);
            world.Options=new StreamingOptions{MaximumRetries=1,RetryInitialSeconds=0.01,RetryMaximumSeconds=0.01};
            world.Container[150]^=0xFF;
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            for(int i=0;i<100;i++){world.Tick(10);}
            Assert.IsTrue(world.IsResident(0));
            Assert.AreEqual(PayloadState.Failed,world.Host.GetState(world.Keys[1]));
            Assert.AreEqual("content id mismatch",world.Host.GetError(world.Keys[1]));
            Assert.AreEqual(1,world.Decoder.DecodedCount,"only the intact content was decoded");
            Assert.GreaterOrEqual(world.Host.GetStats().IntegrityFailures,1);
            Assert.IsFalse(world.Store.Contains(ContentId.Compute(world.Contents[1])));
        }

        [Test]
        public void VerificationCanBeSwitchedOff(){
            var world=new TestWorld(1,100);
            world.Options=new StreamingOptions{VerifyIntegrity=false};
            world.Container[3]^=1;
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)));
        }

        [Test]
        public void ShortReadsAreFailures(){
            var world=new TestWorld(1,100);world.Build();
            var host=new StreamingHost(new StreamingHostConfig{
                Catalog=world.Catalog,Source=new TruncatingSource(world.Memory),Clock=world.Clock,
                Options=new StreamingOptions{MaximumRetries=0},Decoders={world.Decoder}});
            Wanting.Set(host.CreateInterest(),world.Keys);
            for(int i=0;i<5;i++){host.Tick(FrameBudget.Unlimited);world.Clock.AdvanceMilliseconds(1);}
            Assert.AreEqual(PayloadState.Failed,host.GetState(world.Keys[0]));
            StringAssert.Contains("short read",host.GetError(world.Keys[0]));
        }

        private sealed class TruncatingSource:IByteSource{
            private readonly IByteSource inner;
            public TruncatingSource(IByteSource inner){this.inner=inner;}
            public ByteSourceInfo Info=>this.inner.Info;
            public IByteRequest Begin(in ByteLocation location,BufferPool pool){
                return this.inner.Begin(new ByteLocation(location.Container,location.Offset,Math.Max(0,location.Length-1)),pool);
            }
        }

        [Test]
        public void ThrowingSourceBecomesAFailureNotACrash(){
            var world=new TestWorld(1,10);world.Build();
            var host=new StreamingHost(new StreamingHostConfig{
                Catalog=world.Catalog,Source=new ThrowingSource(),Clock=world.Clock,
                Options=new StreamingOptions{MaximumRetries=0},Decoders={world.Decoder}});
            Wanting.Set(host.CreateInterest(),world.Keys);
            host.Tick(FrameBudget.Unlimited);
            Assert.AreEqual(PayloadState.Failed,host.GetState(world.Keys[0]));
            StringAssert.Contains("boom",host.GetError(world.Keys[0]));
        }

        private sealed class ThrowingSource:IByteSource{
            public ByteSourceInfo Info=>new ByteSourceInfo("throwing",true);
            public IByteRequest Begin(in ByteLocation location,BufferPool pool){throw new InvalidOperationException("boom");}
        }
    }

    public sealed class HostMemoryTests{
        [Test]
        public void UnwantedPayloadsAreEvictedOldestFirstAndComeBackFromTheStore(){
            var world=new TestWorld(6,100);
            world.Options=new StreamingOptions{DecodedMemoryBudget=350};
            world.Build();
            IInterestWriter writer=world.Host.CreateInterest();
            for(int i=0;i<6;i++){
                Wanting.Set(writer,new[]{world.Keys[i]});
                Assert.IsTrue(world.RunUntil(()=>world.IsResident(i)),"key "+i);
            }
            StreamingStats stats=world.Host.GetStats();
            Assert.LessOrEqual(stats.DecodedBytes,350);
            Assert.Greater(stats.Evictions,0);
            Assert.IsTrue(world.IsResident(5));
            Assert.IsFalse(world.IsResident(0),"oldest evicted");
            int requests=world.Source.Log.Count;
            Wanting.Set(writer,new[]{world.Keys[0]});
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)));
            Assert.AreEqual(requests,world.Source.Log.Count,"re-decoded from the store, not refetched");
            Assert.AreEqual(world.Decoder.DecodedCount-world.Decoder.DisposedCount,world.Host.GetStats().Resident);
        }

        [Test]
        public void WantedAndLeasedPayloadsAreNeverEvicted(){
            var world=new TestWorld(6,100);
            world.Options=new StreamingOptions{DecodedMemoryBudget=250};
            world.Build();
            IInterestWriter writer=world.Host.CreateInterest();
            Wanting.Set(writer,new[]{world.Keys[0]});
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)));
            Assert.IsTrue(world.Host.TryAcquire(world.Keys[0],out PayloadLease lease));
            var payload=(TestPayload)lease.Payload;
            Wanting.Set(writer,world.Keys.Skip(1).Take(5));
            for(int i=0;i<300;i++){world.Tick();}
            Assert.IsFalse(payload.Disposed,"the lease protects the payload");
            Assert.AreEqual(PayloadState.Resident,world.Host.GetState(world.Keys[0]));
            Assert.LessOrEqual(world.Host.GetStats().DecodedBytes,250+0,"budget honored by deferring decodes");
            int resident=Enumerable.Range(1,5).Count(world.IsResident);
            Assert.LessOrEqual(resident,1,"only one more fits next to the leased payload");
            lease.Dispose();
            lease.Dispose();
            Assert.IsNull(lease.Payload);
        }

        [Test]
        public void InvalidatingALeasedPayloadKeepsItAliveUntilReturned(){
            var world=new TestWorld(1,100);world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)));
            Assert.IsTrue(world.Host.TryAcquire(world.Keys[0],out PayloadLease lease));
            var payload=(TestPayload)lease.Payload;
            world.Host.Invalidate(world.Keys[0]);
            Assert.IsFalse(payload.Disposed);
            Assert.AreEqual(PayloadState.Unknown,world.Host.GetState(world.Keys[0]));
            lease.Dispose();
            Assert.IsTrue(payload.Disposed);
            Assert.AreEqual(0,world.Host.GetStats().DecodedBytes);
        }

        [Test]
        public void StaleResultsAfterInvalidateAreNotAdopted(){
            var world=new TestWorld(1,100,latency:0.5);world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            world.Tick();
            Assert.AreEqual(1,world.Source.InFlight);
            // データが更新された: 同じキーが別の中身を指す。
            byte[] updated=Enumerable.Repeat((byte)0xAB,100).ToArray();
            int container=world.Memory.Add(updated);
            world.Catalog.Add(world.Keys[0],new CatalogEntry(ContentId.Compute(updated),new ByteLocation(container,0,100),TestDecoder.KindCode));
            world.Host.Invalidate(world.Keys[0]);
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0),2000));
            CollectionAssert.AreEqual(updated,world.ResidentBytes(0));
        }

        [Test]
        public void StoreThatRejectsEverythingDoesNotCauseRefetchLoops(){
            var world=new TestWorld(3,100);
            world.Store=new MemoryStore(0);
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>Enumerable.Range(0,3).All(world.IsResident)));
            for(int i=0;i<50;i++){world.Tick();}
            Assert.AreEqual(1,world.Source.Log.Count);
        }

        [Test]
        public void DecodesPerTickFollowTheFrameBudgetButAlwaysProgress(){
            var world=new TestWorld(10,50);world.Build();
            world.Decoder.OnDecode=()=>world.Clock.AdvanceMilliseconds(2);
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            var perTick=new List<int>();
            int previous=0;
            for(int i=0;i<20;i++){
                world.Host.Tick(new FrameBudget(3.0));
                world.Clock.AdvanceMilliseconds(1);
                perTick.Add(world.Decoder.DecodedCount-previous);previous=world.Decoder.DecodedCount;
            }
            Assert.IsTrue(perTick.All(count=>count<=2),string.Join(",",perTick));
            Assert.AreEqual(10,world.Decoder.DecodedCount);
            Assert.IsTrue(Enumerable.Range(0,10).All(world.IsResident));
            // 予算 0 でも 1 件は進む。
            var tiny=new TestWorld(3,50);tiny.Build();
            Wanting.Set(tiny.Host.CreateInterest(),tiny.Keys);
            for(int i=0;i<10;i++){tiny.Host.Tick(new FrameBudget(0.0,1));tiny.Clock.AdvanceMilliseconds(1);}
            Assert.IsTrue(Enumerable.Range(0,3).All(tiny.IsResident));
        }
    }

    public sealed class HostExtensionTests{
        [Test]
        public void PreloadReportsProgressAndKeepsWanting(){
            var world=new TestWorld(20,100);world.Build();
            using(PreloadHandle preload=world.Host.Preload(world.Keys,-1f)){
                Assert.AreEqual(0f,preload.Progress);
                Assert.IsTrue(world.RunUntil(()=>preload.IsComplete));
                Assert.IsFalse(preload.HasFailures);
                Assert.IsTrue(Enumerable.Range(0,20).All(world.IsResident));
            }
            Assert.IsTrue(world.Host.Preload(Array.Empty<StreamKey>()).IsComplete);
        }

        [Test]
        public void PreloadCountsAbsentKeysAsDoneAndFailuresAsFailures(){
            var world=new TestWorld(2,100);
            world.Options=new StreamingOptions{MaximumRetries=0};
            world.Build();
            StreamKey missing=new StreamKey(1,0,6,50,50);
            world.Source.FailNext(1);
            using(PreloadHandle preload=world.Host.Preload(new[]{world.Keys[0],world.Keys[1],missing})){
                for(int i=0;i<20;i++){world.Tick(10);}
                Assert.IsTrue(preload.HasFailures);
                Assert.Less(preload.Progress,1f);
            }
        }

        [Test]
        public void DeliveredContentIsVerifiedAndUsedWithoutAnyRequest(){
            var world=new TestWorld(1,100);
            world.Build();
            var pool=new ArrayBufferPool();
            PooledBuffer good=pool.Rent(100);world.Contents[0].CopyTo(good.Memory);
            PooledBuffer bad=pool.Rent(100);world.Contents[0].CopyTo(bad.Memory);bad.Memory.Span[0]^=1;
            ContentId id=ContentId.Compute(world.Contents[0]);
            Assert.IsFalse(world.Host.DeliverContent(id,bad));
            Assert.IsTrue(world.Host.DeliverContent(id,good));
            good.Release();bad.Release();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.IsTrue(world.RunUntil(()=>world.IsResident(0)));
            Assert.AreEqual(0,world.Source.Log.Count);
            Assert.AreEqual(1,world.Host.GetStats().Delivered);
            Assert.AreEqual(1,world.Host.GetStats().IntegrityFailures);
        }

        [Test]
        public void InterestObserversAreToldWhenTheWantedSetChanges(){
            var world=new TestWorld(3,100);
            var observing=new ObservingSource(world.Source);
            var host=new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog,Source=observing,Clock=world.Clock,Decoders={world.Decoder}});
            IInterestWriter writer=host.CreateInterest();
            Wanting.Set(writer,world.Keys.Take(2));
            host.Tick(FrameBudget.Unlimited);
            host.Tick(FrameBudget.Unlimited);
            Assert.AreEqual(1,observing.Calls.Count,"unchanged interest is not re-sent");
            CollectionAssert.AreEquivalent(world.Keys.Take(2),observing.Calls[0]);
            Wanting.Set(writer,world.Keys);
            host.Tick(FrameBudget.Unlimited);
            Assert.AreEqual(2,observing.Calls.Count);
            Wanting.Set(writer,world.Keys.Skip(1));
            host.Tick(FrameBudget.Unlimited);
            Assert.AreEqual(3,observing.Calls.Count);
        }

        private sealed class ObservingSource:IByteSource,IInterestObserver{
            private readonly IByteSource inner;
            public readonly List<StreamKey[]> Calls=new List<StreamKey[]>();
            public ObservingSource(IByteSource inner){this.inner=inner;}
            public ByteSourceInfo Info=>this.inner.Info;
            public IByteRequest Begin(in ByteLocation location,BufferPool pool)=>this.inner.Begin(in location,pool);
            public void InterestChanged(IReadOnlyCollection<StreamKey> wanted){this.Calls.Add(wanted.ToArray());}
        }

        [Test]
        public void SourcesWithoutRangeSupportGetOneRequestPerContent(){
            var world=new TestWorld(4,100);world.Build();
            var host=new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog,Source=new NoRangeSource(world.Memory),Clock=world.Clock,Decoders={world.Decoder}});
            Wanting.Set(host.CreateInterest(),world.Keys);
            for(int i=0;i<10;i++){host.Tick(FrameBudget.Unlimited);}
            Assert.IsTrue(world.Keys.All(key=>host.GetState(key)==PayloadState.Resident));
            Assert.AreEqual(0,host.GetStats().Coalesced);
            Assert.AreEqual(4,host.GetStats().RequestsStarted);
        }

        private sealed class NoRangeSource:IByteSource{
            private readonly IByteSource inner;
            public NoRangeSource(IByteSource inner){this.inner=inner;}
            public ByteSourceInfo Info=>new ByteSourceInfo("norange",false);
            public IByteRequest Begin(in ByteLocation location,BufferPool pool)=>this.inner.Begin(in location,pool);
        }

        [Test]
        public void RecordsOfKeysNoLongerWantedArePruned(){
            var world=new TestWorld(1,10);
            world.Options=new StreamingOptions{RecordRetentionTicks=64};
            world.Build();
            StreamKey missing=new StreamKey(1,0,6,50,50);
            IInterestWriter writer=world.Host.CreateInterest();
            Wanting.Set(writer,new[]{missing});
            world.Tick();
            Assert.AreEqual(PayloadState.Absent,world.Host.GetState(missing));
            Wanting.Set(writer,Array.Empty<StreamKey>());
            for(int i=0;i<200;i++){world.Tick();}
            Assert.AreEqual(PayloadState.Unknown,world.Host.GetState(missing),"the record was dropped");
        }

        [Test]
        public void AKeyDroppedWhileItsCatalogAnswerWasPendingDoesNotStayPendingForever(){
            // 目録が答える前に関心から外れたキーは、取得も展開も始まっていない。Pending のまま残さず、保持期間の後に記録ごと消す(統計の pending を汚さない)。
            var world=new TestWorld(1,10);
            world.Options=new StreamingOptions{RecordRetentionTicks=64};
            world.Catalog.PendingPumps=1000000;
            world.Build();
            IInterestWriter writer=world.Host.CreateInterest();
            Wanting.Set(writer,new[]{world.Keys[0]});
            world.Tick();
            Assert.AreEqual(PayloadState.Pending,world.Host.GetState(world.Keys[0]),"waiting for the catalog");
            Wanting.Set(writer,Array.Empty<StreamKey>());
            for(int i=0;i<200;i++){world.Tick();}
            Assert.AreEqual(PayloadState.Unknown,world.Host.GetState(world.Keys[0]),"the record was dropped");
            Assert.AreEqual(0,world.Host.GetStats().Pending);
        }

        [Test]
        public void KeyInfoTellsWantedInFlightDecodingAndAttempts(){
            var world=new TestWorld(2,10,latency:0.05);
            world.Build();
            IInterestWriter writer=world.Host.CreateInterest();
            Assert.IsFalse(world.Host.TryGetInfo(world.Keys[0],out _),"no record before it is wanted");
            Wanting.Set(writer,new[]{world.Keys[0]});
            world.Tick();
            Assert.IsTrue(world.Host.TryGetInfo(world.Keys[0],out KeyInfo started));
            Assert.AreEqual(PayloadState.Pending,started.State);
            Assert.IsTrue(started.Wanted);
            Assert.IsTrue(started.InFlight,"the transfer is in flight (latency)");
            for(int i=0;i<200&&world.Host.GetState(world.Keys[0])!=PayloadState.Resident;i++){world.Tick();}
            Assert.IsTrue(world.Host.TryGetInfo(world.Keys[0],out KeyInfo done));
            Assert.AreEqual(PayloadState.Resident,done.State);
            Assert.IsFalse(done.InFlight);
            Wanting.Set(writer,Array.Empty<StreamKey>());
            world.Tick();world.Tick();world.Tick();
            Assert.IsTrue(world.Host.TryGetInfo(world.Keys[0],out KeyInfo dropped));
            Assert.IsFalse(dropped.Wanted,"no longer wanted, but still resident (cached)");
        }

        [Test]
        public void ConcurrencyCanBeChangedWhileRunning(){
            // 隙間をあけて並べ、範囲の結合が起きないようにする(1 キー 1 要求)。
            var world=new TestWorld(40,10,gap:100,latency:1.0);
            world.Options=new StreamingOptions{MaximumInFlightRequests=8,MaximumCoalesceGap=0};
            world.Build();
            IInterestWriter writer=world.Host.CreateInterest();
            Wanting.Set(writer,world.Keys.ToArray());
            world.Host.SetConcurrency(2);
            world.Tick();
            Assert.AreEqual(2,world.Host.GetStats().InFlightRequests);
            world.Host.SetConcurrency(6);
            world.Tick();
            Assert.AreEqual(6,world.Host.GetStats().InFlightRequests,"raising it starts more");
            Assert.Throws<ArgumentOutOfRangeException>(()=>world.Host.SetConcurrency(0));
        }

        [Test]
        public void ConfigurationIsValidated(){
            var world=new TestWorld(1,10);
            Assert.Throws<ArgumentException>(()=>new StreamingHost(new StreamingHostConfig{Source=world.Memory}));
            Assert.Throws<ArgumentException>(()=>new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog}));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog,Source=world.Memory,Options=new StreamingOptions{MaximumInFlightRequests=0}}));
            var config=new StreamingHostConfig{Catalog=world.Catalog,Source=world.Memory};
            config.Decoders.Add(new TestDecoder());config.Decoders.Add(new TestDecoder());
            Assert.Throws<ArgumentException>(()=>new StreamingHost(config));
        }
    }

    public sealed class HostInvariantTests{
        /// <summary>I1: 回線の条件(遅延・帯域・失敗・並行数)が違っても、最終的に常駐する中身は同じ。</summary>
        [Test]
        public void FinalContentsDoNotDependOnNetworkConditions(){
            string Run(double latency,double bandwidth,double failure,int concurrency,int seed){
                var world=new TestWorld(30,257,gap:13,latency:latency,bytesPerSecond:bandwidth,seed:seed);
                world.Source.FailureRate=failure;
                world.Options=new StreamingOptions{MaximumInFlightRequests=concurrency,MaximumRetries=50,RetryInitialSeconds=0.001,RetryMaximumSeconds=0.01,MaximumCoalesceGap=seed%2==0?100:0};
                world.Build();
                Wanting.Set(world.Host.CreateInterest(),world.Keys);
                Assert.IsTrue(world.RunUntil(()=>Enumerable.Range(0,30).All(world.IsResident),20000,1.0),"latency "+latency+" failure "+failure);
                var hashes=Enumerable.Range(0,30).Select(i=>ContentId.Compute(world.ResidentBytes(i)).ToString());
                return string.Join("|",hashes);
            }
            string baseline=Run(0,0,0,8,1);
            Assert.AreEqual(baseline,Run(0.05,100000,0,1,2));
            Assert.AreEqual(baseline,Run(0.01,0,0.3,4,3));
            Assert.AreEqual(baseline,Run(0.2,20000,0.5,16,4));
        }

        /// <summary>I2: 状態は決められた集合に収まり、Absent と Unavailable は混ざらない。</summary>
        [Test]
        public void EveryWantedKeyEndsInAnExplicitState(){
            var world=new TestWorld(5,50);world.Build();
            var keys=new List<StreamKey>(world.Keys);
            StreamKey absent=new StreamKey(1,0,6,60,60);
            world.Catalog.MarkAbsent(absent);keys.Add(absent);
            Wanting.Set(world.Host.CreateInterest(),keys);
            for(int i=0;i<20;i++){world.Tick();}
            foreach(StreamKey key in world.Keys){Assert.AreEqual(PayloadState.Resident,world.Host.GetState(key));}
            Assert.AreEqual(PayloadState.Absent,world.Host.GetState(absent));
            Assert.IsFalse(world.Host.TryAcquire(absent,out _),"absent never yields a payload");
        }

        /// <summary>I3: 長い乱雑なシナリオでも予算が守られる。</summary>
        [Test]
        public void BudgetsHoldUnderARandomWalk(){
            var world=new TestWorld(200,300,gap:50,latency:0.02,bytesPerSecond:200000,seed:3);
            world.Source.FailureRate=0.1;
            world.Options=new StreamingOptions{DecodedMemoryBudget=300*20,MaximumInFlightRequests=4,MaximumInFlightBytes=3000,MaximumRetries=100,RetryInitialSeconds=0.001,RetryMaximumSeconds=0.01,MaximumCoalesceGap=0};
            world.Build();
            var random=new Random(11);
            IInterestWriter writer=world.Host.CreateInterest();
            int center=100;
            for(int step=0;step<600;step++){
                center=Math.Clamp(center+random.Next(-6,7),0,199);
                writer.Begin();
                for(int d=-5;d<=5;d++){
                    int index=Math.Clamp(center+d,0,199);
                    writer.Want(world.Keys[index],10-Math.Abs(d));
                }
                writer.End();
                world.Tick(2.0);
                StreamingStats stats=world.Host.GetStats();
                Assert.LessOrEqual(stats.DecodedBytes,300*20,"decoded budget at step "+step);
                Assert.LessOrEqual(world.Source.InFlight,4,"concurrency at step "+step);
                Assert.LessOrEqual(stats.InFlightBytes,Math.Max(3000,300),"in-flight bytes at step "+step);
            }
            Assert.Greater(world.Host.GetStats().Evictions,0);
        }

        /// <summary>I5: 中核は thread も Unity も要求しない(同じ host を別 thread 無しで完走できる。ここでは Tick だけで進む)。</summary>
        [Test]
        public void TheCoreProgressesOnlyThroughTick(){
            var world=new TestWorld(3,50);world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            Assert.AreEqual(0,world.Source.Log.Count,"declaring interest alone does nothing");
            world.Host.Tick(FrameBudget.Unlimited);
            Assert.AreEqual(1,world.Source.Log.Count);
        }
    }
}

namespace Omni.Streaming.Tests{
    public sealed class HostStoreVerificationTests{
        /// <summary>ディスクのように、書いた後に壊れうる保存先。</summary>
        private sealed class DecayingStore:IContentStore{
            private readonly MemoryStore inner=new MemoryStore(1L<<30);
            public int CorruptNextReads;
            public int Removed;
            public bool RequiresVerification=>true;
            public long UsedBytes=>this.inner.UsedBytes;
            public bool Contains(in ContentId id)=>this.inner.Contains(in id);
            public void Put(in ContentId id,PooledBuffer buffer)=>this.inner.Put(in id,buffer);
            public bool Remove(in ContentId id){this.Removed++;return this.inner.Remove(in id);}
            public bool TryGet(in ContentId id,out PooledBuffer buffer){
                if(!this.inner.TryGet(in id,out buffer)){return false;}
                if(this.CorruptNextReads>0){
                    this.CorruptNextReads--;
                    // 取り出した view を壊す(ストア内の実体も共有なので、次の読みも壊れたまま = 取り直しでしか直らない)。
                    buffer.Memory.Span[0]^=0xFF;
                }
                return true;
            }
        }

        [Test]
        public void CorruptedStoreContentIsNeverHandedOverAndIsRefetched(){
            var world=new TestWorld(1,100);
            var store=new DecayingStore();
            var config=new StreamingHostConfig{Catalog=world.Catalog,Source=world.Source,Store=store,Clock=world.Clock};
            config.Decoders.Add(world.Decoder);
            var host=new StreamingHost(config);
            // 先に正しい中身を入れてから、1回だけ壊れて読めるようにする。
            var pool=new ArrayBufferPool();
            PooledBuffer good=pool.Rent(100);world.Contents[0].CopyTo(good.Memory);
            store.Put(ContentId.Compute(world.Contents[0]),good);good.Release();
            store.CorruptNextReads=1;
            Wanting.Set(host.CreateInterest(),world.Keys);
            for(int i=0;i<20;i++){host.Tick(FrameBudget.Unlimited);world.Clock.AdvanceMilliseconds(1);}
            Assert.AreEqual(PayloadState.Resident,host.GetState(world.Keys[0]));
            Assert.AreEqual(1,world.Decoder.DecodedCount,"the corrupted read was never decoded");
            Assert.AreEqual(1,store.Removed);
            Assert.AreEqual(1,world.Source.Log.Count,"refetched from the network");
            Assert.AreEqual(1,host.GetStats().IntegrityFailures);
            host.TryAcquire(world.Keys[0],out PayloadLease lease);
            using(lease){CollectionAssert.AreEqual(world.Contents[0],((TestPayload)lease.Payload).Bytes);}
        }

        [Test]
        public void TieredStoreRequiresVerificationIfAnyTierDoes(){
            Assert.IsFalse(new TieredStore(new MemoryStore(10),new MemoryStore(10)).RequiresVerification);
            Assert.IsTrue(new TieredStore(new MemoryStore(10),new DecayingStore()).RequiresVerification);
        }
    }
}

namespace Omni.Streaming.Tests{
    public sealed class HostDisposeTests{
        [Test]
        public void DisposeCancelsRequestsReleasesPayloadsAndIsIdempotent(){
            var world=new TestWorld(4,100,gap:100000,latency:10.0);
            world.Options=new StreamingOptions{MaximumInFlightRequests=2};
            world.Build();
            Wanting.Set(world.Host.CreateInterest(),world.Keys);
            world.Tick();
            Assert.AreEqual(2,world.Source.InFlight);
            world.Host.Dispose();
            Assert.AreEqual(0,world.Source.InFlight);
            world.Host.Dispose();
            world.Host.Tick(FrameBudget.Unlimited);
            Assert.AreEqual(2,world.Source.Log.Count,"nothing new after dispose");

            var resident=new TestWorld(2,50);resident.Build();
            Wanting.Set(resident.Host.CreateInterest(),resident.Keys);
            Assert.IsTrue(resident.RunUntil(()=>resident.IsResident(0)&&resident.IsResident(1)));
            Assert.IsTrue(resident.Host.TryAcquire(resident.Keys[0],out PayloadLease lease));
            var leased=(TestPayload)lease.Payload;
            resident.Host.Dispose();
            Assert.AreEqual(1,resident.Decoder.DisposedCount,"the unleased payload was released");
            Assert.IsFalse(leased.Disposed);
            lease.Dispose();
            Assert.IsTrue(leased.Disposed);
            Assert.AreEqual(2,resident.Decoder.DisposedCount);
        }
    }
}

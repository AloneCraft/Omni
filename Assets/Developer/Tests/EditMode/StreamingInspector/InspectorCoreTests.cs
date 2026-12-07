using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;

namespace Omni.StreamingInspector.Tests{
    public sealed class SyntheticWorldTests{
        private static StreamKey Key(int level,uint x,uint y,uint layer=SyntheticWorld.NormalLayer)=>new StreamKey(layer,SyntheticWorld.Face,level,x,y);

        [Test]
        public void ContentIsDeterministicAndBelongsToItsKey(){
            StreamKey key=Key(5,13,7);
            byte[] a=SyntheticWorld.MakeContent(key,1),b=SyntheticWorld.MakeContent(key,1);
            CollectionAssert.AreEqual(a,b);
            Assert.That(a.Length,Is.InRange(SyntheticWorld.MinimumContentBytes,SyntheticWorld.MaximumContentBytes));
            Assert.IsTrue(SyntheticWorld.TryVerify(a,key,out int version,out string error),error);
            Assert.AreEqual(1,version);
            Assert.AreNotEqual(ContentId.Compute(a),ContentId.Compute(SyntheticWorld.MakeContent(Key(5,13,8),1)),"another key has another content");
            Assert.AreNotEqual(ContentId.Compute(a),ContentId.Compute(SyntheticWorld.MakeContent(key,2)),"another version has another content id");
        }

        [Test]
        public void VerifyRejectsWrongKeyTruncationAndAnyFlippedByte(){
            StreamKey key=Key(4,3,9);
            byte[] content=SyntheticWorld.MakeContent(key,1);
            Assert.IsFalse(SyntheticWorld.TryVerify(content,Key(4,3,8),out _,out string wrongKey));
            StringAssert.Contains("another key",wrongKey);
            Assert.IsFalse(SyntheticWorld.TryVerify(content,Key(4,3,9,layer:2),out _,out _),"the layer is part of the key");
            Assert.IsFalse(SyntheticWorld.TryVerify(new ReadOnlySpan<byte>(content,0,content.Length-1),key,out _,out _));
            for(int i=0;i<content.Length;i+=11){
                byte[] damaged=(byte[])content.Clone();
                damaged[i]^=0x01;
                Assert.IsFalse(SyntheticWorld.TryVerify(damaged,key,out _,out _),"flipping byte "+i+" must be detected");
            }
        }

        [Test]
        public void PackHoldsEveryTileExceptTheHolesAndTheCatalogAnswersAccordingly(){
            var world=new SyntheticWorld(4).AddHole(new HoleRect(2,1,1,2,2));
            byte[] bytes=world.BuildPack();
            var pack=new PackFile(bytes);
            Assert.AreEqual(SyntheticWorld.NormalLayer,pack.Header.Layer);
            long holes=0,total=0;
            for(int level=0;level<=4;level++){
                for(uint y=0;y<(1u<<level);y++){
                    for(uint x=0;x<(1u<<level);x++){
                        total++;
                        bool found=pack.TryFind(level,x,y,out PackEntry entry);
                        if(world.IsHole(level,x,y)){
                            holes++;
                            Assert.IsFalse(found,"a hole is not in the pack: "+level+"/"+x+"/"+y);
                        }else{
                            Assert.IsTrue(found,"missing "+level+"/"+x+"/"+y);
                            Assert.IsTrue(SyntheticWorld.TryVerify(pack.Content(in entry),Key(level,x,y),out _,out string error),error);
                        }
                    }
                }
            }
            Assert.AreEqual(SyntheticWorld.TileCount(4),total);
            // 階層 2 の 2×2 マスの穴(子孫を含む): 階層 2 の 4 マス + 階層 3 の 16 + 階層 4 の 64。
            Assert.AreEqual(4+16+64,holes);
        }

        [Test]
        public void DefaultHolesAreCoveredByTheirDescendants(){
            var world=new SyntheticWorld(7).AddDefaultHoles();
            Assert.IsTrue(world.IsHole(2,2,1));
            Assert.IsTrue(world.IsHole(3,4,2),"a child of a hole");
            Assert.IsTrue(world.IsHole(7,2*32+5,32+9),"a deep descendant");
            Assert.IsFalse(world.IsHole(1,1,0),"an ancestor of a hole is not a hole");
            Assert.IsFalse(world.IsHole(2,1,1));
        }

        [Test]
        public void TileCountMatchesTheQuadtreeSize(){
            Assert.AreEqual(1,SyntheticWorld.TileCount(0));
            Assert.AreEqual(1+4+16+64+256+1024+4096+16384,SyntheticWorld.TileCount(7));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SyntheticWorld(13));
        }
    }

    public sealed class SyntheticDecoderTests{
        [Test]
        public void DecoderChecksTheKeyCountsLifetimesAndRejectsDamage(){
            var decoder=new SyntheticDecoder();
            var key=new StreamKey(1,0,3,2,5);
            byte[] content=SyntheticWorld.MakeContent(key,3);
            var payload=(SyntheticPayload)decoder.Decode(content,key);
            Assert.AreEqual(3,payload.Version);
            Assert.AreEqual(content.Length,payload.ByteSize);
            Assert.AreEqual(1,decoder.LiveCount);
            payload.Dispose();
            Assert.AreEqual(0,decoder.LiveCount);
            Assert.Throws<InvalidOperationException>(()=>payload.Dispose(),"a payload is disposed once");
            Assert.Throws<FormatException>(()=>decoder.Decode(content,new StreamKey(1,0,3,2,6)));
            byte[] damaged=(byte[])content.Clone();damaged[40]^=1;
            Assert.Throws<FormatException>(()=>decoder.Decode(damaged,key));
            Assert.AreEqual(2,decoder.RejectedCount);
            StringAssert.Contains("checksum",decoder.LastRejection);
        }
    }

    public sealed class FaultyByteSourceTests{
        private static (FaultyByteSource faulty,int container,byte[] data) Rig(){
            var memory=new MemoryByteSource();
            byte[] data=new byte[256];
            for(int i=0;i<data.Length;i++){data[i]=(byte)i;}
            int container=memory.Add(data);
            return (new FaultyByteSource(memory),container,data);
        }

        [Test]
        public void CorruptNextDamagesTheFirstByteOfTheNextRequestsOnly(){
            var (faulty,container,data)=Rig();
            var pool=new ArrayBufferPool();
            faulty.CorruptNext(2);
            for(int n=0;n<3;n++){
                IByteRequest request=faulty.Begin(new ByteLocation(container,10,20),pool);
                Assert.IsTrue(request.IsDone&&request.IsSuccess);
                PooledBuffer buffer=request.TakeResult();
                bool damaged=buffer.Memory.Span[0]!=data[10];
                Assert.AreEqual(n<2,damaged,"request "+n);
                for(int i=1;i<20;i++){Assert.AreEqual(data[10+i],buffer.Memory.Span[i],"only the first byte is changed");}
                buffer.Release();
            }
            Assert.AreEqual(2,faulty.Injected);
            Assert.AreEqual(0,faulty.PendingCorruptions);
        }

        [Test]
        public void ADeadContainerFailsEveryRequestUntilRevived(){
            var (faulty,container,_)=Rig();
            var pool=new ArrayBufferPool();
            faulty.KillContainer(container);
            IByteRequest dead=faulty.Begin(new ByteLocation(container,0,16),pool);
            Assert.IsTrue(dead.IsDone);Assert.IsFalse(dead.IsSuccess);
            StringAssert.Contains("unreachable",dead.Error);
            Assert.AreEqual(1,faulty.FailedByDeadContainer);
            faulty.ReviveContainer(container);
            IByteRequest alive=faulty.Begin(new ByteLocation(container,0,16),pool);
            Assert.IsTrue(alive.IsSuccess);
            alive.TakeResult().Release();
        }

        [Test]
        public void ASwappableCatalogDelegatesToTheCurrentOne(){
            var first=new InMemoryCatalog();
            var second=new InMemoryCatalog{UnknownKeys=CatalogLookup.Unavailable};
            var swappable=new SwappableCatalog(first);
            var key=new StreamKey(1,0,1,0,0);
            Assert.AreEqual(CatalogLookup.Absent,swappable.Lookup(key,out _));
            swappable.Set(second);
            Assert.AreEqual(CatalogLookup.Unavailable,swappable.Lookup(key,out _));
            swappable.Pump();
            Assert.AreEqual(1,second.PumpCount);
            Assert.Throws<ArgumentNullException>(()=>swappable.Set(null));
        }
    }

    public sealed class InterestMathTests{
        private const uint Layer=1;

        private static List<KeyValuePair<StreamKey,float>> Compute(InspectorCamera camera,int maximumLevel=7,int ring=1,int maximumTiles=0){
            var list=new List<KeyValuePair<StreamKey,float>>();
            InterestMath.Compute(Layer,0,maximumLevel,camera,ring,maximumTiles,list);
            return list;
        }

        [Test]
        public void ViewLevelFollowsZoomAndIsClamped(){
            Assert.AreEqual(2,InterestMath.ViewLevel(0,7));
            Assert.AreEqual(5,InterestMath.ViewLevel(3,7));
            Assert.AreEqual(7,InterestMath.ViewLevel(20,7));
            Assert.AreEqual(0,InterestMath.ViewLevel(-5,7));
            Assert.AreEqual(1,InterestMath.ViewLevel(0,1),"clamped to the maximum level");
        }

        [Test]
        public void TheWholeWorldViewAsksForTheViewLevelEverywhere(){
            var list=Compute(new InspectorCamera(0.5,0.5,0),ring:0);
            Assert.AreEqual(16+4+1,list.Count,"level 2 (4x4) + levels 1 and 0 as coarse tiles");
            Assert.AreEqual(16,list.Count(p=>p.Key.Level==2));
            Assert.IsTrue(list.All(p=>p.Key.Layer==Layer&&p.Key.Face==0));
            Assert.AreEqual(list.Count,list.Select(p=>p.Key).Distinct().Count(),"no duplicate keys");
        }

        [Test]
        public void CoarserTilesRankAboveTheViewAndTheViewAboveTheRing(){
            var camera=new InspectorCamera(0.3,0.6,4);
            var list=Compute(camera,ring:1);
            float coarseMin=list.Where(p=>p.Key.Level<4+2).Where(p=>p.Key.Level<InterestMath.ViewLevel(4,7)).Min(p=>p.Value);
            int level=InterestMath.ViewLevel(4,7);
            InterestMath.TileRange(camera,level,0,out uint vx0,out uint vy0,out uint vx1,out uint vy1);
            float viewMin=list.Where(p=>p.Key.Level==level&&p.Key.X>=vx0&&p.Key.X<=vx1&&p.Key.Y>=vy0&&p.Key.Y<=vy1).Min(p=>p.Value);
            float ringMax=list.Where(p=>p.Key.Level==level&&!(p.Key.X>=vx0&&p.Key.X<=vx1&&p.Key.Y>=vy0&&p.Key.Y<=vy1)).Max(p=>p.Value);
            Assert.Greater(coarseMin,viewMin,"coarse tiles first, so the parent can be drawn while children load");
            Assert.Greater(viewMin,ringMax,"the ring is prefetch only");
        }

        [Test]
        public void TheTileNearestTheCenterHasTheHighestViewPriority(){
            var camera=new InspectorCamera(65.5/128.0,65.5/128.0,5);
            var list=Compute(camera,ring:0);
            int level=InterestMath.ViewLevel(5,7);
            var best=list.Where(p=>p.Key.Level==level).OrderByDescending(p=>p.Value).First();
            double count=Math.Pow(2,level);
            Assert.AreEqual((uint)Math.Floor(camera.CenterX*count),best.Key.X);
            Assert.AreEqual((uint)Math.Floor(camera.CenterY*count),best.Key.Y);
        }

        [Test]
        public void TilesStayInsideTheLevelAtTheWorldEdges(){
            foreach(var camera in new[]{new InspectorCamera(0,0,6),new InspectorCamera(1,1,6),new InspectorCamera(0.5,0.0,2),new InspectorCamera(0.0,1.0,0)}){
                var c=camera;c.Clamp(7);
                foreach(var pair in Compute(c,ring:3)){
                    Assert.Less(pair.Key.X,1u<<pair.Key.Level);
                    Assert.Less(pair.Key.Y,1u<<pair.Key.Level);
                }
            }
        }

        [Test]
        public void MaximumTilesKeepsTheHighestPriorityOnes(){
            var camera=new InspectorCamera(0.5,0.5,0);
            var all=Compute(camera,ring:0);
            var limited=Compute(camera,ring:0,maximumTiles:6);
            Assert.AreEqual(6,limited.Count);
            float cut=limited.Min(p=>p.Value);
            Assert.IsTrue(all.Where(p=>!limited.Contains(p)).All(p=>p.Value<=cut));
        }

        [Test]
        public void ClampKeepsTheViewInsideTheWorld(){
            var camera=new InspectorCamera(-3,9,50);
            camera.Clamp(7);
            Assert.AreEqual(7.0,camera.Zoom);
            double half=camera.HalfSize;
            Assert.GreaterOrEqual(camera.CenterX-half,0.0);Assert.LessOrEqual(camera.CenterX+half,1.0);
            Assert.GreaterOrEqual(camera.CenterY-half,0.0);Assert.LessOrEqual(camera.CenterY+half,1.0);
            var whole=new InspectorCamera(0.1,0.9,-1);whole.Clamp(7);
            Assert.AreEqual(0.0,whole.Zoom);Assert.AreEqual(0.5,whole.CenterX);Assert.AreEqual(0.5,whole.CenterY);
        }

        [Test]
        public void TheTourIsDeterministicAndStaysInTheWorld(){
            for(double t=0;t<200;t+=0.7){
                InspectorCamera a=InterestMath.TourCamera(t,7),b=InterestMath.TourCamera(t,7);
                Assert.AreEqual(a.CenterX,b.CenterX);Assert.AreEqual(a.Zoom,b.Zoom);
                Assert.That(a.Zoom,Is.InRange(0.0,7.0));
                Assert.That(a.CenterX-a.HalfSize,Is.GreaterThanOrEqualTo(-1e-9));Assert.That(a.CenterX+a.HalfSize,Is.LessThanOrEqualTo(1+1e-9));
            }
            Assert.Greater(InterestMath.TourCamera(20,7).Zoom,InterestMath.TourCamera(0,7).Zoom+2,"the tour zooms in and out");
        }
    }

    public sealed class StateColorsAndSeriesTests{
        [Test]
        public void EveryStateHasItsOwnColorAndPendingDistinguishesItsStages(){
            var colors=new[]{
                StateColors.For(new KeyInfo(PayloadState.Unknown,false,false,false,false,0,null)),
                StateColors.For(new KeyInfo(PayloadState.Absent,true,false,false,false,0,null)),
                StateColors.For(new KeyInfo(PayloadState.Pending,true,false,false,false,0,null)),
                StateColors.For(new KeyInfo(PayloadState.Pending,true,true,false,true,0,null)),
                StateColors.For(new KeyInfo(PayloadState.Pending,true,false,true,true,0,null)),
                StateColors.For(new KeyInfo(PayloadState.Resident,true,false,false,true,0,null)),
                StateColors.For(new KeyInfo(PayloadState.Resident,false,false,false,true,0,null)),
                StateColors.For(new KeyInfo(PayloadState.Failed,true,false,false,true,4,"x")),
                StateColors.For(new KeyInfo(PayloadState.Unavailable,true,false,false,false,0,null)),
            };
            Assert.AreEqual(colors.Length,colors.Distinct().Count(),"each state and stage has its own color");
            Assert.AreEqual(StateColors.PendingInFlight,StateColors.For(new KeyInfo(PayloadState.Pending,true,true,true,true,0,null)),"in flight wins");
        }

        [Test]
        public void TimeSeriesKeepsTheNewestValuesInOrder(){
            var series=new TimeSeries(4);
            Assert.AreEqual(0,series.Count);Assert.AreEqual(0f,series.Maximum);
            for(int i=1;i<=3;i++){series.Add(i);}
            CollectionAssert.AreEqual(new[]{1f,2f,3f},Enumerable.Range(0,series.Count).Select(series.Get));
            for(int i=4;i<=9;i++){series.Add(i);}
            Assert.AreEqual(4,series.Count);
            CollectionAssert.AreEqual(new[]{6f,7f,8f,9f},Enumerable.Range(0,series.Count).Select(series.Get));
            Assert.AreEqual(9f,series.Maximum);
            Assert.Throws<ArgumentOutOfRangeException>(()=>series.Get(4));
            series.Clear();
            Assert.AreEqual(0,series.Count);
        }
    }

    public sealed class InvariantCheckTests{
        private static InvariantInput Healthy(){
            var input=new InvariantInput{
                MaximumInFlightRequests=8,MaximumInFlightBytes=1000,DecodedMemoryBudget=10000,VerifyIntegrity=true,
            };
            input.Stats.InFlightRequests=3;input.Stats.InFlightBytes=500;input.Stats.DecodedBytes=4000;input.Stats.Resident=10;
            input.LivePayloads=10;
            return input;
        }

        private static List<string> Evaluate(InvariantInput input){
            var list=new List<string>();
            InvariantCheck.Evaluate(in input,list);
            return list;
        }

        [Test]
        public void AHealthyStateHasNoViolations(){
            Assert.IsEmpty(Evaluate(Healthy()));
        }

        [Test]
        public void EachBrokenInvariantIsReportedUnderItsName(){
            InvariantInput input=Healthy();input.Stats.InFlightRequests=9;
            StringAssert.StartsWith(InvariantCheck.I3,Evaluate(input).Single());
            input=Healthy();input.Stats.InFlightBytes=5000;
            StringAssert.StartsWith(InvariantCheck.I3,Evaluate(input).Single());
            input=Healthy();input.Stats.InFlightRequests=1;input.Stats.InFlightBytes=5000;
            Assert.IsEmpty(Evaluate(input),"a single request may exceed the byte limit when nothing else is in flight");
            input=Healthy();input.Stats.DecodedBytes=10001;
            StringAssert.StartsWith(InvariantCheck.I3,Evaluate(input).Single());
            input=Healthy();input.Stats.IntegrityFailures=2;input.InjectedCorruptions=1;
            StringAssert.StartsWith(InvariantCheck.I4,Evaluate(input).Single());
            input=Healthy();input.DecoderRejected=1;
            StringAssert.StartsWith(InvariantCheck.I4,Evaluate(input).Single());
            input.VerifyIntegrity=false;
            Assert.IsEmpty(Evaluate(input),"with verification off, damaged content reaching the decoder is expected");
            input=Healthy();input.PayloadMismatches=1;
            StringAssert.StartsWith(InvariantCheck.I1,Evaluate(input).Single());
            input=Healthy();input.WrongAbsent=3;
            StringAssert.StartsWith(InvariantCheck.I2,Evaluate(input).Single());
            input=Healthy();input.LeasedPayloadsDisposed=1;
            StringAssert.StartsWith(InvariantCheck.Leak,Evaluate(input).Single());
        }

        [Test]
        public void PayloadsKeptAliveByLeasesAreNotALeakButUnexplainedOnesAre(){
            InvariantInput input=Healthy();input.LivePayloads=14;input.LeasesHeld=4;
            Assert.IsEmpty(Evaluate(input));
            input.LeasesHeld=3;
            StringAssert.StartsWith(InvariantCheck.Leak,Evaluate(input).Single());
            input=Healthy();input.LivePayloads=9;
            StringAssert.StartsWith(InvariantCheck.Leak,Evaluate(input).Single(),"fewer live payloads than resident keys");
        }

        [Test]
        public void LoweringALimitDoesNotReportAViolationUntilItIsMet(){
            InvariantInput input=Healthy();input.Stats.InFlightRequests=9;input.LimitsRecentlyLowered=true;
            Assert.IsEmpty(Evaluate(input));
            input.LimitsRecentlyLowered=false;
            Assert.AreEqual(1,Evaluate(input).Count);
        }
    }
}

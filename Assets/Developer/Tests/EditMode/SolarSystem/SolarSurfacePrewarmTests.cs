using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using VirtualGeometry.Streaming;

namespace Omni.SolarSystem.Tests{
    public sealed class SolarSurfacePrewarmTests{
        private string directory;private SolarSurfacePrewarm prewarm;private SolarPreparedSurface prepared;
        [SetUp]public void Setup(){this.directory=Path.Combine(UnityEngine.Application.dataPath,"../TestResults/SolarSystem/prewarm-tests",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(this.directory);}
        [TearDown]public void Cleanup(){this.prewarm?.Cancel();this.prepared?.Dispose();}
        private static void Until(Func<bool> condition){var watch=Stopwatch.StartNew();bool done;while(!(done=condition())&&watch.Elapsed.TotalSeconds<5)Thread.Sleep(1);Assert.That(done,Is.True,"finite worker deadline");}
        private SolarSurfaceLoadConfiguration Config(SolarBody body=SolarBody.Mercury,bool local=false){
            return new SolarSurfaceLoadConfiguration(new SolarSurfaceDefinition{Body=body,LocalTerrain=local,ReferenceRadiusMeters=128,HeightPackFormat="h{0}.otp",AlbedoPackFormat="a{0}.otp",PackMaximumLevel=0,AlbedoMaximumLevel=0,AlbedoTileSize=4},this.directory,Path.Combine(this.directory,"cache"),StreamingOptions.Default,new FrameBudget(3));
        }
        private void Packs(SolarSurfaceLoadConfiguration c){
            for(byte face=0;face<6;face++)foreach(bool height in new[]{true,false}){
                var options=new PackWriterOptions{Layer=height?c.Definition.HeightLayer:c.Definition.AlbedoLayer,Face=face,MaxLevel=0,DefaultKind=height?CellHeightGridCodec.Kind:ImageTileCodec.Kind};
                options.Metadata["radius"]="128";options.Metadata["cellQuads"]="64";
                var writer=new PackWriter(options);writer.AddTile(0,0,0,height?CellHeightGridCodec.Encode(new double[67*67],null,67,.5f):ImageTileCodec.Encode(4,4,ImageTileFormat.Rgba32,new byte[64]));
                using(var stream=File.Create(Path.Combine(this.directory,height?c.Definition.HeightPackName(face):c.Definition.AlbedoPackName(face))))writer.Finish(stream);
            }
        }
        [Test]public void BlankCacheRootUsesTheDefaultStoreNotTheCurrentFolder(){
            // 計測の要求で保存先を省くと JsonUtility は空文字を返す。以前はそれを今いるフォルダー(プロジェクト直下)と扱い、"SolarSystem-<天体>" を作っていた。
            var definition=new SolarSurfaceDefinition{Body=SolarBody.Moon,EditorLocation=this.directory};
            var standard=SolarSurfaceStreaming.CaptureLocal(definition);
            Assert.That(standard,Is.Not.Null);
            Assert.That(Path.IsPathRooted(standard.CacheDirectory),Is.True,standard.CacheDirectory);
            foreach(string blank in new[]{"","  "}){
                var config=SolarSurfaceStreaming.CaptureLocal(definition,blank);
                Assert.That(config.CacheDirectory,Is.EqualTo(standard.CacheDirectory),"blank '"+blank+"'");
                Assert.That(config.Identity,Is.EqualTo(standard.Identity),"prewarm and the normal start must agree on the store");
            }
            string explicitRoot=Path.Combine(this.directory,"cache");
            Assert.That(SolarSurfaceStreaming.CaptureLocal(definition,explicitRoot).CacheDirectory,Is.EqualTo(Path.Combine(explicitRoot,"SolarSystem-Moon")));
        }
        [Test]public void SnapshotDoesNotShareMutableDefinition(){
            var d=new SolarSurfaceDefinition{Body=SolarBody.Mercury,LandingSites=new[]{1.0,2.0}};
            var c=new SolarSurfaceLoadConfiguration(d,"x","y",StreamingOptions.Default,new FrameBudget(3));d.LandingSites[0]=9;d.ReferenceRadiusMeters=10;
            Assert.That(c.Definition.LandingSites[0],Is.EqualTo(1));Assert.That(c.Definition.ReferenceRadiusMeters,Is.Zero);
        }
        [Test]public void ArrivalKeysIncludeRootsAndBothSidesOfFaceBoundary(){
            var d=new SolarSurfaceDefinition{PackMaximumLevel=6,AlbedoMaximumLevel=5};
            var keys=SolarSurfacePrewarm.BuildKeys(d,new Double3(1,0,1));
            Assert.That(keys.Where(k=>k.Level==0).Count(),Is.EqualTo(12));Assert.That(keys.Count(),Is.EqualTo(keys.Distinct().Count()));
            Assert.That(keys.Where(k=>k.Level>0).Select(k=>k.Face).Distinct().Count(),Is.GreaterThan(1));Assert.That(keys.Length,Is.LessThanOrEqualTo(256));
        }
        [Test]public void LocalPackLoadsBeforeArrivalAndHandoffDoesNotRefetch(){
            var c=Config();Packs(c);this.prewarm=new SolarSurfacePrewarm();this.prewarm.Request(c);
            Until(()=>{this.prewarm.Poll();return this.prewarm.State==SolarPrewarmState.Ready;});
            SolarPrewarmTake take=SolarPrewarmTake.Pending;
            Until(()=>{take=this.prewarm.TryTake(c,out this.prepared);return take==SolarPrewarmTake.Transferred;});
            var host=this.prepared.Streaming.Host;var before=host.GetStats();Assert.That(before.DecodedBytes,Is.GreaterThan(0));
            Assert.That(host.Options.DecodedMemoryBudget,Is.EqualTo(c.ActiveOptions.DecodedMemoryBudget));Assert.That(host.Options.MaximumInFlightBytes,Is.EqualTo(c.ActiveOptions.MaximumInFlightBytes));
            Assert.That(this.prepared.Streaming.Options.DecodedMemoryBudget,Is.EqualTo(c.ActiveOptions.DecodedMemoryBudget));Assert.That(this.prepared.Streaming.Options.MaximumInFlightRequests,Is.EqualTo(c.ActiveOptions.MaximumInFlightRequests));
            for(int i=0;i<8;i++)host.Tick(FrameBudget.Unlimited);
            Assert.That(host.GetStats().RequestsStarted,Is.EqualTo(before.RequestsStarted));
            var root=new StreamKey(1,0,0,0,0);Assert.That(host.TryAcquire(root,out var lease),Is.True);lease.Dispose();
        }
        [Test]public void HandoffDuringConstructionIsPendingAndNeverRunsFactoryOnCaller(){
            var c=Config();Packs(c);using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim()){
                int caller=Thread.CurrentThread.ManagedThreadId,worker=caller;
                this.prewarm=new SolarSurfacePrewarm(config=>{worker=Thread.CurrentThread.ManagedThreadId;entered.Set();if(!release.Wait(4000))throw new TimeoutException();return SolarSurfaceStreaming.CreateLocal(config);});
                this.prewarm.Request(c);Until(()=>entered.IsSet);
                try{Assert.That(worker,Is.Not.EqualTo(caller));Assert.That(this.prewarm.TryTake(c,out var p),Is.EqualTo(SolarPrewarmTake.Pending));Assert.That(p,Is.Null);}
                finally{release.Set();}
                Until(()=>this.prewarm.TryTake(c,out this.prepared)==SolarPrewarmTake.Transferred);
            }
        }
        [Test]public void LatestSelectionWinsAfterOldWorkerReleasesOwnership(){
            var a=Config();Packs(a);var b=Config(SolarBody.Venus,true);var c=Config(SolarBody.Earth,true);
            using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim()){
                this.prewarm=new SolarSurfacePrewarm(config=>{entered.Set();if(!release.Wait(4000))throw new TimeoutException();return SolarSurfaceStreaming.CreateLocal(config);});
                this.prewarm.Request(a);Until(()=>entered.IsSet);this.prewarm.Request(c,new byte[2880*1440*4]);this.prewarm.Request(b);release.Set();
                Until(()=>{this.prewarm.Poll();return this.prewarm.State==SolarPrewarmState.Ready;});
                Assert.That(this.prewarm.TryTake(a,out _),Is.EqualTo(SolarPrewarmTake.Unavailable));
                Until(()=>this.prewarm.TryTake(b,out this.prepared)==SolarPrewarmTake.Transferred);Assert.That(this.prepared.Heights,Is.Not.Null);
            }
        }
        [Test]public void CancelledReadyRequestCannotBeTransferred(){
            var c=Config(SolarBody.Venus,true);this.prewarm=new SolarSurfacePrewarm();this.prewarm.Request(c);
            Until(()=>{this.prewarm.Poll();return this.prewarm.State==SolarPrewarmState.Ready;});this.prewarm.Cancel();
            Until(()=>{this.prewarm.Poll();return this.prewarm.State==SolarPrewarmState.Cancelled;});
            Assert.That(this.prewarm.TryTake(c,out _),Is.EqualTo(SolarPrewarmTake.Unavailable));
        }
        [Test]public void FailureIsReturnedWithoutBlockingOrPublishingAHost(){
            var c=Config();this.prewarm=new SolarSurfacePrewarm(_=>throw new IOException("fixture failure"));this.prewarm.Request(c);
            SolarPrewarmTake result=SolarPrewarmTake.Pending;
            Until(()=>{result=this.prewarm.TryTake(c,out this.prepared);return result!=SolarPrewarmTake.Pending;});
            Assert.That(result,Is.EqualTo(SolarPrewarmTake.Failed));Assert.That(this.prepared,Is.Null);Assert.That(this.prewarm.Failure,Does.Contain("fixture failure"));
        }
        [Test]public void MemoryBudgetChangeKeepsBorrowedPayloadAlive(){
            var pool=new ArrayBufferPool();var store=new MemoryStore(1024);var buffer=pool.Rent(100);var id=ContentId.Compute(buffer.ReadOnlyMemory.Span);store.Put(id,buffer);
            Assert.That(store.TryGet(id,out var lease),Is.True);store.SetBudget(0);Assert.That(store.UsedBytes,Is.Zero);Assert.That(lease.Length,Is.EqualTo(100));lease.Release();buffer.Release();
        }
        [Test]public void EarthHeightConversionCanBeHandedOffWithoutAStreamingHost(){
            var c=Config(SolarBody.Earth,true);var bytes=new byte[2880*1440*4];var values=new float[2880*1440];
            for(int i=0;i<values.Length;i++)values[i]=-10;Buffer.BlockCopy(values,0,bytes,0,bytes.Length);
            this.prewarm=new SolarSurfacePrewarm();this.prewarm.Request(c,bytes);
            Until(()=>{this.prewarm.Poll();return this.prewarm.State==SolarPrewarmState.Ready;});
            Until(()=>this.prewarm.TryTake(c,out this.prepared)==SolarPrewarmTake.Transferred);
            Assert.That(this.prepared.Streaming,Is.Null);Assert.That(this.prepared.Heights.SampleHeightMeters(1,0,0,1),Is.Zero);
            this.prepared.Dispose();Assert.That(this.prepared.Heights,Is.Null);
        }
        [Test]public void DefinitionChangeDoesNotAdoptAnOldReadyResult(){
            var c=Config(SolarBody.Venus,true);this.prewarm=new SolarSurfacePrewarm();this.prewarm.Request(c);
            Until(()=>{this.prewarm.Poll();return this.prewarm.State==SolarPrewarmState.Ready;});
            var changed=new SolarSurfaceLoadConfiguration(new SolarSurfaceDefinition{Body=SolarBody.Venus,LocalTerrain=true,ReferenceRadiusMeters=999},c.Location,c.CacheDirectory,c.ActiveOptions,c.ActiveBudget);
            Assert.That(this.prewarm.TryTake(changed,out _),Is.EqualTo(SolarPrewarmTake.Unavailable));
        }
    }
}

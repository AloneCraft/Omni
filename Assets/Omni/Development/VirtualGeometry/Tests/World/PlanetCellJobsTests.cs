using System;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;
namespace VirtualGeometry.Omni.Tests{
    /// <summary>実Jobの数値同等性とNative所有権。Burstで実行されたことも結果で識別する。</summary>
    public sealed class PlanetCellJobsTests{
        private static void AwaitFrameCondition(Func<bool> condition){var timer=System.Diagnostics.Stopwatch.StartNew();bool ready=condition();while(!ready&&timer.Elapsed.TotalSeconds<5){Thread.Sleep(1);ready=condition();}Assert.That(ready,Is.True,"Logical frame worker did not complete within five seconds");}
        [TestCase(0)][TestCase(12)][TestCase(26)][TestCase(PlanetCellFrame.MaximumLevel)]public void WorkerSphereFramesPreserveEveryLogicalAndFloatField(int level){
            var queue=new PlanetSphereFramePreparer();L.Scalar.TryFromFloat(2439400,out var radius);
            try{for(int face=0;face<6;face++){
                var key=PlanetCellKey.Root(face);for(int i=0;i<level;i++)key=key.Child((i*5+face)&3);
                Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out var expected),Is.True);
                queue.Request(in key,1,radius);PlanetCellFrame actual=default;Exception error=null;
                AwaitFrameCondition(()=>queue.TryTake(in key,1,out actual,out error));Assert.That(error,Is.Null);Assert.That(actual,Is.EqualTo(expected));
            }}finally{queue.Reset();AwaitFrameCondition(()=>!queue.IsRunning);}
        }
        [Test]public void PreparedSphereAdoptsTheCurrentHeightOnTheCallingThread(){
            int main=Thread.CurrentThread.ManagedThreadId;
            bool Shift(in PlanetCellFrame f,out float value){Assert.That(Thread.CurrentThread.ManagedThreadId,Is.EqualTo(main));value=1234.5f;return true;}
            var expectedSelector=new PlanetCellSelector(2439400,4000,64,26,2,Shift);var actualSelector=new PlanetCellSelector(2439400,4000,64,26,2,Shift);
            var key=Frame(5,26).Key;var expected=expectedSelector.Frame(in key);var radius=actualSelector.LogicalRadius;
            Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out var sphere),Is.True);
            Assert.That(actualSelector.AdoptSphereFrame(in sphere),Is.EqualTo(expected));Assert.That(actualSelector.Frame(in key),Is.EqualTo(expected));
        }
        [TestCase(false)][TestCase(true)]public void FrameQueueIsBoundedAndRejectsCancelledGenerations(bool replaceInterest){
            using var release=new ManualResetEventSlim();using var started=new ManualResetEventSlim();int active=0,peak=0;
            var queue=new PlanetSphereFramePreparer((key,radius)=>{int count=Interlocked.Increment(ref active);peak=Math.Max(peak,count);started.Set();try{if(!release.Wait(5000))throw new TimeoutException();if(!PlanetCellFrame.TryCreate(in key,in radius,out var f))throw new InvalidOperationException();return f;}finally{Interlocked.Decrement(ref active);}});
            L.Scalar.TryFromFloat(2439400,out var oldRadius);L.Scalar.TryFromFloat(6378137,out var newRadius);var old=PlanetCellKey.Root(0);var next=PlanetCellKey.Root(2);
            try{
                queue.Request(in old,1,oldRadius);Assert.That(started.Wait(2000),Is.True);
                for(int i=0;i<192;i++){var key=PlanetCellKey.Root(0);for(int bit=0;bit<8;bit++)key=key.Child((i>>bit)&1);queue.Request(in key,1,oldRadius);}
                Assert.That(queue.PendingCount,Is.EqualTo(PlanetSphereFramePreparer.Capacity));
                if(replaceInterest)queue.Retain(new[]{new System.Collections.Generic.KeyValuePair<PlanetCellKey,float>(next,1)},1,2,newRadius);else queue.Reset();
                Assert.That(queue.PendingCount,Is.Zero);queue.Request(in next,2,newRadius);release.Set();PlanetCellFrame result=default;Exception error=null;
                AwaitFrameCondition(()=>queue.TryTake(in next,2,out result,out error));Assert.That(error,Is.Null);Assert.That(queue.TryTake(in old,1,out _,out _),Is.False);
                Assert.That(PlanetCellFrame.TryCreate(in next,in newRadius,out var expected),Is.True);Assert.That(result,Is.EqualTo(expected));Assert.That(peak,Is.EqualTo(1));
            }finally{release.Set();queue.Reset();AwaitFrameCondition(()=>!queue.IsRunning);}
        }
        [Test]public void FrameWorkerFailureRemainsObservableAndDoesNotLeak(){
            var queue=new PlanetSphereFramePreparer((key,radius)=>throw new InvalidOperationException("frame probe"));var key=PlanetCellKey.Root(0);queue.Request(in key,1,L.Scalar.One);Exception error=null;
            try{AwaitFrameCondition(()=>queue.TryTake(in key,1,out _,out error));Assert.That(error,Is.TypeOf<InvalidOperationException>());Assert.That(error.Message,Is.EqualTo("frame probe"));Assert.That(queue.PendingCount,Is.Zero);}finally{queue.Reset();AwaitFrameCondition(()=>!queue.IsRunning);}
        }
        private sealed class CountingBasis:IThreadSafePlanetHeightProvider{
            public int Calls;public double MaximumAbsoluteHeightMeters=>4000;
            public double SampleHeightMeters(double x,double y,double z,double spacing){this.Calls++;return Math.Sin(x*15+y*3-z*7)*1000;}
        }
        private sealed class CancellingBasis:IThreadSafePlanetHeightProvider{
            public readonly CancellationTokenSource Cancellation=new CancellationTokenSource();public int Calls;public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double x,double y,double z,double spacing){if(++this.Calls==65)this.Cancellation.Cancel();return 0;}
        }
        private sealed class BlockingHeight:IThreadSafePlanetHeightProvider,IDisposable{
            private readonly int main=Thread.CurrentThread.ManagedThreadId;private int blocked;public bool Block;
            public readonly ManualResetEventSlim Began=new ManualResetEventSlim(),Release=new ManualResetEventSlim();public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double x,double y,double z,double spacing){if(this.Block&&Thread.CurrentThread.ManagedThreadId!=this.main&&Interlocked.CompareExchange(ref this.blocked,1,0)==0){this.Began.Set();this.Release.Wait();}return 0;}
            public void Dispose(){this.Began.Dispose();this.Release.Dispose();}
        }
        [Test]public void ViewChangeCancelsObsoleteWorkerAndPublishesOnlyTheNewView(){
            var go=new GameObject("visible demand cancellation");var provider=new BlockingHeight();PlanetHeightTerrainSource source=null;
            try{
                source=Terrain(go);go.SetActive(false);source.CpuBuildBackend=PlanetCpuBuildBackend.Legacy;source.CellHeights=null;source.GridQuads=8;source.Configure(provider,2439400,26,4);source.VisibleGenerationFirst=true;go.SetActive(true);
                var timer=System.Diagnostics.Stopwatch.StartNew();while((source.PendingGeneration>0||source.CellsInFlight>0)&&timer.Elapsed.TotalSeconds<10){PumpTerrain(source);Thread.Sleep(1);}
                Assert.That(source.PendingGeneration,Is.Zero);var old=PlanetCellKey.Root(0).Child(0).Child(0);var next=PlanetCellKey.Root(4).Child(3).Child(3);var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var demand=(System.Collections.Generic.HashSet<PlanetCellKey>)typeof(PlanetLayerSource).GetField("visibleGenerationDemand",flags).GetValue(source);
                typeof(PlanetLayerSource).GetField("visibleGenerationFrame",flags).SetValue(source,Time.frameCount);demand.Add(old);provider.Block=true;source.Request(in old,1);PumpTerrain(source);
                timer.Restart();while(!provider.Began.IsSet&&timer.Elapsed.TotalSeconds<10)Thread.Sleep(1);Assert.That(provider.Began.IsSet,Is.True);
                demand.Clear();demand.Add(next);source.Request(in next,1);PumpTerrain(source);provider.Release.Set();timer.Restart();
                while((!source.IsReady(in next)||source.CellsInFlight>0)&&timer.Elapsed.TotalSeconds<10){PumpTerrain(source);Thread.Sleep(1);}
                Assert.That(source.IsReady(in next),Is.True);Assert.That(source.IsReady(in old),Is.False);Assert.That(source.CancelledWorkerCells,Is.GreaterThan(0));Assert.That(source.FailedCells,Is.Zero);
            }finally{provider.Release.Set();var timer=System.Diagnostics.Stopwatch.StartNew();while(source!=null&&source.CellsInFlight>0&&timer.Elapsed.TotalSeconds<2)Thread.Sleep(1);UnityEngine.Object.DestroyImmediate(go);provider.Dispose();}
        }
        [TestCase(false)][TestCase(true)]public void SamplingCancellationStopsWithinTheNextRow(bool prepared){
            var basis=new CancellingBasis();IPlanetHeightProvider source=new PlanetAmplifiedHeightProvider(basis,2439400,4000,30,.85,.1,57);var frame=Frame(0,12);var builder=new PlanetCellMeshBuilder(64){UsePreparedSampling=prepared};var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            try{Assert.Throws<OperationCanceledException>(()=>builder.Build(in frame,2439400,source,15,2,Vector4.zero,vertices,0,out _,out _,out _,basis.Cancellation.Token));Assert.That(basis.Calls,Is.LessThanOrEqualTo(256));}finally{basis.Cancellation.Dispose();}
        }
        [Test]public void VisibleWorkerQueueCompletesThirtyTwoCellsWithoutAnotherRenderTick(){
            var go=new GameObject("continuous terrain queue");try{
                var source=Terrain(go);go.SetActive(false);source.CpuBuildBackend=PlanetCpuBuildBackend.Legacy;source.CellHeights=null;source.GridQuads=8;source.VisibleGenerationFirst=true;go.SetActive(true);
                PumpTerrain(source);var timer=System.Diagnostics.Stopwatch.StartNew();while(source.CellsInFlight>0&&timer.Elapsed.TotalSeconds<10)Thread.Sleep(1);PumpTerrain(source);
                var keys=new System.Collections.Generic.List<PlanetCellKey>();for(int face=0;face<2;face++)for(int a=0;a<4;a++)for(int b=0;b<4;b++){var key=PlanetCellKey.Root(face).Child(a).Child(b);keys.Add(key);source.Request(in key,1);}
                PumpTerrain(source);timer.Restart();while(source.CellsInFlight>0&&timer.Elapsed.TotalSeconds<10)Thread.Sleep(1);
                var results=typeof(PlanetHeightTerrainSource).GetField("results",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(source);int count=(int)results.GetType().GetProperty("Count").GetValue(results);
                Assert.That(count,Is.EqualTo(32),"next cells must execute without waiting for the next frame");Assert.That(source.CellsInFlight,Is.Zero);PumpTerrain(source);foreach(var key in keys)Assert.That(source.IsReady(in key),Is.True);Assert.That(source.FailedCells,Is.Zero);
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test]public void HeldNativeJobsDoNotConsumeManagedInputWorkerSlots(){
            var go=new GameObject("independent terrain stages");PlanetHeightTerrainSource source=null;
            try{
                source=Terrain(go);source.CellHeights=null;source.GridQuads=8;source.VisibleGenerationFirst=true;
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                typeof(PlanetLayerSource).GetMethod("FlushRequests",flags).Invoke(source,null);
                var slots=(System.Collections.Generic.Dictionary<PlanetCellKey,int>)typeof(PlanetLayerSource).GetField("slotByKey",flags).GetValue(source);
                var requests=(System.Collections.IDictionary)typeof(PlanetHeightTerrainSource).GetField("nativeRequests",flags).GetValue(source);
                var type=typeof(PlanetHeightTerrainSource).GetNestedType("NativeRequest",System.Reflection.BindingFlags.NonPublic);
                // 完了していても未回収のNative leaseを保持した状態。主threadのpumpを進めずCPU入力の継続を確認する。
                for(int i=0;i<6;i++){
                    var frame=Frame(i,0);var lease=new PlanetCellNativeBuild(in frame,8,2439400,new double[11*11],Array.Empty<double>(),1,Vector4.zero);
                    var request=Activator.CreateInstance(type,true);type.GetField("Lease").SetValue(request,lease);requests.Add((long)(1000+i),request);
                }
                var pending=new System.Collections.Generic.List<int>();foreach(var pair in slots)pending.Add(pair.Value);
                typeof(PlanetHeightTerrainSource).GetMethod("PrepareOnWorkers",flags).Invoke(source,new object[]{pending});
                var results=typeof(PlanetHeightTerrainSource).GetField("results",flags).GetValue(source);var count=results.GetType().GetProperty("Count");
                var timer=System.Diagnostics.Stopwatch.StartNew();while((int)count.GetValue(results)<6&&timer.Elapsed.TotalSeconds<2)Thread.Sleep(1);
                Assert.That((int)count.GetValue(results),Is.EqualTo(6),"Native ownership must not stall the separate managed input queue until another frame");
            }finally{if(source!=null)UnityEngine.Object.DestroyImmediate(go);PlanetCellNativeBuild.CompleteAll();}
        }
        [TestCase(false)][TestCase(true)]public void PreparedSamplingReusesBasisAndPreservesEveryVertex(bool pixels){
            var basis=new CountingBasis();
            IPlanetHeightProvider height=new PlanetAmplifiedHeightProvider(basis,2439400,4000,30,.85,.1,57);
            height=new PlanetAmplifiedHeightProvider(height,2439400,32000,100,.9,2000,891);
            if(pixels)height=PlanetNoiseShadingSource.Create(height,8);
            foreach(int n in new[]{8,16,64})foreach(int face in new[]{0,1,2,3,4,5})foreach(int level in new[]{0,12,26}){
                var frame=Frame(face,level);double spacing=2439400*Math.PI*.5*Math.Pow(2,-level)/n;
                var reference=new PlanetCellMeshBuilder(n);var prepared=new PlanetCellMeshBuilder(n){UsePreparedSampling=true};
                var expected=new VirtualGeometryPackedVertex[reference.SlotVertexCount];var actual=new VirtualGeometryPackedVertex[reference.SlotVertexCount];
                basis.Calls=0;Assert.That(reference.Build(in frame,2439400,height,spacing,2,Vector4.zero,expected,0,out var eb,out var emin,out var emax),Is.True);int before=basis.Calls;
                basis.Calls=0;Assert.That(prepared.Build(in frame,2439400,height,spacing,2,Vector4.zero,actual,0,out var ab,out var amin,out var amax),Is.True);
                Assert.That(basis.Calls*2,Is.EqualTo(before));Assert.That(ab,Is.EqualTo(eb));Assert.That(amin,Is.EqualTo(emin));Assert.That(amax,Is.EqualTo(emax));
                for(int i=0;i<actual.Length;i++){Assert.That(actual[i].Position,Is.EqualTo(expected[i].Position));Assert.That(actual[i].Normal,Is.EqualTo(expected[i].Normal));Assert.That(actual[i].UV,Is.EqualTo(expected[i].UV));}
            }
        }
        [Test]public void RecordPreparedSamplingExecution(){
            var basis=new CountingBasis();IPlanetHeightProvider height=PlanetNoiseShadingSource.Create(new PlanetAmplifiedHeightProvider(basis,2439400,4000,30,.85,.1,57),8);
            var frame=Frame(1,12);var builder=new PlanetCellMeshBuilder(64){MeasureTimings=true};var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            double legacy=0,prepared=0;int cells=32;
            for(int i=0;i<cells*2;i++){builder.UsePreparedSampling=(i&1)!=0;Assert.That(builder.Build(in frame,2439400,height,15,2,Vector4.zero,vertices,0,out _,out _,out _),Is.True);double ms=builder.LastSampleTicks*1000.0/System.Diagnostics.Stopwatch.Frequency;if(builder.UsePreparedSampling)prepared+=ms;else legacy+=ms;}
            System.IO.File.WriteAllText("TestResults/SolarSystem/jobs-burst-implementation/sampling-benchmark.json","{\"cells\":"+cells+",\"legacySamplingMs\":"+legacy.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+",\"preparedSamplingMs\":"+prepared.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"}");
        }
        [TestCase(false)][TestCase(true)]public void NativeNoiseMatchesReferenceWithLayerOrderAndPixelShading(bool pixels){
            IPlanetHeightProvider provider=new PlanetAmplifiedHeightProvider(new CountingBasis(),2439400,4000,30,.85,.1,57);provider=new PlanetAmplifiedHeightProvider(provider,2439400,32000,100,.9,2000,891);if(pixels)provider=PlanetNoiseShadingSource.Create(provider,8);
            foreach(int n in new[]{8,16,64})foreach(int face in new[]{0,1,2,3,4,5})foreach(int level in new[]{0,12,26}){
                var frame=Frame(face,level);double spacing=2439400*Math.PI*.5*Math.Pow(2,-level)/n;var builder=new PlanetCellMeshBuilder(n);var expected=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                Assert.That(builder.Build(in frame,2439400,provider,spacing,2,Vector4.zero,expected,0,out var bounds,out var min,out var max),Is.True);
                var input=builder.PrepareNativeInputs(in frame,2439400,provider,spacing);Assert.That(input,Is.Not.Null);
                using(var build=new PlanetCellNativeBuild(in frame,n,2439400,input.Heights,input.Shading,2,Vector4.zero,true,input)){
                    Wait(build);Assert.That(build.TryCollect(out var actual,out var result),Is.True);Assert.That(result.Ok,Is.EqualTo(1));Assert.That(result.IsBurst,Is.EqualTo(1));Assert.That(result.Bounds,Is.EqualTo(bounds));Assert.That(result.MinimumHeight,Is.EqualTo(min));Assert.That(result.MaximumHeight,Is.EqualTo(max));
                    for(int i=0;i<actual.Length;i++){Assert.That(actual[i].Position,Is.EqualTo(expected[i].Position),$"position N={n} F={face} L={level} i={i}");Assert.That(actual[i].Normal,Is.EqualTo(expected[i].Normal),$"normal N={n} F={face} L={level} i={i}");Assert.That(actual[i].UV,Is.EqualTo(expected[i].UV));}
                }
            }
        }
        [Test]public void NativeNoiseMetadataRejectsInvalidRangeWithoutAllocating(){
            var frame=Frame(0,2);var input=new PlanetNativeHeightInputs(new double[121],new double[121],new[]{new PlanetHeightNoiseLayer{Radius=1,Start=1,Count=1}},Array.Empty<PlanetHeightNoiseOctave>());long before=PlanetCellNativeBuild.AllocatedBytes;
            Assert.Throws<ArgumentException>(()=>new PlanetCellNativeBuild(in frame,8,2439400,input.Heights,input.Shading,1,Vector4.zero,true,input));Assert.That(PlanetCellNativeBuild.AllocatedBytes,Is.EqualTo(before));
        }
        [Test]public void NativeTwentyFourRequestBatchStaysInsideSixteenMiB(){
            var frame=Frame(0,12);var builds=new System.Collections.Generic.List<PlanetCellNativeBuild>();try{
                for(int i=0;i<24;i++)builds.Add(new PlanetCellNativeBuild(in frame,64,2439400,new double[4489],Array.Empty<double>(),1,Vector4.zero));
                Assert.That(PlanetCellNativeBuild.OwnerCount,Is.EqualTo(24));Assert.That(PlanetCellNativeBuild.AllocatedBytes,Is.LessThanOrEqualTo(16*1024*1024));Assert.That(PlanetCellNativeBuild.CanAllocate,Is.False);
            }finally{foreach(var build in builds)build.Dispose();}
        }
        [Test]public void ProviderTaskPreparesBasisThenReturnsNativeNoisePayload(){
            IPlanetHeightProvider provider=PlanetNoiseShadingSource.Create(new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,2439400,4000,30,.85,.1,57),8);
            using(var source=new PlanetMeshGeometrySource(provider,null,null,new Placement(),2439400,26,key=>1)){
                source.CpuBuildBackend=PlanetCpuBuildBackend.Jobs;Assert.That(source.Prepare(0,1),Is.True);var task=source.ReadAsync(0,CancellationToken.None);var timer=System.Diagnostics.Stopwatch.StartNew();
                while(!task.IsCompleted&&timer.Elapsed.TotalSeconds<10){PlanetCellNativeBuild.PumpRetired();Thread.Sleep(1);}Assert.That(task.IsCompletedSuccessfully,Is.True);Assert.That(task.GetAwaiter().GetResult().Vertices.Length,Is.EqualTo(4485));
                Assert.That(source.Prepare(1,1),Is.True);var cancelled=source.ReadAsync(1,CancellationToken.None);source.Dispose();Assert.That(cancelled.IsCanceled||cancelled.IsCompletedSuccessfully,Is.True);
                timer.Restart();while(PlanetCellNativeBuild.OwnerCount>0&&timer.Elapsed.TotalSeconds<10){PlanetCellNativeBuild.PumpRetired();Thread.Sleep(1);}PlanetCellNativeBuild.PumpRetired();
            }
        }
        [TearDown]public void Cleanup(){PlanetCellNativeBuild.CompleteAll();Assert.That(PlanetCellNativeBuild.AllocatedBytes,Is.Zero);}
        private static PlanetCellFrame Frame(int face,int level){L.Scalar.TryFromFloat(2439400,out var radius);var key=PlanetCellKey.Root(face);for(int i=0;i<level;i++)key=key.Child((i*5+face)&3);Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out var f),Is.True);Assert.That(f.TryWithHeightShift(1234.5f,out var shifted),Is.True);return shifted;}
        private static void Wait(PlanetCellNativeBuild build){var timer=System.Diagnostics.Stopwatch.StartNew();while(!build.IsCompleted&&timer.Elapsed.TotalSeconds<10)Thread.Sleep(1);Assert.That(build.IsCompleted,Is.True);}
        [TestCase(8,false)][TestCase(16,false)][TestCase(64,false)][TestCase(8,true)][TestCase(16,true)][TestCase(64,true)]
        public void NativeJobMatchesReferenceVerticesBoundsAndExtrema(int n,bool burst){
            foreach(int face in new[]{0,1,2,3,4,5})foreach(int level in new[]{0,12,26})foreach(bool hasShading in new[]{false,true}){
                var frame=Frame(face,level);int count=(n+3)*(n+3);var h=new double[count];var shade=new double[hasShading?count:0];for(int i=0;i<count;i++){h[i]=Math.Sin(i*.3)*4000;if(hasShading)shade[i]=h[i]+Math.Cos(i*.7)*10;}
                var reference=new PlanetCellMeshBuilder(n);var expected=new VirtualGeometryPackedVertex[reference.SlotVertexCount];var uv=new Vector4(.25f,.5f,.125f,0);
                Assert.That(reference.BuildFromHeights(in frame,2439400,h,shade,2.5f,uv,expected,0,out var bounds,out double min,out double max),Is.True);
                using(var build=new PlanetCellNativeBuild(in frame,n,2439400,h,shade,2.5f,uv,burst)){
                    Wait(build);Assert.That(build.TryCollect(out var actual,out var result),Is.True);Assert.That(result.Ok,Is.EqualTo(1));Assert.That(result.IsBurst,Is.EqualTo(burst?1:0));
                    int differences=0;for(int i=0;i<expected.Length;i++){if(!expected[i].Position.Equals(actual[i].Position)||!expected[i].Normal.Equals(actual[i].Normal)||!expected[i].UV.Equals(actual[i].UV))differences++;}
                    Assert.That(differences,Is.Zero,$"face={face} level={level} N={n}");Assert.That(result.Bounds,Is.EqualTo(bounds));Assert.That(result.MinimumHeight,Is.EqualTo(min));Assert.That(result.MaximumHeight,Is.EqualTo(max));
                }
            }
        }
        [TestCase(double.NaN)][TestCase(double.PositiveInfinity)][TestCase(double.NegativeInfinity)]public void InvalidHeightNeverPublishesVertices(double invalid){
            var frame=Frame(0,3);var h=new double[67*67];h[49]=invalid;
            using(var build=new PlanetCellNativeBuild(in frame,64,2439400,h,Array.Empty<double>(),1,Vector4.zero)){
                Wait(build);Assert.That(build.TryCollect(out var vertices,out var result),Is.True);Assert.That(result.Ok,Is.Zero);Assert.That(vertices,Is.Null);
            }
        }
        [Test]public void RetiredLeaseStaysOwnedUntilCompletionIsCollected(){
            var frame=Frame(2,5);var build=new PlanetCellNativeBuild(in frame,64,2439400,new double[67*67],Array.Empty<double>(),1,Vector4.zero);
            build.Retire();Assert.That(PlanetCellNativeBuild.OwnerCount,Is.EqualTo(1));Wait(build);PlanetCellNativeBuild.PumpRetired();Assert.That(build.IsDisposed,Is.True);Assert.That(PlanetCellNativeBuild.OwnerCount,Is.Zero);
        }
        [Test]public void WrongRingDimensionsDoNotAllocate(){var frame=Frame(0,0);long before=PlanetCellNativeBuild.AllocatedBytes;Assert.Throws<ArgumentException>(()=>new PlanetCellNativeBuild(in frame,64,2439400,new double[3],Array.Empty<double>(),1,Vector4.zero));Assert.That(PlanetCellNativeBuild.AllocatedBytes,Is.EqualTo(before));}
        private sealed class ReadyGrid:IPlanetCellHeightSource{
            public PlanetCellHeightStatus TryGetRingHeights(in PlanetCellKey key,float priority,double[] ring,double[] shading,out bool hasShading){hasShading=false;Array.Clear(ring,0,ring.Length);return PlanetCellHeightStatus.Ready;}
        }
        private sealed class MixedGrid:IPlanetCellHeightSource{
            public PlanetCellHeightStatus TryGetRingHeights(in PlanetCellKey key,float priority,double[] ring,double[] shading,out bool hasShading){hasShading=false;if(key.Face==0)return PlanetCellHeightStatus.NotProvided;Array.Clear(ring,0,ring.Length);return PlanetCellHeightStatus.Ready;}
        }
        [Test]public void RecycledUploadBuffersNeverOverwriteContactGeometry(){
            var go=new GameObject("immutable contact mesh reuse");try{
                var source=Terrain(go);source.CellHeights=new MixedGrid();var root=PlanetCellKey.Root(0);var point=source.Selector.Frame(in root).Origin;var soup=new PlanetTriangleSoup();Assert.That(source.TryBuildContactTerrain(in point,1,0,soup),Is.True);
                var cache=(System.Collections.Generic.Dictionary<PlanetCellKey,VirtualGeometryPackedVertex[]>)typeof(PlanetHeightTerrainSource).GetField("contactCache",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(source);var retained=cache[root];var expected=(VirtualGeometryPackedVertex[])retained.Clone();
                var timer=System.Diagnostics.Stopwatch.StartNew();while(!source.IsReady(in root)&&timer.Elapsed.TotalSeconds<10){PumpTerrain(source);Thread.Sleep(1);}
                Assert.That(source.IsReady(in root),Is.True);
                for(int i=0;i<12;i++){var key=PlanetCellKey.Root(1).Child(i/4).Child(i%4);source.Request(in key,1);}
                timer.Restart();while((source.PendingGeneration>0||source.CellsInFlight>0)&&timer.Elapsed.TotalSeconds<10){PumpTerrain(source);Thread.Sleep(1);}
                for(int i=0;i<retained.Length;i++){Assert.That(retained[i].Position,Is.EqualTo(expected[i].Position));Assert.That(retained[i].Normal,Is.EqualTo(expected[i].Normal));}
            }finally{UnityEngine.Object.DestroyImmediate(go);PlanetCellNativeBuild.CompleteAll();}
        }
        private static void PumpTerrain(PlanetHeightTerrainSource source,bool collect=true){
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",flags).SetValue(source,-1);
            typeof(PlanetLayerSource).GetMethod("TouchPinned",flags).Invoke(source,null);typeof(PlanetLayerSource).GetMethod("FlushRequests",flags).Invoke(source,null);
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",flags).Invoke(source,new object[]{default(UnityEngine.Rendering.ScriptableRenderContext),new System.Collections.Generic.List<Camera>()});
            if(collect)PlanetCellNativeBuild.PumpRetired();
        }
        private static PlanetHeightTerrainSource Terrain(GameObject go){
            go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();typeof(VirtualGeometryClusterSource).GetField("poolCapacity",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(source,64);
            source.CpuBuildBackend=PlanetCpuBuildBackend.Jobs;source.GenerationBudget=64;source.BuildMillisecondsPerFrame=1000;source.Configure(PlanetZeroHeightProvider.Instance,2439400,26,4);source.CellHeights=new ReadyGrid();go.SetActive(true);return source;
        }
        [Test]public void TerrainReadyArraysUseSamePoolAndPublishOnlyCompletedJobs(){
            var go=new GameObject("Native terrain control test");try{
                var source=Terrain(go);var root=PlanetCellKey.Root(0);source.Request(in root,1);var timer=System.Diagnostics.Stopwatch.StartNew();
                while(!source.IsReady(in root)&&timer.Elapsed.TotalSeconds<10){PumpTerrain(source);Thread.Sleep(1);}
                Assert.That(source.IsReady(in root),Is.True);Assert.That(source.PoolCapacity,Is.EqualTo(64));Assert.That(source.NativeCompleted,Is.GreaterThan(0));Assert.That(source.NativeBurstCompleted,Is.EqualTo(source.NativeCompleted));Assert.That(source.FailedCells,Is.Zero);
                Assert.That(source.TryReadbackCellForDiagnostics(in root,out var actual,out var frame),Is.True);var builder=new PlanetCellMeshBuilder(64);var expected=new VirtualGeometryPackedVertex[4485];PlanetCellSelector.FaceRange(in root,out float s,out float t,out float size);
                Assert.That(builder.Build(in frame,source.Radius,PlanetZeroHeightProvider.Instance,source.Selector.QuadArc(0),source.Selector.SkirtDepth(0),new Vector4(s,t,size,0),expected,0,out _,out _,out _),Is.True);
                for(int i=0;i<actual.Length;i++){Assert.That(actual[i].Position,Is.EqualTo(expected[i].Position));Assert.That(actual[i].Normal,Is.EqualTo(expected[i].Normal));Assert.That(actual[i].UV,Is.EqualTo(expected[i].UV));}

            }finally{UnityEngine.Object.DestroyImmediate(go);PlanetCellNativeBuild.PumpRetired();}
        }
        [Test]public void TerrainProviderUsesNativeNoiseAndMatchesGpuReadback(){
            var go=new GameObject("Native provider terrain");try{
                var source=Terrain(go);go.SetActive(false);IPlanetHeightProvider provider=PlanetNoiseShadingSource.Create(new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,2439400,4000,30,.85,.1,57),8);source.CellHeights=null;source.Configure(provider,2439400,26,4);source.VisibleGenerationFirst=true;go.SetActive(true);
                var key=Frame(1,12).Key;source.Request(in key,1);var timer=System.Diagnostics.Stopwatch.StartNew();while(!source.IsReady(in key)&&timer.Elapsed.TotalSeconds<10){PumpTerrain(source);Thread.Sleep(1);}
                Assert.That(source.IsReady(in key),Is.True);Assert.That(source.NativeProviderSubmitted,Is.GreaterThan(0));Assert.That(source.NativeBurstCompleted,Is.EqualTo(source.NativeCompleted));Assert.That(source.FailedCells,Is.Zero);Assert.That(source.TryReadbackCellForDiagnostics(in key,out var actual,out var frame),Is.True);
                var builder=new PlanetCellMeshBuilder(64);var expected=new VirtualGeometryPackedVertex[4485];PlanetCellSelector.FaceRange(in key,out float s,out float t,out float size);Assert.That(builder.Build(in frame,source.Radius,provider,source.Selector.QuadArc(key.Level),source.Selector.SkirtDepth(key.Level),new Vector4(s,t,size,0),expected,0,out _,out _,out _),Is.True);
                for(int i=0;i<actual.Length;i++){Assert.That(actual[i].Position,Is.EqualTo(expected[i].Position));Assert.That(actual[i].Normal,Is.EqualTo(expected[i].Normal));Assert.That(actual[i].UV,Is.EqualTo(expected[i].UV));}
            }finally{UnityEngine.Object.DestroyImmediate(go);PlanetCellNativeBuild.CompleteAll();}
        }
        [Test]public void DisableRetiresOldTerrainRequestsBeforePoolReuse(){
            var go=new GameObject("Native terrain cancellation");try{
                var source=Terrain(go);var root=PlanetCellKey.Root(1);source.Request(in root,1);PumpTerrain(source,false);Assert.That(source.CellsInFlight,Is.GreaterThan(0));go.SetActive(false);source.Configure(PlanetZeroHeightProvider.Instance,1737400,26,4);go.SetActive(true);
                PlanetCellNativeBuild.PumpRetired();Assert.That(source.NativeDiscarded,Is.GreaterThan(0));Assert.That(source.IsReady(in root),Is.False);Assert.That(source.FailedCells,Is.Zero);
            }finally{UnityEngine.Object.DestroyImmediate(go);PlanetCellNativeBuild.CompleteAll();}
        }
        private sealed class Placement:IPlanetPlacement{
            public bool UsesProperties=>false;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out PlanetPlacementFrame frame){frame=default;return false;}
            public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 world,out Matrix4x4 cull,MaterialPropertyBlock properties){world=cull=Matrix4x4.identity;return false;}
        }
        [Test]public void TaskAdapterReturnsPreparedPayloadAndCancelsOldOwner(){
            using(var source=new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,new ReadyGrid(),null,new Placement(),2439400,26,key=>1)){
                source.CpuBuildBackend=PlanetCpuBuildBackend.Jobs;Assert.That(source.Prepare(0,1),Is.True);var task=source.ReadAsync(0,CancellationToken.None);var timer=System.Diagnostics.Stopwatch.StartNew();
                while(!task.IsCompleted&&timer.Elapsed.TotalSeconds<10){PlanetCellNativeBuild.PumpRetired();Thread.Sleep(1);}
                Assert.That(task.IsCompleted,Is.True);Assert.That(task.IsFaulted,Is.False);Assert.That(task.GetAwaiter().GetResult().Vertices.Length,Is.EqualTo(4485));
                Assert.That(source.Prepare(1,1),Is.True);var cancelled=source.ReadAsync(1,new CancellationToken(true));Assert.That(cancelled.IsCanceled,Is.True);
            }
        }
        /// <summary>面ごとに違う高さの格子(同じ面の中でも点ごとに違う)。借りて返す配列が、前の Cell の値を残したまま次の Cell に使われていないことの確認用。</summary>
        private sealed class FaceGrid:IPlanetCellHeightSource{
            public static void Fill(int face,double[] ring){double h=100*(face+1);for(int i=0;i<ring.Length;i++){ring[i]=h+(i%7)*0.5;}}
            public PlanetCellHeightStatus TryGetRingHeights(in PlanetCellKey key,float priority,double[] ring,double[] shading,out bool hasShading){hasShading=false;Fill(key.Face,ring);return PlanetCellHeightStatus.Ready;}
        }
        [Test]public void ReusedRingArraysNeverLeakOneCellsHeightsIntoTheNext(){
            using(var source=new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,new FaceGrid(),null,new Placement(),2439400,26,key=>1)){
                source.CpuBuildBackend=PlanetCpuBuildBackend.Jobs;var builder=new PlanetCellMeshBuilder(64);
                // 6 面を 1 つずつ(前の読み取りが終わってから)読む。2 面目以降は、前の面が返した配列を使い回す。
                for(int page=0;page<6;page++){
                    var key=source.KeyFor(page);var frame=source.Frame(in key);
                    var task=source.ReadAsync(page,CancellationToken.None);var timer=System.Diagnostics.Stopwatch.StartNew();
                    while(!task.IsCompleted&&timer.Elapsed.TotalSeconds<10){PlanetCellNativeBuild.PumpRetired();Thread.Sleep(1);}
                    Assert.That(task.IsCompleted&&!task.IsFaulted,Is.True,"page="+page);var actual=task.GetAwaiter().GetResult().Vertices;
                    var ring=new double[67*67];FaceGrid.Fill(key.Face,ring);var expected=new VirtualGeometryPackedVertex[actual.Length];
                    float quad=2439400f*(Mathf.PI*0.5f)*Mathf.Pow(2,-key.Level)/64;PlanetCellSelector.FaceRange(in key,out float s,out float t,out float size);
                    Assert.That(builder.BuildFromHeights(in frame,2439400,ring,Array.Empty<double>(),quad*2,new Vector4(s,t,size,0),expected,0,out _,out _,out _),Is.True);
                    for(int i=0;i<actual.Length;i++){Assert.That((actual[i].Position-expected[i].Position).magnitude,Is.LessThan(0.05f),"page="+page+" vertex="+i);}
                }
            }
        }
        /// <summary>プロバイダー経路(格子なし)でも、借りて返す高さの配列が次の Cell へ前の値を持ち込まない(ネイティブ生成 = 通常の CPU 生成と同じ頂点)。</summary>
        [Test]public void ReusedProviderBuffersNeverLeakOneCellsHeightsIntoTheNext(){
            IPlanetHeightProvider provider=PlanetNoiseShadingSource.Create(new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,2439400,4000,30,.85,.1,57),8);
            using(var source=new PlanetMeshGeometrySource(provider,null,null,new Placement(),2439400,26,key=>1)){
                source.CpuBuildBackend=PlanetCpuBuildBackend.Jobs;var builder=new PlanetCellMeshBuilder(64);
                for(int page=0;page<6;page++){
                    var key=source.KeyFor(page);var frame=source.Frame(in key);
                    var task=source.ReadAsync(page,CancellationToken.None);var timer=System.Diagnostics.Stopwatch.StartNew();
                    while(!task.IsCompleted&&timer.Elapsed.TotalSeconds<10){PlanetCellNativeBuild.PumpRetired();Thread.Sleep(1);}
                    Assert.That(task.IsCompleted&&!task.IsFaulted,Is.True,"page="+page);var actual=task.GetAwaiter().GetResult().Vertices;
                    var expected=new VirtualGeometryPackedVertex[actual.Length];float quad=2439400f*(Mathf.PI*0.5f)*Mathf.Pow(2,-key.Level)/64;PlanetCellSelector.FaceRange(in key,out float s,out float t,out float size);
                    Assert.That(builder.Build(in frame,2439400,provider,quad,quad*2,new Vector4(s,t,size,0),expected,0,out _,out _,out _),Is.True);
                    for(int i=0;i<actual.Length;i++){Assert.That((actual[i].Position-expected[i].Position).magnitude,Is.LessThan(0.05f),"page="+page+" vertex="+i);}
                }
                Assert.That(source.ProviderReadsRented,Is.EqualTo(6),"プロバイダー経路を通った(貸し出しの試験になっている)");
            }
        }
        [Test]public void TaskAdapterDoesNotKeepDisposedNativeWorkPending(){
            using(var source=new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,new ReadyGrid(),null,new Placement(),2439400,26,key=>1)){
                source.CpuBuildBackend=PlanetCpuBuildBackend.Jobs;Assert.That(source.Prepare(0,1),Is.True);var task=source.ReadAsync(0,CancellationToken.None);source.Dispose();Assert.That(task.IsCanceled||task.IsCompletedSuccessfully,Is.True);PlanetCellNativeBuild.CompleteAll();
            }
        }
        [Test]public void UnsupportedNativeLayerCountUsesTheExistingTaskFallback(){
            IPlanetHeightProvider provider=PlanetZeroHeightProvider.Instance;for(int i=0;i<129;i++)provider=new PlanetAmplifiedHeightProvider(provider,2439400,4000,0,.9,2000,(uint)i);
            using(var source=new PlanetMeshGeometrySource(provider,null,null,new Placement(),2439400,26,key=>1)){
                source.CpuBuildBackend=PlanetCpuBuildBackend.Jobs;Assert.That(source.Prepare(0,1),Is.True);var task=source.ReadAsync(0,CancellationToken.None);var timer=System.Diagnostics.Stopwatch.StartNew();
                while(!task.IsCompleted&&timer.Elapsed.TotalSeconds<10){PlanetCellNativeBuild.PumpRetired();Thread.Sleep(1);}
                Assert.That(task.IsCompleted,Is.True);Assert.That(task.IsFaulted,Is.False);Assert.That(task.GetAwaiter().GetResult().Vertices.Length,Is.EqualTo(4485));
            }
        }
        [Serializable]private sealed class KernelBenchmark{public int cells=32;public double legacyMathMs,burstRingMs,burstAssembleMs;public long ringCalls,assembleCalls;}
        [UnityEngine.TestTools.UnityTest]public System.Collections.IEnumerator RecordActualKernelExecutionSeparatelyFromScheduling(){
            var frame=Frame(2,12);var h=new double[67*67];for(int i=0;i<h.Length;i++)h[i]=Math.Sin(i*.3)*4000;var uv=new Vector4(.25f,.5f,.125f,0);var expected=new VirtualGeometryPackedVertex[4485];var reference=new PlanetCellMeshBuilder(64){MeasureTimings=true};var measured=new KernelBenchmark();
            for(int i=0;i<measured.cells;i++){Assert.That(reference.BuildFromHeights(in frame,2439400,h,Array.Empty<double>(),1,uv,expected,0,out _,out _,out _),Is.True);measured.legacyMathMs+=(reference.LastGridTicks+reference.LastAssembleTicks)*1000.0/System.Diagnostics.Stopwatch.Frequency;}
            _=PlanetCellBurstKernel.RingMarker;_=PlanetCellBurstKernel.AssembleMarker;
            using(var ring=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts,"Omni.Terrain.Job.Ring",256))
            using(var assemble=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts,"Omni.Terrain.Job.Assemble",256)){
                for(int i=0;i<measured.cells;i++){using(var build=new PlanetCellNativeBuild(in frame,64,2439400,h,Array.Empty<double>(),1,uv)){
                    double until=UnityEditor.EditorApplication.timeSinceStartup+10;while(!build.IsCompleted&&UnityEditor.EditorApplication.timeSinceStartup<until)yield return null;Assert.That(build.IsCompleted,Is.True);Assert.That(build.TryCollect(out _,out var result),Is.True);Assert.That(result.IsBurst,Is.EqualTo(1));
                }yield return null;}
                yield return null;
                Assert.That(ring.Valid&&assemble.Valid,Is.True);foreach(var sample in ring.ToArray()){measured.burstRingMs+=sample.Value/1000000.0;measured.ringCalls+=sample.Count;}foreach(var sample in assemble.ToArray()){measured.burstAssembleMs+=sample.Value/1000000.0;measured.assembleCalls+=sample.Count;}
                Assert.That(measured.ringCalls,Is.EqualTo(measured.cells));Assert.That(measured.assembleCalls,Is.EqualTo(measured.cells));
            }
            string output=System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(),"TestResults/SolarSystem/jobs-burst-implementation/kernel-benchmark.json");System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(output));System.IO.File.WriteAllText(output,JsonUtility.ToJson(measured,true));
        }
    }
}

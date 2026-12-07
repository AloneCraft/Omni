using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;
using VirtualGeometry.World;
using LogicalScalar=Omni.Logical.Scalar;

namespace VirtualGeometry.Streaming.Tests{
    /// <summary>実pack・host・CPU samplerを使い、主tile/clampと格子粒度を独立に照合する。</summary>
    public sealed class StreamedGpuHeightInputTests{
        internal sealed class Rig:IDisposable{
            public readonly StreamingHost Host;
            public readonly ManualClock Clock=new ManualClock();
            public readonly StreamedCellHeightSource Source;
            public readonly StreamedPlanetHeightProvider Provider;
            public int Frame;
            public Rig(){
                var memory=new MemoryByteSource();var set=new PackSetCatalog();
                for(int face=0;face<6;face++){
                    using(var output=new MemoryStream()){
                        CellHeightPackBaker.BakeFace(new CellHeightPackBaker.Options{Layer=5,Face=face,MaximumLevel=2,RadiusMeters=1737400,Heights=new AnalyticHeights(),ShadingHeights=new AnalyticHeights(),Step=.5f},output);
                        byte[] bytes=output.ToArray();set.Add(5,face,new PackCatalog(memory,new ArrayBufferPool(),memory.Add(bytes),bytes.Length,Clock,retrySeconds:.01));
                    }
                }
                var config=new StreamingHostConfig{Catalog=set,Source=memory,Clock=Clock};config.Decoders.Add(new CellHeightGridDecoder());Host=new StreamingHost(config);
                Source=new StreamedCellHeightSource(Host,5,2);Provider=new StreamedPlanetHeightProvider(Source,12000);
            }
            public void Tick(){Source.PublishInterest(++Frame);Host.Tick(FrameBudget.Unlimited);Clock.AdvanceMilliseconds(2);}
            public PlanetGpuHeightBasis Prepare(in PlanetCellFrame frame,int n){
                PlanetGpuHeightInputStatus status=PlanetGpuHeightInputStatus.Pending;PlanetGpuHeightBasis input=null;string reason=null;
                for(int iteration=0;iteration<1000&&status==PlanetGpuHeightInputStatus.Pending;iteration++){
                    status=Provider.PrepareGpuHeightInput(in frame,n,1,128,out input,out reason);Tick();
                }
                Assert.That(status,Is.EqualTo(PlanetGpuHeightInputStatus.Ready),reason);return input;
            }
            public void Dispose(){Source.Dispose();Host.Dispose();}
        }
        internal static PlanetCellFrame Frame(int face,int level,ulong x,ulong y){
            var key=new PlanetCellKey(face,level,new PlanetCellCoordinate(x,0),new PlanetCellCoordinate(y,0));LogicalScalar.TryFromFloat(1737400,out var radius);
            Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out var frame),Is.True);return frame;
        }
        private static double Check(Rig rig,in PlanetCellFrame frame,int n,PlanetGpuHeightBasis input){
            var builder=new PlanetCellMeshBuilder(n);int count=(n+3)*(n+3);var x=new double[count];var y=new double[count];var z=new double[count];
            builder.GridDirections(in frame,1737400,x,y,z);double worst=0;
            for(int j=-1;j<=n+1;j++){for(int i=-1;i<=n+1;i++){
                int index=(j+1)*(n+3)+i+1,found=0;double residual=0;
                foreach(var patch in input.GeometryPatches){if(patch.Contains(i,j)){found++;residual=patch.Evaluate(i-n*.5f,j-n*.5f);}}
                Assert.That(found,Is.EqualTo(1),"halo coverage "+i+","+j);
                double expected=rig.Provider.SampleHeightMeters(x[index],y[index],z[index],1);Assert.That(double.IsFinite(expected),Is.True);
                worst=Math.Max(worst,Math.Abs(expected-input.GeometryCenter-residual));
            }}
            return worst;
        }
        [TestCase(8)] [TestCase(16)]
        public void SixFacesAndPrimaryTileCornersMatchTheCpuSampler(int n){
            using(var rig=new Rig()){
                int level=2+(n==8?3:2)+1,difference=level-2;double worst=0;
                for(int face=0;face<6;face++){
                    foreach(int offset in new[]{0,3,(1<<difference)-1}){
                        var frame=Frame(face,level,(ulong)((1<<difference)+offset),(ulong)((2<<difference)+offset));
                        var input=rig.Prepare(in frame,n);worst=Math.Max(worst,Check(rig,in frame,n,input));
                    }
                }
                Console.WriteLine("stream GPU basis n="+n+" maximumHeightErrorMeters="+worst);Assert.That(worst,Is.LessThan(.0005));
            }
        }
        [TestCase(8)] [TestCase(16)]
        public void DeepMillimeterCellsRetainCenteredHeightPrecision(int n){
            using(var rig=new Rig()){
                var frame=Frame(4,26,(1UL<<26)/3,(1UL<<26)/2+11);var input=rig.Prepare(in frame,n);double worst=Check(rig,in frame,n,input);
                Console.WriteLine("stream GPU deep n="+n+" maximumHeightErrorMeters="+worst);Assert.That(worst,Is.LessThan(1e-7));
            }
        }
        [Test]
        public void MissingHaloPrimariesStayPendingAndTheSnapshotOutlivesItsPins(){
            using(var rig=new Rig()){
                var frame=Frame(4,6,16,32);
                Assert.That(rig.Provider.PrepareGpuHeightInput(in frame,8,1,128,out var missing,out _),Is.EqualTo(PlanetGpuHeightInputStatus.Pending));Assert.That(missing,Is.Null);
                var input=rig.Prepare(in frame,8);Assert.That(rig.Source.PinnedCount,Is.EqualTo(4));
                var copy=input.GeometryPatches.ToArray();rig.Source.Dispose();Assert.That(rig.Source.PinnedCount,Is.Zero);
                for(int index=0;index<copy.Length;index++){Assert.That(input.GeometryPatches[index].C0,Is.EqualTo(copy[index].C0));}
            }
        }
        [Test]
        public void FaceCrossingDoesNotPretendToHaveAnAffineGpuBasis(){
            using(var rig=new Rig()){
                var frame=Frame(4,6,0,20);Assert.That(rig.Provider.PrepareGpuHeightInput(in frame,8,1,128,out var input,out string reason),Is.EqualTo(PlanetGpuHeightInputStatus.Unsupported));Assert.That(input,Is.Null);Assert.That(reason,Does.Contain("nonlinear"));
            }
        }
        [TestCase(8)] [TestCase(16)]
        public void VariableCoarseGridsSupplyTheWholePhysicalHaloAcrossFaces(int n){
            using(var rig=new Rig()){
                var frame=Frame(4,0,0,0);var values=new double[(n+3)*(n+3)];var shades=new double[values.Length];PlanetCellHeightStatus status=PlanetCellHeightStatus.Pending;bool hasShading=false;
                for(int iteration=0;iteration<1000&&status==PlanetCellHeightStatus.Pending;iteration++){status=rig.Source.TryGetRingHeights(in frame,n,1,values,shades,out hasShading);rig.Tick();}
                Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Ready));Assert.That(hasShading,Is.True);Assert.That(rig.Source.PinnedCount,Is.GreaterThan(1),"physical halo needs adjacent faces");
                foreach(double value in values){Assert.That(double.IsFinite(value),Is.True);}
                int center=(n/2+1)*(n+3)+n/2+1;
                Assert.That(values[center],Is.EqualTo(new AnalyticHeights().SampleHeightMeters(0,0,1,0)).Within(.25));
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.Streaming.Tests{
    /// <summary>解析的で決定的な高さ(方向だけの関数)。陰影用の高さは別に持てる。</summary>
    internal class AnalyticHeights:IPlanetShadingHeightProvider{
        public double MaximumAbsoluteHeightMeters=>4000;
        public double SampleHeightMeters(double x,double y,double z,double spacingMeters)=>2500*Math.Sin(7.0*x+3.0*y)+1200*Math.Cos(5.0*z-2.0*x);
        public double SampleShadingHeightMeters(double x,double y,double z,double spacingMeters)=>this.SampleHeightMeters(x,y,z,spacingMeters)+40*Math.Sin(61.0*x+13.0*z);
    }

    public sealed class CellHeightGridCodecTests{
        private static double[] Smooth(int side,double scale){
            var h=new double[side*side];
            for(int j=0;j<side;j++){for(int i=0;i<side;i++){h[j*side+i]=scale*(Math.Sin(i*0.15)+Math.Cos(j*0.11))+i*3.0;}}
            return h;
        }

        [Test]
        public void RoundTripKeepsEveryValueWithinHalfAStepAndIsExactOnTheQuantizedValues(){
            double[] heights=Smooth(67,900),shading=Smooth(67,905);
            byte[] bytes=CellHeightGridCodec.Encode(heights,shading,67,0.5f);
            CellHeightGrid grid=CellHeightGridCodec.Decode(bytes);
            Assert.That(grid.Side,Is.EqualTo(67));
            Assert.That(grid.Step,Is.EqualTo(0.5f));
            Assert.That(grid.HasShading,Is.True);
            var h=new double[67*67];var s=new double[67*67];
            grid.CopyTo(h,s);
            for(int i=0;i<h.Length;i++){
                Assert.That(Math.Abs(h[i]-heights[i]),Is.LessThanOrEqualTo(0.25+1e-12));
                Assert.That(Math.Abs(s[i]-shading[i]),Is.LessThanOrEqualTo(0.25+1e-12));
                Assert.That(grid.Heights[i],Is.EqualTo(CellHeightGridCodec.Quantize(heights[i],0.5)));
            }
        }

        [Test]
        public void ExtremeStepsSurviveThePredictorsModularArithmetic(){
            var heights=new double[67*67];
            for(int i=0;i<heights.Length;i++){heights[i]=(i&1)==0?short.MaxValue*0.5:short.MinValue*0.5;}
            CellHeightGrid grid=CellHeightGridCodec.Decode(CellHeightGridCodec.Encode(heights,null,67,0.5f));
            for(int i=0;i<heights.Length;i++){Assert.That(grid.Heights[i],Is.EqualTo((i&1)==0?short.MaxValue:short.MinValue),"index "+i);}
            Assert.That(grid.HasShading,Is.False);
        }

        [Test]
        public void SmoothTerrainCompressesWell(){
            byte[] bytes=CellHeightGridCodec.Encode(Smooth(67,900),null,67,0.5f);
            Assert.That(bytes.Length,Is.LessThan(67*67*2/2),"less than half of the raw int16 plane");
        }

        [Test]
        public void HeightsOutsideTheSixteenBitRangeAreRejected(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>CellHeightGridCodec.Quantize(20000,0.5));
            Assert.Throws<ArgumentOutOfRangeException>(()=>CellHeightGridCodec.Quantize(double.NaN,0.5));
            Assert.That(CellHeightGridCodec.Quantize(16383.5,0.5),Is.EqualTo((short)32767));
        }

        [Test]
        public void CorruptOrTruncatedPayloadsAreRejected(){
            byte[] good=CellHeightGridCodec.Encode(Smooth(67,100),null,67,0.5f);
            var bad=(byte[])good.Clone();bad[0]=(byte)'X';
            Assert.Throws<FormatException>(()=>CellHeightGridCodec.Decode(bad));
            Assert.Throws<FormatException>(()=>CellHeightGridCodec.Decode(good.AsSpan(0,good.Length/2)));
            Assert.Throws<FormatException>(()=>CellHeightGridCodec.Decode(good.AsSpan(0,5)));
            Assert.Throws<FormatException>(()=>CellHeightGridCodec.Decode(new CellHeightGridCodecProbe().WithSide(1)));
        }

        private sealed class CellHeightGridCodecProbe{
            public byte[] WithSide(int side){
                byte[] bytes=CellHeightGridCodec.Encode(Smooth(67,10),null,67,0.5f);
                bytes[4]=(byte)side;bytes[5]=0;
                return bytes;
            }
        }

        [Test]
        public void DecoderReportsItsKindAndASizeEstimate(){
            var decoder=new CellHeightGridDecoder();
            Assert.That(decoder.Kind,Is.EqualTo(CellHeightGridCodec.Kind));
            Assert.That(decoder.EstimateDecodedSize(1000),Is.GreaterThanOrEqualTo(67L*67*2));
            byte[] bytes=CellHeightGridCodec.Encode(Smooth(67,10),null,67,0.5f);
            using(IDecodedPayload payload=decoder.Decode(bytes,new StreamKey(1,0,0,0,0))){
                Assert.That(payload.ByteSize,Is.LessThanOrEqualTo(decoder.EstimateDecodedSize(bytes.Length)));
            }
        }
    }

    public sealed class CellKeyMapTests{
        [Test]
        public void KeysRoundTripUpToTheStreamingLevelLimit(){
            PlanetCellKey key=PlanetCellKey.Root(4);
            for(int i=0;i<20;i++){key=key.Child((i*3+1)&3);}
            Assert.That(CellKeyMap.TryToStreamKey(9,in key,out StreamKey streamKey),Is.True);
            Assert.That(streamKey.Layer,Is.EqualTo(9u));
            Assert.That(streamKey.Face,Is.EqualTo((byte)4));
            Assert.That(streamKey.Level,Is.EqualTo((byte)20));
            Assert.That(CellKeyMap.ToCellKey(in streamKey),Is.EqualTo(key));
        }

        [Test]
        public void DeepKeysAreNotRepresentable(){
            PlanetCellKey key=PlanetCellKey.Root(0);
            for(int i=0;i<40;i++){key=key.Child(3);}
            Assert.That(CellKeyMap.TryToStreamKey(1,in key,out _),Is.False);
        }
    }

    public sealed class CellHeightPackTests{
        private const double Radius=1737400;

        private static byte[] Bake(int face,int maxLevel,bool shading=false){
            var options=new CellHeightPackBaker.Options{Layer=5,Face=face,MaximumLevel=maxLevel,RadiusMeters=Radius,Heights=new AnalyticHeights(),ShadingHeights=shading?new AnalyticHeights():null,Step=0.5f};
            options.Metadata["body"]="Test";
            using(var output=new MemoryStream()){
                CellHeightPackBaker.BakeFace(options,output);
                return output.ToArray();
            }
        }

        [Test]
        public void BakedCellsMatchTheProviderWithinOneQuantizationStepAtTheRuntimeGridPoints(){
            byte[] bytes=Bake(2,2);
            var pack=new PackFile(bytes);
            Assert.That(pack.Header.Layer,Is.EqualTo(5u));
            Assert.That(pack.Header.Face,Is.EqualTo((byte)2));
            Assert.That(pack.Metadata["body"],Is.EqualTo("Test"));
            Assert.That(pack.Metadata["cellQuads"],Is.EqualTo("64"));
            Assert.That(pack.Header.TileCount,Is.EqualTo(1UL+4+16));
            var builder=new PlanetCellMeshBuilder(64);
            int count=builder.RingSide*builder.RingSide;
            var x=new double[count];var y=new double[count];var z=new double[count];
            Assert.That(LogicalScalar.TryFromFloat((float)Radius,out LogicalScalar logicalRadius),Is.True);
            var provider=new AnalyticHeights();
            for(int level=0;level<=2;level++){
                for(uint cy=0;cy<(1u<<level);cy+=3){
                    for(uint cx=0;cx<(1u<<level);cx+=2){
                        Assert.That(pack.TryFind(level,cx,cy,out PackEntry entry),Is.True);
                        CellHeightGrid grid=CellHeightGridCodec.Decode(pack.Content(in entry));
                        var key=new PlanetCellKey(2,level,new PlanetCellCoordinate(cx,0),new PlanetCellCoordinate(cy,0));
                        Assert.That(PlanetCellFrame.TryCreate(in key,in logicalRadius,out PlanetCellFrame frame),Is.True);
                        builder.GridDirections(in frame,Radius,x,y,z);
                        var decoded=new double[count];
                        grid.CopyTo(decoded,null);
                        double spacing=Math.PI*0.5*Radius*Math.Pow(2.0,-level)/64;
                        for(int i=0;i<count;i+=7){
                            Assert.That(decoded[i],Is.EqualTo(provider.SampleHeightMeters(x[i],y[i],z[i],spacing)).Within(0.25+1e-9),level+"/"+cx+"/"+cy+" #"+i);
                        }
                    }
                }
            }
        }

        [Test]
        public void SharedGridPointsOfNeighboringCellsHaveTheSameQuantizedHeight(){
            byte[] bytes=Bake(1,3);
            var pack=new PackFile(bytes);
            for(uint cy=0;cy<8;cy++){
                for(uint cx=0;cx<7;cx++){
                    pack.TryFind(3,cx,cy,out PackEntry a);pack.TryFind(3,cx+1,cy,out PackEntry b);
                    CellHeightGrid left=CellHeightGridCodec.Decode(pack.Content(in a)),right=CellHeightGridCodec.Decode(pack.Content(in b));
                    int side=left.Side;
                    // 左の Cell の最後の内側の列(ring の i = side−2)と、右の Cell の最初の内側の列(i = 1)は同じ球面上の点。
                    for(int j=0;j<side;j++){
                        Assert.That(left.Heights[j*side+(side-2)],Is.EqualTo(right.Heights[j*side+1]),"cell "+cx+","+cy+" row "+j);
                    }
                }
            }
        }

        [Test]
        public void ShadingPlaneIsBakedWhenAProviderIsGiven(){
            var pack=new PackFile(Bake(0,0,shading:true));
            pack.TryFind(0,0,0,out PackEntry entry);
            CellHeightGrid grid=CellHeightGridCodec.Decode(pack.Content(in entry));
            Assert.That(grid.HasShading,Is.True);
            Assert.That(pack.Metadata["shading"],Is.EqualTo("1"));
        }

        [Test]
        public void BakingIsDeterministic(){
            CollectionAssert.AreEqual(Bake(3,2),Bake(3,2));
        }

        [Test]
        public void InvalidBakeOptionsAreRejected(){
            var options=new CellHeightPackBaker.Options{Layer=1,Face=6,MaximumLevel=1,RadiusMeters=Radius,Heights=new AnalyticHeights()};
            Assert.Throws<ArgumentOutOfRangeException>(()=>CellHeightPackBaker.BakeFace(options,new MemoryStream()));
            options.Face=0;options.Heights=null;
            Assert.Throws<ArgumentException>(()=>CellHeightPackBaker.BakeFace(options,new MemoryStream()));
        }
    }

    /// <summary>ストリーミングの host・カタログ・VG の高さの供給元を通した、Cell の高さの届き方。</summary>
    public sealed class StreamedCellHeightSourceTests{
        private const double Radius=1737400;
        private sealed class Rig{
            public readonly ManualClock Clock=new ManualClock();
            public readonly MemoryByteSource Memory=new MemoryByteSource();
            public ImpairedByteSource Source;
            public StreamingHost Host;
            public StreamedCellHeightSource Heights;
            public byte[] Pack;
            public PackFile File;
            public PackCatalog Catalog;
        }

        private static Rig MakeRig(int maxLevel,int streamLevel,double latency=0.0,int seed=1,uint layer=5,bool omitFace=false){
            var options=new CellHeightPackBaker.Options{Layer=layer,Face=0,MaximumLevel=maxLevel,RadiusMeters=Radius,Heights=new AnalyticHeights(),Step=0.5f};
            var rig=new Rig();
            using(var output=new MemoryStream()){CellHeightPackBaker.BakeFace(options,output);rig.Pack=output.ToArray();}
            rig.File=new PackFile(rig.Pack);
            rig.Source=new ImpairedByteSource(rig.Memory,rig.Clock,seed){LatencySeconds=latency};
            int container=rig.Memory.Add(rig.Pack);
            rig.Catalog=new PackCatalog(rig.Source,new ArrayBufferPool(),container,rig.Pack.Length,rig.Clock,retrySeconds:0.01);
            var config=new StreamingHostConfig{Catalog=rig.Catalog,Source=rig.Source,Clock=rig.Clock,Options=new StreamingOptions{MaximumRetries=20,RetryInitialSeconds=0.01,RetryMaximumSeconds=0.05}};
            config.Decoders.Add(new CellHeightGridDecoder());
            rig.Host=new StreamingHost(config);
            rig.Heights=new StreamedCellHeightSource(rig.Host,layer,streamLevel);
            return rig;
        }

        private static void Advance(Rig rig,int ticks,int frameStart=1){
            for(int i=0;i<ticks;i++){
                rig.Heights.PublishInterest(frameStart+i);
                rig.Host.Tick(FrameBudget.Unlimited);
                rig.Clock.AdvanceMilliseconds(2);
            }
        }

        private static PlanetCellHeightStatus Query(Rig rig,PlanetCellKey key,double[] h,double[] s,out bool shading)=>rig.Heights.TryGetRingHeights(in key,1f,h,s,out shading);

        private static PlanetCellKey KeyOf(int face,int level,uint x,uint y)=>new PlanetCellKey(face,level,new PlanetCellCoordinate(x,0),new PlanetCellCoordinate(y,0));

        [Test]
        public void ACellIsPendingUntilItsHeightsArriveThenReadyWithTheBakedValues(){
            Rig rig=MakeRig(2,2,latency:0.01);
            var h=new double[67*67];var s=new double[67*67];
            PlanetCellKey key=KeyOf(0,2,1,3);
            Assert.That(Query(rig,key,h,s,out _),Is.EqualTo(PlanetCellHeightStatus.Pending));
            PlanetCellHeightStatus status=PlanetCellHeightStatus.Pending;
            for(int frame=1;frame<400&&status==PlanetCellHeightStatus.Pending;frame++){
                Advance(rig,1,frame);
                status=Query(rig,key,h,s,out _);
            }
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Ready));
            rig.File.TryFind(2,1,3,out PackEntry entry);
            var expected=new double[67*67];
            CellHeightGridCodec.Decode(rig.File.Content(in entry)).CopyTo(expected,null);
            CollectionAssert.AreEqual(expected,h);
        }

        [Test]
        public void DeeperCellsWaitForTheirAncestorThenAreNotProvided(){
            Rig rig=MakeRig(2,1);
            var h=new double[67*67];var s=new double[67*67];
            // 階層 2 は、ストリーミングする階層 1 より深い: 祖先(階層 1)が届くまで Pending、届いたら NotProvided(高さの供給元で作る)。
            PlanetCellKey deeper=KeyOf(0,2,1,1);
            PlanetCellHeightStatus status=Query(rig,deeper,h,s,out _);
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Pending));
            for(int frame=1;frame<400&&status==PlanetCellHeightStatus.Pending;frame++){Advance(rig,1,frame);status=Query(rig,deeper,h,s,out _);}
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.NotProvided));
            // どれだけ深い Cell でも、祖先(階層 1)の格子が届けば NotProvided(高さの供給元が補間して作る)。
            PlanetCellKey veryDeep=PlanetCellKey.Root(0);
            for(int i=0;i<40;i++){veryDeep=veryDeep.Child(1);}
            status=Query(rig,veryDeep,h,s,out _);
            for(int frame=500;frame<900&&status==PlanetCellHeightStatus.Pending;frame++){Advance(rig,1,frame);status=Query(rig,veryDeep,h,s,out _);}
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.NotProvided));
        }

        [Test]
        public void CellsThePackDoesNotContainAreUnavailableNotFakedFromAFallback(){
            Rig rig=MakeRig(1,1);
            var h=new double[67*67];var s=new double[67*67];
            // この pack は面 0 だけ。面 3 の Cell は、カタログが「この pack に無い」と答える(Absent)。pack は全 Cell を持つ約束なので、作らない。
            PlanetCellKey other=KeyOf(3,1,0,0);
            PlanetCellHeightStatus status=Query(rig,other,h,s,out _);
            for(int frame=1;frame<60&&status==PlanetCellHeightStatus.Pending;frame++){Advance(rig,1,frame);status=Query(rig,other,h,s,out _);}
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Unavailable));
        }

        [Test]
        public void FailuresBecomeUnavailableNotFakeHeightsAndRecoverWhenTheNetworkDoes(){
            Rig rig=MakeRig(1,1);
            rig.Source.FailNext(1000);
            var h=new double[67*67];var s=new double[67*67];
            PlanetCellKey key=KeyOf(0,1,1,1);
            PlanetCellHeightStatus status=Query(rig,key,h,s,out _);
            for(int frame=1;frame<200&&status!=PlanetCellHeightStatus.Unavailable;frame++){Advance(rig,1,frame);status=Query(rig,key,h,s,out _);}
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Unavailable));
            Assert.That(rig.Heights.UnavailableQueries,Is.GreaterThan(0));
            rig.Source.FailNext(0);
            rig.Host.InvalidateAll();
            // 目録(pack の先頭)の取得も失敗し続けていたので、冷却時間(既定 10 秒)の後にやり直される。
            rig.Clock.AdvanceSeconds(11);
            for(int frame=300;frame<700&&status!=PlanetCellHeightStatus.Ready;frame++){Advance(rig,1,frame);status=Query(rig,key,h,s,out _);}
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Ready));
        }

        [Test]
        public void InterestExpiresWhenACellIsNoLongerQueried(){
            Rig rig=MakeRig(2,2,latency:5.0);
            var h=new double[67*67];var s=new double[67*67];
            Query(rig,KeyOf(0,2,2,2),h,s,out _);
            Advance(rig,2,1);
            Assert.That(rig.Host.GetStats().Wanted,Is.EqualTo(1));
            Advance(rig,10,10);
            Assert.That(rig.Host.GetStats().Wanted,Is.EqualTo(0),"not queried for more than InterestFrames frames");
        }

        [Test]
        public void DeeperKeysThanTheStreamingLimitAndMissingLayersAreHandled(){
            Rig rig=MakeRig(0,0);
            var h=new double[67*67];var s=new double[67*67];
            Assert.That(Query(rig,KeyOf(0,0,0,0),h,s,out _),Is.EqualTo(PlanetCellHeightStatus.Pending));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new StreamedCellHeightSource(rig.Host,1,40));
            Assert.Throws<ArgumentNullException>(()=>new StreamedCellHeightSource(null,1,1));
        }
    }

    /// <summary>
    /// <see cref="PlanetHeightTerrainSource"/> が <see cref="IPlanetCellHeightSource"/> から受け取った高さで Cell を作ること(描画を介さず、生成の入力の段階だけを呼ぶ)。
    /// </summary>
    public sealed class TerrainHeightSourceIntegrationTests{
        private const float Radius=1737400;
        private GameObject go;
        private PlanetHeightTerrainSource terrain;

        private sealed class FakeHeightSource:IPlanetCellHeightSource{
            public Func<PlanetCellKey,PlanetCellHeightStatus> Status=key=>PlanetCellHeightStatus.Ready;
            public readonly List<(PlanetCellKey key,float priority)> Queries=new List<(PlanetCellKey,float)>();
            public static double HeightAt(PlanetCellKey key,int index)=>100.0*key.Face+index*0.01-5;
            public PlanetCellHeightStatus TryGetRingHeights(in PlanetCellKey key,float priority,double[] ringHeights,double[] shadingHeights,out bool hasShading){
                this.Queries.Add((key,priority));
                hasShading=false;
                PlanetCellHeightStatus status=this.Status(key);
                if(status==PlanetCellHeightStatus.Ready){for(int i=0;i<ringHeights.Length;i++){ringHeights[i]=HeightAt(key,i);}}
                return status;
            }
        }

        [TearDown]
        public void TearDown(){if(this.go!=null){UnityEngine.Object.DestroyImmediate(this.go);}}

        private PlanetHeightTerrainSource NewTerrain(FakeHeightSource source){
            this.go=new GameObject("height-source-test");
            this.go.SetActive(false);
            this.terrain=this.go.AddComponent<PlanetHeightTerrainSource>();
            // 生成の入力を main thread で、予算に制限されず作る(テストを決定的にする)。
            typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(this.terrain,0);
            this.terrain.BuildMillisecondsPerFrame=100000f;
            this.terrain.Configure(PlanetZeroHeightProvider.Instance,Radius,4,2f);
            this.terrain.CellHeights=source;
            this.go.SetActive(true);
            return this.terrain;
        }

        private static readonly BindingFlags Instance=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;

        private int SlotOf(PlanetCellKey key){
            MethodInfo method=typeof(PlanetLayerSource).GetMethod("TryGetSlotForDiagnostics",Instance);
            object[] args={key,0};
            Assert.That((bool)method.Invoke(this.terrain,args),Is.True,"slot of "+key);
            return (int)args[1];
        }

        private void Prepare(IReadOnlyList<int> slots){
            typeof(PlanetHeightTerrainSource).GetMethod("PrepareGenerationInputs",Instance).Invoke(this.terrain,new object[]{slots});
        }

        private bool InputReady(int slot)=>(bool)typeof(PlanetHeightTerrainSource).GetMethod("IsGenerationInputReady",Instance).Invoke(this.terrain,new object[]{slot});

        private VirtualGeometryPackedVertex[] VerticesOf(int slot){
            var all=(VirtualGeometryPackedVertex[][])typeof(PlanetHeightTerrainSource).GetField("slotVertices",Instance).GetValue(this.terrain);
            return all[slot];
        }

        private static List<int> RootSlots(PlanetHeightTerrainSource terrain,TerrainHeightSourceIntegrationTests self){
            var slots=new List<int>();
            for(int face=0;face<CubeSphere.FaceCount;face++){slots.Add(self.SlotOf(PlanetCellKey.Root(face)));}
            return slots;
        }

        [Test]
        public void ReadyCellsAreBuiltFromTheSuppliedHeightsBitIdenticallyToBuildFromHeights(){
            var source=new FakeHeightSource();
            this.NewTerrain(source);
            List<int> slots=RootSlots(this.terrain,this);
            this.Prepare(slots);
            Assert.That(this.terrain.CellsFromHeightSource,Is.EqualTo(6));
            Assert.That(this.terrain.BuiltCells,Is.EqualTo(6));
            var builder=new PlanetCellMeshBuilder(64);
            int count=builder.RingSide*builder.RingSide;
            Assert.That(LogicalScalar.TryFromFloat(Radius,out LogicalScalar radius),Is.True);
            for(int face=0;face<6;face++){
                PlanetCellKey key=PlanetCellKey.Root(face);
                Assert.That(this.InputReady(slots[face]),Is.True,"face "+face);
                Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out PlanetCellFrame frame),Is.True);
                var heights=new double[count];
                for(int i=0;i<count;i++){heights[i]=FakeHeightSource.HeightAt(key,i);}
                var expected=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
                Assert.That(builder.BuildFromHeights(in frame,Radius,heights,ReadOnlySpan<double>.Empty,this.terrain.Selector.SkirtDepth(0),new Vector4(s0,t0,size,0),expected,0,out Vector4 _,out double _,out double _),Is.True);
                VirtualGeometryPackedVertex[] actual=this.VerticesOf(slots[face]);
                Assert.That(actual,Is.Not.Null);
                for(int v=0;v<expected.Length;v++){
                    Assert.That(actual[v].Position,Is.EqualTo(expected[v].Position),"face "+face+" vertex "+v);
                    Assert.That(actual[v].Normal,Is.EqualTo(expected[v].Normal));
                }
            }
        }

        [Test]
        public void PendingCellsAreNotBuiltAndAreQueriedAgainWithAPriorityFollowingTheRequestOrder(){
            var source=new FakeHeightSource{Status=key=>key.Face<3?PlanetCellHeightStatus.Pending:PlanetCellHeightStatus.Ready};
            this.NewTerrain(source);
            List<int> slots=RootSlots(this.terrain,this);
            this.Prepare(slots);
            for(int face=0;face<6;face++){Assert.That(this.InputReady(slots[face]),Is.EqualTo(face>=3),"face "+face);}
            Assert.That(this.terrain.CellsFromHeightSource,Is.EqualTo(3));
            Assert.That(source.Queries.Count,Is.EqualTo(6));
            Assert.That(source.Queries[0].priority,Is.GreaterThan(source.Queries[5].priority),"earlier requests are more urgent");
            source.Status=key=>PlanetCellHeightStatus.Ready;
            source.Queries.Clear();
            this.Prepare(slots);
            for(int face=0;face<6;face++){Assert.That(this.InputReady(slots[face]),Is.True);}
            Assert.That(source.Queries.Count,Is.EqualTo(3),"cells that are already built are not asked again");
        }

        [Test]
        public void UnavailableCellsAreNeverBuiltFromAFallback(){
            var source=new FakeHeightSource{Status=key=>PlanetCellHeightStatus.Unavailable};
            this.NewTerrain(source);
            List<int> slots=RootSlots(this.terrain,this);
            this.Prepare(slots);
            for(int face=0;face<6;face++){Assert.That(this.InputReady(slots[face]),Is.False);}
            Assert.That(this.terrain.UnavailableCells,Is.EqualTo(6));
            Assert.That(this.terrain.BuiltCells,Is.EqualTo(0));
        }

        [Test]
        public void NotProvidedCellsFallBackToTheHeightProvider(){
            var source=new FakeHeightSource{Status=key=>PlanetCellHeightStatus.NotProvided};
            this.NewTerrain(source);
            List<int> slots=RootSlots(this.terrain,this);
            this.Prepare(slots);
            for(int face=0;face<6;face++){Assert.That(this.InputReady(slots[face]),Is.True,"built from PlanetZeroHeightProvider");}
            Assert.That(this.terrain.CellsFromHeightSource,Is.EqualTo(0));
            Assert.That(this.terrain.BuiltCells,Is.EqualTo(6));
        }

        [Test]
        public void WithoutAHeightSourceBehaviourIsUnchanged(){
            this.NewTerrain(null);
            List<int> slots=RootSlots(this.terrain,this);
            this.Prepare(slots);
            for(int face=0;face<6;face++){Assert.That(this.InputReady(slots[face]),Is.True);}
            Assert.That(this.terrain.CellsFromHeightSource,Is.EqualTo(0));
        }

        [Test]
        public void ContactTerrainUsesTheSuppliedHeightsAndFailsWhileTheyAreMissing(){
            var source=new FakeHeightSource();
            this.NewTerrain(source);
            Assert.That(LogicalScalar.TryFromFloat(Radius,out LogicalScalar radius),Is.True);
            var point=new LogicalVector3(LogicalScalar.Zero,radius,LogicalScalar.Zero);
            var soup=new PlanetTriangleSoup();
            source.Status=key=>PlanetCellHeightStatus.Pending;
            Assert.That(this.terrain.TryBuildContactTerrain(in point,10f,1,soup),Is.False,"heights have not arrived");
            Assert.That(soup.TriangleCount,Is.EqualTo(0));
            source.Status=key=>PlanetCellHeightStatus.Unavailable;
            Assert.That(this.terrain.TryBuildContactTerrain(in point,10f,1,soup),Is.False);
            source.Status=key=>PlanetCellHeightStatus.Ready;
            soup=new PlanetTriangleSoup();
            Assert.That(this.terrain.TryBuildContactTerrain(in point,10f,1,soup),Is.True);
            Assert.That(soup.TriangleCount,Is.GreaterThan(0));
            Assert.That(source.Queries.Count,Is.GreaterThan(0),"the contact cells were taken from the supplied heights");
        }
    }

    public sealed class CubeGridMapTests{
        private static PlanetCellKey KeyOf(int face,int level,uint x,uint y)=>new PlanetCellKey(face,level,new PlanetCellCoordinate(x,0),new PlanetCellCoordinate(y,0));

        [Test]
        public void DirectionsOfGridPointsMapBackToTheirCellAndGridCoordinates(){
            const double radius=1737400;
            var builder=new PlanetCellMeshBuilder(64);
            int count=builder.RingSide*builder.RingSide;
            var x=new double[count];var y=new double[count];var z=new double[count];
            Assert.That(LogicalScalar.TryFromFloat((float)radius,out LogicalScalar logicalRadius),Is.True);
            var cells=new[]{KeyOf(0,0,0,0),KeyOf(1,2,3,1),KeyOf(2,3,0,7),KeyOf(3,4,9,12),KeyOf(4,1,1,0),KeyOf(5,5,31,30)};
            foreach(PlanetCellKey key in cells){
                Assert.That(PlanetCellFrame.TryCreate(in key,in logicalRadius,out PlanetCellFrame frame),Is.True);
                builder.GridDirections(in frame,radius,x,y,z);
                foreach((int i,int j) in new[]{(5,5),(33,33),(60,10),(10,60),(2,2),(62,62)}){
                    int index=(j+1)*builder.RingSide+(i+1);
                    CubeGridMap.FromDirection(x[index],y[index],z[index],key.Level,64,out int face,out uint cx,out uint cy,out double gu,out double gv);
                    Assert.That(face,Is.EqualTo(key.Face),key.ToString());
                    Assert.That(cx,Is.EqualTo((uint)key.X.Low),key.ToString());
                    Assert.That(cy,Is.EqualTo((uint)key.Y.Low),key.ToString());
                    Assert.That(gu,Is.EqualTo(i).Within(1e-6),key+" i="+i);
                    Assert.That(gv,Is.EqualTo(j).Within(1e-6),key+" j="+j);
                }
            }
        }

        [Test]
        public void EveryDirectionMapsInsideItsCellsRange(){
            var random=new System.Random(3);
            for(int n=0;n<2000;n++){
                double x=random.NextDouble()*2-1,y=random.NextDouble()*2-1,z=random.NextDouble()*2-1;
                double l=Math.Sqrt(x*x+y*y+z*z);
                if(l<0.1){continue;}
                x/=l;y/=l;z/=l;
                int level=random.Next(0,10);
                CubeGridMap.FromDirection(x,y,z,level,64,out int face,out uint cx,out uint cy,out double gu,out double gv);
                Assert.That(face,Is.InRange(0,5));
                Assert.That(cx,Is.LessThan(1u<<level));
                Assert.That(cy,Is.LessThan(1u<<level));
                Assert.That(gu,Is.InRange(0.0,64.0));
                Assert.That(gv,Is.InRange(0.0,64.0));
            }
        }
    }

    /// <summary>焼いた階層より深い Cell の問い合わせ → 祖先の確保(pin)→ 補間する供給元。</summary>
    public sealed class DeepCellStreamingTests{
        private const double Radius=1737400;

        private static List<byte[]> BakeAllFaces(int maxLevel,uint layer){
            var packs=new List<byte[]>();
            for(int face=0;face<6;face++){
                var options=new CellHeightPackBaker.Options{Layer=layer,Face=face,MaximumLevel=maxLevel,RadiusMeters=Radius,Heights=new AnalyticHeights(),Step=0.5f};
                using(var output=new MemoryStream()){CellHeightPackBaker.BakeFace(options,output);packs.Add(output.ToArray());}
            }
            return packs;
        }

        private static StreamingHost MakeHost(List<byte[]> packs,ManualClock clock,double latency){
            var memory=new MemoryByteSource();
            var source=new ImpairedByteSource(memory,clock){LatencySeconds=latency};
            var set=new PackSetCatalog();
            for(int face=0;face<6;face++){set.Add(5,face,new PackCatalog(source,new ArrayBufferPool(),memory.Add(packs[face]),packs[face].Length,clock,retrySeconds:0.01));}
            var config=new StreamingHostConfig{Catalog=set,Source=source,Clock=clock};
            config.Decoders.Add(new CellHeightGridDecoder());
            return new StreamingHost(config);
        }

        [Test]
        public void DeepCellsWaitForTheirAncestorsGridThenInterpolateTheBakedHeights(){
            List<byte[]> packs=BakeAllFaces(3,5);
            var clock=new ManualClock();
            StreamingHost host=MakeHost(packs,clock,0.005);
            var heights=new StreamedCellHeightSource(host,5,3);
            var provider=new StreamedPlanetHeightProvider(heights,12000);

            // 階層 3 を超える Cell(階層 6)。祖先が届くまで Pending。
            PlanetCellKey deep=new PlanetCellKey(2,6,new PlanetCellCoordinate(21,0),new PlanetCellCoordinate(40,0));
            var h=new double[67*67];var s=new double[67*67];
            PlanetCellHeightStatus status=heights.TryGetRingHeights(in deep,1f,h,s,out _);
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Pending));
            Assert.That(double.IsNaN(provider.SampleHeightMeters(0.3,0.4,Math.Sqrt(1-0.25),1)),Is.True,"nothing pinned yet");
            for(int frame=1;frame<500&&status==PlanetCellHeightStatus.Pending;frame++){
                heights.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);
                status=heights.TryGetRingHeights(in deep,1f,h,s,out _);
            }
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.NotProvided),"the ancestor is pinned; the height provider builds the deep cell");
            Assert.That(heights.PinnedCount,Is.EqualTo(1));

            // 深い Cell の格子点の方向で、補間した高さが解析的な高さに近い(焼いた分解能の補間誤差の範囲)。
            var builder=new PlanetCellMeshBuilder(64);
            int count=builder.RingSide*builder.RingSide;
            var x=new double[count];var y=new double[count];var z=new double[count];
            Assert.That(LogicalScalar.TryFromFloat((float)Radius,out LogicalScalar logicalRadius),Is.True);
            Assert.That(PlanetCellFrame.TryCreate(in deep,in logicalRadius,out PlanetCellFrame frame0),Is.True);
            builder.GridDirections(in frame0,Radius,x,y,z);
            var analytic=new AnalyticHeights();
            double worst=0;
            for(int index=0;index<count;index+=9){
                double got=provider.SampleHeightMeters(x[index],y[index],z[index],1);
                double expected=analytic.SampleHeightMeters(x[index],y[index],z[index],1);
                Assert.That(double.IsNaN(got),Is.False,"inside the pinned ancestor");
                worst=Math.Max(worst,Math.Abs(got-expected));
            }
            Assert.That(worst,Is.LessThan(1.0),"bilinear interpolation of the level-3 grid (meters)");
            // 別の面の方向(確保していない祖先)は NaN: 偽の高さで埋めない。
            Assert.That(double.IsNaN(provider.SampleHeightMeters(-1,0,0,1)),Is.True);
        }

        [Test]
        public void DeepCellsOnTheEdgesOfTheirAncestorAndOfTheFaceStillInterpolateTheirWholeRing(){
            List<byte[]> packs=BakeAllFaces(3,5);
            var clock=new ManualClock();
            StreamingHost host=MakeHost(packs,clock,0.0);
            var heights=new StreamedCellHeightSource(host,5,3);
            var provider=new StreamedPlanetHeightProvider(heights,12000);
            var builder=new PlanetCellMeshBuilder(64);
            int count=builder.RingSide*builder.RingSide;
            var x=new double[count];var y=new double[count];var z=new double[count];
            Assert.That(LogicalScalar.TryFromFloat((float)Radius,out LogicalScalar logicalRadius),Is.True);
            var analytic=new AnalyticHeights();
            var h=new double[67*67];var s=new double[67*67];
            // 祖先の隅・辺(面の隅・辺を含む)にある深い Cell。外周 1 周が隣の Cell・隣の面へ張り出す。
            var deepCells=new[]{
                new PlanetCellKey(2,6,new PlanetCellCoordinate(0,0),new PlanetCellCoordinate(20,0)),
                new PlanetCellKey(2,6,new PlanetCellCoordinate(63,0),new PlanetCellCoordinate(20,0)),
                new PlanetCellKey(2,6,new PlanetCellCoordinate(20,0),new PlanetCellCoordinate(0,0)),
                new PlanetCellKey(2,6,new PlanetCellCoordinate(20,0),new PlanetCellCoordinate(63,0)),
                new PlanetCellKey(2,6,new PlanetCellCoordinate(0,0),new PlanetCellCoordinate(0,0)),
                new PlanetCellKey(2,6,new PlanetCellCoordinate(63,0),new PlanetCellCoordinate(63,0)),
                new PlanetCellKey(1,6,new PlanetCellCoordinate(24,0),new PlanetCellCoordinate(40,0)),
            };
            int frame=0;
            foreach(PlanetCellKey deep in deepCells){
                PlanetCellHeightStatus status=PlanetCellHeightStatus.Pending;
                for(;frame<4000&&status==PlanetCellHeightStatus.Pending;frame++){
                    status=heights.TryGetRingHeights(in deep,1f,h,s,out _);
                    heights.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);
                }
                Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.NotProvided),deep.ToString());
                Assert.That(PlanetCellFrame.TryCreate(in deep,in logicalRadius,out PlanetCellFrame frame0),Is.True);
                builder.GridDirections(in frame0,Radius,x,y,z);
                for(int index=0;index<count;index++){
                    double got=provider.SampleHeightMeters(x[index],y[index],z[index],1);
                    Assert.That(double.IsNaN(got),Is.False,deep+" ring point "+index);
                    Assert.That(Math.Abs(got-analytic.SampleHeightMeters(x[index],y[index],z[index],1)),Is.LessThan(1.0),deep+" ring point "+index);
                }
            }
        }

        [Test]
        public void PinsExpireWhenNotUsedAndTheLimitDropsTheOldest(){
            List<byte[]> packs=BakeAllFaces(2,5);
            var clock=new ManualClock();
            StreamingHost host=MakeHost(packs,clock,0.0);
            var heights=new StreamedCellHeightSource(host,5,2){PinFrames=20,MaximumPinned=3};
            var h=new double[67*67];var s=new double[67*67];
            var deepKeys=new List<PlanetCellKey>();
            for(uint i=0;i<5;i++){deepKeys.Add(new PlanetCellKey(0,4,new PlanetCellCoordinate(i*3,0),new PlanetCellCoordinate(i*2,0)));}
            int frame=0;
            for(;frame<300;frame++){
                foreach(PlanetCellKey key in deepKeys){heights.TryGetRingHeights(in key,1f,h,s,out _);}
                heights.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);
            }
            Assert.That(heights.PinnedCount,Is.LessThanOrEqualTo(3),"limited");
            Assert.That(heights.PinnedCount,Is.GreaterThan(0));
            for(int i=0;i<30;i++,frame++){heights.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);}
            Assert.That(heights.PinnedCount,Is.EqualTo(0),"not queried for more than PinFrames frames");
            heights.Dispose();
        }

        // 焼いた階層より細かい Cell の高さは、格子点の前後で傾きが連続する(双三次)。双一次だと格子点ごとに傾きが跳び、遠くの丘の陰影が四角いモザイクになる
        // (Moon の Editor・Player で、LOLA の分解能の格子ごとの四角い明暗として見えた)。格子点では焼いた値を通る。
        [Test]
        public void HeightsFinerThanTheBakedLevelHaveNoSlopeKinksAtTheGridNodes(){
            List<byte[]> packs=BakeAllFaces(2,5);
            var clock=new ManualClock();
            StreamingHost host=MakeHost(packs,clock,0.0);
            var heights=new StreamedCellHeightSource(host,5,2);
            var provider=new StreamedPlanetHeightProvider(heights,12000);
            var h=new double[67*67];var s=new double[67*67];
            var deep=new PlanetCellKey(0,3,new PlanetCellCoordinate(2,0),new PlanetCellCoordinate(2,0));
            PlanetCellHeightStatus status=PlanetCellHeightStatus.Pending;
            for(int frame=0;frame<4000&&status==PlanetCellHeightStatus.Pending;frame++){
                status=heights.TryGetRingHeights(in deep,1f,h,s,out _);
                heights.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);
            }
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.NotProvided));
            // 階層 2 の Cell (1, 1) の中の格子点 (i, 32) を、u の向きに ±δ ずらした 2 点と、隣の格子点 3 つでの高さ。
            double Height(double gridU){
                CubeGridMap.DirectionFromCell(0,2,1,1,gridU/64.0,32.0/64.0,out double x,out double y,out double z);
                double value=provider.SampleHeightMeters(x,y,z,0);
                Assert.That(double.IsNaN(value),Is.False,"u="+gridU);
                return value;
            }
            const int node=20;
            double nodeValue=Height(node);
            double secondDifference=Math.Abs(Height(node+1)-2*nodeValue+Height(node-1));
            Assert.That(secondDifference,Is.GreaterThan(0.5),"the test only means something where the terrain curves between nodes (bilinear would kink by this much)");
            const double delta=0.01;
            double slopeBefore=(nodeValue-Height(node-delta))/delta,slopeAfter=(Height(node+delta)-nodeValue)/delta;
            Assert.That(Math.Abs(slopeAfter-slopeBefore),Is.LessThan(0.05*secondDifference),"slope jump per grid unit across the node (bilinear: the whole second difference)");
        }

        // 接地の問い合わせのように、Cell を作らずに高さを読む利用者は RequestGridAt で格子を確保し続けられる。呼ばなければ PinFrames 後に手放され、高さが読めなくなる
        // (Windows の Player の 367 fps で、Moon の周回が地形待ちのまま止まった原因。Cell を作り終えると問い合わせが止まり、確保が更新されない)。
        [Test]
        public void ReadersKeepTheGridUnderAPointPinnedWithRequestGridAt(){
            List<byte[]> packs=BakeAllFaces(2,5);
            var clock=new ManualClock();
            StreamingHost host=MakeHost(packs,clock,0.0);
            var heights=new StreamedCellHeightSource(host,5,2){PinFrames=20};
            var provider=new StreamedPlanetHeightProvider(heights,11000);
            CubeGridMap.DirectionFromCell(0,2,1,2,0.3,0.6,out double x,out double y,out double z);
            int frame=0;
            PlanetCellHeightStatus status=PlanetCellHeightStatus.Pending;
            for(;frame<300&&status!=PlanetCellHeightStatus.Ready;frame++){
                status=heights.RequestGridAt(x,y,z,1f);
                heights.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);
            }
            Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Ready),"the grid under the point arrives and is pinned");
            Assert.That(double.IsFinite(provider.SampleHeightMeters(x,y,z,0)),Is.True,"the height under the point can be read");
            for(int i=0;i<60;i++,frame++){
                Assert.That(heights.RequestGridAt(x,y,z,1f),Is.EqualTo(PlanetCellHeightStatus.Ready));
                heights.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);
            }
            Assert.That(double.IsFinite(provider.SampleHeightMeters(x,y,z,0)),Is.True,"kept while requested every frame (60 > PinFrames)");
            for(int i=0;i<30;i++,frame++){heights.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);}
            Assert.That(double.IsNaN(provider.SampleHeightMeters(x,y,z,0)),Is.True,"released once nobody asks for PinFrames frames");
            heights.Dispose();
        }
    }
}

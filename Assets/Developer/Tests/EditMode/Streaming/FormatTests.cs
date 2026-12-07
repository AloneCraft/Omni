using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;

namespace Omni.Streaming.Tests{
    public sealed class TileIdTests{
        [Test]
        public void LevelsStartWhereTheCoarserOnesEnd(){
            Assert.AreEqual(0UL,TileId.ToId(0,0,0));
            Assert.AreEqual(1UL,TileId.LevelOffset(1));
            Assert.AreEqual(5UL,TileId.LevelOffset(2));
            Assert.AreEqual(21UL,TileId.LevelOffset(3));
            var seen=new HashSet<ulong>();
            for(int level=0;level<=4;level++){
                uint side=1u<<level;
                for(uint y=0;y<side;y++){for(uint x=0;x<side;x++){
                    ulong id=TileId.ToId(level,x,y);
                    Assert.IsTrue(seen.Add(id));
                    TileId.FromId(id,out int l,out uint rx,out uint ry);
                    Assert.AreEqual((level,x,y),(l,rx,ry));
                }}
            }
            Assert.AreEqual(1+4+16+64+256,seen.Count);
            Assert.AreEqual((ulong)seen.Count-1,seen.Max());
        }

        [Test]
        public void DeepLevelsDoNotOverflow(){
            ulong id=TileId.ToId(StreamKey.MaximumLevel,(1u<<31)-1,(1u<<31)-1);
            TileId.FromId(id,out int level,out uint x,out uint y);
            Assert.AreEqual(StreamKey.MaximumLevel,level);
            Assert.AreEqual((1u<<31)-1,x);
        }
    }

    internal static class PackBuilder{
        public static byte[] Content(int seed,int size){
            var bytes=new byte[size];
            for(int i=0;i<size;i++){bytes[i]=(byte)(seed*131+i*17+3);}
            return bytes;
        }

        /// <summary>階層 0〜maxLevel の全マスを Hilbert 順に追加する。flat(x, y, level) が true のマスは同じ中身を共有する。</summary>
        public static byte[] Build(int maxLevel,Func<int,uint,uint,bool> flat=null,Func<int,uint,uint,bool> omit=null,int pageEntries=2048,bool deflate=true,uint layer=3,byte face=2,Action<PackWriterOptions> configure=null){
            var options=new PackWriterOptions{Layer=layer,Face=face,MinLevel=0,MaxLevel=(byte)maxLevel,DefaultKind=TestDecoder.KindCode,PageEntries=pageEntries,DeflateDirectories=deflate};
            options.Metadata["body"]="Moon";options.Metadata["radius"]="1737400";
            configure?.Invoke(options);
            var writer=new PackWriter(options);
            byte[] flatContent=Content(999,40);
            for(int level=0;level<=maxLevel;level++){
                ulong count=1UL<<(2*level);
                for(ulong d=0;d<count;d++){
                    SpatialOrder.InverseHilbert(level,d,out uint x,out uint y);
                    if(omit!=null&&omit(level,x,y)){continue;}
                    bool isFlat=flat!=null&&flat(level,x,y);
                    writer.AddTile(level,x,y,isFlat?flatContent:Content(level*100000+(int)(x*977+y*131),30+(int)((x+y)%20)));
                }
            }
            var output=new MemoryStream();
            writer.Finish(output);
            return output.ToArray();
        }

        public static byte[] ExpectedContent(int level,uint x,uint y,bool isFlat)=>isFlat?Content(999,40):Content(level*100000+(int)(x*977+y*131),30+(int)((x+y)%20));
    }

    public sealed class PackFormatTests{
        [Test]
        public void EveryAddedTileIsFoundWithItsContentAndOmittedOnesAreNot(){
            Func<int,uint,uint,bool> flat=(l,x,y)=>l==3&&x<4;
            Func<int,uint,uint,bool> omit=(l,x,y)=>l==3&&x==7&&y==7;
            byte[] bytes=PackBuilder.Build(3,flat,omit);
            var pack=new PackFile(bytes);
            Assert.AreEqual(3u,pack.Header.Layer);
            Assert.AreEqual((byte)2,pack.Header.Face);
            Assert.AreEqual("Moon",pack.Metadata["body"]);
            Assert.AreEqual(1737400.0,double.Parse(pack.Metadata["radius"]));
            int found=0;
            for(int level=0;level<=3;level++){
                uint side=1u<<level;
                for(uint y=0;y<side;y++){for(uint x=0;x<side;x++){
                    bool exists=pack.TryFind(level,x,y,out PackEntry entry);
                    if(level==3&&x==7&&y==7){Assert.IsFalse(exists);continue;}
                    Assert.IsTrue(exists,level+"/"+x+"/"+y);found++;
                    byte[] expected=PackBuilder.ExpectedContent(level,x,y,flat(level,x,y));
                    CollectionAssert.AreEqual(expected,pack.Content(entry).ToArray());
                    Assert.AreEqual(ContentId.Compute(expected),entry.Content);
                    Assert.AreEqual(TestDecoder.KindCode,entry.Kind);
                }}
            }
            Assert.AreEqual((ulong)found,pack.Header.TileCount);
            Assert.IsFalse(pack.TryFind(4,0,0,out _),"beyond the pack's range");
        }

        [Test]
        public void IdenticalContentIsStoredOnceAndAdjacentRunsShareOneEntry(){
            // 階層 3 の Hilbert 順の先頭 16 マス(= 左下 4×4 の塊)を同じ中身にする。
            var firstSixteen=new HashSet<(uint,uint)>();
            for(ulong d=0;d<16;d++){SpatialOrder.InverseHilbert(3,d,out uint x,out uint y);firstSixteen.Add((x,y));}
            byte[] bytes=PackBuilder.Build(3,(l,x,y)=>l==3&&firstSixteen.Contains((x,y)));
            var pack=new PackFile(bytes);
            Assert.AreEqual(85UL,pack.Header.TileCount);
            Assert.AreEqual(85UL-15,pack.Header.EntryCount,"16 tiles collapse into one entry");
            Assert.AreEqual(85UL-15,pack.Header.ContentCount);
            pack.TryFind(3,0,0,out PackEntry first);
            Assert.AreEqual(16u,first.RunLength);
        }

        [Test]
        public void NonAdjacentIdenticalContentIsStoredOnceButKeepsSeparateEntries(){
            byte[] bytes=PackBuilder.Build(3,(l,x,y)=>l==3&&(x==0&&y==0||x==7&&y==0));
            var pack=new PackFile(bytes);
            pack.TryFind(3,0,0,out PackEntry a);
            pack.TryFind(3,7,0,out PackEntry b);
            Assert.AreEqual(a.Offset,b.Offset);
            Assert.AreEqual(a.Content,b.Content);
            Assert.AreEqual(85UL,pack.Header.EntryCount);
            Assert.AreEqual(84UL,pack.Header.ContentCount);
        }

        [Test]
        public void WritingIsDeterministic(){
            CollectionAssert.AreEqual(PackBuilder.Build(3),PackBuilder.Build(3));
        }

        [Test]
        public void UncompressedDirectoriesWorkToo(){
            var pack=new PackFile(PackBuilder.Build(3,pageEntries:8,deflate:false));
            Assert.IsFalse(pack.Header.DirectoriesDeflated);
            for(uint x=0;x<8;x++){Assert.IsTrue(pack.TryFind(3,x,3,out _));}
        }

        [Test]
        public void RootDirectoryStaysInsideTheFirstBlockByGrowingPages(){
            // 1 項目 1 ページを望んでも、根の目録+付随情報が先頭 16 KiB に収まるようページを大きくする。
            byte[] bytes=PackBuilder.Build(5,pageEntries:1);
            var pack=new PackFile(bytes);
            Assert.LessOrEqual(pack.Header.RootOffset+pack.Header.RootLength+pack.Header.MetadataLength,(ulong)PackHeader.FirstBlockSize);
            Assert.Greater(pack.Header.PageEntries,1u);
            for(uint y=0;y<32;y++){for(uint x=0;x<32;x++){Assert.IsTrue(pack.TryFind(5,x,y,out _));}}
        }

        [Test]
        public void OrderingAndRangeViolationsAreRejected(){
            var options=new PackWriterOptions{MinLevel=1,MaxLevel=2};
            var writer=new PackWriter(options);
            byte[] c={1,2,3};
            Assert.Throws<ArgumentOutOfRangeException>(()=>writer.AddTile(0,0,0,c));
            Assert.Throws<ArgumentOutOfRangeException>(()=>writer.AddTile(3,0,0,c));
            Assert.Throws<ArgumentException>(()=>writer.AddTile(2,0,0,ReadOnlySpan<byte>.Empty));
            writer.AddTile(2,1,1,c);
            Assert.Throws<ArgumentException>(()=>writer.AddTile(2,1,1,c),"same id twice");
            SpatialOrder.InverseHilbert(2,0,out uint x,out uint y);
            Assert.Throws<ArgumentException>(()=>writer.AddTile(2,x,y,c),"descending");
            Assert.Throws<ArgumentException>(()=>new PackWriter(new PackWriterOptions{MinLevel=3,MaxLevel=1}));
            var bad=new PackWriterOptions();bad.Metadata["a\tb"]="x";
            Assert.Throws<ArgumentException>(()=>new PackWriter(bad));
        }

        [Test]
        public void CorruptHeadersAndPagesAreRejected(){
            byte[] good=PackBuilder.Build(3);
            var mutated=(byte[])good.Clone();mutated[0]=(byte)'X';
            Assert.Throws<PackFormatException>(()=>PackHeader.Parse(mutated));
            mutated=(byte[])good.Clone();mutated[24]^=1;
            Assert.Throws<PackFormatException>(()=>PackHeader.Parse(mutated),"header CRC");
            Assert.Throws<PackFormatException>(()=>PackHeader.Parse(good.AsSpan(0,64)));

            // 上位の版 / 知らない必須機能は拒否する。
            mutated=(byte[])good.Clone();
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(mutated.AsSpan(4),2);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(mutated.AsSpan(120),Crc32.Compute(mutated.AsSpan(0,120)));
            var ex=Assert.Throws<PackFormatException>(()=>PackHeader.Parse(mutated));
            StringAssert.Contains("version",ex.Message);
            mutated=(byte[])good.Clone();
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(mutated.AsSpan(8),PackHeader.FlagDirectoriesDeflated|0x00010000u);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(mutated.AsSpan(120),Crc32.Compute(mutated.AsSpan(0,120)));
            ex=Assert.Throws<PackFormatException>(()=>PackHeader.Parse(mutated));
            StringAssert.Contains("features",ex.Message);
            // 知らない任意の機能(下位 16 bit)は読める。
            mutated=(byte[])good.Clone();
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(mutated.AsSpan(8),PackHeader.FlagDirectoriesDeflated|0x0000FFFEu);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(mutated.AsSpan(120),Crc32.Compute(mutated.AsSpan(0,120)));
            Assert.DoesNotThrow(()=>PackHeader.Parse(mutated));

            // ページの破損は CRC で検出する。
            PackHeader header=PackHeader.Parse(good);
            mutated=(byte[])good.Clone();
            mutated[(int)header.LeavesOffset+3]^=0x40;
            var pack=new PackFile(mutated);
            Assert.Throws<PackFormatException>(()=>pack.TryFind(2,1,1,out _));
            Assert.Throws<PackFormatException>(()=>new PackFile(good.AsSpan(0,(int)header.LeavesOffset+2).ToArray()));
        }

        [Test]
        public void EmptyPackIsValid(){
            var writer=new PackWriter(new PackWriterOptions{MinLevel=0,MaxLevel=2,Layer=5});
            var output=new MemoryStream();
            PackWriteResult result=writer.Finish(output);
            Assert.AreEqual(0UL,result.EntryCount);
            var pack=new PackFile(output.ToArray());
            Assert.IsFalse(pack.TryFind(1,0,0,out _));
        }
    }

    public sealed class PackCatalogTests{
        private static (TestWorld world,PackCatalog catalog,byte[] bytes) Setup(int maxLevel,double latency=0.0,long knownLength=-2,Action<PackWriterOptions> configure=null,int maximumCachedPages=64,int pageEntries=2048){
            byte[] bytes=PackBuilder.Build(maxLevel,pageEntries:pageEntries,configure:configure);
            var world=new TestWorld(0,1,latency:latency);
            int container=world.Memory.Add(bytes);
            var catalog=new PackCatalog(world.Source,new ArrayBufferPool(),container,knownLength==-2?bytes.Length:knownLength,world.Clock,maximumCachedPages:maximumCachedPages,retrySeconds:0.01);
            return (world,catalog,bytes);
        }

        private static StreamingHost HostFor(TestWorld world,ICatalog catalog,StreamingOptions options=null){
            var config=new StreamingHostConfig{Catalog=catalog,Source=world.Source,Clock=world.Clock,Options=options};
            config.Decoders.Add(world.Decoder);
            return new StreamingHost(config);
        }

        private static StreamKey KeyOf(int level,uint x,uint y)=>new StreamKey(3,2,level,x,y);

        [Test]
        public void KeysResolveThroughTheHostWithFewRequests(){
            (TestWorld world,PackCatalog catalog,byte[] bytes)=Setup(4);
            StreamingHost host=HostFor(world,catalog);
            var keys=new List<StreamKey>();
            for(uint y=0;y<16;y++){for(uint x=0;x<16;x++){keys.Add(KeyOf(4,x,y));}}
            Wanting.Set(host.CreateInterest(),keys);
            for(int i=0;i<200&&keys.Any(k=>host.GetState(k)!=PayloadState.Resident);i++){host.Tick(FrameBudget.Unlimited);world.Clock.AdvanceMilliseconds(1);}
            foreach(StreamKey key in keys){
                Assert.AreEqual(PayloadState.Resident,host.GetState(key),key.ToString());
                host.TryAcquire(key,out PayloadLease lease);
                using(lease){CollectionAssert.AreEqual(PackBuilder.ExpectedContent(4,key.X,key.Y,false),((TestPayload)lease.Payload).Bytes);}
            }
            // 先頭の1回 + 葉のページ 1 回 + 隣り合う中身をまとめた取得。バラバラに 256 回にはならない。
            Assert.Less(world.Source.Log.Count,12,string.Join(" ",world.Source.Log));
            Assert.AreEqual(PackCatalog.InitState.Ready,catalog.State);
            Assert.AreEqual("Moon",catalog.Metadata["body"]);
        }

        [Test]
        public void StartsWithOneRequestWhenTheLengthIsKnownAndThreeOtherwise(){
            (TestWorld world,PackCatalog catalog,byte[] bytes)=Setup(3);
            catalog.Lookup(KeyOf(0,0,0),out _);
            for(int i=0;i<5;i++){catalog.Pump();world.Clock.AdvanceMilliseconds(1);}
            Assert.AreEqual(PackCatalog.InitState.Ready,catalog.State);
            Assert.AreEqual(1,world.Source.Log.Count,"header, root and metadata in one block");

            (TestWorld world2,PackCatalog catalog2,byte[] bytes2)=Setup(3,knownLength:-1);
            catalog2.Lookup(KeyOf(0,0,0),out _);
            for(int i=0;i<10;i++){catalog2.Pump();world2.Clock.AdvanceMilliseconds(1);}
            Assert.AreEqual(PackCatalog.InitState.Ready,catalog2.State);
            Assert.AreEqual(3,world2.Source.Log.Count,"header, then root, then metadata");
            Assert.AreEqual(CatalogLookup.Pending,catalog2.Lookup(KeyOf(3,3,3),out _),"the page is not loaded yet");
        }

        [Test]
        public void KeysOutsideThePackAreAbsent(){
            (TestWorld world,PackCatalog catalog,byte[] bytes)=Setup(3);
            catalog.Lookup(KeyOf(0,0,0),out _);
            for(int i=0;i<5;i++){catalog.Pump();world.Clock.AdvanceMilliseconds(1);}
            Assert.AreEqual(CatalogLookup.Absent,catalog.Lookup(new StreamKey(4,2,2,0,0),out _),"other layer");
            Assert.AreEqual(CatalogLookup.Absent,catalog.Lookup(new StreamKey(3,1,2,0,0),out _),"other face");
            Assert.AreEqual(CatalogLookup.Absent,catalog.Lookup(KeyOf(4,0,0),out _),"deeper than the pack");
        }

        [Test]
        public void OmittedTilesAreAbsentNotFailures(){
            byte[] bytes=PackBuilder.Build(3,omit:(l,x,y)=>l==3&&x>=4);
            var world=new TestWorld(0,1);
            var catalog=new PackCatalog(world.Source,new ArrayBufferPool(),world.Memory.Add(bytes),bytes.Length,world.Clock);
            StreamingHost host=HostFor(world,catalog);
            Wanting.Set(host.CreateInterest(),new[]{KeyOf(3,1,1),KeyOf(3,5,5)});
            for(int i=0;i<30;i++){host.Tick(FrameBudget.Unlimited);world.Clock.AdvanceMilliseconds(1);}
            Assert.AreEqual(PayloadState.Resident,host.GetState(KeyOf(3,1,1)));
            Assert.AreEqual(PayloadState.Absent,host.GetState(KeyOf(3,5,5)));
        }

        [Test]
        public void PagesAreFetchedLazilyAndEvictedFromTheCatalogCache(){
            (TestWorld world,PackCatalog catalog,byte[] bytes)=Setup(5,maximumCachedPages:1,pageEntries:64);
            PackHeader header=PackHeader.Parse(bytes);
            Assert.Greater(header.EntryCount/header.PageEntries,3UL);
            StreamingHost host=HostFor(world,catalog);
            IInterestWriter writer=host.CreateInterest();
            // 離れた場所を順に引く: ページは1枚しか保持しないが、どれも引ける。
            var probes=new[]{KeyOf(5,0,0),KeyOf(5,31,31),KeyOf(5,0,31),KeyOf(5,31,0)};
            foreach(StreamKey probe in probes){
                Wanting.Set(writer,new[]{probe});
                for(int i=0;i<60&&host.GetState(probe)!=PayloadState.Resident;i++){host.Tick(FrameBudget.Unlimited);world.Clock.AdvanceMilliseconds(1);}
                Assert.AreEqual(PayloadState.Resident,host.GetState(probe),probe.ToString());
            }
            Assert.LessOrEqual(catalog.CachedPages,1);
            Assert.GreaterOrEqual(catalog.PageFetches,3);
        }

        [Test]
        public void InitializationRetriesAfterFailuresAndThenGivesUp(){
            (TestWorld world,PackCatalog catalog,byte[] bytes)=Setup(3);
            world.Source.FailNext(2);
            catalog.Lookup(KeyOf(0,0,0),out _);
            for(int i=0;i<400&&catalog.State!=PackCatalog.InitState.Ready;i++){catalog.Pump();world.Clock.AdvanceMilliseconds(5);}
            Assert.AreEqual(PackCatalog.InitState.Ready,catalog.State);

            (TestWorld world2,PackCatalog catalog2,byte[] bytes2)=Setup(3);
            world2.Source.FailNext(1000);
            catalog2.Lookup(KeyOf(0,0,0),out _);
            for(int i=0;i<400;i++){catalog2.Pump();world2.Clock.AdvanceMilliseconds(5);}
            Assert.AreEqual(PackCatalog.InitState.Failed,catalog2.State);
            Assert.AreEqual(CatalogLookup.Unavailable,catalog2.Lookup(KeyOf(0,0,0),out _));
        }

        [Test]
        public void InitializationRecoversAfterTheCooldownWhenTheNetworkComesBack(){
            byte[] bytes=PackBuilder.Build(3);
            var world=new TestWorld(0,1);
            var catalog=new PackCatalog(world.Source,new ArrayBufferPool(),world.Memory.Add(bytes),bytes.Length,world.Clock,maximumAttempts:2,retrySeconds:0.01,failedCooldownSeconds:5.0);
            world.Source.FailNext(1000);
            catalog.Lookup(KeyOf(0,0,0),out _);
            for(int i=0;i<100;i++){catalog.Pump();world.Clock.AdvanceMilliseconds(5);}
            Assert.AreEqual(PackCatalog.InitState.Failed,catalog.State);
            world.Source.FailNext(0);
            world.Clock.AdvanceSeconds(1.0);
            Assert.AreEqual(CatalogLookup.Unavailable,catalog.Lookup(KeyOf(0,0,0),out _),"still cooling down");
            Assert.AreEqual(PackCatalog.InitState.Failed,catalog.State);
            world.Clock.AdvanceSeconds(5.0);
            Assert.AreEqual(CatalogLookup.Pending,catalog.Lookup(KeyOf(0,0,0),out _),"restarted");
            for(int i=0;i<10;i++){catalog.Pump();world.Clock.AdvanceMilliseconds(5);}
            Assert.AreEqual(PackCatalog.InitState.Ready,catalog.State);
            Assert.IsNull(catalog.Error);
        }

        [Test]
        public void CorruptPacksFailInitializationWithoutRetrying(){
            byte[] bytes=PackBuilder.Build(2);
            bytes[1]=(byte)'Z';
            var world=new TestWorld(0,1);
            var catalog=new PackCatalog(world.Source,new ArrayBufferPool(),world.Memory.Add(bytes),bytes.Length,world.Clock);
            catalog.Lookup(KeyOf(0,0,0),out _);
            for(int i=0;i<5;i++){catalog.Pump();world.Clock.AdvanceMilliseconds(1);}
            Assert.AreEqual(PackCatalog.InitState.Failed,catalog.State);
            StringAssert.Contains("OTPK",catalog.Error);
            Assert.AreEqual(1,world.Source.Log.Count);
            world.Clock.AdvanceSeconds(3600);
            catalog.Lookup(KeyOf(0,0,0),out _);
            for(int i=0;i<5;i++){catalog.Pump();world.Clock.AdvanceMilliseconds(1);}
            Assert.AreEqual(1,world.Source.Log.Count,"a malformed pack is not fetched again");
        }

        [Test]
        public void ShardsRouteByLayerAndFace(){
            byte[] face0=PackBuilder.Build(2,face:0);
            byte[] face1=PackBuilder.Build(2,face:1);
            var world=new TestWorld(0,1);
            var set=new PackSetCatalog();
            set.Add(3,0,new PackCatalog(world.Source,new ArrayBufferPool(),world.Memory.Add(face0),face0.Length,world.Clock));
            set.Add(3,1,new PackCatalog(world.Source,new ArrayBufferPool(),world.Memory.Add(face1),face1.Length,world.Clock));
            StreamingHost host=HostFor(world,set);
            var a=new StreamKey(3,0,2,1,1);var b=new StreamKey(3,1,2,1,1);var missing=new StreamKey(3,2,2,1,1);var otherLayer=new StreamKey(9,0,2,1,1);
            Wanting.Set(host.CreateInterest(),new[]{a,b,missing,otherLayer});
            for(int i=0;i<40;i++){host.Tick(FrameBudget.Unlimited);world.Clock.AdvanceMilliseconds(1);}
            Assert.AreEqual(PayloadState.Resident,host.GetState(a));
            Assert.AreEqual(PayloadState.Resident,host.GetState(b));
            Assert.AreEqual(PayloadState.Unavailable,host.GetState(missing),"no shard for face 2");
            Assert.AreEqual(PayloadState.Unavailable,host.GetState(otherLayer));
        }

        [Test]
        public void EndToEndUnderNetworkConditionsYieldsTheSameContents(){
            string Run(double latency,double bandwidth,double failure,int seed){
                byte[] bytes=PackBuilder.Build(4,pageEntries:50);
                var world=new TestWorld(0,1,latency:latency,bytesPerSecond:bandwidth,seed:seed);
                world.Source.FailureRate=failure;
                var catalog=new PackCatalog(world.Source,new ArrayBufferPool(),world.Memory.Add(bytes),bytes.Length,world.Clock,maximumAttempts:50,retrySeconds:0.001);
                StreamingHost host=HostFor(world,catalog,new StreamingOptions{MaximumRetries=50,RetryInitialSeconds=0.001,RetryMaximumSeconds=0.01});
                var keys=new List<StreamKey>();
                for(uint y=0;y<16;y++){for(uint x=0;x<16;x++){keys.Add(KeyOf(4,x,y));}}
                Wanting.Set(host.CreateInterest(),keys);
                for(int i=0;i<30000&&keys.Any(k=>host.GetState(k)!=PayloadState.Resident);i++){host.Tick(FrameBudget.Unlimited);world.Clock.AdvanceMilliseconds(1);}
                Assert.IsTrue(keys.All(k=>host.GetState(k)==PayloadState.Resident));
                return string.Join("|",keys.Select(k=>{host.TryAcquire(k,out PayloadLease lease);using(lease){return ContentId.Compute(((TestPayload)lease.Payload).Bytes).ToString();}}));
            }
            string baseline=Run(0,0,0,1);
            Assert.AreEqual(baseline,Run(0.03,300000,0.2,2));
            Assert.AreEqual(baseline,Run(0.1,100000,0.4,3));
        }
    }
}

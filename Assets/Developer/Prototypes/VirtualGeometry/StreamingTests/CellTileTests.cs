using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;
using UnityEngine;
using VirtualGeometry.World;
using LogicalScalar=Omni.Logical.Scalar;

namespace VirtualGeometry.Streaming.Tests{
    public sealed class CubeCellDirectionTests{
        [Test]
        public void DirectionFromCellInvertsTheGridMapping(){
            var random=new System.Random(9);
            for(int n=0;n<500;n++){
                int face=random.Next(0,6),level=random.Next(0,9);
                uint cx=(uint)random.Next(0,1<<level),cy=(uint)random.Next(0,1<<level);
                double u=random.NextDouble(),v=random.NextDouble();
                CubeGridMap.DirectionFromCell(face,level,cx,cy,u,v,out double x,out double y,out double z);
                Assert.That(Math.Sqrt(x*x+y*y+z*z),Is.EqualTo(1).Within(1e-12));
                Assert.That(CubeGridMap.TryExtendedGrid(x,y,z,face,level,64,out double gu,out double gv),Is.True);
                Assert.That(gu,Is.EqualTo((cx+u)*64).Within(1e-6));
                Assert.That(gv,Is.EqualTo((cy+v)*64).Within(1e-6));
            }
        }

        [Test]
        public void TheTileBakersPixelDirectionsAreTheMeshGridDirections(){
            // 色のタイルの画素(DirectionFromCell)は、メッシュの頂点(格子の点の方向 = 頂点の UV が指す点)と同じ向きでなければ、タイルが別の場所の色になる。
            var builder=new PlanetCellMeshBuilder(64);
            int count=builder.RingSide*builder.RingSide;
            var x=new double[count];var y=new double[count];var z=new double[count];
            Assert.That(LogicalScalar.TryFromFloat(1737400f,out LogicalScalar logicalRadius),Is.True);
            for(int face=0;face<CubeSphere.FaceCount;face++){
                for(int level=0;level<=2;level++){
                    for(uint cy=0;cy<(1u<<level);cy++){
                        for(uint cx=0;cx<(1u<<level);cx++){
                            var key=new PlanetCellKey(face,level,new PlanetCellCoordinate(cx,0),new PlanetCellCoordinate(cy,0));
                            Assert.That(PlanetCellFrame.TryCreate(in key,in logicalRadius,out PlanetCellFrame frame),Is.True);
                            builder.GridDirections(in frame,1737400.0,x,y,z);
                            foreach(int i in new[]{0,13,32,64}){
                                foreach(int j in new[]{0,7,32,64}){
                                    int index=(j+1)*builder.RingSide+(i+1);
                                    CubeGridMap.DirectionFromCell(face,level,cx,cy,i/64.0,j/64.0,out double dx,out double dy,out double dz);
                                    double dot=x[index]*dx+y[index]*dy+z[index]*dz;
                                    Assert.That(dot,Is.GreaterThan(1-1e-9),"face "+face+" level "+level+" cell "+cx+","+cy+" grid "+i+","+j);
                                }
                            }
                        }
                    }
                }
            }
        }

        [Test]
        public void CellCornersAndNeighborsLineUp(){
            // 隣り合う Cell の境界の点は、どちらから見ても同じ方向。
            CubeGridMap.DirectionFromCell(2,3,4,5,1.0,0.5,out double ax,out double ay,out double az);
            CubeGridMap.DirectionFromCell(2,3,5,5,0.0,0.5,out double bx,out double by,out double bz);
            Assert.That(ax,Is.EqualTo(bx).Within(1e-12));Assert.That(ay,Is.EqualTo(by).Within(1e-12));Assert.That(az,Is.EqualTo(bz).Within(1e-12));
        }
    }

    public sealed class CellTileCacheTests{
        private CellTileCache cache;

        [TearDown]
        public void TearDown(){this.cache?.Dispose();this.cache=null;}

        private static ImageTile Tile(int size,byte grey,ImageTileFormat format=ImageTileFormat.Rgba32){
            var rgba=new byte[size*size*4];
            for(int i=0;i<rgba.Length;i+=4){rgba[i]=rgba[i+1]=rgba[i+2]=grey;rgba[i+3]=255;}
            return format==ImageTileFormat.Rgba32?new ImageTile(size,size,format,rgba):new ImageTile(size,size,format,Bc1.EncodeImage(rgba,size,size));
        }

        [Test]
        public void TilesLandInSlicesAndAreFoundAgain(){
            this.cache=new CellTileCache(4,8);
            var a=new StreamKey(2,0,1,0,0);var b=new StreamKey(2,0,1,1,0);
            int sa=this.cache.Store(in a,Tile(8,50),1),sb=this.cache.Store(in b,Tile(8,200),1);
            Assert.That(sa,Is.GreaterThanOrEqualTo(0));Assert.That(sb,Is.GreaterThanOrEqualTo(0));Assert.That(sa,Is.Not.EqualTo(sb));
            Assert.That(this.cache.TryGetSlice(in a,2,out _),Is.False,"a slice is not handed out before Apply: its GPU content is still empty (a black cell for one frame)");
            Assert.That(this.cache.IsUploaded(sa),Is.False);
            this.cache.Apply();
            Assert.That(this.cache.IsUploaded(sa),Is.True);
            Assert.That(this.cache.TryGetSlice(in a,2,out int found),Is.True);Assert.That(found,Is.EqualTo(sa));
            Assert.That(this.cache.Store(in a,Tile(8,50),3),Is.EqualTo(sa),"the same key reuses its slice");
            Assert.That(this.cache.Uploads,Is.EqualTo(2));
            Assert.That(this.cache.Texture.depth,Is.EqualTo(4));
            Assert.That(this.cache.Texture.width,Is.EqualTo(8));
            this.cache.Apply();
        }

        [Test]
        public void WrongSizedOrMissingTilesAreRejected(){
            this.cache=new CellTileCache(2,8);
            var a=new StreamKey(2,0,1,0,0);
            Assert.That(this.cache.Store(in a,Tile(12,10),1),Is.EqualTo(-1));
            Assert.That(this.cache.Store(in a,null,1),Is.EqualTo(-1));
            Assert.That(this.cache.Rejected,Is.EqualTo(2));
            Assert.That(this.cache.Count,Is.EqualTo(0));
        }

        [Test]
        public void OldestUnusedSliceIsReusedAndSlicesUsedThisFrameAreProtected(){
            this.cache=new CellTileCache(2,8);
            var a=new StreamKey(2,0,1,0,0);var b=new StreamKey(2,0,1,1,0);var c=new StreamKey(2,0,1,0,1);
            this.cache.Store(in a,Tile(8,1),1);
            this.cache.Store(in b,Tile(8,2),2);
            this.cache.Apply();
            int sb;this.cache.TryGetSlice(in b,2,out sb);
            // frame 3: a は frame 1 から使われていない → a の slice を c が使う。
            int sc=this.cache.Store(in c,Tile(8,3),3);
            Assert.That(sc,Is.GreaterThanOrEqualTo(0));
            this.cache.Apply();
            Assert.That(this.cache.TryGetSlice(in a,3,out _),Is.False,"evicted");
            Assert.That(this.cache.TryGetSlice(in b,3,out _),Is.True);
            Assert.That(this.cache.Evictions,Is.EqualTo(1));
            // 同じ frame 3 に使った b と c は守られる: 新しいタイルは置けない。
            var d=new StreamKey(2,0,1,1,1);
            Assert.That(this.cache.Store(in d,Tile(8,4),3),Is.EqualTo(-1));
            Assert.That(this.cache.Rejected,Is.EqualTo(1));
            // 次の frame なら置ける。
            Assert.That(this.cache.Store(in d,Tile(8,4),4),Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void Bc1AndRgbaTilesBothFit(){
            this.cache=new CellTileCache(2,8,allowBc1:true);
            var a=new StreamKey(2,0,1,0,0);var b=new StreamKey(2,0,1,1,0);
            Assert.That(this.cache.Store(in a,Tile(8,100,ImageTileFormat.Bc1),1),Is.GreaterThanOrEqualTo(0));
            Assert.That(this.cache.Store(in b,Tile(8,100,ImageTileFormat.Rgba32),1),Is.GreaterThanOrEqualTo(0));
            var plain=new CellTileCache(1,8,allowBc1:false);
            try{
                Assert.That(plain.IsBc1,Is.False);
                Assert.That(plain.Store(in a,Tile(8,100,ImageTileFormat.Bc1),1),Is.GreaterThanOrEqualTo(0),"decoded to RGBA32 for GPUs without BC1");
            }finally{plain.Dispose();}
        }

        [Test]
        public void InvalidSizesAreRejected(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new CellTileCache(0,8));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new CellTileCache(2,6));
        }

        [Test]
        public void RequiredReservationKeepsFreeSlicesForTilesThatHaveNotArrived(){
            this.cache=new CellTileCache(2,8);
            var a=new StreamKey(2,0,1,0,0);var b=new StreamKey(2,0,1,1,0);
            Assert.That(this.cache.TryReserveRequired(new HashSet<StreamKey>{a,b},10),Is.True);
            Assert.That(this.cache.CanStorePrediction(10),Is.False,"far prefetch cannot consume the reserved free slices");
            int slice=this.cache.Store(in a,Tile(8,1),10);
            Assert.That(this.cache.TryGetSlice(in a,10,out _),Is.False,"required data still waits for GPU upload");
            this.cache.Apply();Assert.That(this.cache.TryGetSlice(in a,10,out _),Is.True);Assert.That(this.cache.IsUploaded(slice),Is.True);
        }

        [Test]
        public void RequiredTilesSurviveOptionalEvictionAndBecomeReclaimableOnCancel(){
            this.cache=new CellTileCache(2,8);
            var a=new StreamKey(2,0,1,0,0);var b=new StreamKey(2,0,1,1,0);var c=new StreamKey(2,0,1,0,1);
            this.cache.Store(in a,Tile(8,1),1);this.cache.Store(in b,Tile(8,2),1);this.cache.Apply();
            Assert.That(this.cache.TryReserveRequired(new HashSet<StreamKey>{a,b},10),Is.True);
            Assert.That(this.cache.ReleaseUnusedPrediction(in a,10),Is.False);Assert.That(this.cache.CanStorePrediction(10),Is.False);
            Assert.That(this.cache.Store(in c,Tile(8,3),10),Is.EqualTo(-1));
            this.cache.CancelRequiredReservation();Assert.That(this.cache.Store(in c,Tile(8,3),10),Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void FailedColorAdmissionKeepsThePreviousReservationAndProtectsPendingUploads(){
            this.cache=new CellTileCache(2,8);
            var a=new StreamKey(2,0,1,0,0);var b=new StreamKey(2,0,1,1,0);var c=new StreamKey(2,0,1,0,1);
            this.cache.Store(in a,Tile(8,1),1);this.cache.Apply();
            Assert.That(this.cache.TryReserveRequired(new HashSet<StreamKey>{a},10),Is.True);
            this.cache.Store(in b,Tile(8,2),10);
            Assert.That(this.cache.TryReserveRequired(new HashSet<StreamKey>{a,c},10),Is.False);
            Assert.That(this.cache.RequiredReservationTemporarilyBlocked,Is.True);
            Assert.That(this.cache.ReleaseUnusedPrediction(in a,20),Is.False,"failed admission must not replace the existing reservation");
            this.cache.Apply();Assert.That(this.cache.TryReserveRequired(new HashSet<StreamKey>{a,c},20),Is.True);
        }
    }

    public sealed class CellAlbedoStreamingTests{
        private const double Radius=1737400;
        private const int Size=16,Border=4;

        // 方向だけで決まる決定的な色(滑らか)。
        private static void Colors(double x,double y,double z,out byte r,out byte g,out byte b){
            r=(byte)Mathf.Clamp(128+110*(float)Math.Sin(3*x+y),0,255);
            g=(byte)Mathf.Clamp(128+110*(float)Math.Cos(2*y-z),0,255);
            b=(byte)Mathf.Clamp(128+110*(float)Math.Sin(2*z+x),0,255);
        }

        private static byte[] Bake(int face,int maxLevel){
            var options=new CellAlbedoPackBaker.Options{Layer=2,Face=face,MaximumLevel=maxLevel,Size=Size,Border=Border,Sampler=Colors};
            using(var stream=new MemoryStream()){CellAlbedoPackBaker.BakeFace(options,stream);return stream.ToArray();}
        }

        private sealed class Rig:IDisposable{
            public readonly ManualClock Clock=new ManualClock();
            public StreamingHost Host;
            public CellTileCache Cache;
            public StreamedCellTileSource Tiles;
            public readonly List<byte[]> Packs=new List<byte[]>();

            public Rig(int maxLevel,double latency=0.0,int streamLevel=-1){
                var memory=new MemoryByteSource();
                var source=new ImpairedByteSource(memory,this.Clock){LatencySeconds=latency};
                var set=new PackSetCatalog();
                for(int face=0;face<6;face++){
                    byte[] pack=Bake(face,maxLevel);this.Packs.Add(pack);
                    set.Add(2,face,new PackCatalog(source,new ArrayBufferPool(),memory.Add(pack),pack.Length,this.Clock,retrySeconds:0.01));
                }
                var config=new StreamingHostConfig{Catalog=set,Source=source,Clock=this.Clock};
                config.Decoders.Add(new ImageTileDecoder());
                this.Host=new StreamingHost(config);
                this.Cache=new CellTileCache(64,Size+2*Border);
                this.Tiles=new StreamedCellTileSource(this.Host,2,streamLevel>=0?streamLevel:maxLevel,this.Cache,Border);
            }

            public void Frames(int from,int count){
                for(int i=0;i<count;i++){
                    this.Tiles.PublishInterest(from+i);this.Host.Tick(FrameBudget.Unlimited);this.Clock.AdvanceMilliseconds(2);
                }
            }

            public void Dispose(){this.Tiles.Dispose();this.Cache.Dispose();}
        }

        private static PlanetCellKey KeyOf(int face,int level,uint x,uint y)=>new PlanetCellKey(face,level,new PlanetCellCoordinate(x,0),new PlanetCellCoordinate(y,0));

        [Test]
        public void ALevelSamplerIsAskedOncePerLevelAndStandsInForTheSampler(){
            var levels=new List<int>();
            var options=new CellAlbedoPackBaker.Options{Layer=2,Face=0,MaximumLevel=2,Size=Size,Border=Border,LevelSampler=level=>{levels.Add(level);return Colors;}};
            using(var stream=new MemoryStream()){CellAlbedoPackBaker.BakeFace(options,stream);}
            CollectionAssert.AreEqual(new[]{0,1,2},levels);
            var none=new CellAlbedoPackBaker.Options{Layer=2,Face=0,MaximumLevel=0,Size=Size,Border=Border};
            Assert.Throws<ArgumentException>(()=>CellAlbedoPackBaker.BakeFace(none,new MemoryStream()),"Sampler も LevelSampler も無い");
        }

        [Test]
        public void BakedTilesHaveTheRightShapeAndMatchTheSampler(){
            byte[] bytes=Bake(1,2);
            var pack=new PackFile(bytes);
            Assert.That(pack.Metadata["format"],Is.EqualTo("cell-albedo"));
            Assert.That(pack.Metadata["tile"],Is.EqualTo((Size+2*Border).ToString()));
            Assert.That(pack.Header.TileCount,Is.EqualTo(1UL+4+16));
            Assert.That(pack.TryFind(2,1,3,out PackEntry entry),Is.True);
            Assert.That(entry.Kind,Is.EqualTo(ImageTileCodec.Kind));
            ImageTile tile=ImageTileCodec.Decode(pack.Content(in entry));
            Assert.That(tile.Width,Is.EqualTo(Size+2*Border));
            Assert.That(tile.Format,Is.EqualTo(ImageTileFormat.Bc1));
            byte[] rgba=tile.ToRgba32();
            int full=tile.Width;
            double worst=0;
            for(int j=0;j<full;j+=3){for(int i=0;i<full;i+=3){
                double u=(i-Border+0.5)/Size,v=(j-Border+0.5)/Size;
                CubeGridMap.DirectionFromCell(1,2,1,3,u,v,out double x,out double y,out double z);
                Colors(x,y,z,out byte r,out byte g,out byte b);
                int index=(j*full+i)*4;
                worst=Math.Max(worst,Math.Max(Math.Abs(rgba[index]-r),Math.Max(Math.Abs(rgba[index+1]-g),Math.Abs(rgba[index+2]-b))));
            }}
            Assert.That(worst,Is.LessThan(40),"BC1 error on smooth colors (0..255)");
        }

        [Test]
        public void TheBorderHoldsTheNeighborsColorSoCellsMeetWithoutASeam(){
            var pack=new PackFile(Bake(0,2));
            pack.TryFind(2,1,1,out PackEntry left);pack.TryFind(2,2,1,out PackEntry right);
            byte[] a=ImageTileCodec.Decode(pack.Content(in left)).ToRgba32(),b=ImageTileCodec.Decode(pack.Content(in right)).ToRgba32();
            int full=Size+2*Border;
            // 左の Cell の最後の内側の画素の右(余白)と、右の Cell の最初の内側の画素は、同じ点の色。
            int j=full/2;
            for(int k=0;k<Border;k++){
                int ia=(j*full+(Border+Size+k))*4,ib=(j*full+(Border+k))*4;
                for(int c=0;c<3;c++){Assert.That(Math.Abs(a[ia+c]-b[ib+c]),Is.LessThan(45),"border texel "+k+" channel "+c);}
            }
        }

        [Test]
        public void TilesArriveSlicesAreAssignedAndTheMapSelectsTheCellsInnerRegion(){
            using(var rig=new Rig(2,latency:0.003)){
                PlanetCellKey key=KeyOf(0,2,1,2);
                var block=new MaterialPropertyBlock();
                rig.Tiles.WriteProperties(in key,1f,block);
                Assert.That(block.GetVector("_PlanetTileSlice").x,Is.EqualTo(-1f),"nothing has arrived: no tile, no fake color");
                bool found=false;
                for(int frame=1;frame<600&&!found;frame++){
                    rig.Frames(frame,1);
                    block=new MaterialPropertyBlock();
                    rig.Tiles.WriteProperties(in key,1f,block);
                    found=block.GetVector("_PlanetTileSlice").x>=0;
                }
                Assert.That(found,Is.True);
                Vector4 map=block.GetVector("_PlanetTileMap");
                PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
                float full=Size+2*Border;
                // 頂点の UV が Cell の左下(s0, t0)なら、タイルの UV は余白の分だけ内側(border/full)。右上なら (border+size)/full。
                Assert.That(s0*map.x+map.z,Is.EqualTo(Border/full).Within(1e-4));
                Assert.That(t0*map.y+map.w,Is.EqualTo(Border/full).Within(1e-4));
                Assert.That((s0+size)*map.x+map.z,Is.EqualTo((Border+Size)/full).Within(1e-4));
                Assert.That((t0+size)*map.y+map.w,Is.EqualTo((Border+Size)/full).Within(1e-4));
                Assert.That(rig.Tiles.ExactTiles,Is.GreaterThan(0));
            }
        }

        [Test]
        public void ATileThatJustArrivedIsNotHandedOutInTheFrameItWasPlacedAndIsUsedFromTheNext(){
            // Store は描画の最中、Apply(GPU への送り)は描画の後に走る。置いた frame に slice を渡すと、Cell は中身が空(黒)の slice を 1 frame だけ読む(Moon の WebGPU で、
            // 大きな Cell が 1 frame だけ黒く抜けた)。置いた frame は「タイル無し」(祖先も無ければ -1)、次の frame から slice を渡す。
            using(var rig=new Rig(2,latency:0.003)){
                PlanetCellKey key=KeyOf(0,2,1,2);
                bool placedNow=false;
                for(int frame=1;frame<600&&!placedNow;frame++){
                    rig.Frames(frame,1);
                    long uploads=rig.Cache.Uploads;
                    var block=new MaterialPropertyBlock();
                    rig.Tiles.WriteProperties(in key,1f,block);
                    if(rig.Cache.Uploads==uploads){continue;}
                    placedNow=true;
                    Assert.That(block.GetVector("_PlanetTileSlice").x,Is.EqualTo(-1f),"the slice placed in this frame is still empty on the GPU");
                    rig.Frames(frame+1,1);
                    block=new MaterialPropertyBlock();
                    rig.Tiles.WriteProperties(in key,1f,block);
                    Assert.That(block.GetVector("_PlanetTileSlice").x,Is.GreaterThanOrEqualTo(0f),"after the upload it is used");
                }
                Assert.That(placedNow,Is.True,"the tile was placed at some point");
            }
        }

        [Test]
        public void ADeeperCellUsesItsAncestorsTileMagnified(){
            using(var rig=new Rig(2,streamLevel:2)){
                PlanetCellKey deep=KeyOf(3,5,9,17);
                PlanetCellKey ancestor=deep.Parent().Parent().Parent();
                Assert.That(ancestor.Level,Is.EqualTo(2));
                var block=new MaterialPropertyBlock();
                bool found=false;
                for(int frame=1;frame<600&&!found;frame++){
                    rig.Tiles.WriteProperties(in deep,1f,block);
                    rig.Frames(frame,1);
                    found=block.GetVector("_PlanetTileSlice").x>=0;
                }
                Assert.That(found,Is.True);
                Vector4 map=block.GetVector("_PlanetTileMap");
                PlanetCellSelector.FaceRange(in ancestor,out float s0,out float t0,out float size);
                PlanetCellSelector.FaceRange(in deep,out float ds0,out float dt0,out float dsize);
                float full=Size+2*Border;
                // 深い Cell の UV の範囲は、祖先のタイルの一部分に写る(拡大)。
                float u0=ds0*map.x+map.z,u1=(ds0+dsize)*map.x+map.z;
                Assert.That(u1-u0,Is.EqualTo(Size/full*(dsize/size)).Within(1e-5));
                Assert.That(u0,Is.GreaterThanOrEqualTo(Border/full-1e-4));Assert.That(u1,Is.LessThanOrEqualTo((Border+Size)/full+1e-4));
            }
        }

        [Test]
        public void ACellWithoutItsOwnTileFallsBackToTheNearestResidentAncestor(){
            using(var rig=new Rig(3)){
                PlanetCellKey parent=KeyOf(4,2,1,1);
                PlanetCellKey child=parent.Child(0);
                var block=new MaterialPropertyBlock();
                // 親のタイルだけが届くまで待つ(子は問い合わせない)。
                for(int frame=1;frame<600;frame++){
                    block=new MaterialPropertyBlock();
                    rig.Tiles.WriteProperties(in parent,1f,block);
                    rig.Frames(frame,1);
                    if(block.GetVector("_PlanetTileSlice").x>=0){break;}
                }
                float parentSlice=block.GetVector("_PlanetTileSlice").x;
                Assert.That(parentSlice,Is.GreaterThanOrEqualTo(0));
                // 子のタイルはまだ無い(宣言していない): 親のタイルで描く。
                block=new MaterialPropertyBlock();
                rig.Tiles.WriteProperties(in child,1f,block);
                Assert.That(block.GetVector("_PlanetTileSlice").x,Is.EqualTo(parentSlice),"uses the parent's slice until the child's tile arrives");
                Assert.That(rig.Tiles.AncestorTiles,Is.GreaterThan(0));
                // 子を問い合わせ続けると、子のタイルが届いて、別の slice になる。
                bool own=false;
                for(int frame=700;frame<1400&&!own;frame++){
                    block=new MaterialPropertyBlock();
                    rig.Tiles.WriteProperties(in child,1f,block);
                    rig.Frames(frame,1);
                    own=block.GetVector("_PlanetTileSlice").x!=parentSlice;
                }
                Assert.That(own,Is.True);
            }
        }

        [Test]
        public void InterestExpiresWhenNothingAsksAnymore(){
            using(var rig=new Rig(2,latency:5.0)){
                PlanetCellKey key=KeyOf(5,2,3,3);
                rig.Tiles.WriteProperties(in key,1f,new MaterialPropertyBlock());
                rig.Frames(1,2);
                Assert.That(rig.Host.GetStats().Wanted,Is.EqualTo(1));
                rig.Frames(10,10);
                Assert.That(rig.Host.GetStats().Wanted,Is.EqualTo(0));
            }
        }

        [Test]
        public void InvalidArgumentsAreRejected(){
            using(var rig=new Rig(0)){
                Assert.Throws<ArgumentNullException>(()=>new StreamedCellTileSource(null,2,0,rig.Cache,Border));
                Assert.Throws<ArgumentNullException>(()=>new StreamedCellTileSource(rig.Host,2,0,null,Border));
                Assert.Throws<ArgumentOutOfRangeException>(()=>new StreamedCellTileSource(rig.Host,2,40,rig.Cache,Border));
                Assert.Throws<ArgumentOutOfRangeException>(()=>new StreamedCellTileSource(rig.Host,2,0,rig.Cache,rig.Cache.TileSize));
            }
        }

        [Test]
        public void DrawableCutCanUseAnUploadedRootBeforeItsFineTileArrives(){
            using(var rig=new Rig(2,latency:.003)){
                var root=PlanetCellKey.Root(0);var roots=new List<PlanetCellKey>{root};var status=rig.Tiles.ReserveRequired(roots);
                for(int frame=1;frame<600&&status!=PlanetCellHeightStatus.Ready;frame++){rig.Frames(frame,1);status=rig.Tiles.RefreshRequired();}
                Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Ready));rig.Tiles.CancelRequiredPrediction();
                var leaf=KeyOf(0,8,123,100);Assert.That(rig.Tiles.CheckDrawableCut(new[]{leaf}),Is.EqualTo(PlanetCellHeightStatus.Ready));
                Assert.That(rig.Cache.Uploads,Is.EqualTo(1),"the existing uploaded root is sufficient; fine data has not been fetched");
            }
        }

        [Test]
        public void ReservedColorsCanFinishWithoutRepeatingTheGeometryToTileMapping(){
            using(var rig=new Rig(2,latency:.003)){
                var keys=new List<PlanetCellKey>{KeyOf(0,2,1,2),KeyOf(1,2,2,1)};
                var status=rig.Tiles.ReserveRequired(keys);Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Pending));
                for(int frame=1;frame<600&&status!=PlanetCellHeightStatus.Ready;frame++){rig.Frames(frame,1);status=rig.Tiles.RefreshRequired();}
                Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Ready));Assert.That(rig.Tiles.RequiredCount,Is.EqualTo(2));Assert.That(rig.Tiles.RequiredMissing,Is.Zero);
                rig.Tiles.CancelRequiredPrediction();Assert.That(rig.Tiles.RequiredCount,Is.Zero);
            }
        }

        [Test]
        public void RequiredColorSetCanExceedOptionalAllowanceAndWaitsForGpuUpload(){
            using(var rig=new Rig(1)){
                var keys=new List<PlanetCellKey>();
                for(int face=0;face<3;face++){for(int child=0;child<4;child++){keys.Add(PlanetCellKey.Root(face).Child(child));}}
                Assert.That(keys.Count,Is.GreaterThan(rig.Cache.Capacity/10));
                var status=rig.Tiles.ReserveRequired(keys);Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Pending));
                for(int frame=1;frame<600&&status!=PlanetCellHeightStatus.Ready;frame++){rig.Frames(frame,1);status=rig.Tiles.ReserveRequired(keys);}
                Assert.That(status,Is.EqualTo(PlanetCellHeightStatus.Ready));Assert.That(rig.Tiles.RequiredBudgetLimited,Is.False);
                Assert.That(rig.Tiles.RequiredCount,Is.EqualTo(12));Assert.That(rig.Tiles.RequiredMissing,Is.Zero);
                rig.Tiles.CancelRequiredPrediction();Assert.That(rig.Tiles.RequiredCount,Is.Zero);
            }
        }
    }

    public sealed class TerrainCellPropertiesIntegrationTests{
        private GameObject go;

        private sealed class MarkingSource:IPlanetCellPropertySource{
            public readonly List<PlanetCellKey> Keys=new List<PlanetCellKey>();
            public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
                this.Keys.Add(key);
                block.SetVector("_PlanetTileSlice",new Vector4(7,0,0,0));
            }
        }

        [TearDown]
        public void TearDown(){if(this.go!=null){UnityEngine.Object.DestroyImmediate(this.go);}}

        [Test]
        public void TheTerrainAsksThePropertySourceAfterTheStandardCellValues(){
            this.go=new GameObject("cell-properties-test");
            this.go.SetActive(false);
            var terrain=this.go.AddComponent<PlanetHeightTerrainSource>();
            typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(terrain,0);
            terrain.Configure(PlanetZeroHeightProvider.Instance,1737400f,3,2f);
            var source=new MarkingSource();
            terrain.CellProperties=source;
            Assert.That(terrain.CellProperties,Is.SameAs(source));
            this.go.SetActive(true);
            var block=new MaterialPropertyBlock();
            PlanetCellKey root=PlanetCellKey.Root(0);
            MethodInfo slotOf=typeof(PlanetLayerSource).GetMethod("TryGetSlotForDiagnostics",BindingFlags.Instance|BindingFlags.NonPublic);
            object[] args={root,0};
            Assert.That((bool)slotOf.Invoke(terrain,args),Is.True);
            int slot=(int)args[1];
            Assert.That(LogicalScalar.TryFromFloat(1737400f,out LogicalScalar radius),Is.True);
            Assert.That(PlanetCellFrame.TryCreate(in root,in radius,out PlanetCellFrame frame),Is.True);
            typeof(PlanetHeightTerrainSource).GetMethod("WriteCellProperties",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(terrain,new object[]{block,slot,frame});
            Assert.That(source.Keys,Is.EqualTo(new[]{root}));
            Assert.That(block.GetVector("_PlanetTileSlice").x,Is.EqualTo(7f));
            Assert.That(block.GetVector("_PlanetCellUp").w,Is.GreaterThan(1.7e6f),"the standard per-cell values are still written first");
            terrain.CellProperties=null;
            source.Keys.Clear();
            typeof(PlanetHeightTerrainSource).GetMethod("WriteCellProperties",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(terrain,new object[]{new MaterialPropertyBlock(),slot,frame});
            Assert.That(source.Keys,Is.Empty);
        }
    }
}

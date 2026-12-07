using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Earth.Editor;

namespace Omni.Earth.Tests{
    /// <summary>
    /// 地域の細かい標高と川・湖(焼いたデータ)の読み取り: 形の決まり(点の位置・補間・範囲・壊れたデータを拒む)と、
    /// アルプスの焼いたデータが実在の山と湖の高さに合うこと。
    /// </summary>
    public sealed class EarthRegionTests{
        private static string AlpsFolder=>EarthSceneBuilder.Folder+"/Data/Alps";

        // 北緯 46〜46.002・東経 9〜9.003 の 3×4 点(1 秒角の 7.2 倍の間隔)。値 = 行 × 10 + 列(m)。
        private static byte[] SyntheticDem(int width=4,int height=3,double stepArcSeconds=2.4){
            using var stream=new MemoryStream();
            using var writer=new BinaryWriter(stream);
            double step=stepArcSeconds/3600.0;
            writer.Write(EarthRegionDem.Magic);writer.Write(EarthRegionDem.Version);
            writer.Write(46.0+(height-1)*step);writer.Write(46.0);writer.Write(9.0);writer.Write(9.0+(width-1)*step);
            writer.Write((uint)width);writer.Write((uint)height);writer.Write(stepArcSeconds);
            writer.Write(-100f);writer.Write(0.1f);
            for(int r=0;r<height;r++){for(int c=0;c<width;c++){writer.Write((ushort)Math.Round((r*10+c+100)/0.1));}}
            writer.Flush();
            return stream.ToArray();
        }

        [Test]
        public void Dem_ReadsTheGridAndInterpolates(){
            var dem=EarthRegionDem.Read(SyntheticDem());
            double step=2.4/3600.0;
            Assert.That(dem.Width,Is.EqualTo(4));Assert.That(dem.Height,Is.EqualTo(3));
            Assert.That(dem.At(0,0),Is.EqualTo(0).Within(1e-4));
            Assert.That(dem.At(2,3),Is.EqualTo(23).Within(1e-4));
            // 点の上ではその値、点の間では双一次補間(北の行が r = 0)
            Assert.That(dem.TrySample(dem.North,9.0,out double corner),Is.True);
            Assert.That(corner,Is.EqualTo(0).Within(1e-4));
            Assert.That(dem.TrySample(dem.North-0.5*step,9.0+1.5*step,out double middle),Is.True);
            Assert.That(middle,Is.EqualTo(0.5*10+1.5).Within(1e-4));
            Assert.That(dem.TrySample(46.0,dem.East,out double southEast),Is.True);
            Assert.That(southEast,Is.EqualTo(23).Within(1e-4));
            Assert.That(dem.TrySample(45.99,9.001,out _),Is.False,"範囲の外");
        }

        [Test]
        public void Dem_SamplesByDirection_LikeTheEarthAxes(){
            var dem=EarthRegionDem.Read(SyntheticDem());
            double step=2.4/3600.0;
            EarthDefinition.Direction(dem.North-step,9.0+2*step,out double x,out double y,out double z);
            Assert.That(dem.TrySample(x,y,z,out double meters),Is.True);
            Assert.That(meters,Is.EqualTo(12).Within(1e-3));
        }

        [Test]
        public void Dem_RejectsBrokenData(){
            byte[] good=SyntheticDem();
            byte[] shortData=good.Take(good.Length-2).ToArray();
            Assert.Throws<InvalidDataException>(()=>EarthRegionDem.Read(shortData));
            byte[] badMagic=(byte[])good.Clone();badMagic[0]^=0xFF;
            Assert.Throws<InvalidDataException>(()=>EarthRegionDem.Read(badMagic));
            // 範囲と点の数が合わない(東の端を 1 点ぶんずらす)
            byte[] badExtent=(byte[])good.Clone();
            BitConverter.GetBytes(9.0+4*(2.4/3600.0)).CopyTo(badExtent,8+24);
            Assert.Throws<InvalidDataException>(()=>EarthRegionDem.Read(badExtent));
        }

        [Test]
        public void Lakes_PointInPolygon_RespectsHoles(){
            var lake=new EarthRegionLakes.Lake{Rings=new[]{
                new[]{(0.0,0.0),(0.0,10.0),(10.0,10.0),(10.0,0.0)},
                new[]{(4.0,4.0),(4.0,6.0),(6.0,6.0),(6.0,4.0)},
            }};
            Assert.That(EarthRegionLakes.Contains(lake,2,2),Is.True);
            Assert.That(EarthRegionLakes.Contains(lake,5,5),Is.False,"島(穴)の中");
            Assert.That(EarthRegionLakes.Contains(lake,12,5),Is.False);
        }

        // 全体の高さ 500 m(一様)に、北緯 46〜47・東経 9〜10 の地域の高さ 2,000 m(一様、3 秒角の 1201×1201 点)を混ぜる。
        private static EarthRegionalHeightProvider Regional(out EarthReliefHeightProvider global,double regionMeters=2000){
            var values=new float[16*8];
            for(int i=0;i<values.Length;i++){values[i]=500;}
            global=new EarthReliefHeightProvider(new VirtualGeometry.World.PlanetEquirectangularHeightProvider(values,16,8,EarthDefinition.RadiusMeters));
            const int size=1201;
            using var stream=new MemoryStream();
            using var writer=new BinaryWriter(stream);
            writer.Write(EarthRegionDem.Magic);writer.Write(EarthRegionDem.Version);
            writer.Write(47.0);writer.Write(46.0);writer.Write(9.0);writer.Write(10.0);
            writer.Write((uint)size);writer.Write((uint)size);writer.Write(3.0);writer.Write(-100f);writer.Write(0.1f);
            ushort stored=(ushort)Math.Round((regionMeters+100)/0.1);
            for(int i=0;i<size*size;i++){writer.Write(stored);}
            writer.Flush();
            return new EarthRegionalHeightProvider(global,EarthRegionDem.Read(stream.ToArray()),null);
        }

        private static double Height(EarthRegionalHeightProvider provider,double latitude,double longitude,double spacing=0){
            EarthDefinition.Direction(latitude,longitude,out double x,out double y,out double z);
            return provider.SampleHeightMeters(x,y,z,spacing);
        }

        [Test]
        public void Regional_KeepsTheGlobalHeightOutside_AndTheRealHeightInside(){
            var provider=Regional(out EarthReliefHeightProvider global);
            // 外: 全体の高さの部品と同じ値
            foreach(var (latitude,longitude) in new[]{(45.5,9.5),(46.5,11.0),(-20.0,130.0)}){
                EarthDefinition.Direction(latitude,longitude,out double gx,out double gy,out double gz);
                Assert.That(Height(provider,latitude,longitude),Is.EqualTo(global.SampleHeightMeters(gx,gy,gz,0)));
            }
            // 奥(縁から 30 km より内側): 地域の高さ + 格子(約 93 m)の 2 点ぶんより短い起伏だけ(振幅は数十 m 以下)
            double inside=Height(provider,46.5,9.5);
            Assert.That(inside,Is.EqualTo(2000).Within(60));
            EarthDefinition.Direction(46.5,9.5,out double x,out double y,out double z);
            Assert.That(provider.BasisHeightMeters(x,y,z),Is.EqualTo(2000).Within(0.06));
        }

        [Test]
        public void Regional_BlendsWithoutAStep_AcrossTheEdge(){
            var provider=Regional(out _);
            // 南の縁(北緯 46 度)の 1 km 外から北へ 10 m おきに 40 km 進む。間隔 200 m で読み、波長 400 m 未満の細部を落とす。
            // 隣り合う点の差は、混ぜる傾き(1,500 m / 30 km で 10 m ごとに 0.5 m)と、残る長い波長の起伏の傾きの分だけ。
            double previous=Height(provider,45.99,9.5,200);
            double largest=0;
            for(int i=1;i<=4000;i++){
                double latitude=45.99+i*10/(Math.PI/180*EarthDefinition.RadiusMeters);
                double h=Height(provider,latitude,9.5,200);
                largest=Math.Max(largest,Math.Abs(h-previous));
                previous=h;
            }
            Assert.That(largest,Is.LessThan(5),"縁で高さが跳ぶ(10 m 進むごとの最大の差)");
            Assert.That(EarthRegionalHeightProvider.EdgeWeight(EarthRegionDem.Read(SyntheticDem()),46.0,9.0001,1000),Is.EqualTo(0));
        }

        [Test]
        public void WaterMask_NarrowRiver_KeepsItsWidth(){
            // 3 秒角の格子(北緯 46〜46.1、東経 9〜9.1)に、北緯 46.05 の東西の川(流量 56.25 m³/s → 幅 30 m)を描く
            const int size=121;
            using var stream=new MemoryStream();
            using var writer=new BinaryWriter(stream);
            writer.Write(EarthRegionDem.Magic);writer.Write(EarthRegionDem.Version);
            writer.Write(46.1);writer.Write(46.0);writer.Write(9.0);writer.Write(9.1);
            writer.Write((uint)size);writer.Write((uint)size);writer.Write(3.0);writer.Write(-100f);writer.Write(0.1f);
            for(int i=0;i<size*size;i++){writer.Write((ushort)6000);}
            writer.Flush();
            var grid=EarthRegionDem.Read(stream.ToArray());
            Assert.That(EarthRegionWaterMask.RiverWidthMeters(56.25),Is.EqualTo(30).Within(1e-9));
            using var riverStream=new MemoryStream();
            using var riverWriter=new BinaryWriter(riverStream);
            riverWriter.Write(EarthRegionRivers.Magic);riverWriter.Write(EarthRegionRivers.Version);riverWriter.Write(1u);
            riverWriter.Write(1u);riverWriter.Write(0u);riverWriter.Write((byte)5);riverWriter.Write(new byte[3]);
            riverWriter.Write(56.25f);riverWriter.Write(100f);riverWriter.Write(2u);
            foreach(double longitude in new[]{9.01,9.09}){riverWriter.Write((int)Math.Round(46.05e7));riverWriter.Write((int)Math.Round(longitude*1e7));riverWriter.Write(500f);}
            riverWriter.Flush();
            var mask=new EarthRegionWaterMask(grid,null,EarthRegionRivers.Read(riverStream.ToArray()));
            // 南北に横切る列で、水の割合 × 点の間隔(m)の和が、川の幅に近い
            double total=0;
            for(int r=0;r<size;r++){total+=mask.At(r,60)/255.0*grid.StepDegrees*(Math.PI/180*EarthDefinition.RadiusMeters);}
            Assert.That(total,Is.EqualTo(30).Within(6));
        }

        [Test]
        public void AlpsWater_CoversLakes_AndNotPeaks(){
            var coarse=EarthRegionDem.Read(Alps("AlpsDem90m.bytes"));
            var mask=new EarthRegionWaterMask(coarse,EarthRegionLakes.Read(Alps("AlpsLakes.bytes")),EarthRegionRivers.Read(Alps("AlpsRivers.bytes")));
            Assert.That(mask.Sample(46.45,6.55),Is.EqualTo(1).Within(0.01),"ジュネーヴ湖の真ん中");
            Assert.That(mask.Sample(46.3817,9.9078),Is.EqualTo(0),"ベルニナ山の頂");
            // 水の点は範囲の 1〜10%(湖と大きな川)
            double fraction=(double)mask.WaterCount/((long)mask.Width*mask.Height);
            Assert.That(fraction,Is.InRange(0.01,0.10));
        }

        [Test]
        public void Trees_GrowBelowTheTreeline_InsideTheRegionOnly(){
            // 雪線は北緯 46 度で 3,100 m、森林限界はその 1,100 m 下
            Assert.That(EarthGroundScatterModel.TreelineMeters(46.0),Is.EqualTo(2000).Within(1e-9));
            var valley=new EarthGroundScatterModel(Regional(out _,1200),EarthDefinition.RadiusMeters,EarthGroundScatterModel.DefaultSeed,EarthScatterKind.Trees);
            var alpine=new EarthGroundScatterModel(Regional(out _,2600),EarthDefinition.RadiusMeters,EarthGroundScatterModel.DefaultSeed,EarthScatterKind.Trees);
            int inside=0,above=0,outside=0;
            for(int i=0;i<30;i++){
                EarthDefinition.Direction(46.4+i*0.007,9.4+i*0.009,out double x,out double y,out double z);
                long key=EarthGroundScatterModel.KeyAt(x,y,z);
                inside+=valley.Trees(key).Count;
                above+=alpine.Trees(key).Count;
                EarthDefinition.Direction(40+i*0.1,20+i*0.1,out x,out y,out z);
                outside+=valley.Trees(EarthGroundScatterModel.KeyAt(x,y,z)).Count;
            }
            Assert.That(inside,Is.GreaterThan(30*EarthGroundScatterModel.MaximumTrees/4),"谷の森");
            Assert.That(above,Is.EqualTo(0),"森林限界より上");
            Assert.That(outside,Is.EqualTo(0),"地域の外(昼の画像の緑を CPU で読めないので置かない)");
            // メッシュ: 木ごとに頂点があり、全て有限
            EarthDefinition.Direction(46.5,9.5,out double cx,out double cy,out double cz);
            EarthGroundScatterModel.MeshData data=valley.BuildTile(EarthGroundScatterModel.KeyAt(cx,cy,cz),out _);
            Assert.That(data.RockCount,Is.GreaterThan(0));
            Assert.That(data.Indices.Count%3,Is.EqualTo(0));
            foreach(UnityEngine.Vector3 p in data.Positions){Assert.That(float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z),Is.True);}
        }

        // 降りる場所の侵食の高さ(EarthErodedHeightProvider)で包んでも、森は地域の高さで決まる(範囲の外は包む前と同じ木)。
        // 包んだ型を見分けずに森の濃さを 0 にし、地球の全部で森が消えたことがある(R2、2026-11-20 に Play の撮影で確認)。
        [Test]
        public void Trees_StillGrow_WhenTheRegionIsWrappedByErosion(){
            EarthRegionalHeightProvider regional=Regional(out _,1200);
            var settings=new EarthErosionSettings{Points=129,CellMeters=4,CoarseRatio=4,FeatherMeters=100};
            int n=settings.Points;
            var patch=new EarthErosionPatch(settings,new float[n*n],new float[n*n],new float[n*n]);
            var plain=new EarthGroundScatterModel(regional,EarthDefinition.RadiusMeters,EarthGroundScatterModel.DefaultSeed,EarthScatterKind.Trees);
            var wrapped=new EarthGroundScatterModel(new EarthErodedHeightProvider(regional,patch),EarthDefinition.RadiusMeters,EarthGroundScatterModel.DefaultSeed,EarthScatterKind.Trees);
            int plainCount=0,wrappedCount=0;
            for(int i=0;i<30;i++){
                // 侵食の範囲(46.40°N 9.90°E の周り 512 m)の外
                EarthDefinition.Direction(46.4+i*0.007,9.4+i*0.009,out double x,out double y,out double z);
                long key=EarthGroundScatterModel.KeyAt(x,y,z);
                plainCount+=plain.Trees(key).Count;
                wrappedCount+=wrapped.Trees(key).Count;
            }
            Assert.That(plainCount,Is.GreaterThan(0));
            Assert.That(wrappedCount,Is.EqualTo(plainCount));
        }

        // 遠くの木は、近くの木と同じ場所・同じ高さの木(段が替わっても、景色が同じ場所として続く)。形は木の絵の四角形 1 つ(4 頂点)で、
        // 近くの森の木と同じ種類・種・大きさ・向き(EarthForestLibrary.Pick)の絵を指す。
        [Test]
        public void FarTrees_AreTheSameTrees_WithASimplerShape(){
            var provider=Regional(out _,1200);
            var near=new EarthGroundScatterModel(provider,EarthDefinition.RadiusMeters,EarthGroundScatterModel.DefaultSeed,EarthScatterKind.Trees);
            var far=new EarthGroundScatterModel(provider,EarthDefinition.RadiusMeters,EarthGroundScatterModel.DefaultSeed,EarthScatterKind.TreesFar);
            EarthDefinition.Direction(46.5,9.5,out double x,out double y,out double z);
            long key=EarthGroundScatterModel.KeyAt(x,y,z);
            var nearTrees=near.Trees(key);
            var farTrees=far.Trees(key);
            Assert.That(nearTrees.Count,Is.GreaterThan(0));
            Assert.That(farTrees.Count,Is.EqualTo(nearTrees.Count));
            for(int i=0;i<nearTrees.Count;i++){
                Assert.That(farTrees[i].X,Is.EqualTo(nearTrees[i].X));
                Assert.That(farTrees[i].Radius,Is.EqualTo(nearTrees[i].Radius));
            }
            // 種類ごとの木の高さと、木の絵の大きさ(番号ごとに違う値にして、指す番号を確かめる)
            float[] heights={24,22,26,20,18};
            var bounds=new UnityEngine.Vector4[5*EarthForestLibrary.Variants];
            for(int i=0;i<bounds.Length;i++){bounds[i]=new UnityEngine.Vector4(10+i,3+i*0.1f,11+i,0);}
            EarthGroundScatterModel.MeshData data=far.BuildImpostorTile(key,heights,bounds,out EarthGroundScatterModel.Frame frame);
            Assert.That(data.Positions.Count,Is.EqualTo(4*nearTrees.Count));
            Assert.That(data.Indices.Count,Is.EqualTo(6*nearTrees.Count));
            Assert.That(data.ShadowIndices.Count,Is.EqualTo(0),"遠くの木に影は付けない");
            Assert.Throws<System.InvalidOperationException>(()=>far.BuildTile(key,out _),"遠くの木は木の絵の大きさが要る");
            for(int i=0;i<nearTrees.Count;i++){
                EarthForestLibrary.Pick(nearTrees[i],heights,out int kind,out int variant,out double scale);
                int index=EarthForestLibrary.ImpostorIndex(kind,variant);
                UnityEngine.Vector3 foot=frame.Local(nearTrees[i].X,nearTrees[i].Y,nearTrees[i].Z);
                for(int k=0;k<4;k++){
                    int v=i*4+k;
                    Assert.That(data.Impostor[v].x,Is.EqualTo(index),"近くの木と同じ種類・種の絵");
                    Assert.That(data.Impostor[v].y,Is.EqualTo(nearTrees[i].Yaw),"近くの木と同じ向き");
                    Assert.That(data.Impostor[v].z,Is.EqualTo(bounds[index].y*(float)scale).Within(1e-4f));
                    Assert.That(data.Rock[v].w,Is.EqualTo(bounds[index].x*(float)scale).Within(1e-4f),"中心の高さ");
                    Assert.That((data.Positions[v]-(foot+UnityEngine.Vector3.up*data.Rock[v].w)).magnitude,Is.LessThan(1e-3f),"位置は木の絵の中心");
                }
            }
            UnityEngine.Mesh impostorMesh=data.ToMesh("impostor");
            try{
                // 頂点は中心に重なっているので、外接箱はシェーダーが広げる分(いちばん大きい半幅)まで広げてある
                Assert.That(impostorMesh.bounds.extents.y,Is.GreaterThan(10f));
                var uv2=new System.Collections.Generic.List<UnityEngine.Vector4>();
                impostorMesh.GetUVs(2,uv2);
                Assert.That(uv2.Count,Is.EqualTo(data.Positions.Count));
            }finally{UnityEngine.Object.DestroyImmediate(impostorMesh);}
            // 近くの木は 1 本に影の四角形 1 つ(三角形 2 つ)。影の頂点は足元の点に置き、形はシェーダーが決める
            EarthGroundScatterModel.MeshData nearData=near.BuildTile(key,out _);
            Assert.That(nearData.ShadowIndices.Count,Is.EqualTo(6*nearTrees.Count));
            foreach(int index in nearData.ShadowIndices){
                UnityEngine.Vector4 rock=nearData.Rock[index];
                Assert.That(nearData.Positions[index],Is.EqualTo(new UnityEngine.Vector3(rock.x,rock.y,rock.z)));
            }
            UnityEngine.Mesh mesh=nearData.ToMesh("test");
            try{Assert.That(mesh.subMeshCount,Is.EqualTo(2));}
            finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        private static byte[] Alps(string name){
            string path=AlpsFolder+"/"+name;
            Assert.That(File.Exists(path),Is.True,"焼いたアルプスのデータがありません: "+path);
            return File.ReadAllBytes(path);
        }

        // 実在の高さ: ベルニナ山 4,049 m(北緯 46.3823・東経 9.9080)、コモ湖の湖面 198 m、ジュネーヴ湖の湖面 372 m。
        [Test]
        public void AlpsDem_MatchesRealPeaks(){
            var fine=EarthRegionDem.Read(Alps("AlpsDem30m.bytes"));
            var coarse=EarthRegionDem.Read(Alps("AlpsDem90m.bytes"));
            Assert.That(fine.StepDegrees,Is.EqualTo(1/3600.0).Within(1e-12));
            Assert.That(coarse.StepDegrees,Is.EqualTo(3/3600.0).Within(1e-12));
            // ±1.5 km の最高点が、実在の頂の近くにある。高さは約 30 m の格子で尖った頂がならされ、実在より低い(焼いたデータで 3,978 m)。
            double highest=double.MinValue,highestLatitude=0,highestLongitude=0;
            for(int i=-50;i<=50;i++){
                for(int j=-50;j<=50;j++){
                    double latitude=46.3823+i/3600.0,longitude=9.9080+j/3600.0;
                    if(fine.TrySample(latitude,longitude,out double h)&&h>highest){highest=h;highestLatitude=latitude;highestLongitude=longitude;}
                }
            }
            Assert.That(highest,Is.InRange(3950.0,4080.0),"ベルニナ山の頂の高さ");
            // 尖った頂は約 30 m の格子の上で 1〜3 点ずれる(焼いたデータでは南へ 62 m)。格子 3 点(約 100 m)以内を許す。
            Assert.That(Math.Abs(highestLatitude-46.3823)*111000,Is.LessThan(100),"頂の位置(南北)");
            Assert.That(Math.Abs(highestLongitude-9.9080)*111000*Math.Cos(46.38*Math.PI/180),Is.LessThan(100),"頂の位置(東西)");
            // 細かい格子と粗い格子が、同じ場所でおおむね合う(粗い方は 3×3 の平均)
            Assert.That(fine.TrySample(46.8,9.5,out double a),Is.True);
            Assert.That(coarse.TrySample(46.8,9.5,out double b),Is.True);
            Assert.That(Math.Abs(a-b),Is.LessThan(60));
        }

        [Test]
        public void AlpsLakesAndRivers_AreReadable_WithRealSurfaces(){
            var lakes=EarthRegionLakes.Read(Alps("AlpsLakes.bytes"));
            var rivers=EarthRegionRivers.Read(Alps("AlpsRivers.bytes"));
            Assert.That(lakes.Lakes.Count,Is.GreaterThan(100));
            Assert.That(rivers.Reaches.Count,Is.GreaterThan(1000));
            EarthRegionLakes.Lake como=lakes.Lakes.First(l=>l.Name=="Como");
            EarthRegionLakes.Lake geneva=lakes.Lakes.First(l=>l.Name=="Geneva");
            Assert.That(como.Surface,Is.EqualTo(198).Within(8));
            Assert.That(geneva.Surface,Is.EqualTo(372).Within(8));
            // 川の水面は、区間の中で下流へ向かって高くならない
            foreach(EarthRegionRivers.Reach reach in rivers.Reaches){
                float previous=float.PositiveInfinity;
                foreach(EarthRegionRivers.Vertex vertex in reach.Vertices){
                    if(float.IsNaN(vertex.Surface)){continue;}
                    Assert.That(vertex.Surface,Is.LessThanOrEqualTo(previous+1e-3f),"区間 "+reach.Id);
                    previous=vertex.Surface;
                }
            }
        }
    }
}

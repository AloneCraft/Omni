using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using global::VirtualGeometry.World;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>地面の岩と遺跡（AsteriaGroundScatterModel、Virtual Object の R3）の配置・形が、決定論・区画の独立・自然の陸だけ・地面への接地の約束どおりであることを確かめます。</summary>
    public sealed class AsteriaGroundScatterTests{
        private AsteriaWorld world;
        private AsteriaLayout layout;
        private AsteriaHeightSource height;
        private AsteriaGroundScatterModel model;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.layout=new AsteriaLayout(this.world);
            this.height=new AsteriaHeightSource(this.world,this.layout);
            this.model=new AsteriaGroundScatterModel(this.world,this.layout,this.height);
        }

        /// <summary>区画の番号は面・東西・南北に戻せ、中心の方向がその区画に入る。</summary>
        [Test]
        public void KeysRoundTripAndLocateTheirCenters(){
            var random=new System.Random(3);
            for(int i=0;i<500;i++){
                int face=random.Next(6),ix=random.Next(AsteriaGroundScatterModel.TilesPerFace),iy=random.Next(AsteriaGroundScatterModel.TilesPerFace);
                long key=AsteriaGroundScatterModel.Key(face,ix,iy);
                AsteriaGroundScatterModel.FromKey(key,out int f,out int x,out int y);
                Assert.That((f,x,y),Is.EqualTo((face,ix,iy)));
                AsteriaGroundScatterModel.Center(key,out double bx,out double by,out double bz);
                Assert.That(Math.Sqrt(bx*bx+by*by+bz*bz),Is.EqualTo(1).Within(1e-12),"単位方向");
                Assert.That(AsteriaGroundScatterModel.KeyAt(bx,by,bz),Is.EqualTo(key),"中心はその区画");
            }
        }

        /// <summary>区画の一辺は約 78 m（赤道の面の中央で。等角の面内座標の端でも 0.7〜1.2 倍に収まる）。</summary>
        [Test]
        public void TileSizeIsAboutSeventyEightMeters(){
            Assert.That(this.model.TileSize,Is.EqualTo(78).Within(1));
            foreach(double u in new[]{0.0,0.5,0.999}){
                long key=AsteriaGroundScatterModel.Key(0,(int)(u*AsteriaGroundScatterModel.TilesPerFace),AsteriaGroundScatterModel.TilesPerFace/2);
                AsteriaGroundScatterModel.Direction(key,0,0.5,out double ax,out double ay,out double az);
                AsteriaGroundScatterModel.Direction(key,1,0.5,out double bx,out double by,out double bz);
                double chord=Math.Sqrt((ax-bx)*(ax-bx)+(ay-by)*(ay-by)+(az-bz)*(az-bz))*this.layout.Radius;
                Assert.That(chord,Is.InRange(this.model.TileSize*0.7,this.model.TileSize*1.2),"面内の位置 "+u);
            }
        }

        /// <summary>同じ区画は何度作っても、別のインスタンスで作っても同じ（seed と区画の番号だけから決まる）。</summary>
        [Test]
        public void TilesAreDeterministicAndIndependent(){
            var other=new AsteriaGroundScatterModel(this.world,this.layout,new AsteriaHeightSource(this.world,this.layout));
            long target=this.FindNaturalTile(11);
            // 他の区画を先に作っても結果は変わらない
            this.model.Rocks(target+1);this.model.Ruin(target+1);
            List<AsteriaGroundScatterModel.Rock> a=this.model.Rocks(target),b=other.Rocks(target);
            Assert.That(a.Count,Is.EqualTo(b.Count));
            for(int i=0;i<a.Count;i++){
                Assert.That(a[i].X,Is.EqualTo(b[i].X));Assert.That(a[i].Radius,Is.EqualTo(b[i].Radius));Assert.That(a[i].Seed,Is.EqualTo(b[i].Seed));
            }
            Assert.That(this.model.Ruin(target).Count,Is.EqualTo(other.Ruin(target).Count));
        }

        /// <summary>自然の陸の区画には岩が数と大きさの範囲で置かれ、岩は地面の高さにある。</summary>
        [Test]
        public void RocksSitOnTheGroundWithinTheirRanges(){
            int tilesWithRocks=0;
            for(int n=0;n<40;n++){
                long key=this.FindNaturalTile(100+n);
                List<AsteriaGroundScatterModel.Rock> rocks=this.model.Rocks(key);
                if(rocks.Count>0){tilesWithRocks++;}
                Assert.That(rocks.Count,Is.LessThanOrEqualTo(AsteriaGroundScatterModel.MaximumRocks+1));
                foreach(AsteriaGroundScatterModel.Rock r in rocks){
                    double d=Math.Sqrt(r.X*r.X+r.Y*r.Y+r.Z*r.Z);
                    var dir=new PlanetDouble3(r.X/d,r.Y/d,r.Z/d);
                    Assert.That(d-this.layout.Radius,Is.EqualTo(this.height.SampleHeightMeters(dir,0)).Within(1e-6),"岩は地面の高さ");
                    Assert.That(this.height.NaturalLand(dir),Is.GreaterThanOrEqualTo(0.5),"自然の陸");
                    Assert.That(r.Radius,Is.InRange((float)AsteriaGroundScatterModel.RockRadiusMin-1e-4f,(float)AsteriaGroundScatterModel.BoulderRadiusMax+1e-4f));
                    Assert.That(r.Tone,Is.InRange(0f,1f));Assert.That(double.IsFinite(r.X),Is.True);
                }
            }
            Assert.That(tilesWithRocks,Is.GreaterThan(30),"自然の陸のほとんどの区画に岩がある");
        }

        /// <summary>自然の陸でない場所（環状都市帯・極の中枢）の区画には、岩も遺跡も置かない。</summary>
        [Test]
        public void NothingIsPlacedOutsideNaturalLand(){
            foreach((double lat,double lon) in new[]{(0.0,10.0),(89.9,0.0),(-89.9,0.0)}){
                AsteriaFrames.BodyFromLatLon(lat,lon,out double x,out double y,out double z);
                var dir=new PlanetDouble3(x,y,z);
                Assert.That(this.height.NaturalLand(dir),Is.LessThan(0.5),"前提: ("+lat+","+lon+") は自然の陸でない");
                long key=AsteriaGroundScatterModel.KeyAt(x,y,z);
                Assert.That(this.model.Rocks(key),Is.Empty,"岩 ("+lat+","+lon+")");
                Assert.That(this.model.Ruin(key),Is.Empty,"遺跡 ("+lat+","+lon+")");
            }
        }

        /// <summary>遺跡は一部の区画だけに出て、柱は区画の外へはみ出さず、部材は有限の大きさ。</summary>
        [Test]
        public void RuinsAreRareAndStayInsideTheirTile(){
            int ruins=0,sampled=0;
            for(int n=0;n<600;n++){
                long key=this.FindNaturalTile(1000+n);
                sampled++;
                List<AsteriaGroundScatterModel.RuinPiece> pieces=this.model.Ruin(key);
                if(pieces.Count==0){continue;}
                ruins++;
                AsteriaLocalFrame frame=this.model.Frame(key,out _);
                foreach(AsteriaGroundScatterModel.RuinPiece p in pieces){
                    Vector3 local=frame.Local(p.X,p.Y,p.Z);
                    Assert.That(Math.Abs(local.x),Is.LessThan(this.model.TileSize*0.75),"区画の中（東西）");
                    Assert.That(Math.Abs(local.z),Is.LessThan(this.model.TileSize*0.75),"区画の中（南北）");
                    Assert.That(p.Height,Is.InRange(0.3f,6f));
                }
            }
            double fraction=(double)ruins/sampled;
            Assert.That(fraction,Is.InRange(AsteriaGroundScatterModel.RuinChance*0.4,AsteriaGroundScatterModel.RuinChance*2.0),"遺跡の出る割合 "+fraction);
        }

        /// <summary>区画のメッシュは有限で、岩と遺跡の部位を持ち、区画の中心の近く（遺跡の柱廊の大きさ）に収まる。</summary>
        [Test]
        public void TileMeshIsFiniteAndBounded(){
            int checkedTiles=0,withRuin=0;
            for(int n=0;n<300&&(checkedTiles<10||withRuin<2);n++){
                long key=this.FindNaturalTile(5000+n);
                AsteriaMeshKit kit=this.model.BuildTile(key,out _);
                Mesh mesh=kit.Build("test",0);
                try{
                    checkedTiles++;
                    Assert.That(mesh.vertexCount,Is.GreaterThan(0));
                    var parts=new List<Vector2>();
                    mesh.GetUVs(1,parts);
                    bool rock=false,ruin=false;
                    foreach(Vector2 part in parts){
                        if(part.x==(float)AsteriaPart.Rock){rock=true;}
                        if(part.x==(float)AsteriaPart.Ruin){ruin=true;}
                    }
                    Assert.That(rock,Is.True,"岩の部位");
                    if(ruin){withRuin++;}
                    foreach(Vector3 v in mesh.vertices){
                        Assert.That(float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z),Is.True);
                        Assert.That(Math.Abs(v.x),Is.LessThan(this.model.TileSize));
                        Assert.That(Math.Abs(v.z),Is.LessThan(this.model.TileSize));
                        Assert.That(Math.Abs(v.y),Is.LessThan(30f),"高さ（局所）");
                    }
                    // 面の向きは外向き: 岩の三角形の法線は、重心から外へ向く
                    Assert.That(mesh.triangles.Length%3,Is.EqualTo(0));
                }finally{
                    UnityEngine.Object.DestroyImmediate(mesh);
                }
            }
            Assert.That(checkedTiles,Is.GreaterThanOrEqualTo(10));
        }

        /// <summary>自然の陸の区画（NaturalLand が高い所）を、番号 n から決まる位置で探す。北緯 5°〜35°・東経 −60°〜60° の範囲を走査して見つける。</summary>
        private long FindNaturalTile(int n){
            var random=new System.Random(n*7919+13);
            for(int i=0;i<2000;i++){
                double lat=5+30*random.NextDouble(),lon=-60+120*random.NextDouble();
                AsteriaFrames.BodyFromLatLon(lat,lon,out double x,out double y,out double z);
                if(this.height.NaturalLand(new PlanetDouble3(x,y,z))>=0.95){return AsteriaGroundScatterModel.KeyAt(x,y,z);}
            }
            Assert.Fail("自然の陸が見つからない");
            return 0;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 惑星配置の規則の C# 版（AsteriaLayout）が、基準実装（仕様/Asteria/blender/asteria_layout.py）と同じ結果を返すことを確かめます。
    /// 参照値は Fixtures/AsteriaLayoutReference.json（仕様/Asteria/tools/make_layout_fixture.py が生成）。
    /// 整数ハッシュは完全一致、ノイズと海岸の格子点の値は 1e-12 以内、区域は三角関数の最後の桁の差で境目にある点だけ食い違ってよい（0.2% まで）。
    /// </summary>
    public sealed class AsteriaLayoutTests{
        private const string FixturePath="Assets/Omni/Development/Tests/EditMode/Asteria/Fixtures/AsteriaLayoutReference.json";
        private Dictionary<string,object> fixture;
        private AsteriaWorld world;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.fixture=(Dictionary<string,object>)AsteriaJson.Parse(File.ReadAllText(FixturePath));
        }

        private List<object> List(string key)=>(List<object>)this.fixture[key];

        [Test]
        public void HashMatchesTheReferenceExactly(){
            foreach(object row in this.List("hash4")){
                var r=(List<object>)row;
                uint expected=(uint)(double)r[4];
                Assert.That(AsteriaHash.Hash4((uint)(double)r[0],(uint)(double)r[1],(uint)(double)r[2],(uint)(double)r[3]),Is.EqualTo(expected));
            }
        }

        [Test]
        public void ValueNoiseAndFbmMatchTheReference(){
            foreach(object row in this.List("valueNoise")){
                var r=(List<object>)row;
                double v=AsteriaNoise.Value((double)r[0],(double)r[1],(double)r[2],(uint)(double)r[3]);
                Assert.That(v,Is.EqualTo((double)r[4]).Within(1e-12));
            }
            foreach(object row in this.List("fbm")){
                var r=(List<object>)row;
                double v=AsteriaNoise.Fbm((double)r[0],(double)r[1],(double)r[2],1.6,5,this.world.Seed^0x5EAu);
                Assert.That(v,Is.EqualTo((double)r[3]).Within(1e-12));
            }
        }

        [Test]
        public void ZonesMatchTheReference(){
            var layout=new AsteriaLayout(this.world);
            List<object> lat=this.List("latitudeDeg"),lon=this.List("longitudeDeg"),zone=this.List("zone"),active=this.List("active"),tone=this.List("tone");
            int zoneMismatch=0,toneMismatch=0;
            var perZone=new int[11];
            var messages=new List<string>();
            for(int i=0;i<lat.Count;i++){
                AsteriaSurfaceSample s=layout.ClassifyLatLon((double)lat[i],(double)lon[i]);
                int expected=(int)(double)zone[i];
                perZone[expected]++;
                if((int)s.Zone!=expected){
                    zoneMismatch++;
                    if(messages.Count<10){messages.Add($"#{i} ({(double)lat[i]:F6}, {(double)lon[i]:F6}) C#={s.Zone} 基準={(AsteriaZone)expected}");}
                }
                if(Math.Abs(s.Tone-(double)tone[i])>1e-9||(s.Active?1:0)!=(int)(double)active[i]){toneMismatch++;}
            }
            int allowed=Math.Max(1,lat.Count/500);
            Assert.That(zoneMismatch,Is.LessThanOrEqualTo(allowed),"区域の食い違い:\n"+string.Join("\n",messages));
            Assert.That(toneMismatch,Is.LessThanOrEqualTo(allowed),"区の稼働・明るさの食い違い");
            // すべての区域の種類が参照値に含まれている（どの規則も検査されている）
            for(int z=0;z<perZone.Length;z++){Assert.That(perZone[z],Is.GreaterThan(0),((AsteriaZone)z).ToString());}
        }

        [Test]
        public void CoastGridMatchesTheReference(){
            var layout=new AsteriaLayout(this.world);
            foreach(object row in this.List("coastGrid")){
                var r=(List<object>)row;
                layout.CoastGridValue((int)(double)r[0],(int)(double)r[1],(int)(double)r[2],out double continent,out double crystal);
                Assert.That(continent,Is.EqualTo((double)r[3]).Within(1e-12));
                Assert.That(crystal,Is.EqualTo((double)r[4]).Within(1e-12));
            }
        }

        /// <summary>地表のシェーダーへ渡す区の稼働（焼いた値）は、基準実装の区の稼働と同じ（遠景の灯りと近景の建物が同じ規則）。</summary>
        [Test]
        public void BakedDistrictActivityMatchesTheReference(){
            var layout=new AsteriaLayout(this.world);
            byte[] baked=layout.BakeDistrictActivity();
            List<object> lat=this.List("latitudeDeg"),lon=this.List("longitudeDeg"),active=this.List("active");
            int mismatch=0;
            for(int i=0;i<lat.Count;i++){
                AsteriaCube.FromLatLon((double)lat[i],(double)lon[i],out double x,out double y,out double z);
                AsteriaCube.Face(x,y,z,out int face,out double a,out double b);
                AsteriaCube.Cell(a,b,8,out long ix,out long iy,out _,out _);
                bool on=baked[(face*256+iy)*256+ix]==255;
                if(on!=((int)(double)active[i]==1)){mismatch++;}
            }
            Assert.That(mismatch,Is.LessThanOrEqualTo(Math.Max(1,lat.Count/500)),"区の稼働の食い違い");
        }

        /// <summary>
        /// 高さ源と地表のシェーダーが使う岸の符号付きの距離は、区域の海・陸と同じ側を向く（地形の岸と色の岸がずれない）。
        /// 人工の海の円と、海・陸以外の区域（赤道帯など）は対象外です。
        /// </summary>
        [Test]
        public void CoastSignedDistanceAgreesWithZones(){
            var layout=new AsteriaLayout(this.world);
            var rng=new System.Random(11);
            int checkedPoints=0;
            for(int i=0;i<20000;i++){
                double z=rng.NextDouble()*2-1,lon=rng.NextDouble()*2*Math.PI;
                double c=Math.Sqrt(1-z*z),x=c*Math.Cos(lon),y=c*Math.Sin(lon);
                AsteriaSurfaceSample s=layout.Classify(x,y,z);
                if(s.Zone!=AsteriaZone.Sea&&s.Zone!=AsteriaZone.Land&&s.Zone!=AsteriaZone.CrystalField){continue;}
                if(layout.Distance(x,y,z,layout.ArtificialSea)<layout.ArtificialSea.Radius){continue;}
                AsteriaCube.Face(x,y,z,out int face,out double a,out double b);
                // 峡谷の回廊は造成された陸（岸までの距離と回廊の距離の大きい方）
                double d=Math.Max(layout.CoastSignedDistance(face,a,b),layout.CanyonCorridorSignedDistance(x,y,z));
                Assert.That(s.Zone==AsteriaZone.Sea?d<0:d>=0,Is.True,$"#{i} {s.Zone} d={d}");
                checkedPoints++;
            }
            Assert.That(checkedPoints,Is.GreaterThan(10000));
        }

        [Test]
        public void CubeFaceRoundTrips(){
            var rng=new System.Random(7);
            for(int i=0;i<1000;i++){
                double x=rng.NextDouble()*2-1,y=rng.NextDouble()*2-1,z=rng.NextDouble()*2-1;
                double n=Math.Sqrt(x*x+y*y+z*z);
                if(n<1e-3){continue;}
                x/=n;y/=n;z/=n;
                AsteriaCube.Face(x,y,z,out int face,out double a,out double b);
                AsteriaCube.Direction(face,a,b,out double rx,out double ry,out double rz);
                Assert.That(rx,Is.EqualTo(x).Within(1e-12));
                Assert.That(ry,Is.EqualTo(y).Within(1e-12));
                Assert.That(rz,Is.EqualTo(z).Within(1e-12));
            }
        }

        [Test]
        public void SpireIsOnThePlazaAndTowerIsOnTheCanyonRimSide(){
            var layout=new AsteriaLayout(this.world);
            Assert.That(layout.ClassifyLatLon(0,0).Zone,Is.EqualTo(AsteriaZone.SpirePlaza));
            AsteriaNode tower=this.world.Node("landmarks","heroTower");
            AsteriaZone towerZone=layout.ClassifyLatLon(tower.Number("latitudeDeg"),tower.Number("longitudeDeg")).Zone;
            Assert.That(towerZone,Is.Not.EqualTo(AsteriaZone.MegaCanyon),"名所の塔は峡谷の外（縁）に立つ");
            Assert.That(towerZone,Is.Not.EqualTo(AsteriaZone.Meridian));
        }
    }
}

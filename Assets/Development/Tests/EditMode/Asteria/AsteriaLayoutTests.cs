using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 惑星配置の規則の C# 版（AsteriaLayout）が、基準実装（仕様/Asteria/blender/asteria_layout.py）と同じ結果を返すことを確かめます。
    /// 参照値は Fixtures/AsteriaLayoutReference.json（仕様/Asteria/tools/make_layout_fixture.py が生成）。
    /// 整数ハッシュは完全一致、ノイズは 1e-12 以内、区域は三角関数の最後の桁の差で区画の境目にある点だけ食い違ってよい（0.2% まで）。
    /// </summary>
    public sealed class AsteriaLayoutTests{
        private const string FixturePath="Assets/Development/Tests/EditMode/Asteria/Fixtures/AsteriaLayoutReference.json";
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

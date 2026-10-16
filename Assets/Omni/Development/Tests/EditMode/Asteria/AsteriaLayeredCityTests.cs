using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>レイヤードシティの形（AsteriaLayeredCityModel）が、寸法表と設計図 S08 の約束どおりであることを確かめます。</summary>
    public sealed class AsteriaLayeredCityTests{
        private AsteriaWorld world;
        private AsteriaLayeredCityModel model;
        private double pitch,plateSize,thickness,pylonSpacing;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            var layout=new AsteriaLayout(this.world);
            this.model=new AsteriaLayeredCityModel(this.world,new AsteriaHeightSource(this.world,layout));
            AsteriaNode lc=this.world.Node("landmarks","layeredCity");
            this.pitch=lc.Number("platePitch");
            this.plateSize=lc.Number("plateSize");
            this.thickness=lc.Number("plateThickness");
            this.pylonSpacing=lc.Number("pylonSpacing");
        }

        /// <summary>都市の平面座標（心射図法）と天体座標の方向は往復で一致し、中心は原点、平面の軸は東と北。</summary>
        [Test]
        public void PlaneMappingRoundTrips(){
            AsteriaNode lc=this.world.Node("landmarks","layeredCity");
            AsteriaFrames.BodyFromLatLon(lc.Number("latitudeDeg"),lc.Number("longitudeDeg"),out double cx,out double cy,out double cz);
            Assert.That(this.model.TryPlane(cx,cy,cz,out double x0,out double y0),Is.True);
            Assert.That(Math.Abs(x0)+Math.Abs(y0),Is.LessThan(1e-6));
            foreach((double x,double y) in new[]{(1000.0,0.0),(0.0,-2500.0),(-29000.0,17000.0),(40000.0,40000.0)}){
                this.model.Direction(x,y,out double bx,out double by,out double bz);
                Assert.That(this.model.TryPlane(bx,by,bz,out double rx,out double ry),Is.True);
                Assert.That(rx,Is.EqualTo(x).Within(1e-6));
                Assert.That(ry,Is.EqualTo(y).Within(1e-6));
            }
            // 東へ 1 km 進むと経度が増え、北へ進むと緯度が増える
            this.model.Direction(1000,0,out double ex,out double ey,out double ez);
            this.model.Direction(0,1000,out double nx,out double ny,out double nz);
            Assert.That(Math.Atan2(ex,ey)*180/Math.PI,Is.GreaterThan(lc.Number("longitudeDeg")));
            Assert.That(Math.Asin(nz)*180/Math.PI,Is.GreaterThan(lc.Number("latitudeDeg")));
        }

        /// <summary>光の井戸は設計図と同じ (gx + gy + 層) が 4 の倍数の所（負の番号も同じ規則）。</summary>
        [Test]
        public void WellsFollowTheSheetRule(){
            Assert.That(AsteriaLayeredCityModel.IsWell(0,0,0),Is.True);
            Assert.That(AsteriaLayeredCityModel.IsWell(-1,0,1),Is.True);
            Assert.That(AsteriaLayeredCityModel.IsWell(-3,0,1),Is.False);
            Assert.That(AsteriaLayeredCityModel.IsWell(2,1,1),Is.True);
            Assert.That(AsteriaLayeredCityModel.IsWell(2,1,2),Is.False);
        }

        /// <summary>板は層の高さ（上面）と厚さ、板の間隔の格子の上の大きさで、井戸と都市の外には無い。</summary>
        [Test]
        public void PlatesFollowTheTable([Values(0,-1,7,-14)]int tile){
            var plates=this.model.Plates(tile,tile/2);
            if(!this.model.TileTouchesCity(tile,tile/2)){Assert.That(plates,Is.Empty);return;}
            Assert.That(plates.Count,Is.GreaterThan(0));
            foreach(AsteriaLayeredCityModel.Block b in plates){
                int gx=(int)Math.Round(b.X/this.pitch),gy=(int)Math.Round(b.Y/this.pitch);
                Assert.That(b.X,Is.EqualTo(gx*this.pitch).Within(1e-9));
                Assert.That(b.Y,Is.EqualTo(gy*this.pitch).Within(1e-9));
                Assert.That(b.Level,Is.InRange(1,2));
                Assert.That(b.Y1,Is.EqualTo(this.model.Levels[b.Level]));
                Assert.That(b.Y1-b.Y0,Is.EqualTo(this.thickness));
                Assert.That(b.SizeX,Is.EqualTo(this.plateSize));
                Assert.That(AsteriaLayeredCityModel.IsWell(gx,gy,b.Level),Is.False);
                Assert.That(Math.Sqrt(b.X*b.X+b.Y*b.Y),Is.LessThanOrEqualTo(this.model.CityRadius-this.pitch/2));
            }
        }

        /// <summary>建物は層の上（上の層は板の上、縁から 15 m 内側）にあり、上の板の下面より 20 m 低く、柱に掛からず、互いに重ならない。</summary>
        [Test]
        public void BuildingsFitBetweenLevels([Values(0,3,-6)]int tile){
            var buildings=this.model.Buildings(tile,-tile);
            Assert.That(buildings.Count,Is.GreaterThan(50));
            IReadOnlyList<double> levels=this.model.Levels;
            foreach(AsteriaLayeredCityModel.Block b in buildings){
                double floor=levels[b.Level];
                double ceiling=b.Level+1<levels.Count?levels[b.Level+1]-this.thickness-AsteriaLayeredCityModel.HeadRoom:floor+AsteriaLayeredCityModel.TopLevelMaxHeight;
                Assert.That(b.Y1,Is.LessThanOrEqualTo(ceiling+1e-9),"上の板に当たらない");
                Assert.That(b.Y1-floor,Is.GreaterThanOrEqualTo(AsteriaLayeredCityModel.BuildingMinHeight-1e-9));
                int gx=(int)Math.Round(b.X/this.pitch),gy=(int)Math.Round(b.Y/this.pitch);
                Assert.That(Math.Abs(b.X-gx*this.pitch)+b.SizeX/2,Is.LessThanOrEqualTo(this.pitch/2-15+1e-9),"板の縁の内側");
                Assert.That(Math.Abs(b.Y-gy*this.pitch)+b.SizeY/2,Is.LessThanOrEqualTo(this.pitch/2-15+1e-9),"板の縁の内側");
                if(b.Level>0){Assert.That(this.model.HasPlate(gx,gy,b.Level),Is.True,"上の層の建物は板の上");}
                double px=Math.Round(b.X/this.pylonSpacing)*this.pylonSpacing,py=Math.Round(b.Y/this.pylonSpacing)*this.pylonSpacing;
                Assert.That(Math.Abs(b.X-px)>=b.SizeX/2+20||Math.Abs(b.Y-py)>=b.SizeY/2+20,Is.True,"柱に掛からない");
            }
            for(int i=0;i<buildings.Count;i++){
                for(int j=i+1;j<buildings.Count;j++){
                    AsteriaLayeredCityModel.Block a=buildings[i],c=buildings[j];
                    if(a.Level!=c.Level){continue;}
                    bool apart=Math.Abs(a.X-c.X)>=(a.SizeX+c.SizeX)/2-1e-6||Math.Abs(a.Y-c.Y)>=(a.SizeY+c.SizeY)/2-1e-6;
                    Assert.That(apart,Is.True,$"建物 {i} と {j} が重なる");
                }
            }
        }

        /// <summary>区画のメッシュは決定論的で、頂点は区画のまわり（板は区画の境をまたぐ）と、地面の下 10 m 〜 最上層の建物の上に収まる。</summary>
        [Test]
        public void TileMeshIsDeterministicAndBounded(){
            Mesh first=this.model.BuildTile(1,-2).Build("LayeredTestA",this.world.PlanetRadius);
            Mesh second=this.model.BuildTile(1,-2).Build("LayeredTestB",this.world.PlanetRadius);
            try{
                Assert.That(second.vertexCount,Is.EqualTo(first.vertexCount));
                Assert.That(second.bounds,Is.EqualTo(first.bounds));
                Assert.That(first.vertexCount,Is.InRange(1000,40000));
                Bounds b=first.bounds;
                double reach=AsteriaLayeredCityModel.TileSize/2+this.pitch;
                Assert.That(Math.Max(Math.Max(-b.min.x,b.max.x),Math.Max(-b.min.z,b.max.z)),Is.LessThan(reach));
                Assert.That(b.min.y,Is.GreaterThan(-AsteriaLayeredCityModel.FootingDepth-2));
                Assert.That(b.max.y,Is.LessThanOrEqualTo(this.model.Levels[2]+AsteriaLayeredCityModel.TopLevelMaxHeight+1e-3));
            }finally{
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }
    }
}

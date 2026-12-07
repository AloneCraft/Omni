using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.Earth.Tests{
    /// <summary>
    /// 地表の岩(EarthGroundScatterModel・EarthGroundScatter): 区画の番号と方向が往復すること。同じ区画に同じ岩を返すこと。
    /// 海と海岸には置かず、山地ほど多いこと。岩が区画の中にあり、足元が地表の高さの上にあること。メッシュの面が外を向くこと。
    /// 作る範囲が画素で決まり、最小〜最大に収まること。
    /// </summary>
    public sealed class EarthScatterTests{
        private static EarthGroundScatterModel Model(float heightMeters){
            const int width=16,rows=8;
            var values=new float[width*rows];
            for(int i=0;i<values.Length;i++){values[i]=heightMeters;}
            var heights=new EarthReliefHeightProvider(new PlanetEquirectangularHeightProvider(values,width,rows,EarthDefinition.RadiusMeters));
            return new EarthGroundScatterModel(heights,EarthDefinition.RadiusMeters);
        }

        private static long KeyNear(double latitude,double longitude){
            EarthDefinition.Direction(latitude,longitude,out double x,out double y,out double z);
            return EarthGroundScatterModel.KeyAt(x,y,z);
        }

        [Test]
        public void TileKey_RoundTripsThroughDirections_OnEveryFace(){
            var random=new System.Random(7);
            for(int i=0;i<600;i++){
                // 全ての面と、面の端に近い区画を含める
                double x=random.NextDouble()*2-1,y=random.NextDouble()*2-1,z=random.NextDouble()*2-1;
                double length=Math.Sqrt(x*x+y*y+z*z);
                if(length<1e-3){continue;}
                long key=EarthGroundScatterModel.KeyAt(x/length,y/length,z/length);
                double u=0.05+0.9*random.NextDouble(),v=0.05+0.9*random.NextDouble();
                EarthGroundScatterModel.Direction(key,u,v,out double dx,out double dy,out double dz);
                Assert.That(Math.Sqrt(dx*dx+dy*dy+dz*dz),Is.EqualTo(1).Within(1e-12));
                Assert.That(EarthGroundScatterModel.KeyAt(dx,dy,dz),Is.EqualTo(key),"区画の中の点が、別の区画の番号になった");
            }
        }

        [Test]
        public void TileSize_IsAboutSeventySixMeters(){
            var model=Model(3000);
            Assert.That(model.TileSize,Is.EqualTo(76.3).Within(0.5));
            // 面の中心と角の区画で、隣の区画の中心との距離は TileSize 以下(半対角線の上限が成り立つ)
            foreach(double latitude in new[]{0.0,35.26,44.0,89.0}){
                long key=KeyNear(latitude,45);
                EarthGroundScatterModel.FromKey(key,out int face,out int ix,out int iy);
                int nx=ix+1<EarthGroundScatterModel.TilesPerFace?ix+1:ix-1;
                EarthGroundScatterModel.Center(key,out double ax,out double ay,out double az);
                EarthGroundScatterModel.Center(EarthGroundScatterModel.Key(face,nx,iy),out double bx,out double by,out double bz);
                Assert.That(model.SurfaceDistance(ax,ay,az,bx,by,bz),Is.LessThanOrEqualTo(model.TileSize*1.0001));
            }
        }

        [Test]
        public void Rocks_AreDeterministic(){
            var a=Model(2800);var b=Model(2800);
            long key=KeyNear(46.5,9.5);
            List<EarthGroundScatterModel.Rock> first=a.Rocks(key),second=b.Rocks(key);
            Assert.That(first.Count,Is.GreaterThan(0));
            Assert.That(second.Count,Is.EqualTo(first.Count));
            for(int i=0;i<first.Count;i++){
                Assert.That(second[i].X,Is.EqualTo(first[i].X));
                Assert.That(second[i].Radius,Is.EqualTo(first[i].Radius));
                Assert.That(second[i].Seed,Is.EqualTo(first[i].Seed));
            }
        }

        [Test]
        public void Ocean_HasNoRocks(){
            var model=Model(0);
            for(int i=0;i<40;i++){Assert.That(model.Rocks(KeyNear(-40+i*2.1,-170+i*8.3)).Count,Is.EqualTo(0));}
        }

        [Test]
        public void Mountains_HaveMoreRocksThanLowlands(){
            var mountain=Model(3000);var lowland=Model(150);
            int mountainCount=0,lowlandCount=0;
            for(int i=0;i<60;i++){
                long key=KeyNear(10+i*0.37,20+i*0.53);
                mountainCount+=mountain.Rocks(key).Count;
                lowlandCount+=lowland.Rocks(key).Count;
            }
            Assert.That(lowlandCount,Is.GreaterThan(0));
            Assert.That(mountainCount,Is.GreaterThan(lowlandCount*3),"山地の岩は、低い平地より多い");
        }

        [Test]
        public void Rocks_StayInTheirTile_AndStandOnTheGround(){
            var model=Model(2800);
            for(int i=0;i<20;i++){
                long key=KeyNear(-50+i*5.1,-120+i*11.7);
                foreach(EarthGroundScatterModel.Rock rock in model.Rocks(key)){
                    double r=Math.Sqrt(rock.X*rock.X+rock.Y*rock.Y+rock.Z*rock.Z);
                    double x=rock.X/r,y=rock.Y/r,z=rock.Z/r;
                    Assert.That(EarthGroundScatterModel.KeyAt(x,y,z),Is.EqualTo(key));
                    Assert.That(r-EarthDefinition.RadiusMeters,Is.EqualTo(model.GroundMeters(x,y,z)).Within(1e-3),"足元は地表の高さの正本の上");
                    Assert.That(rock.Radius,Is.InRange((float)EarthGroundScatterModel.RockRadiusMin,(float)EarthGroundScatterModel.BoulderRadiusMax));
                }
            }
        }

        [Test]
        public void TileMesh_FacesPointOutward_AndCarryTheFoot(){
            var model=Model(3000);
            long key=KeyNear(46.5,9.5);
            EarthGroundScatterModel.MeshData data=model.BuildTile(key,out EarthGroundScatterModel.Frame frame);
            Assert.That(data.RockCount,Is.GreaterThan(0));
            // 岩の頂点(三角形ごとに 3 つ)と、影の四角形の頂点(1 つに 4 つ、三角形 2 つ)
            Assert.That(data.Positions.Count,Is.EqualTo(data.Indices.Count+data.ShadowIndices.Count/6*4));
            Assert.That(data.ShadowIndices.Count,Is.GreaterThan(0),"大きな岩は影を落とす");
            Assert.That(data.Normals.Count,Is.EqualTo(data.Positions.Count));
            Assert.That(data.Rock.Count,Is.EqualTo(data.Positions.Count));
            var volumes=new Dictionary<Vector4,double>();
            for(int i=0;i<data.Indices.Count;i+=3){
                Vector3 a=data.Positions[data.Indices[i]],b=data.Positions[data.Indices[i+1]],c=data.Positions[data.Indices[i+2]];
                Vector4 rock=data.Rock[data.Indices[i]];
                Vector3 foot=new Vector3(rock.x,rock.y,rock.z);
                // 頂点の法線は、三角形の巻き方(Unity の表)の向きから 25 度以内(なめらかな所は周りの面の平均、角は面の向き)で、長さ 1
                Vector3 cross=Vector3.Cross(b-a,c-a).normalized;
                for(int j=0;j<3;j++){
                    Assert.That(Vector3.Dot(cross,data.Normals[data.Indices[i+j]]),Is.GreaterThan(0.9f));
                    Assert.That(data.Normals[data.Indices[i+j]].magnitude,Is.EqualTo(1f).Within(1e-4f));
                }
                // 頂点は岩の大きさの中(足元からの距離は半径の 1.6 倍以内: 膨らみとゆらし 1.19 倍 + 沈める 0.4 倍)
                Assert.That((a-foot).magnitude,Is.LessThan(rock.w*1.6f+1e-3f));
                Assert.That(float.IsFinite(a.x)&&float.IsFinite(a.y)&&float.IsFinite(a.z),Is.True);
                // 岩ごとの符号付きの体積(足元を原点に)。閉じた形の面が全部外を向いていれば正。
                Vector3 pa=a-foot,pb=b-foot,pc=c-foot;
                volumes.TryGetValue(rock,out double volume);
                volumes[rock]=volume+Vector3.Dot(pa,Vector3.Cross(pb,pc))/6.0;
            }
            Assert.That(volumes.Count,Is.EqualTo(data.RockCount));
            foreach(KeyValuePair<Vector4,double> pair in volumes){
                Assert.That(pair.Value,Is.GreaterThan(0),"面が内を向いている岩がある(半径 "+pair.Key.w+" m)");
            }
            // 足元の点は区画の局所座標で、区画の中(中心から半対角線以内、高さは地形の起伏の程度)
            Vector4 first=data.Rock[0];
            Assert.That(new Vector2(first.x,first.z).magnitude,Is.LessThan((float)model.TileHalfDiagonal+1f));
        }

        [Test]
        public void Range_FollowsPixels_WithinTheLimits(){
            double fov=55*Math.PI/180;
            double range720=EarthGroundScatter.RangeFor(fov,720);
            double range1440=EarthGroundScatter.RangeFor(fov,1440);
            Assert.That(range720,Is.InRange(EarthGroundScatter.MinimumRange,EarthGroundScatter.MaximumRange));
            // VirtualObjectSelector の中は float の計算なので、割合で 1e-5 まで許す
            Assert.That(range1440,Is.EqualTo(Math.Min(range720*2,EarthGroundScatter.MaximumRange)).Within(1e-3).Percent,"画面の高さが 2 倍なら、同じ画素に見える距離も 2 倍");
            Assert.That(EarthGroundScatter.RangeFor(fov,10),Is.EqualTo(EarthGroundScatter.MinimumRange));
            Assert.That(EarthGroundScatter.RangeFor(fov,0),Is.EqualTo(EarthGroundScatter.MaximumRange));
        }
    }
}

using System;
using NUnit.Framework;
using Omni.EarthToMoon.Editor;
using UnityEditor;
using UnityEngine;
using global::VirtualGeometry.World;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// 地球の表面(EarthToMoonEarthSurface)を検証します。地球はVG(Virtual Geometry)の地形で描き、高さの正本(GEBCOの陸標高をVGの供給元で補間し、
    /// 島の層を重ねたもの)を、描画・接地・Cellを作るワーカースレッドが共有します。
    /// </summary>
    public sealed class EarthToMoonEarthSurfaceTests{
        private static float[] LoadHeights(){
            var asset=AssetDatabase.LoadAssetAtPath<TextAsset>(EarthToMoonSceneBuilder.EarthHeightPath);
            Assert.That(asset,Is.Not.Null,EarthToMoonSceneBuilder.EarthHeightPath);
            return asset.GetData<float>().ToArray();
        }

        private static double Radius=>EarthToMoonMath.Read(EarthToMoonMath.EarthRadius);

        [Test]
        public void HeightSourceIsThreadSafeAndAnswersTheSameOnEveryThread(){
            float[] heights=LoadHeights();
            IThreadSafePlanetHeightProvider source=EarthToMoonEarthSurface.CreateHeightSource(heights,EarthToMoonSceneBuilder.EarthHeightWidth,EarthToMoonSceneBuilder.EarthHeightRows,Radius,false,default,"");
            //日本付近、ヒマラヤ、太平洋の3点。どの点・どのスレッドでも同じ値
            var points=new[]{new Vector3(0.7f,-0.4f,0.6f),new Vector3(0.1f,0.4f,0.9f),new Vector3(-0.9f,-0.2f,0.1f)};
            var worker=new double[points.Length];
            var thread=new System.Threading.Thread(()=>{
                for(int i=0;i<points.Length;i++){var u=points[i].normalized;worker[i]=source.SampleHeightMeters(u.x,u.y,u.z,1000);}
            });
            thread.Start();thread.Join();
            for(int i=0;i<points.Length;i++){
                var u=points[i].normalized;
                Assert.That(worker[i],Is.EqualTo(source.SampleHeightMeters(u.x,u.y,u.z,1000)),"別スレッドの値が違います: "+i);
            }
        }

        [Test]
        public void HeightsFollowTheGridInTheEarthBodyFrame(){
            // 地球の天体座標は +Z 北極、+Y 経度 0、+X 東経 90 度。格子は北の行から南へ、経度 -180 度の列から東へ。
            float[] heights=LoadHeights();
            int width=EarthToMoonSceneBuilder.EarthHeightWidth,rows=EarthToMoonSceneBuilder.EarthHeightRows;
            IThreadSafePlanetHeightProvider source=EarthToMoonEarthSurface.CreateHeightSource(heights,width,rows,Radius,false,default,"");
            var rnd=new System.Random(11);
            int checkedCount=0;
            for(int k=0;k<200;k++){
                int column=rnd.Next(width),row=1+rnd.Next(rows-2);
                double lon=((column+0.5)/width-0.5)*2*Math.PI,lat=(0.5-(row+0.5)/rows)*Math.PI;
                double x=Math.Sin(lon)*Math.Cos(lat),y=Math.Cos(lon)*Math.Cos(lat),z=Math.Sin(lat);
                // 格子点(画素の中心)では格子の値そのもの(間隔 0 は元の格子の補間)。
                Assert.That(source.SampleHeightMeters(x,y,z,0),Is.EqualTo(heights[row*width+column]).Within(1e-3),"列 "+column+"、行 "+row);
                checkedCount++;
            }
            Assert.That(checkedCount,Is.EqualTo(200));
        }

        [Test]
        public void SeaLevelIsZeroOverTheOceanAndThePadIsAtItsElevation(){
            var island=AssetDatabase.LoadAssetAtPath<TextAsset>(EarthToMoonSceneBuilder.IslandHeightsPath);
            Assert.That(island,Is.Not.Null);
            IThreadSafePlanetHeightProvider source=EarthToMoonEarthSurface.CreateHeightSource(LoadHeights(),EarthToMoonSceneBuilder.EarthHeightWidth,EarthToMoonSceneBuilder.EarthHeightRows,
                Radius,true,island.GetData<float>(),"test");
            //太平洋の真ん中は海面0(GEBCOの陸標高だけを正本にし、海底は0で頭打ち)
            var u=new Vector3(-0.8f,-0.3f,0.0f).normalized;
            Assert.That(source.SampleHeightMeters(u.x,u.y,u.z,0),Is.EqualTo(0).Within(1e-6));
            //島のアンカー(施設パッド)は海抜 12 m
            PlanetDouble3 anchor=EarthToMoonIslandHeight.AnchorDirection();
            Assert.That(source.SampleHeightMeters(anchor.X,anchor.Y,anchor.Z,0),Is.EqualTo(EarthToMoonRideModel.EarthPadElevation).Within(1e-6));
        }
    }
}

using System;
using NUnit.Framework;
using Omni.Earth.Demo;
using Omni.Earth.Editor;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.Earth.Tests{
    /// <summary>地球の向き(+Y 北極、+X 経度 0、+Z 東経 90 度)と、画像・標高・カメラの式が同じ向きを使うことを確かめる。</summary>
    public sealed class EarthFrameTests{
        [Test]
        public void Direction_FollowsTheVirtualGeometryAxes(){
            EarthDefinition.Direction(0,0,out double x,out double y,out double z);
            Assert.That(new[]{x,y,z},Is.EqualTo(new[]{1.0,0.0,0.0}).Within(1e-12),"経度 0・緯度 0 は +X");
            EarthDefinition.Direction(0,90,out x,out y,out z);
            Assert.That(new[]{x,y,z},Is.EqualTo(new[]{0.0,0.0,1.0}).Within(1e-12),"東経 90 度は +Z");
            EarthDefinition.Direction(90,0,out x,out y,out z);
            Assert.That(new[]{x,y,z},Is.EqualTo(new[]{0.0,1.0,0.0}).Within(1e-12),"北極は +Y");
        }

        [Test]
        public void Uv_PlacesLongitudeZeroAtTheImageCenterAndNorthAtTheTop(){
            EarthDefinition.Direction(0,0,out double x,out double y,out double z);
            EarthDefinition.UvFromDirection(x,y,z,out double u,out double v);
            Assert.That(u,Is.EqualTo(0.5).Within(1e-12));
            Assert.That(v,Is.EqualTo(0.5).Within(1e-12));
            EarthDefinition.Direction(0,90,out x,out y,out z);
            EarthDefinition.UvFromDirection(x,y,z,out u,out v);
            Assert.That(u,Is.EqualTo(0.75).Within(1e-12),"東は画像の右");
            EarthDefinition.Direction(60,-120,out x,out y,out z);
            EarthDefinition.UvFromDirection(x,y,z,out u,out v);
            Assert.That(u,Is.EqualTo(0.5-120.0/360.0).Within(1e-12));
            Assert.That(v,Is.EqualTo(0.5+60.0/180.0).Within(1e-12),"北は画像の上(v が大きい)");
        }

        // 標高の実データを、画像と同じ向きで読めること。ヒマラヤは高く、太平洋の中央は海(0)。
        [Test]
        public void Heights_ReadKnownPlacesInTheSameFrame(){
            var asset=AssetDatabase.LoadAssetAtPath<TextAsset>(EarthSceneBuilder.HeightPath);
            Assert.That(asset!=null,Is.True,"標高のデータが必要: "+EarthSceneBuilder.HeightPath);
            float[] values=asset.GetData<float>().ToArray();
            Assert.That(values.Length,Is.EqualTo(EarthDefinition.HeightWidth*EarthDefinition.HeightRows));
            var heights=new PlanetEquirectangularHeightProvider(values,EarthDefinition.HeightWidth,EarthDefinition.HeightRows,EarthDefinition.RadiusMeters);
            Assert.That(Sample(heights,28.0,86.9),Is.GreaterThan(4000.0),"ヒマラヤ(北緯 28 度、東経 86.9 度)");
            Assert.That(Sample(heights,-16.5,-68.2),Is.GreaterThan(3000.0),"アンデス(南緯 16.5 度、西経 68.2 度)");
            Assert.That(Sample(heights,0.0,-150.0),Is.EqualTo(0.0).Within(1e-6),"太平洋の中央は海面");
            Assert.That(Sample(heights,-40.0,-20.0),Is.EqualTo(0.0).Within(1e-6),"南大西洋は海面");
        }

        private static double Sample(IPlanetHeightProvider heights,double latitude,double longitude){
            EarthDefinition.Direction(latitude,longitude,out double x,out double y,out double z);
            return heights.SampleHeightMeters(x,y,z,0);
        }

        [Test]
        public void ViewVectors_AreOrthonormal_AndStraightDownLooksAtTheCenter(){
            foreach(double[] p in EarthOrbitCamera.Presets){
                EarthOrbitCamera.ViewVectors(p[0],p[1],p[3],p[4],out var outward,out var forward,out var up);
                Assert.That(Dot(forward,forward),Is.EqualTo(1.0).Within(1e-12));
                Assert.That(Dot(up,up),Is.EqualTo(1.0).Within(1e-12));
                Assert.That(Dot(forward,up),Is.EqualTo(0.0).Within(1e-12));
                Assert.That(Dot(outward,outward),Is.EqualTo(1.0).Within(1e-12));
            }
            EarthOrbitCamera.ViewVectors(35,139,0,-90,out var o,out var f,out var u);
            Assert.That(Dot(f,o),Is.EqualTo(-1.0).Within(1e-12),"俯角 −90 度は真下");
        }

        // 真下を見て北を上にしたとき、東が画面の右に来る(左右が反転しない)。Unity の左手系では 右 = 上 × 前。
        [Test]
        public void LookingDownWithNorthUp_PutsEastOnTheRight(){
            EarthOrbitCamera.ViewVectors(0,0,0,-90,out _,out var forward,out var up);
            Vector3 right=Vector3.Cross(new Vector3((float)up.X,(float)up.Y,(float)up.Z),new Vector3((float)forward.X,(float)forward.Y,(float)forward.Z));
            Assert.That(up.Y,Is.EqualTo(1.0).Within(1e-12),"北が上");
            Assert.That(right.z,Is.EqualTo(1f).Within(1e-6f),"東(+Z)が右");
        }

        [Test]
        public void SunDirection_PointsFromTheSubsolarPoint(){
            var go=new GameObject("EarthFrameTests sun");
            try{
                var light=go.AddComponent<Light>();
                EarthSceneBuilder.SetSunDirection(light,10,30);
                EarthDefinition.Direction(10,30,out double x,out double y,out double z);
                Vector3 toSun=-light.transform.forward;
                Assert.That(toSun.x,Is.EqualTo((float)x).Within(1e-5f));
                Assert.That(toSun.y,Is.EqualTo((float)y).Within(1e-5f));
                Assert.That(toSun.z,Is.EqualTo((float)z).Within(1e-5f));
            }finally{
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static double Dot(EarthOrbitCamera.Vector3d a,EarthOrbitCamera.Vector3d b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    }
}

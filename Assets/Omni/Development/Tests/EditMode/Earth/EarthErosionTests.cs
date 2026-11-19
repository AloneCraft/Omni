using System;
using NUnit.Framework;
using Omni.Earth.Editor;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.Earth.Tests{
    /// <summary>降りる場所の周りの侵食(EarthErosionPatch・EarthErosionSimulator)。</summary>
    public sealed class EarthErosionTests{
        private static EarthErosionSettings Small(){
            return new EarthErosionSettings{Points=129,CellMeters=4,CoarseRatio=4,CoarseIterations=60,FineIterations=30,FeatherMeters=100};
        }

        private static EarthErosionPatch Patch(EarthErosionSettings settings,Func<int,int,float> height){
            int n=settings.Points;
            var h=new float[n*n];
            for(int r=0;r<n;r++){for(int c=0;c<n;c++){h[r*n+c]=height(r,c);}}
            return new EarthErosionPatch(settings,h,new float[n*n],new float[n*n]);
        }

        [Test]
        public void FrameIsCenteredAndSquareInMeters(){
            var s=Small();
            EarthErosionPatch.Frame(s,out double north,out double west,out double latStep,out double lonStep);
            double perDegree=Math.PI/180.0*EarthDefinition.RadiusMeters;
            Assert.That(latStep*perDegree,Is.EqualTo(4).Within(1e-9));
            Assert.That(lonStep*perDegree*Math.Cos(s.CenterLatitude*Math.PI/180.0),Is.EqualTo(4).Within(1e-9));
            EarthErosionPatch.PointLatitudeLongitude(s,64,64,out double lat,out double lon);
            Assert.That(lat,Is.EqualTo(s.CenterLatitude).Within(1e-12));
            Assert.That(lon,Is.EqualTo(s.CenterLongitude).Within(1e-12));
        }

        [Test]
        public void SampleReproducesPointsAndPlanesAtEverySpacing(){
            var s=Small();
            // 東へ 1 点ごとに 0.5 m 上がる平面(双三次と段の平均は平面を保つ)
            var patch=Patch(s,(r,c)=>1000f+0.5f*c);
            EarthErosionPatch.PointLatitudeLongitude(s,40,50,out double lat,out double lon);
            Assert.That(patch.SampleHeight(lat,lon,0),Is.EqualTo(1025).Within(1e-3));
            EarthErosionPatch.PointLatitudeLongitude(s,40.5,50.25,out lat,out lon);
            // (この小さな格子では、粗い段の端が近いので 16 m まで)
            foreach(double spacing in new[]{0.0,4,6,16}){
                Assert.That(patch.SampleHeight(lat,lon,spacing),Is.EqualTo(1025.125).Within(1e-2),"spacing "+spacing);
            }
        }

        [Test]
        public void CoarseSpacingSmoothsShortRidges(){
            var s=Small();
            // 2 点おきの縞(波長 8 m)。メッシュの間隔 64 m では読まない(平均に近い)
            var patch=Patch(s,(r,c)=>(c&1)==0?10f:0f);
            EarthErosionPatch.PointLatitudeLongitude(s,64,64,out double lat,out double lon);
            Assert.That(patch.SampleHeight(lat,lon,0),Is.EqualTo(10).Within(1e-3));
            Assert.That(patch.SampleHeight(lat,lon,64),Is.EqualTo(5).Within(0.5));
        }

        [Test]
        public void EdgeWeightIsZeroAtEdgeAndOneInside(){
            var s=Small();
            var patch=Patch(s,(r,c)=>0f);
            Assert.That(patch.EdgeWeight(patch.North,s.CenterLongitude),Is.EqualTo(0).Within(1e-9));
            Assert.That(patch.EdgeWeight(s.CenterLatitude,patch.West),Is.EqualTo(0).Within(1e-9));
            Assert.That(patch.EdgeWeight(s.CenterLatitude,s.CenterLongitude),Is.EqualTo(1));
            Assert.That(patch.EdgeWeight(patch.North+0.01,s.CenterLongitude),Is.EqualTo(0));
        }

        [Test]
        public void SettingsRejectGridsThatDoNotDivide(){
            var s=Small();
            Assert.That(s.Validate(),Is.Null);
            s.Points=130;
            Assert.That(s.Validate(),Is.Not.Null);
        }

        // 中心が高い円錐(GPU の計算の入力)。
        private sealed class Cone:IPlanetHeightProvider{
            private readonly EarthErosionSettings settings;
            public Cone(EarthErosionSettings settings){this.settings=settings;}
            public double MaximumAbsoluteHeightMeters=>3000;
            public double SampleHeightMeters(double x,double y,double z,double spacing){
                EarthRegionMath.LatitudeLongitude(x,y,z,out double lat,out double lon);
                double perDegree=Math.PI/180.0*EarthDefinition.RadiusMeters;
                double north=(lat-this.settings.CenterLatitude)*perDegree,east=(lon-this.settings.CenterLongitude)*perDegree*Math.Cos(lat*Math.PI/180.0);
                return 2000-0.6*Math.Sqrt(north*north+east*east);
            }
        }

        [Test]
        public void GpuErosionIsFiniteDeterministicAndCutsTheSlope(){
            if(!EarthErosionSimulator.Supported){Assert.Ignore("計算シェーダーが使えない Editor では確かめられません。");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(EarthSceneBuilder.ErosionShaderPath);
            Assert.That(shader,Is.Not.Null);
            var s=Small();
            var cone=new Cone(s);
            EarthErosionPatch a=EarthErosionSimulator.Run(shader,s,cone,"test-a",out string failure);
            Assert.That(a,Is.Not.Null,failure);
            EarthErosionPatch b=EarthErosionSimulator.Run(shader,s,cone,"test-b",out failure);
            Assert.That(b,Is.Not.Null,failure);
            int n=s.Points;
            double maxChange=0;bool anyLoose=false;
            for(int r=0;r<n;r++){
                for(int c=0;c<n;c++){
                    Assert.That(a.HeightAt(r,c),Is.EqualTo(b.HeightAt(r,c)),"同じ入力からは同じ結果 "+r+","+c);
                    Assert.That(float.IsFinite(a.LooseAt(r,c))&&a.LooseAt(r,c)>=0,Is.True);
                    Assert.That(a.FlowAt(r,c),Is.InRange(0f,1f));
                    EarthErosionPatch.PointLatitudeLongitude(s,r,c,out double lat,out double lon);
                    double la=lat*Math.PI/180.0,lo=lon*Math.PI/180.0;
                    double original=cone.SampleHeightMeters(Math.Cos(la)*Math.Cos(lo),Math.Sin(la),Math.Cos(la)*Math.Sin(lo),0);
                    maxChange=Math.Max(maxChange,Math.Abs(a.HeightAt(r,c)-original));
                    anyLoose|=a.LooseAt(r,c)>0;
                }
            }
            Assert.That(maxChange,Is.GreaterThan(0.01),"侵食で高さが変わる");
            Assert.That(maxChange,Is.LessThan(100),"侵食で山が崩れ去らない");
            // 頂より高くはならない(細かい溝のきっかけの起伏 0.6 m の分を除く)
            Assert.That(a.MaximumHeight,Is.LessThanOrEqualTo(2002f));
        }
    }
}

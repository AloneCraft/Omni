using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Earth2.Tests{
    /// <summary>
    /// Earth2 の地面の高さの式(Earth2HeightModel と Earth2Height.hlsl)を確かめる。
    /// ノイズの勾配が値の変化と合うこと、実際の地形(ヒマラヤは高く、海は 0 m)、GPU と CPU が同じ点で同じ高さを答えること(0.5 m 以内。カメラが地面にもぐらないため)。
    /// </summary>
    public sealed class Earth2HeightTests{
        private const string HeightPath="Assets/Omni/Demos/Shared/Earth/Data/earth-gebco08-2880x1440-meters.bytes";
        private const string ProbePath="Assets/Omni/Development/Tests/EditMode/Earth2/Earth2HeightProbe.compute";
        private static Earth2HeightModel model;

        private static Earth2HeightModel Model(){
            if(model!=null){return model;}
            var data=AssetDatabase.LoadAssetAtPath<TextAsset>(HeightPath);
            Assert.IsNotNull(data,"標高のデータが無い: "+HeightPath);
            model=Earth2HeightModel.FromBytes(data.bytes,Omni.Earth.EarthDefinition.HeightWidth,Omni.Earth.EarthDefinition.HeightRows,Omni.Earth.EarthDefinition.RadiusMeters);
            return model;
        }

        private static double3 Direction(double latitude,double longitude){
            double la=math.radians(latitude),lo=math.radians(longitude);
            return new double3(math.cos(la)*math.cos(lo),math.sin(la),math.cos(la)*math.sin(lo));
        }

        [Test]
        public void NoiseGradientMatchesFiniteDifferences(){
            var random=new System.Random(7);
            for(int n=0;n<200;n++){
                var p=new double3(random.NextDouble()*2000-1000,random.NextDouble()*2000-1000,random.NextDouble()*2000-1000);
                double value=Earth2HeightModel.Noise(p,out double3 gradient);
                Assert.LessOrEqual(Math.Abs(value),1.5,"ノイズの値が大きすぎる");
                const double h=1e-5;
                for(int axis=0;axis<3;axis++){
                    double3 d=0;d[axis]=h;
                    double numeric=(Earth2HeightModel.Noise(p+d,out _)-Earth2HeightModel.Noise(p-d,out _))/(2*h);
                    Assert.AreEqual(numeric,gradient[axis],1e-5,"勾配が値の変化と合わない axis="+axis);
                }
            }
        }

        [Test]
        public void NoiseRepeatsOnlyAfterTheLatticePeriod(){
            var p=new double3(12.3,45.6,78.9);
            double a=Earth2HeightModel.Noise(p,out _);
            Assert.AreEqual(a,Earth2HeightModel.Noise(p+new double3(Earth2HeightModel.LatticePeriod,0,0),out _),1e-9,"格子の周期で同じ値");
            Assert.AreNotEqual(a,Earth2HeightModel.Noise(p+new double3(17,0,0),out _),"周期より短いずれでは違う値");
        }

        [Test]
        public void RealContinentsAndOceansAreKept(){
            Earth2HeightModel heights=Model();
            double himalaya=heights.SurfaceHeight(Direction(27.99,86.93)*heights.Radius);
            double pacific=heights.Height(Direction(10,-150)*heights.Radius,0);
            // この標高のデータ(GEBCO 08 の陸の標高)は海の深さを持たず、海は 0 m(2026-11-22 に確かめた: 最小 0、最大 約 6,238 m)。
            double sahara=heights.SurfaceHeight(Direction(23,10)*heights.Radius);
            TestContext.WriteLine("himalaya="+himalaya+" pacific="+pacific+" sahara="+sahara+" gebcoSlope="+heights.GebcoSlope);
            Assert.Greater(himalaya,3000,"ヒマラヤが高くない");
            Assert.AreEqual(0,pacific,1e-9,"海は 0 m");
            Assert.AreEqual(0,heights.SurfaceHeight(Direction(10,-150)*heights.Radius),1e-9,"海は海面にそろえる");
            Assert.Greater(sahara,0,"サハラが陸でない");
        }

        /// <summary>
        /// 地域の癖(Earth2HeightModel.Character)が、世界の中で地域ごとに違い(まるい丘の所と岩山の所がある)、
        /// 近く(約 50 km)ではほとんど変わらず(1 か所が多様すぎない)、値の範囲が決めた範囲に収まる(高さの範囲の見積もりが成り立つ)。
        /// </summary>
        [Test]
        public void RegionalCharacterVariesByRegionAndSmoothly(){
            var random=new System.Random(5);
            double minRidge=9,maxRidge=-9,minAmp=9,maxAmp=-9,minHurst=9,maxHurst=-9,worstLocalRidge=0,worstLocalAmp=0;
            for(int n=0;n<4000;n++){
                double la=Math.Asin(2*random.NextDouble()-1),lo=(random.NextDouble()*2-1)*Math.PI;
                double3 up=new double3(Math.Cos(la)*Math.Cos(lo),Math.Sin(la),Math.Cos(la)*Math.Sin(lo));
                Earth2HeightModel.Character(up,out double ridge,out double amp,out double hurst);
                minRidge=Math.Min(minRidge,ridge);maxRidge=Math.Max(maxRidge,ridge);
                minAmp=Math.Min(minAmp,amp);maxAmp=Math.Max(maxAmp,amp);
                minHurst=Math.Min(minHurst,hurst);maxHurst=Math.Max(maxHurst,hurst);
                // 約 50 km 東の点との差
                double3 east=math.normalize(math.cross(new double3(0,1,0),up));
                double3 near=math.normalize(up+east*(50000.0/Omni.Earth.EarthDefinition.RadiusMeters));
                Earth2HeightModel.Character(near,out double ridge2,out double amp2,out _);
                worstLocalRidge=Math.Max(worstLocalRidge,Math.Abs(ridge-ridge2));worstLocalAmp=Math.Max(worstLocalAmp,Math.Abs(amp-amp2));
            }
            Assert.GreaterOrEqual(minRidge,0.1-1e-9);Assert.LessOrEqual(maxRidge,1.0+1e-9);
            Assert.GreaterOrEqual(minAmp,0.6-1e-9);Assert.LessOrEqual(maxAmp,1.0+1e-9);
            Assert.GreaterOrEqual(minHurst,-1e-9);Assert.LessOrEqual(maxHurst,0.15+1e-9);
            // 地域ごとに違う: どの値も、ほぼ全範囲を使う
            Assert.Less(minRidge,0.3,"まるい丘の地域がある");Assert.Greater(maxRidge,0.8,"岩山の地域がある");
            Assert.Less(minAmp,0.72);Assert.Greater(maxAmp,0.9);
            Assert.Less(minHurst,0.03);Assert.Greater(maxHurst,0.12);
            // 近くでは滑らか(50 km で全範囲の 1/4 以上は変わらない)
            Assert.Less(worstLocalRidge,0.25,"50 km 先で尾根の強さが急に変わる");Assert.Less(worstLocalAmp,0.12,"50 km 先で振れ幅が急に変わる(実測の最大 0.100。範囲 0.4 の約 4 分の 1)");
        }

        [Test]
        public void TileHeightRangeContainsTheGround(){
            Earth2HeightModel heights=Model();
            var random=new System.Random(11);
            double3 center=Direction(27.9,86.8);
            for(int level=6;level<=20;level+=2){
                double size=Earth2Quadtree.NominalSize(heights.Radius,level);
                var range=new Earth2ModelHeights{Model=heights,ReferenceHeight=1000};
                range.Range(Earth2Quadtree.TileKey(0,level,0,0),level,center,size,out double low,out double high);
                for(int n=0;n<50;n++){
                    // 区画の大きさの範囲の点
                    double3 east=math.normalize(math.cross(new double3(0,1,0),center)),north=math.cross(center,east);
                    double3 up=math.normalize(center+(east*(random.NextDouble()-0.5)+north*(random.NextDouble()-0.5))*(size/heights.Radius));
                    double h=heights.SurfaceHeight(up*heights.Radius,size/Earth2Quadtree.GridCells)-1000;
                    Assert.GreaterOrEqual(h,low-1e-6,"区画の高さの範囲の下を出た level="+level);
                    Assert.LessOrEqual(h,high+1e-6,"区画の高さの範囲の上を出た level="+level);
                }
            }
        }

        /// <summary>GPU(Earth2Height.hlsl を compute shader で)と CPU(Earth2HeightModel)の高さが、目の近くの点で合う。</summary>
        [Test]
        public void GpuHeightMatchesCpu(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("compute shader が使えない");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ProbePath);
            Assert.IsNotNull(shader,"試験の compute shader が無い: "+ProbePath);
            Earth2HeightModel heights=Model();
            int width=Omni.Earth.EarthDefinition.HeightWidth,rows=Omni.Earth.EarthDefinition.HeightRows;
            float[] values=heights.RawHeights;
            var flipped=new float[values.Length];
            for(int r=0;r<rows;r++){Array.Copy(values,(rows-1-r)*width,flipped,r*width,width);}
            var texture=new Texture2D(width,rows,TextureFormat.RFloat,false,true){filterMode=FilterMode.Point};
            texture.SetPixelData(flipped,0);texture.Apply(false,false);
            double3 eyeDirection=Direction(27.9,86.8);
            double3 eye=eyeDirection*(heights.Radius+6000);
            var fractions=new float4[Earth2HeightModel.Octaves];
            Earth2HeightModel.OctaveEyeFractions(eye,fractions);
            var octaveEye=new Vector4[16];
            for(int i=0;i<fractions.Length;i++){octaveEye[i]=new Vector4(fractions[i].x,fractions[i].y,fractions[i].z,0);}
            const int Count=256;
            var input=new Vector4[Count];var ups=new Vector4[Count];var expected=new double[Count];
            var random=new System.Random(3);
            double3 east=math.normalize(math.cross(new double3(0,1,0),eyeDirection)),north=math.cross(eyeDirection,east);
            for(int n=0;n<Count;n++){
                // 目から 20 km 以内、頂点の間隔は 0.3 m〜300 m
                double3 up=math.normalize(eyeDirection+(east*(random.NextDouble()*2-1)+north*(random.NextDouble()*2-1))*(20000.0/heights.Radius));
                double spacing=0.3*Math.Pow(1000,random.NextDouble());
                double3 sea=up*heights.Radius-eye;
                input[n]=new Vector4((float)sea.x,(float)sea.y,(float)sea.z,(float)spacing);
                ups[n]=new Vector4((float)up.x,(float)up.y,(float)up.z,0);
                expected[n]=heights.Height(up*heights.Radius,spacing);
            }
            var inputBuffer=new ComputeBuffer(Count,16);var upBuffer=new ComputeBuffer(Count,16);var output=new ComputeBuffer(Count,16);
            try{
                inputBuffer.SetData(input);upBuffer.SetData(ups);
                int kernel=shader.FindKernel("Probe");
                shader.SetBuffer(kernel,"_ProbeInput",inputBuffer);shader.SetBuffer(kernel,"_ProbeUp",upBuffer);shader.SetBuffer(kernel,"_ProbeOutput",output);
                shader.SetInt("_ProbeCount",Count);
                shader.SetTexture(kernel,"_Earth2Gebco",texture);
                shader.SetVector("_Earth2GebcoSize",new Vector4(width,rows,0,0));
                shader.SetVector("_Earth2Planet",new Vector4((float)heights.Radius,0,(float)heights.Radius,1));
                shader.SetVectorArray("_Earth2OctaveEye",octaveEye);
                shader.Dispatch(kernel,(Count+63)/64,1,1);
                var result=new Vector4[Count];
                output.GetData(result);
                double worst=0,worstGebco=0;
                for(int n=0;n<Count;n++){
                    double3 up=new double3(ups[n].x,ups[n].y,ups[n].z);
                    worstGebco=Math.Max(worstGebco,Math.Abs(result[n].y-heights.Gebco(math.normalize(up))));
                }
                TestContext.WriteLine("worst |gpu - cpu| of the elevation grid only (m)="+worstGebco);
                for(int n=0;n<Count;n++){
                    double error=Math.Abs(result[n].x-expected[n]);
                    worst=Math.Max(worst,error);
                    // 許す差 0.5 m: GPU は float なので、経度の列の番号(最大 2,880)の刻みが 約 2e-4 画素あり、急な所(1 画素で 1,000 m 以上変わる)で 約 0.2 m 違う。
                    // カメラは地面から 1.7 m 以上に置くので、この差では地面にもぐらない。
                    Assert.Less(error,0.5,"GPU と CPU の高さが違う n="+n+" cpu="+expected[n]+" gpu="+result[n].x);
                }
                TestContext.WriteLine("worst |gpu - cpu| (m)="+worst);
            }finally{
                inputBuffer.Release();upBuffer.Release();output.Release();UnityEngine.Object.DestroyImmediate(texture);
            }
        }
    }
}

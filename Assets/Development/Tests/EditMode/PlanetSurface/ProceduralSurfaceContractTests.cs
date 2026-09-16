using System;
using NUnit.Framework;
using UnityEditor;

namespace Omni.PlanetSurface.Tests{
    /// <summary>施設造成を含めない自然地形の保存・再現性・極・容量を検証します。</summary>
    public sealed class ProceduralSurfaceContractTests{
        [Test]
        public void EverySourceSample_IsPreservedWithinOneMillimeter(){
            const int width=64,height=32;
            float[] data=Data(width,height);
            var grid=new SphericalHeightGrid(data,width,height);
            var source=new ConstrainedSurfaceEvaluator(data,width,height,1737400,new SurfaceGenerationSettings());
            double maximumError=0;
            for(int y=0;y<height;y++){
                for(int x=0;x<width;x++){
                    SurfaceVector d=grid.SampleDirection(x,y);
                    foreach(double spacing in new[]{0.0,0.25,0.5,16.0,1000.0}){
                        maximumError=Math.Max(maximumError,Math.Abs(source.SampleHeightMeters(d,spacing)-data[y*width+x]));
                    }
                }
            }
            TestContext.WriteLine($"Maximum anchor error: {maximumError:R} m");
            Assert.That(maximumError,Is.LessThanOrEqualTo(0.001));
        }

        [Test]
        public void Interpolant_IsC1AtEveryRowAndLongitudeWrap(){
            var grid=new SphericalHeightGrid(Data(16,8),16,8);
            const double epsilon=1e-6;
            for(int row=0;row<8;row++){
                double center=grid.SampleGrid(4.25,row);
                double left=(center-grid.SampleGrid(4.25,row-epsilon))/epsilon;
                double right=(grid.SampleGrid(4.25,row+epsilon)-center)/epsilon;
                Assert.That(left,Is.EqualTo(right).Within(0.1),$"row {row}");
            }
            Assert.That(grid.SampleGrid(-0.5,3.25),Is.EqualTo(grid.SampleGrid(15.5,3.25)).Within(1e-9));
        }

        [Test]
        public void Poles_ConvergeToOneValueFromEveryLongitude(){
            var source=new ConstrainedSurfaceEvaluator(Data(16,8),16,8,1737400,new SurfaceGenerationSettings());
            foreach(int sign in new[]{-1,1}){
                double pole=source.SampleHeightMeters(0,0,sign);
                for(int i=0;i<16;i++){
                    double longitude=i*Math.PI/8;
                    double near=source.SampleHeightMeters(1e-11*Math.Sin(longitude),1e-11*Math.Cos(longitude),sign);
                    Assert.That(near,Is.EqualTo(pole).Within(0.001));
                }
            }
        }

        [Test]
        public void CacheEvictionAndProfileOrder_DoNotChangeTerrain(){
            var settings=new SurfaceGenerationSettings();
            var source=new ConstrainedSurfaceEvaluator(Data(16,8),16,8,1737400,settings,4096);
            var direction=new SurfaceVector(0.231,0.762,0.604);
            double before=source.SampleHeightMeters(direction,0);
            source.SampleHeightMeters(direction,0.25);
            source.SampleHeightMeters(direction,0.5);
            source.ClearCache();
            Assert.That(source.SampleHeightMeters(direction,0),Is.EqualTo(before));
            Assert.That(source.AnchorCacheBytes,Is.LessThanOrEqualTo(4096));
            settings.Seed++;
            var other=new ConstrainedSurfaceEvaluator(Data(16,8),16,8,1737400,settings);
            Assert.That(other.SampleHeightMeters(direction,0),Is.Not.EqualTo(before));
        }

        [Test]
        public void LowPassResidual_IsMeasuredSeparatelyFromAnchorError(){
            // 64mの生成帯域に対し約1.9kmの元セルを面積平均します。
            const int width=64,height=32;
            const double radius=20000;
            var data=new float[width*height];
            var source=new ConstrainedSurfaceEvaluator(data,width,height,radius,
                new SurfaceGenerationSettings{Seed=20260911});
            double square=0,peak=0;
            int cells=0;
            for(int y=10;y<22;y+=2){
                for(int x=0;x<width;x+=4){
                    double sum=0,area=0;
                    for(int j=0;j<16;j++){
                        double latitude=(0.5-(y+(j+0.5)/16)/height)*Math.PI;
                        double weight=Math.Cos(latitude);
                        for(int i=0;i<16;i++){
                            double longitude=((x+(i+0.5)/16)/width-0.5)*2*Math.PI;
                            sum+=weight*source.SampleHeightMeters(Math.Sin(longitude)*Math.Cos(latitude),
                                Math.Cos(longitude)*Math.Cos(latitude),Math.Sin(latitude));
                            area+=weight;
                        }
                    }
                    double mean=sum/area;square+=mean*mean;peak=Math.Max(peak,Math.Abs(mean));cells++;
                }
            }
            double rms=Math.Sqrt(square/cells);
            TestContext.WriteLine($"Low-pass residual: RMS={rms:R} m, peak={peak:R} m, cells={cells}");
            Assert.That(rms,Is.LessThan(0.25),"低周波汚染の数値ガード。視覚品質の合格を代替しない。");
            Assert.That(peak,Is.LessThan(1));
        }

        [Test]
        public void Cache_IsBoundedAndEvictsLeastRecentlyUsed(){
            var cache=new BoundedSurfaceCache<int,string>(20);
            Assert.That(cache.Put(1,"one",10),Is.True);
            cache.Put(2,"two",10);
            cache.TryGet(1,out _);
            cache.Put(3,"three",10);
            Assert.That(cache.TryGet(2,out _),Is.False);
            Assert.That(cache.TryGet(1,out _),Is.True);
            Assert.That(cache.Put(4,"oversize",21),Is.False);
            Assert.That(cache.UsedBytes,Is.EqualTo(20));
        }

        [Test]
        public void MoonMicroBand_EntersNormalsButNotQuarterMetreMesh(){
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(
                "Assets/Omni/Demo/EarthToMoon/Configuration/PlanetSurface/MoonProcedural.asset");
            Assert.That(definition,Is.Not.Null);
            var settings=definition.Generation;
            Assert.That(definition.Generation.BandCount,Is.EqualTo(6),
                "Moon資産に6.25cmの法線用帯域が必要です。");
            var source=new ConstrainedSurfaceEvaluator(new float[32*16],32,16,1737400,settings);
            SurfaceDetailBand band=source.PrepareDetailBand(
                new SurfaceVector(0.21,0.91,0.35),5,0.25,0.013);
            Assert.That(band.LocalAmplitude.w,Is.EqualTo(0.0625*0.035).Within(1e-8),
                "6番目は6.25cmの形状へ約2.2mmの振幅を与えます。");
            Assert.That(band.Parameters.y,Is.EqualTo(1).Within(1e-6),
                "PC法線では微細帯域を保持します。");
            Assert.That(ConstrainedSurfaceEvaluator.BandWeight(0.0625,0.25),Is.EqualTo(0),
                "0.25mメッシュへ微細帯域を二重加算しません。");
        }

        private static float[] Data(int width,int height){
            var data=new float[width*height];
            for(int y=0;y<height;y++){
                for(int x=0;x<width;x++){
                    data[y*width+x]=(float)(1500*Math.Sin(x*0.6)+250*Math.Cos(y*0.8));
                }
            }
            return data;
        }
    }
}

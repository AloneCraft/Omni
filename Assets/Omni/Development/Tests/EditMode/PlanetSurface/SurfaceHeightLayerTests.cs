using System;
using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    /// <summary>自然地形の正本と、局所実測・施設造成レイヤーの合成境界を検証します。</summary>
    public sealed class SurfaceHeightLayerTests{
        internal static object Override(Func<double,double,double> sample,string hash,double halfWidth=256,
            double halfHeight=256,double feather=64,bool clearRocks=false,double radius=1737400){
            Type type=typeof(ConstrainedSurfaceEvaluator).Assembly.GetType("Omni.PlanetSurface.LocalSurfaceHeightOverride");
            Assert.That(type,Is.Not.Null,"自然地形と分離した局所上書きが必要です。");
            return Activator.CreateInstance(type,new object[]{radius,new SurfaceVector(0,1,0),new SurfaceVector(1,0,0),
                halfWidth,halfHeight,feather,sample,20000.0,hash,clearRocks});
        }
        internal static IBandLimitedSurfaceHeightSource Compose(ConstrainedSurfaceEvaluator natural,params object[] layers){
            var assembly=typeof(ConstrainedSurfaceEvaluator).Assembly;
            Type type=assembly.GetType("Omni.PlanetSurface.LayeredSurfaceHeightSource");
            Type contract=assembly.GetType("Omni.PlanetSurface.ISurfaceHeightOverride");
            Assert.That(type,Is.Not.Null);Assert.That(contract,Is.Not.Null);
            Array values=Array.CreateInstance(contract,layers.Length);
            for(int i=0;i<layers.Length;i++){values.SetValue(layers[i],i);}
            return (IBandLimitedSurfaceHeightSource)Activator.CreateInstance(type,natural,values);
        }
        internal static SurfaceVector Direction(double x,double y,double radius=1737400)=>
            new(Math.Sin(x/radius)*Math.Cos(y/radius),Math.Cos(x/radius)*Math.Cos(y/radius),Math.Sin(y/radius));
        internal static ConstrainedSurfaceEvaluator Natural(double radius=1737400)=>
            new(new SphericalHeightGrid(64,32,(x,y)=>100+10*Math.Sin(x*0.2),120),radius,
                new SurfaceGenerationSettings{Seed=20260911});

        /// <summary>基準標高だけの置換と全標高の造成を明示的に分ける契約を検証します。</summary>
        internal static IProceduralSurfaceHeightSource ComposeBase(ConstrainedSurfaceEvaluator natural,
            ISurfaceHeightOverride[] baseLayers,ISurfaceHeightOverride[] fullLayers){
            var constructor=typeof(LayeredSurfaceHeightSource).GetConstructor(new[]{typeof(ConstrainedSurfaceEvaluator),
                typeof(ISurfaceHeightOverride[]),typeof(ISurfaceHeightOverride[])});
            Assert.That(constructor,Is.Not.Null,"局所実測は生成細部を消さず、基準標高だけを置き換える必要があります。");
            return (IProceduralSurfaceHeightSource)constructor.Invoke(new object[]{natural,baseLayers,fullLayers});
        }

        [Test]
        public void BaseLayers_PreserveDetailAcrossProfilesAndFullLayersFlattenFacilities(){
            var natural=Natural();
            var regional=(ISurfaceHeightOverride)Override((x,z)=>-700+x*0.01+z*0.02,"regional-detail");
            var facility=(ISurfaceHeightOverride)Override((x,z)=>-718.5,"facility-detail",55,45,20,true);
            var source=ComposeBase(natural,new[]{regional},new[]{facility});
            double maxDetail=0;
            foreach(double spacing in new[]{0.0,0.25,0.5,16,128}){
                foreach(double x in new[]{0.0,30,40,55,80,190,200,230,255,256,300}){
                    foreach(double z in new[]{0.0,20,35,100,230,300}){
                        var direction=Direction(x,z);
                        double basis=natural.SampleBaseHeightMeters(direction);
                        double detail=natural.SampleHeightMeters(direction,spacing)-basis;
                        double expected=facility.Sample(direction).Apply(regional.Sample(direction).Apply(basis)+detail);
                        Assert.That(source.SampleHeightMeters(direction,spacing),Is.EqualTo(expected).Within(1e-8));
                        Assert.That(source.SampleHeightBlend(direction).ScatterWeight,
                            Is.EqualTo(facility.Sample(direction).ScatterWeight));
                        if(x>=55&&x<=190&&z<=100){maxDetail=Math.Max(maxDetail,Math.Abs(detail));}
                    }
                }
            }
            Assert.That(maxDetail,Is.GreaterThan(0.01),"生成細部がない地点だけを検証して合格にしません。");
            Assert.That(source.SampleHeightMeters(0,1,0),Is.EqualTo(-718.5));
        }

        [Test]
        public void BaseLayers_FeathersKeepContinuousHeightSlopeAndConservativeBounds(){
            var natural=Natural();
            var regional=(ISurfaceHeightOverride)Override((x,z)=>-700+x*0.01,"regional-base");
            var source=ComposeBase(natural,new[]{regional},Array.Empty<ISurfaceHeightOverride>());
            const double epsilon=0.001;
            foreach(double x in new[]{192.0,256}){
                double left=source.SampleHeightMeters(Direction(x-epsilon,0),0.5);
                double at=source.SampleHeightMeters(Direction(x,0),0.5);
                double right=source.SampleHeightMeters(Direction(x+epsilon,0),0.5);
                Assert.That(Math.Abs(left-right),Is.LessThan(0.01));
                Assert.That(Math.Abs((at-left)/epsilon-(right-at)/epsilon),Is.LessThan(0.002));
            }
            // Natural() の補間上限は入力120mの2倍。地域の上限には細部の振幅上限も必要です。
            double detailBound=natural.MaximumAbsoluteHeightMeters-240;
            Assert.That(source.MaximumAbsoluteHeightMeters,Is.EqualTo(20000+detailBound).Within(1e-8));
            var grid=new SphericalHeightGrid(4,2,(x,y)=>-100,100);
            var deepNatural=new ConstrainedSurfaceEvaluator(grid,1000000,new SurfaceGenerationSettings());
            var highRegional=new LocalSurfaceHeightOverride(1000000,new SurfaceVector(0,1,0),new SurfaceVector(1,0,0),
                256,256,64,(x,z)=>20000,20000,"upper-bound",false);
            var bounded=ComposeBase(deepNatural,new ISurfaceHeightOverride[]{highRegional},Array.Empty<ISurfaceHeightOverride>());
            for(int x=60;x<190;x+=3){
                Assert.That(Math.Abs(bounded.SampleHeightMeters(Direction(x,20,1000000),0)),
                    Is.LessThanOrEqualTo(bounded.MaximumAbsoluteHeightMeters));
            }
        }

        [Test]
        public void BaseLayerKeys_DistinguishLayerPurposeAndSnapshotCallerArrays(){
            var natural=Natural();var region=new SurfaceTileKey(0,18,131072,131072);
            var layer=(ISurfaceHeightOverride)Override((x,z)=>-700,"shared-map");
            var inputs=new[]{layer};
            var baseOnly=ComposeBase(natural,inputs,Array.Empty<ISurfaceHeightOverride>());
            var same=ComposeBase(natural,new[]{layer},Array.Empty<ISurfaceHeightOverride>());
            var fullOnly=ComposeBase(natural,Array.Empty<ISurfaceHeightOverride>(),new[]{layer});
            var empty=ComposeBase(natural,Array.Empty<ISurfaceHeightOverride>(),Array.Empty<ISurfaceHeightOverride>());
            inputs[0]=null;
            Assert.That(baseOnly.CreateDerivedKey("base-hash",region,128),Is.EqualTo(same.CreateDerivedKey("base-hash",region,128)));
            Assert.That(baseOnly.CreateDerivedKey("base-hash",region,128),Is.Not.EqualTo(fullOnly.CreateDerivedKey("base-hash",region,128)));
            Assert.That(empty.CreateDerivedKey("base-hash",region,128),Is.EqualTo(natural.CreateDerivedKey("base-hash",region,128)));
            Assert.That(baseOnly.SampleHeightMeters(Direction(80,0),0),Is.EqualTo(same.SampleHeightMeters(Direction(80,0),0)));
            Assert.That(baseOnly.NaturalSource,Is.SameAs(natural));
        }

        [Test]
        public void Layers_PreserveNaturalOutsideAndMatchLegacyRegionalAndFacilityBlend(){
            var natural=Natural();
            var source=Compose(natural,Override((x,z)=>-700+x*0.01+z*0.02,"regional-v1"),
                Override((x,z)=>-718.5,"facility-v1",55,45,20,true));
            foreach(double spacing in new[]{0.0,0.25,0.5,16}){
                foreach(double x in new[]{0.0,30,40,55,80,190,200,230,255,256,300}){
                    foreach(double z in new[]{0.0,20,35,100,230,300}){
                        var direction=Direction(x,z);
                        double n=natural.SampleHeightMeters(direction,spacing);
                        double region=-700+x*0.01+z*0.02;
                        double facility=Smooth(Math.Max(Math.Abs(x)-35,Math.Abs(z)-25)/20);
                        region=-718.5+(region+718.5)*facility;
                        double weight=Smooth((256-Math.Max(Math.Abs(x),Math.Abs(z)))/64);
                        Assert.That(source.SampleHeightMeters(direction,spacing),Is.EqualTo(n+(region-n)*weight).Within(1e-8));
                    }
                }
            }
            Assert.That(source.SampleHeightMeters(0,1,0),Is.EqualTo(-718.5));
            Assert.That(source.SampleHeightMeters(0,-1,0),Is.EqualTo(natural.SampleHeightMeters(0,-1,0)));
        }

        [Test]
        public void LayerKeys_IncludeOrderContentAndFootprintButDoNotChangeNaturalTruth(){
            var natural=Natural();var region=new SurfaceTileKey(0,18,131072,131072);
            var a=Override((x,z)=>200,"a");var b=Override((x,z)=>300,"b");
            var first=Compose(natural,a,b);var same=Compose(natural,a,b);
            var reversed=Compose(natural,b,a);var resized=Compose(natural,Override((x,z)=>200,"a",128),b);
            SurfaceDerivedKey Key(IBandLimitedSurfaceHeightSource value)=>(SurfaceDerivedKey)value.GetType()
                .GetMethod("CreateDerivedKey").Invoke(value,new object[]{"base-hash",region,128});
            Assert.That(Key(first),Is.EqualTo(Key(same)));
            Assert.That(Key(first),Is.Not.EqualTo(Key(reversed)));
            Assert.That(Key(first),Is.Not.EqualTo(Key(resized)));
            Assert.That(first.SampleHeightMeters(0,1,0),Is.EqualTo(300));
            Assert.That(reversed.SampleHeightMeters(0,1,0),Is.EqualTo(200));
            Assert.That(first.GetType().GetProperty("NaturalSource").GetValue(first),Is.SameAs(natural));
        }

        [Test]
        public void Feather_HasContinuousHeightAndSlopeAtInnerAndOuterEdges(){
            var natural=Natural();var source=Compose(natural,Override((x,z)=>-700+x*0.01,"regional"));
            const double epsilon=0.001;
            foreach(double x in new[]{192.0,256}){
                double left=source.SampleHeightMeters(Direction(x-epsilon,0),0);
                double at=source.SampleHeightMeters(Direction(x,0),0);
                double right=source.SampleHeightMeters(Direction(x+epsilon,0),0);
                Assert.That(Math.Abs(left-right),Is.LessThan(0.01));
                Assert.That(Math.Abs((at-left)/epsilon-(right-at)/epsilon),Is.LessThan(0.002));
            }
        }

        [Test]
        public void FullNormalRequest_AcceptsLayeredTruthAndKeepsFacilityInputFlat(){
            var source=Compose(Natural(),Override((x,z)=>-718.5,"facility",55,45,20,true));
            var request=(SurfaceDetailPatchRequest)Activator.CreateInstance(typeof(SurfaceDetailPatchRequest),
                source,new SurfaceTileKey(0,18,131072,131072),1737400.0,32,0.5,true);
            while(request.Step()){}
            Assert.That(request.ReferenceHeightMeters,Is.EqualTo(-718.5));
            foreach(float correction in request.Corrections){Assert.That(correction,Is.EqualTo(0));}
            var weights=(float[])request.GetType().GetProperty("NaturalWeights").GetValue(request);
            Assert.That(weights.Length,Is.EqualTo(request.Corrections.Length));
            foreach(float weight in weights){Assert.That(weight,Is.EqualTo(0));}
        }
        private static double Smooth(double value){value=Math.Clamp(value,0,1);return value*value*(3-2*value);}
    }
}
